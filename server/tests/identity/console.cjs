'use strict';
const { test } = require('node:test');
const assert = require('node:assert/strict');
const { randomUUID } = require('node:crypto');
const { createServer } = require('node:http');
const { once } = require('node:events');
const { existsSync } = require('node:fs');
const { join, resolve } = require('node:path');
const { setTimeout: pause } = require('node:timers/promises');
const { createRequire } = require('node:module');
const { createLab } = require('./local-lab.cjs');

const hostname = '127.0.0.1';
const port = Number(process.env.WIR_CONSOLE_PORT);
const seconds = Number(process.env.WIR_CONSOLE_SECONDS);
const sessionTTL = Number(process.env.WIR_SESSION_SECONDS);
const dir = resolve(__dirname, '../../../web/console');
const stop = resolve(__dirname, '../../../stop.preview');

test('A08-13 本机玩家中心 · 仅隔离测试进程', async t => {
  assert.ok(Number.isInteger(port) && port >= 1024 && port <= 65535);
  assert.ok(Number.isInteger(seconds) && seconds >= 10 && seconds <= 3600);
  assert.ok(Number.isInteger(sessionTTL) && sessionTTL >= 5 && sessionTTL <= 900);
  const lab = await createLab();
  t.after(async () => lab.close());
  assert.match(lab.base, /^http:\/\/127\.0\.0\.1:[1-9]\d{0,4}\/api\/v1$/);
  const next = createRequire(join(dir, 'package.json'))('next');
  const site = next({ dir, dev: false, hostname, port });
  await site.prepare();
  t.after(async () => site.close());
  const render = site.getRequestHandler();
  const address = hostname + ':' + port;
  const origin = 'http://' + address;
  const fixtures = new Map();

  async function issue() {
    if (fixtures.size >= 96) throw new Error('Restart preview');
    const sample = await lab.account({ paidSample: true });
    const empty = await lab.account();
    await lab.ledger.creditPurchase(sample.user, randomUUID(), 6n);
    await lab.ledger.record(sample.user, { requestId: randomUUID(), source: 'cloud', model: 'fixture-only',
      cacheHit: false, latencyMs: 14, promptTokens: 10, completionTokens: 6 });
    for (const actor of [sample, empty]) fixtures.set(actor.ticket, actor.user);
    return [sample.ticket, empty.ticket];
  }

  async function api(req, res, login) {
    const headers = {};
    let body, user;
    if (login) {
      if (req.headers['content-type'] !== 'application/json') return res.writeHead(415).end();
      const chunks = [];
      let size = 0;
      for await (const chunk of req) {
        size += chunk.length;
        if (size > 256) return res.writeHead(413).end();
        chunks.push(chunk);
      }
      body = Buffer.concat(chunks);
      headers['content-type'] = 'application/json';
      let ticket;
      try { ticket = JSON.parse(body.toString('utf8')).auth_ticket; } catch { return res.writeHead(400).end(); }
      user = fixtures.get(ticket);
      if (!user) return res.writeHead(401).end();
      fixtures.delete(ticket);
    } else {
      headers.authorization = req.headers.authorization || '';
    }
    const response = await fetch(lab.base + (login ? '/auth/steam' : '/wallet'), {
      method: req.method, headers, body, redirect: 'error', signal: AbortSignal.timeout(6000),
    });
    if (login && response.ok && sessionTTL < 900) {
      // 仅缩短这次演示的数据库会话，刷新触发真实的本机 401。
      await lab.db.session.updateMany({ where: { userId: user }, data: { expiresAt: new Date(Date.now() + sessionTTL * 1000) } });
    }
    const bytes = Buffer.from(await response.arrayBuffer());
    res.writeHead(response.status, { 'Content-Type': 'application/json' }).end(response.ok ? bytes : undefined);
  }

  async function handle(req, res) {
    res.setHeader('Cache-Control', 'private, no-store');
    res.setHeader('Referrer-Policy', 'no-referrer');
    res.setHeader('X-Frame-Options', 'DENY');
    res.setHeader('Content-Security-Policy', "default-src 'self'; img-src 'self' data:; style-src 'self' 'unsafe-inline'; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'");
    if (req.headers.host !== address || (req.headers.origin && req.headers.origin !== origin) ||
        ![undefined, 'none', 'same-origin'].includes(req.headers['sec-fetch-site'])) return res.writeHead(403).end();
    if (req.method === 'POST' && req.url === '/api/v1/auth/steam' && req.headers.origin === origin) return api(req, res, true);
    if (req.method === 'GET' && req.url === '/api/v1/wallet') return api(req, res, false);
    if (req.method !== 'GET') return res.writeHead(404).end();
    if (req.url === '/') req[Symbol.for('whalebone.console.fixtures')] = await issue();
    else if (req.url !== '/sloop.png' && !/^\/_next\/static\/[A-Za-z0-9._/-]+$/.test(req.url)) return res.writeHead(404).end();
    return render(req, res);
  }
  const server = createServer((req, res) => {
    handle(req, res).catch(() => { if (!res.headersSent) res.writeHead(503); res.end(); });
  });
  server.listen(port, hostname);
  await once(server, 'listening');
  try {
    const deadline = Date.now() + seconds * 1000;
    console.log('Preview ready ' + origin + '/');
    console.log('Stop preview by creating empty file ' + stop);
    while (!existsSync(stop) && Date.now() < deadline) await pause(350);
    assert.equal(lab.calls, 0);
  } finally {
    server.closeAllConnections();
    await new Promise(resolve => server.close(resolve));
  }
});
