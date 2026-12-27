using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Survival;

namespace Whalebone.Systems.Save
{
    /// <summary>仅 Upgraded 可以进入已升级航程。其余状态保留当前游戏对象。</summary>
    public enum SaveMigrationStatus { Failed, Upgraded, Changed, Blocked, BackupFailed }

    /// <summary>升级失败时仍可告知玩家已完成的恢复副本位置。</summary>
    public readonly struct SaveMigrationResult
    {
        /// <summary>最终结果。</summary>
        public SaveMigrationStatus Status { get; }
        /// <summary>已经校验并发布的旧版副本，未创建成功时为空。</summary>
        public string BackupPath { get; }
        /// <summary>新格式已提交且已发布到当前世界。</summary>
        public bool Succeeded => Status == SaveMigrationStatus.Upgraded;

        internal SaveMigrationResult(SaveMigrationStatus status, string backup)
        {
            Status = status;
            BackupPath = backup;
        }
    }

    public static partial class SaveSystem
    {
        private sealed class UpgradeAttempt
        {
            internal SavePreview Approved;
            internal SaveMigrationStatus Status = SaveMigrationStatus.Changed;
            internal string BackupPath;
        }

        /// <summary>无航行快照的已升级旧档，按相同的包装版本恢复物理船体载重。</summary>
        public static int GetCargoMassKg(ShipState ship)
        {
            if (ship == null) throw new ArgumentNullException(nameof(ship));
            var type = ShipTypeSeed.Find(ship.ShipTypeId) ?? throw new InvalidOperationException("未知船型");
            VesselLoading.CheckMass(ship.Cargo, RefitRules.Slots(type.Id,ship.Installed), null, ship.ShipTypeId,ship.Installed);
            int mass = 0;
            foreach (var item in ship.Cargo)
                mass = checked(mass + MarketRulesV1.Data[item.Key].Kilograms * item.Value);
            return mass;
        }

        private static SaveMigrationIssue CheckLegacy(SqliteDb db, Snapshot state)
        {
            var ship = state.Ship;
            var type = ShipTypeSeed.Find(ship.ShipTypeId);
            if (type == null || ship.ShipTypeId != "small_fishing") return SaveMigrationIssue.ShipType;
            // 装载由当前船型裁决。不能把旧版不同舱位、炮位或定员上限静默改为新规则。
            var limits = db.Query("SELECT cargo_max,cannon_max FROM ship_type_defs WHERE id=?", ship.ShipTypeId)[0];
            if (SaveJson.GetInt(limits, "cargo_max") != type.CargoMax ||
                SaveJson.GetInt(limits, "cannon_max") != type.CannonMax || ship.CrewCapacity != type.CrewMax)
                return SaveMigrationIssue.ShipType;
            if (state.Player.Money < 0 || ship.Hull < 0 || ship.HullMax != type.HullMax || ship.Hull > ship.HullMax ||
                ship.Cannons < 0 || ship.Cannons > type.CannonMax || ship.LoadedCount < 0 || ship.LoadedCount > ship.Cannons)
                return SaveMigrationIssue.Condition;
            foreach (var pair in ship.Cargo)
                if (!MarketRulesV1.Data.ContainsKey(pair.Key)) return SaveMigrationIssue.UnknownCargo;
            try
            {
                VesselLoading.CheckMass(ship.Cargo, type.CargoMax, state.Voyage?.Boat);
                return SaveMigrationIssue.None;
            }
            catch (Exception e) when (e is InvalidOperationException || e is OverflowException)
            {
                return SaveMigrationIssue.Load;
            }
        }

