import { Injectable } from '@nestjs/common';
import { AgentReply, ChatContract, ChatRequest } from './chat-contract';
import { Backend, LocalModel } from './local-model';

/** 仅向服务端诊断，不返回给游戏，也不保留原始文本。 */
export interface ChatTrace {
  backend: Backend;
  attempts: number;
  outcome: string;
  elapsedMs: number;
}

// Schema 允许任意非空字符串。业务层只拒绝机器格式，不从台词推断、补写或执行动作。
function isDialogue(speech: string): boolean {
  const text = speech.normalize('NFKC').replace(/\p{Cf}/gu, '').trim();
  if (!/\p{L}/u.test(text) || /[{}\[\]\x60]/.test(text)) return false;
  if (/^(?:null|true|false|none|steer|report)$/i.test(text)) return false;
  if (/\b[a-z]+(?:_[a-z]+)+\b/i.test(text)) return false;
  if (/\b(?:speech|emotion|action)["']?\s*[:=]/i.test(text)) return false;
  return !/\b(?:steer|report)\s*[(=:]\s*(?:['"0-9+.-]|weather\b|ship\b)/i.test(text);
}

function fallbackText(input: string): string {
  // 离线时只根据本轮输入中的常见英语词作保守判断，不读取角色母语。
  const words = input.match(/[a-z]+/gi) ?? [];
  const english = words.length > (input.match(/\p{Script=Han}/gu)?.length ?? 0)
    && /\b(i|we|you|the|a|what|where|when|why|who|how|is|are|can|do|please|hello|hi|thanks|sail|sails|anchor|steer|report|stop|port|starboard|captain)\b/i.test(input);
  return JSON.stringify({
    speech: english ? 'I missed that in the wind, Captain.' : '船长，风声太大，我没听清。',
    emotion: 'neutral', action: 'none', affinity_change: 0,
  });
}

@Injectable()
export class GatewayService {
  private contract?: ChatContract;

  constructor(private readonly upstream: LocalModel) {}

  /** 纯健康探针构建不需要契约文件。已授权的首条请求必须加载真实契约。 */
  accepts(body: unknown): body is ChatRequest {
    this.contract ??= new ChatContract();
    return this.contract.acceptsRequest(body);
  }

  /** 全链路只在此处重试一次非法回复。超时、断线、非成功状态直接回退。 */
  async chat(input: ChatRequest, cancelled: AbortSignal, report: (trace: ChatTrace) => void): Promise<AgentReply> {
    const started = performance.now();
    const contract = this.contract ??= new ChatContract();
    const budget = AbortSignal.timeout(this.upstream.timeoutMs);
    const signal = AbortSignal.any([cancelled, budget]);
    let outcome = 'offline';
    let attempts = 0;
    try {
      cancelled.throwIfAborted();
      if (this.upstream.backend !== 'offline') {
        while (attempts < 2) {
          attempts++;
          let raw: string;
          try {
            raw = await this.upstream.complete(input, contract.replySchema, signal);
          } catch (error) {
            cancelled.throwIfAborted();
            const message = error instanceof Error ? error.message : '';
            outcome = budget.aborted ? 'timeout' : /^(http_\d{3}|oversize)$/.test(message) ? message : 'disconnected';
            break;
          }
          cancelled.throwIfAborted();
          if (budget.aborted) {
            outcome = 'timeout';
            break;
          }
          const reply = contract.parseReply(raw);
          if (reply && isDialogue(reply.speech)) {
            outcome = 'model';
            return reply;
          }
          outcome = reply ? 'invalid_speech' : 'invalid';
        }
      }
      const fallback = contract.parseReply(fallbackText(input.player_input));
      if (!fallback) throw new Error('AgentReply template no longer matches schema');
      return fallback;
    } finally {
      report({ backend: this.upstream.backend, attempts, outcome: cancelled.aborted ? 'cancelled' : outcome,
        elapsedMs: Math.round(performance.now() - started) });
    }
  }
}
