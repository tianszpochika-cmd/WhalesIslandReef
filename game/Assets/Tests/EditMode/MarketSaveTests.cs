using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Whalebone.Systems.Crew;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;

namespace Save.Tests
{
    /// <summary>每项都从独立的临时库开始，不能接触历史玩家目录。</summary>
#if !UNITY_5_3_OR_NEWER
    [NonParallelizable]
#endif
    public sealed class MarketSaveTests
    {
        private string file;
        private FishingBoat vessel;
        private WeatherClock clock;
        private SaveSystem.SavedTradeHost host;
        private string port;
        private Market market;
        private readonly SeaSampler waves = new SeaSampler();

        [SetUp]
        public void Begin()
        {
            file = Path.Combine(Path.GetTempPath(), "wir_market_" + Guid.NewGuid().ToString("N") + ".db");
            SaveSystem.DbPath = file;
            SaveSystem.LegacyDbPath = null;
            Assert.AreEqual(file, SaveSystem.ResolveDbPath());
            Assert.IsFalse(File.Exists(file));
            GameState.Reset();
            SaveSystem.NewGame(new NewGameParams { CaptainName = "首航" });
            Bind();
        }

        [TearDown]
        public void End()
        {
            GameState.Reset();
            SaveSystem.DbPath = null;
            SaveSystem.LegacyDbPath = null;
            foreach (string suffix in new[] { "", "-wal", "-shm", "-journal" }) File.Delete(file + suffix);
        }

        private void Bind()
        {
            var saved = GameState.Voyage;
            vessel = saved == null ? new FishingBoat(0, 3.45, 90) : FishingBoat.Restore(saved.Boat);
            clock = new WeatherClock(saved?.Seed ?? 68, saved?.Tick ?? 0);
            port = Goods.Town;
            host = SaveSystem.OpenTradeHost(vessel, Capture, () => port);
            market = new Market(host);
        }

        private VoyageSnapshot Capture() => new VoyageSnapshot(clock.Seed, clock.Tick, vessel.ExportSnapshot(),
            "helm", -1.12, .51, 0, 90);

        private void Reopen()
        {
            GameState.Reset();
            Assert.IsTrue(SaveSystem.Load());
            Bind();
        }

        private void Sql(string sql)
        {
            using var db = new SqliteDb(file);
            db.Execute(sql);
        }

        private long Read(string sql)
        {
            using var db = new SqliteDb(file, true);
            return (long)db.Query(sql).Single().Values.Single();
        }

        private TradeQuote Buy(int count = 1) => market.Quote(TradeSide.Buy, "sugar", count).Quote;

        private void BuyOne() => Assert.AreEqual(TradeStatus.Applied, market.Execute("initial", Buy()).Status);

        [Test]
        public void MarketSave_CommitPreservesTwoCrewAndPhysicalState()
        {
            var sailor = GameState.CrewAgents.Single();
            sailor.Memory.RecordEvent("pledge", "先回港", .9f);
            var lookout = CrewMember.Create("second", "瞭望员", "lookout", "spa");
            lookout.Memory.RecordEvent("pledge", "找淡水", .8f);
            GameState.CurrentShip.CrewIds.Add(lookout.Id);
            GameState.PublishCrew(new[] { lookout });
            var captain = GameState.CurrentPlayer;
            var ship = GameState.CurrentShip;
            clock.Advance(1256);
            vessel.Command(HelmSource.Player, VesselCommand.Sail, .22);
            vessel.Step(clock.Current, waves);
            var prior = vessel.ExportSnapshot();
            var quote = Buy(10);
            Assert.AreEqual(TradeStatus.Applied, market.Execute("one", quote).Status);
            Assert.AreSame(sailor, GameState.CrewAgents[0]);
            Assert.AreSame(lookout, GameState.CrewAgents[1]);
            Assert.AreSame(captain, GameState.CurrentPlayer);
            Assert.AreSame(ship, GameState.CurrentShip);
            Assert.AreEqual(180, vessel.CargoMass);
            var expected = prior.ToFields();
            expected["cargo"] = 180d;
            CollectionAssert.AreEquivalent(expected, GameState.Voyage.Boat.ToFields());
            SaveSystem.Save();
            SaveSystem.SaveVoyage(Capture());
            Reopen();
            Assert.AreEqual(361, GameState.CurrentPlayer.Money);
            Assert.AreEqual(10, GameState.CurrentShip.Cargo["sugar"]);
            Assert.AreEqual(2, GameState.CrewAgents.Count);
            Assert.AreEqual("找淡水", GameState.CrewAgents.Single(c => c.Id == lookout.Id)
                .Memory.ExportSnapshot().Events.Single().Text);
            Assert.AreEqual("先回港", GameState.CrewAgents.Single(c => c.Id == sailor.Id)
                .Memory.ExportSnapshot().Events.Single().Text);
            CollectionAssert.AreEquivalent(expected, vessel.ExportSnapshot().ToFields());
            Assert.AreEqual(1256, clock.Tick);
            Assert.AreEqual(TradeStatus.Replay, market.Execute("one", quote).Status);
            Assert.AreEqual(TradeStatus.Conflict, market.Execute("one", Buy(2)).Status);
            Assert.AreEqual(1, Read("SELECT COUNT(*) FROM trade_receipts"));
        }

