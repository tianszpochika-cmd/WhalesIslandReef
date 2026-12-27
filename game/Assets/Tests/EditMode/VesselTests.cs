using System;
using NUnit.Framework;
using Whalebone.Systems.Navigation;

namespace Navigation.Tests
{
    public class VesselTests
    {
        private static WeatherFrame Wind(int tick, double toward, double speed = 6)
            => new WeatherFrame(0, tick, WeatherKind.Clear, toward, speed, 0, 12000, 0);

        private static FishingBoat Sailing()
        {
            var boat = new FishingBoat(20, 20, 90);
            boat.Command(HelmSource.Player, VesselCommand.WeighAnchor);
            boat.Command(HelmSource.Player, VesselCommand.Sail, 1);
            return boat;
        }

        [Test]
        public void Vessel_FlatCalmAndAnchorStayStill()
        {
            var sea = new SeaSampler(false);
            var boat = Sailing();
            boat.Command(HelmSource.Player, VesselCommand.Sail);
            for (int i = 0; i < 3000; ++i)
                Assert.AreEqual(VesselStepResult.Advanced, boat.Step(Wind(i, 0, 0), sea));
            Assert.AreEqual(20, boat.X, 1e-9);
            Assert.AreEqual(20, boat.Z, 1e-9);
            Assert.AreEqual(90, boat.Heading, 1e-9);
            Assert.AreEqual(-.02, boat.Height, 1e-9);
            boat.Command(HelmSource.Player, VesselCommand.DropAnchor);
            boat.Command(HelmSource.Player, VesselCommand.Sail, 1);
            sea = new SeaSampler();
            for (int i = 3000; i < 4000; ++i)
                Assert.AreEqual(VesselStepResult.Anchored, boat.Step(Wind(i, 60, 14), sea, currentEast: .8));
            Assert.AreEqual(20, boat.X, 1e-9);
            Assert.AreEqual(20, boat.Z, 1e-9);
            Assert.AreEqual(0, boat.Speed);
            Assert.Greater(Math.Abs(boat.Pitch), .0001);
        }

        [Test]
        public void Vessel_DownwindBeatsHeadwindAndCoastsToRest()
        {
            var sea = new SeaSampler(false);
            var boat = Sailing();
            var upwind = Sailing();
            for (int i = 0; i < 3000; ++i)
            {
                boat.Step(Wind(i, 90), sea);
                upwind.Step(Wind(i, 270), sea);
            }
            Assert.Greater(boat.X, 80);
            Assert.Less(upwind.X, 20.01);
            Assert.Less(upwind.Speed, .01);
            Assert.AreEqual(VesselCommandResult.TooFast, boat.Command(HelmSource.Player, VesselCommand.DropAnchor));
            double start = boat.X;
            boat.Command(HelmSource.Player, VesselCommand.Sail, 0);
            for (int i = 3000; i < 9000 && boat.Speed > .1; ++i)
            {
                double before = boat.Speed;
                boat.Step(Wind(i, 90), sea);
                Assert.Less(boat.Speed, before);
            }
            Assert.LessOrEqual(boat.Speed, .1);
            Assert.Greater(boat.X - start, 1);
            Assert.Less(boat.X - start, 80);
            Assert.AreEqual(VesselCommandResult.Applied, boat.Command(HelmSource.Player, VesselCommand.DropAnchor));
        }

        [Test]
        public void Vessel_BeamReachRespondsToTrimAndReefing()
        {
            var sea = new SeaSampler(false);
            var boat = Sailing();
            var spill = Sailing();
            spill.Command(HelmSource.Player, VesselCommand.Trim, 90);
            for (int i = 0; i < 1500; ++i)
            {
                boat.Step(Wind(i, 0), sea);
                spill.Step(Wind(i, 0), sea);
            }
            Assert.Greater(boat.X, spill.X + 10);
            Assert.Greater(boat.Z, 20);
            Assert.Less(boat.Roll, 0);
            double full = boat.Speed;
            boat.Command(HelmSource.Player, VesselCommand.Sail, .5);
            for (int i = 1500; i < 3000; ++i)
                boat.Step(Wind(i, 0), sea);
            Assert.Less(boat.Speed, full);
            Assert.Greater(boat.TrimDegrees, 0);
            Assert.Less(boat.TrimDegrees, 90);
        }

