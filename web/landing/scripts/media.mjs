import { mkdir, readFile, writeFile } from 'node:fs/promises';
import { fileURLToPath } from 'node:url';
import { frames, evidence } from './frames.mjs';

const target = new URL('../public/media/', import.meta.url);

// 渲染器在 PNG 文本块里记入本机工程路径。只复制图像数据和显示所需的色彩块。
// 不解码像素、不重新压缩 IDAT，也不修改原始证据。
function publicPng(bytes, id) {
  const signature = Buffer.from('89504e470d0a1a0a', 'hex');
  if (!bytes.subarray(0, 8).equals(signature) || bytes.length < 33 ||
      bytes.readUInt32BE(16) * 9 !== bytes.readUInt32BE(20) * 16) {
    throw new Error('Expected a complete 16:9 PNG for ' + id);
  }
  const chunks = [signature];
  let hasPixels = false;
  for (let offset = 8; offset + 12 <= bytes.length;) {
    const type = bytes.toString('ascii', offset + 4, offset + 8);
    const end = offset + 12 + bytes.readUInt32BE(offset);
    if (end > bytes.length || (offset === 8 && type !== 'IHDR')) break;
    if (['IHDR', 'PLTE', 'tRNS', 'gAMA', 'cHRM', 'sRGB', 'IDAT', 'IEND'].includes(type)) {
      chunks.push(bytes.subarray(offset, end));
    }
    if (type === 'IDAT') hasPixels = true;
    if (type === 'IEND' && hasPixels) return Buffer.concat(chunks);
    offset = end;
  }
  throw new Error('Truncated image for ' + id);
}

await mkdir(target, { recursive: true });
for (const [id, name] of Object.entries(frames)) {
  const source = new URL(name, evidence);
  await writeFile(new URL(id + '.png', target), publicPng(await readFile(source), id));
}
console.log('Prepared', Object.keys(frames).length, 'frames in', fileURLToPath(target));
