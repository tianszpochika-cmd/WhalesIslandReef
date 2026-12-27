using System;
using NUnit.Framework;
using Whalebone.Systems.Navigation;

namespace Navigation.Tests
{
    /// <summary>比较分帧推进、原船体积分、装载影响和试航与现实航行的隔离。</summary>
    public sealed class SailComparisonTests
    {
        private static HullSurvey Small(int kg = 0) => new HullSurvey(HullDesign.Find("small_fishing"), 60, kg);
        private static HullSurvey Sloop(int kg = 0) => new HullSurvey(HullDesign.Find("sloop"), 150, kg);

        [Test]
        public void Comparison_NoAutomaticRunAndBoundedBatches()
        {
            var pair = new SailComparison(Small(), Sloop(), false);
            Assert.IsFalse(pair.Complete);
            Assert.AreEqual(0, pair.ElapsedTicks);
            Assert.AreEqual(0, pair.CurrentSpeed);
            Assert.AreEqual(0, pair.OfferedMetres);
            pair.Advance(0);
            Assert.Throws<ArgumentOutOfRangeException>(() => pair.Advance(-1));
            Assert.AreEqual(0, pair.ElapsedTicks);
            pair.Advance(int.MaxValue);
            Assert.AreEqual(512, pair.ElapsedTicks);
            Assert.Greater(pair.CurrentMetres, 0);
            for (int i = 1; i < 29; i++) pair.Advance(512);
            Assert.AreEqual(14848, pair.ElapsedTicks);
            Assert.IsFalse(pair.Complete);
            pair.Advance(151);
            Assert.IsFalse(pair.Complete);
            pair.Advance(512);
            Assert.IsTrue(pair.Complete);
            Assert.AreEqual(15000, pair.ElapsedTicks);
            var speed = pair.OfferedSpeed;
            var distance = pair.CurrentMetres;
            pair.Advance(int.MaxValue);
            Assert.AreEqual(15000, pair.ElapsedTicks);
            Assert.AreEqual(speed, pair.OfferedSpeed);
            Assert.AreEqual(distance, pair.CurrentMetres);
        }

        [TestCase(false, 0, 2.558459249, 4.020768353, 757.313282, 1068.739748)]
        [TestCase(true, 0, 1.732211183, 3.325546740, 507.041886, 763.424153)]
        [TestCase(false, 180, 2.558459249, 4.020738713, 754.472279, 1068.107243)]
        [TestCase(true, 180, 1.732211183, 3.324497777, 503.541763, 762.347577)]
        public void Comparison_ObservedTrialMatchesSingleBoatInputs(bool beam, int kg, double current,
            double offered, double currentPath, double offeredPath)
        {
            var pair = new SailComparison(Small(kg), Sloop(kg), beam);
            for (int i = 0; i < 59; ++i) pair.Advance(256);
            Assert.IsTrue(pair.Complete);
            Assert.AreEqual(current, pair.CurrentSpeed, 1e-5);
            Assert.AreEqual(offered, pair.OfferedSpeed, 1e-5);
            Assert.AreEqual(currentPath, pair.CurrentMetres, .001);
            Assert.AreEqual(offeredPath, pair.OfferedMetres, .001);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Comparison_RouteIncludesLeewayAndMatchesDirectIntegration(bool beam)
        {
            var hull = Sloop(180);
            var pair = new SailComparison(Small(180), hull, beam);
            var boat = new VesselTrial(hull, 50, 20, 90);
            var water = new SeaSampler(false);
            Assert.AreEqual(VesselCommandResult.Applied, boat.Command(VesselCommand.WeighAnchor));
            Assert.AreEqual(VesselCommandResult.Applied, boat.Command(VesselCommand.Sail, 1));
            double integrated = 0;
            int tick = 0;
            for (int i = 0; i < 118; i++)
            {
                pair.Advance(128);
                while (tick < pair.ElapsedTicks)
                {
                    var wind = new WeatherFrame(0, tick++, WeatherKind.Clear, beam ? 0 : 90, 8, 0, 12000, 0);
                    if (boat.Step(wind, water) != VesselStepResult.Advanced) Assert.Fail("独立试航未推进");
                    integrated += boat.Speed / WeatherClock.TicksPerSecond;
                }
                Assert.AreEqual(boat.Speed, pair.OfferedSpeed, 1e-12);
                Assert.AreEqual(integrated, pair.OfferedMetres, 1e-8);
            }
            Assert.AreEqual(15000, tick);
            if (beam) Assert.Greater(pair.OfferedMetres, boat.X - 50);
        }

        [Test]
        public void Comparison_BatchingAndOrderDoNotBiasResults()
        {
            var current = Sloop(180);
            var candidate = new HullSurvey(current.Design, 150, 180, refit: TrialRefit.Sailcloth);
            var first = new SailComparison(current, candidate, true);
            var swapped = new SailComparison(candidate, current, true);
            for (int i = 0; i < 30; ++i) first.Advance(512);
            for (int i = 0; i < 100; ++i)
            {
                swapped.Advance(47);
                swapped.Advance(103);
            }
            Assert.IsTrue(first.Complete && swapped.Complete);
            Assert.AreEqual(first.CurrentSpeed, swapped.OfferedSpeed);
            Assert.AreEqual(first.OfferedSpeed, swapped.CurrentSpeed);
            Assert.AreEqual(first.CurrentMetres, swapped.OfferedMetres);
            Assert.AreEqual(first.OfferedMetres, swapped.CurrentMetres);
            Assert.Greater(first.OfferedSpeed, first.CurrentSpeed);
            Assert.AreEqual(TrialRefit.None, current.Refit);
            Assert.AreEqual(180, current.CargoKg);
        }

        [Test]
        public void Comparison_RejectsUnavailableSurveyAndLeavesLiveClockAlone()
        {
            var clock = new WeatherClock(68, 2000, WeatherModel.Coastal);
            var boat = new FishingBoat(100, 50, 90);
            boat.Step(clock.Current, new SeaSampler());
            var prior = boat.ExportSnapshot().ToFields();
            var survey = Small(180);
            var sunken = survey.Damage(60, 1).AdvanceFlood(int.MaxValue);
            Assert.Throws<ArgumentNullException>(() => new SailComparison(null, survey, false));
            Assert.Throws<ArgumentNullException>(() => new SailComparison(survey, null, false));
            Assert.Throws<InvalidOperationException>(() => new SailComparison(survey, sunken, true));
            var pair = new SailComparison(survey, survey, true);
            pair.Advance(32);
            Assert.AreEqual(pair.CurrentMetres, pair.OfferedMetres);
            Assert.AreEqual(pair.CurrentSpeed, pair.OfferedSpeed);
            Assert.AreEqual(2000, clock.Tick);
            CollectionAssert.AreEquivalent(prior, boat.ExportSnapshot().ToFields());
        }
    }
}
