// A08-03 仅检查契约与语料。此脚本不启动 NestJS，不模拟生产鉴权和额度。
const assert = require('node:assert/strict');
const { readFileSync } = require('node:fs');
const { resolve, dirname } = require('node:path');
const { ChatContract } = require('../dist/modules/gateway/chat-contract');
const YAML = require('yaml');

const root = resolve(__dirname, '../..');
const read = path => readFileSync(path, 'utf8');
const spec = resolve(root, 'contracts/openapi/v1.yaml');
const doc = YAML.parse(read(spec));
const chat = doc.paths['/agent/chat'].post;
const samples = name => JSON.parse(read(resolve(root, 'tools/contract-check', name + '.json')));
assert.deepEqual(chat.security, [{ bearerAuth: [] }]);
assert.deepEqual(doc.components.securitySchemes.bearerAuth,
  { type: 'http', scheme: 'bearer', bearerFormat: 'JWT' });
assert.equal(chat.requestBody.required, true);
for (const status of [200, 402, 429]) assert.ok(chat.responses[status]?.description, String(status));
const source = chat.responses[200].headers['X-WIR-Reply-Source'];
assert.equal(source.required, false);
assert.deepEqual(source.schema, { type: 'string', enum: ['model', 'template'] });
for (const code of [402, 429]) assert.equal(chat.responses[code].headers?.['X-WIR-Reply-Source'], undefined);
const ref = chat.responses[200].content['application/json'].schema.$ref;
const schemaPath = resolve(dirname(spec), ref);
assert.equal(schemaPath, resolve(root, 'contracts/agent-reply.schema.json'));

const validator = new ChatContract();

for (const name of ['requests', 'replies']) {
  const items = samples(name);
  assert.ok(items.some(item => item.valid) && items.some(item => !item.valid));
  for (const item of items) {
    const accepted = name === 'requests' ? validator.acceptsRequest(item.body) : validator.parseReply(item.raw) !== null;
    assert.equal(accepted, item.valid, item.name);
  }
  console.log(name, items.length + '/' + items.length);
}
console.log('PASS bearerAuth JWT, 200/402/429, external AgentReply');
