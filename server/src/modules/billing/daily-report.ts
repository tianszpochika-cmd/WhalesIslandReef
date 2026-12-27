interface Query {
  $queryRaw<T>(sql: TemplateStringsArray, ...params: unknown[]): Promise<T>;
}

interface Totals {
  requests: bigint;
  local: bigint;
  template: bigint;
  cloud: bigint;
  cloudTokens: string;
  pointsDeducted: string;
  movements: bigint;
  granted: string;
  purchased: string;
  consumed: string;
  refunds: string;
  mismatches: bigint;
}

/** 单条只读语句在一致的数据库快照内计算 UTC 日账。不会补扣或修改钱包。 */
export class DailyLedgerReport {
  constructor(private readonly db: Query) {}

  /** 汇总使用半开区间。消费配对跨日查询，以免午夜同一事务的相邻两条语句被误报。 */
  async read(day: string) {
    const begin = new Date(day + 'T00:00:00.000Z');
    if (!/^\d{4}-\d{2}-\d{2}$/.test(day) || !Number.isFinite(begin.getTime())
      || begin.toISOString().slice(0, 10) !== day) throw new RangeError('Invalid UTC day');
    const end = new Date(begin.getTime() + 86400000);
    const [row] = await this.db.$queryRaw<Totals[]>`
      WITH movements AS (
        SELECT * FROM transactions WHERE created_at >= ${begin} AND created_at < ${end}
      ), turns AS (
        SELECT * FROM usage_records WHERE created_at >= ${begin} AND created_at < ${end}
      ), ledger AS (
        SELECT count(*) AS movements,
          coalesce(sum(points) FILTER (WHERE type = 'grant'), 0)::text AS granted,
          coalesce(sum(points) FILTER (WHERE type = 'purchase'), 0)::text AS purchased,
          coalesce(-sum(points) FILTER (WHERE type = 'consume'), 0)::text AS consumed,
          coalesce(sum(points) FILTER (WHERE type = 'refund'), 0)::text AS refunds
        FROM movements
      ), usage AS (
        SELECT count(*) AS requests,
          count(*) FILTER (WHERE source = 'local') AS local,
          count(*) FILTER (WHERE source = 'template') AS template,
          count(*) FILTER (WHERE source = 'cloud') AS cloud,
          coalesce(sum(prompt_tokens::bigint + completion_tokens) FILTER (WHERE source = 'cloud'), 0)::text AS "cloudTokens",
          coalesce(sum(points_deducted), 0)::text AS "pointsDeducted"
        FROM turns
      ), unmatched AS (
        SELECT t.id FROM movements t LEFT JOIN usage_records u
          ON t.user_id = u.user_id AND t.ref_id = u.request_id
        WHERE t.type = 'consume' AND (u.id IS NULL OR t.points::numeric + u.points_deducted <> 0)
        UNION ALL
        SELECT u.id FROM turns u LEFT JOIN transactions t
          ON t.user_id = u.user_id AND t.ref_id = u.request_id AND t.type = 'consume'
        WHERE u.points_deducted > 0 AND t.id IS NULL
      )
      SELECT ledger.*, usage.*, (SELECT count(*) FROM unmatched) AS mismatches FROM ledger CROSS JOIN usage`;
    // 跨多个钱包汇总可能超过单行 BIGINT 范围，保留 PostgreSQL numeric 的整数精度。
    const granted = BigInt(row.granted), purchased = BigInt(row.purchased);
    const consumed = BigInt(row.consumed), refunds = BigInt(row.refunds);
    return {
      ...row, day, granted, purchased, consumed, refunds,
      pointsDeducted: BigInt(row.pointsDeducted), cloudTokens: BigInt(row.cloudTokens),
      net: granted + purchased - consumed + refunds,
    };
  }
}
