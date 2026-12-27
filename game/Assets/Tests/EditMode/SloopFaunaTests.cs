using System;
using System.Linq;
using NUnit.Framework;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Ecology;

namespace Ecology.Tests
{
    /// <summary>用 v2 船体复核水下交会与伴航，不修改航行或世界状态。</summary>
    public sealed class SloopFaunaTests
    {
        private const int Tick = 106054;
        private readonly SeaSampler sea = new SeaSampler();

        private static FishingBoat Sloop(int tick, double x, double z, double heading, bool moving, bool listing)
        {
            var fields = FishingBoat.AtBerth(IslandChart.Town, "sloop", 9000).ExportSnapshot().ToFields();
            fields["lastTick"] = (long)tick;
            fields["x"] = x;
            fields["z"] = z;
            fields["heading"] = heading;
            fields["anchored"] = !moving;
            if (moving)
            {
                fields["east"] = Math.Sin(heading * Math.PI / 180) * 4;
                fields["north"] = Math.Cos(heading * Math.PI / 180) * 4;
            }
            if (listing)
            {
                fields["pitch"] = 18d;
                fields["roll"] = -20d;
                fields["height"] = -.33;
            }
            return FishingBoat.Restore(VesselSnapshot.FromFields(fields));
        }

        private AnimalPose[] Sample(int tick, double x, double z, FishingBoat boat = null,
            double? depth = null, AnimalCue danger = default)
        {
            var weather = new WeatherClock(68, tick, WeatherModel.Coastal).Current;
            var view = new FaunaView(weather, sea, x, z, boat, danger: danger, depthAt: (u,v) => depth);
            var poses = new AnimalPose[FaunaField.Capacity];
            int count = FaunaField.Sample(view, poses);
            return poses.Take(count).ToArray();
        }

        [TestCase(AnimalKind.Humpback, Tick, 281, 167, 14.7, 1.576, 1.64, 5.2)]
        [TestCase(AnimalKind.ReefShark, 300, 313, 394, 9.5, .466, .288, 2)]
        [TestCase(AnimalKind.Manta, 500, 593, 288, 11, .6, .6, 2)]
        [TestCase(AnimalKind.GreenTurtle, 100, 278, 442, 8.9, .32, .32, 2)]
        public void Sloop_KeelAndBottomClearanceUseRealHull(AnimalKind kind, int tick,
            double x, double z, double reach, double top, double bottom, double thin)
        {
            var natural = Sample(tick, x, z).First(p => p.Kind == kind);
            var boat = Sloop(tick, natural.X + reach, natural.Z, 90, false, true);
            var start = boat.ExportSnapshot().ToFields();
            var result = Sample(tick, x, z, boat, 14).Single(p => p.Track == natural.Track);
            Assert.AreEqual(AnimalAction.Dive, result.Action);
            Assert.AreEqual(0, result.Pitch, 1e-9);
            Assert.AreEqual(natural.X, result.X);
            Assert.AreEqual(natural.Z, result.Z);
            double floor = boat.Height - boat.Draft - 7.55 * Math.Sin(Math.PI / 10) - 2.15 * Math.Sin(Math.PI / 9);
            Assert.LessOrEqual(result.Y.Value + top, floor - .60 + 1e-8);
            Assert.GreaterOrEqual(result.Y.Value - bottom, SeaSampler.MeanLevel - 14 + .12);
            Assert.IsFalse(Sample(tick, x, z, boat, thin).Any(p => p.Track == natural.Track));
            var missing = Sample(tick, x, z, boat).Single(p => p.Track == natural.Track);
            Assert.IsFalse(missing.DepthKnown);
            Assert.AreEqual(result.Y, missing.Y);
            CollectionAssert.AreEquivalent(start, boat.ExportSnapshot().ToFields());
        }

        [Test]
        public void Sloop_BowEscortsAreOutsideTheOccupiedVolumeIncludingDuringAlarm()
        {
            foreach (int heading in new[] { 0, 37, 90, 180, 265, 359 })
            for (int tick = 3000; tick < 3230; tick += 5)
            {
                var boat = Sloop(tick, 250, 200, heading, true, false);
                var normal = Sample(tick, 250, 200, boat).Where(p => p.Kind == AnimalKind.Bottlenose).ToArray();
                Assert.AreEqual(2, normal.Length);
                foreach (var p in normal)
                {
                    double dx = p.X - boat.X, dz = p.Z - boat.Z;
                    double along = dx * Math.Sin(heading * Math.PI / 180) + dz * Math.Cos(heading * Math.PI / 180);
                    Assert.Greater(along, 7.05);
                    Assert.Greater(Math.Sqrt(dx * dx + dz * dz), 9.75);
                    var cue = new AnimalCue(new WeatherClock(68, tick - 90, WeatherModel.Coastal).Current,
                        p.X + .1 * dx, p.Z + .1 * dz);
                    var moving = Sample(tick, 250, 200, boat, danger: cue).Single(a => a.Track == p.Track);
                    Assert.AreEqual(AnimalAction.Flee, moving.Action);
                    Assert.GreaterOrEqual(Math.Sqrt(Math.Pow(moving.X - boat.X, 2) + Math.Pow(moving.Z - boat.Z, 2)),
                        9.75 - 1e-9);
                }
            }
            Assert.IsFalse(Sample(3100, 250, 200, Sloop(3100,250,200,90,true,false), .8)
                .Any(p => p.Kind == AnimalKind.Bottlenose));
        }
    }
}
