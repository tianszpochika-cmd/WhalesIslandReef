using System;
using System.Linq;
using NUnit.Framework;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;

namespace Navigation.Tests
{
    public sealed class HullTrialTests
    {
        private static readonly HullDesign Small = HullDesign.Find("small_fishing");
        private static readonly HullDesign Sloop = HullDesign.Find("sloop");

        [Test]
        public void Catalog_CoversFiveTypesWithoutChangingTwoSaveSeeds()
        {
            Assert.AreEqual(5, HullDesign.All.Count);
            Assert.AreEqual(2, ShipTypeSeed.All.Count);
            Assert.AreEqual(5, HullDesign.All.Select(x => x.Id).Distinct().Count());
            Assert.IsNull(HullDesign.Find("unknown"));
            foreach (var seed in ShipTypeSeed.All)
            {
                var ship = HullDesign.Find(seed.Id);
                Assert.AreEqual(seed.Name, ship.Name);
                Assert.AreEqual(seed.Speed, ship.SpeedRating);
                Assert.AreEqual(seed.Turn, ship.TurnRating);
                Assert.AreEqual(seed.CargoMax, ship.CargoSlots);
                Assert.AreEqual(seed.CrewMax, ship.CrewLimit);
                Assert.AreEqual(seed.CannonMax, ship.CannonLimit);
                Assert.AreEqual(seed.HullMax, ship.MaxHull);
                Assert.AreEqual(seed.Price, ship.ListPrice);
                Assert.AreEqual(seed.Draft, ship.NominalDraft, 1e-6);
            }
            Assert.AreEqual(.265, Small.EmptyDraft);
            Assert.AreEqual(4, Small.CrewLimit);
            Assert.AreEqual(40, Small.CargoSlots);
            Assert.AreEqual(1255.625, Small.CargoLimitKg);
            Assert.AreEqual(18, Sloop.OverallLength);
            Assert.AreEqual(14, Sloop.Length);
            Assert.AreEqual(4.2, Sloop.Beam);
            Assert.AreEqual(1.2, Sloop.Freeboard);
            Assert.AreEqual(40.04280744, Sloop.WaterplaneArea, .005);
            Assert.AreEqual(38.19159019 * 1025, Sloop.LightMassKg, .5);
        }

        [Test]
        public void Draft_IncreasesWithMassAndNeverAdmitsOverload()
        {
            foreach (var d in HullDesign.All)
            {
                int maximum = (int)d.CargoLimitKg;
                var full = new HullSurvey(d, d.MaxHull, maximum);
                Assert.AreEqual(d.EmptyDraft + maximum / (1025 * d.WaterplaneArea), full.Draft, 1e-12);
                Assert.Less(full.Draft, d.EmptyDraft + d.Freeboard);
                Assert.Throws<ArgumentOutOfRangeException>(() => new HullSurvey(d, d.MaxHull, maximum + 1));
                Assert.Throws<ArgumentOutOfRangeException>(() => new HullSurvey(d, -1));
                Assert.Throws<ArgumentOutOfRangeException>(() => new HullSurvey(d, d.MaxHull + 1));
                Assert.Throws<ArgumentOutOfRangeException>(() => new HullSurvey(d, d.MaxHull, -1));
                Assert.Throws<ArgumentOutOfRangeException>(() => new HullSurvey(d, d.MaxHull, maximum, full.FloodLimitKg + 1));
                var trial = new VesselTrial(full, 20, 20, 90);
                Assert.AreEqual(VesselStepResult.Grounded, trial.Step(Wind(0), new SeaSampler(false),
                    depthAt: (x, z) => full.Draft));
                Assert.AreEqual(VesselStepResult.Anchored, trial.Step(Wind(1), new SeaSampler(false),
                    depthAt: (x, z) => full.Draft + .01));
                Assert.AreEqual(VesselStepResult.OutOfSequence, trial.Step(Wind(1), new SeaSampler(false)));
            }
        }

        [Test]
        public void Damage_LeakPumpAndSinkingAreIsolatedFromTheOriginalSurvey()
        {
            var intact = new HullSurvey(Sloop, 150);
            Assert.AreEqual(0, intact.Damage(75, -1).AdvanceFlood(90).FloodKg);
            var broken = intact.Damage(100, -1);
            Assert.IsTrue(broken.Breached);
            var wet = broken.AdvanceFlood(20);
            Assert.AreEqual(1000, wet.FloodKg);
            Assert.AreEqual(wet.FloodKg, broken.AdvanceFlood(3).AdvanceFlood(17).FloodKg);
            Assert.Less(wet.Heel(0), 0);
            Assert.Greater(wet.Draft, intact.Draft);
            var pump = new HullSurvey(Sloop, 70, 0, 100, -1, TrialRefit.BilgePump);
            Assert.AreEqual(0, pump.AdvanceFlood(30).FloodKg);
            var wreck = wet.AdvanceFlood(int.MaxValue);
            Assert.IsTrue(wreck.Sunk);
            Assert.AreEqual(DeckExposure.Submerged, wreck.Exposure(0));
            Assert.Throws<InvalidOperationException>(() => new VesselTrial(wreck, 0, 0, 90));
            Assert.AreEqual(150, intact.Hull);
            Assert.AreEqual(0, intact.FloodKg);
            Assert.IsFalse(intact.Sunk);
        }

