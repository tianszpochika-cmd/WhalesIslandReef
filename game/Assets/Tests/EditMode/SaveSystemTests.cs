// ============================================================
// SaveSystemTests —— 存档系统单元测试（Unity Test Framework, Edit Mode）
//
// 覆盖（DEV_ROADMAP D1-P1B DoD）：
//   1. NewGame → HasSave()==true
//   2. Save → Load 字段还原一致（player/ship/crew）
//   3. 种子数据条数正确（trait_defs 20 + ship_type_defs 2，且分类 8/8/4）
//   4. 种子幂等（重复 EnsureSchemaAndSeed 不产生脏数据）
//
// 隔离：每用例使用独立临时 .db 路径（SaveSystem.DbPath 覆盖），
//       不触碰真实 persistentDataPath 存档。
// ============================================================

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Whalebone.Systems.Crew;
using Whalebone.Systems.Save;

namespace Save.Tests
{
    public class SaveSystemTests
    {
        private string _dbPath;

        [SetUp]
        public void SetUp()
        {
            _dbPath = Path.Combine(Path.GetTempPath(), "wb_save_test_" + Guid.NewGuid().ToString("N") + ".db");
            SaveSystem.DbPath = _dbPath;
            SaveSystem.LegacyDbPath = null;
            string resolved = Path.GetFullPath(SaveSystem.ResolveDbPath());
            string temp = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            Assert.AreEqual(Path.GetFullPath(_dbPath), resolved);
            Assert.AreEqual(temp, Path.GetDirectoryName(resolved));
            Assert.IsFalse(File.Exists(resolved), "测试必须使用全新临时库");
            GameState.Reset();
        }

        [TearDown]
        public void TearDown()
        {
            GameState.Reset();
            SaveSystem.LegacyDbPath = null;
            SaveSystem.DbPath = null;
            foreach (var suffix in new[] { "", "-wal", "-shm", "-journal", ".old" })
            {
                string f = _dbPath + suffix;
                if (File.Exists(f))
                {
                    try { File.Delete(f); } catch { /* 清理失败不阻塞测试 */ }
                }
            }
        }

        [Test]
        public void HasSave_WithoutNewGame_IsFalse()
        {
            Assert.IsFalse(SaveSystem.HasSave());
        }

        [Test]
        public void NewGame_CreatesPersistentSave()
        {
            SaveSystem.NewGame(new NewGameParams { CaptainName = "杰克船长" });
            Assert.IsTrue(SaveSystem.HasSave(), "NewGame 落库后 HasSave 应为 true");
            Assert.IsTrue(File.Exists(_dbPath), "数据库文件应存在");
        }

        [Test]
        public void NewGame_GeneratesExpectedInitialState()
        {
            SaveSystem.NewGame(new NewGameParams { CaptainName = "杰克船长" });

            // ---- Player ----
            var player = GameState.CurrentPlayer;
            Assert.IsNotNull(player, "应生成 Player");
            Assert.AreEqual("杰克船长", player.Name);
            Assert.AreEqual(PlayerState.StartingMoney, player.Money);   // 500
            Assert.AreEqual(PlayerState.StartingPortId, player.Location.PortId); // 圣玛格丽特港
            Assert.AreEqual("port", player.Location.Type);
            Assert.AreEqual(Enum.GetValues(typeof(SkillType)).Length, player.Skills.Count, "8 项技能均应有默认值");
            foreach (var kv in player.Skills)
                Assert.AreEqual(1, kv.Value, "技能默认 1");
            Assert.GreaterOrEqual(player.Traits.Count, 3);
            Assert.LessOrEqual(player.Traits.Count, 4);

            // ---- Ship ----
            var ship = GameState.CurrentShip;
            Assert.IsNotNull(ship);
            Assert.AreEqual("small_fishing", ship.ShipTypeId, "默认船型 small_fishing");
            Assert.AreEqual(ship.HullMax, ship.Hull, "初始满耐久");
            Assert.AreEqual(60, ship.HullMax);
            Assert.AreEqual(1, ship.CrewIds.Count, "初始船员 1 人");
            Assert.Greater(ship.Supplies["water"], 0);
            Assert.Greater(ship.Supplies["food"], 0);

            // ---- CrewAgent 老水手 ----
            Assert.AreEqual(1, GameState.CrewAgents.Count);
            var sailor = GameState.CrewAgents[0];
            Assert.AreEqual("老水手", sailor.DisplayName);
            Assert.AreEqual("eng", sailor.Culture);
            var traitIds = sailor.TraitIds;
            CollectionAssert.Contains(traitIds, "trait_old_sailor", "老水手必须含老水手经历特质");
            Assert.GreaterOrEqual(traitIds.Count, 3);
            Assert.LessOrEqual(traitIds.Count, 4);
        }

