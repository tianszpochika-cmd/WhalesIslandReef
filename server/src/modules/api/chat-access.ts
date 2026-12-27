import { Injectable, UnauthorizedException } from '@nestjs/common';
import type { ChatTrace } from '../gateway/gateway.service';

/** 由身份层返回当前会话，按船员授权和额度获取一次调用。必须在 finally 释放。 */
export interface ChatSession {
  reserve(crewId: string): (trace?: ChatTrace) => void;
}

/** A08-09/10 完成前正式服务拒绝所有请求。测试只在单独的 Nest 根模块替换该提供者。 */
@Injectable()
export class ChatAccess {
  authenticate(_authorization?: string): ChatSession {
    throw new UnauthorizedException();
  }
}
