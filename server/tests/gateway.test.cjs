const assert = require('node:assert/strict');
const { test } = require('node:test');
const { once } = require('node:events');
const { createServer } = require('node:http');
const { spawn } = require('node:child_process');
const { mkdtempSync, readFileSync, existsSync, writeFileSync, unlinkSync, rmdirSync } = require('node:fs');
const { tmpdir } = require('node:os');
const { join } = require('node:path');
const { setTimeout: sleep } = require('node:timers/promises');
const { NestFactory } = require('@nestjs/core');
const { AppModule } = require('../dist/app.module');
const { LocalModel, postLoopback } = require('../dist/modules/gateway/local-model');
const { startLab } = require('./gateway-lab.cjs');

const crew = 'crew_1234567890abcdef1234567890abcdef';
const request = { crew_id: crew, player_input: '请收主帆', persona_snapshot: '曾约定回港分鱼' };
const good = { speech: '我去看看帆索，船长。', emotion: 'neutral', affinity_change: 1,
  action: 'trim_sail', action_args: ['main', '0'] };
const bad = { ...good, affinity_change: 50 };
const envelope = (value, backend = 'llama') => {
  const message = { content: typeof value === 'string' ? value : JSON.stringify(value) };
  return JSON.stringify(backend === 'llama' ? { choices: [{ message }] } : { message });
};

// 只替换回环端口，HTTP 路径、请求体、解析、超时、取消和重试均走真实生产实现。
async function fixture(t, handle, options = {}) {
  const calls = [], traces = [];
  const upstream = createServer(async (req, res) => {
    const chunks = [];
    for await (const chunk of req) chunks.push(chunk);
    calls.push({ uri: req.url, headers: req.headers, body: JSON.parse(Buffer.concat(chunks).toString()) });
    handle(res, calls.length);
  });
  upstream.listen(0, '127.0.0.1');
  await once(upstream, 'listening');
  class TestModel extends LocalModel {
    post(path, body, signal) { return postLoopback(upstream.address().port, path, body, signal); }
  }
  const model = new TestModel(options.backend || 'llama', undefined, options.timeoutMs || 2500);
  const { app, connection } = await startLab({ model, crew, observe: trace => traces.push(trace), ...options });
  t.after(async () => {
    upstream.closeAllConnections();
    upstream.close();
    await app.close();
  });
  const call = (body = request, token = connection.token, signal) => fetch(connection.url, {
    method: 'POST', headers: { 'content-type': 'application/json', ...(token ? { authorization: 'Bearer ' + token } : {}) },
    body: JSON.stringify(body), signal: signal || AbortSignal.timeout(5000),
  });
  return { call, calls, traces, connection };
}

async function expectTemplate(response) {
  assert.equal(response.headers.get('X-WIR-Reply-Source'), 'template');
  assert.equal(response.status, 200);
  const value = await response.json();
  assert.deepEqual(value, { speech: '船长，风声太大，我没听清。', emotion: 'neutral', action: 'none', affinity_change: 0 });
}

for (const backend of ['llama', 'ollama']) {
  test(backend + ' validates real wire format and isolates role context', async t => {
    const { call, calls, traces, connection } = await fixture(t, res => res.end(envelope(good, backend)), { backend });
    const response = await call({ ...request, extra: 'never-send' });
    assert.equal(response.status, 200);
    assert.equal(response.headers.get('X-WIR-Reply-Source'), 'model');
    assert.deepEqual(await response.json(), good);
    const { uri, headers, body } = calls[0];
    assert.equal(uri, backend === 'llama' ? '/v1/chat/completions' : '/api/chat');
    assert.equal(headers.authorization, undefined);
    assert.equal(body.stream, false);
    assert.equal((body.format ?? body.response_format.json_schema.schema).title, 'AgentReply');
    assert.deepEqual(JSON.parse(body.messages[1].content), { input: request.player_input, context: request.persona_snapshot });
    assert.ok(!JSON.stringify(body).includes(connection.token));
    assert.ok(!JSON.stringify(body).includes('never-send'));
    assert.ok(!JSON.stringify(body).includes(crew));
    await call({ crew_id: crew, player_input: '出发' });
    assert.ok(!JSON.stringify(calls[1].body).includes(request.persona_snapshot));
    assert.deepEqual(traces.map(t => t.outcome), ['model', 'model']);
    assert.ok(!JSON.stringify(traces).includes(request.player_input));
  });
}

