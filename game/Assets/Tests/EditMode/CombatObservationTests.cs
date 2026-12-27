using System;
using System.Collections.Generic;
using NUnit.Framework;
using Whalebone.Systems.Combat;
using Whalebone.Systems.Crew;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;

namespace Combat.Tests
{
    public sealed class CombatObservationTests
    {
        private const string Small = "small_fishing", Sloop = "sloop";
        private const HelmSource Player = HelmSource.Player;
        private static readonly CombatContact[] Clear = Array.Empty<CombatContact>();
        private static WeatherFrame Weather => new WeatherClock(0, 1, WeatherModel.Coastal).Current;

        // 仅用于精确测试边界。连续实船与岗位联测从真实泊位按船只命令推进。
        private static CombatContact Site(string id, double x, double z, double heading = 0, string type = Small,
            int guns = 0, int loaded = 0, long tick = 1, string world = "world", int seed = 0,
            WeatherModel climate = WeatherModel.Coastal, bool sunk = false, HullWork job = HullWork.None,
            double roll = 0)
        {
            var fields = FishingBoat.AtBerth(IslandChart.Town, type).ExportSnapshot().ToFields();
            fields["x"] = x;
            fields["z"] = z;
            fields["heading"] = heading;
            fields["lastTick"] = tick;
            fields["roll"] = roll;
            return new CombatContact(world, id, type, seed, climate, VesselSnapshot.FromFields(fields),
                guns, loaded, sunk, job);
        }

        private static CombatContact Source(int guns = 1, int loaded = 0, HullWork job = HullWork.None) =>
            Site("a", 200, 200, type: Sloop, guns: guns, loaded: loaded, job: job);
        private static CombatContact Target => Site("b", 110, 200);
        private static CrewMember Gunner(string id = "g") =>
            CrewMember.Create(id, "船员", "gunner", "eng", new[] { "trait_former_navy" });
        private static CrewWatch Watch(CrewMember actor, long tick = 1, string id = "a") =>
            CrewWatch.Open(id, tick, 12, new[] { actor.Id }, new[] { actor }, new WatchDuty(false));

        private static Verdict Sight(CombatContact a, CombatContact b, params CombatContact[] others) =>
            CombatSight.Observe(a, b, Weather, others, out _);

        [Test]
        public void Sight_UsesPartsOfTheRealIslandAndOtherHullOutlines()
        {
            Assert.AreEqual(Verdict.Obstructed, Sight(Site("a", -40, -20), Site("b", 40, -20)));
            Assert.AreEqual(Verdict.Obstructed, Sight(Site("a", -22, 0, 90, Sloop), Site("b", 22, 0, 90)));
            Assert.AreEqual(Verdict.Accepted, Sight(Site("a", -22, 6, 90, Sloop), Site("b", 22, 6, 90)));
            Assert.AreEqual(Verdict.Obstructed, Sight(Source(), Target, Site("c", 155, 202.34)));
            Assert.AreEqual(Verdict.Accepted, Sight(Source(), Target, Site("c", 155, 202.35)));
            Assert.AreEqual(Verdict.Accepted, Sight(Source(), Target, Site("c", 155, 202, 90)));
            Assert.AreEqual(Verdict.Obstructed, Sight(Source(), Target, Site("c", 155, 202, 45)));
            Assert.AreEqual(Verdict.Obstructed, Sight(Source(), Site("b", 200, 190.35)));
            Assert.AreEqual(Verdict.Accepted, Sight(Source(), Site("b", 200, 209.65)));
            Assert.AreEqual(Verdict.Obstructed, Sight(Source(), Site("b", 200, 200)));
            Assert.AreEqual(Verdict.BadObservation, Sight(Source(), Site("b", 0, -15)));
        }

