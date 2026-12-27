using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using NUnit.Framework;
using Whalebone.Systems.Save;
using Whalebone.Systems.Crew;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Events;
using Whalebone.Systems.Survival;
using Whalebone.Systems.Ecology;

namespace Save.Tests
{
    /// <summary>真实母船、桨力、天气、SQLite 与系统事务。每项仅使用各自新建的临时世界。</summary>
#if !UNITY_5_3_OR_NEWER
    [NonParallelizable]
#endif
    public sealed class SkiffSaveTests
    {
        private string _dir, _file;
        private string Backups => Path.Combine(_dir, "Backups");
        private FishingBoat mother;
        private WeatherClock clock;
        private SeaSampler sea;
        private SkiffSession craft;
        private SkiffFoot feet;
        private IslandSite site;
        private SaveSystem.SavedSupplyHost stores;
        private SaveSystem.SavedWatchHost duty;
        private SaveSystem.SavedEventHost journal;
        private SaveSystem.SavedCampRest camp;
        private static string Captain => GameState.CurrentPlayer.Id;
        private static ShipState Ship => GameState.CurrentShip;

        [SetUp]
        public void Begin()
        {
            _dir = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "wir-tender-" + Guid.NewGuid().ToString("N")));
            _file = Path.Combine(_dir, "save.db");
            SaveSystem.DbPath = _file;
            SaveSystem.LegacyDbPath = null;
            Assert.AreEqual(_file, Path.GetFullPath(SaveSystem.ResolveDbPath()));
            Assert.IsFalse(File.Exists(_file));
            GameState.Reset();
            SaveSystem.NewGame(new NewGameParams { CaptainName = "渡岸" });
            sea = new SeaSampler();
            duty = null;
            stores = null;
            journal = null;
            camp = null;
        }

        [TearDown]
        public void End()
        {
            GameState.Reset();
            SaveSystem.DbPath = null;
            SaveSystem.LegacyDbPath = null;
            if (Directory.Exists(Backups))
            {
                foreach (var path in Directory.GetFiles(Backups)) File.Delete(path);
                Directory.Delete(Backups);
            }
            if (Directory.Exists(_dir))
            {
                foreach (var path in Directory.GetFiles(_dir)) File.Delete(path);
                Directory.Delete(_dir);
            }
        }

        private void Sql(string sql)
        {
            using var db = new SqliteDb(_file);
            db.Execute(sql);
        }

        private static object Query(string file, string sql)
        {
            using var db = new SqliteDb(file, readOnly: true);
            return db.Query(sql).Single().Values.Single();
        }

        private static Dictionary<string, object> Data(string file) =>
            SaveJson.ParseDict((string)Query(file, "SELECT state_json FROM ships"));

        private static int VoyageVersion(string file) =>
            SaveJson.GetInt((Dictionary<string, object>)Data(file)["voyage"], "version");

        private void Bind(IslandSite island, bool offPier = false, bool systems = false)
        {
            site = island;
            var old = GameState.Voyage;
            mother = old == null
                ? new FishingBoat(site.BerthX + (offPier ? 2 : 0), site.BerthZ + (offPier ? 8 : 0), 90)
                : FishingBoat.Restore(old.Boat);
            if (old == null) mother.AssignHelm(HelmSource.None);
            clock = new WeatherClock(old?.Seed ?? 68, old?.Tick ?? 0, Ship.Climate);
            craft = SaveSystem.OpenSkiff(mother, clock, sea, gate => true);
            feet = old?.Skiff?.ShoreFoot ?? new SkiffFoot(Captain, SkiffSurface.MotherDeck, 0, .51, .60, 90);
            if (!systems) return;
            duty = SaveSystem.OpenWatchHost(mother, clock, () => null, () => !craft.HoldsMother);
            stores = SaveSystem.OpenSupplyHost(mother, Pose, () => true);
            journal = SaveSystem.OpenEventHost(mother, clock, Pose, stores, duty);
            camp = SaveSystem.OpenCampRest(mother, clock, Pose, () => true);
        }

        private VoyageSnapshot Pose()
        {
            var boat = mother.ExportSnapshot();
            if (craft.Mode == SkiffMode.Rowing)
                return new VoyageSnapshot(clock.Seed, clock.Tick, boat, "skiff", 0, 0, 0, 0, craft.Capture());
            return new VoyageSnapshot(clock.Seed, clock.Tick, boat,
                feet.Surface == SkiffSurface.Shore ? "shore" : "deck",
                feet.X, feet.Y, feet.Z, feet.Yaw, craft.Capture(feet));
        }

        private void Launch()
        {
            Assert.AreEqual(SkiffResult.Ready, craft.Plan(SkiffSide.Port, out var route));
            Assert.AreEqual(SkiffResult.Launched, craft.Launch(SkiffSide.Port, route.Mother.Foot));
        }

        private void Save() => SaveSystem.SaveVoyage(Pose());

        private void Reopen()
        {
            bool systems = duty != null;
            var pose = Pose();
            var stamp = GameState.Revision;
            var before = File.ReadAllBytes(_file);
            GameState.Reset();
            var check = SaveSystem.Preview();
            Assert.AreEqual(SaveStatus.Ready, check.Status);
            Assert.IsTrue(SaveSystem.LoadCurrent(check));
            Bind(site, systems: systems);
            Assert.AreEqual(stamp, GameState.Revision);
            Assert.IsTrue(MarketStore.SameVoyage(pose, GameState.Voyage));
            Assert.IsTrue(MarketStore.SameVoyage(pose, Pose()));
            CollectionAssert.AreEqual(before, File.ReadAllBytes(_file));
        }

        private void Stroke(double drive, double turn)
        {
            if (mother.Step(clock.Next, sea, IslandChart.CanOccupy) != VesselStepResult.Anchored)
                throw new InvalidOperationException("母船移动");
            clock.Advance();
            var result = craft.Step(Captain, drive, turn);
            if (!(result is SkiffResult.Advanced or SkiffResult.Blocked or SkiffResult.Tied))
                throw new InvalidOperationException("操艇失败 " + result);
            if (duty == null) return;
            if (!duty.Advance()) throw new InvalidOperationException("值更失步");
            if (clock.Tick >= stores.NextDueTick)
                Assert.AreEqual(SupplyStatus.Applied, stores.Advance().Status);
            if (clock.Tick >= journal.NextDueTick)
            {
                var status = journal.Step();
                Assert.IsTrue(status is EventStatus.Ineligible or EventStatus.Miss or EventStatus.Hit);
            }
            if (camp.Active) camp.Step();
        }

        // 与航海测试同样只给真实桨力。每步同时推进母船，不能把保存的结果坐标直接塞入小艇。
        private void Row(SkiffPoint goal, bool reverse = false, bool align = false)
        {
            double Bearing() => (Math.Atan2(goal.X - craft.X, goal.Z - craft.Z) * 180 / Math.PI +
                (reverse ? 540 : 360)) % 360;
            double start = Bearing(), tolerance = align ? .11 : .19;
            for (int i = 0; i < 3000; ++i)
            {
                double d = goal.Distance(craft.X, craft.Z);
                if (d <= tolerance && craft.Speed <= (align ? .13 : .2) && Math.Abs(craft.YawRate) <= 9 &&
                    (!align || SkiffWater.Parallel(craft.Heading, goal.Heading) <= 10)) return;
                double limit = d < .5 ? 8 : 13;
                double heading = align ? start + Math.Max(-limit, Math.Min(limit, SkiffRig.Delta(Bearing(), start))) :
                    d <= tolerance ? craft.Heading : Bearing();
                double error = SkiffRig.Delta(heading, craft.Heading);
                double a = craft.Heading * Math.PI / 180;
                double speed = craft.VelocityEast * Math.Sin(a) + craft.VelocityNorth * Math.Cos(a);
                double wanted = d <= tolerance || Math.Abs(error) > 35 ? 0 :
                    Math.Min(.91, Math.Sqrt(Math.Max(0, .7 * (d - .045))));
                Stroke(SkiffRig.Clip(((reverse ? -wanted : wanted) - speed) * 5.8),
                    SkiffRig.Clip((error - .24 * craft.YawRate) / 15));
            }
            Assert.Fail("未能靠近真实交接点");
        }

        private void Land()
        {
            Row(craft.Route.ClearSide, align: true);
            Row(craft.Route.Outer);
            Row(craft.Route.Approach);
            Row(craft.Route.Pier.Water, align: true);
            Assert.AreEqual(SkiffResult.Landed, craft.Land(Captain));
            feet = craft.Route.Pier.Foot;
        }

        private void Home()
        {
            Assert.AreEqual(SkiffResult.Boarded, craft.Board(feet));
            Row(craft.Route.Approach, true, true);
            Row(craft.Route.Outer);
            Row(craft.Route.ClearSide);
            Row(craft.Route.Mother.Water, true, true);
            feet = craft.Route.Mother.Foot;
            Assert.AreEqual(SkiffResult.Recovered, craft.Recover(Captain));
            Save();
        }

        [Test]
        public void Tender_OffPierColdRoundTrip()
        {
            Bind(IslandChart.Village, true);
            double x = mother.X, z = mother.Z;
            Save();
            string revision = GameState.Revision;
            Assert.AreEqual(1, VoyageVersion(_file));
            Launch();
            Save();
            Assert.AreEqual(3, VoyageVersion(_file));
            Assert.AreEqual("open_sea", GameState.CurrentPlayer.Location.Type);
            Assert.AreEqual((float)craft.X, GameState.CurrentPlayer.Location.X);
            Assert.AreEqual((float)craft.Z, GameState.CurrentPlayer.Location.Y);
            Reopen();
            Land();
            Stroke(0, 0);
            Save();
            Assert.AreEqual("shore", GameState.Voyage.Mode);
            Assert.AreEqual(site.Id, GameState.Voyage.ShoreId);
            Assert.IsNull(GameState.Voyage.BerthId);
            Assert.AreEqual(site.Id, GameState.CurrentPlayer.Location.PortId);
            Reopen();
            Home();
            Assert.AreEqual("deck", GameState.Voyage.Mode);
            Assert.IsNull(GameState.Voyage.Skiff);
            Assert.AreEqual(1, VoyageVersion(_file));
            Reopen();
            Assert.AreEqual(x, mother.X);
            Assert.AreEqual(z, mother.Z);
            Assert.IsNull(IslandChart.MooredAt(mother));
            var copy = Directory.GetFiles(Backups, "*.db").Single();
            Assert.AreEqual(revision, SaveSystem.Inspect(copy).Revision);
            Launch();
            Save();
            Assert.AreEqual(1, Directory.GetFiles(Backups, "*.db").Length);
        }

        [Test]
        public void Tender_MidStrokeKeepsVelocity()
        {
            Bind(IslandChart.Town);
            Launch();
            for (int i = 0; i < 20; i++) Stroke(.6, .2);
            Assert.Greater(craft.Speed, .01);
            var previous = craft;
            Save();
            Reopen();
            Assert.AreEqual(previous.Height, craft.Height);
            Assert.AreEqual(previous.Pitch, craft.Pitch);
            Assert.AreEqual(previous.Roll, craft.Roll);
            Assert.Throws<InvalidOperationException>(() => SaveSystem.OpenSkiff(mother, clock, sea, gate => true));
            Assert.Throws<InvalidOperationException>(() => SaveSystem.OpenSkiff(
                FishingBoat.Restore(GameState.Voyage.Boat), clock, sea, gate => true));
        }

        [Test]
        public void Tender_TruePierStillCannotTradeOrHire()
        {
            Bind(IslandChart.Town);
            feet = new SkiffFoot(Captain, SkiffSurface.Shore, site.LandingX, site.LandingY, site.LandingZ);
            var log = SaveSystem.OpenPassageLog(mother, Pose);
            Assert.AreEqual(PassageStatus.Registered, log.Observe());
            var approval = log.Read();
            var hire = SaveSystem.OpenHiringDesk(mother, Pose);
            Assert.AreEqual(HiringStatus.Ready, hire.Check(0, approval));
            var market = new Market(SaveSystem.OpenTradeHost(mother, Pose, () => site.Id));
            var quote = market.Quote(TradeSide.Buy, "sugar", 1).Quote;
            Assert.IsNotNull(quote);
            Launch();
            int reads = 0;
            var independent = SaveSystem.OpenPassageLog(mother, () => { reads++; return Pose(); });
            Assert.IsNull(independent.Read());
            Assert.AreEqual(PassageStatus.Unavailable, independent.Observe());
            Assert.AreEqual(PassageStatus.Unavailable, independent.PreviewPayroll(approval, PayChoice.Wages).Status);
            Assert.AreEqual(0, reads, "离艇时必须先拒绝访问，不能落入交易现场回调");
            Assert.AreNotEqual(TradeStatus.Applied, market.Execute("miss", quote).Status);
            Land();
            Assert.AreEqual(site.Id, Pose().BerthId);
            Assert.IsFalse(PassageTrail.Landed(Pose(), site.Id));
            Assert.AreEqual(HiringStatus.Away, hire.Sign(0, approval));
            Assert.IsNull(market.Quote(TradeSide.Buy, "sugar", 1).Quote);
            Assert.AreNotEqual(PassageStatus.Returned, log.Observe());
            Assert.IsNull(log.Read());
            Assert.AreEqual(500, GameState.CurrentPlayer.Money);
            Assert.AreEqual(1, Ship.CrewIds.Count);
            Assert.AreEqual(0, Ship.Cargo.Count);
            Save();
            Reopen();
            Assert.IsNull(SaveSystem.OpenTradeHost(mother, Pose, () => site.Id).Read(null));
        }

        [Test]
        public void Tender_SpringCannotSupplyButClockContinues()
        {
            Bind(IslandChart.Islet, systems: true);
            Assert.AreEqual(CrewDecision.Allowed, duty.AssignLookout(GameState.CrewAgents.Single()));
            Launch();
            Save();
            Assert.AreEqual(1, Directory.GetFiles(Backups, "*.db").Length);
            Land();
            feet = new SkiffFoot(Captain, SkiffSurface.Shore, ReefPatch.X, ReefPatch.Y, ReefPatch.Z);
            Assert.AreEqual(site.Id, Pose().BerthId);
            Save();
            Reopen();
            Assert.IsFalse(stores.Read().AtSpring);
            Assert.AreEqual(CampStatus.TooFar, camp.Begin("rest"));
            foreach (SupplyAction action in Enum.GetValues(typeof(SupplyAction)))
                if (action >= SupplyAction.Water && action <= SupplyAction.Torch)
                    Assert.AreEqual(SupplyStatus.WrongPlace, stores.Execute("test", action).Status);
            while (clock.Tick < 30000) Stroke(0, 0);
            Save();
            int count = journal.Count;
            int water = stores.Read().Water;
            Assert.Less(water, 20);
            Reopen();
            Assert.AreEqual(water, stores.Read().Water);
            Assert.AreEqual(count, journal.Count);
            Assert.AreEqual(30000, duty.Readings.Tick);
            Assert.AreEqual(30000, craft.Tick);
            Assert.AreEqual(30000, mother.LastTick);
            Assert.AreEqual(SkiffResult.TooFar, craft.Board(feet));
        }


        [Test]
        public void Tender_DeckSnapRequiresRecoveredSameTick()
        {
            Bind(IslandChart.Town);
            Launch();
            Save();
            VoyageSnapshot Deck(double z) => new VoyageSnapshot(clock.Seed, clock.Tick, mother.ExportSnapshot(),
                "deck", 0, .51, z, 90);
            var before = File.ReadAllBytes(_file);
            Assert.Throws<InvalidOperationException>(() => SaveSystem.SaveVoyage(Deck(.60)));
            feet = craft.Route.Mother.Foot;
            Assert.AreEqual(SkiffResult.Recovered, craft.Recover(Captain));
            Assert.Throws<InvalidOperationException>(() => SaveSystem.SaveVoyage(Deck(-.60)));
            Assert.Throws<InvalidOperationException>(() => SaveSystem.SaveVoyage(new VoyageSnapshot(
                clock.Seed, clock.Tick, mother.ExportSnapshot(), "shore", site.LandingX, site.LandingY, site.LandingZ, 0)));
            mother.Step(clock.Next, sea, IslandChart.CanOccupy);
            clock.Advance();
            Assert.Throws<InvalidOperationException>(() => SaveSystem.SaveVoyage(Deck(.60)));
            CollectionAssert.AreEqual(before, File.ReadAllBytes(_file));
            GameState.Reset();
            Assert.IsTrue(SaveSystem.Load());
            Bind(site);
            Assert.AreEqual(SkiffMode.Rowing, craft.Mode);
            Assert.AreEqual(0, clock.Tick);
        }

        [Test]
        public void Tender_RecoverRollbackAndRetry()
        {
            Bind(IslandChart.Village);
            Launch();
            Save();
            string active = GameState.Revision;
            feet = craft.Route.Mother.Foot;
            Assert.AreEqual(SkiffResult.Recovered, craft.Recover(Captain));
            Sql("CREATE TRIGGER stop BEFORE INSERT ON ships BEGIN SELECT RAISE(ABORT,'rollback'); END");
            byte[] before = File.ReadAllBytes(_file);
            Assert.Throws<InvalidOperationException>(Save);
            Assert.AreEqual(active, GameState.Revision);
            Assert.AreEqual(active, SaveSystem.Preview().Revision);
            Assert.AreEqual(SkiffMode.Rowing, GameState.Voyage.Skiff.Mode);
            CollectionAssert.AreEqual(before, File.ReadAllBytes(_file));
            Sql("DROP TRIGGER stop");
            Save();
            Assert.AreEqual(2, VoyageVersion(_file));
            Reopen();
            Assert.AreEqual(SkiffMode.Stowed, craft.Mode);
            Assert.AreEqual(site.Id, GameState.Voyage.BerthId);
        }

        [Test]
        public void Tender_ClockMotherAndOwnershipMismatch()
        {
            Bind(IslandChart.Town);
            Launch();
            Save();
            var first = Pose();
            var before = File.ReadAllBytes(_file);
            Stroke(.6, .1);
            Assert.Throws<InvalidOperationException>(() => SaveSystem.SaveVoyage(first));
            Assert.Throws<ArgumentException>(() => new VoyageSnapshot(clock.Seed, clock.Tick,
                mother.ExportSnapshot(), "skiff", 0, 0, 0, 0, first.Skiff));
            var other = craft.Capture().ToFields();
            other["ship"] = "foreign";
            var badOwner = new VoyageSnapshot(clock.Seed, clock.Tick, mother.ExportSnapshot(), "skiff",
                0, 0, 0, 0, SkiffSnapshot.FromFields(other));
            Assert.Throws<InvalidOperationException>(() => SaveSystem.SaveVoyage(badOwner));
            Assert.Throws<ArgumentException>(() => new VoyageSnapshot(clock.Seed, clock.Tick,
                mother.ExportSnapshot(), "skiff", 1, 0, 0, 0, craft.Capture()));
            var rightful = Pose();
            mother.AssignHelm(HelmSource.Player);
            Assert.Throws<InvalidOperationException>(() => SaveSystem.SaveVoyage(rightful));
            Assert.Throws<InvalidOperationException>(() => craft.Capture());
            CollectionAssert.AreEqual(before, File.ReadAllBytes(_file));
        }

        [Test]
        public void Tender_OnlyOriginalShoreAndFeet()
        {
            Bind(IslandChart.Village, true);
            Launch();
            Land();
            Save();
            var frame = Pose();
            var port = IslandChart.Town;
            Assert.Throws<ArgumentException>(() => new VoyageSnapshot(clock.Seed, clock.Tick, frame.Boat, "shore",
                frame.X + .1, frame.Y, frame.Z, frame.Yaw, frame.Skiff));
            Assert.Throws<ArgumentException>(() => new VoyageSnapshot(clock.Seed, clock.Tick, frame.Boat, "shore",
                frame.X, frame.Y + .1, frame.Z, frame.Yaw, frame.Skiff));
            Assert.Throws<ArgumentException>(() => new VoyageSnapshot(clock.Seed, clock.Tick, frame.Boat, "shore",
                frame.X, frame.Y, frame.Z, frame.Yaw + 1, frame.Skiff));
            Assert.Throws<ArgumentException>(() => new VoyageSnapshot(clock.Seed, clock.Tick, frame.Boat, "shore",
                port.LandingX, port.LandingY, port.LandingZ, 0, frame.Skiff));
            var away = new SkiffFoot(Captain, SkiffSurface.Shore, port.LandingX, port.LandingY, port.LandingZ);
            Assert.Throws<FormatException>(() => craft.Capture(away));
            Assert.AreEqual(SkiffResult.TooFar, craft.Board(away));
            Assert.AreEqual(SkiffMode.Ashore, craft.Mode);
            Reopen();
        }

        [Test]
        public void Tender_MissingOrAlteredRecordIsReadOnly()
        {
            Bind(IslandChart.Village);
            Launch();
            Save();
            byte[] source = File.ReadAllBytes(_file);
            foreach (var update in new[]
            {
                "UPDATE save_revision SET revision=replace(revision,'skiff1_','')",
                "UPDATE ships SET state_json=json_remove(state_json,'$.voyage.skiff')",
                "UPDATE ships SET state_json=json_set(state_json,'$.voyage.skiff.ship','other')",
                "UPDATE ships SET state_json=json_set(state_json,'$.voyage.skiff.model',8)",
                "UPDATE ships SET state_json=json_set(state_json,'$.voyage.skiff.tick',1)",
                "UPDATE ships SET state_json=json_set(state_json,'$.voyage.skiff.eastEnd',0)",
                "UPDATE ships SET state_json=json_set(state_json,'$.voyage.skiff.x',6)",
                "UPDATE ships SET state_json=json_set(state_json,'$.voyage.skiff.vx',0.04)",
                "UPDATE ships SET state_json=json_set(state_json,'$.voyage.skiff.extra',0)",
                "UPDATE ships SET state_json=json_set(state_json,'$.voyage.skiffCheck','')",
                "UPDATE ships SET state_json=json_set(state_json,'$.voyage.berthId','')",
                "UPDATE players SET location_json=json_set(location_json,'$.x',0)"
            })
            {
                File.WriteAllBytes(_file, source);
                Sql(update);
                var changed = File.ReadAllBytes(_file);
                Assert.AreEqual(SaveStatus.Corrupt, SaveSystem.Preview().Status, update);
                Assert.IsFalse(SaveSystem.Load(), update);
                Assert.Catch(Save);
                CollectionAssert.AreEqual(changed, File.ReadAllBytes(_file));
            }
        }

        [Test]
        public void Tender_ValidFormatCannotForgeCaptainOrIsland()
        {
            Bind(IslandChart.Town, true);
            Launch();
            Save();
            var source = File.ReadAllBytes(_file);
            foreach (var pair in new Dictionary<string, object>
                { ["captain"] = "fake", ["ship"] = "fake", ["site"] = IslandChart.Village.Id,
                  ["model"] = (long)WeatherModel.Legacy })
            {
                File.WriteAllBytes(_file, source);
                var raw = Data(_file);
                var fields = (Dictionary<string, object>)raw["voyage"];
                var nested = (Dictionary<string, object>)fields["skiff"];
                nested[pair.Key] = pair.Value;
                var frame = Pose();
                raw["voyage"] = new VoyageSnapshot(frame.Seed, frame.Tick, frame.Boat, "skiff", 0, 0, 0, 0,
                    SkiffSnapshot.FromFields(nested)).ToFields();
                using (var db = new SqliteDb(_file))
                    db.Execute("UPDATE ships SET state_json=?", SaveJson.Stringify(raw));
                Assert.AreEqual(SaveStatus.Corrupt, SaveSystem.Preview().Status, pair.Key);
                Assert.IsFalse(SaveSystem.Load());
            }
        }

        [Test]
        public void Tender_ActiveNeedsSceneRebind()
        {
            Bind(IslandChart.Town);
            Launch();
            Save();
            GameState.Reset();
            Assert.IsTrue(SaveSystem.Load());
            var bytes = File.ReadAllBytes(_file);
            var stored = GameState.Voyage;
            var live = FishingBoat.Restore(stored.Boat);
            Assert.Throws<FormatException>(() => SaveSystem.OpenSkiff(live, clock, sea, gate => false));
            Assert.Throws<InvalidOperationException>(() => SaveSystem.SaveVoyage(new VoyageSnapshot(
                clock.Seed, clock.Tick, live.ExportSnapshot(), "deck", 0, .51, .60, 0)));
            Assert.Throws<InvalidOperationException>(SaveSystem.Save);
            Assert.IsNull(SaveSystem.OpenTradeHost(live, () => stored, () => site.Id).Read(null));
            CollectionAssert.AreEqual(bytes, File.ReadAllBytes(_file));
            var restored = SaveSystem.OpenSkiff(live, clock, sea, gate => true);
            Assert.IsTrue(restored.HoldsMother);
            SaveSystem.SaveVoyage(stored);
        }

        [Test]
        public void Tender_FirstActivationBackupFailure()
        {
            Bind(IslandChart.Village);
            Save();
            var source = File.ReadAllBytes(_file);
            var revision = GameState.Revision;
            Launch();
            File.WriteAllText(Backups, "blocked");
            Assert.Catch<IOException>(Save);
            CollectionAssert.AreEqual(source, File.ReadAllBytes(_file));
            Assert.AreEqual(revision, GameState.Revision);
            Assert.IsNull(GameState.Voyage.Skiff);
            File.Delete(Backups);
            Save();
            Assert.AreEqual(revision, SaveSystem.Inspect(Directory.GetFiles(Backups).Single()).Revision);
        }

        [Test]
        public void Tender_StaleWorldCannotReplaceBoat()
        {
            Bind(IslandChart.Town);
            Launch();
            Save();
            var old = GameState.Revision;
            Sql("UPDATE save_revision SET revision=revision || 'next'");
            Assert.AreEqual(SaveStatus.Ready, SaveSystem.Preview().Status);
            Stroke(.15, .1);
            Assert.Throws<InvalidOperationException>(Save);
            Assert.AreEqual(old, GameState.Revision);
            Assert.AreEqual(old + "next", SaveSystem.Preview().Revision);
            Assert.AreEqual(0, GameState.Voyage.Tick);
        }

        private void Legacy(int version, IslandSite island)
        {
            Bind(island);
            Save();
            Assert.AreEqual(version, VoyageVersion(_file));
            Sql("UPDATE ships SET state_json=json_remove(state_json,'$.weather_model');" +
                "DROP TABLE asset_postings;DROP TABLE trade_receipts;DROP TABLE market_state;PRAGMA user_version=2;");
            if (version == 1)
                Sql(@"DROP TABLE save_revision;PRAGMA user_version=1;
                    UPDATE crew_agents SET memory_json='{""summary"":"""",""events"":[]}';");
            var old = SaveSystem.Preview();
            Assert.IsTrue(old.RequiresUpgrade);
            var result = SaveSystem.UpgradeAndLoad(old);
            Assert.AreEqual(SaveMigrationStatus.Upgraded, result.Status);
            Assert.AreEqual(version, Query(result.BackupPath, "PRAGMA user_version"));
            Assert.AreEqual(version, VoyageVersion(result.BackupPath));
            Assert.AreEqual(WeatherModel.Legacy, Ship.Climate);
            Assert.AreEqual(3, Query(_file, "PRAGMA user_version"));
            Bind(island);
            Launch();
            Save();
            Reopen();
            Assert.AreEqual(WeatherModel.Legacy, craft.Capture().Model);
            Assert.AreEqual(2, Directory.GetFiles(Backups, "*.db").Length);
            Assert.AreEqual(3, VoyageVersion(_file));
        }

        [Test]
        public void Tender_OldTownV1UpgradesWithBackup() => Legacy(1, IslandChart.Town);

        [Test]
        public void Tender_OldVillageV2UpgradesWithBackup() => Legacy(2, IslandChart.Village);

        [Test]
        public void Tender_PayrollRequiresRealReturnAndTransfer()
        {
            // 正常登记后经真实母船桨力出港再返抵，到泊位时仍不予离艇期间的支付。
            sea = new SeaSampler(false);
            Bind(IslandChart.Town);
            feet = new SkiffFoot(Captain, SkiffSurface.Shore, site.LandingX, site.LandingY, site.LandingZ);
            VoyageSnapshot Location() => mother.Helm == HelmSource.Player ?
                new VoyageSnapshot(clock.Seed, clock.Tick, mother.ExportSnapshot(), "helm", -1.1, .51, 0, 90) : Pose();
            var log = SaveSystem.OpenPassageLog(mother, Location);
            Assert.AreEqual(PassageStatus.Registered, log.Observe());
            mother.AssignHelm(HelmSource.Player);
            Assert.AreEqual(VesselCommandResult.Applied, mother.Command(HelmSource.Player, VesselCommand.WeighAnchor));
            void Move(double drive)
            {
                if (mother.Row(HelmSource.Player, drive, 0) != VesselCommandResult.Applied ||
                    mother.Step(clock.Next, sea, IslandChart.CanOccupy) != VesselStepResult.Advanced ||
                    clock.Tick > 10000) throw new InvalidOperationException("返航越界");
                clock.Advance();
            }
            while (!log.OutsideHarbor(site.Id)) Move(1);
            Assert.AreEqual(PassageStatus.Departed, log.Observe());
            while (mother.X - site.BerthX > .16 || mother.Speed > .7)
            {
                double wanted = Math.Min(.85, Math.Sqrt(Math.Max(.001, (mother.X - site.BerthX) * .1)));
                Move(SkiffRig.Clip((-wanted - mother.VelocityEast) * 8));
            }
            Assert.AreEqual(VesselCommandResult.Applied, mother.Command(HelmSource.Player, VesselCommand.DropAnchor));
            Assert.AreSame(site, IslandChart.MooredAt(mother));
            mother.AssignHelm(HelmSource.None);
            Launch();
            Assert.AreNotEqual(PassageStatus.Returned, log.Observe());
            Save();
            Reopen();
            var book = SaveSystem.OpenPassageLog(mother, Pose);
            Assert.AreNotEqual(PassageStatus.Returned, book.Observe());
            feet = craft.Route.Mother.Foot;
            Assert.AreEqual(SkiffResult.Recovered, craft.Recover(Captain));
            Save();
            Assert.AreEqual(PassageStatus.Returned, book.Observe());
            feet = new SkiffFoot(Captain, SkiffSurface.Shore, site.LandingX, site.LandingY, site.LandingZ);
            var report = book.Read();
            Assert.AreEqual(PassageStatus.Ready, book.PreviewPayroll(report, PayChoice.Wages).Status);
            int money = GameState.CurrentPlayer.Money;
            Launch();
            Assert.IsFalse(book.PreviewPayroll(report, PayChoice.Wages).CanConfirm);
            Assert.AreNotEqual(PassageStatus.Confirmed, book.Confirm("absent", report, PayChoice.Wages));
            Assert.AreEqual(money, GameState.CurrentPlayer.Money);
            Assert.IsNull(book.FindPayment("absent"));
            feet = craft.Route.Mother.Foot;
            Assert.AreEqual(SkiffResult.Recovered, craft.Recover(Captain));
            Save();
            feet = new SkiffFoot(Captain, SkiffSurface.Shore, site.LandingX, site.LandingY, site.LandingZ);
            Assert.AreEqual(PassageStatus.Confirmed, book.Confirm("settled", book.Read(), PayChoice.Wages));
            Assert.AreEqual(money - 1, GameState.CurrentPlayer.Money);
        }

        [Test]
        public void Tender_RealPierCannotUseFalseShoreOrDeckRead()
        {
            Bind(IslandChart.Islet);
            VoyageSnapshot FalseShore() => new VoyageSnapshot(clock.Seed, clock.Tick, mother.ExportSnapshot(),
                "shore", ReefPatch.X, ReefPatch.Y, ReefPatch.Z, 0);
            VoyageSnapshot FalseDeck() => new VoyageSnapshot(clock.Seed, clock.Tick, mother.ExportSnapshot(),
                "deck", 0, .51, .60, 90);
            var shore = SaveSystem.OpenSupplyHost(mother, FalseShore, () => true);
            var onDeck = SaveSystem.OpenSupplyHost(mother, FalseDeck, () => true);
            Assert.IsTrue(shore.Read().AtSpring);
            Assert.IsTrue(onDeck.Read().OnDeck);
            Launch();
            Assert.IsFalse(shore.Read().AtSpring);
            Assert.IsFalse(onDeck.Read().OnDeck);
            Assert.AreEqual(SupplyStatus.WrongPlace, shore.Execute("twig", SupplyAction.Wood).Status);
            Assert.AreEqual(SupplyStatus.WrongPlace, onDeck.Execute("catch", SupplyAction.Fish).Status);
            Assert.Throws<InvalidOperationException>(() => SaveSystem.SaveVoyage(FalseShore()));
            Assert.Throws<InvalidOperationException>(() => SaveSystem.SaveVoyage(FalseDeck()));
            Save();
            Assert.IsTrue(GameState.Voyage.Skiff != null);
        }

        [Test]
        public void Tender_UnrecordedReturnNeedsOriginalSide()
        {
            Bind(IslandChart.Town);
            Launch();
            feet = craft.Route.Mother.Foot;
            Assert.AreEqual(SkiffResult.Recovered, craft.Recover(Captain));
            Assert.Throws<InvalidOperationException>(() => SaveSystem.SaveVoyage(new VoyageSnapshot(
                clock.Seed, clock.Tick, mother.ExportSnapshot(), "deck", feet.X, feet.Y, -feet.Z, feet.Yaw)));
            Save();
            Assert.IsNull(GameState.Voyage.Skiff);
            Assert.IsFalse(Directory.Exists(Backups));
            mother.Step(clock.Next, sea, IslandChart.CanOccupy);
            clock.Advance();
            feet = new SkiffFoot(Captain, SkiffSurface.MotherDeck, .2, .51, -.3);
            Save();
            Assert.AreEqual(1, GameState.Voyage.Tick);
        }

        [Test]
        public void Tender_CopiesCannotSubstituteForTheLiveClock()
        {
            Bind(IslandChart.Town);
            var otherTime = new WeatherClock(clock.Seed, clock.Tick, clock.Model);
            var otherBoat = FishingBoat.Restore(mother.ExportSnapshot());
            Assert.Throws<InvalidOperationException>(() =>
                SaveSystem.OpenWatchHost(otherBoat, clock, () => null, () => true));
            Assert.Throws<InvalidOperationException>(() =>
                SaveSystem.OpenWatchHost(mother, otherTime, () => null, () => true));
            Assert.IsNotNull(SaveSystem.OpenWatchHost(mother, clock, () => null, () => true));
            GameState.Reset();
            Assert.IsTrue(SaveSystem.Load());
            Assert.IsNotNull(SaveSystem.OpenWatchHost(mother, clock, () => null, () => true));
            Assert.Throws<InvalidOperationException>(() => SaveSystem.OpenSkiff(otherBoat, clock, sea, gate => true));
            Assert.Throws<InvalidOperationException>(() => SaveSystem.OpenSkiff(mother, otherTime, sea, gate => true));
            Assert.IsNotNull(SaveSystem.OpenSkiff(mother, clock, sea, gate => true));
        }

    }
}
