import { createHash, randomBytes, randomUUID, scrypt, timingSafeEqual } from 'node:crypto';

interface IdentityDatabase {
  $queryRaw<T>(sql: TemplateStringsArray, ...params: unknown[]): Promise<T>;
}

/** 外部身份只接受验票器给出的主体。模拟票据仅由测试装配生成并一次性消费。 */
export interface SteamTicketVerifier {
  consume(ticket: string): Promise<string | null>;
}

/** 统一拒绝原因，避免把账户状态、数据库信息或凭据传到响应和日志。 */
export class IdentityDenied extends Error {
  constructor() { super('Identity denied'); }
}

const ISSUER = 'whales-island-reef-local';
const AUDIENCE = 'whales-island-reef-gateway';
const ALGORITHM = 'HS256';
const HASH_PROFILE = 'scrypt-32768-8-3';

function checkEmail(email: string) {
  if (typeof email !== 'string') throw new IdentityDenied();
  const normalized = email.trim().toLowerCase();
  if (normalized.length > 254 || !/^[^@\s\x00]+@[^@\s\x00]+\.[^@\s\x00]+$/.test(normalized)) {
    throw new IdentityDenied();
  }
  return normalized;
}

async function derive(password: string, salt: Buffer) {
  if (typeof password !== 'string' || password.length < 12 || password.length > 256
      || /[\uD800-\uDFFF]/u.test(password)) throw new IdentityDenied();
  return new Promise<Buffer>((resolve, reject) => {
    scrypt(password, salt, 32, { N: 32768, r: 8, p: 3, maxmem: 64 * 1024 * 1024 },
      (error, key) => error ? reject(error) : resolve(key));
  });
}

function fingerprint(token: string) {
  return createHash('sha256').update(token, 'utf8').digest('hex');
}

/** 本地身份验证用例。不装配进 HTTP 根模块，不凭身份自动开通配额。 */
export class LocalIdentity {
  private readonly secret: Uint8Array;

  constructor(private readonly db: IdentityDatabase, secret: Uint8Array,
    private readonly steam: SteamTicketVerifier) {
    if (!(secret instanceof Uint8Array) || secret.byteLength < 32) throw new IdentityDenied();
    this.secret = Uint8Array.from(secret);
  }

  /** 在本地隔离数据库创建身份，不发邮件、不自动开钱包。 */
  async register(email: string, password: string, nickname: string): Promise<string> {
    const normalized = checkEmail(email);
    if (typeof nickname !== 'string' || !nickname.trim() || nickname.length > 64 || nickname.includes('\0')) {
      throw new IdentityDenied();
    }
    const salt = randomBytes(16);
    const key = await derive(password, salt);
    const stored = [HASH_PROFILE, salt.toString('base64url'), key.toString('base64url')].join('$');
    const [account] = await this.db.$queryRaw<Array<{ id: string }>>`
      INSERT INTO users (email, password_hash, nickname, status)
      VALUES (${normalized}, ${stored}, ${nickname.trim()}, 'active')
      ON CONFLICT (email) DO NOTHING RETURNING id`;
    if (!account) throw new IdentityDenied();
    return account.id;
  }

  /** 邮箱不存在、验证失败、被禁用时均不签发会话。 */
  async emailLogin(email: string, password: string): Promise<string> {
    const normalized = checkEmail(email);
    const [account] = await this.db.$queryRaw<Array<{ id: string; hash: string | null }>>`
      SELECT id, password_hash AS hash FROM users WHERE email = ${normalized} AND status = 'active'`;
    const [profile, salt, key, extra] = (account?.hash ?? '').split('$');
    const valid = profile === HASH_PROFILE && extra === undefined
      && /^[\w-]{22}$/.test(salt) && /^[\w-]{43}$/.test(key);
    // 缺失账号也执行同等成本的派生，数据库内容不能改变派生参数。
    const candidate = await derive(password, valid ? Buffer.from(salt, 'base64url') : randomBytes(16));
    const reference = valid ? Buffer.from(key, 'base64url') : Buffer.alloc(32);
    if (!timingSafeEqual(candidate, reference) || !valid || !account) throw new IdentityDenied();
    return this.issue(account.id);
  }

  /** 只对已有唯一关联签发会话。未知账号不在此自动注册。 */
  async steamLogin(ticket: string): Promise<string> {
    if (typeof ticket !== 'string' || !ticket || ticket.length > 4096) throw new IdentityDenied();
    const steamId = await this.steam.consume(ticket);
    if (!steamId) throw new IdentityDenied();
    const [account] = await this.db.$queryRaw<Array<{ id: string }>>`
      SELECT user_id AS id FROM steam_links WHERE steam_id = ${steamId}`;
    if (!account) throw new IdentityDenied();
    return this.issue(account.id);
  }

  private async issue(userId: string) {
    const { SignJWT } = await import('jose');
    const session = randomUUID();
    const now = Math.floor(Date.now() / 1000);
    const expiry = now + 900;
    const token = await new SignJWT({}).setProtectedHeader({ alg: ALGORITHM, typ: 'JWT' })
      .setIssuer(ISSUER).setAudience(AUDIENCE).setSubject(userId).setJti(session)
      .setIssuedAt(now).setExpirationTime(expiry).sign(this.secret);
    const created = await this.db.$queryRaw<unknown[]>`
      INSERT INTO sessions (id, user_id, token_hash, expires_at)
      SELECT ${session}::uuid, id, ${fingerprint(token)}, ${new Date(expiry * 1000)}
      FROM users WHERE id = ${userId}::uuid AND status = 'active' RETURNING id`;
    if (created.length !== 1) throw new IdentityDenied();
    return token;
  }

  /** 同时检查签名、用途、期限和持久化会话，返回服务端可信用户 ID。 */
  async verify(token: string, expectedUser?: string): Promise<string> {
    if (typeof token !== 'string' || token.length > 4096) throw new IdentityDenied();
    const { jwtVerify } = await import('jose');
    const result = await jwtVerify(token, this.secret, {
      issuer: ISSUER, audience: AUDIENCE, algorithms: [ALGORITHM], typ: 'JWT',
      requiredClaims: ['sub', 'jti', 'iat', 'exp'], maxTokenAge: '15m',
    }).catch(() => { throw new IdentityDenied(); });
    const { sub, jti } = result.payload;
    if (!sub || !jti || (expectedUser !== undefined && expectedUser !== sub)) throw new IdentityDenied();
    const active = await this.db.$queryRaw<unknown[]>`
      SELECT s.id FROM sessions s JOIN users u ON u.id = s.user_id
      WHERE s.id::text = ${jti} AND u.id::text = ${sub} AND s.token_hash = ${fingerprint(token)}
        AND s.revoked_at IS NULL AND s.expires_at > statement_timestamp() AND u.status = 'active'`;
    if (active.length !== 1) throw new IdentityDenied();
    return sub;
  }
}
