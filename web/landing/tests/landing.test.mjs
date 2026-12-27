import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { frames, evidence } from '../scripts/frames.mjs';

// 只测试已经启动的本机预览。重定向应显式报错，不能抓取外部页面。
const load = async path => {
  const response = await fetch('http://127.0.0.1:3217' + path, {
    redirect: 'error', signal: AbortSignal.timeout(10000),
  });
  assert.equal(response.status, 200);
  return response;
};

for (const [language, headings] of Object.entries({
  'zh-CN': ['鲸骨航线', '航海玩法', '游戏画面', '开发进度'],
  en: ['Whalebone', 'Gameplay', 'Gallery', 'Development'],
})) {
  test(language + ' static routes and public launch status', async () => {
    for (const [index, section] of ['', '/voyage', '/gallery', '/progress'].entries()) {
      const path = (language === 'en' ? '/en' : '') + section;
      const html = await (await load(path || '/')).text();
      assert.ok(html.includes('lang="' + language + '"'));
      assert.ok(html.includes('<h1>' + headings[index] + '</h1>'));
      assert.doesNotMatch(html, /<a [^>]*\bdownload|WIR_SESSION_JWT|[A-Z]:\\Users\\/i);
      if (section === '/progress') assert.ok(html.includes(language === 'en' ? 'No public download' : '暂无公开下载'));
    }
  });
}

function imageData(bytes, publicFile) {
  const data = [];
  for (let i = 8; i + 12 <= bytes.length;) {
    const len = bytes.readUInt32BE(i);
    const type = bytes.toString('ascii', i + 4, i + 8);
    if (publicFile) assert.ok(['IHDR', 'IDAT', 'IEND', 'PLTE', 'tRNS', 'gAMA', 'cHRM', 'sRGB'].includes(type));
    if (type === 'IDAT') data.push(bytes.subarray(i + 8, i + 8 + len));
    i += 12 + len;
    if (type === 'IEND') {
      assert.equal(i, bytes.length);
      assert.ok(data.length);
      return Buffer.concat(data);
    }
  }
  assert.fail('Incomplete PNG');
}

for (const [id, source] of Object.entries(frames)) {
  test(id + ' has original image data and no private metadata', async () => {
    const bytes = Buffer.from(await (await load('/media/' + id + '.png')).arrayBuffer());
    const original = await readFile(new URL(source, evidence));
    assert.ok(imageData(bytes, true).equals(imageData(original, false)));
  });
}