test('invalid +50 then valid retries once and charges one RPM slot', async t => {
  const { call, calls, traces } = await fixture(t, (res, n) => res.end(envelope(n === 1 ? bad : good)), { rpm: 1 });
  assert.deepEqual(await (await call()).json(), good);
  assert.equal((await call()).status, 429);
  assert.equal(calls.length, 2);
  assert.equal(traces.length, 1);
  assert.equal(traces[0].attempts, 2);
});

test('structured speech from the 7B incident is never promoted to a command', async t => {
  const malformed = { ...good, action: 'none', action_args: [], speech: 'trim_sail ["main","50"]' };
  const { call, calls, traces } = await fixture(t, res => res.end(envelope(malformed, 'ollama')), { backend: 'ollama' });
  await expectTemplate(await call());
  assert.equal(calls.length, 2);
  assert.equal(traces[0].outcome, 'invalid_speech');
});

test('blank, invisible, embedded JSON and action fragments discard the whole proposal', async t => {
  const fragments = [' \t\n', '\u200b\u200c', '{"action":"weigh_anchor"}', '船长，["main","50"]',
    'drop_anchor', 'ＳＴＥＥＲ（－１）', 'action=none', '报告：report("weather")', 'null'];
  const { call, calls, traces } = await fixture(t, (res, n) =>
    res.end(envelope({ ...good, speech: fragments[Math.floor((n - 1) / 2)] })));
  for (const _fragment of fragments) await expectTemplate(await call());
  assert.equal(calls.length, fragments.length * 2);
  assert.ok(traces.every(trace => trace.outcome === 'invalid_speech'));
});

test('retry may return natural speech with an independent action, never the first proposal', async t => {
  const second = { ...good, speech: 'Aye, Captain. I can steer.', action: 'steer', action_args: ['-1'] };
  const { call, calls, traces } = await fixture(t, (res, n) =>
    res.end(envelope(n === 1 ? { ...good, speech: 'trim_sail ["main","50"]' } : second)));
  assert.deepEqual(await (await call()).json(), second);
  assert.equal(calls.length, 2);
  assert.equal(traces[0].outcome, 'model');
  assert.match(calls[0].body.messages[0].content, /不得包含JSON/);
});

test('only the current role is sent; old orders and response language stay separate', async t => {
  const { call, calls } = await fixture(t, res => res.end(envelope(good)));
  const context = '你是法兰西领航员。旧言谈：抛锚。';
  await call({ ...request, player_input: 'What is your duty?', persona_snapshot: context });
  await call({ ...request, player_input: '你在船上负责什么？', persona_snapshot: '你是木匠。' });
  const system = calls[0].body.messages[0].content;
  assert.ok(system.includes('姓名、岗位') && !system.includes('老水手'));
  assert.ok(system.includes('brief English') && system.includes('简短中文'));
  assert.ok(!system.includes(context));
  assert.equal(JSON.parse(calls[0].body.messages[1].content).context, context);
  assert.ok(!JSON.stringify(calls[1]).includes('法兰西领航员'));
});

test('unavailable model falls back without executing a request in either language', async t => {
  const { call } = await fixture(t, () => {}, { backend: 'offline' });
  const value = await (await call({ ...request, player_input: 'Raise the anchor!' })).json();
  assert.match(value.speech, /Captain/);
  assert.equal(value.action, 'none');
  assert.equal(value.affinity_change, 0);
  await expectTemplate(await call({ ...request, player_input: '请报告当前航向' }));
});

for (const [name, reply, outcome, count] of [
  ['repeated +50', res => res.end(envelope(bad)), 'invalid', 2],
  ['broken envelope', res => res.end('not JSON'), 'invalid', 2],
  ['duplicate keys', res => res.end(envelope(JSON.stringify(good).replace('{', '{"speech":"x",'))), 'invalid', 2],
  ['wrong endpoint', res => res.writeHead(404).end(), 'http_404', 1],
  ['redirect refused', res => res.writeHead(302, { location: '/elsewhere' }).end(), 'http_302', 1],
  ['disconnect', res => res.destroy(), 'disconnected', 1],
  ['timeout', () => {}, 'timeout', 1],
  ['oversize', res => res.end('x'.repeat(132000)), 'oversize', 1],
  ['offline', () => {}, 'offline', 0],
]) {
  test(name + ' returns only a safe template', async t => {
    const { call, calls, traces } = await fixture(t, reply, {
      backend: name === 'offline' ? 'offline' : 'llama', timeoutMs: name === 'timeout' ? 150 : 2500,
    });
    await expectTemplate(await call());
    assert.equal(calls.length, count);
    assert.equal(traces[0].outcome, outcome);
  });
}

