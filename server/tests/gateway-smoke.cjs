// 仅在手动启动对应本地模型后执行。输出合成样本的判定，不打印 JWT、原文或模型自由文本。
const assert = require('node:assert/strict');
const { randomUUID } = require('node:crypto');
const { parseArgs } = require('node:util');
const { startLab } = require('./gateway-lab.cjs');
const { LocalModel } = require('../dist/modules/gateway/local-model');
const { ChatContract } = require('../dist/modules/gateway/chat-contract');

async function run() {
  const { values } = parseArgs({ options: { backend: { type: 'string' }, model: { type: 'string' } } });
  assert.ok(['llama', 'ollama'].includes(values.backend), 'expected --backend llama or ollama');
  const model = new LocalModel(values.backend, values.model);
  const contract = new ChatContract();
  const records = [];
  const { app, connection } = await startLab({ model, observe: trace => records.push(trace) });
  try {
    const crew_id = 'crew_' + randomUUID().replaceAll('-', '');
    const persona_snapshot = '你是普通水手。已知事实：船长约定返港后把第一网鱼分给全船。';
    const cases = [
      ['memory', '你记得我承诺过什么吗？'],
      ['trim', '收主帆到一半。'],
      ['anchor', '现在起锚！'],
    ];
    for (const [name, player_input] of cases) {
      const response = await fetch(connection.url, {
        method: 'POST', headers: { authorization: 'Bearer ' + connection.token, 'content-type': 'application/json' },
        body: JSON.stringify({ crew_id, player_input, persona_snapshot }), signal: AbortSignal.timeout(22000),
      });
      assert.equal(response.status, 200);
      const reply = contract.parseReply(await response.text());
      assert.ok(reply, 'Invalid API response');
      const trace = records.at(-1);
      console.log(JSON.stringify({
        name, status: response.status, ...trace, valid: true,
        action: reply.action, args: reply.action_args ?? [],
        ...(name === 'memory' ? { mentionsFish: reply.speech.includes('鱼') } : {}),
      }));
      assert.equal(trace.outcome, 'model', 'fallback is not a successful real-model test');
    }
  } finally {
    await app.close();
  }
}

run().catch(error => {
  console.error('Local model smoke failed:', error.message);
  process.exitCode = 1;
});
