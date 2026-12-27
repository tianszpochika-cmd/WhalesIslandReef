'use strict';
const assert = require('node:assert/strict');
const { test, before, after } = require('node:test');
const { randomUUID } = require('node:crypto');
const { setTimeout: wait } = require('node:timers/promises');
const { spawn } = require('node:child_process');
const { once } = require('node:events');
const { join } = require('node:path');
const { createLab } = require('./local-lab.cjs');
const { PrismaClient } = require('@prisma/client');
const { WalletLedger } = require('../../dist/modules/billing');
const { DailyClose } = require('../../dist/modules/worker');
const { ChatContract } = require('../../dist/modules/gateway/chat-contract');
let lab, web, second, peer;
before(async () => {
  web = await import('../../../web/build-tests/identity.js');
  lab = await createLab();
  second = new PrismaClient({ datasourceUrl: process.env.DATABASE_URL });
  peer = new WalletLedger(second);
});
after(async () => {
  if (second) await second.$disconnect();
  if (lab) await lab.close();
});

const request = (path, jwt, body, signal) => fetch(lab.base + path, {
  method: body == null ? 'GET' : 'POST', redirect: 'error', signal: signal || AbortSignal.timeout(12000),
  headers: { ...(jwt ? { authorization: 'Bearer ' + jwt } : {}), 'content-type': 'application/json' },
  body: typeof body === 'string' ? body : JSON.stringify(body),
});
const chat = (a, overrides = {}, signal) => request('/agent/chat', a.jwt,
  { crew_id: a.crew, player_input: 'What is the weather?', persona_snapshot: 'Synthetic navigator', ...overrides }, signal);

async function actor(options) {
  const a = await lab.account(options);
  a.jwt = await web.login(lab.base, { auth_ticket: a.ticket });
  return a;
}

async function denied(response, status) {
  assert.equal(response.status, status);
  assert.equal(response.headers.get('X-WIR-Reply-Source'), null);
  assert.ok((await response.text()).length === 0);
}

async function ok(response, source) {
  assert.equal(response.status, 200);
  assert.equal(response.headers.get('cache-control'), 'no-store');
  assert.equal(response.headers.get('X-WIR-Reply-Source'), source);
  const reply = new ChatContract().parseReply(await response.text());
  assert.ok(reply && reply.action === 'none' && reply.affinity_change === 0);
}

async function game(a) {
  const env = {};
  for (const k of ['SystemRoot','PATH','TEMP','TMP','DOTNET_ROOT','DOTNET_CLI_HOME'])
    if (process.env[k]) env[k] = process.env[k];
  env.DOTNET_CLI_TELEMETRY_OPTOUT = '1';
  const child = spawn('dotnet', [join(__dirname, 'bin/Release/net9.0/GameProbe.dll')], {
    shell: false, windowsHide: true, stdio: ['pipe','pipe','pipe'], env, timeout: 25000,
  });
  let value = '';
  child.stdout.on('data', chunk => { value += chunk; });
  child.stderr.resume();
  child.stdin.end([lab.base + '/agent/chat', a.crew, a.jwt, ''].join('\n'));
  const [code] = await once(child,'close');
  assert.equal(code, 0);
  const result = value.trim();
  assert.ok(/^(Received|Unauthorized|Quota|Throttled|Template)$/.test(result));
  console.log('GAME_PROBE', result);
  return result;
}

async function records(a) {
  const where = { userId: a.user };
  return {
    uses: await lab.db.usageRecord.findMany({ where, orderBy: { createdAt: 'asc' } }),
    entries: await lab.db.transaction.findMany({ where, orderBy: { createdAt: 'asc' } }),
    wallet: await lab.ledger.summary(a.user),
  };
}

