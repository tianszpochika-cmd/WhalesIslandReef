import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import Ajv from 'ajv';
import { visit } from 'jsonc-parser';
import { parse } from 'yaml';

/** 只供服务内部在契约验证后使用，不替代 OpenAPI 和回复 Schema。 */
export interface ChatRequest {
  crew_id: string;
  player_input: string;
  persona_snapshot?: string;
}

export interface AgentReply {
  speech: string;
  emotion: string;
  affinity_change: number;
  action: string;
  action_args?: string[];
}

// 不能让 1e-999 或小数末尾的非零位在 JSON.parse 后被舍入为合法整数。
function exactInteger(token: string): boolean {
  const [mantissa, exponent = '0'] = token.toLowerCase().split('e');
  const [whole, fraction = ''] = mantissa.split('.');
  const digits = (whole + fraction).replace(/^-?0*/, '');
  if (!digits) return true;
  const trailing = digits.length - digits.replace(/0+$/, '').length;
  return trailing + Number(exponent) >= fraction.length;
}

/** 测试和实际接收边界共享同一套验证器，加载失败不允许降级为宽松解析。 */
export class ChatContract {
  private readonly ajv = new Ajv({ strict: true });
  readonly replySchema: object;
  readonly acceptsRequest;
  private readonly validReply;

  constructor() {
    const contracts = resolve(__dirname, '../../../../contracts');
    const doc = parse(readFileSync(resolve(contracts, 'openapi/v1.yaml'), 'utf8'));
    const chat = doc.paths['/agent/chat'].post;
    const ref = chat.responses[200].content['application/json'].schema.$ref;
    const file = resolve(contracts, 'openapi', ref);
    if (file !== resolve(contracts, 'agent-reply.schema.json')) throw new Error('Invalid AgentReply reference');
    this.replySchema = JSON.parse(readFileSync(file, 'utf8'));
    this.validReply = this.ajv.compile<AgentReply>(this.replySchema);
    this.acceptsRequest = this.ajv.compile<ChatRequest>(chat.requestBody.content['application/json'].schema);
  }

  /** 先保留词法信息拒绝重复键、非整数，再核对字段、范围和枚举。 */
  parseReply(raw: string): AgentReply | null {
    if (typeof raw !== 'string' || !raw || raw.length > 16384) return null;
    const keys: Set<string>[] = [];
    let clean = true;
    try {
      const parsed: unknown = JSON.parse(raw);
      // 先判结构，避免在任意深度的未知容器上递归遍历。
      if (!this.validReply(parsed)) return null;
      visit(raw, {
        onObjectBegin: () => { keys.push(new Set()); },
        onObjectEnd: () => { keys.pop(); },
        onObjectProperty(key) {
          const current = keys[keys.length - 1];
          if (current.has(key)) clean = false;
          current.add(key);
        },
        onLiteralValue(value, start, length) {
          if (typeof value === 'number' && !exactInteger(raw.slice(start, start + length))) clean = false;
        },
        onError: () => { clean = false; },
      }, { disallowComments: true });
      if (!clean || [parsed.speech, parsed.action, ...(parsed.action_args ?? [])]
        .some(text => /[\uD800-\uDFFF]/u.test(text))) return null;
      return parsed;
    } catch (error) {
      if (error instanceof SyntaxError || error instanceof RangeError) return null;
      throw error;
    }
  }
}