        // v1 只用玩家 ID 作版本。确认界面打开后需额外识别金额、船员或订单以外的普通存档编辑。
        private static string LegacyStamp(SqliteDb db, int version)
        {
            var data = new List<object>
            {
                version,
                db.Query("SELECT type,name,tbl_name,sql FROM sqlite_schema WHERE name NOT GLOB 'sqlite_*' ORDER BY name"),
                db.Query("SELECT * FROM players ORDER BY id"),
                db.Query("SELECT * FROM ships ORDER BY id"),
                db.Query("SELECT * FROM crew_agents ORDER BY id"),
                db.Query("SELECT * FROM trait_defs ORDER BY id"),
                db.Query("SELECT * FROM ship_type_defs ORDER BY id")
            };
            if (version == 2) data.Add(db.Query("SELECT * FROM save_revision ORDER BY player_id"));
            using var hash = SHA256.Create();
            return Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(SaveJson.Stringify(data))));
        }

        private static SavePreview Describe(SqliteDb db, Snapshot state)
        {
            int version = VersionOf(db);
            if (state == null) return new SavePreview(SaveStatus.Empty, version: version);
            bool legacy = version == 1 || version == 2;
            var conflict = state.Voyage?.ConflictingIslandId == null ? null : state.Voyage;
            var issue = conflict != null ? SaveMigrationIssue.NewShoreline :
                state.Voyage?.Mode == "shore" && state.Voyage.BerthId == null && state.Voyage.Skiff == null
                    ? SaveMigrationIssue.SeparatedFromShip :
                state.Ship.Provisions == null && !SupplyState.SupportsLegacy(state.Ship.Supplies)
                    ? SaveMigrationIssue.UnsupportedStores :
                legacy ? CheckLegacy(db, state) :
                state.Ship.ShipTypeId == "sloop" && state.Book?.Yard == null
                    ? SaveMigrationIssue.ShipType : SaveMigrationIssue.None;
            var status = issue == SaveMigrationIssue.None ? SaveStatus.Ready : SaveStatus.LegacyReadOnly;
            return new SavePreview(status, state.Player, state.Revision, version, issue,
                legacy ? LegacyStamp(db, version) : null, conflict);
        }

        // 在 BEGIN IMMEDIATE 持有源库写入保留锁、尚未写入任何页面时，从单独只读连接复制。
        // 不能对同一连接发起备份，否则其活动写事务会使 sqlite3_backup_step 返回 BUSY。
        private static void ProtectLegacy(SqliteDb db, Snapshot old, UpgradeAttempt attempt = null)
        {
            // 航行子快照 v1 也可能在当前 SQLite v3 中。先保护旧海图船位，再处理数据库版本。
            if (old?.Voyage?.ConflictingIslandId != null)
            {
                if (attempt != null) attempt.Status = SaveMigrationStatus.Blocked;
                throw new InvalidOperationException("旧船位与新增岛岸重叠，保留原存档");
            }
            if (old != null && old.Ship.Provisions == null && !SupplyState.SupportsLegacy(old.Ship.Supplies))
            {
                if (attempt != null) attempt.Status = SaveMigrationStatus.Blocked;
                throw new InvalidOperationException("旧版补给字段无法安全升级");
            }
            if (old == null || VersionOf(db) >= SchemaVersion)
            {
                if (attempt != null) throw new InvalidOperationException("旧存档已变化");
                return;
            }

            var fresh = Describe(db, old);
            if (attempt != null && !fresh.SameSource(attempt.Approved))
                throw new InvalidOperationException("旧存档已变化");
            if (!fresh.RequiresUpgrade)
            {
                if (attempt != null) attempt.Status = SaveMigrationStatus.Blocked;
                throw new InvalidOperationException("旧档不满足安全升级条件");
            }

            if (attempt != null) attempt.Status = SaveMigrationStatus.BackupFailed;
            string source = Path.GetFullPath(ResolveDbPath());
            string directory = Path.Combine(Path.GetDirectoryName(source), "Backups");
            string backup = CreateRecoveryCopy(source, directory);
            if (!fresh.SameSource(Inspect(backup))) throw new IOException("备份与当前旧档不一致");
            old.PassageBackup = true; // 同笔事务首写天气报价时沿用本次 v1/v2 备份。
            if (attempt != null)
            {
                attempt.BackupPath = backup;
                attempt.Status = SaveMigrationStatus.Failed;
            }
            if (PathStatus() != SaveStatus.Ready) throw new InvalidOperationException("旧档路径冲突");
        }

        /// <summary>以玩家刚确认的预览为准。先备份再事务升级，仅在提交后发布，失败时不切换当前世界。</summary>
        public static SaveMigrationResult UpgradeAndLoad(SavePreview confirmed)
        {
            if (confirmed == null || !confirmed.RequiresUpgrade)
                return new SaveMigrationResult(SaveMigrationStatus.Blocked, null);
            var attempt = new UpgradeAttempt { Approved = confirmed };
            try
            {
                if (PathStatus() != SaveStatus.Ready) return new SaveMigrationResult(attempt.Status, null);
                Snapshot state;
                using (var db = new SqliteDb(ResolveDbPath(), readOnly: true))
                {
                    db.Execute("BEGIN");
                    state = ReadSnapshot(db);
                    if (!Describe(db, state).SameSource(confirmed))
                        return new SaveMigrationResult(attempt.Status, null);
                }
                state.Revision = Persist(state, confirmed.Revision, false, upgrade: attempt);
                state.Publish();
                return new SaveMigrationResult(SaveMigrationStatus.Upgraded, attempt.BackupPath);
            }
            catch (Exception ex) when (IsReadError(ex))
            {
                return new SaveMigrationResult(attempt.Status, attempt.BackupPath);
            }
        }
    }
}
