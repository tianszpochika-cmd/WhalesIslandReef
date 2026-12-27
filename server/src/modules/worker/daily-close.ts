import type { DailyLedgerReport } from '../billing';

/** 告警接收方按日和原因覆盖同一告警，禁止向外部渠道发送账户或原始异常。 */
export interface LocalAlertSink {
  record(alert: { key: string; day: string; cause: 'read_failed' | 'mismatch' }): void;
}

/** 手动触发的日结作业。只读 billing 的公开汇总，不访问其表或计费写者。 */
export class DailyClose {
  constructor(private readonly report: Pick<DailyLedgerReport, 'read'>, private readonly alerts: LocalAlertSink) {}

  /** 仅处理已结束的 UTC 自然日，失败时向本地记录汇总告警并让调度方感知失败。 */
  async run(day: string) {
    if (!/^\d{4}-\d{2}-\d{2}$/.test(day) || day >= new Date().toISOString().slice(0, 10)) {
      throw new RangeError('Expected completed UTC day');
    }
    const result = await this.report.read(day).catch(error => {
      if (error instanceof RangeError) throw error;
      this.alerts.record({ day, key: day + '/read_failed', cause: 'read_failed' });
      throw new Error('Daily ledger unavailable');
    });
    if (result.mismatches) {
      this.alerts.record({ day, key: day + '/mismatch', cause: 'mismatch' });
    }
    return result;
  }
}
