import { Module } from '@nestjs/common';
import { GatewayService } from './gateway.service';
import { Backend, LocalModel } from './local-model';

@Module({
  providers: [
    GatewayService,
    {
      provide: LocalModel,
      useFactory: () => new LocalModel((process.env.WIR_LOCAL_MODEL ?? 'offline') as Backend,
        process.env.WIR_MODEL_NAME),
    },
  ],
  exports: [GatewayService],
})
export class GatewayModule {}
