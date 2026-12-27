import { BadRequestException, Body, Controller, Headers, HttpCode, Post, Res } from '@nestjs/common';
import type { Response } from 'express';
import { ChatTrace, GatewayService } from '../gateway/gateway.service';
import { ChatAccess } from './chat-access';

@Controller('agent')
export class AgentController {
  constructor(private readonly gateway: GatewayService, private readonly access: ChatAccess) {}

  /** 返回完整的 AgentReply，断开时取消上游等待并释放并发名额。 */
  @Post('chat')
  @HttpCode(200)
  async chat(@Headers('authorization') authorization: string | undefined, @Body() body: unknown,
    @Res({ passthrough: true }) response: Response) {
    const session = this.access.authenticate(authorization);
    if (!this.gateway.accepts(body) || !body.player_input.trim() || !body.crew_id.trim()
      || body.player_input.length > 512 || (body.persona_snapshot?.length ?? 0) > 4096
      || body.crew_id.length > 96) throw new BadRequestException();
    const release = session.reserve(body.crew_id);
    const cancelled = new AbortController();
    const close = () => cancelled.abort();
    let trace: ChatTrace | undefined;
    response.once('close', close);
    try {
      if (response.destroyed) close();
      const reply = await this.gateway.chat(body, cancelled.signal, result => { trace = result; });
      // 只公布是否降级。上游、内部失败原因、凭据和用量都不属于此头。
      if (!cancelled.signal.aborted && !response.destroyed) {
        response.setHeader('X-WIR-Reply-Source', trace?.outcome === 'model' ? 'model' : 'template');
      }
      return reply;
    } catch (error) {
      if (!cancelled.signal.aborted) throw error;
      return;
    } finally {
      response.off('close', close);
      release(trace);
    }
  }
}