        [Test]
        public void Sight_RejectsStaleMissingOrAmbiguousContactsAndForeignWeather()
        {
            Assert.AreEqual(Verdict.BadTick, Sight(Source(), Site("b", 110, 200, tick: 0)));
            Assert.AreEqual(Verdict.BadTick, Sight(Source(), Target, Site("c", 110, 240, tick: 2)));
            Assert.AreEqual(Verdict.BadTick, Sight(Source(), Site("b", 110, 200, climate: WeatherModel.Legacy)));
            Assert.AreEqual(Verdict.BadTick, Sight(Source(), Site("b", 110, 200, seed: 123)));
            Assert.AreEqual(Verdict.Invalid, Sight(Source(), Site("b", 110, 200, world: "other")));
            Assert.AreEqual(Verdict.Invalid, Sight(Source(), Site("b", 110, 200, sunk: true)));
            Assert.AreEqual(Verdict.Invalid, Sight(Source(), default));
            Assert.AreEqual(Verdict.BadObservation, Sight(Source(), Target, null));
            Assert.AreEqual(Verdict.BadObservation, Sight(Source(), Source()));
            Assert.AreEqual(Verdict.BadObservation, Sight(Source(), Target, Site("c", 180, 230), Site("c", 170, 250)));
            var forged = new WeatherFrame(0, 1, WeatherKind.Clear, 30, 8, 0, 1000, 1, WeatherModel.Coastal);
            Assert.AreEqual(Verdict.BadObservation, CombatSight.Observe(Source(), Target, forged, Clear, out _));
        }

        [Test]
        public void Sight_UsesSignedGameBearingAndCurrentWeather()
        {
            var a = Site("a", 200, 200, 315, Sloop, 2, roll: -5.01);
            Assert.AreEqual(Verdict.Accepted, CombatSight.Observe(a, Site("b", 200, 290), Weather, Clear, out var sight));
            Assert.AreEqual(45, sight.Bearing, 1e-10);
            Assert.AreEqual(90, sight.Distance, 1e-10);
            Assert.AreEqual(-5.01, sight.Roll);
            int fog = 0, rain = 0;
            for (long t = 3000; t < 300000 && (fog == 0 || rain == 0); t += 3000)
            {
                var w = new WeatherClock(0, t, WeatherModel.Coastal).Current;
                if (w.Visibility != 135 && w.Rain != 1) continue;
                var gunner = Gunner();
                Assert.AreEqual(Verdict.Accepted, BatteryObservation.Read(
                    Site("a", 200, 200, type: Sloop, guns: 1, tick: t, roll: -5.01),
                    Site("b", 60, 200, tick: t), w, Clear, Watch(gunner, t), new[] { gunner }, false, out var read));
                Assert.AreEqual(w.Rain, read.Sight.Rain);
                Assert.AreEqual(w.Visibility, read.Sight.Visibility);
                if (w.Visibility == 135)
                {
                    Assert.AreEqual(Verdict.TooFar, read.Estimate(0).Status);
                    fog++;
                }
                else
                {
                    Assert.AreEqual(3, read.Estimate(0).RainCost);
                    Assert.AreEqual(2, read.Estimate(0).RollCost);
                    rain++;
                }
            }
            Assert.Greater(Math.Min(fog, rain), 0);
        }

        [Test]
        public void Battery_VerifiesRegistryAndNeverInfersHistoricalAmmunition()
        {
            var actor = Gunner();
            var watch = Watch(actor);
            Assert.AreEqual(Verdict.BadPosition, Sight(Site("a", 200, 200, guns: 1), Target));
            Assert.AreEqual(Verdict.BadPosition, Sight(Source(9), Target));
            Assert.AreEqual(Verdict.BadPosition, Sight(Source(8, 9), Target));
            Assert.AreEqual(Verdict.BadPosition, Sight(Source(-1), Target));
            Assert.AreEqual(Verdict.Accepted, BatteryObservation.Read(Source(1, 1), Target, Weather,
                Clear, watch, new[] { actor }, false, out var old));
            Assert.IsFalse(old.TryEmptyTrial(out _));
            Assert.AreEqual(Verdict.Accepted, BatteryObservation.Read(Site("a", 200, 200), Target, Weather,
                Clear, watch, Array.Empty<CrewMember>(), false, out var bare));
            Assert.AreEqual(0, bare.Installed);
            Assert.AreEqual(Verdict.BadPosition, bare.Estimate(0).Status);
            Assert.IsTrue(bare.TryEmptyTrial(out var state));
            Assert.AreEqual(0, state.Cannons);
        }