        [Test]
        public void Vessel_RudderTurnsWithWayAndNoSpinAtRest()
        {
            var sea = new SeaSampler(false);
            var boat = Sailing();
            boat.Command(HelmSource.Player, VesselCommand.Rudder, 1);
            for (int i = 0; i < 100; ++i)
                boat.Step(Wind(i, 90, 0), sea);
            Assert.AreEqual(90, boat.Heading);
            for (int i = 100; i < 300; ++i)
                boat.Step(Wind(i, 90), sea);
            Assert.Greater(boat.Heading, 100);
            Assert.LessOrEqual(boat.YawRate, 34);
            Assert.Less(boat.Z, 20);
        }

        [Test]
        public void Vessel_CargoAndShoalsRespectDraft()
        {
            var sea = new SeaSampler(false);
            var boat = new FishingBoat(0, 3.45, 90);
            Assert.IsTrue(boat.SetCargoMass(400));
            Assert.IsFalse(boat.SetCargoMass(-1));
            Assert.IsFalse(boat.SetCargoMass(double.NaN));
            Assert.IsFalse(boat.SetCargoMass(5000));
            Assert.AreEqual(400, boat.CargoMass);
            Assert.AreEqual(.265 + 400 / 5022.5, boat.Draft, 1e-10);
            for (int i = 0; i < 200; ++i)
                boat.Step(Wind(i, 90), sea);
            Assert.AreEqual(.265 - boat.Draft - .02, boat.Height, 1e-6);
            Assert.IsFalse(boat.DepthKnown);
            boat.Command(HelmSource.Player, VesselCommand.WeighAnchor);
            Assert.AreEqual(VesselStepResult.Grounded,
                boat.Step(Wind(200, 90), sea, depthAt: (x, z) => x > 1 ? .3 : 2));
            Assert.IsTrue(boat.DepthKnown);
            Assert.IsTrue(boat.IsGrounded);
            Assert.AreEqual(0, boat.Speed);
            Assert.AreEqual(VesselStepResult.Advanced,
                boat.Step(Wind(201, 90), sea, depthAt: (x, z) => .3, tide: .1));
            Assert.IsFalse(boat.IsGrounded);
        }

        [Test]
        public void Vessel_DockBoundaryStopsBeforeMoving()
        {
            var sea = new SeaSampler(false);
            var boat = Sailing();
            for (int i = 0; i < 500; ++i)
                boat.Step(Wind(i, 90), sea);
            double before = boat.X;
            boat.Command(HelmSource.Player, VesselCommand.Rudder, 1);
            Assert.AreEqual(VesselStepResult.Blocked,
                boat.Step(Wind(500, 90), sea, (x, z, heading) => x <= before));
            Assert.AreEqual(before, boat.X);
            Assert.AreEqual(90, boat.Heading);
            Assert.AreEqual(0, boat.Speed);
            Assert.AreEqual(0, boat.YawRate);
            Assert.AreEqual(VesselStepResult.Grounded, boat.Step(Wind(501, 90), sea,
                depthAt: (x, z) => x > before + 1.35 + 1e-7 ? .1 : 3));
            Assert.AreEqual(before, boat.X);
        }

        [Test]
        public void Vessel_CommandsCheckOwnerAndArguments()
        {
            var boat = new FishingBoat(0, 0, 0);
            var player = HelmSource.Player;
            Assert.AreEqual(VesselCommandResult.AlreadySet, boat.Command(player, VesselCommand.DropAnchor));
            Assert.AreEqual(VesselCommandResult.InvalidArgument, boat.Command(player, VesselCommand.Sail, 1.1));
            Assert.AreEqual(VesselCommandResult.InvalidArgument, boat.Command(player, VesselCommand.Rudder, double.NaN));
            Assert.AreEqual(VesselCommandResult.InvalidArgument, boat.Command(player, VesselCommand.Trim, -1));
            Assert.AreEqual(VesselCommandResult.InvalidArgument, boat.Command(player, VesselCommand.WeighAnchor, .01));
            Assert.AreEqual(VesselCommandResult.Applied, boat.Command(player, VesselCommand.Rudder, -1));
            boat.AssignHelm(HelmSource.Crew);
            Assert.AreEqual(0, boat.Rudder);
            Assert.AreEqual(VesselCommandResult.Unauthorized, boat.Command(player, VesselCommand.Sail, .5));
            Assert.AreEqual(VesselCommandResult.Applied, boat.Command(HelmSource.Crew, VesselCommand.Sail, .5));
            Assert.AreEqual(VesselCommandResult.AlreadySet, boat.Command(HelmSource.Crew, VesselCommand.Sail, .5));
            boat.AssignHelm(HelmSource.None);
            Assert.AreEqual(VesselCommandResult.Unauthorized, boat.Command(HelmSource.None, VesselCommand.Rudder, .2));
        }

