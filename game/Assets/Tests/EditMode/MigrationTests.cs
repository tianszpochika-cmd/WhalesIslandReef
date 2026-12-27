using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Whalebone.Systems.Crew;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;

namespace Save.Tests
{
    /// <summary>只创建隔离数据库。老版本、失败与冲突均由测试副本模拟。</summary>
#if !UNITY_5_3_OR_NEWER
    [NonParallelizable]
#endif
    public sealed class MigrationTests
    {
        private string _file, _dir;
        private string Backups => Path.Combine(_dir, "Backups");

        [SetUp]
        public void Begin()
        {
            _dir = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "wir-upgrade-" + Guid.NewGuid().ToString("N")));
            _file = Path.Combine(_dir, "save.db");
            SaveSystem.DbPath = _file;
            SaveSystem.LegacyDbPath = null;
            Assert.AreEqual(_file, Path.GetFullPath(SaveSystem.ResolveDbPath()));
            Assert.IsFalse(File.Exists(_file));
            GameState.Reset();
            SaveSystem.NewGame(new NewGameParams { CaptainName = "归航" });
        }

        [TearDown]
        public void End()
        {
            GameState.Reset();
            SaveSystem.DbPath = null;
            SaveSystem.LegacyDbPath = null;
            if (Directory.Exists(Backups))
            {
                foreach (var file in Directory.GetFiles(Backups)) File.Delete(file);
                Directory.Delete(Backups);
            }
            if (Directory.Exists(_dir))
            {
                foreach (var file in Directory.GetFiles(_dir)) File.Delete(file);
                Directory.Delete(_dir);
            }
        }

        private void Sql(string sql)
        {
            using var db = new SqliteDb(_file);
            db.Execute(sql);
        }

        private void Legacy(int version)
        {
            Sql("DROP TABLE asset_postings; DROP TABLE trade_receipts; DROP TABLE market_state; PRAGMA user_version=2;");
            if (version == 1)
                Sql(@"DROP TABLE save_revision; PRAGMA user_version=1;
                    UPDATE crew_agents SET memory_json='{""summary"":"""",""events"":[]}';");
        }

        private static long Query(string file, string sql)
        {
            using var db = new SqliteDb(file, readOnly: true);
            return (long)db.Query(sql).Single().Values.Single();
        }

        private static long Version(string file) => Query(file, "PRAGMA user_version");

        private void AssertBlocked(SaveMigrationIssue reason)
        {
            var before = File.ReadAllBytes(_file);
            var preview = SaveSystem.Preview();
            Assert.AreEqual(SaveStatus.LegacyReadOnly, preview.Status);
            Assert.AreEqual("归航", preview.Captain);
            Assert.AreEqual(reason, preview.MigrationIssue);
            Assert.IsFalse(preview.RequiresUpgrade);
            Assert.IsFalse(SaveSystem.LoadCurrent(preview));
            Assert.AreEqual(SaveMigrationStatus.Blocked, SaveSystem.UpgradeAndLoad(preview).Status);
            Assert.IsTrue(SaveSystem.Load()); // 保持旧接口只读预览，任何改写均须拒绝。
            Assert.Throws<InvalidOperationException>(SaveSystem.Save);
            Assert.Throws<InvalidOperationException>(SaveSystem.EnsureSchemaAndSeed);
            Assert.Throws<InvalidOperationException>(() => SaveSystem.NewGame(new NewGameParams()));
            Assert.Throws<InvalidOperationException>(() => SaveSystem.NewGame(new NewGameParams
                { ConfirmedRevision = preview.Revision }));
            Assert.Throws<InvalidOperationException>(() => SaveSystem.NewGame(new NewGameParams
                { CaptainName = "不得覆盖", ConfirmedRevision = preview.Revision, ConfirmedLegacy = preview }));
            CollectionAssert.AreEqual(before, File.ReadAllBytes(_file));
            Assert.IsFalse(Directory.Exists(Backups));
        }

        [Test]
        public void Migration_V1BacksUpBeforePublish()
        {
            Legacy(1);
            var p = SaveSystem.Preview();
            Assert.IsTrue(p.RequiresUpgrade);
            Assert.AreEqual(1, p.Version);
            Assert.IsFalse(SaveSystem.LoadCurrent(p));
            Assert.IsFalse(Directory.Exists(Backups));
            Directory.CreateDirectory(Backups);
            string previous = Path.Combine(Backups, "previous.db");
            File.WriteAllText(previous, "keep");
            var result = SaveSystem.UpgradeAndLoad(p);
            Assert.IsTrue(result.Succeeded);
            Assert.AreEqual("keep", File.ReadAllText(previous));
            Assert.AreEqual(Backups, Path.GetDirectoryName(result.BackupPath));
            Assert.AreEqual(1, Version(result.BackupPath));
            Assert.IsTrue(p.SameSource(SaveSystem.Inspect(result.BackupPath)));
            Assert.AreEqual(3, Version(_file));
            Assert.AreEqual("归航", GameState.CurrentPlayer.Name);
            Assert.IsFalse(SaveSystem.Preview().RequiresUpgrade);
            Assert.AreEqual(1, Query(_file, "SELECT COUNT(*) FROM market_state"));
        }

        [Test]
        public void Migration_V2KeepsCargoAndCrew()
        {
            var second = CrewMember.Create("second", "小船员", "lookout", "spa");
            second.Memory.RecordEvent("promise", "修补渔网", .9f);
            GameState.CurrentShip.CrewIds.Add(second.Id);
            GameState.PublishCrew(new[] { second });
            SaveSystem.Save();
            Legacy(2);
            Sql(@"UPDATE players SET money=777;
                UPDATE ships SET cargo_json='{""sugar"":10}',hull=42;");
            var p = SaveSystem.Preview();
            Assert.AreEqual(2, p.Version);
            Assert.IsTrue(p.RequiresUpgrade);
            var result = SaveSystem.UpgradeAndLoad(p);
            Assert.IsTrue(result.Succeeded);
            Assert.AreEqual(2, Version(result.BackupPath));
            Assert.AreEqual(3, Version(_file));
            Assert.AreEqual(777, GameState.CurrentPlayer.Money);
            Assert.AreEqual(42, GameState.CurrentShip.Hull);
            Assert.AreEqual(180, SaveSystem.GetCargoMassKg(GameState.CurrentShip));
            Assert.IsNull(GameState.Voyage);
            Assert.AreEqual(2, GameState.CrewAgents.Count);
            Assert.AreEqual("修补渔网", GameState.CrewAgents.Single(c => c.Id == second.Id)
                .Memory.ExportSnapshot().Events.Single().Text);
        }

        [Test]
        public void Migration_UnknownGoodsStayReadOnly()
        {
            Legacy(2);
            Sql(@"UPDATE ships SET cargo_json='{""salt"":15}'");
            AssertBlocked(SaveMigrationIssue.UnknownCargo);
        }

        [Test]
        public void Migration_RejectsOverCapacityAndWrongMass()
        {
            var boat = new FishingBoat(0, 3.45, 90);
            SaveSystem.SaveVoyage(new VoyageSnapshot(68, 0, boat.ExportSnapshot(), "deck", 0, .51, 0, 0));
            Legacy(2);
            Sql(@"UPDATE ships SET cargo_json='{""herbs"":42}'");
            AssertBlocked(SaveMigrationIssue.Load);
            Sql(@"UPDATE ships SET cargo_json='{""sugar"":1}'");
            AssertBlocked(SaveMigrationIssue.Load);
            Sql(@"UPDATE ships SET cargo_json='{""sugar"":-1}'");
            AssertBlocked(SaveMigrationIssue.Load);
        }

        [Test]
        public void Migration_RejectsIncompatibleHull()
        {
            Legacy(1);
            Sql("UPDATE ships SET hull=61");
            AssertBlocked(SaveMigrationIssue.Condition);
            Sql("UPDATE ships SET hull=59,loaded_count=1");
            AssertBlocked(SaveMigrationIssue.Condition);
            Sql("UPDATE ships SET loaded_count=0; UPDATE ship_type_defs SET cargo_max=39 WHERE id='small_fishing'");
            AssertBlocked(SaveMigrationIssue.ShipType);
            Sql("UPDATE ships SET ship_type_id='sloop'");
            AssertBlocked(SaveMigrationIssue.ShipType);
        }

        [Test]
        public void Migration_BackupFailurePreservesOldFile()
        {
            Legacy(2);
            var current = GameState.CurrentPlayer;
            var before = File.ReadAllBytes(_file);
            File.WriteAllText(Backups, "occupied");
            var result = SaveSystem.UpgradeAndLoad(SaveSystem.Preview());
            Assert.AreEqual(SaveMigrationStatus.BackupFailed, result.Status);
            Assert.IsNull(result.BackupPath);
            Assert.AreEqual("occupied", File.ReadAllText(Backups));
            Assert.AreSame(current, GameState.CurrentPlayer);
            CollectionAssert.AreEqual(before, File.ReadAllBytes(_file));
        }

        [Test]
        public void Migration_CommitFailureLeavesVerifiedBackup()
        {
            Legacy(1);
            Sql("CREATE TRIGGER stop_write BEFORE INSERT ON players BEGIN SELECT RAISE(ABORT,'test'); END;");
            var p = SaveSystem.Preview();
            var current = GameState.CurrentPlayer;
            var before = File.ReadAllBytes(_file);
            var result = SaveSystem.UpgradeAndLoad(p);
            Assert.AreEqual(SaveMigrationStatus.Failed, result.Status);
            Assert.AreSame(current, GameState.CurrentPlayer);
            Assert.IsTrue(p.SameSource(SaveSystem.Inspect(result.BackupPath)));
            CollectionAssert.AreEqual(before, File.ReadAllBytes(_file));
            Assert.AreEqual(1, Version(_file));
            Assert.AreEqual(1, Version(result.BackupPath));
        }

        [Test]
        public void Migration_StaleApprovalAndDualPathRefuse()
        {
            Legacy(1);
            var p = SaveSystem.Preview();
            Sql("UPDATE players SET money=641");
            var before = File.ReadAllBytes(_file);
            Assert.AreEqual(p.Revision, SaveSystem.Preview().Revision);
            Assert.AreEqual(SaveMigrationStatus.Changed, SaveSystem.UpgradeAndLoad(p).Status);
            Assert.Throws<InvalidOperationException>(() =>
                SaveSystem.NewGame(new NewGameParams { ConfirmedRevision = p.Revision }));
            Assert.Throws<InvalidOperationException>(() =>
                SaveSystem.NewGame(new NewGameParams { ConfirmedRevision = p.Revision, ConfirmedLegacy = p }));
            var fresh = SaveSystem.Preview();
            SaveSystem.LegacyDbPath = Path.Combine(_dir, "legacy.db");
            File.Copy(_file, SaveSystem.LegacyDbPath);
            Assert.AreEqual(SaveMigrationStatus.Changed, SaveSystem.UpgradeAndLoad(fresh).Status);
            Assert.IsFalse(Directory.Exists(Backups));
            CollectionAssert.AreEqual(before, File.ReadAllBytes(_file));
            CollectionAssert.AreEqual(before, File.ReadAllBytes(SaveSystem.LegacyDbPath));
            File.Delete(SaveSystem.LegacyDbPath);
            SaveSystem.NewGame(new NewGameParams { ConfirmedRevision = fresh.Revision, ConfirmedLegacy = fresh });
            Assert.AreEqual(641, Query(Directory.GetFiles(Backups, "*.db").Single(), "SELECT money FROM players"));
            Assert.AreEqual(500, GameState.CurrentPlayer.Money);
        }

        [Test]
        public void Migration_WalCopyContainsCommittedChanges()
        {
            Legacy(2);
            Sql("PRAGMA journal_mode=DELETE; PRAGMA page_size=1024; VACUUM;");
            Assert.AreEqual(1024, Query(_file, "PRAGMA page_size"));
            using var writer = new SqliteDb(_file);
            writer.Execute("PRAGMA journal_mode=WAL; PRAGMA wal_autocheckpoint=0; UPDATE players SET money=712");
            var log = new string('潮', 2048); // UTF-8 正文 6144 字节，跨页并且仅在 WAL 中已提交。
            writer.Execute("UPDATE ships SET ship_log_json=?", "[{\"time\":\"1675\",\"kind\":\"auto\",\"text\":\"" + log + "\"}]");
            Assert.IsTrue(File.Exists(_file + "-wal"));
            Assert.Greater(new FileInfo(_file + "-wal").Length, 6144);
            var p = SaveSystem.Preview();
            var result = SaveSystem.UpgradeAndLoad(p);
            Assert.IsTrue(result.Succeeded);
            Assert.AreEqual(712, Query(result.BackupPath, "SELECT money FROM players"));
            Assert.AreEqual(712, GameState.CurrentPlayer.Money);
            Assert.AreEqual(log, GameState.CurrentShip.ShipLog.Single().Text);
            Assert.IsTrue(p.SameSource(SaveSystem.Inspect(result.BackupPath)));
            Assert.AreEqual(1024, Query(result.BackupPath, "PRAGMA page_size"));
            Assert.AreEqual(1, Directory.GetFiles(Backups).Length);
            Assert.AreEqual(2, Version(result.BackupPath));
            Assert.AreEqual(3, Version(_file));
            Assert.IsFalse(File.Exists(result.BackupPath + "-wal"));
        }

        [Test]
        public void Migration_CurrentSaveCannotBeUpgradedAgain()
        {
            var p = SaveSystem.Preview();
            Assert.IsTrue(SaveSystem.LoadCurrent(p));
            Assert.AreEqual(SaveMigrationStatus.Blocked, SaveSystem.UpgradeAndLoad(p).Status);
            Assert.IsFalse(Directory.Exists(Backups));
            SaveSystem.Save();
            Assert.IsFalse(SaveSystem.LoadCurrent(p));
        }
    }
}