test('one-use mock Steam and internal email login share a real active identity', async () => {
  const a = await actor();
  const emailToken = await lab.identity.emailLogin(a.email, a.password);
  assert.ok((await lab.identity.verify(emailToken)) === (await lab.identity.verify(a.jwt)));
  assert.equal(await lab.db.session.count({ where: { userId: a.user } }), 2);
  assert.deepEqual(await web.wallet(lab.base, emailToken), { points_balance: 0, monthly_usage_tokens: 0 });
  await denied(await request('/auth/steam', null, { auth_ticket: a.ticket }), 401);
  await denied(await request('/auth/steam', null, { auth_ticket: randomUUID(), tier: 'demo' }), 400);
  await denied(await request('/auth/email', null, {}), 404);
  await denied(await request('/billing/orders', a.jwt, { plan: 'fixture' }), 404);
  await denied(await request('/billing/refund', a.jwt, {}), 404);
  await denied(await request('/wallet', null), 401);
  await denied(await request('/wallet', 'no-session'), 401);
  await lab.db.session.updateMany({ where: { userId: a.user }, data: { revokedAt: new Date() } });
  await denied(await request('/wallet', emailToken), 401);
  assert.equal(await game(a), 'Unauthorized');
});

test('typed web client and game client use the same loopback contract without billing local turns', async () => {
  const a = await actor();
  const result = await web.chat(lab.base, a.jwt, { crew_id: a.crew, player_input: 'Report the wind.' });
  assert.equal(result.source, 'model');
  assert.ok(new ChatContract().parseReply(JSON.stringify(result.reply)));
  assert.equal(await game(a), 'Received');
  const { uses, entries, wallet } = await records(a);
  assert.equal(uses.length, 2);
  assert.equal(wallet.tokens, 16n);
  assert.equal(wallet.balance, 0n);
  assert.equal(wallet.monthCloudTokens, 0n);
  assert.equal(entries.length, 0);
  assert.ok(uses.every(item => item.source === 'local' && item.pointsDeducted === 0n));
});

test('cross-character, unapproved fields, empty, malformed, oversized and duplicated input never reach replay', async () => {
  const a = await actor(), b = await actor(), calls = lab.calls;
  await denied(await chat(a, { crew_id: b.crew }), 403);
  for (const extra of [{ source: 'cloud' }, { points: 99 }, { user_id: b.user }, { player_input: ' ' },
    { player_input: 'a'.repeat(513) }, { persona_snapshot: 'x'.repeat(4097) }, { player_input: 0 }])
    await denied(await chat(a, extra), 400);
  await denied(await request('/agent/chat', a.jwt, '{"crew_id":"a","crew_id":"b","player_input":"x"}'), 400);
  await denied(await request('/agent/chat', a.jwt, '{"crew_id":"a","crew_\\u0069d":"b","player_input":"x"}'), 400);
  await denied(await request('/agent/chat', a.jwt, '{'), 400);
  await denied(await chat(a, { player_input: 'a'.repeat(33000) }), 413);
  assert.equal(lab.calls, calls);
  assert.equal((await records(a)).uses.length, 0);
});

