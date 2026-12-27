using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Whalebone.Systems.Crew;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Ecology;
using Whalebone.Systems.Events;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;
using Whalebone.Systems.Survival;

namespace Save.Tests
{
#if !UNITY_5_3_OR_NEWER
    [NonParallelizable]
#endif
    public sealed class EventSaveTests
    {
        private string _file, _dir;
        private FishingBoat boat;
        private WeatherClock clock;
        private IslandSite site;
        private bool near;
        private int reads;
        private SaveSystem.SavedEventHost events;
        private SaveSystem.SavedWatchHost watch;
        private SaveSystem.SavedSupplyHost supplies;
        private readonly SeaSampler waves = new SeaSampler();

        [SetUp]
        public void Begin()
        {
            _dir = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "wir-events-" + Guid.NewGuid().ToString("N")));
            _file = Path.Combine(_dir, "save.db");
            SaveSystem.DbPath = _file;
            SaveSystem.LegacyDbPath = null;
            Assert.AreEqual(_file, Path.GetFullPath(SaveSystem.ResolveDbPath()));
            Assert.IsFalse(File.Exists(_file));
            GameState.Reset();
            SaveSystem.NewGame(new NewGameParams { CaptainName = "事件试航" });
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

        private VoyageSnapshot Pose()
        {
            reads++;
            if (boat.Helm != HelmSource.None)
                return new VoyageSnapshot(clock.Seed, clock.Tick, boat.ExportSnapshot(), "helm", -1.12, .51, 0, 90);
            bool spring = site == IslandChart.Islet && near;
            return new VoyageSnapshot(clock.Seed, clock.Tick, boat.ExportSnapshot(), "shore",
                spring ? ReefPatch.X : site.LandingX, spring ? ReefPatch.Y : site.LandingY,
                spring ? ReefPatch.Z : site.LandingZ, 0);
        }

        private void Open(int seed, IslandSite port, bool atSpring = false)
        {
            site = port;
            near = atSpring;
            var pose = GameState.Voyage;
            boat = pose == null ? new FishingBoat(port.BerthX, port.BerthZ, 90) : FishingBoat.Restore(pose.Boat);
            if (pose == null) boat.AssignHelm(HelmSource.None);
            clock = new WeatherClock(pose?.Seed ?? seed, pose?.Tick ?? 0, GameState.CurrentShip.Climate);
            supplies = SaveSystem.OpenSupplyHost(boat, Pose, () => near);
            watch = SaveSystem.OpenWatchHost(boat, clock, () => null, () => true);
            events = SaveSystem.OpenEventHost(boat, clock, Pose, supplies, watch);
            reads = 0;
        }

        private void Reopen()
        {
            GameState.Reset();
            Assert.IsTrue(SaveSystem.Load());
            Open(clock.Seed, site, near);
        }

        private EventStatus Until(int tick)
        {
            EventStatus last = EventStatus.Ineligible;
            while (clock.Tick < tick)
            {
                var result = boat.Step(clock.Next, waves, IslandChart.CanOccupy);
                if (result != VesselStepResult.Advanced && result != VesselStepResult.Anchored)
                    Assert.Fail("运动受阻 " + result);
                clock.Advance();
                if (!watch.Advance()) Assert.Fail("值更未同步");
                if (clock.Tick >= supplies.NextDueTick && supplies.Advance().Status != SupplyStatus.Applied)
                    Assert.Fail("补给未同步");
                if (clock.Tick >= events.NextDueTick) last = events.Step();
            }
            return last;
        }

        private void Sql(string sql)
        {
            using var db = new SqliteDb(_file);
            db.Execute(sql);
        }

        [Test]
        public void EventSave_NoReadsOrWritesBeforeAnEligibleHit()
        {
            var bytes = File.ReadAllBytes(_file);
            Open(0, IslandChart.Islet, true);
            Assert.AreEqual(1250, events.NextDueTick);
            Assert.AreEqual(0, events.Count);
            Assert.IsNull(events.Latest);
            Assert.AreEqual(EventStatus.Ineligible, Until(1249));
            Assert.AreEqual(0, reads);
            for (int i = 0; i < 500; ++i)
                if (events.Step() != EventStatus.Ineligible) Assert.Fail("暂停重复判定");
            Assert.AreEqual(0, reads);
            Assert.AreEqual(EventStatus.Miss, Until(1250));
            Assert.AreEqual(0, events.Count);
            Assert.AreEqual(3750, events.NextDueTick);
            Assert.IsFalse(Directory.Exists(Path.Combine(_dir, "Backups")));
            CollectionAssert.AreEqual(bytes, File.ReadAllBytes(_file));
        }

