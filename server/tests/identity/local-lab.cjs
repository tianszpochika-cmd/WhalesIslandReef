// 只在 node --test 的临时库装配。没有可启动的生产入口、用户可选的计费选项或上游地址。
'use strict';
const { randomBytes, randomUUID } = require('node:crypto');
const { createServer } = require('node:http');
const { once } = require('node:events');
const { TextDecoder } = require('node:util');
const { Controller, Module, Post, Get, Req, Res, HttpException } = require('@nestjs/common');
const { NestFactory } = require('@nestjs/core');
const express = require('express');
const { visit } = require('jsonc-parser');
const { PrismaClient } = require('@prisma/client');
const { AgentController } = require('../../dist/modules/api/agent.controller');
const { GatewayService } = require('../../dist/modules/gateway/gateway.service');
const { ChatContract } = require('../../dist/modules/gateway/chat-contract');
const { LocalModel, postLoopback } = require('../../dist/modules/gateway/local-model');
const { LocalIdentity, IdentityDenied } = require('../../dist/modules/auth');
const { WalletLedger, LedgerError, DailyLedgerReport } = require('../../dist/modules/billing');

class Refused extends Error {
  constructor(status) { super('Request refused'); this.status = status; }
}
function requireLab() {
  const env = process.env;
  if (env.NODE_ENV !== 'test' || !env.NODE_TEST_CONTEXT || !/^wir-identity-[0-9a-f]{32}$/.test(env.WIR_ID_TEST || '') ||
      !/^[0-9A-F]{64}$/.test(env.WIR_LAB_SECRET || '') ||
      !/^postgresql:\/\/wir:[0-9A-F]{64}@127\.0\.0\.1:[1-9]\d{0,4}\/wir_identity$/.test(env.DATABASE_URL || '') ||
      new URL(env.DATABASE_URL).password !== env.WIR_LAB_SECRET)
    throw new Error('Isolated test database required');
}

function payload(req, names) {
  if (!Buffer.isBuffer(req.body) || !req.is('application/json')) throw new Refused(400);
  try {
    const raw = new TextDecoder('utf-8', { fatal: true }).decode(req.body);
    const body = JSON.parse(raw);
    if (body === null || Array.isArray(body) || typeof body !== 'object' ||
        Object.keys(body).some(key => !names.includes(key) || typeof body[key] !== 'string' ||
          /[\uD800-\uDFFF]/u.test(body[key]))) throw new Refused(400);
    // 结构已限定为单层字符串对象，拒绝同名键以及转义后的同名键。
    const keys = new Set();
    visit(raw, { onObjectProperty(key) {
      if (keys.has(key)) throw new Refused(400);
      keys.add(key);
    } });
    return body;
  } catch { throw new Refused(400); }
}

function codeOf(error) {
  if (error instanceof Refused) return error.status;
  if (error instanceof HttpException) return error.getStatus();
  if (error instanceof IdentityDenied) return 401;
  if (error instanceof LedgerError) {
    if (error.code === 'unauthorized') return 403;
    if (error.code === 'insufficient') return 402;
    if (error.code === 'rate' || error.code === 'quota') return 429;
  }
  return 503;
}

function publicCount(n) {
  if (n < 0n || n > BigInt(Number.MAX_SAFE_INTEGER)) throw new Refused(503);
  return Number(n);
}

