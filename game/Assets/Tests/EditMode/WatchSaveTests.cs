using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Whalebone.Systems.Crew;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;
using Whalebone.Systems.Survival;

namespace Save.Tests
{
    /// <summary>只读取当前测试新建的孤立世界。输入均经实际岗位、船只与补给入口。</summary>
#if !UNITY_5_3_OR_NEWER
    [NonParallelizable]
#endif
    public sealed class WatchSaveTests
    {
        private string _file, _dir;
        private readonly SeaSampler sea = new SeaSampler();
        private FishingBoat boat;
        private WeatherClock clock;
        private CrewMember officer;
        private bool authorized;
        private SaveSystem.SavedWatchHost watch;
        private SaveSystem.SavedSupplyHost supplies;
        private static IslandSite Port => IslandChart.Town;
        private static CrewMember Sailor => GameState.CrewAgents[0];

        [SetUp]
        public void Begin()
        {
            _dir = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "wir-watch-" + Guid.NewGuid().ToString("N")));
            _file = Path.Combine(_dir, "save.db");
            SaveSystem.DbPath = _file;
            SaveSystem.LegacyDbPath = null;
            Assert.AreEqual(_file, Path.GetFullPath(SaveSystem.ResolveDbPath()));
            Assert.IsFalse(File.Exists(_file));
            GameState.Reset();
            SaveSystem.NewGame(new NewGameParams { CaptainName = "当更" });
            Bind();
        }

        [TearDown]
        public void End()
        {
            GameState.Reset();
            SaveSystem.DbPath = null;
            SaveSystem.LegacyDbPath = null;
            string backups = Path.Combine(_dir, "Backups");
            if (Directory.Exists(backups))
            {
                foreach (var f in Directory.GetFiles(backups)) File.Delete(f);
                Directory.Delete(backups);
            }
            if (Directory.Exists(_dir))
            {
                foreach (var f in Directory.GetFiles(_dir)) File.Delete(f);
                Directory.Delete(_dir);
            }
        }

        private void Bind()
        {
            authorized = true;
            var pose = GameState.Voyage;
            boat = pose == null ? new FishingBoat(Port.BerthX, Port.BerthZ, 90) : FishingBoat.Restore(pose.Boat);
            if (pose == null) boat.AssignHelm(HelmSource.None);
            officer = boat.Helm == HelmSource.Crew ? GameState.CrewAgents.Single(c => c.Role == "helmsman") : null;
            clock = new WeatherClock(pose?.Seed ?? 68, pose?.Tick ?? 0, GameState.CurrentShip.Climate);
            supplies = SaveSystem.OpenSupplyHost(boat, Pose, () => false);
            watch = SaveSystem.OpenWatchHost(boat, clock, () => officer, () => authorized);
        }

        private VoyageSnapshot Pose() => new VoyageSnapshot(clock.Seed, clock.Tick, boat.ExportSnapshot(),
            boat.Helm == HelmSource.None ? "shore" : "helm", boat.Helm == HelmSource.None ? Port.LandingX : -1.12,
            boat.Helm == HelmSource.None ? Port.LandingY : .51, boat.Helm == HelmSource.None ? Port.LandingZ : 0, 90);

        private void Reopen()
        {
            GameState.Reset();
            Assert.IsTrue(SaveSystem.Load());
            Bind();
        }

        private void Step(int n)
        {
            for (int i = 0; i < n; ++i)
            {
                if (boat.Step(clock.Next, sea, IslandChart.CanOccupy) != VesselStepResult.Anchored)
                    Assert.Fail("泊位漂移");
                clock.Advance();
                if (!watch.Advance()) Assert.Fail("无法同步值更");
                if (clock.Tick >= supplies.NextDueTick && supplies.Advance().Status != SupplyStatus.Applied)
                    Assert.Fail("补给时钟无法提交");
            }
        }

        private void Sql(string mutation)
        {
            using var db = new SqliteDb(_file);
            db.Execute(mutation);
        }

        [Test]
        public void WatchSave_OpenAndReadDoNotTouchDisk()
        {
            Assert.IsNull(GameState.CurrentShip.WatchState);
            var before = File.ReadAllBytes(_file);
            var version = SaveSystem.Preview().Revision;
            var old = watch;
            for (int i = 0; i < 4; ++i)
            {
                Assert.AreEqual(Sailor.Id, watch.Readings.Plan().Helm.SuggestedId);
                Assert.IsTrue(watch.Advance());
                Reopen();
            }
            Assert.IsFalse(old.SyncDuty());
            Assert.IsFalse(old.Advance());
            Assert.AreEqual(CrewDecision.Unauthorized, old.AssignLookout(Sailor));
            Assert.AreEqual(version, SaveSystem.Preview().Revision);
            Assert.IsFalse(Directory.Exists(Path.Combine(_dir, "Backups")));
            CollectionAssert.AreEqual(before, File.ReadAllBytes(_file));
        }

        [Test]
        public void WatchSave_ExplicitLookoutAndRestAreNotSteering()
        {
            authorized = false;
            Assert.AreEqual(CrewDecision.Unauthorized, watch.AssignLookout(Sailor));
            authorized = true;
            Assert.AreEqual(CrewDecision.Unauthorized, watch.AssignLookout(new CrewMember(Sailor.Capture())));
            Assert.AreEqual(CrewDecision.Allowed, watch.AssignLookout(Sailor));
            Assert.AreEqual(HelmSource.None, boat.Helm);
            Step(2499);
            Assert.AreEqual(0, Sailor.Stats.Fatigue);
            SaveSystem.SaveVoyage(Pose());
            var bytes = File.ReadAllBytes(_file);
            for (int i = 0; i < 3; ++i)
            {
                Reopen();
                Assert.AreSame(Sailor, watch.Lookout);
                Assert.AreEqual(2499, watch.Readings.Recommend(WatchPost.Lookout).ContinuousTicks);
                Assert.IsTrue(watch.Advance());
                Assert.AreEqual(0, Sailor.Stats.Fatigue);
            }
            CollectionAssert.AreEqual(bytes, File.ReadAllBytes(_file));
            Step(1);
            float before = Sailor.Stats.Fatigue;
            Assert.Greater(before, 3);
            Assert.AreEqual(CrewDecision.Allowed, watch.AssignLookout(null));
            Step(2500);
            Assert.AreEqual(before - 3, Sailor.Stats.Fatigue, .0001f);
            Assert.IsNull(watch.Lookout);
            Assert.AreEqual("deckhand", Sailor.Role);
            SaveSystem.SaveVoyage(Pose());
            Reopen();
            Assert.IsNull(watch.Lookout);
        }

        [Test]
        public void WatchSave_LiveHelmRequiresConfirmedHolder()
        {
            boat.AssignHelm(HelmSource.Player);
            Assert.IsTrue(watch.SyncDuty());
            var orders = new CrewOrders(boat, Sailor, () => authorized);
            officer = Sailor;
            Assert.IsFalse(watch.SyncDuty());
            officer = null;
            Assert.AreEqual(WatchNeed.CaptainSteering, watch.Readings.Plan().Helm.Need);
            Assert.AreEqual(OrderOutcome.Applied, orders.HandOver(1, true));
            Assert.IsFalse(watch.SyncDuty());
            officer = Sailor;
            Assert.IsTrue(watch.SyncDuty());
            Assert.AreEqual(CrewDecision.WrongRole, watch.AssignLookout(Sailor));
            Step(10000);
            Assert.AreEqual(WatchNeed.ReliefDue, watch.Readings.Plan().Helm.Need);
            SaveSystem.SaveVoyage(Pose());
            Reopen();
            Assert.AreEqual(Sailor.Id, watch.Readings.Plan().Helm.CurrentId);
            Assert.AreEqual(10000, watch.Readings.Plan().Helm.ContinuousTicks);
            Assert.AreEqual(HelmSource.Crew, boat.Helm);
        }

        [Test]
        public void WatchSave_ExhaustedLookoutIsReleasedWithoutTakingHelm()
        {
            Assert.AreEqual(CrewDecision.Allowed, watch.AssignLookout(Sailor));
            for (int hour = 0; hour < 24 && watch.Lookout != null; ++hour) Step(2500);
            Assert.IsNull(watch.Lookout);
            Assert.GreaterOrEqual(Sailor.Stats.Fatigue, 80);
            Assert.AreEqual("deckhand", Sailor.Role);
            Assert.AreEqual(HelmSource.None, boat.Helm);
            Assert.AreEqual(CrewDecision.TooTired, watch.AssignLookout(Sailor));
        }

        [Test]
        public void WatchSave_TiredHelmNeedsActualCaptainTakeover()
        {
            boat.AssignHelm(HelmSource.Player);
            Assert.IsTrue(watch.SyncDuty());
            var orders = new CrewOrders(boat, Sailor, () => true);
            Assert.AreEqual(OrderOutcome.Applied, orders.HandOver(1, true));
            officer = Sailor;
            Assert.IsTrue(watch.SyncDuty());
            for (int i = 0; i < 24 && !watch.NeedsHelmRelief; ++i) Step(2500);
            Assert.IsTrue(watch.NeedsHelmRelief);
            Assert.AreEqual(HelmSource.Crew, boat.Helm);
            Assert.AreEqual(OrderOutcome.Applied, orders.HandOver(2, false));
            officer = null;
            Assert.IsTrue(watch.SyncDuty());
            Assert.IsFalse(watch.NeedsHelmRelief);
            Assert.AreEqual(HelmSource.Player, boat.Helm);
            SaveSystem.SaveVoyage(Pose());
            Reopen();
            Assert.AreEqual(WatchNeed.CaptainSteering, watch.Readings.Plan().Helm.Need);
        }

        [Test]
        public void WatchSave_RosterGrowthStartsAtJoinTime()
        {
            Assert.AreEqual(CrewDecision.Allowed, watch.AssignLookout(Sailor));
            Step(1250);
            var addition = CrewMember.Create("extra", "水手");
            GameState.CurrentShip.CrewIds.Add(addition.Id);
            GameState.PublishCrew(new[] { addition });
            SaveSystem.SaveVoyage(Pose());
            Assert.AreEqual(0, GameState.CurrentShip.WatchState.Records.Single(r => r.Id == addition.Id).Present);
            Assert.IsTrue(watch.Rebind());
            Assert.AreEqual(3, supplies.Read().People);
            Assert.AreEqual(CrewDecision.Allowed, watch.AssignLookout(addition));
            Step(1250);
            Assert.AreEqual(2, addition.Stats.Fatigue);
            SaveSystem.SaveVoyage(Pose());
            Reopen();
            Assert.AreEqual("extra", watch.Lookout.Id);
            Assert.AreEqual(2, watch.Lookout.Stats.Fatigue);
            Assert.AreEqual(3, supplies.Read().People);
        }

        [Test]
        public void WatchSave_MarketAndPassageShareOneClock()
        {
            var log = SaveSystem.OpenPassageLog(boat, Pose);
            Assert.AreEqual(CrewDecision.Allowed, watch.AssignLookout(Sailor));
            Step(2501);
            Assert.AreEqual(PassageStatus.Registered, log.Observe());
            var market = new Market(SaveSystem.OpenTradeHost(boat, Pose, () => Port.Id));
            Step(17);
            var quote = market.Quote(TradeSide.Buy, "sugar", 1);
            Assert.AreEqual(TradeStatus.Applied, market.Execute("buy", quote.Quote).Status);
            Assert.AreEqual(2518, GameState.CurrentShip.WatchState.Tick);
            Assert.IsTrue(GameState.Revision.StartsWith("supply1_watch1_", StringComparison.Ordinal));
            Assert.IsTrue(GameState.Revision.EndsWith(PassageTrail.Marker, StringComparison.Ordinal));
            Reopen();
            Assert.AreEqual(Sailor.Id, watch.Lookout.Id);
            Assert.AreEqual(1, GameState.CurrentShip.Cargo["sugar"]);
            Assert.AreEqual(2518, watch.Readings.Tick);
            Assert.AreEqual(2518, supplies.Read().Tick);
        }

        [Test]
        public void WatchSave_FailedCommitDoesNotRepublishOrDoubleApply()
        {
            Step(100);
            Assert.AreEqual(CrewDecision.Allowed, watch.AssignLookout(Sailor));
            SaveSystem.SaveVoyage(Pose());
            var saved = GameState.CurrentShip.WatchState;
            var version = GameState.Revision;
            Step(2400);
            float fatigue = Sailor.Stats.Fatigue;
            Sql("CREATE TRIGGER fail BEFORE INSERT ON crew_agents BEGIN SELECT RAISE(ABORT,'no write'); END");
            Assert.Throws<InvalidOperationException>(() => SaveSystem.SaveVoyage(Pose()));
            Assert.AreSame(saved, GameState.CurrentShip.WatchState);
            Assert.AreEqual(version, GameState.Revision);
            Assert.AreEqual(fatigue, Sailor.Stats.Fatigue);
            Sql("DROP TRIGGER fail");
            SaveSystem.SaveVoyage(Pose());
            Reopen();
            Assert.AreEqual(fatigue, Sailor.Stats.Fatigue);
            Assert.AreEqual(2500, watch.Readings.Tick);
        }

        [Test]
        public void WatchSave_ShortageAndWeatherApplyOnFollowingHour()
        {
            Step(660000);
            Assert.IsTrue(supplies.Read().Hungry);
            Assert.IsTrue(supplies.Read().Thirsty);
            Assert.AreEqual(0, Sailor.Stats.Fatigue);
            var forecast = new WeatherClock(clock.Seed, clock.Tick + 2499, clock.Model).Current;
            int strain = forecast.WindSpeed >= 12 || forecast.Rain >= .5 || forecast.Visibility < 500 ? 7 : 6;
            var comparison = new CrewMember(Sailor.Capture());
            comparison.Stats.TickDaily(0, strain);
            Assert.AreEqual(CrewDecision.Allowed, watch.AssignLookout(Sailor));
            Step(2500);
            Assert.AreEqual(comparison.Stats.Fatigue, Sailor.Stats.Fatigue, .0001);
            Assert.AreEqual(CrewDecision.Allowed, watch.AssignLookout(null));
            Step(2500);
            Assert.AreEqual(comparison.Stats.Fatigue - 1, Sailor.Stats.Fatigue, .0001);
        }

        [Test]
        public void WatchSave_ColdWriteBeforeBindingPreservesClock()
        {
            Assert.AreEqual(CrewDecision.Allowed, watch.AssignLookout(Sailor));
            Step(3555);
            SaveSystem.SaveVoyage(Pose());
            float fatigue = Sailor.Stats.Fatigue;
            GameState.Reset();
            Assert.IsTrue(SaveSystem.LoadCurrent(SaveSystem.Preview()));
            SaveSystem.Save();
            Reopen();
            Assert.AreEqual(3555, watch.Readings.Tick);
            Assert.AreEqual(fatigue, Sailor.Stats.Fatigue);
            Assert.AreEqual(Sailor.Id, watch.Lookout.Id);
            Assert.AreEqual(1055, GameState.CurrentShip.WatchState.Records.Single().Worked);
        }

        [Test]
        public void WatchSave_LookoutReplacedByRealHandOver()
        {
            boat.AssignHelm(HelmSource.Player);
            Assert.IsTrue(watch.SyncDuty());
            Assert.AreEqual(CrewDecision.Allowed, watch.AssignLookout(Sailor));
            Step(2501);
            var orders = new CrewOrders(boat, Sailor, () => true);
            Assert.AreEqual(OrderOutcome.Applied, orders.HandOver(1, true));
            officer = Sailor;
            Assert.IsTrue(watch.SyncDuty());
            Assert.IsNull(watch.Lookout);
            Assert.AreEqual("helmsman", Sailor.Role);
            Step(7500);
            Assert.AreEqual(10001, watch.Readings.Plan().Helm.ContinuousTicks);
            Assert.IsNull(watch.Readings.Plan().Lookout.CurrentId);
            SaveSystem.SaveVoyage(Pose());
            Reopen();
            Assert.IsNull(watch.Lookout);
            Assert.AreEqual(WatchNeed.ReliefDue, watch.Readings.Plan().Helm.Need);
        }

        [Test]
        public void WatchSave_HiringUsesCandidateAndOriginalShipIdentity()
        {
            Step(735);
            var original = GameState.CurrentShip;
            var previous = Sailor;
            var desk = SaveSystem.OpenHiringDesk(boat, Pose);
            var log = SaveSystem.OpenPassageLog(boat, Pose);
            var approved = log.Read();
            Sql("CREATE TRIGGER fail BEFORE INSERT ON crew_agents BEGIN SELECT RAISE(ABORT,'no hire'); END");
            Assert.AreEqual(HiringStatus.SaveFailed, desk.Sign(1, approved));
            Assert.IsNull(original.WatchState);
            Assert.AreEqual(1, GameState.CrewAgents.Count);
            Sql("DROP TRIGGER fail");
            Assert.AreEqual(HiringStatus.Signed, desk.Sign(1, approved));
            Assert.AreSame(original, GameState.CurrentShip);
            Assert.AreSame(previous, Sailor);
            Assert.AreEqual(2, original.WatchState.Records.Count);
            Assert.IsTrue(watch.Rebind());
            var joined = GameState.CrewAgents[1];
            Assert.AreEqual(0, original.WatchState.Records.Single(c => c.Id == joined.Id).Worked);
            Assert.AreEqual(3, supplies.Read().People);
            Assert.AreEqual(CrewDecision.Allowed, watch.AssignLookout(joined));
            Step(1765);
            var clone = new CrewMember(desk.Offer(1).Capture());
            clone.Stats.TickDaily(0, 4f * 1765 / CrewWatch.Hour);
            Assert.AreEqual(clone.Stats.Fatigue, joined.Stats.Fatigue, .0001f);
            SaveSystem.SaveVoyage(Pose());
            Reopen();
            Assert.AreEqual(joined.Id, watch.Lookout.Id);
            Assert.AreEqual(joined.Stats.Fatigue, watch.Lookout.Stats.Fatigue);
            Assert.AreEqual(3, supplies.Read().People);
        }

        [Test]
        public void WatchSave_CorruptRecordsBlockLoadAndOverwrite()
        {
            Assert.AreEqual(CrewDecision.Allowed, watch.AssignLookout(Sailor));
            Step(800);
            SaveSystem.SaveVoyage(Pose());
            var valid = File.ReadAllBytes(_file);
            foreach (var sql in new[]
            {
                "UPDATE ships SET state_json=json_remove(state_json,'$.watch')",
                "UPDATE ships SET state_json=json_set(state_json,'$.watch.tick',799)",
                "UPDATE ships SET state_json=json_set(state_json,'$.watch.members[0][2]',0)",
                "UPDATE ships SET state_json=json_set(state_json,'$.watch.helm','stranger')",
                "UPDATE ships SET state_json=json_set(state_json,'$.watch.captain',1)",
                "UPDATE ships SET state_json=json_set(state_json,'$.watch.seed',7654)",
                "UPDATE crew_agents SET stats_json=json_set(stats_json,'$.fatigue',61)",
                "UPDATE crew_agents SET role='deckhand'",
                "UPDATE save_revision SET revision='stripped'"
            })
            {
                File.WriteAllBytes(_file, valid);
                Sql(sql);
                var damaged = File.ReadAllBytes(_file);
                Assert.AreEqual(SaveStatus.Corrupt, SaveSystem.Preview().Status, sql);
                Assert.IsFalse(SaveSystem.Load(), sql);
                Assert.Catch(() => SaveSystem.SaveVoyage(Pose()));
                CollectionAssert.AreEqual(damaged, File.ReadAllBytes(_file));
            }
        }
    }
}