        [Test]
        public void Save_Then_Load_RestoresAllFields()
        {
            SaveSystem.NewGame(new NewGameParams { CaptainName = "杰克船长" });

            // 从真实的 v2 布局带入非默认余额、货物和耐久。v3 不接受直接改写活动资产。
            using (var db = new SqliteDb(_dbPath))
                db.Execute(@"DROP TABLE asset_postings; DROP TABLE trade_receipts; DROP TABLE market_state;
                    PRAGMA user_version=2;
                    UPDATE players SET money=777;
                    UPDATE ships SET hull=42, cargo_json='{""sugar"":15}';");
            Assert.IsTrue(SaveSystem.Load());
            GameState.CurrentPlayer.PlaySeconds = 123;
            GameState.CurrentPlayer.Skills[SkillType.Trading] = 3;
            GameState.CurrentShip.Supplies["water"] = 9;
            GameState.CurrentShip.ShipLog.Add(new ShipLogEntry { Time = "1675-01-01T08:00:00", Kind = "auto", Text = "离港" });
            var before = GameState.CrewAgents[0];
            before.Stats.TickDaily(moraleDelta: 28, fatigueDelta: 0);
            var morale = before.Stats.Morale;
            Assert.AreEqual(before.TraitIds.Contains("trait_hearty") ? 89.4f : 88f, morale, .001f);
            var traits = before.TraitIds.ToArray();
            var baseLevels = before.Stats.Skills.ToDictionary(s => s.Key, s => s.Value);
            var levels = baseLevels.Keys.ToDictionary(s => s, before.Stats.EffectiveSkill);

            SaveSystem.Save();

            // 清空内存，模拟下次启动
            GameState.Reset();
            Assert.IsNull(GameState.CurrentPlayer, "Reset 后应无内存状态");

            Assert.IsTrue(SaveSystem.Load(), "Load 应成功返回 true");
            Assert.IsNotNull(GameState.CurrentPlayer);

            // ---- Player 还原 ----
            Assert.AreEqual("杰克船长", GameState.CurrentPlayer.Name);
            Assert.AreEqual(777, GameState.CurrentPlayer.Money);
            Assert.AreEqual(123, GameState.CurrentPlayer.PlaySeconds);
            Assert.AreEqual(3, GameState.CurrentPlayer.Skills[SkillType.Trading]);
            Assert.AreEqual(1, GameState.CurrentPlayer.Skills[SkillType.Sailing], "未修改技能保持默认");
            Assert.AreEqual(PlayerState.StartingPortId, GameState.CurrentPlayer.Location.PortId);

            // ---- Ship 还原 ----
            Assert.AreEqual(42, GameState.CurrentShip.Hull);
            Assert.AreEqual(60, GameState.CurrentShip.HullMax, "hullMax 应从 ship_type_defs 回查");
            Assert.AreEqual(15, GameState.CurrentShip.Cargo["sugar"]);
            Assert.AreEqual(9, GameState.CurrentShip.Supplies["water"]);
            Assert.AreEqual(1, GameState.CurrentShip.ShipLog.Count);
            Assert.AreEqual("离港", GameState.CurrentShip.ShipLog[0].Text);
            Assert.AreEqual("auto", GameState.CurrentShip.ShipLog[0].Kind);
            Assert.AreEqual(1, GameState.CurrentShip.CrewIds.Count);

            // ---- CrewAgent 还原 ----
            Assert.AreEqual(1, GameState.CrewAgents.Count);
            var sailor = GameState.CrewAgents[0];
            Assert.AreEqual("老水手", sailor.DisplayName);
            Assert.AreEqual(morale, sailor.Stats.Morale, 0.01f, "士气数值应还原");
            CollectionAssert.AreEqual(traits, sailor.TraitIds);
            foreach (var skill in baseLevels.Keys)
            {
                Assert.AreEqual(baseLevels[skill], sailor.Stats.Skills[skill]);
                Assert.AreEqual(levels[skill], sailor.Stats.EffectiveSkill(skill));
            }
            Assert.AreEqual(1, GameState.CrewAgents[0].Stats.Skills[SkillType.Sailing]);
            var traitIds = sailor.TraitIds;
            CollectionAssert.Contains(traitIds, "trait_old_sailor");
        }

        [Test]
        public void SeedData_Counts_AreCorrect()
        {
            SaveSystem.EnsureSchemaAndSeed(); // internal
            using (var db = new SqliteDb(_dbPath))
            {
                long traits = Convert.ToInt64(db.Query("SELECT COUNT(*) AS c FROM trait_defs")[0]["c"]);
                long ships = Convert.ToInt64(db.Query("SELECT COUNT(*) AS c FROM ship_type_defs")[0]["c"]);
                Assert.AreEqual(20, traits, "trait_defs 应 20 条");
                Assert.AreEqual(2, ships, "ship_type_defs 应 2 条");
            }
        }

        [Test]
        public void SeedData_Category_Distribution_Is_8_8_4()
        {
            SaveSystem.EnsureSchemaAndSeed();
            using (var db = new SqliteDb(_dbPath))
            {
                var rows = db.Query("SELECT category, COUNT(*) AS c FROM trait_defs GROUP BY category");
                var map = new Dictionary<string, long>();
                foreach (var r in rows)
                    map[SaveJson.GetStr(r, "category", "")] = Convert.ToInt64(r["c"]);
                Assert.AreEqual(8, map["Physical"], "身体 8");
                Assert.AreEqual(8, map["Personality"], "性格 8");
                Assert.AreEqual(4, map["Experience"], "经历 4");
            }
        }

        [Test]
        public void SeedData_Is_Idempotent()
        {
            SaveSystem.EnsureSchemaAndSeed();
            SaveSystem.EnsureSchemaAndSeed(); // 重复执行不应产生脏数据
            using (var db = new SqliteDb(_dbPath))
            {
                long traits = Convert.ToInt64(db.Query("SELECT COUNT(*) AS c FROM trait_defs")[0]["c"]);
                long ships = Convert.ToInt64(db.Query("SELECT COUNT(*) AS c FROM ship_type_defs")[0]["c"]);
                Assert.AreEqual(20, traits);
                Assert.AreEqual(2, ships);
            }
        }

        private static void StartGame(string name = "阿尔瓦")
        {
            SaveSystem.NewGame(new NewGameParams { CaptainName = name, ConfirmedRevision = SaveSystem.Preview().Revision });
        }

        [TestCase("BEFORE INSERT ON players")]
        [TestCase("AFTER INSERT ON ships")]
        [TestCase("BEFORE INSERT ON crew_agents")]
        public void NewGame_FaultRestoresPreviousSnapshot(string phase)
        {
            StartGame();
            var player = GameState.CurrentPlayer;
            var ship = GameState.CurrentShip;
            var crew = GameState.CrewAgents[0];
            using (var db = new SqliteDb(_dbPath))
                db.Execute("CREATE TRIGGER fault " + phase + " BEGIN SELECT RAISE(ABORT, 'fault'); END;");
            var error = Assert.Throws<InvalidOperationException>(() => StartGame("新档"));
            StringAssert.Contains("fault", error.Message);
            Assert.AreSame(player, GameState.CurrentPlayer);
            Assert.AreSame(ship, GameState.CurrentShip);
            Assert.AreSame(crew, GameState.CrewAgents[0]);
            GameState.Reset();
            Assert.IsTrue(SaveSystem.Load());
            Assert.AreEqual(player.Id, GameState.CurrentPlayer.Id);
            Assert.AreEqual(ship.Id, GameState.CurrentShip.Id);
            Assert.AreEqual(crew.Id, GameState.CrewAgents[0].Id);
        }

        [Test]
        public void Save_RejectsStaleConfirmationAndBrokenReferences()
        {
            StartGame();
            var old = SaveSystem.Preview();
            Assert.Throws<InvalidOperationException>(() => SaveSystem.NewGame(default));
            SaveSystem.Save();
            SaveSystem.Save();
            Assert.Throws<InvalidOperationException>(() => SaveSystem.NewGame(
                new NewGameParams { ConfirmedRevision = old.Revision }));
            GameState.CurrentShip.CrewIds[0] = "unknown";
            Assert.Throws<InvalidOperationException>(() => SaveSystem.Save());
            Assert.IsTrue(SaveSystem.Load());
            Assert.AreEqual(GameState.CrewAgents[0].Id, GameState.CurrentShip.CrewIds[0]);
            using var db = new SqliteDb(_dbPath);
            Assert.AreEqual(0, db.Query("PRAGMA foreign_key_check").Count);
            Assert.AreEqual(1, db.Query("SELECT * FROM save_revision").Count);
            db.Execute("DELETE FROM crew_agents");
            Assert.AreEqual(SaveStatus.Corrupt, SaveSystem.Preview().Status);
            Assert.IsFalse(SaveSystem.Load());
        }

        [Test]
        public void Save_FaultDoesNotPublishPartialChanges()
        {
            StartGame();
            // 普通状态仍应真正进入写事务，不能在未授权资产检查阶段就结束本用例。
            GameState.CurrentPlayer.PlaySeconds = 999;
            GameState.CurrentShip.Supplies["water"] = 1;
            using (var db = new SqliteDb(_dbPath))
                db.Execute("CREATE TRIGGER fault BEFORE INSERT ON crew_agents BEGIN SELECT RAISE(ABORT,'stop'); END;");
            Assert.Throws<InvalidOperationException>(SaveSystem.Save);
            Assert.IsTrue(SaveSystem.Load());
            Assert.AreEqual(500, GameState.CurrentPlayer.Money);
            Assert.AreEqual(60, GameState.CurrentShip.Hull);
            Assert.AreEqual(4, GameState.CurrentShip.CrewCapacity);
            Assert.AreEqual(0, GameState.CurrentPlayer.PlaySeconds);
            Assert.AreEqual(ShipState.StartingWater, GameState.CurrentShip.Supplies["water"]);
        }

        [Test]
        public void ConflictAndLegacy_DoNotPickOrModifyEitherFile()
        {
            StartGame();
            var before = File.ReadAllBytes(_dbPath);
            SaveSystem.LegacyDbPath = _dbPath + ".old";
            File.Copy(_dbPath, SaveSystem.LegacyDbPath);
            Assert.AreEqual(SaveStatus.Conflict, SaveSystem.Preview().Status);
            Assert.IsFalse(SaveSystem.Load());
            Assert.Throws<InvalidOperationException>(SaveSystem.Save);
            Assert.Throws<InvalidOperationException>(() => StartGame());
            CollectionAssert.AreEqual(before, File.ReadAllBytes(_dbPath));
            File.Delete(_dbPath);
            Assert.AreEqual(SaveStatus.LegacyOnly, SaveSystem.Preview().Status);
            Assert.Throws<InvalidOperationException>(() => StartGame());
            Assert.IsFalse(File.Exists(_dbPath));
            CollectionAssert.AreEqual(before, File.ReadAllBytes(SaveSystem.LegacyDbPath));
        }

        [Test]
        public void MissingEmptyCorruptAndFuture_AreDistinct()
        {
            Assert.AreEqual(SaveStatus.Missing, SaveSystem.Preview().Status);
            Assert.IsFalse(File.Exists(_dbPath));
            File.WriteAllBytes(_dbPath, Array.Empty<byte>());
            Assert.AreEqual(SaveStatus.Empty, SaveSystem.Preview().Status);
            StartGame();
            using (var db = new SqliteDb(_dbPath)) db.Execute("PRAGMA user_version = 999");
            var before = File.ReadAllBytes(_dbPath);
            Assert.AreEqual(SaveStatus.NewerVersion, SaveSystem.Preview().Status);
            Assert.IsFalse(SaveSystem.Load());
            Assert.Throws<InvalidDataException>(SaveSystem.Save);
            CollectionAssert.AreEqual(before, File.ReadAllBytes(_dbPath));
            File.WriteAllText(_dbPath, "not a sqlite database");
            Assert.AreEqual(SaveStatus.Corrupt, SaveSystem.Preview().Status);
            Assert.IsFalse(SaveSystem.Load());
            Assert.Throws<InvalidOperationException>(() => StartGame());
            Assert.AreEqual("not a sqlite database", File.ReadAllText(_dbPath));
        }

        [Test]
        public void RecoveryCopy_IncludesCommittedWalAndCanBeReopened()
        {
            StartGame();
            using var writer = new SqliteDb(_dbPath);
            // 保留旧版 WAL 里的已提交金额，复制前不触发升级。
            writer.Execute("DROP TABLE asset_postings; DROP TABLE trade_receipts; DROP TABLE market_state; PRAGMA user_version=2;");
            writer.Execute("PRAGMA journal_mode=WAL; PRAGMA wal_autocheckpoint=0; UPDATE players SET money=710;");
            Assert.IsTrue(File.Exists(_dbPath + "-wal"));
            string copy = SaveSystem.CreateRecoveryCopy(_dbPath, Path.GetDirectoryName(_dbPath));
            try
            {
                writer.Execute("UPDATE players SET money=777");
                SaveSystem.DbPath = copy;
                Assert.IsTrue(SaveSystem.Load());
                Assert.AreEqual(710, GameState.CurrentPlayer.Money);
                SaveSystem.DbPath = _dbPath;
                Assert.IsTrue(SaveSystem.Load());
                Assert.AreEqual(777, GameState.CurrentPlayer.Money);
            }
            finally
            {
                foreach (var suffix in new[] { "", "-wal", "-shm" }) File.Delete(copy + suffix);
            }
        }

        [Test]
        public void LegacyMemoryAndMigration_RollBackThenUpgradeOnce()
        {
            StartGame();
            using (var db = new SqliteDb(_dbPath))
                db.Execute(@"DROP TABLE asset_postings; DROP TABLE trade_receipts; DROP TABLE market_state; DROP TABLE save_revision; PRAGMA user_version=1;
                    UPDATE crew_agents SET memory_json='{""summary"":"""",""events"":[]}';
                    CREATE TRIGGER fault BEFORE INSERT ON players BEGIN SELECT RAISE(ABORT,'fault'); END;");
            Assert.IsTrue(SaveSystem.Load());
            Assert.AreEqual(0, GameState.CrewAgents[0].Memory.ExportSnapshot().TurnCount);
            Assert.Throws<InvalidOperationException>(SaveSystem.Save);
            using (var db = new SqliteDb(_dbPath))
            {
                Assert.AreEqual(1L, db.Query("PRAGMA user_version")[0]["user_version"]);
                Assert.AreEqual(0, db.Query("SELECT name FROM sqlite_schema WHERE name='save_revision'").Count);
                db.Execute("DROP TRIGGER fault");
            }
            SaveSystem.Save();
            SaveSystem.Save();
            using var upgraded = new SqliteDb(_dbPath);
            Assert.AreEqual(3L, upgraded.Query("PRAGMA user_version")[0]["user_version"]);
        }

        [Test]
        public void Memory_ReopensTwiceWithExactFactsAndCrewMetadata()
        {
            StartGame();
            // 历史存档通过测试库注入，禁止为测试重新开放可写数值和关系字典。
            using (var db = new SqliteDb(_dbPath))
                db.Execute("UPDATE crew_agents SET culture='spa', relations_json=?", "{\"player\":42}");
            Assert.IsTrue(SaveSystem.Load());
            var sailor = GameState.CrewAgents[0];
            Assert.AreEqual(CrewDecision.Allowed, sailor.TryVolunteer("helmsman", true));
            var traits = sailor.TraitIds;
            for (int i = 0; i < 11; i++) sailor.Memory.RecordDialogue("航标" + i, "收到");
            sailor.Memory.RecordEvent("promise", "回港分享第一网鱼", .95f);
            var original = sailor.Memory.ExportSnapshot();
            for (int i = 0; i < 2; i++)
            {
                SaveSystem.Save();
                GameState.Reset();
                Assert.IsTrue(SaveSystem.Load());
                var memory = GameState.CrewAgents[0].Memory.ExportSnapshot();
                Assert.AreEqual(11, memory.TurnCount);
                Assert.AreEqual(1, memory.Events.Count);
                Assert.AreEqual(original.Events[0].Time, memory.Events[0].Time);
                Assert.AreEqual(original.Events[0].Text, memory.Events[0].Text);
                Assert.AreEqual(original.Summary, memory.Summary);
                CollectionAssert.AreEqual(original.Recent, memory.Recent);
                CollectionAssert.AreEqual(original.Pending, memory.Pending);
                CollectionAssert.AreEqual(traits, GameState.CrewAgents[0].TraitIds);
                Assert.AreEqual("spa", GameState.CrewAgents[0].Culture);
                Assert.AreEqual("helmsman", GameState.CrewAgents[0].Role);
                Assert.AreEqual(42, GameState.CrewAgents[0].Relations["player"]);
            }
        }

        [TestCase("version", "99")]
        [TestCase("crew_id", "'other'")]
        public void Memory_RejectsUnknownOrForeignSnapshotWithoutReset(string key, string value)
        {
            StartGame();
            var player = GameState.CurrentPlayer;
            using (var db = new SqliteDb(_dbPath))
                db.Execute("UPDATE crew_agents SET memory_json=json_set(memory_json,'$." + key + "'," + value + ")");
            Assert.IsFalse(SaveSystem.Load());
            Assert.AreSame(player, GameState.CurrentPlayer);
            Assert.Catch<Exception>(SaveSystem.Save);
        }

        [TestCase("UPDATE players SET money=4294967796")]
        [TestCase("UPDATE players SET inventory_json='[]'")]
        [TestCase("UPDATE ships SET cargo_json='null'")]
        [TestCase("UPDATE crew_agents SET stats_json='{}'")]
        [TestCase("UPDATE crew_agents SET stats_json=json_set(stats_json,'$.affinity',999)")]
        [TestCase("UPDATE crew_agents SET stats_json=json_set(stats_json,'$.skills.Trading',9999999999)")]
        [TestCase("UPDATE crew_agents SET memory_json='{}'")]
        [TestCase("UPDATE crew_agents SET memory_json=json_set(memory_json,'$.extra','unknown')")]
        [TestCase("UPDATE crew_agents SET traits_json='[\"unknown\"]'")]
        [TestCase("UPDATE crew_agents SET role='bogus'")]
        [TestCase("DROP TABLE trait_defs")]
        [TestCase("CREATE TABLE other_game (now TEXT)")]
        public void InvalidPayload_BlocksPreviewLoadAndReplacement(string sql)
        {
            StartGame();
            var current = GameState.CurrentPlayer;
            string revision = SaveSystem.Preview().Revision;
            using (var db = new SqliteDb(_dbPath)) db.Execute(sql);
            var original = File.ReadAllBytes(_dbPath);
            Assert.AreEqual(SaveStatus.Corrupt, SaveSystem.Preview().Status);
            Assert.IsFalse(SaveSystem.Load());
            Assert.Catch<Exception>(SaveSystem.Save);
            Assert.Catch<Exception>(() => SaveSystem.NewGame(new NewGameParams { ConfirmedRevision = revision }));
            Assert.AreSame(current, GameState.CurrentPlayer);
            CollectionAssert.AreEqual(original, File.ReadAllBytes(_dbPath));
        }

        [Test]
        public void SaveJson_RejectsAmbiguousOrDeepInput()
        {
            string nested = new string('[', 64) + "0" + new string(']', 64);
            foreach (var input in new[] { nested, "{\"version\":9,\"\\u0076ersion\":1}", "01", "+1", "1.", "\"a\nb\"" })
                Assert.Throws<FormatException>(() => SaveJson.Parse(input), input);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void SchemaOnlyUpgrade_PreservesMemory(bool legacyEmpty)
        {
            StartGame();
            var sailor = GameState.CrewAgents[0];
            sailor.Memory.RecordDialogue("回家", "靠岸");
            sailor.Memory.RecordEvent("promise", "回港给你留一筐鱼", 0.9f);
            SaveSystem.Save();
            using (var db = new SqliteDb(_dbPath))
            {
                db.Execute("DROP TABLE asset_postings; DROP TABLE trade_receipts; DROP TABLE market_state; DROP TABLE save_revision; PRAGMA user_version=1;");
                if (legacyEmpty) db.Execute("UPDATE crew_agents SET memory_json='{}'");
            }
            SaveSystem.EnsureSchemaAndSeed();
            SaveSystem.EnsureSchemaAndSeed();
            GameState.Reset();
            Assert.IsTrue(SaveSystem.Load());
            var restored = GameState.CrewAgents[0].Memory;
            Assert.AreEqual(legacyEmpty ? "" : sailor.Memory.BuildMemorySection(), restored.BuildMemorySection());
            using var upgraded = new SqliteDb(_dbPath);
            var raw = (string)upgraded.Query("SELECT memory_json FROM crew_agents")[0]["memory_json"];
            var data = SaveJson.ParseDict(raw);
            Assert.AreEqual(MemorySnapshot.CurrentVersion, SaveJson.GetInt(data, "version"));
            Assert.AreEqual(sailor.Id, SaveJson.GetStr(data, "crew_id"));
        }
    }
}
