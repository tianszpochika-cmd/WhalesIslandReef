import type { paths } from '../../types/api.js';

type Steam = paths['/auth/steam']['post'];
export type Ticket = Required<Steam['requestBody']['content']['application/json']>;
type Session = Steam['responses'][200]['content']['application/json'];
type Wallet = paths['/wallet']['get']['responses'][200]['content']['application/json'];
export type Summary = Required<Pick<Wallet, 'points_balance' | 'monthly_usage_tokens'>>;

export class ReadFailure extends Error {
  constructor(readonly reason: 'expired' | 'offline' | 'unavailable' | 'invalid' | 'forbidden') {
    super(reason);
  }
}

async function read(path: '/auth/steam' | '/wallet', init: RequestInit, signal: AbortSignal) {
  let response: Response;
  try {
    response = await fetch('/api/v1' + path, {
      ...init, credentials: 'omit', cache: 'no-store', redirect: 'error',
      signal: AbortSignal.any([signal, AbortSignal.timeout(10000)]),
    });
  } catch {
    throw new ReadFailure('offline');
  }
  if (response.status === 401) throw new ReadFailure('expired');
  if (response.status === 403) throw new ReadFailure('forbidden');
  if (response.status !== 200) throw new ReadFailure('unavailable');
  try {
    const data: unknown = await response.json();
    if (data && typeof data === 'object' && !Array.isArray(data)) return data;
  } catch { /* 只展示本地提示，不回显响应。 */ }
  throw new ReadFailure('invalid');
}

export async function login(ticket: Ticket, signal: AbortSignal): Promise<string> {
  const data: Session = await read('/auth/steam', {
    method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify(ticket),
  }, signal);
  if (typeof data.access_token !== 'string' || !data.access_token.trim()) throw new ReadFailure('invalid');
  return data.access_token;
}

function count(value: unknown): value is number {
  return typeof value === 'number' && Number.isSafeInteger(value) && value >= 0;
}

export async function wallet(token: string, signal: AbortSignal): Promise<Summary> {
  const data: Wallet = await read('/wallet', { headers: { authorization: 'Bearer ' + token } }, signal);
  const { points_balance, monthly_usage_tokens } = data;
  if (!count(points_balance) || !count(monthly_usage_tokens)) throw new ReadFailure('invalid');
  return { points_balance, monthly_usage_tokens };
}
