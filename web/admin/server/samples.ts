import type { paths } from '../../types/api';

type Responses = paths['/agent/chat']['post']['responses'];
type Origin = NonNullable<Responses[200]['headers']['X-WIR-Reply-Source']>;

// 全部是服务器内部示例，不对应新的 HTTP 数据结构。拒绝的请求没有可计量的推理结果。
export type Sample = {
  id: string;
  time: string;
  source: '本机' | '云端' | '模板' | '未调用';
  status: Extract<keyof Responses, 200 | 402 | 429>;
  origin: Origin | null;
  tokens: number;
  points: number;
};

type Entry = [string, string, Sample['source'], number, Sample['status']?];

const rows: Record<string, Entry[]> = {
  '2026-12-24': [],
  '2026-12-25': [
    ['21:48:12', 'R-2512', '本机', 426],
    ['20:36:57', 'R-2511', '云端', 3240],
    ['19:22:09', 'R-2510', '模板', 0],
    ['17:07:33', 'R-2509', '未调用', 0, 429],
    ['15:41:20', 'R-2508', '本机', 815],
    ['14:18:06', 'R-2507', '未调用', 0, 402],
    ['13:42:26', 'R-2506', '云端', 1680],
    ['12:05:33', 'R-2505', '本机', 722],
    ['10:11:02', 'R-2504', '本机', 488],
    ['09:12:55', 'R-2503', '云端', 1260],
    ['03:45:00', 'R-2502', '云端', 1440],
    ['01:58:35', 'R-2501', '本机', 513],
  ],
  '2026-12-26': [
    ['09:56:31', 'R-2605', '云端', 1750],
    ['08:45:10', 'R-2604', '本机', 641],
    ['07:22:39', 'R-2603', '模板', 0],
    ['05:02:45', 'R-2602', '本机', 550],
    ['02:12:14', 'R-2601', '未调用', 0, 429],
  ],
};

/** 只在服务端确认运营身份后生成，玩家响应不携带示例明细。 */
export function syntheticDays(): Record<string, Sample[]> {
  return Object.fromEntries(Object.entries(rows).map(([day, entries]) => [
    day,
    entries.map(([time, id, source, tokens, status = 200]): Sample => ({
      id, time, status, source, tokens,
      origin: status !== 200 ? null : source === '模板' ? 'template' : 'model',
      points: source === '云端' && status === 200 ? 1 : 0,
    })),
  ]));
}