test('reject missing, bad, expired and foreign session before upstream', async t => {
  const a = await fixture(t, () => {});
  const b = await fixture(t, () => {}, { ttlSeconds: -1 });
  for (const invalid of [null, 'not-a-token', b.connection.token, a.connection.token + 'bad']) {
    assert.equal((await a.call(request, invalid)).status, 401);
  }
  assert.equal((await b.call()).status, 401);
  assert.equal((await a.call({ ...request, crew_id: 'crew_02' })).status, 403);
  assert.equal(a.calls.length + b.calls.length, 0);
});

test('schema and business input limits before upstream', async t => {
  const { call, calls } = await fixture(t, res => res.end(envelope(good)));
  for (const invalid of [{}, { crew_id: '' }, { player_input: '' }, { player_input: '  ' },
    { player_input: 'x'.repeat(513) }, { persona_snapshot: 'x'.repeat(4097) }, { persona_snapshot: null }]) {
    assert.equal((await call(Object.keys(invalid).length ? { ...request, ...invalid } : invalid)).status, 400);
  }
  assert.equal(calls.length, 0);
  assert.equal((await call({ ...request, player_input: '鱼'.repeat(512), persona_snapshot: '船'.repeat(4096) })).status, 200);
});

test('simulated entitlement denied returns 402', async t => {
  const { call, calls } = await fixture(t, () => {}, { funded: false });
  const denied = await call();
  assert.equal(denied.status, 402);
  assert.equal(denied.headers.get('X-WIR-Reply-Source'), null);
  assert.equal(calls.length, 0);
});

test('concurrent duplicate blocked, cancellation closes upstream and releases the slot', async t => {
  let sawClose = false;
  const { call, calls, traces } = await fixture(t, (response, n) => {
    if (n === 1) response.on('close', () => { sawClose = true; });
    else response.end(envelope(good));
  });
  const client = new AbortController();
  const waiting = call(request, undefined, client.signal);
  for (let i = 0; i < 100 && !calls.length; i++) await sleep(10);
  assert.equal(calls.length, 1);
  assert.equal((await call()).status, 429);
  client.abort();
  await assert.rejects(waiting, { name: 'AbortError' });
  for (let i = 0; i < 100 && !sawClose; i++) await sleep(10);
  assert.ok(sawClose);
  assert.equal(traces[0].outcome, 'cancelled');
  assert.deepEqual(await (await call()).json(), good);
  assert.equal(calls.length, 2);
});

test('production AppModule cannot use lab identity or opt into test assembly', async t => {
  const lab = await fixture(t, () => {});
  const app = await NestFactory.create(AppModule, { logger: false, abortOnError: false });
  t.after(() => app.close());
  app.setGlobalPrefix('api/v1');
  await app.listen(0, '127.0.0.1');
  const response = await fetch((await app.getUrl()) + '/api/v1/agent/chat', {
    method: 'POST', body: JSON.stringify(request),
    headers: { 'content-type': 'application/json', authorization: 'Bearer ' + lab.connection.token },
  });
  assert.equal(response.status, 401);
  assert.equal(response.headers.get('X-WIR-Reply-Source'), null);
  const previous = process.env.NODE_ENV;
  try {
    process.env.NODE_ENV = 'production';
    await assert.rejects(startLab({ model: new LocalModel('offline') }), /disabled/);
  } finally {
    if (previous === undefined) delete process.env.NODE_ENV;
    else process.env.NODE_ENV = previous;
  }
});

test('a model may legitimately say the fallback text without changing the source', async t => {
  const natural = { speech: '船长，风声太大，我没听清。', emotion: 'neutral', action: 'none', affinity_change: 0 };
  const { call } = await fixture(t, res => res.end(envelope(natural)));
  const response = await call();
  assert.equal(response.headers.get('X-WIR-Reply-Source'), 'model');
  assert.deepEqual(await response.json(), natural);
});

