// 仅本机联调。该模块不被 src 引用，不进入生产构建。
const fs = require('node:fs');
const path = require('node:path');
const { execFileSync } = require('node:child_process');
const { createHmac, randomBytes, randomUUID, timingSafeEqual } = require('node:crypto');
const { parseArgs } = require('node:util');
const { Module, HttpException, ForbiddenException, UnauthorizedException } = require('@nestjs/common');
const { NestFactory } = require('@nestjs/core');
const { ChatAccess } = require('../dist/modules/api/chat-access');
const { AgentController } = require('../dist/modules/api/agent.controller');
const { GatewayService } = require('../dist/modules/gateway/gateway.service');
const { LocalModel } = require('../dist/modules/gateway/local-model');
const { ChatContract } = require('../dist/modules/gateway/chat-contract');

// 此装配仅承认本进程签出的一个完整 JWT。外部凭证、相似声明或上次启动的票据一律无效。
function issueIdentity(ttlSeconds) {
  const encode = data => Buffer.from(JSON.stringify(data)).toString('base64url');
  const now = Math.floor(Date.now() / 1000);
  const payload = { sub: randomUUID(), jti: randomUUID(), aud: 'wir-lab', iat: now, exp: now + ttlSeconds };
  const input = encode({ alg: 'HS256', typ: 'JWT' }) + '.' + encode(payload);
  const signature = createHmac('sha256', randomBytes(32)).update(input).digest('base64url');
  return { token: input + '.' + signature, expiresAt: payload.exp * 1000 };
}

// 仅在校准阶段调用一次本地适配器，使用与正式请求完全相同的系统前缀。
// 此时还没有 JWT、游戏输入、会话或计费上下文。校准输出不会进入游戏。
async function calibrate(model, contract, timeoutMs) {
  const started = performance.now();
  if (model.backend === 'offline') return { status: 'skipped', elapsedMs: 0 };
  const signal = AbortSignal.timeout(Math.min(timeoutMs, 150000));
  let status = 'unavailable';
  try {
    const raw = await model.complete({ crew_id: 'calibration', player_input: '请向船长问好。' },
      contract.replySchema, signal);
    status = signal.aborted ? 'timeout' : contract.parseReply(raw) ? 'ready' : 'invalid';
  } catch {
    if (signal.aborted) status = 'timeout';
  }
  return { status, elapsedMs: Math.round(performance.now() - started) };
}

async function startLab({ model, crew, funded = true, rpm = 20, ttlSeconds = 1200, observe = () => {},
  warmup = false, warmupMs = 45000, onWarmup = () => {} }) {
  if (process.env.NODE_ENV === 'production') throw new Error('Lab disabled in production');
  const contract = new ChatContract(); // 如果本机未带入 contracts/，不得发布连接凭据。
  if (warmup) onWarmup(await calibrate(model, contract, warmupMs));
  const identity = issueIdentity(ttlSeconds);
  const bearer = Buffer.from('Bearer ' + identity.token);
  let pending = false;
  const hits = [];
  const session = {
    reserve(crewId) {
      if (crew ? crewId !== crew : !/^crew_[a-f0-9]{32}$/.test(crewId)) throw new ForbiddenException();
      if (!funded) throw new HttpException('Insufficient test quota', 402);
      const now = Date.now();
      while (hits[0] <= now - 60000) hits.shift();
      if (pending || hits.length >= rpm) throw new HttpException('Request limit', 429);
      pending = true;
      hits.push(now);
      return trace => {
        pending = false;
        if (trace) observe(trace);
      };
    },
  };
  const access = {
    authenticate(header) {
      const supplied = Buffer.from(header || '');
      if (Date.now() >= identity.expiresAt || supplied.length !== bearer.length || !timingSafeEqual(supplied, bearer)) {
        throw new UnauthorizedException();
      }
      return session;
    },
  };
  class LabModule {}
  Module({
    controllers: [AgentController],
    providers: [
      { provide: ChatAccess, useValue: access },
      { provide: GatewayService, useValue: new GatewayService(model) },
    ],
  })(LabModule);
  const app = await NestFactory.create(LabModule, { logger: false, abortOnError: false });
  app.setGlobalPrefix('api/v1');
  await app.listen(0, '127.0.0.1');
  return { app, connection: { url: (await app.getUrl()) + '/api/v1/agent/chat', ...identity, pid: process.pid } };
}

