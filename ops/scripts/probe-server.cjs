// 此文件只复制到测试副本。直接启动已编译的 AppModule，限制监听范围和生命周期。
const assert = require('node:assert/strict');
const net = require('node:net');
const { NestFactory } = require('@nestjs/core');
const { AppModule } = require('./dist/app.module');

async function checkHealth() {
  const app = await NestFactory.create(AppModule, { logger: false, abortOnError: false });
  try {
    app.setGlobalPrefix('api/v1');
    await app.listen(0, '127.0.0.1');
    const url = await app.getUrl();
    const response = await fetch(url + '/api/v1/health', { signal: AbortSignal.timeout(5000) });
    const body = await response.json();
    assert.equal(response.status, 200);
    assert.equal(body.status, 'ok');
    console.log('NestJS', url, response.status, body.version);
  } finally {
    await app.close();
  }
}

// Redis 主机端探针只测回环映射与口令。后续业务客户端由各模块提供。
function checkRedis() {
  return new Promise((resolve, reject) => {
    const socket = net.createConnection(Number(process.env.WIR_CACHE_PORT), '127.0.0.1');
    socket.setTimeout(5000, () => socket.destroy(new Error('Redis timeout')));
    socket.on('error', reject);
    socket.setEncoding('utf8');
    let result = '';
    socket.on('data', chunk => {
      result += chunk;
      if (result.includes('-') || result.endsWith('+PONG\r\n')) socket.end();
    });
    socket.on('close', () => resolve(result));
    socket.write('AUTH ' + process.env.WIR_LAB_SECRET + '\r\nPING\r\n');
  });
}

async function run() {
  if (process.env.WIR_CACHE_PORT) {
    assert.equal(await checkRedis(), '+OK\r\n+PONG\r\n');
    console.log('Redis 127.0.0.1:' + process.env.WIR_CACHE_PORT, 'PONG');
  }
  await checkHealth();
}

run().catch(error => {
  console.error(error);
  process.exitCode = 1;
});
