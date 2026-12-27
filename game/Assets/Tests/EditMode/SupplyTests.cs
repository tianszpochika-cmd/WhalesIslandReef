using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Whalebone.Systems.Crew;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;
using Whalebone.Systems.Survival;
using static Whalebone.Systems.Survival.SupplyRules;

namespace Save.Tests
{
    /// <summary>每例独占测试库、天气时钟及备份目录。使用实际渔船、市场和 SQLite 事务。</summary>
#if !UNITY_5_3_OR_NEWER
    [NonParallelizable]
#endif
    public sealed class SupplyTests
    {
        private string _file, _dir;
        private string Backups => Path.Combine(_dir, "Backups");
        private FishingBoat boat;
        private WeatherClock clock;
        private SaveSystem.SavedSupplyHost host;
        private readonly SeaSampler sea = new SeaSampler(waves: false);
        private double x, y, z;
        private int captures;
        private bool deck, reachable;

        [SetUp]
        public void Begin()
        {
            _dir = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "wir-supply-" + Guid.NewGuid().ToString("N")));
            _file = Path.Combine(_dir, "save.db");
            SaveSystem.DbPath = _file;
            SaveSystem.LegacyDbPath = null;
            Assert.AreEqual(_file, Path.GetFullPath(SaveSystem.ResolveDbPath()));
            Assert.IsFalse(File.Exists(_file));
            GameState.Reset();
            SaveSystem.NewGame(new NewGameParams { CaptainName = "远航" });
            clock = new WeatherClock(68, 0, GameState.CurrentShip.Climate);
            captures = 0;
            deck = false;
            reachable = true;
            x = SpringX;
            y = SpringY;
            z = SpringZ;
            boat = new FishingBoat(IslandChart.Islet.BerthX, IslandChart.Islet.BerthZ, IslandChart.BerthHeading);
            host = null;
        }

        [TearDown]
        public void End()
        {
            GameState.Reset();
            SaveSystem.DbPath = null;
            SaveSystem.LegacyDbPath = null;
            if (Directory.Exists(Backups))
            {
                foreach (string file in Directory.GetFiles(Backups)) File.Delete(file);
                Directory.Delete(Backups);
            }
            if (Directory.Exists(_dir))
            {
                foreach (string file in Directory.GetFiles(_dir)) File.Delete(file);
                Directory.Delete(_dir);
            }
        }

        private VoyageSnapshot Capture()
        {
            captures++;
            return new VoyageSnapshot(clock.Seed, clock.Tick, boat.ExportSnapshot(), deck ? "deck" : "shore",
                deck ? -.75 : x, deck ? .51 : y, deck ? 0 : z, 0);
        }

        private void Bind() => host = SaveSystem.OpenSupplyHost(boat, Capture, () => reachable);

        private void Reopen()
        {
            GameState.Reset();
            Assert.IsTrue(SaveSystem.Load());
            var voyage = GameState.Voyage;
            if (voyage != null)
            {
                boat = FishingBoat.Restore(voyage.Boat);
                clock = new WeatherClock(voyage.Seed, voyage.Tick, GameState.CurrentShip.Climate);
                deck = voyage.Mode == "deck";
            }
            Bind();
        }

        private void MoveTo(long target)
        {
            Assert.GreaterOrEqual(target, clock.Tick);
            while (clock.Tick < target)
            {
                if (boat.Step(clock.Next, sea) != VesselStepResult.Anchored)
                    throw new InvalidOperationException("试验船没有保持锚泊");
                clock.Advance();
            }
        }

        private void Sql(string sql)
        {
            using var db = new SqliteDb(_file);
            db.Execute(sql);
        }

        private SupplyView Do(string id, SupplyAction action, int amount = 1)
        {
            var result = host.Execute(id, action);
            Assert.AreEqual(SupplyStatus.Applied, result.Status, id);
            Assert.AreEqual(amount, result.Amount);
            Assert.NotNull(result.View);
            return result.View;
        }

        [Test]
        public void Supply_IdleAndReadNeverWriteOrCapturePerTick()
        {
            var before = File.ReadAllBytes(_file);
            Bind();
            Assert.AreEqual(30000, host.NextDueTick);
            using (new FileStream(_file, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                for (int i = 0; i < 10000; i++)
                    if (host.Advance().Status != SupplyStatus.Ready) Assert.Fail();
                Assert.AreEqual(0, captures);
                Assert.AreEqual(20, host.Read().Water);
                Assert.AreEqual(1, captures);
            }
            CollectionAssert.AreEqual(before, File.ReadAllBytes(_file));
            Assert.IsFalse(Directory.Exists(Backups));
        }

        [Test]
        public void Supply_OldV3BeginsAtSavedTickBacksUpAndReplays()
        {
            MoveTo(31000);
            SaveSystem.SaveVoyage(Capture());
            string old = GameState.Revision;
            Reopen();
            Assert.AreEqual(61000, host.NextDueTick);
            Assert.IsFalse(Directory.Exists(Backups));
            Assert.AreEqual(24, Do("draw", SupplyAction.Water, 4).Water);
            string backup = Directory.GetFiles(Backups, "*.db").Single();
            Assert.AreEqual(old, SaveSystem.Inspect(backup).Revision);
            using (var db = new SqliteDb(backup, readOnly: true))
                Assert.IsNull(db.Query("SELECT json_extract(state_json,'$.survival') AS data FROM ships")[0]["data"]);
            Reopen();
            string revision = GameState.Revision;
            var repeat = host.Execute("draw", SupplyAction.Water);
            Assert.AreEqual(SupplyStatus.Replay, repeat.Status);
            Assert.AreEqual(4, repeat.Amount);
            Assert.AreEqual(24, repeat.View.Water);
            Assert.AreEqual(SupplyStatus.Invalid, host.Execute("draw", SupplyAction.Fruit).Status);
            Assert.IsFalse(host.RequiresReload);
            Assert.AreEqual(revision, GameState.Revision);
            MoveTo(61000);
            Assert.AreEqual(22, host.Advance().View.Water);
            Assert.AreEqual(1, Directory.GetFiles(Backups).Length);
        }

        [Test]
        public void Supply_SceneDistanceHeightDeckAndAnchorAreMandatory()
        {
            Bind();
            reachable = false;
            Assert.AreEqual(SupplyStatus.WrongPlace, host.Execute("try", SupplyAction.Water).Status);
            reachable = true;
            x = SpringX + SpringRadius + .002;
            Assert.AreEqual(SupplyStatus.WrongPlace, host.Read().Check(SupplyAction.Fruit));
            x = SpringX;
            y = SpringY + SpringHeight + .002;
            Assert.AreEqual(SupplyStatus.WrongPlace, host.Read().Check(SupplyAction.Wood));
            y = SpringY + SpringHeight;
            Assert.IsTrue(host.Read().AtSpring);
            Assert.AreEqual(SupplyStatus.WrongPlace, host.Read().Check(SupplyAction.Fish));
            deck = true;
            boat.Command(HelmSource.Player, VesselCommand.WeighAnchor);
            Assert.AreEqual(SupplyStatus.AnchorFirst, host.Execute("fish", SupplyAction.Fish).Status);
            Assert.IsFalse(Directory.Exists(Backups));
            boat.Command(HelmSource.Player, VesselCommand.DropAnchor);
            Assert.AreEqual(1, Do("fish", SupplyAction.Fish).Fish);
            Assert.AreEqual(SupplyStatus.Cooldown, host.Execute("fish2", SupplyAction.Fish).Status);
            Assert.AreEqual(SupplyStatus.Invalid, host.Execute("", SupplyAction.Fish).Status);
        }

        [Test]
        public void Supply_ToolImprovesYieldWithoutExceedingCapacity()
        {
            Bind();
            Assert.AreEqual(SupplyStatus.NeedWood, host.Read().Check(SupplyAction.Craft));
            Do("wood", SupplyAction.Wood, 2);
            var crafted = Do("basket", SupplyAction.Craft);
            Assert.IsTrue(crafted.Tool);
            Assert.AreEqual(0, crafted.Wood);
            Assert.AreEqual(8, crafted.WaterYield);
            Assert.AreEqual(SupplyStatus.AlreadyCrafted, host.Read().Check(SupplyAction.Craft));
            Assert.AreEqual(SupplyStatus.Cooldown, host.Read().Check(SupplyAction.Water));
            MoveTo(100);
            Do("first", SupplyAction.Water, 8);
            MoveTo(200);
            Do("second", SupplyAction.Water, 8);
            MoveTo(300);
            var limit = Do("last", SupplyAction.Water, 4);
            Assert.AreEqual(WaterMax, limit.Water);
            Assert.AreEqual(4, limit.WaterLeft);
            Assert.AreEqual(SupplyStatus.Full, host.Execute("over", SupplyAction.Water).Status);
            Reopen();
            Assert.IsTrue(host.Read().Tool);
            Assert.AreEqual(4, host.Read().WaterLeft);
            Assert.AreEqual(20, host.Read().Food);
            Assert.IsEmpty(GameState.CurrentShip.Cargo);
            Assert.AreEqual(500, GameState.CurrentPlayer.Money);
            Assert.AreEqual(0, boat.CargoMass);
        }

        [Test]
        public void Supply_SourceDepletionRefreshesOnceAtMidnight()
        {
            Bind();
            Do("w1", SupplyAction.Wood, 2);
            Do("craft", SupplyAction.Craft);
            MoveTo(100);
            Do("w2", SupplyAction.Wood, 3);
            MoveTo(200);
            Do("w3", SupplyAction.Wood, 3);
            MoveTo(300);
            Do("w4", SupplyAction.Wood, 3);
            MoveTo(400);
            Do("w5", SupplyAction.Wood, 1);
            Do("fire", SupplyAction.Light);
            Assert.AreEqual(SupplyStatus.Empty, host.Read().Check(SupplyAction.Wood));
            MoveTo(39999);
            Assert.AreEqual(0, host.Advance().View.WoodLeft);
            MoveTo(40000);
            var midnight = host.Advance().View;
            Assert.AreEqual(6, midnight.WoodLeft);
            Assert.AreEqual(100000, midnight.NextRefreshTick);
            Assert.AreEqual(18, midnight.Water);
            Reopen();
            Assert.AreEqual(SupplyStatus.Ready, host.Advance().Status);
            Assert.AreEqual(6, host.Read().WoodLeft);
            Assert.AreEqual(9, host.Read().Wood);
        }

        [Test]
        public void Supply_CatchCookLightAndRainHaveDistinctCosts()
        {
            Bind();
            deck = true;
            Do("fish", SupplyAction.Fish);
            deck = false;
            Assert.AreEqual(SupplyStatus.NeedFire, host.Read().Check(SupplyAction.Cook));
            Do("fuel", SupplyAction.Wood, 2);
            var fire = Do("camp", SupplyAction.Light);
            Assert.AreEqual(2101, fire.FireUntil);
            Assert.AreEqual(1, fire.Wood);
            Assert.AreEqual(SupplyStatus.AlreadyLit, fire.Check(SupplyAction.Light));
            var cook = Do("meal", SupplyAction.Cook, 2);
            Assert.AreEqual(22, cook.Food);
            Assert.AreEqual(0, cook.Fish);
            Assert.AreEqual(SupplyStatus.NeedFish, cook.Check(SupplyAction.Cook));
            var torch = Do("light", SupplyAction.Torch);
            Assert.AreEqual(0, torch.Wood);
            Assert.AreEqual(2101, torch.TorchUntil);
            Assert.IsTrue(torch.Torch);
            Reopen();
            Assert.IsTrue(host.Read().Fire);
            var cold = Do("putout", SupplyAction.Extinguish);
            Assert.IsFalse(cold.Fire);
            Assert.IsTrue(cold.Torch);
            MoveTo(2101);
            var rain = host.Advance().View;
            Assert.IsTrue(rain.Raining);
            Assert.IsFalse(rain.Torch);
            Assert.AreEqual(SupplyStatus.Rain, host.Execute("wet", SupplyAction.Light).Status);
            Assert.AreEqual(22, rain.Food);
        }

        [Test]
        public void Supply_FreshBatchesExpireAndFruitPrecedesRations()
        {
            Bind();
            Do("a", SupplyAction.Fruit, 2);
            MoveTo(100);
            Do("b", SupplyAction.Fruit, 2);
            MoveTo(200);
            Do("c", SupplyAction.Fruit, 2);
            deck = true;
            Do("raw", SupplyAction.Fish);
            MoveTo(60000);
            var day = host.Advance().View;
            Assert.AreEqual(20, day.Food);
            Assert.AreEqual(4, day.Fruit);
            Assert.AreEqual(120100, day.FruitExpires);
            Assert.AreEqual(16, day.Water);
            MoveTo(60200);
            Assert.AreEqual(1, host.Advance().View.Spoiled);
            MoveTo(120000);
            SaveSystem.SaveVoyage(Capture());
            Reopen();
            Assert.AreEqual(2, host.Read().Fruit);
            Assert.AreEqual(120200, host.NextDueTick);
            MoveTo(120200);
            var later = host.Advance().View;
            Assert.AreEqual(3, later.Spoiled);
            Assert.AreEqual(0, later.Fruit);
            Assert.AreEqual(20, later.Food);
        }

        [Test]
        public void Supply_ShortageAndRepaymentSurviveSaveAndReload()
        {
            Bind();
            MoveTo(660000);
            var debt = host.Advance().View;
            Assert.AreEqual(2, debt.People);
            Assert.AreEqual(24, debt.WaterMissed);
            Assert.AreEqual(2, debt.FoodMissed);
            Assert.AreEqual(2, debt.WaterDebt);
            Assert.AreEqual(2, debt.FoodDebt);
            Assert.IsFalse(debt.CanSprint);
            Assert.AreEqual(.55, debt.OarPower);
            var wet = Do("wet", SupplyAction.Water, 4);
            Assert.AreEqual(2, wet.Water);
            Assert.AreEqual(0, wet.WaterDebt);
            Assert.AreEqual(.85, wet.OarPower);
            MoveTo(660100);
            var fed = Do("feed", SupplyAction.Fruit, 2);
            Assert.AreEqual(0, fed.Fruit);
            Assert.IsTrue(fed.CanSprint);
            Assert.AreEqual(1, fed.OarPower);
            Reopen();
            Assert.AreEqual(24, host.Read().WaterMissed);
            Assert.AreEqual(2, host.Read().FoodMissed);
            Assert.IsFalse(host.Read().Thirsty);
            Assert.IsFalse(host.Read().Hungry);
        }

        [Test]
        public void Supply_ExtraCrewConsumesOnlyFromNextRation()
        {
            Bind();
            MoveTo(30000);
            Assert.AreEqual(18, host.Advance().View.Water);
            var member = CrewMember.Create("new_crew", "新水手");
            GameState.CurrentShip.CrewIds.Add(member.Id);
            GameState.PublishCrew(new[] { member });
            SaveSystem.SaveVoyage(Capture());
            Assert.AreEqual(3, host.Read().People);
            MoveTo(60000);
            var view = host.Advance().View;
            Assert.AreEqual(15, view.Water);
            Assert.AreEqual(17, view.Food);
            Reopen();
            Assert.AreEqual(3, host.Read().People);
            Assert.AreEqual(15, host.Read().Water);
        }

        [Test]
        public void Supply_FailedFirstBackupPreservesWorldAndBacksOff()
        {
            Bind();
            File.WriteAllText(Backups, "occupied");
            var bytes = File.ReadAllBytes(_file);
            var ship = GameState.CurrentShip;
            string revision = GameState.Revision;
            MoveTo(30000);
            Assert.AreEqual(SupplyStatus.BackupFailed, host.Advance().Status);
            Assert.AreEqual(30500, host.NextDueTick);
            int before = captures;
            Assert.AreEqual(SupplyStatus.Ready, host.Advance().Status);
            Assert.AreEqual(before, captures);
            Assert.AreEqual(20, ship.Supplies["water"]);
            Assert.AreSame(ship, GameState.CurrentShip);
            Assert.AreEqual(revision, GameState.Revision);
            CollectionAssert.AreEqual(bytes, File.ReadAllBytes(_file));
            File.Delete(Backups);
            MoveTo(30500);
            Assert.AreEqual(18, host.Advance().View.Water);
        }

        [Test]
        public void Supply_FaultAndRecordMutationRollBackWithoutPublishing()
        {
            Bind();
            Do("first", SupplyAction.Fruit, 2);
            MoveTo(100);
            var ship = GameState.CurrentShip;
            var pose = GameState.Voyage;
            string revision = GameState.Revision;
            foreach (var body in new[]
            {
                "SELECT RAISE(ABORT,'stop')",
                "UPDATE ships SET supplies_json=json_set(supplies_json,'$.water',39)",
                "UPDATE ships SET state_json=json_set(state_json,'$.survival.history[1][1]','other')"
            })
            {
                Sql("CREATE TRIGGER fault AFTER INSERT ON ships BEGIN " + body + "; END;");
                var before = File.ReadAllBytes(_file);
                Assert.AreEqual(SupplyStatus.SaveFailed, host.Execute("second", SupplyAction.Water).Status);
                Assert.AreSame(ship, GameState.CurrentShip);
                Assert.AreSame(pose, GameState.Voyage);
                Assert.AreEqual(revision, GameState.Revision);
                Assert.AreEqual(20, ship.Supplies["water"]);
                Assert.AreEqual(24, host.Read().WaterLeft);
                CollectionAssert.AreEqual(before, File.ReadAllBytes(_file));
                Sql("DROP TRIGGER fault");
            }
            Assert.AreEqual(24, Do("second", SupplyAction.Water, 4).Water);
        }

        [Test]
        public void Supply_StaleHostAndDirectStockEditsCannotWrite()
        {
            Bind();
            Do("first", SupplyAction.Fruit, 2);
            MoveTo(100);
            GameState.CurrentShip.Supplies["water"] = 40;
            Assert.Throws<InvalidOperationException>(SaveSystem.Save);
            Assert.AreEqual(SupplyStatus.SaveFailed, host.Execute("wrong", SupplyAction.Wood).Status);
            GameState.CurrentShip.Supplies["water"] = 20;
            var duplicateHost = SaveSystem.OpenSupplyHost(boat, Capture, () => true);
            Sql("UPDATE save_revision SET revision='newer'");
            Assert.AreEqual(SupplyStatus.Conflict, duplicateHost.Execute("first", SupplyAction.Fruit).Status);
            Assert.IsTrue(duplicateHost.RequiresReload);
            Assert.AreEqual(SupplyStatus.Conflict, host.Execute("stale", SupplyAction.Wood).Status);
            Assert.IsTrue(host.RequiresReload);
            Assert.AreEqual(0, GameState.CurrentShip.Supplies["wood"]);
            var old = host;
            Reopen();
            Assert.IsNull(old.Read());
            Assert.AreEqual(0, host.Read().Wood);
            SaveSystem.NewGame(new NewGameParams { ConfirmedRevision = GameState.Revision });
            Assert.IsNull(host.Read());
            Assert.AreEqual(20, GameState.CurrentShip.Supplies["water"]);
            Assert.IsFalse(GameState.CurrentShip.Supplies.ContainsKey("wood"));
        }

        [Test]
        public void Supply_OfflineDamageNeverRegeneratesStockOrHistory()
        {
            Bind();
            Do("draw", SupplyAction.Water, 4);
            byte[] source = File.ReadAllBytes(_file);
            foreach (var change in new[]
            {
                "supplies_json=json_set(supplies_json,'$.water',25)",
                "state_json=json_remove(state_json,'$.survival')",
                "state_json=json_set(state_json,'$.survival.version',99)",
                "state_json=json_set(state_json,'$.survival.history[0][1]','changed')",
                "state_json=json_set(state_json,'$.survival.tick',15)"
            })
            {
                File.WriteAllBytes(_file, source);
                Sql("UPDATE ships SET " + change);
                var before = File.ReadAllBytes(_file);
                Assert.AreEqual(SaveStatus.Corrupt, SaveSystem.Preview().Status);
                Assert.IsFalse(SaveSystem.Load());
                Assert.Catch<Exception>(SaveSystem.Save);
                CollectionAssert.AreEqual(before, File.ReadAllBytes(_file));
            }
        }

        [Test]
        public void Supply_UnsupportedLegacyStoresArePreviewOnly()
        {
            byte[] source = File.ReadAllBytes(_file);
            foreach (int version in new[] { 1, 2, 3 })
            foreach (var json in new[] { "{\"water\":9}", "{\"food\":2}", "{\"water\":-1,\"food\":2}",
                "{\"water\":40,\"food\":41}", "{\"water\":2,\"food\":3,\"old\":1}" })
            {
                File.WriteAllBytes(_file, source);
                using (var db = new SqliteDb(_file))
                {
                    db.Execute("UPDATE ships SET supplies_json=?,state_json=json_remove(state_json,'$.weather_model')", json);
                    if (version < 3)
                        db.Execute("DROP TABLE asset_postings; DROP TABLE trade_receipts; DROP TABLE market_state; PRAGMA user_version=2");
                    if (version == 1) db.Execute("DROP TABLE save_revision; PRAGMA user_version=1");
                }
                var bytes = File.ReadAllBytes(_file);
                var preview = SaveSystem.Preview();
                Assert.AreEqual(SaveStatus.LegacyReadOnly, preview.Status);
                Assert.AreEqual(SaveMigrationIssue.UnsupportedStores, preview.MigrationIssue);
                Assert.AreEqual(version, preview.Version);
                Assert.IsFalse(SaveSystem.LoadCurrent(preview));
                Assert.IsFalse(SaveSystem.UpgradeAndLoad(preview).Succeeded);
                Assert.Throws<InvalidOperationException>(() => SaveSystem.NewGame(
                    new NewGameParams { ConfirmedRevision = preview.Revision, ConfirmedLegacy = preview }));
                Assert.Throws<InvalidOperationException>(() => SaveSystem.NewGame(
                    new NewGameParams { ConfirmedRevision = preview.Revision }));
                Assert.IsTrue(SaveSystem.Load()); // 兼容已有只读工具，菜单只使用上面的 LoadCurrent。
                Assert.AreEqual(WeatherModel.Legacy, GameState.CurrentShip.Climate);
                Assert.Throws<InvalidOperationException>(SaveSystem.Save);
                Assert.Throws<InvalidOperationException>(() => SaveSystem.SaveVoyage(Capture()));
                Assert.Throws<InvalidOperationException>(SaveSystem.EnsureSchemaAndSeed);
                Assert.Throws<InvalidOperationException>(Bind);
                Assert.IsFalse(Directory.Exists(Backups));
                CollectionAssert.AreEqual(bytes, File.ReadAllBytes(_file));
            }
        }

        [Test]
        public void Supply_RecheckSceneBeforePublishAndRejectForeignEdits()
        {
            int checks = 0;
            host = SaveSystem.OpenSupplyHost(boat, Capture, () =>
            {
                if (++checks == 2) x += 2;
                return true;
            });
            var original = File.ReadAllBytes(_file);
            string revision = GameState.Revision;
            Assert.AreEqual(SupplyStatus.Unavailable, host.Execute("bad_scene", SupplyAction.Fruit).Status);
            Assert.IsFalse(host.RequiresReload);
            Assert.IsFalse(SaveSystem.ChangedOnDisk());
            Assert.AreEqual(revision, GameState.Revision);
            Assert.IsFalse(GameState.CurrentShip.Supplies.ContainsKey("fruit"));
            CollectionAssert.AreEqual(original, File.ReadAllBytes(_file));
            x = SpringX;
            Do("bad_scene", SupplyAction.Fruit, 2);
            GameState.CurrentShip.Supplies["water"]++;
            Assert.Throws<InvalidOperationException>(() => SaveSystem.SaveVoyage(Capture()));
            Reopen();
            Assert.AreEqual(20, host.Read().Water);
        }

        [Test]
        public void Supply_MarketAndF5SettleEachIntervalExactlyOnce()
        {
            var town = IslandChart.Town;
            x = town.LandingX;
            y = town.LandingY;
            z = town.LandingZ;
            boat = new FishingBoat(town.BerthX, town.BerthZ, IslandChart.BerthHeading);
            Bind();
            Assert.IsFalse(host.Read().AtSpring);
            var trade = SaveSystem.OpenTradeHost(boat, Capture, () => Goods.Town);
            var market = new Market(trade);
            MoveTo(30000);
            var buy = market.Quote(TradeSide.Buy, "sugar", 1);
            Assert.AreEqual(TradeStatus.Applied, market.Execute("buy", buy.Quote).Status);
            Assert.AreEqual(18, host.Read().Water);
            Assert.AreEqual(18, boat.CargoMass);
            Assert.AreEqual(1, GameState.CurrentShip.Cargo["sugar"]);
            SaveSystem.SaveVoyage(Capture());
            Assert.AreEqual(18, host.Read().Water);
            Assert.AreEqual(SupplyStatus.Ready, host.Advance().Status);
            MoveTo(60000);
            Assert.AreEqual(TradeCommit.Committed, trade.AdvanceMarketDay());
            Assert.AreEqual(16, host.Read().Water);
            Assert.AreEqual(18, host.Read().Food);
            Assert.AreEqual(TradeStatus.Replay, market.Execute("buy", buy.Quote).Status);
            Reopen();
            Assert.AreEqual(16, host.Read().Water);
            Assert.AreEqual(18, host.Read().Food);
            Assert.AreEqual(1, Directory.GetFiles(Backups, "*.db").Length);
        }
    }
}