        [Test]
        public void Vessel_OarsAllowLowSpeedReverseAndPivot()
        {
            var sea = new SeaSampler(false);
            var boat = new FishingBoat(0, 3.45, 90);
            const HelmSource player = HelmSource.Player;
            Assert.AreEqual(VesselCommandResult.Anchored, boat.Row(player, 1, 0));
            boat.Command(player, VesselCommand.WeighAnchor);
            Assert.AreEqual(VesselCommandResult.Unauthorized, boat.Row(HelmSource.Crew, 1, 0));
            Assert.AreEqual(VesselCommandResult.InvalidArgument, boat.Row(player, 0, double.NaN));
            Assert.AreEqual(VesselCommandResult.InvalidArgument, boat.Row(player, -2, 0));
            for (int i = 0; i < 100; ++i)
            {
                Assert.AreEqual(VesselCommandResult.Applied, boat.Row(player, 0, 1));
                boat.Step(Wind(i, 270), sea);
            }
            Assert.Greater(boat.Heading, 100);
            Assert.Less(boat.Heading, 120);
            Assert.AreEqual(0, boat.Speed);
            for (int i = 100; i < 2000; ++i)
            {
                boat.Row(player, -1, 0);
                boat.Step(Wind(i, 270), sea);
                Assert.Less(boat.Speed, 1.2);
            }
            Assert.Less(boat.X, -10);
            double before = boat.Speed;
            boat.Step(Wind(2000, 270), sea);
            Assert.Less(boat.Speed, before);
        }

        [Test]
        public void Vessel_OarsCannotStackOrBypassShore()
        {
            var sea = new SeaSampler(false);
            var boat = Sailing();
            const HelmSource player = HelmSource.Player;
            Assert.AreEqual(VesselCommandResult.LowerSailFirst, boat.Row(player, 1, 1));
            for (int i = 0; i < 1000; ++i) boat.Step(Wind(i, 90), sea);
            boat.Command(player, VesselCommand.Sail, 0);
            Assert.AreEqual(VesselCommandResult.TooFast, boat.Row(player, 1, 0));
            double wall = boat.X;
            Assert.AreEqual(VesselStepResult.Blocked,
                boat.Step(Wind(1000, 90), sea, (x, z, h) => x <= wall));
            boat.Row(player, 1, 0);
            Assert.AreEqual(VesselStepResult.Blocked,
                boat.Step(Wind(1001, 90), sea, (x, z, h) => x <= wall));
            Assert.AreEqual(wall, boat.X);
            Assert.AreEqual(0, boat.Speed);
            boat.Row(player, -1, 0);
            boat.Row(player, -1, 0);
            boat.Step(Wind(1002, 90), sea, (x, z, h) => x <= wall);
            Assert.AreEqual(-140.0 / (650 * 50 + 22), boat.VelocityEast, 1e-9);
            Assert.Less(boat.X, wall);
        }