        [TestCase(75, 100, 60, 60, CrewDecision.Allowed)]
        [TestCase(80, 100, 60, 60, CrewDecision.TooTired)]
        [TestCase(10, 29, 60, 60, CrewDecision.Unfit)]
        [TestCase(10, 80, 19, 60, CrewDecision.Refused)]
        [TestCase(10, 80, 60, 14, CrewDecision.Refused)]
        public void Battery_GunnerEligibilityComesFromTheSameMember(int fatigue, int health, int loyalty, int morale,
            CrewDecision expected)
        {
            var actor = new CrewMember(new CrewSnapshot { Id = "crew", Name = "炮手", Role = "gunner", Culture = "eng",
                Health = health, Fatigue = fatigue, Morale = morale, Loyalty = loyalty });
            var watch = Watch(actor);
            Assert.AreEqual(Verdict.Accepted, BatteryObservation.Read(Source(), Target, Weather, Clear,
                watch, new[] { actor }, false, out var sample));
            Assert.AreEqual(expected, sample.Eligibility(0));
            Assert.AreEqual(CrewDecision.UnknownAction, actor.CheckCommand("fire_cannon", true));
            Assert.AreEqual(fatigue, actor.Stats.Fatigue);
            if (expected != CrewDecision.Allowed)
                Assert.AreEqual(Verdict.Vacant, sample.Estimate(0).Status);
            else
            {
                Assert.AreEqual(3, sample.Estimate(0).FatigueCost);
                var trial = BatteryState.Start(0, 8, 1).Advance(1, sample.Posts, false).Next;
                Assert.AreEqual(400, trial.Load(1, 1, 0, Ammunition.Solid, 1).Next[0].Required);
            }
        }

        [Test]
        public void Battery_RejectsImpostorsAndDoubleBooking()
        {
            var actor = Gunner();
            var watch = Watch(actor);
            Verdict Read(IWatchReadings readings, params CrewMember[] list) =>
                BatteryObservation.Read(Source(2), Target, Weather, Clear, readings, list, false, out _);
            Assert.AreEqual(Verdict.BadCrew, Read(watch, actor, actor));
            Assert.AreEqual(Verdict.BadCrew, Read(watch, actor));
            Assert.AreEqual(Verdict.BadCrew, Read(watch, Gunner(), null));
            Assert.AreEqual(Verdict.BadCrew, Read(watch, Gunner("absent"), null));
            Assert.AreEqual(Verdict.BadCrew, Read(Watch(Gunner(), 0), null, null));
            Assert.AreEqual(Verdict.BadCrew, Read(Watch(Gunner(), id: "other"), null, null));
            Assert.AreEqual(Verdict.BadCrew, Read(null, null, null));
            Assert.AreEqual(Verdict.Accepted, BatteryObservation.Read(Source(job: HullWork.Pump), Target,
                Weather, Clear, watch, new[] { actor }, false, out var busy));
            Assert.AreEqual(Verdict.Busy, busy.Estimate(0).Status);
            Assert.AreEqual(0, busy.Posts[0].Member);
            Assert.AreEqual(Verdict.Accepted, BatteryObservation.Read(Source(), Target,
                Weather, Clear, watch, new[] { actor }, true, out var boarded));
            Assert.AreEqual(Verdict.Boarding, boarded.Estimate(0).Status);
            Assert.AreEqual(0, boarded.Posts[0].Member);
            actor.Retire();
            Assert.AreEqual(Verdict.BadCrew, Read(watch, actor, null));
        }

