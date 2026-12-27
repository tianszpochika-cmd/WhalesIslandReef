using System;
using System.Linq;
using NUnit.Framework;
using Whalebone.Systems.Ecology;
using Whalebone.Systems.Navigation;

namespace Ecology.Tests
{
    /// <summary>纯观测测试。只从模拟活动船读取数据，不触发任何经济或资源结算。</summary>
    public sealed class FaunaTests
    {
        private readonly SeaSampler sea = new SeaSampler();

        private static WeatherFrame Frame(long tick, int seed = 68)
            => new WeatherClock(seed, tick, WeatherModel.Coastal).Current;

        private AnimalPose[] At(WeatherFrame frame, double x, double z, FishingBoat boat = null,
            AnimalCue blood = default, AnimalCue danger = default, Func<double, double, double?> depth = null)
        {
            var view = new FaunaView(frame, sea, x, z, boat, blood, danger, depth);
            var buffer = new AnimalPose[FaunaField.Capacity];
            int count = FaunaField.Sample(in view, buffer);
            var result = buffer.Take(count).ToArray();
            Assert.AreEqual(count, result.Select(item => item.Track).Distinct().Count());
            return result;
        }

        private static double Range(AnimalPose item, double x, double z)
            => Math.Sqrt((item.X - x) * (item.X - x) + (item.Z - z) * (item.Z - z));

        [Test]
        public void Fauna_CullingDisabledAndReentryDoNotCreateNewTracksOrQueries()
        {
            int queries = 0;
            double? Bed(double x, double z) { queries++; return 5; }
            var frame = Frame(1000);
            var view = new FaunaView(frame, sea, 265, 421, depthAt: Bed);
            var far = new FaunaView(frame, sea, -5000, 9000, depthAt: Bed);
            var buffer = new AnimalPose[FaunaField.Capacity];
            int n = FaunaField.Sample(view, buffer);
            var original = buffer.Take(n).ToArray();
            Assert.Greater(n, 0);
            Assert.Greater(queries, 0);
            int prior = queries;
            for (int i = 0; i < 1000; ++i)
            {
                Assert.AreEqual(0, FaunaField.Sample(far, buffer));
                Assert.AreEqual(0, FaunaField.Sample(view, buffer, false));
            }
            Assert.AreEqual(prior, queries);
            Assert.AreEqual(n, FaunaField.Sample(view, buffer));
            CollectionAssert.AreEqual(original, buffer.Take(n));
            Assert.AreEqual(2 * prior, queries);
        }

        [Test]
        public void Fauna_FieldRejectsMissingOrUnsynchronisedInputs()
        {
            Assert.Throws<ArgumentException>(() => new FaunaView(default, sea, 0, 0));
            Assert.Throws<ArgumentNullException>(() => new FaunaView(Frame(0), null, 0, 0));
            Assert.Throws<ArgumentException>(() => new FaunaView(Frame(0), sea, 0, double.NaN));
            Assert.Throws<ArgumentException>(() => new AnimalCue(Frame(0), double.PositiveInfinity, 0));
            Assert.Throws<ArgumentException>(() => new FaunaView(Frame(99), sea, 0, 0, new FishingBoat(0, 0, 0)));
            Assert.Throws<ArgumentException>(() => FaunaField.Sample(new FaunaView(Frame(0), sea, 0, 0), new AnimalPose[1]));
            Assert.AreEqual(0, FaunaField.Sample(default, null, false));
        }