        [Test]
        public void EventSave_FruitUsesActualPatchAndColdReloadDoesNotGrantTwice()
        {
            Open(10, IslandChart.Islet, true);
            Assert.AreEqual(EventStatus.Hit, Until(1250));
            var entry = events.Latest.Value;
            Assert.AreEqual(VoyageEvent.ParrotGrove, entry.Kind);
            Assert.AreEqual(2, entry.Amount);
            Assert.AreEqual(2, supplies.Read().Fruit);
            Assert.AreEqual(10, supplies.Read().FruitLeft);
            var saved = File.ReadAllBytes(_file);
            for (int i = 0; i < 3; ++i)
            {
                var old = events;
                Reopen();
                Assert.AreEqual(EventStatus.Stale, old.Step());
                Assert.AreEqual(3750, events.NextDueTick);
                Assert.AreEqual(EventStatus.Ineligible, events.Step());
                Assert.AreEqual(1, events.Count);
                Assert.AreEqual(entry.EffectId, events.Recent.Single().EffectId);
                Assert.AreEqual(2, supplies.Read().Fruit);
                Assert.AreEqual(10, supplies.Read().FruitLeft);
                Assert.AreEqual(1, GameState.CurrentShip.Provisions.History.Count);
            }
            CollectionAssert.AreEqual(saved, File.ReadAllBytes(_file));
            Assert.AreEqual(500, GameState.CurrentPlayer.Money);
            Assert.AreEqual(0, GameState.CurrentShip.Cargo.Count);
            Until(3750);
            Assert.AreEqual(1, events.Count);
        }

        [Test]
        public void EventSave_EmbersExtinguishOnlyARealFire()
        {
            Open(0, IslandChart.Islet, true);
            Until(1030);
            Assert.AreEqual(SupplyStatus.Applied, supplies.Execute("bundle", SupplyAction.Wood).Status);
            Assert.AreEqual(SupplyStatus.Applied, supplies.Execute("spark", SupplyAction.Light).Status);
            Assert.IsTrue(supplies.Read().Fire);
            Assert.AreEqual(EventStatus.Hit, Until(1250));
            Assert.AreEqual(VoyageEvent.Embers, events.Latest.Value.Kind);
            Assert.IsFalse(supplies.Read().Fire);
            Reopen();
            Assert.IsFalse(supplies.Read().Fire);
            Assert.AreEqual(1, supplies.Read().Wood);
            Assert.AreEqual(3, GameState.CurrentShip.Provisions.History.Count);
        }

        [Test]
        public void EventSave_RealAccessIsRequired()
        {
            Open(10, IslandChart.Islet, false);
            Assert.AreEqual(EventStatus.Ineligible, Until(1250));
            Assert.AreEqual(0, events.Count);
            Assert.AreEqual(0, supplies.Read().Fruit);
        }

        [Test]
        public void EventSave_AbortLeavesNoRewardsAndNormalSaveStillWorks()
        {
            Open(10, IslandChart.Islet, true);
            Until(1249);
            SaveSystem.SaveVoyage(Pose());
            var revision = GameState.Revision;
            Sql("CREATE TRIGGER block_event BEFORE INSERT ON ships BEGIN SELECT RAISE(ABORT,'no event'); END");
            Assert.AreEqual(EventStatus.Rejected, Until(1250));
            Assert.AreEqual(revision, GameState.Revision);
            Assert.IsFalse(events.RequiresReload);
            Assert.AreEqual(0, events.Count);
            Assert.AreEqual(0, supplies.Read().Fruit);
            Assert.AreEqual(12, supplies.Read().FruitLeft);
            Sql("DROP TRIGGER block_event");
            SaveSystem.SaveVoyage(Pose());
            Reopen();
            Assert.AreEqual(0, events.Count);
            Assert.AreEqual(0, supplies.Read().Fruit);
        }

        private CrewMember CastOff()
        {
            Open(60, IslandChart.Town);
            boat.AssignHelm(HelmSource.Player);
            Assert.IsTrue(watch.SyncDuty());
            var sailor = GameState.CrewAgents.Single();
            var scale = 1d;
            foreach (var id in sailor.TraitIds)
                if (TraitSeed.Find(id).StatMods.TryGetValue("fatigue_max", out var rate)) scale += rate;
            sailor.Stats.TickDaily(0, (float)(78 / scale));
            Assert.AreEqual(CrewDecision.Allowed, watch.AssignLookout(sailor));
            Assert.AreEqual(VesselCommandResult.Applied, boat.Command(HelmSource.Player, VesselCommand.Sail, .65));
            Assert.AreEqual(VesselCommandResult.Applied, boat.Command(HelmSource.Player, VesselCommand.WeighAnchor));
            return sailor;
        }