        [Test]
        public void MarketSave_MultiplePortsAndRepairConserveAllAccounts()
        {
            Sql("DROP TABLE asset_postings; DROP TABLE trade_receipts; DROP TABLE market_state; PRAGMA user_version=2; UPDATE ships SET hull=hull-8");
            Reopen();
            var repair = market.Quote(TradeSide.Repair, "hull", 8);
            Assert.AreEqual(TradeStatus.Applied, market.Execute("fix", repair.Quote).Status);
            Assert.AreEqual(GameState.CurrentShip.HullMax, GameState.CurrentShip.Hull);
            Assert.AreEqual(TradeStatus.Applied, market.Execute("buy", Buy(10)).Status);
            port = Goods.Village;
            var sale = market.Quote(TradeSide.Sell, "sugar", 10);
            Assert.AreEqual(TradeStatus.Applied, market.Execute("sale", sale.Quote).Status);
            Reopen();
            Assert.AreEqual(500, GameState.CurrentPlayer.Money);
            Assert.AreEqual(0, GameState.CurrentShip.Cargo.Count);
            Assert.AreEqual(0, vessel.CargoMass);
            var town = host.Read(null).Port;
            port = Goods.Village;
            var village = host.Read(null).Port;
            Assert.AreEqual(8300, town.Cash + town.Treasury + village.Cash + village.Treasury +
                GameState.CurrentPlayer.Money);
            Assert.AreEqual(32, town.Stock["sugar"]);
            Assert.AreEqual(20, village.Stock["sugar"]);
            Assert.AreEqual(3, Read("SELECT COUNT(*) FROM trade_receipts"));
        }

        [Test]
        public void MarketSave_ClockRolloverReplaysSupplyOnce()
        {
            Assert.AreEqual(TradeStatus.Applied, market.Execute("batch", Buy(8)).Status);
            var state = host.Read(null);
            clock.Advance(40000);
            vessel.Step(clock.Current, waves);
            Assert.AreEqual(TradeStatus.InvalidClock, market.Quote(TradeSide.Buy, "sugar", 1).Status);
            Assert.AreEqual(TradeCommit.Committed, host.AdvanceMarketDay());
            Assert.AreEqual(36, host.Read(null).Port.Stock["sugar"]);
            var revision = GameState.Revision;
            Assert.AreEqual(TradeCommit.Committed, host.AdvanceMarketDay());
            Assert.AreEqual(revision, GameState.Revision);
            Reopen();
            Assert.AreEqual(36, host.Read(null).Port.Stock["sugar"]);
            Assert.AreEqual(state.Revision + 1, host.Read(null).Revision);
            BuyOne();
            Reopen();
            Assert.AreEqual(35, host.Read(null).Port.Stock["sugar"]);
        }

