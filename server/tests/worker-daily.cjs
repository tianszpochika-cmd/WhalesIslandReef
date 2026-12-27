const assert = require('node:assert/strict');
const { test, after } = require('node:test');
const { randomUUID } = require('node:crypto');
const { PrismaClient } = require('@prisma/client');
const { DailyLedgerReport, WalletLedger } = require('../dist/modules/billing');
const { DailyClose } = require('../dist/modules/worker');

const url = new URL(process.env.DATABASE_URL);
assert.equal(url.hostname, '127.0.0.1');
assert.equal(url.username, 'wir');
assert.equal(url.pathname, '/wir_worker');
assert.match(process.env.WIR_LAB_SECRET || '', /^[0-9A-F]{64}$/);
assert.equal(url.password, process.env.WIR_LAB_SECRET);

const db = new PrismaClient();
const report = new DailyLedgerReport(db);
const ledger = new WalletLedger(db);
after(() => db.$disconnect());

async function account() {
  const tier = randomUUID();
  await db.quota.create({ data: { tier, rpmLimit: 20, tpmLimit: 10000, dailyPoints: 10, monthlyPoints: 100 } });
  const { id } = await db.user.create({ data: { nickname: '日结样本', tier, status: 'active' } });
  await db.wallet.create({ data: { userId: id } });
  return id;
}

function fixture(provider = report) {
  const alerts = new Map();
  const worker = new DailyClose(provider, { record(alert) { alerts.set(alert.key, alert); } });
  return { alerts, worker };
}

function usage(requestId, source) {
  return { requestId, source, model: 'synthetic', promptTokens: 45, completionTokens: 12,
    latencyMs: 10, cacheHit: false };
}

async function snapshot(userId) {
  return Promise.all([
    db.wallet.findUnique({ where: { userId } }),
    db.usageRecord.findMany({ where: { userId }, orderBy: { id: 'asc' } }),
    db.transaction.findMany({ where: { userId }, orderBy: { id: 'asc' } }),
  ]);
}

test('UTC close matches independent ledger and usage rows without duplicating writes', async () => {
  const id = await account();
  await ledger.creditPurchase(id, 'order', 500n);
  await ledger.record(id, usage('local', 'local'));
  await ledger.record(id, usage('template', 'template'));
  await ledger.record(id, usage('cloud', 'cloud'));
  await ledger.refund(id, 'consume', 'cloud');
  const createdAt = new Date('2020-01-31T00:00:00Z');
  await db.usageRecord.updateMany({ where: { userId: id }, data: { createdAt } });
  await db.transaction.updateMany({ where: { userId: id }, data: { createdAt } });
  const before = await snapshot(id);
  const { worker, alerts } = fixture();
  const result = await worker.run('2020-01-31');
  assert.deepEqual(result, {
    day: '2020-01-31', requests: 3n, movements: 3n, local: 1n, template: 1n, cloud: 1n, cloudTokens: 57n,
    pointsDeducted: 1n, granted: 0n, purchased: 500n, consumed: 1n, refunds: 1n, net: 500n, mismatches: 0n,
  });
  assert.equal(result.net, before[0].pointsBalance);
  assert.equal(result.requests, BigInt(before[1].length));
  assert.equal(result.net, before[2].reduce((sum, item) => sum + item.points, 0n));
  assert.deepEqual(await worker.run('2020-01-31'), result);
  assert.deepEqual(await snapshot(id), before);
  assert.equal(alerts.size, 0);
});

test('cross-midnight pair and exclusive end boundary avoid false alarms', async () => {
  const id = await account();
  await ledger.creditPurchase(id, 'night', 5n);
  await ledger.record(id, usage('last', 'cloud'));
  await db.transaction.updateMany({ where: { userId: id }, data: { createdAt: new Date('2020-02-29T23:59:59.999Z') } });
  await db.usageRecord.updateMany({ where: { userId: id }, data: { createdAt: new Date('2020-03-01T00:00:00Z') } });
  const { worker, alerts } = fixture();
  const left = await worker.run('2020-02-29');
  const right = await worker.run('2020-03-01');
  assert.equal(left.requests, 0n);
  assert.equal(left.consumed, 1n);
  assert.equal(right.requests, 1n);
  assert.equal(right.movements, 0n);
  assert.equal(alerts.size, 0);
});

test('cross-account reference cannot reconcile a missing movement or wrong amount', async () => {
  const a = await account(), b = await account();
  const createdAt = new Date('2020-03-02T12:00:00Z');
  await db.transaction.create({ data: { userId: a, type: 'consume', points: -1n, refId: 'common', createdAt } });
  await db.usageRecord.create({ data: { userId: b, ...usage('common', 'cloud'), pointsDeducted: 1n, createdAt } });
  await db.transaction.create({ data: { userId: a, type: 'consume', points: -2n, refId: 'wrong', createdAt } });
  await db.usageRecord.create({ data: { userId: a, ...usage('wrong', 'cloud'), pointsDeducted: 1n, createdAt } });
  const { worker, alerts } = fixture();
  const result = await worker.run('2020-03-02');
  assert.equal(result.mismatches, 3n);
  assert.deepEqual(await worker.run('2020-03-02'), result);
  assert.equal(alerts.size, 1);
  assert.equal(alerts.get('2020-03-02/mismatch').cause, 'mismatch');
});

test('read failures produce a local alert without exposing the error or writing money', async () => {
  const { worker, alerts } = fixture({ async read() { throw new Error('private diagnostic'); } });
  for (let i = 0; i < 2; i++) await assert.rejects(worker.run('2020-03-03'), /Daily ledger unavailable/);
  assert.deepEqual([...alerts.values()], [{ day: '2020-03-03', cause: 'read_failed', key: '2020-03-03/read_failed' }]);
});

test('invalid or unfinished day rejected and empty day yields a zero report', async () => {
  const { worker, alerts } = fixture();
  for (const day of ['bad', '2020-02-30', new Date().toISOString().slice(0, 10), '9999-01-01']) {
    await assert.rejects(worker.run(day), RangeError);
  }
  const empty = await worker.run('2020-03-04');
  assert.equal(empty.net, 0n);
  assert.equal(empty.requests, 0n);
  assert.equal(empty.mismatches, 0n);
  assert.equal(alerts.size, 0);
});
