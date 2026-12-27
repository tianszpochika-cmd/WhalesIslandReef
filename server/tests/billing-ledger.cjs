// 只能连接测试脚本分配的随机回环测试库。所有账号和供应商用量均为合成数据。
const assert = require('node:assert/strict');
const { test, after } = require('node:test');
const { randomUUID } = require('node:crypto');
const { PrismaClient } = require('@prisma/client');
const { WalletLedger } = require('../dist/modules/billing');

const url = new URL(process.env.DATABASE_URL);
assert.equal(url.hostname, '127.0.0.1');
assert.equal(url.username, 'wir');
assert.equal(url.pathname, '/wir_billing');
assert.match(process.env.WIR_LAB_SECRET || '', /^[0-9A-F]{64}$/);
assert.equal(url.password, process.env.WIR_LAB_SECRET);
const db = new PrismaClient();
const second = new PrismaClient();
const ledger = new WalletLedger(db);
const other = new WalletLedger(second);
after(() => Promise.all([db.$disconnect(), second.$disconnect()]));

async function account(limits = {}, tier = randomUUID(), status = 'active') {
  await db.quota.create({ data: {
    tier, rpmLimit: 20, tpmLimit: 100000, dailyPoints: 100, monthlyPoints: 1000, ...limits,
  } });
  const { id } = await db.user.create({ data: { nickname: '合成水手', tier, status } });
  await db.wallet.create({ data: { userId: id } });
  return id;
}

function mockOrder(user, ref, plan = 'small') {
  const points = { small: 500n, medium: 2000n, large: 6000n }[plan];
  return ledger.creditPurchase(user, ref, points);
}

function usage(requestId, source = 'cloud') {
  return { requestId, source, model: 'synthetic', promptTokens: 30, completionTokens: 10, latencyMs: 100, cacheHit: false };
}

async function reconcile(user) {
  const wallet = await db.wallet.findUniqueOrThrow({ where: { userId: user } });
  const rows = await db.transaction.findMany({ where: { userId: user } });
  const records = await db.usageRecord.findMany({ where: { userId: user } });
  assert.equal(wallet.version, rows.length);
  assert.equal(wallet.pointsBalance, rows.reduce((amount, entry) => amount + entry.points, 0n));
  const charges = rows.filter(row => row.type === 'consume');
  assert.equal(charges.length, records.filter(row => row.pointsDeducted > 0n).length);
  for (const charge of charges) {
    const record = records.find(usage => usage.requestId === charge.refId);
    assert.equal(record.source, 'cloud');
    assert.equal(record.pointsDeducted, -charge.points);
  }
}

test('simulated receipt and usage replays from two connections post exactly once', async () => {
  const user = await account();
  const purchases = await Promise.all([mockOrder(user, 'order'), other.creditPurchase(user, 'order', 500n)]);
  assert.equal(purchases.filter(item => !item.replay).length, 1);
  await assert.rejects(mockOrder(user, 'order', 'medium'), { code: 'conflict' });
  const records = await Promise.all(Array.from({ length: 8 }, (_, i) =>
    (i % 2 ? other : ledger).record(user, usage('turn'))));
  assert.equal(records.filter(item => !item.replay).length, 1);
  assert.equal((await ledger.summary(user)).balance, 499n);
  assert.equal((await ledger.summary(user)).requests, 1n);
  await assert.rejects(ledger.record(user, usage('turn', 'local')), { code: 'conflict' });
  await reconcile(user);
});

test('same IDs belong to different users, template and local cost zero', async () => {
  const user = await account(), another = await account();
  await mockOrder(user, 'same', 'medium');
  await ledger.record(user, usage('turn'));
  await other.record(another, usage('turn', 'local'));
  await ledger.record(another, usage('fallback', 'template'));
  const free = await ledger.summary(another);
  assert.equal(free.balance, 0n);
  assert.equal(free.monthCloudTokens, 0n);
  assert.equal(free.version, 0);
  assert.equal((await ledger.summary(user)).monthCloudTokens, 40n);
  assert.equal((await ledger.summary(user)).balance, 1999n);
  await assert.rejects(ledger.refund(another, 'purchase', 'same'), { code: 'missing' });
  await reconcile(user);
  await reconcile(another);
});

test('insufficient balance rejects concurrent debits without overdraft', async () => {
  const user = await account();
  await ledger.creditPurchase(user, 'one', 1n);
  const charges = await Promise.allSettled([ledger.record(user, usage('first')), other.record(user, usage('second'))]);
  assert.equal(charges.filter(item => item.status === 'fulfilled').length, 1);
  assert.equal(charges.find(item => item.status === 'rejected').reason.code, 'insufficient');
  assert.equal((await ledger.summary(user)).balance, 0n);
  await reconcile(user);
});