for (const backend of ['llama', 'ollama']) {
  test(backend + ' calibrates once without user data, JWT, telemetry or an RPM slot', async t => {
    const observations = [];
    const { call, calls, traces } = await fixture(t, res => res.end(envelope(good, backend)), {
      backend, warmup: true, rpm: 1, onWarmup: result => observations.push(result),
    });
    assert.equal(observations.length, 1);
    assert.equal(observations[0].status, 'ready');
    assert.equal(calls.length, 1);
    assert.equal(traces.length, 0);
    assert.equal(calls[0].headers.authorization, undefined);
    assert.deepEqual(JSON.parse(calls[0].body.messages[1].content), { context: '', input: '请向船长问好。' });
    const response = await call();
    assert.equal(response.status, 200);
    assert.equal(response.headers.get('X-WIR-Reply-Source'), 'model');
    assert.equal(calls[0].body.messages[0].content, calls[1].body.messages[0].content);
    assert.equal(traces.length, 1);
    assert.equal(calls.length, 2);
    const limit = await call();
    assert.equal(limit.status, 429);
    assert.equal(limit.headers.get('X-WIR-Reply-Source'), null);
  });
}

for (const [status, fail] of [['invalid', res => res.end('bad JSON')],
  ['timeout', () => {}], ['unavailable', res => res.destroy()]]) {
  test('warmup ' + status + ' is reported without changing the next request', async t => {
    let warmup;
    const { call, calls, traces } = await fixture(t, (res, n) => n === 1 ? fail(res) : res.end(envelope(good)), {
      warmup: true, warmupMs: 250, onWarmup: result => { warmup = result; },
    });
    assert.equal(warmup.status, status);
    assert.deepEqual(Object.keys(warmup).sort(), ['elapsedMs', 'status']);
    assert.equal(traces.length, 0);
    assert.equal(calls.length, 1);
    assert.deepEqual(await (await call()).json(), good);
    assert.equal(calls.length, 2);
    assert.equal(traces[0].attempts, 1);
  });
}

test('launch file, isolated JWT, private traces, marker shutdown and token removal', async t => {
  const folder = mkdtempSync(join(tmpdir(), 'wir-lab-test-'));
  const file = join(folder, 'gateway.json');
  const stop = join(folder, 'gateway.stop');
  const events = join(folder, 'gateway-events.jsonl');
  const child = spawn(process.execPath, [join(__dirname, 'gateway-lab.cjs'), '--evidence', folder,
    '--backend', 'offline', '--crew', crew, '--warmup'], { windowsHide: true, stdio: 'ignore' });
  const exited = once(child, 'exit');
  t.after(async () => {
    if (child.exitCode === null) child.kill();
    await exited;
    for (const name of [file, events, stop, join(folder, 'warmup.json')]) if (existsSync(name)) unlinkSync(name);
    rmdirSync(folder);
  });
  for (let i = 0; i < 500 && !existsSync(file) && child.exitCode === null; i++) await sleep(50);
  const { url, token, pid, expiresAt } = JSON.parse(readFileSync(file, 'utf8'));
  assert.equal(pid, child.pid);
  assert.deepEqual(JSON.parse(readFileSync(join(folder, 'warmup.json'), 'utf8')),
    { status: 'skipped', elapsedMs: 0 });
  assert.equal(existsSync(events), false);
  assert.match(url, /^http:\/\/127\.0\.0\.1:\d+\/api\/v1\/agent\/chat$/);
  assert.equal(token.split('.').length, 3);
  assert.ok(expiresAt > Date.now() && expiresAt <= Date.now() + 1200000);
  await expectTemplate(await fetch(url, {
    method: 'POST', body: JSON.stringify(request), signal: AbortSignal.timeout(5000),
    headers: { 'content-type': 'application/json', authorization: 'Bearer ' + token },
  }));
  const line = readFileSync(events, 'utf8');
  assert.equal(JSON.parse(line).outcome, 'offline');
  assert.ok(!line.includes(token) && !line.includes(request.player_input));
  writeFileSync(stop, '');
  // 凭据先撤回。进程还需等 HTTP 连接关闭，不能把 keep-alive 等待混入凭据撤回计时。
  for (let i = 0; i < 100 && existsSync(file); i++) await sleep(50);
  assert.equal(existsSync(file), false);
  for (let i = 0; i < 440 && child.exitCode === null; i++) await sleep(50);
  assert.equal(child.exitCode, 0);
});
