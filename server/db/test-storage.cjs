// 只允许脚本创建的回环库。生成客户端的读写验证与迁移、备份工具相互独立。
const assert = require('node:assert/strict');
const { PrismaClient } = require('@prisma/client');

function connect(database) {
  const url = new URL(process.env.DATABASE_URL);
  assert.equal(url.hostname, '127.0.0.1');
  assert.equal(url.pathname, '/wir_lab');
  assert.equal(url.username, 'wir');
  assert.match(process.env.WIR_LAB_SECRET || '', /^[0-9A-F]{64}$/);
  assert.equal(url.password, process.env.WIR_LAB_SECRET);
  url.pathname = '/' + database;
  return new PrismaClient({ datasourceUrl: url.href });
}

async function snapshot(db) {
  const models = ['user', 'steamLink', 'session', 'quota', 'wallet', 'transaction', 'usageRecord'];
  const rows = await Promise.all(models.map(model => db[model].findMany()));
  for (const [i, data] of rows.entries()) assert.equal(data.length, 1, models[i]);
  return rows.map(data => data[0]);
}

async function verifyConstraints(db, state) {
  const [user, link, session, quota, wallet, entry, usage] = state;
  assert.equal(user.nickname, '水手');
  assert.equal(user.tier, quota.tier);
  for (const row of [link, session, wallet, entry, usage]) assert.equal(row.userId, user.id);
  assert.equal(wallet.pointsBalance, 100n);
  assert.equal(wallet.pointsBalance, entry.points);
  assert.equal(usage.pointsDeducted, 0n);
  const where = { userId: user.id };
  const duplicate = { code: 'P2002' };
  await assert.rejects(db.transaction.create({ data: { ...entry, id: undefined } }), duplicate);
  await assert.rejects(db.usageRecord.create({ data: { ...usage, id: undefined } }), duplicate);
  await assert.rejects(db.wallet.create({ data: { userId: '00000000-0000-4000-8000-000000000099' } }), { code: 'P2003' });
  await assert.rejects(db.wallet.update({ where, data: { pointsBalance: -1n } }), /wallets_nonnegative/);
  await assert.rejects(db.usageRecord.update({ where: { id: usage.id }, data: { pointsDeducted: 1n } }), /usage_local_free/);
  // 在已改余额的事务中违反流水约束。事务回滚后所有表应与测试前相同。
  await assert.rejects(db.$transaction([
    db.wallet.update({ where, data: { pointsBalance: 99n, version: 2 } }),
    db.transaction.create({ data: { ...where, type: 'consume', points: 1n, refId: 'bad-sign' } }),
  ]), /transactions_signed_points/);
  assert.deepEqual(await snapshot(db), state);
}

async function run() {
  const current = connect('wir_lab');
  const upgraded = connect('wir_upgrade');
  const restored = connect('wir_restore');
  try {
    const oldUser = await upgraded.user.findFirstOrThrow();
    assert.equal(oldUser.nickname, 'before-ledger');
    assert.equal(oldUser.tier, null);
    assert.equal(await upgraded.wallet.count(), 0);
    console.log('Upgrade preserved existing account, no implicit wallet or quota');
    const state = await snapshot(current);
    assert.deepEqual(await snapshot(restored), state);
    console.log('Restart and restore: 7 tables identical after repeated seed');
    for (const db of [current, restored]) await verifyConstraints(db, state);
    console.log('Source and restore: 2 x 6 invalid writes rejected, atomic rollback confirmed');
  } finally {
    await Promise.all([current, upgraded, restored].map(db => db.$disconnect()));
  }
}

run().catch(error => {
  console.error(error);
  process.exitCode = 1;
});
