import { createHash, timingSafeEqual } from 'node:crypto';

/** 只认本次本地进程随机分配的测试身份。未配置、过期和客户端自报角色均不授权。 */
export function identify(header?: string) {
  if (!header || header.length > 512) return 'guest';
  const digest = createHash('sha256').update(header).digest();
  for (const role of ['operator', 'player'] as const) {
    const expected = process.env['WIR_OPS_' + role.toUpperCase()];
    if (expected && /^[0-9a-f]{64}$/.test(expected) && timingSafeEqual(Buffer.from(expected, 'hex'), digest)) {
      return role;
    }
  }
  return 'guest';
}
