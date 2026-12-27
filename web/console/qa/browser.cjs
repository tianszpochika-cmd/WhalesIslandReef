'use strict';
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { chromium, webkit } = require('playwright');
const origin = 'http://127.0.0.1:3227';
if (!process.argv[2]) throw new Error('Pass a new evidence directory');
const out = path.resolve(process.argv[2]);
fs.mkdirSync(out, { recursive: false });
const result = { engines: [], checks: [], unexpected: [], evidence: [], traffic: [] };
const record = name => {
  result.checks.push(name);
  console.log('PASS', name);
};
const funded = '登录演示账户';
const empty = '体验新账户';

async function run(engine, width, height, id, deep) {
  const browser = await engine.launch({ headless: true });
  const config = { id, width, height, version: browser.version() };
  result.engines.push(config);
  const context = await browser.newContext({ locale: 'zh-CN', viewport: { width, height }, deviceScaleFactor: 1 });
  const page = await context.newPage();
  page.setDefaultTimeout(8000);
  let expected = false;
  page.on('pageerror', e => result.unexpected.push([id, 'runtime', e.name]));
  page.on('console', e => {
    if (e.type() === 'error' && !(expected && /Failed to load resource|net::ERR_|Internet connection/i.test(e.text())))
      result.unexpected.push([id, 'console', e.text().slice(0, 180).replace(/[\w-]{28,}/g, '[redacted]')]);
  });
  page.on('request', r => {
    const u = new URL(r.url());
    if (u.protocol === 'data:') return;
    if (u.origin !== origin || u.search) result.unexpected.push([id, 'unexpected origin or query']);
    if (u.pathname.startsWith('/api/')) {
      if (!['/api/v1/auth/steam', '/api/v1/wallet'].includes(u.pathname)) result.unexpected.push([id, 'unknown API']);
      if (r.method() === 'POST') {
        if (Object.keys(r.postDataJSON()).join() !== 'auth_ticket') result.unexpected.push([id, 'wrong ticket schema']);
      }
    }
  });
  page.on('response', r => {
    const url = new URL(r.url());
    if (!expected && r.status() >= 400) result.unexpected.push([id, 'HTTP', r.status(), url.pathname]);
    if (url.pathname.startsWith('/api/')) result.traffic.push([id, url.pathname, r.status(), expected]);
  });
  const button = name => page.getByRole('button', { name, exact: true });
  const snap = async name => {
    const file = id + '-' + name + '.png';
    const size = await page.evaluate(() => ({
      width: innerWidth, height: innerHeight, scrollWidth: document.documentElement.scrollWidth,
      fullHeight: document.documentElement.scrollHeight,
      imageOK: document.images.length === 1 && document.images[0].naturalWidth > 0,
      clipped: [...document.querySelectorAll('header,main,.metric,dd,button,h1')].some(el => el.scrollWidth > el.clientWidth + 1),
    }));
    assert.ok(size.imageOK && !size.clipped && size.scrollWidth <= size.width, 'Layout overflow or image failure ' + file);
    await page.screenshot({ path: path.join(out, file), fullPage: true });
    result.evidence.push({ file, ...size });
    console.log('SCREEN', file);
  };
  const state = async (a, b) => {
    await page.locator('dl[aria-busy=false]').waitFor();
    assert.deepEqual(await page.locator('.value').allTextContents(), [a, b]);
  };
  const dashboard = async kind => {
    const response = await page.goto(origin + '/', { waitUntil: 'networkidle' });
    assert.equal(response.status(), 200);
    assert.match(response.headers()['cache-control'], /no-store/);
    if (kind === funded) await snap('login');
    const started = Date.now();
    await button(kind).click();
    await state(...(kind === funded ? ['5','16'] : ['0','0']));
    assert.equal(await page.evaluate(() => localStorage.length + sessionStorage.length + document.cookie.length), 0);
    assert.equal((await context.cookies()).length, 0);
    assert.equal(page.url(), origin + '/');
    assert.doesNotMatch(await page.locator('body').innerText(), /退款|订单|充值|限额|[a-z0-9]{30,}/);
    return started;
  };
  const refresh = async name => {
    const response = page.waitForResponse(origin + '/api/v1/wallet');
    await button(name).click();
    return (await response).status();
  };
  try {
    await dashboard(funded);
    await snap('summary');
    assert.equal(await refresh('更新'), 200);
    await state('5', '16');
    record(id + ' genuine login, wallet, update, no persistent credentials');
    await button('退出').click();
    await button(funded).waitFor();
    assert.equal(await page.locator('.metric').count(), 0);
    await button(empty).click();
    await state('0', '0');
    await page.getByText('本月还没有云端用量。').waitFor();
    await snap('empty');
    record(id + ' logout, clean new wallet, no charge');
    if (!deep) return;

    const wallet = '**/api/v1/wallet';
    let release;
    let gate = new Promise(done => { release = done; });
    await page.route(wallet, async route => { await gate; await route.continue(); }, { times: 1 });
    await button('更新').click();
    await button('读取中…').waitFor();
    assert.equal(await button('读取中…').isDisabled(), true);
    assert.deepEqual(await page.locator('.value').allTextContents(), ['—','—']);
    await snap('loading');
    release();
    await state('0','0');
    record(id + ' pending read clears old values, prevents duplicate calls');

    expected = true;
    await context.setOffline(true);
    await button('更新').click();
    await page.getByRole('alert').filter({ hasText: '无法连接' }).waitFor();
    await state('—','—');
    await snap('offline');
    await context.setOffline(false);
    expected = false;
    assert.equal(await refresh('重试'), 200);
    await state('0','0');
    record(id + ' browser offline, retry with genuine summary');

    for (const [status, message, kind] of [[503,'不可用','service-error'],[200,'不完整','invalid'],[403,'无权','denied']]) {
      expected = true;
      await page.route(wallet, route => route.fulfill({ status, json: { internal: 'do-not-render' } }), { times: 1 });
      assert.equal(await refresh('更新'), status);
      await page.getByRole('alert').filter({ hasText: message }).waitFor();
      assert.ok(!(await page.locator('body').innerText()).includes('do-not-render'));
      await snap(kind);
      expected = false;
      if (status !== 403) {
        await state('—', '—');
        assert.equal(await refresh('重试'), 200);
        await state('0','0');
      } else {
        assert.equal(await page.locator('.metric').count(), 0);
      }
      record(id + ' simulated HTTP ' + status + ' ' + kind);
    }

    await button('重新登录').click();
    await button(funded).waitFor();
    const began = Date.now();
    await button(funded).click();
    await state('5','16');
    expected = true;
    const max = Date.now() + 30000;
    let code = 0;
    while (Date.now() < max) {
      await new Promise(resolve => setTimeout(resolve, 1500));
      code = await refresh('更新');
      if (code === 401) break;
      await state('5','16');
    }
    assert.equal(code, 401);
    await page.getByRole('alert').filter({ hasText: '登录已过期' }).waitFor();
    assert.equal(await page.locator('.metric').count(), 0);
    await snap('expired');
    expected = false;
    config.elapsedTo401ms = Date.now() - began;
    await button('重新登录').click();
    await button(funded).waitFor();
    await button(funded).click();
    await state('5','16');
    record(id + ' real database session expiry, 401 clears values, fresh login');
    await page.route(wallet, route => route.fulfill({ json: { points_balance: Number.MAX_SAFE_INTEGER, monthly_usage_tokens: Number.MAX_SAFE_INTEGER } }), { times: 1 });
    await refresh('更新');
    const largest = Number.MAX_SAFE_INTEGER.toLocaleString('zh-CN');
    await state(largest, largest);
    await page.setViewportSize({ width: 320, height: 640 });
    await snap('max-count-320');
    record(id + ' injected max safe integers at 320px');
  } finally {
    await context.close();
    await browser.close();
  }
}

(async () => {
  try {
    await run(chromium, 1440, 900, 'desktop', true);
    await run(chromium, 390, 844, 'mobile', false);
    await run(webkit, 768, 1024, 'webkit', false);
    assert.deepEqual(result.unexpected, []);
    result.ok = true;
  } catch (e) {
    result.ok = false;
    console.error(e.name, e.message.slice(0, 450));
    process.exitCode = 1;
  } finally {
    fs.writeFileSync(path.join(out, 'browser.json'), JSON.stringify(result, null, 2) + '\n');
  }
})();
