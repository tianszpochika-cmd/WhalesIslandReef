-- 仅在脚本创建的回归库内使用。无可用口令、真实票据或生产配额。
BEGIN;
DO $$
BEGIN
  IF current_database() <> 'wir_lab' OR current_user <> 'wir' THEN
    RAISE EXCEPTION 'Expected isolated lab database';
  END IF;
END $$;

INSERT INTO quotas (tier, rpm_limit, tpm_limit, daily_points, monthly_points)
  VALUES ('lab', 20, 100000, 100, 1000)
  ON CONFLICT (tier) DO NOTHING;
INSERT INTO users (id, email, nickname, status, tier)
  VALUES ('00000000-0000-4000-8000-000000000001', 'sailor@example.invalid', '水手', 'disabled', 'lab')
  ON CONFLICT (id) DO NOTHING;
INSERT INTO steam_links (user_id, steam_id, display_name)
  VALUES ('00000000-0000-4000-8000-000000000001', 'lab-link', 'Sailor')
  ON CONFLICT (user_id) DO NOTHING;
INSERT INTO sessions (user_id, token_hash, created_at, expires_at, revoked_at)
  VALUES ('00000000-0000-4000-8000-000000000001', 'invalid-fixture', '2020-01-01 00:00Z', '2020-01-03 00:00Z', '2020-01-02 00:00Z')
  ON CONFLICT (token_hash) DO NOTHING;
INSERT INTO wallets (user_id, points_balance, version)
  VALUES ('00000000-0000-4000-8000-000000000001', 100, 1)
  ON CONFLICT (user_id) DO NOTHING;
INSERT INTO transactions (user_id, type, points, ref_id)
  VALUES ('00000000-0000-4000-8000-000000000001', 'grant', 100, 'lab-grant')
  ON CONFLICT (user_id, type, ref_id) DO NOTHING;
INSERT INTO usage_records (user_id, request_id, source, model, prompt_tokens, completion_tokens,
                           cache_hit, latency_ms, points_deducted)
  VALUES ('00000000-0000-4000-8000-000000000001', 'lab-turn', 'local', 'synthetic', 31, 7, false, 9, 0)
  ON CONFLICT (user_id, request_id) DO NOTHING;
COMMIT;