// 先给空文件设置权限，写完后原子发布。避免覆盖旧会话文件，也不改证据目录的已有权限。
function publish(file, payload) {
  const temp = file + '.' + randomUUID() + '.tmp';
  fs.writeFileSync(temp, '', { flag: 'wx', mode: 0o600 });
  try {
    if (process.platform === 'win32') {
      const run = (cmd, args) => execFileSync(path.join(process.env.SystemRoot, 'System32', cmd), args,
        { windowsHide: true, encoding: 'utf8' });
      const sid = run('whoami.exe', ['/user', '/fo', 'csv', '/nh']).match(/S-\d+(?:-\d+)+/)?.[0];
      if (!sid) throw new Error('No user SID');
      run('icacls.exe', [temp, '/inheritance:r', '/grant:r', '*' + sid + ':F']);
    }
    fs.writeFileSync(temp, payload);
    fs.linkSync(temp, file);
  } finally {
    fs.unlinkSync(temp);
  }
}

async function main() {
  const { values } = parseArgs({ options: {
    evidence: { type: 'string' }, backend: { type: 'string', default: 'offline' },
    model: { type: 'string' }, crew: { type: 'string' }, warmup: { type: 'boolean', default: false },
  } });
  if (!values.evidence) throw new Error('Missing --evidence <private directory>');
  if (values.crew !== undefined && !/^crew_[a-zA-Z0-9_-]{1,90}$/.test(values.crew)) throw new Error('Invalid --crew');
  fs.mkdirSync(values.evidence, { recursive: true, mode: 0o700 });
  const dir = fs.realpathSync(values.evidence);
  const file = path.join(dir, 'gateway.json');
  const events = path.join(dir, 'gateway-events.jsonl');
  const stop = path.join(dir, 'gateway.stop');
  const warmupFile = path.join(dir, 'warmup.json');
  if ([file, stop, events, warmupFile].some(name => fs.existsSync(name))) throw new Error('Choose a fresh lab directory');
  const model = new LocalModel(values.backend, values.model);
  const { app, connection } = await startLab({
    model, crew: values.crew, warmup: values.warmup,
    // 35B 首次触达内存映射页可能慢于模型健康检查。只延长签发身份之前的校准。
    warmupMs: values.backend === 'llama' ? 150000 : 45000,
    onWarmup: result => {
      fs.writeFileSync(warmupFile, JSON.stringify(result), { flag: 'wx', mode: 0o600 });
      console.log('Local model warmup:', result.status, result.elapsedMs, 'ms');
    },
    observe: trace => fs.appendFileSync(events, JSON.stringify(trace) + '\n'),
  });
  const payload = JSON.stringify(connection);
  try {
    publish(file, payload);
  } catch (error) {
    await app.close();
    throw error;
  }
  console.log('Loopback lab ready:', connection.url, model.backend);
  async function shutdown() {
    clearInterval(check);
    if (fs.existsSync(file) && fs.readFileSync(file, 'utf8') === payload) fs.unlinkSync(file);
    await app.close();
  }
  const check = setInterval(() => {
    if (Date.now() >= connection.expiresAt || fs.existsSync(stop)) void shutdown();
  }, 500);
  process.once('SIGINT', shutdown);
  process.once('SIGTERM', shutdown);
}

module.exports = { startLab };
if (require.main === module) main().catch(error => {
  console.error('Lab startup failed:', error.message);
  process.exitCode = 1;
});