        [Test]
        public void Battery_WatchAndLookoutCannotFillStations()
        {
            var people = new[] { CrewMember.Create("h", "驾驶", "helmsman"), CrewMember.Create("l", "瞭望", "lookout"),
                CrewMember.Create("d", "水手"), Gunner() };
            var watch = CrewWatch.Open("a", 1, 12, new[] { "h", "l", "d", "g" }, people, new WatchDuty(false, "h", "l"));
            Assert.AreEqual(Verdict.Accepted, BatteryObservation.Read(Source(4), Target, Weather, Clear,
                watch, people, false, out var sample));
            for (int i = 0; i < 3; i++)
            {
                Assert.AreEqual(CrewDecision.WrongRole, sample.Eligibility(i));
                Assert.AreEqual(0, sample.Posts[i].Member);
            }
            Assert.AreEqual(CrewDecision.Allowed, sample.Eligibility(3));
            Assert.AreEqual(Verdict.OutOfArc, sample.Estimate(3).Status);
            Assert.AreEqual(1, watch.Tick);
        }
        [Test]
        public void Rules_NoPublicConstructorCanIssueCommandsOrInventCrew()
        {
            foreach (Type type in new[] { typeof(BatteryState), typeof(Gunnery), typeof(GunPost), typeof(GameSight),
                typeof(CombatContact), typeof(CombatSight), typeof(BatteryObservation), typeof(BatteryChange) })
                Assert.IsFalse(type.IsVisible, type.Name);
            Assert.IsEmpty(typeof(HitEstimate).GetConstructors());
        }


