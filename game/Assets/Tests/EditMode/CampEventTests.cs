using System;
using System.Linq;
using System.IO;
using NUnit.Framework;
using Whalebone.Systems.Save;
using Whalebone.Systems.Events;
using Whalebone.Systems.Crew;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Survival;
using Whalebone.Systems.Ecology;

namespace Save.Tests
{
    /// <summary>同一物理步的营火、事件、值更和补给。仅在临时库验证发布与重开顺序。</summary>
#if !UNITY_5_3_OR_NEWER
    [NonParallelizable]
#endif
    public sealed class CampEventTests
    {
        private string _file, _dir;
        private FishingBoat ship;
        private WeatherClock clock;
        private SaveSystem.SavedSupplyHost store;
        private SaveSystem.SavedWatchHost watch;
        private SaveSystem.SavedEventHost events;
        private SaveSystem.SavedCampRest camp;
        private readonly SeaSampler waves = new SeaSampler();
        private string resting, guard;
        private CrewMember Actor => GameState.CrewAgents.Single(c => c.Id == resting);
        private CrewMember Scout => GameState.CrewAgents.Single(c => c.Id == guard);
        [SetUp]
        public void Begin()
        {
            _dir = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "wir-camp-event-" + Guid.NewGuid().ToString("N")));
            _file = Path.Combine(_dir, "save.db");
            SaveSystem.DbPath = _file;
            SaveSystem.LegacyDbPath = null;
            Assert.AreEqual(_file, Path.GetFullPath(SaveSystem.ResolveDbPath()));
            Assert.IsFalse(File.Exists(_file));
            GameState.Reset();
            SaveSystem.NewGame(new NewGameParams { CaptainName = "camp" });
            resting = GameState.CrewAgents.Single().Id;
            var other = CrewMember.Create("guard", "瞭望哨");
            guard = other.Id;
            GameState.CurrentShip.CrewIds.Add(guard);
            GameState.PublishCrew(new[] { other });
            // 通过正式角色日结制造疲劳；全部班次、天气和火源仍由各系统正常推进。
            Actor.Stats.TickDaily(0, 15);
            Scout.Stats.TickDaily(0, 10);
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
                foreach (var file in Directory.GetFiles(backups)) File.Delete(file);
                Directory.Delete(backups);
            }
            if (Directory.Exists(_dir))
            {
                foreach (var file in Directory.GetFiles(_dir)) File.Delete(file);
                Directory.Delete(_dir);
            }
        }

        private VoyageSnapshot Pose() => new VoyageSnapshot(clock.Seed, clock.Tick, ship.ExportSnapshot(),
            "shore", ReefPatch.X, ReefPatch.Y, ReefPatch.Z, 0);
        private void Open(int seed)
        {
            var saved = GameState.Voyage;
            var r = IslandChart.Islet;
            ship = saved == null ? new FishingBoat(r.BerthX, r.BerthZ, 90) : FishingBoat.Restore(saved.Boat);
            if (saved == null) ship.AssignHelm(HelmSource.None);
            clock = new WeatherClock(saved?.Seed ?? seed, saved?.Tick ?? 0, GameState.CurrentShip.Climate);
            watch = SaveSystem.OpenWatchHost(ship, clock, () => null, () => true);
            store = SaveSystem.OpenSupplyHost(ship, Pose, () => true);
            events = SaveSystem.OpenEventHost(ship, clock, Pose, store, watch);
            camp = SaveSystem.OpenCampRest(ship, clock, Pose, () => true);
        }
        private void Prepare(int seed, int start = 0)
        {
            Open(seed);
            Assert.AreEqual(CrewDecision.Allowed, watch.AssignLookout(Scout));
            Until(start);
            Assert.AreEqual(SupplyStatus.Applied, store.Execute("twig", SupplyAction.Wood).Status);
            Assert.AreEqual(SupplyStatus.Applied, store.Execute("flame", SupplyAction.Light).Status);
            Assert.IsTrue(store.Read().Fire);
            Assert.AreEqual(CampStatus.Started, camp.Begin("camp-a"));
            Assert.AreEqual(1, camp.Read().ParticipantCount);
            Assert.AreEqual(resting, camp.Read().CrewIds.Single());
        }
        private void Reload()
        {
            byte[] before = File.ReadAllBytes(_file);
            var original = clock.Tick;
            int seed = clock.Seed;
            GameState.Reset();
            Assert.AreEqual(SaveStatus.Ready, SaveSystem.Preview().Status);
            Assert.IsTrue(SaveSystem.Load());
            Open(seed);
            Assert.AreEqual(original, clock.Tick);
            Assert.AreEqual(clock.Tick, watch.Readings.Tick);
            Assert.AreEqual(clock.Tick, store.Read().Tick);
            CollectionAssert.AreEqual(before, File.ReadAllBytes(_file));
            Assert.AreEqual(500, GameState.CurrentPlayer.Money);
            Assert.AreEqual(0, GameState.CurrentShip.Cargo.Count);
        }

        // 顺序与港口驱动一致：先完成固定步、值更、补给、事件，调用方最后执行休息结算。
        private EventStatus Frame()
        {
            if (ship.Step(clock.Next, waves, IslandChart.CanOccupy) != VesselStepResult.Anchored) throw new InvalidOperationException("ship moved");
            clock.Advance();
            if (!watch.Advance()) throw new InvalidOperationException("duty desync");
            if (clock.Tick >= store.NextDueTick && store.Advance().Status != SupplyStatus.Applied) throw new InvalidOperationException("supply desync");
            return clock.Tick >= events.NextDueTick ? events.Step() : EventStatus.Ineligible;
        }
        private CampStatus Until(long tick)
        {
            CampStatus status = CampStatus.Ready;
            while (clock.Tick < tick)
            {
                Frame();
                status = camp.Step();
            }
            return status;
        }
        private void Sql(string sql)
        {
            using var c = new SqliteDb(_file);
            c.Execute(sql);
        }
        private void Save() => SaveSystem.SaveVoyage(Pose());

        [Test]
        public void CampEvent_EmberAtEnd()
        {
            Prepare(0);
            float start = Actor.Stats.Fatigue;
            Until(820);
            Save();
            Reload();
            Assert.IsTrue(camp.Active);
            Until(1249);
            Assert.AreEqual(EventStatus.Hit, Frame());
            Assert.AreEqual(VoyageEvent.Embers, events.Latest.Value.Kind);
            Assert.AreEqual(CampStatus.NeedFire, camp.Step());
            Assert.AreEqual(start, Actor.Stats.Fatigue);
            Assert.AreEqual(0, camp.Read().Recovered);
            Assert.IsFalse(store.Read().Fire);
            Assert.AreSame(Scout, watch.Lookout);
            Assert.AreEqual(CampStatus.Replay, camp.Begin("camp-a"));
            Save();
            Reload();
            Assert.AreEqual(CampStatus.NeedFire, camp.Read().Status);
            Assert.AreEqual(start, Actor.Stats.Fatigue);
            Assert.IsFalse(camp.Active);
            Assert.AreEqual(1, events.Count);
            Until(2500);
            Save();
            Reload();
            Assert.AreEqual(start - 3, Actor.Stats.Fatigue, .0001);
            Assert.AreEqual(14, Scout.Stats.Fatigue, .001);
        }

        [Test]
        public void CampEvent_GroveAtEnd()
        {
            Prepare(10);
            float start = Actor.Stats.Fatigue;
            Until(1249);
            Save();
            Reload();
            Assert.AreEqual(EventStatus.Hit, Frame());
            Assert.AreEqual(VoyageEvent.ParrotGrove, events.Latest.Value.Kind);
            Assert.AreEqual(CampStatus.Completed, camp.Step());
            Assert.AreEqual(start - 2, Actor.Stats.Fatigue, .001);
            Assert.AreEqual(10, Scout.Stats.Fatigue);
            Assert.AreEqual(2, camp.Read().Recovered);
            Assert.AreEqual(2, store.Read().Fruit);
            Assert.AreEqual(10, store.Read().FruitLeft);
            Assert.AreEqual(CampStatus.Replay, camp.Begin("camp-a"));
            Save();
            Reload();
            Reload();
            Assert.AreEqual(1, events.Count);
            Assert.AreEqual(start - 2, Actor.Stats.Fatigue, .001);
            Assert.AreEqual(2, store.Read().Fruit);
            Assert.AreEqual(CampStatus.Ready, camp.Step());
        }

        [Test]
        public void CampEvent_ColdBetweenBothTransactions()
        {
            Prepare(10);
            float initial = Actor.Stats.Fatigue;
            Until(1249);
            Assert.AreEqual(EventStatus.Hit, Frame());
            Assert.AreEqual(1250, GameState.Voyage.Tick);
            Assert.IsTrue(camp.Active);
            Reload();
            Assert.IsTrue(camp.Active);
            Assert.AreEqual(1, events.Count);
            Assert.AreEqual(CampStatus.Completed, Until(1251));
            Assert.AreEqual(initial - 2, Actor.Stats.Fatigue, .001f);
            Save();
            Reload();
            Assert.AreEqual(2, store.Read().Fruit);
            Assert.AreEqual(1, events.Count);
            Assert.AreEqual(CampStatus.Replay, camp.Begin("camp-a"));
            Assert.AreEqual(CampStatus.Completed, camp.Read().Status);
        }

        [Test]
        public void CampEvent_MidwayFruitAndLateCompletion()
        {
            Prepare(10, 450);
            float initial = Actor.Stats.Fatigue;
            Assert.AreEqual(CampStatus.Active, Until(1250));
            Assert.AreEqual(1, events.Count);
            Assert.AreEqual(450, camp.Read().RemainingTicks);
            Reload();
            Assert.AreEqual(CampStatus.Completed, Until(1700));
            Save();
            Reload();
            Assert.AreEqual(initial - 2, Actor.Stats.Fatigue, .001f);
            Assert.AreEqual(1, events.Count);
            Assert.AreEqual(2, store.Read().Fruit);
        }

        [Test]
        public void CampEvent_NewLookoutCannotReceiveRest()
        {
            Prepare(10);
            float start = Actor.Stats.Fatigue;
            Until(1249);
            Assert.AreEqual(CrewDecision.Allowed, watch.AssignLookout(Actor));
            Assert.AreEqual(EventStatus.Hit, Frame());
            Assert.AreEqual(CampStatus.DutyChanged, camp.Step());
            Assert.AreEqual(start, Actor.Stats.Fatigue);
            Save();
            Reload();
            Assert.AreSame(Actor, watch.Lookout);
            Assert.IsFalse(camp.Active);
            Assert.AreEqual(CampStatus.DutyChanged, camp.Read().Status);
        }

        [Test]
        public void CampEvent_AbortJustTheEvent()
        {
            Prepare(10);
            float start = Actor.Stats.Fatigue;
            Until(1249);
            Sql("CREATE TRIGGER failed BEFORE INSERT ON ships WHEN json_extract(NEW.state_json,'$.events') IS NOT NULL BEGIN SELECT RAISE(ABORT,'event');END");
            Assert.AreEqual(EventStatus.Rejected, Frame());
            Assert.AreEqual(CampStatus.Completed, camp.Step());
            Assert.AreEqual(0, store.Read().Fruit);
            Assert.AreEqual(start - 2, Actor.Stats.Fatigue, .001);
            Sql("DROP TRIGGER failed");
            Save();
            Reload();
            Assert.AreEqual(0, events.Count);
            Assert.AreEqual(CampStatus.Completed, camp.Read().Status);
        }

        [Test]
        public void CampEvent_AbortJustTheRest()
        {
            Prepare(10);
            float start = Actor.Stats.Fatigue;
            Until(1249);
            Sql("CREATE TRIGGER failed BEFORE INSERT ON ships WHEN json_extract(NEW.state_json,'$.watch.camp.status')=3 BEGIN SELECT RAISE(ABORT,'rest');END");
            Assert.AreEqual(EventStatus.Hit, Frame());
            Assert.AreEqual(CampStatus.SaveFailed, camp.Step());
            Assert.AreEqual(2, store.Read().Fruit);
            Assert.AreEqual(start, Actor.Stats.Fatigue);
            Sql("DROP TRIGGER failed");
            Save();
            Reload();
            Assert.AreEqual(1, events.Count);
            Assert.AreEqual(2, store.Read().Fruit);
            Assert.AreEqual(start, Actor.Stats.Fatigue);
            Assert.AreEqual(CampStatus.Interrupted, camp.Read().Status);
        }
    }
}
