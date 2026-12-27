'use strict';
const { test } = require('node:test');
const assert = require('node:assert/strict');
const { readFileSync } = require('node:fs');
const { join } = require('node:path');
const ts = require('typescript');

// 与 Next 相同的 TypeScript 源文件。离线运行，不生成 JS 文件。
const source = readFileSync(join(__dirname, '../ui/client.ts'), 'utf8');
const js = ts.transpileModule(source, { compilerOptions: { target: ts.ScriptTarget.ES2022, module: ts.ModuleKind.CommonJS } });
function client(fetch) {
  const api = {};
  new Function('exports', 'fetch', js.outputText)(api, fetch);
  return api;
}
const signal = new AbortController().signal;
const summary = { points_balance: 5, monthly_usage_tokens: 16 };

test('演示登录与钱包只用契约字段、同源相对地址，忽略额度', async () => {
  const calls = [];
  const api = client(async (path, init) => {
    calls.push({ path, init });
    return Response.json(calls.length === 1 ? { access_token: 'synthetic' } : { ...summary, monthly_limit_tokens: 19 });
  });
  const token = await api.login({ auth_ticket: 'example' }, signal);
  assert.deepEqual(await api.wallet(token, signal), summary);
  assert.deepEqual(calls.map(x => x.path), ['/api/v1/auth/steam', '/api/v1/wallet']);
  assert.deepEqual(JSON.parse(calls[0].init.body), { auth_ticket: 'example' });
  assert.equal(calls[1].init.headers.authorization, 'Bearer synthetic');
  assert.ok(calls.every(x => x.init.credentials === 'omit' && x.init.cache === 'no-store' && x.init.redirect === 'error'));
});

test('缺字段、负数、超出安全整数或格式错误时禁止补零', async () => {
  for (const data of [null, {}, { ...summary, points_balance: -1 }, { ...summary, monthly_usage_tokens: 1e20 },
      { ...summary, monthly_usage_tokens: 0.1 }, { ...summary, points_balance: '0' }]) {
    const api = client(async () => Response.json(data));
    await assert.rejects(api.wallet('synthetic', signal), { reason: 'invalid' });
    await assert.rejects(api.login({ auth_ticket: 'example' }, signal), { reason: 'invalid' });
  }
  const zero = { points_balance: 0, monthly_usage_tokens: 0 };
  assert.deepEqual(await client(async () => Response.json(zero)).wallet('synthetic', signal), zero);
});

test('拒绝、过期、断网和服务故障分别处理，不回显返回内容', async () => {
  for (const [status, reason] of [[401, 'expired'], [403, 'forbidden'], [503, 'unavailable'], [0, 'offline']]) {
    const api = client(async () => { if (!status) throw new Error('hidden'); return new Response('hidden', { status }); });
    await assert.rejects(api.wallet('synthetic', signal), { reason, message: reason });
  }
});