async function createLab() {
  requireLab();
  const db = new PrismaClient({ datasourceUrl: process.env.DATABASE_URL });
  const ledger = new WalletLedger(db);
  const daily = new DailyLedgerReport(db);
  const contract = new ChatContract();
  if (await db.user.count() !== 0 || await db.quota.count() !== 0) {
    await db.$disconnect();
    throw new Error('Nonempty database refused');
  }
  const tickets = new Map(), actors = new Map(), pending = new Set();
  const audit = [];
  const identity = new LocalIdentity(db, randomBytes(32), {
    async consume(key) {
      const item = tickets.get(key);
      tickets.delete(key);
      return item && item.expires > Date.now() ? item.account : null;
    },
  });

  // 假服务端仅返回内置样本。不会读取真实模型配置、付费服务、会话或凭据。
  const script = [];
  let calls = 0, held, blocked, leak = false;
  const good = { speech: 'A fair wind, Captain.', emotion: 'neutral', action: 'none', affinity_change: 0 };
  const replay = createServer(async (req, res) => {
    try {
      const data = [];
      for await (const chunk of req) data.push(chunk);
      const payload = JSON.parse(Buffer.concat(data).toString());
      const text = JSON.stringify(payload);
      if (req.headers.authorization || req.headers.cookie || req.url !== '/v1/chat/completions' ||
          payload.stream !== false || payload.response_format?.json_schema?.schema?.title !== 'AgentReply' ||
          /crew_[a-f0-9]{32}|Bearer |@example\.invalid/.test(text)) leak = true;
      ++calls;
      const step = script.shift() || 'valid';
      if (step === 'wait') {
        if (!held) throw new Error('No barrier');
        held();
        await blocked;
      }
      if (step === 'drop') { res.destroy(); return; }
      if (step === 'stall') return;
      const answer = step === 'invalid' ? { ...good, affinity_change: 99 } : good;
      res.setHeader('Content-Type','application/json');
      res.end(JSON.stringify({ choices: [{ message: { content: JSON.stringify(answer) } }],
        usage: { prompt_tokens: 5, completion_tokens: 3 } }));
    } catch { res.destroy(); }
  });
  replay.listen(0, '127.0.0.1');
  await once(replay, 'listening');
  const port = replay.address().port;

  class ReplayModel extends LocalModel {
    constructor(deadline) {
      super('llama', 'fixture-only', deadline);
      this.prompt = 0;
      this.completion = 0;
    }
    async post(path, body, signal) {
      if (!replay.listening || path !== '/v1/chat/completions') throw new Error('Offline');
      const raw = await postLoopback(port, path, body, signal);
      const usage = JSON.parse(raw).usage;
      if (usage?.prompt_tokens !== 5 || usage?.completion_tokens !== 3) throw new Error('Unexpected sample');
      this.prompt += usage.prompt_tokens;
      this.completion += usage.completion_tokens;
      return raw;
    }
  }

  async function authenticate(req) {
    const value = req.headers.authorization;
    const match = typeof value === 'string' && /^Bearer ([A-Za-z0-9_.-]{1,4096})$/.exec(value);
    if (!match || req.rawHeaders.filter((k,i) => i % 2 === 0 && k.toLowerCase() === 'authorization').length !== 1)
      throw new Refused(401);
    const user = await identity.verify(match[1]);
    const actor = actors.get(user);
    if (!actor) throw new Refused(403);
    return { user, actor, token: match[1], header: value };
  }

  async function talk(req, res) {
    const { user, actor, token, header } = await authenticate(req);
    const body = payload(req, ['crew_id','player_input','persona_snapshot']);
    if (!contract.acceptsRequest(body)) throw new Refused(400);
    if (body.crew_id !== actor.crew) throw new Refused(403);
    if (pending.has(user)) throw new Refused(429);
    pending.add(user);
    try {
      // 仅本地单进程保留一个名额。每次录制样本 5+3 tokens，最多两次，按最坏上界准入。
      const totals = await ledger.summary(user);
      const quota = await db.quota.findUnique({ where: { tier: totals.tier } });
      if (!quota || totals.tier !== actor.tier) throw new Refused(403);
      const paidSample = actor.source === 'cloud';
      if (paidSample && totals.tier === 'demo') throw new Refused(403);
      if (paidSample && totals.balance < 1n) throw new Refused(402);
      if (totals.requests >= BigInt(quota.rpmLimit) || totals.tokens + 16n > BigInt(quota.tpmLimit) ||
          paidSample && (totals.dayPoints >= quota.dailyPoints || totals.monthPoints >= quota.monthlyPoints))
        throw new Refused(429);
      const id = randomUUID();
      const model = new ReplayModel(actor.timeout);
      let trace;
      // 使用正式控制器的输入边界、取消、来源标记、校验和唯一重试。此对象只在已验证请求内有效。
      const access = {
        authenticate(value) {
          if (value !== header) throw new Refused(401);
          return { reserve(crew) {
            if (crew !== actor.crew || !pending.has(user)) throw new Refused(403);
            return t => { trace = t; };
          } };
        },
      };
      const controller = new AgentController(new GatewayService(model), access);
      const reply = await controller.chat(header, body, res);
      if (res.destroyed || !reply || !trace || trace.outcome === 'cancelled') return;
      await identity.verify(token, user);
      if (res.destroyed) return;
      const source = trace.outcome === 'model' ? actor.source : 'template';
      const usage = {
        requestId: id, source, model: 'fixture-only', cacheHit: false, latencyMs: trace.elapsedMs,
        promptTokens: model.prompt, completionTokens: model.completion,
      };
      const receipt = await ledger.record(user, usage);
      if (receipt.replay || receipt.charged !== (source === 'cloud' ? 1n : 0n)) throw new Refused(503);
      audit.push({ attempts: trace.attempts, result: trace.outcome, source, tokens: model.prompt + model.completion,
        points: Number(receipt.charged) });
      return reply;
    } finally { pending.delete(user); }
  }

  async function dispatch(req, res, operation) {
    res.setHeader('Cache-Control', 'no-store');
    try {
      const result = await operation();
      if (!res.destroyed && result) res.status(200).json(result);
    } catch (error) {
      if (!res.destroyed && !res.headersSent) {
        res.removeHeader('X-WIR-Reply-Source');
        res.status(codeOf(error)).end();
      }
    }
  }

  class ControllerForTest {
    steam(req, res) {
      return dispatch(req, res, async () => {
        const { auth_ticket } = payload(req, ['auth_ticket']);
        if (!auth_ticket || auth_ticket.length > 128) throw new Refused(400);
        return { access_token: await identity.steamLogin(auth_ticket) };
      });
    }
    chat(req, res) { return dispatch(req, res, () => talk(req, res)); }
    wallet(req, res) {
      return dispatch(req, res, async () => {
        const { user } = await authenticate(req);
        const summary = await ledger.summary(user);
        return { points_balance: publicCount(summary.balance), monthly_usage_tokens: publicCount(summary.monthCloudTokens) };
      });
    }
  }

  Controller()(ControllerForTest);
  for (const [name, decorator] of [['steam', Post('auth/steam')], ['chat', Post('agent/chat')], ['wallet', Get('wallet')]]) {
    const p = ControllerForTest.prototype;
    Req()(p, name, 0);
    Res()(p, name, 1);
    decorator(p, name, Object.getOwnPropertyDescriptor(p, name));
  }
  class TestModule {}
  Module({ controllers: [ControllerForTest] })(TestModule);
  let app;
  try {
    app = await NestFactory.create(TestModule, { logger: false, abortOnError: false, bodyParser: false });
    app.setGlobalPrefix('api/v1');
    app.use(express.raw({ type: 'application/json', inflate: false, limit: '32kb' }));
    app.use((error, req, res, next) => { res.status(error.status === 413 ? 413 : 400).end(); });
    app.useGlobalFilters({ catch(_err, host) {
      host.switchToHttp().getResponse().status(404).end();
    } });
    await app.listen(0,'127.0.0.1');
  } catch {
    replay.closeAllConnections(); replay.close();
    await db.$disconnect();
    throw new Error('Failed to start isolated fixture');
  }

  async function account(options = {}) {
    const email = randomUUID() + '@example.invalid';
    const password = randomBytes(24).toString('base64url');
    const user = await identity.register(email, password, 'Synthetic');
    const tier = options.demo ? 'demo' : randomUUID();
    const steam = randomUUID(), crew = 'crew_' + randomBytes(16).toString('hex');
    await db.quota.create({ data: { tier, rpmLimit: options.rpm ?? 40, tpmLimit: options.tpm ?? 6400,
      dailyPoints: BigInt(options.daily ?? 100), monthlyPoints: BigInt(options.monthly ?? 100) } });
    await db.user.update({ where: { id: user }, data: { tier } });
    await db.wallet.create({ data: { userId: user } });
    await db.steamLink.create({ data: { userId: user, steamId: steam, displayName: 'Synthetic' } });
    actors.set(user, Object.freeze({ crew, tier, source: options.paidSample ? 'cloud' : 'local',
      timeout: options.timeout ?? 5000 }));
    // 测试票据仅存在于本地进程内，单次使用。
    const ticket = randomUUID();
    tickets.set(ticket, { account: steam, expires: Date.now() + 60000 });
    return { email, password, user, crew, ticket };
  }

  return {
    db, ledger, daily, identity, account, audit,
    base: (await app.getUrl()) + '/api/v1',
    get calls() { return calls; },
    get leaked() { return leak; },
    get pending() { return pending.size; },
    plan(...samples) { script.push(...samples); },
    pause() {
      const started = new Promise(resolve => { held = resolve; });
      let resume;
      blocked = new Promise(resolve => { resume = resolve; });
      script.push('wait');
      return { started, resume };
    },
    async close() {
      await app.close();
      replay.closeAllConnections();
      await new Promise(resolve => replay.close(resolve));
      await db.$disconnect();
    },
  };
}
module.exports = { createLab };

