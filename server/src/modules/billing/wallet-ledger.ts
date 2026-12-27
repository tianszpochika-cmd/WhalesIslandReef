// 使用 Prisma 参数化查询的最小公开面。编译 Nest 骨架时不需要已经生成数据库客户端。
interface Query {
  $queryRaw<T>(sql: TemplateStringsArray, ...params: unknown[]): Promise<T>;
}

interface Database {
  $transaction<T>(operation: (tx: Query) => Promise<T>): Promise<T>;
}

/** 由网关计量器提供的最终用量。玩家不能指定来源、令牌使用量或扣点金额。 */
export interface Usage {
  requestId: string;
  source: 'local' | 'template' | 'cloud';
  model: string;
  promptTokens: number;
  completionTokens: number;
  latencyMs: number;
  cacheHit: boolean;
}

interface Wallet {
  balance: bigint;
  version: number;
  tier: string;
  rpm: number;
  tpm: number;
  daily: bigint;
  monthly: bigint;
}

type Rejection = 'invalid' | 'unauthorized' | 'conflict' | 'insufficient' | 'quota' | 'rate' | 'missing';
const MAX_POINTS = 9223372036854775807n;

/** 只返回内部拒绝原因，API 层按获批协议选择映射。 */
export class LedgerError extends Error {
  constructor(readonly code: Rejection) {
    super(code);
  }
}

function checkRef(ref: string) {
  if (typeof ref !== 'string' || !/^[a-zA-Z0-9_./:-]{1,96}$/.test(ref)) throw new LedgerError('invalid');
}

function checkUsage(usage: Usage) {
  checkRef(usage.requestId);
  checkRef(usage.model);
  if (!['local', 'template', 'cloud'].includes(usage.source) || typeof usage.cacheHit !== 'boolean'
    || [usage.promptTokens, usage.completionTokens, usage.latencyMs]
      .some(value => !Number.isInteger(value) || value < 0 || value > 2147483647)) {
    throw new LedgerError('invalid');
  }
}

async function totals(tx: Query, user: string) {
  // 数据库为统一时钟。跨月头一分钟仍须计入上月末的 RPM 和 TPM。
  const [result] = await tx.$queryRaw<Array<{
    requests: bigint; tokens: bigint; dayPoints: bigint; monthPoints: bigint; monthCloudTokens: bigint;
  }>>`
    WITH periods AS (
      SELECT statement_timestamp() - interval '60 seconds' AS minute_start,
             date_trunc('day', statement_timestamp(), 'UTC') AS day_start,
             date_trunc('month', statement_timestamp(), 'UTC') AS month_start
    )
    SELECT count(*) FILTER (WHERE created_at > minute_start) AS requests,
      coalesce(sum(prompt_tokens::bigint + completion_tokens) FILTER (WHERE created_at > minute_start), 0)::bigint AS tokens,
      coalesce(sum(points_deducted) FILTER (WHERE created_at >= day_start), 0)::bigint AS "dayPoints",
      coalesce(sum(points_deducted) FILTER (WHERE created_at >= month_start), 0)::bigint AS "monthPoints",
      coalesce(sum(prompt_tokens::bigint + completion_tokens) FILTER (
        WHERE created_at >= month_start AND source = 'cloud'), 0)::bigint AS "monthCloudTokens"
    FROM usage_records CROSS JOIN periods
    WHERE user_id = ${user}::uuid AND created_at >= least(minute_start, month_start)`;
  return result;
}

async function post(tx: Query, user: string, wallet: Wallet, kind: 'purchase' | 'consume' | 'refund',
  ref: string, delta: bigint) {
  if (wallet.balance + delta < 0n) throw new LedgerError('insufficient');
  if (wallet.balance + delta > MAX_POINTS) throw new LedgerError('invalid');
  const updated = await tx.$queryRaw<unknown[]>`
    UPDATE wallets SET points_balance = points_balance + ${delta}, version = version + 1
    WHERE user_id = ${user}::uuid AND version = ${wallet.version} RETURNING version`;
  if (!updated.length) throw new LedgerError('conflict');
  await tx.$queryRaw`
    INSERT INTO transactions (user_id, type, points, ref_id, created_at)
    VALUES (${user}::uuid, ${kind}::"TransactionType", ${delta}, ${ref}, statement_timestamp()) RETURNING id`;
}

/** 账本仅在服务内由可信调用者装配，当前没有订单或授权 HTTP 入口。 */
export class WalletLedger {
  constructor(private readonly db: Database) {}

