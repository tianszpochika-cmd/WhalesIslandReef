import { Module } from '@nestjs/common';
import { HealthModule } from './modules/health/health.module';
import { AuthModule } from './modules/auth/auth.module';
import { BillingModule } from './modules/billing/billing.module';
import { ApiModule } from './modules/api/api.module';
import { WorkerModule } from './modules/worker/worker.module';

@Module({
  imports: [HealthModule, AuthModule, BillingModule, ApiModule, WorkerModule],
})
export class AppModule {}