        [Test]
        public void Shipboard_TwoPhysicalVesselsUseTheSameWeatherAndRosterWithoutPublishingAnyChange()
        {
            var clock = new WeatherClock(68, 0, WeatherModel.Coastal);
            var sea = new SeaSampler();
            var other = FishingBoat.AtBerth(IslandChart.Town, Small);
            other.AssignHelm(Player);
            Assert.AreEqual(VesselCommandResult.Applied, other.Command(Player, VesselCommand.WeighAnchor));
            void Oar(int drive, int turn)
            {
                if (clock.Tick > 15000 || other.Row(Player, drive, turn) != VesselCommandResult.Applied)
                    Assert.Fail("row " + clock.Tick);
                clock.Advance();
                var result = other.Step(clock.Current, sea, IslandChart.CanOccupy);
                if (result != VesselStepResult.Advanced) Assert.Fail("motion " + clock.Tick + " " + result);
            }
            while (other.X < 20) Oar(1, 0);
            while (other.Speed > .6) Oar(-1, 0);
            Assert.AreEqual(VesselCommandResult.Applied, other.Command(Player, VesselCommand.DropAnchor));
            other.Command(Player, VesselCommand.WeighAnchor);
            while (other.Heading > 2) Oar(0, -1);
            Assert.AreEqual(VesselCommandResult.Applied, other.Command(Player, VesselCommand.DropAnchor));
            other.Command(Player, VesselCommand.WeighAnchor);
            while (other.Z < 78) Oar(1, 0);
            while (other.Speed > .6) Oar(-1, 0);
            Assert.AreEqual(VesselCommandResult.Applied, other.Command(Player, VesselCommand.DropAnchor));

            // 试验船籍只存在于此项测试。船上不授予真实炮、弹药或新岗位。
            var own = FishingBoat.AtBerth(IslandChart.Town, Sloop);
            Assert.AreEqual(VesselStepResult.Anchored, own.Step(clock.Current, sea, IslandChart.CanOccupy));
            var ship = ShipState.CreateNew("s", ShipTypeSeed.Find(Sloop), "captain");
            var targetShip = ShipState.CreateNew("f", ShipTypeSeed.Find(Small), "other");
            ship.Cannons = 1;
            var actor = Gunner();
            ship.CrewIds.Add(actor.Id);
            var crew = new[] { actor };
            var watch = CrewWatch.Open(ship.Id, clock.Tick, ship.CrewCapacity, ship.CrewIds, crew, new WatchDuty(false));
            CombatContact Read(ShipState manifest, FishingBoat live) =>
                new CombatContact("test", manifest.Id, manifest.ShipTypeId, clock.Seed, manifest.Climate,
                    live.ExportSnapshot(), manifest.Cannons, manifest.LoadedCount, false, HullWork.None);
            BatteryObservation Sample()
            {
                var status = BatteryObservation.Read(Read(ship, own), Read(targetShip, other), clock.Current, Clear,
                    watch, crew, false, out var measurement);
                if (status != Verdict.Accepted) Assert.Fail("read at " + clock.Tick + " " + status);
                return measurement;
            }

            var first = Sample();
            Assert.AreEqual(4, first.Estimate(0).SkillBonus);
            Assert.AreEqual(Verdict.Accepted, first.Estimate(0).Status);
            Assert.IsTrue(first.TryEmptyTrial(out var trial));
            Assert.AreEqual(1, trial.Cannons);
            for (int i = 0; i <= 300; i++)
            {
                clock.Advance();
                var weather = clock.Current;
                own.Step(weather, sea, IslandChart.CanOccupy);
                other.Step(weather, sea, IslandChart.CanOccupy);
                watch.Advance(clock.Tick, t =>
                {
                    var w = new WeatherClock(clock.Seed, t, clock.Model).Current;
                    return new WatchConditions(t, w.WindSpeed, w.Rain, w.Visibility, false, false);
                });
                var measured = Sample();
                var change = trial.Advance(clock.Tick, measured.Posts, measured.Boarding);
                if (change.Status != Verdict.Accepted) Assert.Fail("advance");
                trial = change.Next;
                if (i == 0) trial = trial.Load(clock.Tick, 1, 0, Ammunition.Solid, 1).Next;
                if (i == 299) Assert.AreEqual(0, trial.LoadedCount);
            }
            Assert.AreEqual(1, trial.LoadedCount);
            var prior = own.ExportSnapshot().ToFields();
            var last = Sample();
            Assert.AreEqual(own.Roll, last.Sight.Roll);
            Assert.AreEqual(clock.Current.Rain, last.Sight.Rain);
            var estimate = last.Estimate(0);
            var test = trial.Fire(clock.Tick, 2, Broadside.Port, Ammunition.Solid, last.Sight);
            Assert.AreEqual(Verdict.Accepted, test.Status);
            Assert.AreEqual(76.96, last.Sight.Distance, .05);
            Assert.AreEqual(-72.477, last.Sight.Bearing, .05);
            Assert.AreEqual(5, estimate.Score);
            Assert.AreEqual(1, test.Hits);
            Assert.AreEqual(1, test.Spent);
#if !UNITY_5_3_OR_NEWER
            Console.WriteLine(FormattableString.Invariant($"sample,{first.Sight.Tick},{last.Sight.Tick},{own.X:R},{own.Z:R},{other.X:R},{other.Z:R},{last.Sight.Distance:R},{last.Sight.Bearing:R},{last.Sight.Roll:R},{last.Sight.Rain:R},{estimate.Score},{test.Spent},{test.Hits}"));
#endif
            Assert.AreEqual(1, trial.LoadedCount);
            Assert.AreEqual(0, ship.LoadedCount);
            Assert.AreEqual(1, ship.Cannons);
            Assert.AreEqual(0, targetShip.Cannons);
            Assert.AreEqual(60, targetShip.Hull);
            Assert.IsEmpty(targetShip.Cargo);
            Assert.IsEmpty(ship.Cargo);
            CollectionAssert.AreEquivalent(prior, own.ExportSnapshot().ToFields());
            Assert.AreEqual(clock.Tick, watch.Tick);
            Assert.AreEqual("gunner", actor.Role);
        }
    }
}
