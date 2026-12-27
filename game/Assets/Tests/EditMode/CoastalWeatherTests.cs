using System;
using System.Collections.Generic;
using NUnit.Framework;
using Whalebone.Systems.Navigation;

namespace Navigation.Tests
{
    /// <summary>沿岸天气候选。旧时钟的三种天气、原有降雨触发和航行回放均保留。</summary>
    public sealed class CoastalWeatherTests
    {
        private static WeatherClock Clock(int seed, long tick = 0)
            => new WeatherClock(seed, tick, WeatherModel.Coastal);

        [Test]
        public void Coastal_OnlyDryTargetsSplitIntoFiveKinds()
        {
            var old = new WeatherClock(68);
            var current = Clock(68);
            var originalKinds = new HashSet<WeatherKind>();
            var newKinds = new HashSet<WeatherKind>();
            for (int i = 0; i < 20; i++)
            {
                var legacy = old.Current;
                var frame = current.Current;
                originalKinds.Add(legacy.Kind);
                newKinds.Add(frame.Kind);
                if (frame.Kind == WeatherKind.Cloudy || frame.Kind == WeatherKind.Fog)
                {
                    Assert.AreEqual(WeatherKind.Clear, legacy.Kind);
                    Assert.AreEqual(0, frame.Rain);
                    Assert.Greater(frame.CloudCover, .5);
                }
                if (frame.Kind == WeatherKind.Fog)
                {
                    Assert.AreEqual(1, frame.Fog);
                    Assert.Less(frame.Visibility, 200);
                }
                old.Advance(3000);
                current.Advance(3000);
            }
            Assert.AreEqual(3, originalKinds.Count);
            Assert.AreEqual(5, newKinds.Count);
            Assert.AreEqual(WeatherKind.Clear, Clock(68).Current.Kind);
            Assert.AreEqual(WeatherKind.Cloudy, Clock(68, 6000).Current.Kind);
            Assert.AreEqual(WeatherKind.Fog, Clock(68, 24000).Current.Kind);
        }

        [Test]
        public void Coastal_WindRainAndSunRemainOnOriginalClock()
        {
            var old = new WeatherClock(68);
            var current = Clock(68);
            var last = current.Current;
            for (int t = 1; t <= 60000; ++t)
            {
                old.Advance();
                current.Advance();
                var a = old.Current;
                var b = current.Current;
                if (a.Rain != b.Rain || a.Day != b.Day || a.Hour != b.Hour || a.Daylight != b.Daylight ||
                    a.WindSpeed != b.WindSpeed || a.WindBearing != b.WindBearing ||
                    a.WindEast != b.WindEast || a.WindNorth != b.WindNorth || a.Tide != 0 || a.TideRate != 0)
                    Assert.Fail("legacy timing changed at " + t);
                if (!(b.Visibility >= 135 && b.Visibility <= 12000 && b.CloudCover >= 0 && b.CloudCover <= 1 &&
                      b.Fog >= 0 && b.Fog <= 1 && Math.Abs(b.CloudCover - last.CloudCover) < .002 &&
                      Math.Abs(b.Fog - last.Fog) < .002 && Math.Abs(b.WindSpeed - last.WindSpeed) < .01668 &&
                      Math.Abs(Math.Log(b.Visibility / last.Visibility)) < .008))
                    Assert.Fail("discontinuous input at " + t);
                last = b;
            }
        }

        [Test]
        public void Coastal_PauseJumpAndLargeTicksAreDeterministic()
        {
            foreach (int seed in new[] { int.MinValue, 0, 68, 1675, int.MaxValue })
            {
                var clock = Clock(seed);
                foreach (int jump in new[] { 0, 3000, 20999, 1, 60000, int.MaxValue })
                {
                    var frame = clock.Current;
                    clock.Advance(jump, paused: true);
                    Assert.AreEqual(frame, clock.Current);
                    clock.Advance(jump);
                    var copy = Clock(seed, clock.Tick);
                    Assert.AreEqual(clock.Current, copy.Current);
                    Assert.AreEqual(clock.Next, copy.Next);
                    Assert.AreEqual(WeatherModel.Legacy, new WeatherClock(seed).Model);
                    Assert.AreEqual(WeatherModel.Coastal, copy.Model);
                }
            }
            var late = Clock(68, long.MaxValue);
            Assert.IsFalse(CoastalWater.At(0, -114, late.Current).IsFallback);
            Assert.Throws<OverflowException>(() => late.Advance());
            Assert.Throws<ArgumentOutOfRangeException>(() => new WeatherClock(68, 0, (WeatherModel)99));
        }

        [Test]
        public void Coastal_SeaLevelDepthAndVelocityUseOneTide()
        {
            var flat = new SeaSampler(false);
            var waves = new SeaSampler();
            const int hz = WeatherClock.TicksPerSecond;
            foreach (int tick in new[] { 9, 2111, 6021, 22252, 23518, 30000, 31050, 60000 })
            {
                var w = Clock(68, tick).Current;
                var sample = flat.Sample(0, -125, w, .2, .1, -.4, .7);
                var flow = CoastalWater.At(0, -125, w);
                Assert.AreEqual(SeaSampler.MeanLevel + .2 + w.Tide, sample.Height, 1e-12);
                Assert.AreEqual(.9 + w.Tide, sample.Depth.Value, 1e-12);
                Assert.AreEqual(.1 + flow.CurrentEast, sample.CurrentEast, 1e-12);
                Assert.AreEqual(-.4 + flow.CurrentNorth, sample.CurrentNorth, 1e-12);
                Assert.AreEqual(w.TideRate, sample.VerticalSpeed);
                Assert.IsNull(waves.Sample(0, -125, w).Depth);
                foreach (var sea in new[] { flat, waves })
                {
                    double before = sea.Sample(0, -125, Clock(68, tick - 1).Current).Height;
                    double after = sea.Sample(0, -125, Clock(68, tick + 1).Current).Height;
                    double measured = (after - before) * hz * .5;
                    Assert.AreEqual(measured, sea.Sample(0, -125, w).VerticalSpeed, sea == flat ? 1e-10 : .0007);
                }
            }
        }