test('internal synthetic credit and consumption refund replay across two independent DB connections', async () => {
  const a = await actor({ paidSample: true }), b = await actor();
  const ref = randomUUID();
  const issued = await Promise.all([lab.ledger, peer].map(x => x.creditPurchase(a.user, ref, 3n)));
  assert.equal(issued.filter(item => item.replay).length, 1);
  await assert.rejects(peer.creditPurchase(a.user, ref, 5n), { code: 'conflict' });
  await assert.rejects(peer.refund(b.user, 'purchase', ref), { code: 'missing' });
  assert.deepEqual(await web.wallet(lab.base, a.jwt), { points_balance: 3, monthly_usage_tokens: 0 });
  assert.deepEqual(await web.wallet(lab.base, b.jwt), { points_balance: 0, monthly_usage_tokens: 0 });
  const calls = lab.calls;
  lab.plan('invalid','valid');
  await ok(await chat(a), 'model');
  assert.equal(lab.calls - calls, 2);
  let data = await records(a);
  assert.equal(data.uses.length, 1);
  assert.equal(data.entries.length, 2);
  const [u] = data.uses;
  assert.equal(u.promptTokens, 10);
  assert.equal(u.completionTokens, 6);
  assert.equal(u.pointsDeducted, 1n);
  assert.equal(data.entries[1].refId, u.requestId);
  assert.equal(data.entries[1].points, -1n);
  assert.deepEqual(await peer.record(a.user, u), { replay: true, charged: 1n });
  await assert.rejects(peer.record(a.user, { ...u, completionTokens: 5 }), { code: 'conflict' });
  assert.deepEqual(await web.wallet(lab.base, a.jwt), { points_balance: 2, monthly_usage_tokens: 16 });
  await assert.rejects(peer.refund(a.user, 'purchase', ref), { code: 'insufficient' });
  for (const [kind,id] of [['consume',u.requestId],['purchase',ref]]) {
    const returned = await Promise.all([lab.ledger, peer].map(x => x.refund(a.user, kind, id)));
    assert.equal(returned.filter(item => item.replay).length, 1);
  }
  data = await records(a);
  assert.equal(data.entries.length, 4);
  assert.equal(data.uses.length, 1);
  assert.equal(data.wallet.monthPoints, 1n);
  assert.equal(data.wallet.dayPoints, 1n);
  assert.equal(data.wallet.balance, 0n);
  assert.equal(data.wallet.version, 4);
  assert.deepEqual(await web.wallet(lab.base, a.jwt), { points_balance: 0, monthly_usage_tokens: 16 });
});

test('recorded quota, missing funds, demo restriction and monthly/day points fail before inference', async () => {
  const none = await actor({ paidSample: true });
  const demo = await actor({ paidSample: true, demo: true });
  const day = await actor({ paidSample: true, daily: 0 });
  const month = await actor({ paidSample: true, monthly: 0 });
  const calls = lab.calls;
  for (const a of [demo, day, month]) await lab.ledger.creditPurchase(a.user, randomUUID(), 1n);
  assert.equal(await game(none), 'Quota');
  await denied(await chat(none), 402);
  await denied(await chat(demo), 403);
  await denied(await chat(day), 429);
  await denied(await chat(month), 429);
  assert.equal(lab.calls, calls);
  for (const a of [none,demo,day,month]) assert.equal((await records(a)).uses.length, 0);
});

test('RPM and the two-attempt token ceiling throttle early and do not create consumption', async () => {
  const rpm = await actor({ rpm: 1 }), tpm = await actor({ tpm: 16 });
  await ok(await chat(rpm), 'model');
  await ok(await chat(tpm), 'model');
  const calls = lab.calls;
  await denied(await chat(rpm), 429);
  assert.equal(await game(tpm), 'Throttled');
  assert.equal(lab.calls, calls);
  for (const a of [rpm,tpm]) assert.equal((await records(a)).uses.length, 1);
});

test('invalid twice, disconnection and timeout use free template and preserve reply header', async () => {
  const a = await actor({ paidSample: true }), short = await actor({ timeout: 150 });
  await lab.ledger.creditPurchase(a.user, randomUUID(), 2n);
  const before = lab.calls;
  lab.plan('invalid','invalid','drop','stall');
  assert.equal(await game(a), 'Template');
  await ok(await chat(a), 'template');
  await ok(await chat(short), 'template');
  assert.equal(lab.calls - before, 4);
  const { uses, entries, wallet } = await records(a);
  assert.ok(uses.length === 2 && uses.every(row => row.source === 'template' && row.pointsDeducted === 0n));
  assert.equal(entries.length, 1);
  assert.equal(wallet.balance, 2n);
  assert.equal(wallet.monthCloudTokens, 0n);
});

test('one live slot per user, another user proceeds, revoked turn cannot publish', async () => {
  const a = await actor(), b = await actor();
  const block = lab.pause();
  const first = chat(a);
  try {
    await block.started;
    await denied(await chat(a), 429);
    await ok(await chat(b), 'model');
    await lab.db.session.updateMany({ where: { userId: a.user }, data: { revokedAt: new Date() } });
  } finally { block.resume(); }
  await denied(await first, 401);
  assert.equal((await records(a)).uses.length, 0);
  assert.equal((await records(b)).uses.length, 1);
});