        [Test]
        public void Fauna_WhaleCorridorIsPeriodicAndIndependentOfObserver()
        {
            for (int tick = 0; tick < 36000; tick += 100)
            {
                var group = At(Frame(tick), 550, 220).Where(p => p.Kind == AnimalKind.Humpback).ToArray();
                if (group.Length != 3) continue;
                var lead = group[0];
                var next = At(Frame(tick + 10), lead.X, lead.Z).Single(p => p.Track == lead.Track);
                Assert.Greater(Range(next, lead.X, lead.Z), .01);
                Assert.Less(Range(next, lead.X, lead.Z), .5);
                var later = At(Frame(tick + 36000), lead.X, lead.Z).Single(p => p.Track == lead.Track);
                Assert.AreEqual(lead.X, later.X);
                Assert.AreEqual(lead.Z, later.Z);
                Assert.AreEqual(lead.Heading, later.Heading);
                var other = At(Frame(tick), lead.X - 10, lead.Z + 3).Single(p => p.Track == lead.Track);
                Assert.AreEqual(lead, other);
                Assert.AreEqual(11, lead.Length);
                Assert.AreEqual(9, group[2].Length);
                Assert.GreaterOrEqual(Range(group[1], lead.X, lead.Z), 11);
                Assert.IsFalse(At(Frame(tick), lead.X, lead.Z, depth: (x,z) => 3).Any(p => p.Kind == AnimalKind.Humpback));
                return;
            }
            Assert.Fail("三鲸未经过外海走廊");
        }

        [Test]
        public void Fauna_DolphinsEscortMovingBoatAndResumeExactlyFromSavedPose()
        {
            var clock = new WeatherClock(68, 3000, WeatherModel.Coastal);
            var boat = new FishingBoat(220, 190, clock.Current.WindBearing);
            boat.Step(clock.Current, sea);
            Assert.IsFalse(At(clock.Current, boat.X, boat.Z, boat).Any(p => p.Kind == AnimalKind.Bottlenose));
            boat.Command(HelmSource.Player, VesselCommand.WeighAnchor);
            boat.Command(HelmSource.Player, VesselCommand.Sail, 1);
            for (int i = 0; i < 500; i++)
            {
                clock.Advance();
                Assert.AreEqual(VesselStepResult.Advanced, boat.Step(clock.Current, sea));
            }
            Assert.Greater(boat.Speed, .9);
            var prior = boat.ExportSnapshot();
            var frame = clock.Current;
            var view = new FaunaView(frame, sea, boat.X, boat.Z, boat);
            var buffer = new AnimalPose[FaunaField.Capacity];
            int n = FaunaField.Sample(view, buffer);
            var first = buffer.Take(n).ToArray();
            var escorts = first.Where(p => p.Kind == AnimalKind.Bottlenose).ToArray();
            Assert.AreEqual(2, escorts.Length);
            foreach (var pose in escorts)
            {
                Assert.AreEqual(AnimalAction.Escort, pose.Action);
                Assert.Greater(Range(pose, boat.X, boat.Z), 2.7);
                Assert.Less(Range(pose, boat.X, boat.Z), 8);
                Assert.AreEqual(boat.Heading, pose.Heading, 1e-9);
                Assert.That(pose.StrokePhase, Is.InRange(0d, .99999999));
                Assert.AreEqual(sea.Sample(pose.X, pose.Z, frame).Height + pose.SurfaceOffset, pose.Y.Value, 1e-12);
            }
            CollectionAssert.AreEquivalent(prior.ToFields(), boat.ExportSnapshot().ToFields());
            var restored = FishingBoat.Restore(prior);
            var restoredClock = new WeatherClock(clock.Seed, clock.Tick, clock.Model);
            CollectionAssert.AreEqual(first, At(restoredClock.Current, restored.X, restored.Z, restored));
            clock.Advance();
            boat.Step(clock.Current, sea);
            Assert.AreEqual(n, FaunaField.Sample(view, buffer));
            CollectionAssert.AreEqual(first, buffer.Take(n));
            var later = At(clock.Current, boat.X, boat.Z, boat).Single(p => p.Track == escorts[0].Track);
            Assert.AreNotEqual(escorts[0].StrokePhase, later.StrokePhase);
        }

