using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Whalebone.Systems.Crew;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;
using Whalebone.Systems.Survival;

namespace Save.Tests
{
    /// <summary>营火只在临时测试库生效。按实船、天气、值更、补给、休息顺序推进。</summary>
#if !UNITY_5_3_OR_NEWER
    [NonParallelizable]
#endif
    public sealed class CampRestTests
    {
        private string _file, _dir;
        private WeatherClock clock;
        private FishingBoat boat;
        private SaveSystem.SavedCampRest camp;
        private SaveSystem.SavedSupplyHost stores;
        private SaveSystem.SavedWatchHost watch;
        private readonly SeaSampler water = new SeaSampler(false);
        private bool access;
        private double x;
        private int captures;
        private static CrewMember First => GameState.CrewAgents[0];
        private static IslandSite Island => IslandChart.Islet;

        [SetUp]
        public void Begin()
        {
            _dir = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "wir-camp-" + Guid.NewGuid().ToString("N")));
            _file = Path.Combine(_dir, "save.db");
            SaveSystem.DbPath = _file;
            SaveSystem.LegacyDbPath = null;
            Assert.AreEqual(_file, Path.GetFullPath(SaveSystem.ResolveDbPath()));
            Assert.IsFalse(File.Exists(_file));
            GameState.Reset();
            SaveSystem.NewGame(new NewGameParams { CaptainName = "营地" });
            access = true;
            x = SupplyRules.SpringX;
            captures = 0;
        }

        [TearDown]
        public void End()
        {
            GameState.Reset();
            SaveSystem.DbPath = null;
            SaveSystem.LegacyDbPath = null;
            foreach (var folder in new[] { "Backups", "previous" })
            {
                var path = Path.Combine(_dir, folder);
                if (!Directory.Exists(path)) continue;
                foreach (var f in Directory.GetFiles(path)) File.Delete(f);
                Directory.Delete(path);
            }
            if (Directory.Exists(_dir))
            {
                foreach (var f in Directory.GetFiles(_dir)) File.Delete(f);
                Directory.Delete(_dir);
            }
        }

        private VoyageSnapshot Capture()
        {
            captures++;
            return new VoyageSnapshot(clock.Seed, clock.Tick, boat.ExportSnapshot(), "shore",
                x, SupplyRules.SpringY, SupplyRules.SpringZ, 0);
        }

        private void Bind(long start = 0, int seed = 68, bool feet = false)
        {
            var pose = GameState.Voyage;
            boat = pose == null ? new FishingBoat(Island.BerthX, Island.BerthZ, 90) : FishingBoat.Restore(pose.Boat);
            boat.AssignHelm(HelmSource.None);
            clock = new WeatherClock(pose?.Seed ?? seed, pose?.Tick ?? start, GameState.CurrentShip.Climate);
            if (pose == null && start > 0)
                Assert.AreEqual(VesselStepResult.Anchored, boat.Step(clock.Current, water));
            stores = SaveSystem.OpenSupplyHost(boat, Capture, () => access);
            watch = SaveSystem.OpenWatchHost(boat, clock, () => null, () => true);
            camp = feet ? SaveSystem.OpenCampRest(boat, clock, Capture, () => access,
                () => (x,(double)SupplyRules.SpringY,(double)SupplyRules.SpringZ)) :
                SaveSystem.OpenCampRest(boat, clock, Capture, () => access);
        }

        private void Reopen()
        {
            GameState.Reset();
            Assert.IsTrue(SaveSystem.Load());
            Bind();
        }

        private void Sql(string command)
        {
            using var db = new SqliteDb(_file);
            db.Execute(command);
        }

        private void Fire()
        {
            Assert.AreEqual(SupplyStatus.Applied, stores.Execute("fuel", SupplyAction.Wood).Status);
            Assert.AreEqual(SupplyStatus.Applied, stores.Execute("campfire", SupplyAction.Light).Status);
        }

        private CampStatus Step(bool observe = true)
        {
            if (boat.Step(clock.Next, water, IslandChart.CanOccupy) != VesselStepResult.Anchored)
                throw new InvalidOperationException("泊位不符");
            clock.Advance();
            if (!watch.Advance()) throw new InvalidOperationException("值更时钟不一致");
            if (clock.Tick >= stores.NextDueTick && stores.Advance().Status != SupplyStatus.Applied)
                throw new InvalidOperationException("补给未提交");
            return observe ? camp.Step() : CampStatus.Ready;
        }

        private CampStatus Run(int ticks)
        {
            var result = CampStatus.Ready;
            for (int i = 0; i < ticks; i++) result = Step();
            return result;
        }

        [Test]
        public void Camp_FeetSampleAvoidsSnapshotsAndDetectsMovingAway()
        {
            Bind(feet:true);
            First.Stats.TickDaily(0,12);
            Fire();
            float prior = First.Stats.Fatigue;
            Assert.AreEqual(CampStatus.Started, camp.Begin("foot"));
            int afterBegin = captures;
            Assert.AreEqual(CampStatus.Active, Run(625));
            Assert.AreEqual(afterBegin, captures, "continuous rest should not capture a full world");
            x += 4;
            Assert.AreEqual(CampStatus.TooFar, Step());
            Assert.Greater(captures,afterBegin,"ending must capture the actual world");
            Assert.AreEqual(prior, First.Stats.Fatigue);
            Assert.IsFalse(camp.Active);
            x -= 4;
            Assert.AreEqual(CampStatus.Started, camp.Begin("again"));
            int afterRestart = captures;
            Assert.AreEqual(CampStatus.Active, Run(1249));
            Assert.AreEqual(afterRestart,captures);
            Assert.AreEqual(CampStatus.Completed, Step());
            Assert.Greater(captures,afterRestart);
            Reopen();
            Assert.AreEqual(prior-2, First.Stats.Fatigue, .0001f);
            Assert.AreEqual(CampStatus.Replay,camp.Begin("again"));
        }

        [Test]
        public void Camp_RealWatchRestoresOnlyOffDutyHandsOnce()
        {
            var second = CrewMember.Create("look", "瞭望员");
            GameState.CurrentShip.CrewIds.Add(second.Id);
            GameState.PublishCrew(new[] { second });
            SaveSystem.Save();
            Bind();
            First.Stats.TickDaily(0, 10);
            second.Stats.TickDaily(0, 10);
            Assert.AreEqual(CrewDecision.Allowed, watch.AssignLookout(second));
            Fire();
            var veteran = First;
            float initial = First.Stats.Fatigue, onDuty = second.Stats.Fatigue, morale = First.Stats.Morale;
            Assert.AreEqual(CampStatus.Started, camp.Begin("one"));
            Assert.AreEqual(1, camp.Read().ParticipantCount);
            Assert.AreEqual(CampStatus.Replay, camp.Begin("one"));
            Assert.AreEqual(CampStatus.Active, Run(1249));
            Assert.AreEqual(initial, First.Stats.Fatigue);
            Assert.AreEqual(CampStatus.Completed, Step());
            Assert.AreEqual(1250, clock.Tick);
            Assert.AreSame(veteran, First);
            Assert.AreEqual(initial - 2, First.Stats.Fatigue, .0001);
            Assert.AreEqual(2f, camp.Read().Recovered, .0001);
            Assert.AreEqual(onDuty, second.Stats.Fatigue);
            Assert.AreEqual(morale, First.Stats.Morale);
            Assert.AreEqual(CampStatus.Ready, camp.Step());
            Assert.AreEqual(500, GameState.CurrentPlayer.Money);
            Reopen();
            Assert.AreEqual(CampStatus.Replay, camp.Begin("one"));
            Assert.AreEqual(initial - 2, First.Stats.Fatigue, .0001);
        }

        [Test]
        public void Camp_CrossHourColdResumeMatchesUninterruptedWatch()
        {
            Bind(7000);
            First.Stats.TickDaily(0, 12);
            Fire();
            var before = File.ReadAllBytes(_file);
            Run(1250);
            float plainWatch = First.Stats.Fatigue;
            File.WriteAllBytes(_file, before);
            Reopen();
            Assert.AreEqual(CampStatus.Started, camp.Begin("continuous"));
            Assert.AreEqual(CampStatus.Completed, Run(1250));
            float uninterrupted = First.Stats.Fatigue;
            Assert.AreEqual(plainWatch - 2, uninterrupted, .0001);
            File.WriteAllBytes(_file, before);
            Reopen();
            Assert.AreEqual(CampStatus.Started, camp.Begin("continued"));
            Assert.AreEqual(CampStatus.Active, Run(625));
            SaveSystem.SaveVoyage(Capture());
            Reopen();
            Assert.AreEqual(7625, clock.Tick);
            Assert.AreEqual(625, camp.Read().RemainingTicks);
            Assert.AreEqual(CampStatus.Active, Run(624));
            Assert.AreEqual(CampStatus.Completed, Step());
            Assert.AreEqual(8250, clock.Tick);
            Assert.AreEqual(uninterrupted, First.Stats.Fatigue, .0001);
            Reopen();
            Assert.AreEqual(uninterrupted, First.Stats.Fatigue, .0001);
        }

        [Test]
        public void Camp_IdlePausedOrSkippedTimeCannotGrantRecovery()
        {
            Bind();
            int n = captures;
            for (int i = 0; i < 5000; i++)
                if (camp.Step() != CampStatus.Ready) Assert.Fail();
            Assert.AreEqual(n, captures);
            First.Stats.TickDaily(0, 8);
            Fire();
            float before = First.Stats.Fatigue;
            Assert.AreEqual(CampStatus.Started, camp.Begin("pause"));
            for (int i = 0; i < 100; i++)
            {
                clock.Advance(1, true);
                Assert.AreEqual(CampStatus.Active, camp.Step());
            }
            Assert.AreEqual(1250, camp.Read().RemainingTicks);
            Step(false);
            Step(false);
            Assert.AreEqual(CampStatus.Interrupted, camp.Step());
            Assert.AreEqual(before, First.Stats.Fatigue);
            Reopen();
            Assert.AreEqual(CampStatus.Interrupted, camp.Read().Status);
            Assert.IsFalse(camp.Active);
        }

        [Test]
        public void Camp_DistanceSightAndDutyAreRechecked()
        {
            Bind();
            Assert.AreEqual(CampStatus.NeedFire, camp.Begin("gate"));
            Fire();
            Assert.AreEqual(CampStatus.NoEligibleCrew, camp.Begin("gate"));
            First.Stats.TickDaily(0, 9);
            float before = First.Stats.Fatigue;
            Assert.AreEqual(CampStatus.Started, camp.Begin("walk"));
            Run(30);
            x += .81;
            Assert.AreEqual(CampStatus.TooFar, Step());
            x = SupplyRules.SpringX;
            Assert.AreEqual(CampStatus.Started, camp.Begin("sight"));
            access = false;
            Assert.AreEqual(CampStatus.TooFar, Step());
            access = true;
            Assert.AreEqual(CampStatus.Started, camp.Begin("duty"));
            Assert.AreEqual(CrewDecision.Allowed, watch.AssignLookout(First));
            Assert.AreEqual(CampStatus.DutyChanged, Step());
            Assert.AreEqual(before, First.Stats.Fatigue);
            Reopen();
            Assert.AreEqual(CampStatus.Replay, camp.Begin("walk"));
            Assert.AreEqual(CampStatus.Replay, camp.Begin("sight"));
            Assert.AreEqual(CampStatus.NoEligibleCrew, camp.Read().Reason);
        }

        [Test]
        public void Camp_ManualCancelAndSameTickExtinguishBothForfeitBonus()
        {
            Bind();
            First.Stats.TickDaily(0, 10);
            Fire();
            float before = First.Stats.Fatigue;
            camp.Begin("cancel");
            Run(100);
            Assert.AreEqual(CampStatus.Cancelled, camp.Cancel());
            Assert.AreEqual(CampStatus.Ready, camp.Cancel());
            Assert.AreEqual(CampStatus.Started, camp.Begin("stop"));
            Run(1249);
            Step(false);
            Assert.AreEqual(SupplyStatus.Applied, stores.Execute("extinguish", SupplyAction.Extinguish).Status);
            Assert.AreEqual(CampStatus.NeedFire, camp.Step());
            Assert.AreEqual(before, First.Stats.Fatigue);
            Reopen();
            Assert.AreEqual(CampStatus.NeedFire, camp.Read().Status);
            Assert.AreEqual(0, camp.Read().Recovered);
        }

        [Test]
        public void Camp_RainStopsFireBeforeRecovery()
        {
            Bind(1000);
            First.Stats.TickDaily(0, 10);
            Fire();
            float before = First.Stats.Fatigue;
            Assert.AreEqual(2101, stores.Read().FireUntil);
            Assert.AreEqual(CampStatus.Started, camp.Begin("rain"));
            Assert.AreEqual(CampStatus.Active, Run(1100));
            Assert.AreEqual(CampStatus.Rain, Step());
            Assert.AreEqual(before, First.Stats.Fatigue);
            Assert.IsFalse(stores.Read().Fire);
            Assert.IsFalse(camp.Active);
        }

        [Test]
        public void Camp_RationsAtTheFinalStepTakePriority()
        {
            // 旧档带两份水，恰好在最后一步全部喝完。没有欠额也应停止。
            Sql(@"DROP TABLE asset_postings; DROP TABLE trade_receipts; DROP TABLE market_state;
                PRAGMA user_version=2; UPDATE ships SET supplies_json='{""food"":20,""water"":2}'");
            Assert.IsTrue(SaveSystem.UpgradeAndLoad(SaveSystem.Preview()).Succeeded);
            int seed = 0;
            while (new WeatherClock(seed, 28750).Current.Rain > 0 || new WeatherClock(seed, 30000).Current.Rain > 0) seed++;
            Bind(28750, seed);
            First.Stats.TickDaily(0, 15);
            Fire();
            Assert.AreEqual(CampStatus.Started, camp.Begin("dry"));
            Assert.AreEqual(CampStatus.Active, Run(1249));
            Assert.AreEqual(CampStatus.NeedStores, Step());
            Assert.AreEqual(0, stores.Read().Water);
            Assert.AreEqual(0, stores.Read().WaterDebt);
            Assert.AreEqual(0, camp.Read().Recovered);
            Assert.AreEqual(CampStatus.NeedStores, camp.Read().Reason);
        }

        [Test]
        public void Camp_CompletionRollbackDoesNotPublishFatigue()
        {
            Bind();
            First.Stats.TickDaily(0, 9);
            Fire();
            camp.Begin("fault");
            Run(1249);
            SaveSystem.SaveVoyage(Capture());
            var old = GameState.Voyage;
            var agent = First;
            float before = agent.Stats.Fatigue;
            Sql("CREATE TRIGGER fault AFTER INSERT ON crew_agents BEGIN UPDATE crew_agents SET stats_json=json_set(stats_json,'$.fatigue',55); END");
            var file = File.ReadAllBytes(_file);
            Assert.AreEqual(CampStatus.SaveFailed, Step());
            Assert.AreSame(agent, First);
            Assert.AreSame(old, GameState.Voyage);
            Assert.AreEqual(before, agent.Stats.Fatigue);
            CollectionAssert.AreEqual(file, File.ReadAllBytes(_file));
            Sql("DROP TRIGGER fault");
            SaveSystem.SaveVoyage(Capture());
            Reopen();
            Assert.AreEqual(CampStatus.Interrupted, camp.Read().Status);
            Assert.AreEqual(before, First.Stats.Fatigue);
        }

        [Test]
        public void Camp_BadBackupExpiredSessionAndCorruptPayloadAreSafe()
        {
            Bind();
            First.Stats.TickDaily(0, 7);
            Fire();
            string backup = Path.Combine(_dir, "Backups");
            Directory.Move(backup, Path.Combine(_dir, "previous"));
            File.WriteAllText(backup, "occupied");
            byte[] before = File.ReadAllBytes(_file);
            Assert.AreEqual(CampStatus.BackupFailed, camp.Begin("one"));
            CollectionAssert.AreEqual(before, File.ReadAllBytes(_file));
            File.Delete(backup);
            Assert.AreEqual(CampStatus.Started, camp.Begin("one"));
            var previous = camp;
            Reopen();
            Assert.AreEqual(CampStatus.Unavailable, previous.Step());
            Assert.AreEqual(CampStatus.Unavailable, previous.Begin("one"));
            Sql("UPDATE ships SET state_json=json_set(state_json,'$.watch.camp.start',100000)");
            Assert.AreEqual(SaveStatus.Corrupt, SaveSystem.Preview().Status);
            Assert.IsFalse(SaveSystem.Load());
        }
    }
}