        [Test]
        public void EventSave_SquallReleasesTiredLookoutAndKeepsPlayerHelm()
        {
            var sailor = CastOff();
            Assert.AreEqual(EventStatus.Hit, Until(1250));
            Assert.AreEqual(VoyageEvent.Squall, events.Latest.Value.Kind);
            Assert.AreSame(sailor, GameState.CrewAgents.Single());
            Assert.AreEqual(sailor.Id, events.Latest.Value.CrewId);
            Assert.GreaterOrEqual(sailor.Stats.Fatigue, 80);
            Assert.AreEqual("deckhand", sailor.Role);
            Assert.IsNull(watch.Lookout);
            Assert.AreEqual(HelmSource.Player, boat.Helm);
            float fatigue = sailor.Stats.Fatigue;
            Reopen();
            Assert.AreEqual(fatigue, GameState.CrewAgents.Single().Stats.Fatigue);
            Assert.AreEqual(1, events.Count);
            Assert.IsNull(watch.Lookout);
            Assert.AreEqual(HelmSource.Player, boat.Helm);
            Until(2500);
            SaveSystem.SaveVoyage(Pose());
        }

        [Test]
        public void EventSave_AbortedSquallPreservesLiveDuty()
        {
            var sailor = CastOff();
            Until(1249);
            SaveSystem.SaveVoyage(Pose());
            float fatigue = sailor.Stats.Fatigue;
            Sql("CREATE TRIGGER reject BEFORE INSERT ON crew_agents BEGIN SELECT RAISE(ABORT,'cancel'); END");
            Assert.AreEqual(EventStatus.Rejected, Until(1250));
            Assert.AreSame(sailor, watch.Lookout);
            Assert.AreEqual(fatigue, sailor.Stats.Fatigue);
            Assert.AreEqual(0, events.Count);
            Sql("DROP TRIGGER reject");
            Reopen();
            Assert.AreEqual(1249, clock.Tick);
            Assert.AreEqual(EventStatus.Hit, Until(1250));
            Assert.AreEqual(1, events.Count);
        }

        [Test]
        public void EventSave_HiringAndMarketPreservePassageAndEvents()
        {
            Open(1, IslandChart.Town);
            var log = SaveSystem.OpenPassageLog(boat, Pose);
            var desk = SaveSystem.OpenHiringDesk(boat, Pose);
            Assert.AreEqual(PassageStatus.Registered, log.Observe());
            Assert.AreEqual(HiringStatus.Signed, desk.Sign(0, log.Read()));
            Assert.IsTrue(watch.Rebind());
            Assert.AreEqual(EventStatus.Hit, Until(26250));
            Assert.AreEqual(VoyageEvent.TavernQuarrel, events.Latest.Value.Kind);
            Assert.AreEqual(500, GameState.CurrentPlayer.Money);
            var market = new Market(SaveSystem.OpenTradeHost(boat, Pose, () => IslandChart.Town.Id));
            var quote = market.Quote(TradeSide.Buy, "sugar", 10);
            Assert.AreEqual(TradeStatus.Applied, market.Execute("market", quote.Quote).Status);
            Assert.AreEqual(361, GameState.CurrentPlayer.Money);
            Assert.IsTrue(GameState.Revision.StartsWith("supply1_watch1_event1_", StringComparison.Ordinal));
            Assert.IsTrue(GameState.Revision.EndsWith(PassageTrail.Marker, StringComparison.Ordinal));
            Reopen();
            Assert.AreEqual(1, events.Count);
            Assert.AreEqual(361, GameState.CurrentPlayer.Money);
            Assert.AreEqual(10, GameState.CurrentShip.Cargo["sugar"]);
            Assert.IsNotNull(SaveSystem.OpenPassageLog(boat, Pose).Read());
        }

        [Test]
        public void EventSave_ForeignRevisionCancelsCandidate()
        {
            Open(10, IslandChart.Islet, true);
            Until(1249);
            Sql("UPDATE save_revision SET revision='different-snapshot'");
            var external = File.ReadAllBytes(_file);
            Assert.AreEqual(EventStatus.Stale, Until(1250));
            Assert.IsTrue(events.RequiresReload);
            Assert.AreEqual(long.MaxValue, events.NextDueTick);
            Assert.AreEqual(0, events.Count);
            Assert.AreEqual(0, supplies.Read().Fruit);
            CollectionAssert.AreEqual(external, File.ReadAllBytes(_file));
        }

        [Test]
        public void EventSave_SilentActorMutationRollsBack()
        {
            var sailor = CastOff();
            Until(1249);
            SaveSystem.SaveVoyage(Pose());
            Sql("CREATE TRIGGER rewrite AFTER INSERT ON crew_agents BEGIN " +
                "UPDATE crew_agents SET stats_json=json_set(stats_json,'$.health',17); END");
            var prior = GameState.Revision;
            Assert.AreEqual(EventStatus.Rejected, Until(1250));
            Assert.AreSame(sailor, watch.Lookout);
            Assert.AreEqual(100, sailor.Stats.Health);
            Assert.AreEqual(prior, GameState.Revision);
            Sql("DROP TRIGGER rewrite");
            Reopen();
            Assert.AreEqual(100, GameState.CrewAgents.Single().Stats.Health);
            Assert.AreEqual(0, events.Count);
        }

