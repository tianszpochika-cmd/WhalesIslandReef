import type { paths } from '../types/api.js';

type Steam = paths['/auth/steam']['post'];
type Ticket = Steam['requestBody']['content']['application/json'];
type Session = Steam['responses'][200]['content']['application/json'];
type Wallet = paths['/wallet']['get']['responses'][200]['content']['application/json'];
type Chat = paths['/agent/chat']['post'];
type Request = Chat['requestBody']['content']['application/json'];
type Reply = Chat['responses'][200]['content']['application/json'];
type Source = Chat['responses'][200]['headers']['X-WIR-Reply-Source'];

// 只供本机一次性集成测试，使用现有生成类型。拒绝公网上游、重定向或其他路径。
function route(base: string, path: '/auth/steam' | '/wallet' | '/agent/chat') {
  if (!/^http:\/\/127\.0\.0\.1:[1-9]\d{0,4}\/api\/v1$/.test(base) ||
      new URL(base).href !== base) throw new Error('Invalid loopback test origin');
  return base + path;
}

const options = () => ({
  cache: 'no-store', credentials: 'omit', redirect: 'error', signal: AbortSignal.timeout(10000),
} as const);

export async function login(base: string, ticket: Ticket) {
  const response = await fetch(route(base, '/auth/steam'), {
    ...options(), method: 'POST', headers: { 'content-type': 'application/json' },
    body: JSON.stringify(ticket),
  });
  if (response.status !== 200) throw new Error('Test login refused');
  const session: Session = await response.json();
  if (!session.access_token || Object.keys(session).length !== 1) throw new Error('Unexpected session');
  return session.access_token;
}

export async function wallet(base: string, jwt: string): Promise<Wallet> {
  const res = await fetch(route(base, '/wallet'), {
    ...options(), headers: { authorization: 'Bearer ' + jwt },
  });
  if (res.status !== 200) throw new Error('Wallet unavailable');
  const row: Wallet = await res.json();
  if (!Number.isSafeInteger(row.points_balance) || !Number.isSafeInteger(row.monthly_usage_tokens) ||
      Object.keys(row).sort().join(',') !== 'monthly_usage_tokens,points_balance')
    throw new Error('Unexpected wallet');
  return row;
}

export async function chat(base: string, jwt: string, input: Request): Promise<{ reply: Reply; source: Source }> {
  const res = await fetch(route(base, '/agent/chat'), {
    ...options(), method: 'POST', body: JSON.stringify(input),
    headers: { authorization: 'Bearer ' + jwt, 'content-type': 'application/json' },
  });
  const source = res.headers.get('X-WIR-Reply-Source');
  if (res.status !== 200 || (source !== 'model' && source !== 'template')) throw new Error('No test reply');
  const reply: Reply = await res.json();
  return { reply, source };
}