        [Test]
        public void Fauna_StrongWindSuppressesDolphinLeapsAndLocalWavesMoveTheBody()
        {
            var clock = new WeatherClock(68, 33000, WeatherModel.Coastal);
            var boat = new FishingBoat(220, 190, clock.Current.WindBearing);
            boat.Command(HelmSource.Player, VesselCommand.WeighAnchor);
            boat.Command(HelmSource.Player, VesselCommand.Sail, 1);
            for (int i = 0; i < 350; ++i)
            {
                clock.Advance();
                boat.Step(clock.Current, sea);
            }
            Assert.GreaterOrEqual(clock.Current.WindSpeed, 12);
            var group = At(clock.Current, boat.X, boat.Z, boat, depth: (x,z) => 8)
                .Where(p => p.Kind == AnimalKind.Bottlenose).ToArray();
            Assert.AreEqual(2, group.Length);
            Assert.IsTrue(group.All(p => p.Action == AnimalAction.Dive && p.SurfaceOffset < 0 && p.DepthKnown));
            var flat = new FaunaView(clock.Current, new SeaSampler(false), boat.X, boat.Z, boat);
            var buffer = new AnimalPose[FaunaField.Capacity];
            var n = FaunaField.Sample(flat, buffer);
            var reference = buffer.Take(n).Single(p => p.Track == group[0].Track);
            Assert.AreEqual(reference.X, group[0].X);
            Assert.AreEqual(reference.Z, group[0].Z);
            Assert.AreNotEqual(reference.Y, group[0].Y);
            Assert.IsFalse(At(clock.Current, boat.X, boat.Z, boat, depth: (x,z) => .2)
                .Any(p => p.Kind == AnimalKind.Bottlenose));
        }

        [Test]
        public void Fauna_SharkUsesOnlyLocalFreshBloodAndYieldsToDanger()
        {
            double x = IslandChart.Islet.CenterX + 58, z = IslandChart.Islet.CenterZ - 48;
            var cue = new AnimalCue(Frame(100), x + 30, z);
            AnimalPose Shark(long tick, AnimalCue blood = default, AnimalCue danger = default)
                => At(Frame(tick), x, z, blood: blood, danger: danger).Single(p => p.Kind == AnimalKind.ReefShark);

            var normal = Shark(100);
            Assert.AreEqual(AnimalAction.Patrol, normal.Action);
            Assert.AreEqual(Shark(99), Shark(99, cue));
            Assert.AreEqual(normal, Shark(100, new AnimalCue(Frame(100, 1), x + 30, z)));
            Assert.AreEqual(normal, Shark(100, new AnimalCue(Frame(100), x + 50, z)));
            Assert.AreEqual(normal, Shark(100, new AnimalCue(new WeatherClock(68, 100).Current, x + 30, z)));
            var approach = Shark(300, cue);
            Assert.AreEqual(AnimalAction.Approach, approach.Action);
            Assert.Less(Range(approach, x + 30, z), Range(normal, x + 30, z));
            var investigating = Shark(1000, cue);
            Assert.AreEqual(AnimalAction.Investigate, investigating.Action);
            Assert.Less(Range(investigating, x + 30, z), 1);
            var danger = new AnimalCue(Frame(900), x + 30, z);
            var fleeing = Shark(1000, cue, danger);
            Assert.AreEqual(AnimalAction.Flee, fleeing.Action);
            Assert.Greater(Range(fleeing, x + 30, z), Range(investigating, x + 30, z));
            Assert.AreEqual(AnimalAction.Return, Shark(1400, cue).Action);
            Assert.AreEqual(Shark(1600), Shark(1600, cue));
            Assert.AreEqual(approach, Shark(300, cue));
        }

