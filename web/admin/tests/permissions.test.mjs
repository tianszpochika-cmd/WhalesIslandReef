import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { test } from 'node:test';

const file = process.env.WIR_OPS_TEST_FILE;
if (!file) throw new Error('Set WIR_OPS_TEST_FILE to the private test accounts file from this server.');
const accounts = JSON.parse(await readFile(file, 'utf8'));
const origin = 'http://127.0.0.1:3221';

async function get(path, role, method = 'GET') {
  const headers = {};
  if (role) headers.authorization = 'Basic ' + Buffer.from(role + ':' + accounts[role]).toString('base64');
  const response = await fetch(origin + path, { headers, method, redirect: 'error', signal: AbortSignal.timeout(10000) });
  const body = await response.text();
  assert.ok(!body.includes(accounts.operator) && !body.includes(accounts.player), 'Credential in HTTP response');
  return { body, response };
}

test('operator HTML carries only synthetic samples; daily totals match billing rules', async () => {
  const { body, response } = await get('/', 'operator');
  assert.equal(response.status, 200);
  assert.match(response.headers.get('cache-control'), /no-store/);
  const data = JSON.parse(body.match(/<script id="__NEXT_DATA__"[^>]*>([^<]+)<\/script>/)[1]).props.pageProps;
  const entries = data.days['2026-12-25'];
  assert.equal(entries.length, 12);
  assert.equal(new Set(entries.map(item => item.id)).size, 12);
  assert.equal(entries.filter(item => item.status !== 200).length, 2);
  assert.equal(entries.filter(item => item.source === '云端').reduce((sum, entry) => sum + entry.tokens, 0), 7620);
  assert.equal(entries.reduce((sum, entry) => sum + entry.points, 0), 4);
  for (const row of Object.values(data.days).flat()) {
    if (row.source !== '云端') assert.equal(row.points, 0);
    if (row.status !== 200) assert.equal(row.tokens, 0);
  }
});

test('anonymous, player, role query and explicit downshift cannot access report rows', async () => {
  for (const [path, role] of [['/'], ['/?role=operator'], ['/', 'player'], ['/?role=operator', 'player'],
    ['/?preview=player', 'operator']]) {
    const { response, body } = await get(path, role);
    assert.equal(response.status, 403);
    assert.doesNotMatch(body, /R-2512|R-2601|7620|7,620|2026-12-25|"days":/);
    assert.match(body, /访问受限/);
  }
});

test('server-side Next data endpoint is also protected', async () => {
  const { body } = await get('/');
  const id = JSON.parse(body.match(/<script id="__NEXT_DATA__"[^>]*>([^<]+)<\/script>/)[1]).buildId;
  for (const role of [undefined, 'player']) {
    const denied = await get('/_next/data/' + id + '/index.json', role);
    assert.notEqual(denied.response.status, 200);
    assert.doesNotMatch(denied.body, /R-2512|2026-12-25|"days":/);
  }
});

test('challenge is opt-in and non-read methods are refused', async () => {
  const { response } = await get('/?login=1');
  assert.equal(response.status, 401);
  assert.match(response.headers.get('www-authenticate'), /^Basic /);
  for (const method of ['POST', 'PUT', 'DELETE']) assert.equal((await get('/', 'operator', method)).response.status, 405);
});
