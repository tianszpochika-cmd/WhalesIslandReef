import type { paths } from '../types/api.js';

type Chat = paths['/agent/chat']['post'];
type RequestBody = Chat['requestBody']['content']['application/json'];
type Reply = Chat['responses'][200]['content']['application/json'];
type ChatHeaders = Chat['responses'][200]['headers'];
const legacy: ChatHeaders = {};
const sourceModel: ChatHeaders = { 'X-WIR-Reply-Source': 'model' };
const sourceTemplate: ChatHeaders = { 'X-WIR-Reply-Source': 'template' };
// @ts-expect-error 不公开供应商和内部降级原因
const sourceProvider: ChatHeaders = { 'X-WIR-Reply-Source': 'ollama' };
// @ts-expect-error 返回来源不能写到回复正文里
const sourceInReply: Reply = { speech: '收到。', emotion: 'neutral', affinity_change: 0, action: 'none', source: 'model' };
type Steam = paths['/auth/steam']['post'];
type Email = paths['/auth/email']['post'];
type Wallet = paths['/wallet']['get']['responses'][200]['content']['application/json'];

// 测试只检查类型，运行时仍要严格校验 JSON、枚举与数值范围。
const request: RequestBody = { crew_id: 'crew_01', player_input: '风向如何？' };
const valid: Reply = { speech: '东风。', emotion: 'neutral', affinity_change: 0, action: 'none' };
const steer: Reply = { ...valid, action: 'steer', action_args: ['port'] };
const statuses: (keyof Chat['responses'])[] = [200, 402, 429];
const wallet: Wallet = { points_balance: 1, monthly_usage_tokens: 1, monthly_limit_tokens: 2 };
const steam: Steam['requestBody']['content']['application/json'] = { auth_ticket: 'synthetic' };
const token: Steam['responses'][200]['content']['application/json'] = { access_token: 'synthetic' };
const email: Email['requestBody']['content']['application/json'] = { email: 'sample@example.invalid' };

// 每个错误都须真实触发编译诊断。若类型放宽，未被使用的指令会让测试失败。
// @ts-expect-error 缺少 player_input
const missingInput: RequestBody = { crew_id: 'crew_01' };
// @ts-expect-error 缺少 crew_id
const missingCrew: RequestBody = { player_input: '起锚' };
// @ts-expect-error default 不能让 action 变成可选
const missingAction: Reply = { speech: '东风。', emotion: 'happy', affinity_change: 0 };
// @ts-expect-error 情绪必须来自枚举
const badEmotion: Reply = { ...valid, emotion: 'relaxed' };
// @ts-expect-error 参数只能为字符串
const badArgs: Reply = { ...valid, action_args: [2] };
// @ts-expect-error 余额是数值
const badWallet: Wallet = { points_balance: '1' };
// @ts-expect-error Steam 票据为字符串
const badTicket: Steam['requestBody']['content']['application/json'] = { auth_ticket: 42 };
