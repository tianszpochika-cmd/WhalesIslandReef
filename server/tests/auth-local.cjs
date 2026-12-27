const assert = require('node:assert/strict');
const { randomBytes, randomUUID } = require('node:crypto');
const { test, after } = require('node:test');
const { PrismaClient } = require('@prisma/client');
const { LocalIdentity, IdentityDenied } = require('../dist/modules/auth');

const url = new URL(process.env.DATABASE_URL);
assert.equal(url.hostname, '127.0.0.1');
assert.equal(url.username, 'wir');
assert.equal(url.pathname, '/wir_auth');
assert.match(process.env.WIR_LAB_SECRET || '', /^[0-9A-F]{64}$/);
assert.equal(url.password, process.env.WIR_LAB_SECRET);

const db = new PrismaClient();
const key = randomBytes(32);
const pending = new Map();
const steam = {
  async consume(ticket) {
    const identity = pending.get(ticket);
    pending.delete(ticket);
    return identity && identity.expires > Date.now() ? identity.steamId : null;
  },
};
const auth = new LocalIdentity(db, key, steam);
const ticket = (steamId, expires = Date.now() + 60000) => {
  const id = randomUUID();
  pending.set(id, { steamId, expires });
  return id;
};

async function create() {
  const email = randomUUID() + '@example.invalid';
  const password = randomBytes(24).toString('base64url');
  const user = await auth.register(email, password, '本地测试');
  return { user, email, password };
}

after(() => db.$disconnect());

test('normalized email, salted password, session hash and same-key restart', async () => {
  const { user, email, password } = await create();
  const token = await auth.emailLogin(' ' + email.toUpperCase() + ' ', password);
  assert.equal(await auth.verify(token, user), user);
  assert.equal(await new LocalIdentity(db, key, steam).verify(token), user);
  const record = await db.user.findUniqueOrThrow({ where: { id: user }, include: { sessions: true, wallet: true } });
  assert.equal(record.sessions.length, 1);
  assert.equal(record.wallet, null);
  assert.equal(record.tier, null);
  assert.ok(!record.passwordHash.includes(password));
  assert.ok(!record.sessions[0].tokenHash.includes(token));
  const another = await auth.register(randomUUID() + '@example.invalid', password, '第二人');
  const other = await db.user.findUniqueOrThrow({ where: { id: another } });
  assert.ok(other.passwordHash !== record.passwordHash);
  await assert.rejects(auth.register(email.toUpperCase(), password, '重名'), IdentityDenied);
});

test('missing user, wrong password, invalid input and disabled identity issue no session', async () => {
  const { user, email, password } = await create();
  await assert.rejects(auth.emailLogin(email, password + '!'), IdentityDenied);
  await assert.rejects(auth.emailLogin(randomUUID() + '@example.invalid', password), IdentityDenied);
  await assert.rejects(auth.emailLogin('not-mail', password), IdentityDenied);
  await assert.rejects(auth.register(email, '', '缺少口令'), IdentityDenied);
  await db.user.update({ where: { id: user }, data: { status: 'disabled' } });
  await assert.rejects(auth.emailLogin(email, password), IdentityDenied);
  assert.equal(await db.session.count({ where: { userId: user } }), 0);
});

test('wrong owner, key or malformed credential rejected; revoked access cannot replay', async () => {
  const { user, email, password } = await create();
  const token = await auth.emailLogin(email, password);
  await assert.rejects(auth.verify(token, randomUUID()), IdentityDenied);
  await assert.rejects(auth.verify('invalid'), IdentityDenied);
  await assert.rejects(new LocalIdentity(db, randomBytes(32), steam).verify(token), IdentityDenied);
  await db.session.updateMany({ where: { userId: user }, data: { revokedAt: new Date() } });
  await assert.rejects(auth.verify(token), IdentityDenied);
});

test('live JWT requires active user and unexpired persistent session', async () => {
  const { user, email, password } = await create();
  const token = await auth.emailLogin(email, password);
  await db.user.update({ where: { id: user }, data: { status: 'disabled' } });
  await assert.rejects(auth.verify(token), IdentityDenied);
  await db.user.update({ where: { id: user }, data: { status: 'active' } });
  await db.session.updateMany({ where: { userId: user }, data: {
    createdAt: new Date(Date.now() - 120000), expiresAt: new Date(Date.now() - 60000),
  } });
  await assert.rejects(auth.verify(token), IdentityDenied);
});

test('expired signed JWT rejected even if the corresponding session is still active', async () => {
  const { SignJWT } = await import('jose');
  const { createHash } = require('node:crypto');
  const { user } = await create();
  const jti = randomUUID();
  const now = Math.floor(Date.now() / 1000);
  const token = await new SignJWT({}).setProtectedHeader({ alg: 'HS256', typ: 'JWT' })
    .setIssuer('whales-island-reef-local').setAudience('whales-island-reef-gateway').setSubject(user)
    .setJti(jti).setIssuedAt(now - 300).setExpirationTime(now - 60).sign(key);
  await db.session.create({ data: { id: jti, userId: user, tokenHash: createHash('sha256').update(token).digest('hex'),
    expiresAt: new Date(Date.now() + 60000) } });
  await assert.rejects(auth.verify(token), IdentityDenied);
});

test('only bound simulated Steam identities succeed; concurrent ticket replay rejected', async () => {
  const { user } = await create();
  const steamId = 'synthetic-' + randomUUID();
  await db.steamLink.create({ data: { userId: user, steamId, displayName: '模拟用户' } });
  const single = ticket(steamId);
  const results = await Promise.allSettled([auth.steamLogin(single), auth.steamLogin(single)]);
  assert.equal(results.filter(entry => entry.status === 'fulfilled').length, 1);
  assert.equal(await auth.verify(results.find(entry => entry.status === 'fulfilled').value), user);
  await assert.rejects(auth.steamLogin(ticket(steamId, Date.now() - 1000)), IdentityDenied);
  await assert.rejects(auth.steamLogin(ticket('unlinked')), IdentityDenied);
  assert.equal(await db.session.count({ where: { userId: user } }), 1);
});