test('concurrent refund changes the final decision and never exposes an unpaid proposal', async () => {
  const a = await actor({ paidSample: true });
  const ref = randomUUID();
  await lab.ledger.creditPurchase(a.user, ref, 1n);
  const block = lab.pause();
  const turn = chat(a);
  try {
    await block.started;
    await peer.refund(a.user, 'purchase', ref);
  } finally { block.resume(); }
  await denied(await turn, 402);
  const { entries, uses, wallet } = await records(a);
  assert.equal(entries.length, 2);
  assert.equal(uses.length, 0);
  assert.equal(wallet.balance, 0n);
  assert.equal(lab.pending, 0);
});

test('cancellation before response releases slot without posting and the next turn succeeds', async () => {
  const a = await actor();
  const block = lab.pause();
  const stop = new AbortController();
  const turn = chat(a, {}, stop.signal);
  try {
    await block.started;
    stop.abort();
    await assert.rejects(turn, { name: 'AbortError' });
    for (let n = 0; n < 100 && lab.pending; n++) await wait(20);
    assert.equal(lab.pending, 0);
    assert.equal((await records(a)).uses.length, 0);
  } finally { block.resume(); }
  await ok(await chat(a), 'model');
});

test('UTC report matches all wallet movements, validated turns and usage with no private audit fields', async () => {
  const all = await lab.db.usageRecord.findMany();
  const entries = await lab.db.transaction.findMany();
  const balances = await lab.db.wallet.findMany();
  const days = new Set([...all, ...entries].map(row => row.createdAt.toISOString().slice(0,10)));
  let net = 0n, charged = 0n, tokens = 0n, count = 0n;
  for (const day of days) {
    const report = await lab.daily.read(day);
    assert.equal(report.mismatches, 0n);
    assert.equal(report.pointsDeducted, report.consumed);
    net += report.net;
    charged += report.consumed;
    tokens += report.cloudTokens;
    count += report.requests;
  }
  assert.equal(count, BigInt(all.length));
  assert.equal(net, balances.reduce((v,b)=>v+b.pointsBalance,0n));
  assert.equal(net, entries.reduce((v,t)=>v+t.points,0n));
  assert.equal(charged, 1n);
  assert.equal(tokens, 16n);
  assert.equal(lab.pending, 0);
  assert.ok(!lab.leaked);
  assert.equal(lab.audit.length, all.length);
  assert.equal(new Set(all.map(row => row.requestId)).size, all.length);
  for (const wallet of balances) {
    const owned = entries.filter(row => row.userId === wallet.userId);
    assert.equal(owned.reduce((sum, row) => sum + row.points, 0n), wallet.pointsBalance);
    const turns = all.filter(row => row.userId === wallet.userId);
    for (const turn of turns) {
      const debits = owned.filter(row => row.type === 'consume' && row.refId === turn.requestId);
      assert.equal(debits.length, turn.source === 'cloud' ? 1 : 0);
      if (debits.length) assert.equal(debits[0].points, -turn.pointsDeducted);
    }
    for (const debit of owned.filter(row => row.type === 'consume'))
      assert.equal(turns.filter(turn => turn.requestId === debit.refId && turn.source === 'cloud').length, 1);
  }
  assert.ok(lab.audit.every(r => Object.keys(r).sort().join(',') === 'attempts,points,result,source,tokens'));
  const alerts = [];
  const close = new DailyClose(lab.daily,{record(item) { alerts.push(item); }});
  const ended = new Date(Date.now()-86400000).toISOString().slice(0,10);
  await close.run(ended);
  assert.equal(alerts.length, 0);
  console.log('SYNTHETIC_TOTALS', JSON.stringify({
    users: balances.length, turns: all.length, attempts: lab.calls, movements: entries.length,
    local: all.filter(row=>row.source==='local').length, template: all.filter(row=>row.source==='template').length,
    cloudFixture: all.filter(row=>row.source==='cloud').length, recordedTokens: Number(tokens),
    charged: Number(charged), net: Number(net), mismatches: 0,
  }));
});