        [Test]
        public void MarketSave_DowngradedV2StaysReadOnlyUntilRealWrite()
        {
            Sql("DROP TABLE asset_postings; DROP TABLE trade_receipts; DROP TABLE market_state; PRAGMA user_version=2");
            var old = File.ReadAllBytes(file);
            Reopen();
            Assert.AreEqual(SaveStatus.Ready, SaveSystem.Preview().Status);
            Assert.AreEqual(TradeStatus.Ready, market.Quote(TradeSide.Buy, "sugar", 1).Status);
            CollectionAssert.AreEqual(old, File.ReadAllBytes(file));
            BuyOne();
            Assert.AreEqual(3, Read("PRAGMA user_version"));
            Reopen();
            Assert.AreEqual(487, GameState.CurrentPlayer.Money);
            Assert.AreEqual(1, GameState.CurrentShip.Cargo["sugar"]);
        }

        [Test]
        public void MarketSave_V2MigrationAndDbWritesRollbackTogether()
        {
            Sql(@"DROP TABLE asset_postings; DROP TABLE trade_receipts; DROP TABLE market_state; PRAGMA user_version=2;
                CREATE TRIGGER fault BEFORE INSERT ON crew_agents BEGIN SELECT RAISE(ABORT,'rollback'); END;");
            Reopen();
            var revision = GameState.Revision;
            Assert.AreEqual(TradeStatus.SaveFailed, market.Execute("abort", Buy()).Status);
            Assert.AreEqual(2, Read("PRAGMA user_version"));
            Assert.AreEqual(0, Read("SELECT COUNT(*) FROM sqlite_schema WHERE name='market_state'"));
            Assert.AreEqual(revision, GameState.Revision);
            Assert.AreEqual(500, GameState.CurrentPlayer.Money);
            Sql("DROP TRIGGER fault");
            SaveSystem.EnsureSchemaAndSeed();
            Assert.AreEqual(3, Read("PRAGMA user_version"));
            Reopen();
            Assert.AreEqual(42, host.Read(null).Port.Stock["sugar"]);
        }

        [TestCase("trade_receipts")]
        [TestCase("players")]
        [TestCase("ships")]
        [TestCase("crew_agents")]
        [TestCase("save_revision")]
        public void MarketSave_AbortedWriteNeverPublishes(string table)
        {
            Sql("CREATE TRIGGER fault AFTER INSERT ON " + table + " BEGIN SELECT RAISE(ABORT,'fault'); END;");
            var q = Buy();
            var revision = GameState.Revision;
            var cargo = GameState.CurrentShip.Cargo;
            var before = vessel.ExportSnapshot();
            Assert.AreEqual(TradeStatus.SaveFailed, market.Execute("bad", q).Status);
            Assert.AreSame(cargo, GameState.CurrentShip.Cargo);
            Assert.AreEqual(500, GameState.CurrentPlayer.Money);
            Assert.AreEqual(revision, GameState.Revision);
            Assert.IsNull(GameState.Voyage);
            CollectionAssert.AreEquivalent(before.ToFields(), vessel.ExportSnapshot().ToFields());
            Reopen();
            Assert.AreEqual(500, GameState.CurrentPlayer.Money);
            Assert.AreEqual(0, Read("SELECT COUNT(*) FROM trade_receipts"));
            Sql("DROP TRIGGER fault");
            Assert.AreEqual(TradeStatus.Applied, market.Execute("bad", q).Status);
        }

        [TestCase("UPDATE trade_receipts SET delta=0")]
        [TestCase("UPDATE trade_receipts SET tax=0")]
        [TestCase("UPDATE trade_receipts SET gross=999")]
        [TestCase("UPDATE trade_receipts SET issued=99999")]
        [TestCase("UPDATE trade_receipts SET item_id='other'")]
        [TestCase("UPDATE trade_receipts SET order_id='bad token'")]
        [TestCase("UPDATE trade_receipts SET ship_id='somebody'")]
        [TestCase("UPDATE trade_receipts SET revision=999")]
        [TestCase("DELETE FROM trade_receipts")]
        [TestCase("UPDATE market_state SET receipt_count=77")]
        [TestCase("UPDATE market_state SET town_json=json_set(town_json,'$.stock.sugar',97)")]
        [TestCase("UPDATE market_state SET market_day=9")]
        [TestCase("UPDATE ships SET state_json=json_set(state_json,'$.voyage.boat.cargo',0)")]
        public void MarketSave_DamagedJournalIsReadOnly(string sql)
        {
            BuyOne();
            Sql(sql);
            var bytes = File.ReadAllBytes(file);
            Assert.AreEqual(SaveStatus.Corrupt, SaveSystem.Preview().Status);
            Assert.IsFalse(SaveSystem.Load());
            Assert.AreEqual(TradeStatus.Unavailable, market.Quote(TradeSide.Buy, "sugar", 1).Status);
            CollectionAssert.AreEqual(bytes, File.ReadAllBytes(file));
        }

        [Test]
        public void MarketSave_SecondConnectionAndLostAccessRejectCandidate()
        {
            var q = Buy();
            Assert.AreEqual(TradeStatus.Ready, Market.Prepare(host.Read(null), "buyer", q, out var candidate).Status);
            port = null;
            Assert.AreEqual(TradeCommit.Conflict, host.TryCommit(candidate));
            port = Goods.Town;
            vessel.Command(HelmSource.Player, VesselCommand.WeighAnchor);
            Assert.AreEqual(TradeCommit.Conflict, host.TryCommit(candidate));
            vessel.Command(HelmSource.Player, VesselCommand.DropAnchor);
            Sql("UPDATE save_revision SET revision='newer-session'");
            Assert.AreEqual(TradeCommit.Conflict, host.TryCommit(candidate));
            Assert.AreEqual(0, Read("SELECT COUNT(*) FROM trade_receipts"));
            Assert.AreEqual(500, GameState.CurrentPlayer.Money);
            Assert.AreEqual("newer-session", SaveSystem.Preview().Revision);
        }

        [Test]
        public void MarketSave_ConfirmedNewGameClearsOnlyTheOldWorld()
        {
            var stale = host;
            var q = Buy();
            Assert.AreEqual(TradeStatus.Applied, market.Execute("order", q).Status);
            Assert.Throws<InvalidOperationException>(() => SaveSystem.NewGame(new NewGameParams { CaptainName = "另一次" }));
            Assert.AreEqual(1, Read("SELECT COUNT(*) FROM trade_receipts"));
            SaveSystem.NewGame(new NewGameParams { CaptainName = "另一次", ConfirmedRevision = GameState.Revision });
            Assert.IsNull(stale.Read(null));
            Bind();
            Assert.AreEqual(0, Read("SELECT COUNT(*) FROM trade_receipts"));
            Assert.AreEqual(TradeStatus.Unavailable, market.Execute("order", q).Status);
            Assert.AreEqual(500, GameState.CurrentPlayer.Money);
            Assert.AreEqual(42, host.Read(null).Port.Stock["sugar"]);
            Assert.IsNull(GameState.Voyage);
        }

        [Test]
        public void MarketSave_V3CannotWriteFutureOrUnresolvedDualSave()
        {
            var q = Buy();
            SaveSystem.LegacyDbPath = file + ".legacy";
            File.Copy(file, SaveSystem.LegacyDbPath);
            try
            {
                Assert.AreEqual(SaveStatus.Conflict, SaveSystem.Preview().Status);
                Assert.AreEqual(TradeStatus.Unavailable, market.Execute("blocked", q).Status);
            }
            finally
            {
                File.Delete(SaveSystem.LegacyDbPath);
                SaveSystem.LegacyDbPath = null;
            }
            Sql("PRAGMA user_version=4");
            var bytes = File.ReadAllBytes(file);
            Assert.AreEqual(SaveStatus.NewerVersion, SaveSystem.Preview().Status);
            Assert.IsFalse(SaveSystem.Load());
            Assert.AreEqual(TradeStatus.Unavailable, market.Execute("blocked", q).Status);
            CollectionAssert.AreEqual(bytes, File.ReadAllBytes(file));
        }

        [TestCase("players", "UPDATE players SET money=money+100;")]
        [TestCase("ships", "UPDATE ships SET cargo_json='{\"hides\":10}';")]
        [TestCase("ships", "UPDATE ships SET hull=hull-1;")]
        [TestCase("ships", "UPDATE ships SET state_json=json_set(state_json,'$.voyage.boat.pitch',4);")]
        [TestCase("trade_receipts", "UPDATE trade_receipts SET order_id='different';")]
        [TestCase("players", "UPDATE trade_receipts SET order_id='different'; UPDATE asset_postings SET source_id='different';")]
        [TestCase("players", "UPDATE players SET money=money+100; UPDATE market_state SET opening_json=json_set(opening_json,'$.money',600);")]
        [TestCase("players", "UPDATE trade_receipts SET tick=tick-1,issued=issued-1; UPDATE asset_postings SET tick=tick-1;")]
        public void MarketSave_SilentSubstitutionRollsBack(string table, string mutation)
        {
            clock.Advance(41);
            vessel.Step(clock.Current, waves);
            Sql("CREATE TRIGGER silent AFTER INSERT ON " + table + " BEGIN " + mutation + " END;");
            var revision = GameState.Revision;
            var quote = Buy(10);
            Assert.AreEqual(TradeStatus.SaveFailed, market.Execute("original", quote).Status);
            Assert.AreEqual(0, Read("SELECT COUNT(*) FROM trade_receipts"));
            Assert.AreEqual(0, Read("SELECT COUNT(*) FROM asset_postings"));
            Assert.AreEqual(500, GameState.CurrentPlayer.Money);
            Assert.AreEqual(revision, GameState.Revision);
            Assert.AreEqual(0, vessel.CargoMass);
            Assert.IsNull(GameState.Voyage);
            Assert.IsEmpty(GameState.CurrentShip.Cargo);
            Reopen();
            Assert.AreEqual(500, GameState.CurrentPlayer.Money);
            Assert.IsEmpty(GameState.CurrentShip.Cargo);
        }

        [TestCase("UPDATE players SET money=money+100")]
        [TestCase("UPDATE ships SET cargo_json='{\"hides\":1}'")]
        [TestCase("UPDATE ships SET hull=hull-1")]
        [TestCase("UPDATE market_state SET rules_version=222")]
        [TestCase("UPDATE market_state SET opening_json=json_set(opening_json,'$.ship','other')")]
        [TestCase("UPDATE trade_receipts SET order_id='different'")]
        [TestCase("DELETE FROM asset_postings")]
        [TestCase("UPDATE asset_postings SET kind='unowned_reward'")]
        [TestCase("UPDATE asset_postings SET sequence=7")]
        [TestCase("UPDATE ships SET cargo_json='{\"herbs\":42}',state_json=json_set(state_json,'$.voyage.boat.cargo',252)")]
        public void MarketSave_UnregisteredDiskChangesBlockAllWrites(string sql)
        {
            BuyOne();
            Sql(sql);
            byte[] before = File.ReadAllBytes(file);
            Assert.AreEqual(SaveStatus.Corrupt, SaveSystem.Preview().Status);
            Assert.IsFalse(SaveSystem.Load());
            Assert.Catch<Exception>(() => SaveSystem.Save());
            Assert.Catch<Exception>(() => SaveSystem.NewGame(new NewGameParams { ConfirmedRevision = GameState.Revision }));
            CollectionAssert.AreEqual(before, File.ReadAllBytes(file));
        }

        [TestCase("money")]
        [TestCase("cargo")]
        [TestCase("hull")]
        public void MarketSave_UnauthorizedMemoryCannotBecomeAnOpeningOrPosting(string field)
        {
            var first = Buy();
            var original = GameState.Revision;
            GameState.CurrentPlayer.Money += 100;
            Assert.AreNotEqual(TradeStatus.Applied, market.Execute("before", first).Status);
            Assert.Throws<InvalidOperationException>(SaveSystem.Save);
            Assert.AreEqual(original, GameState.Revision);
            Reopen();
            BuyOne();
            var next = Buy();
            original = GameState.Revision;
            if (field == "money") GameState.CurrentPlayer.Money += 100;
            if (field == "hull") GameState.CurrentShip.Hull -= 1;
            if (field == "cargo")
            {
                GameState.CurrentShip.Cargo.Clear();
                GameState.CurrentShip.Cargo.Add("hides", 1);
            }
            Assert.AreNotEqual(TradeStatus.Applied, market.Execute("tampered", next).Status);
            Assert.Throws<InvalidOperationException>(SaveSystem.Save);
            Assert.AreEqual(original, GameState.Revision);
            Reopen();
            Assert.AreEqual(487, GameState.CurrentPlayer.Money);
            Assert.AreEqual(1, GameState.CurrentShip.Cargo["sugar"]);
            Assert.AreEqual(60, GameState.CurrentShip.Hull);
            Assert.AreEqual(1, Read("SELECT COUNT(*) FROM trade_receipts"));
        }

        [Test]
        public void MarketSave_PreservesActualV2OpeningAndTurnover()
        {
            Sql(@"DROP TABLE asset_postings; DROP TABLE trade_receipts; DROP TABLE market_state;
                PRAGMA user_version=2; UPDATE players SET money=777;
                UPDATE ships SET hull=42,cargo_json='{""sugar"":15}'");
            Reopen();
            Assert.AreEqual(777, GameState.CurrentPlayer.Money);
            Assert.AreEqual(15, GameState.CurrentShip.Cargo["sugar"]);
            Assert.IsTrue(vessel.SetCargoMass(270));
            BuyOne();
            Assert.AreEqual(764, GameState.CurrentPlayer.Money);
            Assert.AreEqual(777, Read("SELECT json_extract(opening_json,'$.money') FROM market_state"));
            Assert.AreEqual(15, Read("SELECT json_extract(opening_json,'$.cargo.sugar') FROM market_state"));
            Assert.AreEqual(1, Read("SELECT rules_version FROM market_state"));
            Reopen();
            Assert.AreEqual(288, vessel.CargoMass);
            Assert.AreEqual(16, GameState.CurrentShip.Cargo["sugar"]);
            Assert.AreEqual(42, GameState.CurrentShip.Hull);
            Assert.AreEqual(764, GameState.CurrentPlayer.Money);
        }

        [Test]
        public void MarketSave_UnknownV2CargoRemainsReadableButCannotUpgrade()
        {
            Sql(@"DROP TABLE asset_postings; DROP TABLE trade_receipts; DROP TABLE market_state;
                PRAGMA user_version=2; UPDATE players SET money=777;
                UPDATE ships SET hull=42,cargo_json='{""salt"":15}'");
            var before = File.ReadAllBytes(file);
            Reopen();
            Assert.AreEqual(777, GameState.CurrentPlayer.Money);
            Assert.AreEqual(15, GameState.CurrentShip.Cargo["salt"]);
            Assert.AreEqual(42, GameState.CurrentShip.Hull);
            Assert.Throws<InvalidOperationException>(SaveSystem.Save);
            Assert.Throws<InvalidOperationException>(SaveSystem.EnsureSchemaAndSeed);
            Assert.AreNotEqual(TradeStatus.Applied, market.Execute("unknown", Buy()).Status);
            Assert.AreEqual(2, Read("PRAGMA user_version"));
            CollectionAssert.AreEqual(before, File.ReadAllBytes(file));
        }

        [Test]
        public void MarketSave_ReplayDoesNotRequireActiveScene()
        {
            BuyOne();
            var q = host.FindReceipt("initial").Quote;
            var detached = SaveSystem.OpenTradeHost(vessel, () => throw new Exception("capture should not run"),
                () => throw new Exception("access should not run"));
            Assert.AreEqual("initial", detached.FindReceipt("initial").OrderId);
            Assert.IsNull(detached.FindReceipt("unknown"));
            Assert.AreEqual(TradeStatus.Replay, new Market(detached).Execute("initial", q).Status);
            Sql("UPDATE save_revision SET revision='other-writer'");
            Assert.IsNotNull(detached.FindReceipt("initial"));
            Assert.IsTrue(detached.RequiresReload);
            Assert.IsNull(detached.Read(null));
            Assert.AreEqual(1, Read("SELECT COUNT(*) FROM trade_receipts"));
        }

        [Test]
        public void MarketSave_ClockChangeDuringAuthorizationCannotPublish()
        {
            int calls = 0;
            var q = Buy();
            var test = new Market(SaveSystem.OpenTradeHost(vessel, Capture, () =>
            {
                if (++calls == 2)
                {
                    clock.Advance();
                    vessel.Step(clock.Current, waves);
                }
                return port;
            }));
            Assert.AreNotEqual(TradeStatus.Applied, test.Execute("mid-step", q).Status);
            Assert.AreEqual(500, GameState.CurrentPlayer.Money);
            Assert.IsNull(GameState.Voyage);
            Assert.AreEqual(0, Read("SELECT COUNT(*) FROM trade_receipts"));
        }
    }
}
