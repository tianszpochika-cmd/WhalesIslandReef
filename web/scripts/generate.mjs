import { readFile, writeFile } from 'node:fs/promises';
import openapiTS, { astToString } from 'openapi-typescript';

const spec = new URL('../../contracts/openapi/v1.yaml', import.meta.url);
const target = new URL('../types/api.d.ts', import.meta.url);
// 默认值不改变 required，尤其是可省略的 action_args。
const nodes = await openapiTS(spec, { defaultNonNullable: false });
const source = '// 根据 contracts/openapi/v1.yaml 生成。请运行 npm run generate，禁止手改。\n'
  + astToString(nodes);
const normalized = source.replaceAll('\r\n', '\n');
if (process.argv.includes('--check')) {
  const existing = await readFile(target, 'utf8');
  if (existing.replaceAll('\r\n', '\n') !== normalized) {
    throw new Error('API 类型已漂移。请核对三端契约并重新生成。');
  }
  console.log('PASS generated types match the OpenAPI source');
} else {
  await writeFile(target, normalized.replaceAll('\n', '\r\n'), 'utf8');
}
