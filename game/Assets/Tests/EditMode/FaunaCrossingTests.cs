using System;
using System.Linq;
using NUnit.Framework;
using Whalebone.Systems.Ecology;
using Whalebone.Systems.Navigation;

namespace Ecology.Tests
{
    /// <summary>只读小渔船快照，覆盖航行、锚泊、低速与已知浅滩。</summary>
    public sealed class FaunaCrossingTests
    {
        private readonly SeaSampler sea = new SeaSampler();
        private const int CloseTick = 106054;
        private static WeatherFrame Frame(int tick) => new WeatherClock(68, tick, WeatherModel.Coastal).Current;

        private static FishingBoat Boat(int tick, double x, double z, bool anchored = true, bool heel = false)
        {
            var boat = new FishingBoat(x, z, 235.345);
            Assert.IsTrue(boat.SetCargoMass(heel ? 1255 : 36));
            var fields = boat.ExportSnapshot().ToFields();
            fields["lastTick"] = (long)tick;
            fields["anchored"] = anchored;
            if (!anchored)
            {
                fields["east"] = .831 * Math.Sin(235.345 * Math.PI / 180);
                fields["north"] = .831 * Math.Cos(235.345 * Math.PI / 180);
            }
            if (heel)
            {
                fields["height"] = -.42;
                fields["pitch"] = 17d;
                fields["roll"] = -24d;
            }
            return FishingBoat.Restore(VesselSnapshot.FromFields(fields));
        }

        private AnimalPose[] Sample(int tick, double x, double z, FishingBoat boat = null, double? depth = null)
        {
            var result = new AnimalPose[FaunaField.Capacity];
            var source = new FaunaView(Frame(tick), sea, x, z, boat, depthAt: (u, v) => depth);
            return result.Take(FaunaField.Sample(in source, result)).ToArray();
        }

        [TestCase(106025, 281.746585, 168.83920)]
        [TestCase(CloseTick, 281.350208, 168.5651956)]
        public void Crossing_RecordedApproachKeepsWhaleBelowKeelWithoutMovingItsTrack(int tick, double x, double z)
        {
            var before = Sample(tick, x, z).Single(p => p.Track == 0);
            if (tick == 106025)
            {
                // 返港记录第 106054 步的渲染位置与此物理步一致，另测实际 106054 步。
                Assert.AreEqual(280.5271, before.X, .0002);
                Assert.AreEqual(166.8601, before.Z, .0002);
                Assert.AreEqual(-.2463, before.Y.Value, .001);
            }
            var boat = Boat(tick, x, z, false);
            var snapshot = boat.ExportSnapshot().ToFields();
            var after = Sample(tick, x, z, boat).Single(p => p.Track == 0);
            var other = Sample(tick, x + 10, z - 20, boat).Single(p => p.Track == 0);
            Assert.AreEqual(after, other);
            Assert.AreEqual(before.X, after.X);
            Assert.AreEqual(before.Z, after.Z);
            Assert.AreEqual(before.Heading, after.Heading);
            Assert.AreEqual(before.StrokePhase, after.StrokePhase);
            Assert.AreEqual(AnimalAction.Dive, after.Action);
            Assert.AreEqual(0, after.Pitch, 1e-10);
            Assert.LessOrEqual(after.Y.Value + 1.575671, boat.Height - boat.Draft - .60);
            Assert.IsFalse(after.DepthKnown);
            Assert.AreEqual(sea.Sample(after.X, after.Z, Frame(tick)).Height, after.Y.Value - after.SurfaceOffset, 1e-12);
            CollectionAssert.AreEquivalent(snapshot, boat.ExportSnapshot().ToFields());
        }

        [TestCase(AnimalKind.Humpback, CloseTick, 280, 166, 1.576, 1.64, 5.2)]
        [TestCase(AnimalKind.ReefShark, 300, 313, 394, .466, .288, 1.4)]
        [TestCase(AnimalKind.Manta, 500, 593, 288, .60, .60, 1.4)]
        [TestCase(AnimalKind.GreenTurtle, 100, 278, 442, .32, .32, .6)]
        public void Crossing_AnchoredHullAndKnownBottomMustBothFit(AnimalKind kind, int tick,
            double x, double z, double top, double bottom, double thin)
        {
            var swimmer = Sample(tick, x, z).First(p => p.Kind == kind);
            Assert.AreEqual(AnimalMedium.Water, swimmer.Medium);
            var boat = Boat(tick, swimmer.X, swimmer.Z, heel: true);
            var safe = Sample(tick, x, z, boat, 12).Single(p => p.Track == swimmer.Track);
            Assert.IsTrue(boat.IsAnchored && safe.DepthKnown);
            double keel = boat.Height - boat.Draft - 2.34 * Math.Sin(17 * Math.PI / 180) - 1.13 * Math.Sin(24 * Math.PI / 180);
            Assert.LessOrEqual(safe.Y.Value + top, keel - .60 + 1e-9);
            Assert.AreEqual(0, safe.Pitch, 1e-10);
            Assert.GreaterOrEqual(safe.Y.Value - bottom, SeaSampler.MeanLevel - 12 + .12 - 1e-9);
            Assert.IsTrue(Sample(tick, x, z, depth: thin).Any(p => p.Track == swimmer.Track));
            Assert.IsFalse(Sample(tick, x, z, boat, thin).Any(p => p.Track == swimmer.Track));
            Assert.IsFalse(Sample(tick, x, z, boat, double.NaN).Any(p => p.Track == swimmer.Track));
        }

        [Test]
        public void Crossing_TransitionIsContinuousAndFarBoatKeepsOriginalPose()
        {
            var frame = Frame(CloseTick);
            var free = Sample(CloseTick, 280, 166).Single(p => p.Track == 0);
            double previous = free.SurfaceOffset;
            for (int step = 400; step >= 0; --step)
            {
                double offset = step * .1;
                var boat = Boat(CloseTick, free.X + offset, free.Z);
                var pose = Sample(CloseTick, free.X, free.Z, boat).Single(p => p.Track == 0);
                if (offset >= 28) Assert.AreEqual(free, pose);
                Assert.LessOrEqual(pose.SurfaceOffset, previous + 1e-10);
                Assert.Less(Math.Abs(previous - pose.SurfaceOffset), .04);
                if (offset <= 9.4)
                {
                    Assert.LessOrEqual(pose.Y.Value + 1.59, boat.Height - boat.Draft - .60 + 1e-9);
                    Assert.AreEqual(0, pose.Pitch, 1e-10);
                }
                previous = pose.SurfaceOffset;
            }
            Assert.AreEqual(free, Sample((int)frame.Tick, free.X, free.Z).Single(p => p.Track == 0));
        }

        [Test]
        public void Crossing_SurfaceAndKnownBottomLeaveRoomForTheWhale()
        {
            var free = Sample(CloseTick, 281, 167).Single(p => p.Track == 0);
            var boat = Boat(CloseTick, free.X, free.Z);
            var pose = Sample(CloseTick, 281, 167, boat, 5.15).Single(p => p.Track == 0);
            Assert.LessOrEqual(pose.Y.Value + 1.59, boat.Height - boat.Draft - .60);
            Assert.GreaterOrEqual(pose.Y.Value - 1.65, SeaSampler.MeanLevel - 5.15 + .12);
            Assert.IsTrue(pose.DepthKnown);
        }
    }
}
