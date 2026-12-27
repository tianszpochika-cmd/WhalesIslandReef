BEGIN;
CREATE TYPE "TransactionType" AS ENUM ('grant', 'purchase', 'consume', 'refund');

CREATE TYPE "UsageSource" AS ENUM ('local', 'template', 'cloud');

ALTER TABLE "users" ADD COLUMN     "tier" TEXT;

CREATE TABLE "quotas" (
    "tier" TEXT NOT NULL,
    "rpm_limit" INTEGER NOT NULL,
    "tpm_limit" INTEGER NOT NULL,
    "daily_points" BIGINT NOT NULL,
    "monthly_points" BIGINT NOT NULL,

    CONSTRAINT "quotas_pkey" PRIMARY KEY ("tier")
);

CREATE TABLE "wallets" (
    "user_id" UUID NOT NULL,
    "points_balance" BIGINT NOT NULL DEFAULT 0,
    "version" INTEGER NOT NULL DEFAULT 0,

    CONSTRAINT "wallets_pkey" PRIMARY KEY ("user_id")
);

CREATE TABLE "transactions" (
    "id" UUID NOT NULL DEFAULT gen_random_uuid(),
    "user_id" UUID NOT NULL,
    "type" "TransactionType" NOT NULL,
    "points" BIGINT NOT NULL,
    "ref_id" TEXT NOT NULL,
    "created_at" TIMESTAMPTZ(3) NOT NULL DEFAULT CURRENT_TIMESTAMP,

    CONSTRAINT "transactions_pkey" PRIMARY KEY ("id")
);

CREATE TABLE "usage_records" (
    "id" UUID NOT NULL DEFAULT gen_random_uuid(),
    "user_id" UUID NOT NULL,
    "request_id" TEXT NOT NULL,
    "source" "UsageSource" NOT NULL,
    "model" TEXT NOT NULL,
    "prompt_tokens" INTEGER NOT NULL,
    "completion_tokens" INTEGER NOT NULL,
    "cache_hit" BOOLEAN NOT NULL,
    "latency_ms" INTEGER NOT NULL,
    "points_deducted" BIGINT NOT NULL,
    "created_at" TIMESTAMPTZ(3) NOT NULL DEFAULT CURRENT_TIMESTAMP,

    CONSTRAINT "usage_records_pkey" PRIMARY KEY ("id")
);

CREATE INDEX "transactions_user_id_created_at_idx" ON "transactions"("user_id", "created_at");

CREATE UNIQUE INDEX "transactions_user_id_type_ref_id_key" ON "transactions"("user_id", "type", "ref_id");

CREATE INDEX "usage_records_user_id_created_at_idx" ON "usage_records"("user_id", "created_at");

CREATE UNIQUE INDEX "usage_records_user_id_request_id_key" ON "usage_records"("user_id", "request_id");

ALTER TABLE "users" ADD CONSTRAINT "users_tier_fkey" FOREIGN KEY ("tier") REFERENCES "quotas"("tier") ON DELETE RESTRICT ON UPDATE CASCADE;

ALTER TABLE "wallets" ADD CONSTRAINT "wallets_user_id_fkey" FOREIGN KEY ("user_id") REFERENCES "users"("id") ON DELETE RESTRICT ON UPDATE CASCADE;

ALTER TABLE "transactions" ADD CONSTRAINT "transactions_user_id_fkey" FOREIGN KEY ("user_id") REFERENCES "wallets"("user_id") ON DELETE RESTRICT ON UPDATE CASCADE;

ALTER TABLE "usage_records" ADD CONSTRAINT "usage_records_user_id_fkey" FOREIGN KEY ("user_id") REFERENCES "users"("id") ON DELETE RESTRICT ON UPDATE CASCADE;

-- Prisma schema 未表达的数据库约束，由升级及恢复测试验证。
ALTER TABLE "quotas"
  ADD CONSTRAINT "quotas_nonnegative" CHECK ("rpm_limit" >= 0 AND "tpm_limit" >= 0 AND "daily_points" >= 0 AND "monthly_points" >= 0);
ALTER TABLE "wallets"
  ADD CONSTRAINT "wallets_nonnegative" CHECK ("points_balance" >= 0 AND "version" >= 0);
ALTER TABLE "transactions"
  ADD CONSTRAINT "transactions_ref_present" CHECK (btrim("ref_id") <> ''),
  ADD CONSTRAINT "transactions_signed_points" CHECK (
    ("type" IN ('grant','purchase') AND "points" > 0) OR
    ("type" = 'consume' AND "points" < 0) OR
    ("type" = 'refund' AND "points" <> 0)
  );
ALTER TABLE "usage_records"
  ADD CONSTRAINT "usage_request_present" CHECK (btrim("request_id") <> ''),
  ADD CONSTRAINT "usage_nonnegative" CHECK ("prompt_tokens" >= 0 AND "completion_tokens" >= 0 AND "latency_ms" >= 0 AND "points_deducted" >= 0),
  ADD CONSTRAINT "usage_local_free" CHECK ("source" = 'cloud' OR "points_deducted" = 0);
COMMIT;