        [Test]
        public void EventSave_PaymentAndEarlierIncidentReopenTogether()
        {
            Open(1, IslandChart.Town);
            var log = SaveSystem.OpenPassageLog(boat, Pose);
            var desk = SaveSystem.OpenHiringDesk(boat, Pose);
            Assert.AreEqual(PassageStatus.Registered, log.Observe());
            Assert.AreEqual(HiringStatus.Signed, desk.Sign(0, log.Read()));
            Assert.IsTrue(watch.Rebind());
            Assert.AreEqual(EventStatus.Hit, Until(26250));
            var entry = events.Latest.Value;
            Assert.AreEqual(500, GameState.CurrentPlayer.Money);
            boat.AssignHelm(HelmSource.Player);
            Assert.IsTrue(watch.SyncDuty());
            Assert.AreEqual(VesselCommandResult.Applied, boat.Command(HelmSource.Player, VesselCommand.WeighAnchor));
            long deadline = clock.Tick + 5000;
            while (clock.Tick < deadline && !log.OutsideHarbor(site.Id))
            {
                if (boat.Row(HelmSource.Player, 1, 0) != VesselCommandResult.Applied) Assert.Fail("划桨受阻");
                Until((int)clock.Tick + 1);
            }
            Assert.AreEqual(PassageStatus.Departed, log.Observe());
            deadline = clock.Tick + 5000;
            while (clock.Tick < deadline && (boat.X - site.BerthX > .16 || boat.Speed > .7))
            {
                double speed = Math.Min(.85, Math.Sqrt(Math.Max(.001, (boat.X - site.BerthX) * .1)));
                if (boat.Row(HelmSource.Player, Math.Max(-1, Math.Min(1, (-speed - boat.VelocityEast) * 8)), 0)
                    != VesselCommandResult.Applied) Assert.Fail("倒划受阻");
                Until((int)clock.Tick + 1);
            }
            Assert.AreEqual(VesselCommandResult.Applied, boat.Command(HelmSource.Player, VesselCommand.DropAnchor));
            Assert.AreSame(site, IslandChart.MooredAt(boat));
            Assert.AreEqual(PassageStatus.Returned, log.Observe());
            boat.AssignHelm(HelmSource.None);
            Assert.IsTrue(watch.SyncDuty());
            var approval = log.Read();
            Assert.AreEqual(PassageStatus.Confirmed, log.Confirm("incident-pay", approval, PayChoice.Wages));
            Assert.AreEqual(PassageStatus.Replay, log.Confirm("incident-pay", approval, PayChoice.Wages));
            Assert.AreEqual(498, GameState.CurrentPlayer.Money);
            Reopen();
            Assert.AreEqual(1, events.Count);
            Assert.AreEqual(entry.EffectId, events.Latest.Value.EffectId);
            Assert.AreEqual(498, GameState.CurrentPlayer.Money);
            foreach (var member in GameState.CrewAgents)
                Assert.AreEqual(1, member.Memory.ExportSnapshot().Events.Count(e => e.Kind == "payroll:incident-pay"));
            Assert.AreEqual(2, SaveSystem.OpenPassageLog(boat, Pose).FindPayment("incident-pay").Total);
        }

        [Test]
        public void EventSave_CorruptionCannotBeOverwritten()
        {
            Open(10, IslandChart.Islet, true);
            Assert.AreEqual(EventStatus.Hit, Until(1250));
            var original = File.ReadAllBytes(_file);
            foreach (string mutation in new[]
            {
                "UPDATE ships SET state_json=json_remove(state_json,'$.events')",
                "UPDATE ships SET state_json=json_set(state_json,'$.events.seed',999)",
                "UPDATE ships SET state_json=json_set(state_json,'$.events.log[0][0]',6)",
                "UPDATE ships SET state_json=json_set(state_json,'$.events.log[0][6]',9)",
                "UPDATE ships SET state_json=json_set(state_json,'$.events.log',json_array())",
                "UPDATE save_revision SET revision='changed'"
            })
            {
                File.WriteAllBytes(_file, original);
                Sql(mutation);
                var broken = File.ReadAllBytes(_file);
                Assert.AreEqual(SaveStatus.Corrupt, SaveSystem.Preview().Status);
                Assert.IsFalse(SaveSystem.Load());
                Assert.Catch(() => SaveSystem.SaveVoyage(Pose()));
                CollectionAssert.AreEqual(broken, File.ReadAllBytes(_file));
            }
        }
    }
}