        [TestCase(-1)]
        [TestCase(1)]
        public void Heel_ThresholdsAreStrictOnBothSides(int side)
        {
            var dry = new HullSurvey(Sloop, 150);
            Assert.AreEqual(DeckExposure.Secure, dry.Exposure(side * 25));
            Assert.AreEqual(DeckExposure.Sliding, dry.Exposure(side * 25.001));
            var wet = new HullSurvey(Sloop, 30, 0, dry.FloodLimitKg / 2, side);
            Assert.AreEqual(side * 45, wet.Heel(side * 15));
            Assert.AreEqual(DeckExposure.Sliding, wet.Exposure(side * 15));
            Assert.AreEqual(DeckExposure.OverboardRisk, wet.Exposure(side * 15.001));
            Assert.Throws<ArgumentOutOfRangeException>(() => dry.Heel(double.NaN));
        }

        private static WeatherFrame Wind(int tick, int bearing = 90)
            => new WeatherFrame(0, tick, WeatherKind.Clear, bearing, 8, 0, 12000, 0);

        private static VesselTrial Sail(HullSurvey load, int bearing, bool helm = false)
        {
            var trial = new VesselTrial(load, 20, 20, 90);
            var water = new SeaSampler(false);
            trial.Command(VesselCommand.WeighAnchor);
            trial.Command(VesselCommand.Sail, 1);
            for (int i = 0; i < 15000; ++i)
            {
                if (helm && i == 14800) trial.Command(VesselCommand.Rudder, .5);
                if (trial.Step(Wind(i, bearing), water) != VesselStepResult.Advanced) Assert.Fail("未推进");
            }
            return trial;
        }

        [Test]
        public void Trial_AllDesignsUseTheSameWindAndRespondToTheRudder()
        {
            var speeds = new double[5];
            for (int i = 0; i < speeds.Length; i++)
            {
                var d = HullDesign.All[i];
                var load = new HullSurvey(d, d.MaxHull);
                var run = Sail(load, 90);
                var turn = Sail(load, 90, true);
                speeds[i] = run.Speed;
                Assert.Greater(run.Speed, 0);
                Assert.Less(run.Speed, 8);
                Assert.AreEqual(90, run.Heading, 1e-10);
                Assert.Greater(turn.Heading, run.Heading);
                Assert.AreEqual(14999, run.LastTick);
            }
            Assert.Greater(speeds[1], speeds[0]);
            Assert.Greater(speeds[2], speeds[1]);
            Assert.Greater(speeds[3], speeds[2]);
            Assert.Greater(speeds[1], speeds[4]);
        }

        [Test]
        public void Trial_SailsAndWaterInfluenceTheSameDynamics()
        {
            var fresh = new HullSurvey(Sloop, 150);
            var canvas = new HullSurvey(Sloop, 150, refit: TrialRefit.Sailcloth);
            Assert.Greater(Sail(canvas, 90).Speed, Sail(fresh, 90).Speed);
            var intact = Sail(fresh, 0);
            var repeat = Sail(fresh, 0);
            Assert.AreEqual(intact.X, repeat.X);
            Assert.AreEqual(intact.Heel, repeat.Heel);
            var swamped = new HullSurvey(Sloop, 40, 0, 42000, 1);
            var heavy = Sail(swamped, 90);
            Assert.Greater(heavy.Draft, intact.Draft);
            Assert.AreEqual(DeckExposure.OverboardRisk, heavy.Exposure);
            Assert.Less(heavy.Height, intact.Height);
        }

        [Test]
        public void Trial_SmallBoatAndSavedMotionMatchUnderVariableWeather()
        {
            var small = new FishingBoat(200, 10, 90);
            var trial = new VesselTrial(new HullSurvey(Small, 60, 180), 200, 10, 90);
            var clock = new WeatherClock(68, 21900, WeatherModel.Coastal);
            var water = new SeaSampler();
            Assert.IsTrue(small.SetCargoMass(180));
            small.Command(HelmSource.Player, VesselCommand.WeighAnchor);
            small.Command(HelmSource.Player, VesselCommand.Sail, .7);
            trial.Command(VesselCommand.WeighAnchor);
            trial.Command(VesselCommand.Sail, .7);
            for (int i = 0; i < 6000; ++i)
            {
                var frame = clock.Current;
                var expected = small.Step(frame, water);
                if (trial.Step(frame, water) != expected || small.X != trial.X || small.Z != trial.Z ||
                    small.Draft != trial.Draft || small.Pitch != trial.Pitch || small.Roll != trial.Heel ||
                    small.Height != trial.Height || small.Speed != trial.Speed || small.Heading != trial.Heading)
                    Assert.Fail("试验渔船轨迹变化 " + frame.Tick);
                if (i == 3000) small = FishingBoat.Restore(small.ExportSnapshot());
                clock.Advance();
            }
            var trialBody = new FishingBoat(0, 0, 90, new HullSurvey(Sloop, 150));
            Assert.Throws<InvalidOperationException>(() => trialBody.ExportSnapshot());
            Assert.IsFalse(trialBody.SetCargoMass(1));
            Assert.AreEqual(21, small.ExportSnapshot().ToFields().Count);
        }
    }
}
