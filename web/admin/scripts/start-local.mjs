import { execFileSync } from 'node:child_process';
import { createHash, randomBytes } from 'node:crypto';
import { createServer } from 'node:http';
import { closeSync, existsSync, mkdtempSync, openSync, unlinkSync, writeFileSync } from 'node:fs';
import { once } from 'node:events';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import next from 'next';

// 单独端口、随机的进程级测试身份。只将摘要交给服务端渲染代码。
const host = '127.0.0.1';
const port = 3221;
const roles = ['operator', 'player'];
const accounts = Object.fromEntries(roles.map(role => [role, randomBytes(24).toString('base64url')]));
for (const role of roles) {
  const header = 'Basic ' + Buffer.from(role + ':' + accounts[role]).toString('base64');
  process.env['WIR_OPS_' + role.toUpperCase()] = createHash('sha256').update(header).digest('hex');
}

const app = next({ dev: false, hostname: host, port });
await app.prepare();
const handle = app.getRequestHandler();
const server = createServer((req, res) => {
  if (req.headers.host !== host + ':' + port) return res.writeHead(403).end();
  if (req.method !== 'GET' && req.method !== 'HEAD') return res.writeHead(405, { Allow: 'GET, HEAD' }).end();
  res.setHeader('Referrer-Policy', 'no-referrer');
  res.setHeader('X-Frame-Options', 'DENY');
  return handle(req, res);
});
server.listen(port, host);
await once(server, 'listening');

const root = mkdtempSync(join(tmpdir(), 'wir-ops-'));
const file = join(root, 'accounts.json');
const stop = join(root, 'stop');
// 设置权限后再写随机口令，永不带入页面、日志、查询参数或构建包。
closeSync(openSync(file, 'wx', 0o600));
try {
  if (process.platform === 'win32') {
    const run = (exe, args) => execFileSync(join(process.env.SystemRoot, 'System32', exe), args,
      { windowsHide: true, encoding: 'utf8' });
    const sid = run('whoami.exe', ['/user', '/fo', 'csv', '/nh']).match(/S-\d+(?:-\d+)+/)?.[0];
    if (!sid) throw new Error('Cannot identify the current local user');
    run('icacls.exe', [file, '/inheritance:r', '/grant:r', '*' + sid + ':F']);
  }
  writeFileSync(file, JSON.stringify(accounts));
} catch (error) {
  server.close();
  unlinkSync(file);
  throw error;
}
console.log('Local demo at http://127.0.0.1:3221');
console.log('Private test accounts file', file);
let closing = false;
async function shutdown() {
  if (closing) return;
  closing = true;
  clearInterval(watch);
  if (existsSync(file)) unlinkSync(file);
  server.close();
  await app.close();
}
const watch = setInterval(() => { if (existsSync(stop)) void shutdown(); }, 500);
process.once('SIGTERM', shutdown);
process.once('SIGINT', shutdown);