test('refund references original movement, replay cannot credit twice or overdraw', async () => {
  const user = await account();
  await mockOrder(user, 'same');
  await ledger.record(user, usage('same'));
  await assert.rejects(ledger.refund(user, 'purchase', 'same'), { code: 'insufficient' });
  const refunds = await Promise.all([ledger.refund(user, 'consume', 'same'), other.refund(user, 'consume', 'same')]);
  assert.equal(refunds.filter(item => !item.replay).length, 1);
  assert.equal((await ledger.record(user, usage('same'))).replay, true);
  assert.equal((await ledger.summary(user)).balance, 500n);
  await ledger.refund(user, 'purchase', 'same');
  assert.equal((await other.refund(user, 'purchase', 'same')).replay, true);
  assert.equal((await ledger.summary(user)).balance, 0n);
  await reconcile(user);
});

for (const [name, limits, code] of [
  ['RPM', { rpmLimit: 1 }, 'rate'],
  ['TPM', { tpmLimit: 40 }, 'rate'],
  ['daily', { dailyPoints: 1 }, 'quota'],
  ['monthly', { monthlyPoints: 1 }, 'quota'],
]) {
  test(name + ' boundary rejects second request and preserves replay', async () => {
    const user = await account(limits);
    await mockOrder(user, 'quota');
    await ledger.record(user, usage('accepted'));
    assert.equal((await ledger.record(user, usage('accepted'))).replay, true);
    await assert.rejects(ledger.record(user, usage('denied')), { code });
    if (code === 'quota') {
      assert.equal((await ledger.record(user, usage('free', 'local'))).charged, 0n);
    }
    assert.equal((await ledger.summary(user)).balance, 499n);
    await reconcile(user);
  });
}

test('disabled and missing account, demo cloud, malformed usage and zero credit rejected', async () => {
  const inactive = await account({}, 'inactive', 'disabled');
  const demo = await account({}, 'demo');
  await assert.rejects(ledger.summary(inactive), { code: 'unauthorized' });
  await assert.rejects(ledger.summary(randomUUID()), { code: 'unauthorized' });
  await assert.rejects(ledger.record(demo, usage('agent')), { code: 'unauthorized' });
  await assert.rejects(ledger.record(demo, { ...usage('invalid'), promptTokens: -1 }), { code: 'invalid' });
  await assert.rejects(ledger.record(demo, { ...usage('invalid'), completionTokens: 2.5 }), { code: 'invalid' });
  await assert.rejects(ledger.creditPurchase(demo, 'bad', 0n), { code: 'invalid' });
  assert.equal((await ledger.record(demo, usage('agent', 'template'))).charged, 0n);
  await reconcile(demo);
});

test('rolling and UTC windows expire without forgetting a past request ID', async () => {
  const user = await account({ rpmLimit: 1, tpmLimit: 40, dailyPoints: 1, monthlyPoints: 1 });
  await mockOrder(user, 'window');
  await ledger.record(user, usage('past'));
  await db.$executeRaw`UPDATE usage_records SET created_at = now() - interval '2 months' WHERE user_id = ${user}::uuid`;
  const empty = await ledger.summary(user);
  assert.equal(empty.requests, 0n);
  assert.equal(empty.tokens, 0n);
  assert.equal(empty.monthCloudTokens, 0n);
  assert.equal(empty.dayPoints, 0n);
  assert.equal(empty.monthPoints, 0n);
  assert.equal((await other.record(user, usage('past'))).replay, true);
  await other.record(user, usage('current'));
  assert.equal((await ledger.summary(user)).balance, 498n);
  await reconcile(user);
});

test('BIGINT boundary preserves exact points without number conversion', async () => {
  const user = await account();
  const max = 9223372036854775807n;
  await ledger.creditPurchase(user, 'maximum', max);
  await assert.rejects(ledger.creditPurchase(user, 'overflow', 1n), { code: 'invalid' });
  assert.equal((await ledger.summary(user)).balance, max);
  await ledger.refund(user, 'purchase', 'maximum');
  assert.equal((await ledger.summary(user)).balance, 0n);
  await reconcile(user);
});

test('failed final usage insert rolls back balance, wallet version and movement before retry', async () => {
  const user = await account();
  await mockOrder(user, 'order', 'large');
  const before = await ledger.summary(user);
  await db.$executeRaw`ALTER TABLE usage_records ADD CONSTRAINT lab_write_fault CHECK (request_id <> 'inject-failure')`;
  await assert.rejects(ledger.record(user, usage('inject-failure')), /lab_write_fault/);
  assert.deepEqual(await ledger.summary(user), before);
  await reconcile(user);
  await db.$executeRaw`ALTER TABLE usage_records DROP CONSTRAINT lab_write_fault`;
  await ledger.record(user, usage('inject-failure'));
  assert.equal((await ledger.summary(user)).balance, 5999n);
  await reconcile(user);
});