        [Test]
        public void Coastal_CurrentReversesAndSheltersApproaches()
        {
            var rising = Clock(0).Current;
            var falling = Clock(0, 15000).Current;
            foreach (var site in IslandChart.All)
            {
                double south = site.CenterZ - 100;
                Assert.Less(CoastalWater.At(site.CenterX, south, rising).CurrentEast, -.04);
                Assert.Greater(CoastalWater.At(site.CenterX, south, falling).CurrentEast, .04);
                var landing = CoastalWater.At(site.BerthX, site.BerthZ, rising);
                Assert.AreEqual(0, landing.CurrentEast);
                Assert.AreEqual(0, landing.CurrentNorth);
                Assert.AreEqual(0, CoastalWater.At(site.CenterX, south, new WeatherClock(0).Current).CurrentEast);
            }
            Assert.AreEqual(0, CoastalWater.At(2000, 2000, rising).CurrentEast);
        }

        [Test]
        public void Coastal_ActualDriftStopsWhenAnchored()
        {
            var clock = Clock(0);
            var boat = new FishingBoat(0, -126, 90);
            var sea = new SeaSampler(false);
            Assert.AreEqual(VesselCommandResult.Applied, boat.Command(HelmSource.Player, VesselCommand.WeighAnchor));
            for (int t = 0; t < 1000; ++t)
            {
                var status = boat.Step(clock.Next, sea, IslandChart.CanOccupy);
                if (status != VesselStepResult.Advanced) Assert.Fail(status.ToString());
                clock.Advance();
            }
            Assert.Less(boat.X, -.1);
            Assert.Less(boat.Speed, .05);
            Assert.AreEqual(VesselCommandResult.Applied, boat.Command(HelmSource.Player, VesselCommand.DropAnchor));
            double x = boat.X, z = boat.Z;
            for (int t = 0; t < 500; ++t)
            {
                boat.Step(clock.Next, sea, IslandChart.CanOccupy);
                clock.Advance();
            }
            Assert.AreEqual(x, boat.X);
            Assert.AreEqual(z, boat.Z);
            Assert.AreEqual(0, boat.Speed);
        }

        [Test]
        public void Coastal_TideChangesShallowWaterDecision()
        {
            var flat = new SeaSampler(false);
            foreach (int tick in new[] { 7500, 22500 })
            {
                var boat = new FishingBoat(0, -126, 90);
                var status = boat.Step(Clock(0, tick).Current, flat, IslandChart.CanOccupy, (x, z) => boat.Draft);
                Assert.IsTrue(boat.DepthKnown);
                Assert.AreEqual(tick == 7500 ? VesselStepResult.Anchored : VesselStepResult.Grounded, status);
                Assert.AreEqual(0, boat.Speed);
            }
        }

        [Test]
        public void Coastal_LoadedBerthsStayFixedAtBothExtremes()
        {
            var waves = new SeaSampler();
            foreach (var site in IslandChart.All)
            foreach (int tick in new[] { 7000, 22000 })
            {
                var boat = new FishingBoat(site.BerthX, site.BerthZ, IslandChart.BerthHeading);
                Assert.IsTrue(boat.SetCargoMass(720)); // 40 格，每格 18 kg
                var clock = Clock(0, tick);
                for (int j = 0; j < 1000; ++j)
                {
                    var result = boat.Step(clock.Next, waves, IslandChart.CanOccupy);
                    if (result != VesselStepResult.Anchored || IslandChart.MooredAt(boat) != site)
                        Assert.Fail("berth changed " + site.Id);
                    clock.Advance();
                }
                Assert.AreEqual(site.BerthX, boat.X);
                Assert.AreEqual(site.BerthZ, boat.Z);
                Assert.AreEqual(site, IslandChart.ShoreAt(site.LandingX, site.LandingZ));
                Assert.AreEqual(site, IslandChart.ShoreAt(site.FootX, site.FootZ));
            }
        }

        [Test]
        public void Coastal_InvalidCoordinatesAndOffsetsFailClosed()
        {
            var frame = Clock(0).Current;
            var sea = new SeaSampler();
            Assert.IsTrue(CoastalWater.At(0, 0, default).IsFallback);
            Assert.IsTrue(CoastalWater.At(double.NaN, 0, frame).IsFallback);
            Assert.IsTrue(CoastalWater.At(0, 1e7, frame).IsFallback);
            Assert.IsTrue(sea.Sample(1, 1, frame, currentEast: double.NaN).IsFallback);
            var boat = new FishingBoat(0, -126, 90);
            Assert.AreEqual(VesselStepResult.InvalidEnvironment, boat.Step(frame, sea, currentEast: -8));
            Assert.AreEqual(-1, boat.LastTick);
            Assert.AreEqual(0, boat.X);
        }
    }
}