        [Test]
        public void Vessel_ReplayAndBadInputsStayBounded()
        {
            var boat = Sailing();
            var repeat = Sailing();
            var sea = new SeaSampler();
            var clock = new WeatherClock(1675);
            for (int i = 0; i < 9000; ++i)
            {
                if (i % 600 == 0)
                {
                    boat.Command(HelmSource.Player, VesselCommand.Rudder, Math.Sin(i));
                    repeat.Command(HelmSource.Player, VesselCommand.Rudder, Math.Sin(i));
                }
                boat.Step(clock.Current, sea);
                repeat.Step(clock.Current, sea);
                Assert.Less(boat.Speed, 10);
                Assert.LessOrEqual(Math.Abs(boat.Roll), 30);
                Assert.LessOrEqual(Math.Abs(boat.Pitch), 30);
                Assert.Less(Math.Abs(boat.Height), .15);
                clock.Advance();
            }
            Assert.AreEqual(repeat.X, boat.X);
            Assert.AreEqual(repeat.Z, boat.Z);
            Assert.AreEqual(repeat.Heading, boat.Heading);
            Assert.AreEqual(VesselStepResult.InvalidEnvironment, boat.Step(clock.Current, sea, tide: double.NaN));
            Assert.AreEqual(VesselStepResult.InvalidEnvironment, boat.Step(clock.Current, sea, depthAt: (x, z) => -1));
            Assert.AreEqual(8999, boat.LastTick);
            Assert.AreEqual(VesselStepResult.Advanced, boat.Step(clock.Current, sea));
            Assert.AreEqual(VesselStepResult.OutOfSequence, boat.Step(clock.Current, sea));
            clock.Advance(2);
            Assert.AreEqual(VesselStepResult.OutOfSequence, boat.Step(clock.Current, sea));
        }


        [Test]
        public void Vessel_SnapshotRestoresMidTurnExactly()
        {
            var boat = Sailing();
            boat.AssignHelm(HelmSource.Crew);
            boat.SetCargoMass(99.7);
            boat.Command(HelmSource.Crew, VesselCommand.Rudder, -.72);
            boat.Command(HelmSource.Crew, VesselCommand.Trim, 38);
            var sea = new SeaSampler();
            // 迎流起步，保证舵面来流从艏到艉。顺流尚未超过流速时偏航符号相反。
            for (int i = 0; i < 137; ++i)
                boat.Step(Wind(i, 90), sea, currentEast: -.3);
            var snapshot = boat.ExportSnapshot();
            Assert.AreEqual(136, snapshot.LastTick);
            Assert.Greater(boat.Speed, 0);
            Assert.Less(boat.YawRate, 0);
            var data = snapshot.ToFields();
            var saved = VesselSnapshot.FromFields(data);
            data["x"] = -33L;
            Assert.AreEqual(boat.X, saved.X);
            Assert.AreEqual(boat.X, snapshot.X);
            var restored = FishingBoat.Restore(saved);
            Assert.AreEqual(VesselStepResult.OutOfSequence, restored.Step(Wind(136, 90), sea));
            for (int i = 137; i < 3000; ++i)
            {
                var weather = Wind(i, 90);
                boat.Step(weather, sea, currentEast: -.3);
                restored.Step(weather, sea, currentEast: -.3);
            }
            CollectionAssert.AreEquivalent(boat.ExportSnapshot().ToFields(), restored.ExportSnapshot().ToFields());
        }

        [Test]
        public void Vessel_SnapshotRejectsInvalidFields()
        {
            var boat = new FishingBoat(0, 3.45, 90);
            var snapshot = boat.ExportSnapshot();
            foreach (var key in snapshot.ToFields().Keys)
            {
                var fields = snapshot.ToFields();
                fields.Remove(key);
                Assert.Throws<FormatException>(() => VesselSnapshot.FromFields(fields));
            }
            foreach (var bad in new (string key, object value)[]
            {
                ("version", 2L), ("lastTick", -2L), ("x", double.NaN), ("heading", 360L), ("east", 1L),
                ("height", double.PositiveInfinity), ("helm", 3L), ("sail", "1"), ("trim", -1L),
                ("autoTrim", 1L), ("cargo", -1L), ("roll", 34L), ("unknown", 1L)
            })
            {
                var fields = snapshot.ToFields();
                fields[bad.key] = bad.value;
                Assert.Throws<FormatException>(() => VesselSnapshot.FromFields(fields));
            }
            var integerCoordinates = snapshot.ToFields();
            integerCoordinates["x"] = 3L;
            var copy = FishingBoat.Restore(VesselSnapshot.FromFields(integerCoordinates));
            Assert.AreEqual(3, copy.X);
            Assert.AreEqual(0, boat.X);
            Assert.IsTrue(copy.IsAnchored);
        }
    }
}
