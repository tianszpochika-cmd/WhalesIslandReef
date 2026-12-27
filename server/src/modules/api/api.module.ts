import { Module } from '@nestjs/common';
import { GatewayModule } from '../gateway/gateway.module';
import { AgentController } from './agent.controller';
import { ChatAccess } from './chat-access';

@Module({
  imports: [GatewayModule],
  controllers: [AgentController],
  providers: [ChatAccess],
})
export class ApiModule {}