        [Test]
        public void Fauna_ShoreSpeciesReactToHabitatTimeAndDistance()
        {
            var islet = IslandChart.Islet;
            var day = At(Frame(0), islet.CenterX + 10, islet.CenterZ + 9);
            var turtle = day.Single(p => p.Kind == AnimalKind.GreenTurtle);
            Assert.AreEqual(AnimalMedium.Water, turtle.Medium);
            Assert.IsTrue(turtle.Y.HasValue);
            Assert.IsNull(IslandChart.ShoreAt(turtle.X, turtle.Z));
            var nest = At(Frame(42000), islet.CenterX, islet.CenterZ).Single(p => p.Kind == AnimalKind.GreenTurtle);
            Assert.AreEqual(AnimalAction.Nest, nest.Action);
            Assert.AreEqual(islet, IslandChart.ShoreAt(nest.X, nest.Z));
            Assert.IsNull(nest.Y);
            var lizard = day.Single(p => p.Kind == AnimalKind.Iguana);
            var alert = At(Frame(0), lizard.X + 3, lizard.Z).Single(p => p.Kind == lizard.Kind);
            Assert.AreEqual(AnimalAction.Alert, alert.Action);
            var flee = At(Frame(0), lizard.X + .5, lizard.Z).Single(p => p.Kind == lizard.Kind);
            Assert.AreEqual(AnimalAction.Flee, flee.Action);
            Assert.Less(flee.X, lizard.X);
            var village = IslandChart.Village;
            var crab = At(Frame(0), village.CenterX, village.CenterZ).Single(p => p.Kind == AnimalKind.HermitCrab);
            Assert.AreEqual(village, IslandChart.ShoreAt(crab.X, crab.Z));
            var hidden = At(Frame(0), crab.X, crab.Z).Single(p => p.Kind == crab.Kind);
            Assert.AreEqual(AnimalAction.Shelter, hidden.Action);
        }

        [Test]
        public void Fauna_MacawsLeadTowardTheExistingGroveAndMantasLeap()
        {
            bool landward = false, leap = false;
            for (int tick = 0; tick < 1800; tick += 10)
            {
                var birds = At(Frame(tick), ReefPatch.X, ReefPatch.Z).Where(p => p.Kind == AnimalKind.Macaw).ToArray();
                Assert.AreEqual(2, birds.Length);
                if (birds[0].Action == AnimalAction.Landward && Range(birds[0], ReefPatch.X, ReefPatch.Z) > 15)
                {
                    var next = At(Frame(tick + 2), ReefPatch.X, ReefPatch.Z).Single(p => p.Track == birds[0].Track);
                    Assert.Less(Range(next, ReefPatch.X, ReefPatch.Z), Range(birds[0], ReefPatch.X, ReefPatch.Z));
                    landward = true;
                }
                var ray = At(Frame(tick), 595, 290).Single(p => p.Kind == AnimalKind.Manta);
                leap |= ray.Action == AnimalAction.Leap && ray.SurfaceOffset > .2;
                if (landward && leap) break;
            }
            Assert.IsTrue(landward && leap);
            var wet = At(Frame(3000), ReefPatch.X, ReefPatch.Z);
            Assert.IsTrue(wet.Where(p => p.Kind == AnimalKind.Macaw).All(p => p.Action == AnimalAction.Perch));
        }

        [Test]
        public void Fauna_DepthVisibilityAndLongTicksRemainBounded()
        {
            var site = IslandChart.Islet;
            var dry = At(Frame(0), site.CenterX, site.CenterZ, depth: (x,z) => double.NaN);
            Assert.IsFalse(dry.Any(p => p.Medium == AnimalMedium.Water));
            var open = At(Frame(0), site.CenterX, site.CenterZ);
            Assert.IsTrue(open.Any(p => p.Medium == AnimalMedium.Water && !p.DepthKnown));
            var fog = At(Frame(24000), site.CenterX, site.CenterZ);
            Assert.IsTrue(fog.All(p => Range(p, site.CenterX, site.CenterZ) <= 67.5));
            var late = At(Frame(long.MaxValue, int.MinValue), site.CenterX, site.CenterZ);
            Assert.IsNotEmpty(late);
            CollectionAssert.AreEqual(late, At(Frame(long.MaxValue, int.MinValue), site.CenterX, site.CenterZ));
            Assert.IsTrue(late.All(p => p.Heading >= 0 && p.Heading < 360 && p.Length > 0));
        }
    }
}