  private withWallet<T>(user: string, task: (tx: Query, wallet: Wallet) => Promise<T>): Promise<T> {
    if (typeof user !== 'string' || !/^[\da-f]{8}-(?:[\da-f]{4}-){3}[\da-f]{12}$/i.test(user)) {
      throw new LedgerError('invalid');
    }
    return this.db.$transaction(async tx => {
      const [wallet] = await tx.$queryRaw<Wallet[]>`
        SELECT w.points_balance AS balance, w.version, u.tier, q.rpm_limit AS rpm, q.tpm_limit AS tpm,
               q.daily_points AS daily, q.monthly_points AS monthly
        FROM wallets w JOIN users u ON u.id = w.user_id JOIN quotas q ON q.tier = u.tier
        WHERE u.id = ${user}::uuid AND u.status = 'active'
        FOR UPDATE OF w FOR SHARE OF u, q`;
      if (!wallet) throw new LedgerError('unauthorized');
      return task(tx, wallet);
    });
  }

  /** 读取当前余额及本月云端用量，不把本地推理和模板混进上游用量。 */
  async summary(user: string) {
    return this.withWallet(user, async (tx, wallet) => ({
      balance: wallet.balance, version: wallet.version, tier: wallet.tier, ...await totals(tx, user),
    }));
  }

  /** 请求 ID 按用户隔离。重放返回原扣点额，不重复消费。只记录已完成的推理。 */
  async record(user: string, input: Usage) {
    const usage = { ...input };
    checkUsage(usage);
    return this.withWallet(user, async (tx, wallet) => {
      const [previous] = await tx.$queryRaw<Array<{
        source: string; model: string; prompt: number; completion: number; cached: boolean; amount: bigint;
      }>>`
        SELECT source::text, model, prompt_tokens AS prompt, completion_tokens AS completion,
               cache_hit AS cached, points_deducted AS amount FROM usage_records
        WHERE user_id = ${user}::uuid AND request_id = ${usage.requestId}`;
      if (previous) {
        if (previous.source !== usage.source || previous.model !== usage.model || previous.prompt !== usage.promptTokens
          || previous.completion !== usage.completionTokens || previous.cached !== usage.cacheHit) {
          throw new LedgerError('conflict');
        }
        return { replay: true, charged: previous.amount };
      }
      const amount = usage.source === 'cloud' ? 1n : 0n;
      if (amount && wallet.tier === 'demo') throw new LedgerError('unauthorized');
      const used = await totals(tx, user);
      if (used.requests >= wallet.rpm || used.tokens + BigInt(usage.promptTokens + usage.completionTokens) > wallet.tpm) {
        throw new LedgerError('rate');
      }
      if (amount) {
        if (used.dayPoints + amount > wallet.daily || used.monthPoints + amount > wallet.monthly) {
          throw new LedgerError('quota');
        }
        await post(tx, user, wallet, 'consume', usage.requestId, -amount);
      }
      await tx.$queryRaw`
        INSERT INTO usage_records (user_id, request_id, source, model, prompt_tokens, completion_tokens,
                                   cache_hit, latency_ms, points_deducted, created_at)
        VALUES (${user}::uuid, ${usage.requestId}, ${usage.source}::"UsageSource", ${usage.model},
                ${usage.promptTokens}, ${usage.completionTokens}, ${usage.cacheHit}, ${usage.latencyMs},
                ${amount}, statement_timestamp()) RETURNING id`;
      return { replay: false, charged: amount };
    });
  }

  /** 仅处理内部已核准回执的点数差额。相同编号改变额度会被拒绝。 */
  async creditPurchase(user: string, receiptId: string, points: bigint) {
    checkRef(receiptId);
    if (typeof points !== 'bigint' || points <= 0n || points > MAX_POINTS) throw new LedgerError('invalid');
    return this.withWallet(user, async (tx, wallet) => {
      const [previous] = await tx.$queryRaw<Array<{ points: bigint }>>`
        SELECT points FROM transactions WHERE user_id = ${user}::uuid AND type = 'purchase' AND ref_id = ${receiptId}`;
      if (previous) {
        if (previous.points !== points) throw new LedgerError('conflict');
        return { replay: true };
      }
      await post(tx, user, wallet, 'purchase', receiptId, points);
      return { replay: false };
    });
  }

  /** 全额冲回原消费或购买，保留历史用量。不可对同一流水冲回两次。 */
  async refund(user: string, original: 'purchase' | 'consume', ref: string) {
    checkRef(ref);
    if (original !== 'purchase' && original !== 'consume') throw new LedgerError('invalid');
    return this.withWallet(user, async (tx, wallet) => {
      const [entry] = await tx.$queryRaw<Array<{ points: bigint; reversed: boolean; id: string }>>`
        SELECT t.points, EXISTS(SELECT 1 FROM transactions WHERE user_id = t.user_id
          AND type = 'refund' AND ref_id = t.id::text) AS reversed, t.id::text AS id
        FROM transactions t WHERE t.user_id = ${user}::uuid AND type = ${original}::"TransactionType"
        AND ref_id = ${ref}`;
      if (!entry) throw new LedgerError('missing');
      if (entry.reversed) return { replay: true };
      await post(tx, user, wallet, 'refund', entry.id, -entry.points);
      return { replay: false };
    });
  }
}
