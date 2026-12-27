using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using NUnit.Framework;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;

namespace Save.Tests
{
    /// <summary>隔离操艇对照。只向已授权的单人小艇提交桨力，禁止直接设置运动结果。</summary>
    internal sealed class SkiffRig
    {
        internal const string Captain = "captain", ShipId = "mother";
        internal readonly SeaSampler Sea = new SeaSampler();
        internal FishingBoat Mother;
        internal WeatherClock Clock;
        internal SkiffSession Craft;
        internal bool shoreAllowed = true, deckAllowed = true;
        internal bool eastAllowed = true, westAllowed = true;
        internal readonly IslandSite Site;
        internal int blocked, limited;
        internal double sailed, high = double.MinValue, low = double.MaxValue, top, maxRange;
        internal Action<string> Trace;
        internal string phase = "initial";

        internal SkiffRig(IslandSite site, double x = 0, double z = 0, double heading = 90,
            int seed = 68, WeatherModel model = WeatherModel.Coastal, Func<double, double, double?> depth = null)
        {
            Site = site;
            Mother = new FishingBoat(site.BerthX + x, site.BerthZ + z, heading);
            Mother.AssignHelm(HelmSource.None);
            Clock = new WeatherClock(seed, 0, model);
            Craft = new SkiffSession(Captain, ShipId, Mother, Clock, Sea, Access, depth);
        }

        internal bool Access(SkiffGate gate) => gate.Foot.Surface == SkiffSurface.MotherDeck ? deckAllowed :
            shoreAllowed && (gate.Water.X > Site.BerthX ? eastAllowed : westAllowed);

        internal void Launch(SkiffSide side = SkiffSide.Port)
        {
            Need(Craft.Plan(side, out var plan) == SkiffResult.Ready, "plan");
            Need(Craft.Launch(side, plan.Mother.Foot) == SkiffResult.Launched, "launch");
            Need(Craft.Route.Site == Site && Craft.Route.Pier.Water.Distance(Craft.X, Craft.Z) > 1.5, "wrong berth");
            phase = "launch";
            Write();
        }

        internal static double Delta(double target, double now) => (target - now + 540) % 360 - 180;
        internal static double Clip(double n) => Math.Max(-1, Math.Min(1, n));
        internal void Need(bool ready, string label)
        {
            if (!ready) throw new InvalidOperationException(FormattableString.Invariant(
                $"{label} ({phase}) t={Clock.Tick} x={Craft.X:F4} z={Craft.Z:F4} h={Craft.Heading:F3} speed={Craft.Speed:F3} blocked={blocked}"));
        }

        internal void WorldStep()
        {
            var result = Mother.Step(Clock.Next, Sea, IslandChart.CanOccupy);
            Need(result == VesselStepResult.Anchored, "mother must remain anchored");
            Clock.Advance();
        }

        internal SkiffResult Paddle(double drive, double turn, double power = 1)
        {
            WorldStep();
            double x = Craft.X, z = Craft.Z;
            var result = Craft.Step(Captain, drive, turn, power);
            if (result == SkiffResult.Blocked) blocked++;
            if (result == SkiffResult.Limit) limited++;
            double dx = Craft.X - x, dz = Craft.Z - z;
            double distance = Math.Sqrt(dx * dx + dz * dz);
            Need(distance < .055 && Craft.Tick == Clock.Tick, "teleport or clock drift");
            sailed += distance;
            high = Math.Max(high, Craft.Height);
            low = Math.Min(low, Craft.Height);
            top = Math.Max(top, Craft.Speed);
            dx = Craft.X - Mother.X;
            dz = Craft.Z - Mother.Z;
            maxRange = Math.Max(maxRange, Math.Sqrt(dx * dx + dz * dz));
            if (Clock.Tick % 25 == 0) Write();
            return result;
        }

        internal void Write()
        {
            Trace?.Invoke(FormattableString.Invariant(
                $"{Clock.Tick},{phase},{Craft.Mode},{Mother.X:R},{Mother.Z:R},{Craft.X:R},{Craft.Z:R},{Craft.Heading:R},{Craft.Height:R},{Craft.Pitch:R},{Craft.Roll:R},{Craft.Speed:R},{Clock.Current.Kind},{Clock.Current.WindSpeed:R},{Clock.Current.WindBearing:R}"));
        }

        internal void Restore(SkiffFoot? shore = null)
        {
            string first = SaveJson.Stringify(Craft.Capture(shore).ToFields());
            var state = SkiffSnapshot.FromFields(SaveJson.ParseDict(first));
            var original = Mother.ExportSnapshot();
            var vessel = VesselSnapshot.FromFields(SaveJson.ParseDict(SaveJson.Stringify(original.ToFields())));
            var next = FishingBoat.Restore(vessel);
            var time = new WeatherClock(Clock.Seed, Clock.Tick, Clock.Model);
            var resumed = SkiffSession.Restore(state, Captain, ShipId, next, time, Sea, Access);
            Need(SaveJson.Stringify(resumed.Capture(shore).ToFields()) == first, "roundtrip fields");
            Need(Craft.Height == resumed.Height && Craft.Roll == resumed.Roll && Craft.Pitch == resumed.Pitch, "wave restore");
            Clock = time;
            Mother = next;
            Craft = resumed;
        }

        // 朝目标点划行，逐步控制航向与刹桨，最后近距离贴靠时限制艇首摆幅。
        internal void Leg(SkiffPoint target, bool reverse = false, bool final = false)
        {
            long start = Clock.Tick;
            double initial = target.Distance(Craft.X, Craft.Z);
            if (initial < .1) return;
            double heading = Math.Atan2(target.X - Craft.X, target.Z - Craft.Z) * 180 / Math.PI;
            if (reverse) heading += 180;
            int sign = reverse ? -1 : 1;
            double norm = ((heading % 360) + 360) % 360;
            double tolerance = final ? .11 : .19;
            while (target.Distance(Craft.X, Craft.Z) > tolerance || Craft.Speed > (final ? .13 : .2) ||
                Math.Abs(Craft.YawRate) > 9 || final && SkiffWater.Parallel(Craft.Heading, target.Heading) > 10)
            {
                Need(Clock.Tick - start < 3000, "timeout");
                double dx = target.X - Craft.X, dz = target.Z - Craft.Z;
                double d = Math.Sqrt(dx * dx + dz * dz);
                double yaw = Math.Atan2(dx, dz) * 180 / Math.PI + (reverse ? 180 : 0);
                yaw = (yaw + 360) % 360;
                if (final)
                {
                    double limit = d < .5 ? 8 : 13;
                    yaw = norm + Math.Max(-limit, Math.Min(limit, Delta(yaw, norm)));
                }
                else if (d <= tolerance) yaw = Craft.Heading;
                double err = Delta(yaw, Craft.Heading);
                double turn = Clip((err - .24 * Craft.YawRate) / 15);
                double projection = Craft.VelocityEast * Math.Sin(Craft.Heading * Math.PI / 180) +
                    Craft.VelocityNorth * Math.Cos(Craft.Heading * Math.PI / 180);
                double desired = Math.Min(.91, Math.Sqrt(Math.Max(0, .7 * (d - .045))));
                if (Math.Abs(err) > 35 || d <= tolerance) desired = 0;
                double drive = Clip((sign * desired - projection) * 5.8);
                var result = Paddle(drive, turn);
                Need(result == SkiffResult.Advanced || result == SkiffResult.Blocked, "propulsion rejected");
            }
            Write();
        }

        internal void ToPier(bool restore = false)
        {
            phase = "clear";
            Leg(Craft.Route.ClearSide, false, true);
            if (restore) Restore();
            phase = "outer";
            Leg(Craft.Route.Outer);
            phase = "approach";
            Leg(Craft.Route.Approach);
            phase = "pier";
            Leg(Craft.Route.Pier.Water, false, true);
            if (restore) Restore();
        }

        internal void Home(bool restore = false)
        {
            phase = "leave-pier";
            Leg(Craft.Route.Approach, true, true);
            phase = "outer-back";
            Leg(Craft.Route.Outer);
            phase = "clear-back";
            Leg(Craft.Route.ClearSide);
            if (restore) Restore();
            phase = "mother";
            Leg(Craft.Route.Mother.Water, true, true);
        }

        internal void Run(bool restore)
        {
            double mx = Mother.X, mz = Mother.Z;
            Launch();
            ToPier(restore);
            var pier = Craft.Route.Pier;
            var original = Craft.Capture();
            var landed = Craft.Land(Captain);
            Need(landed == SkiffResult.Landed, "land " + landed);
            Need(Craft.X == original.Boat.X && Craft.Z == original.Boat.Z, "land changed position");
            phase = "ashore";
            Write();
            for (int i = 0; i < 75; i++) Need(Paddle(0, 0) == SkiffResult.Tied, "moor");
            if (restore) Restore(pier.Foot);
            Need(Craft.Board(pier.Foot) == SkiffResult.Boarded, "reboard");
            Home(restore);
            var recovered = Craft.Recover(Captain);
            Need(recovered == SkiffResult.Recovered, "recover " + recovered);
            Need(Mother.X == mx && Mother.Z == mz && Mother.IsAnchored &&
                Mother.Helm == HelmSource.None && !Craft.HoldsMother, "mother changed");
            phase = "stowed";
            Write();
        }
    }

    public sealed class SkiffTests
    {
        [Test]
        public void Skiff_ThreePhysicalTripsAndRestore()
        {
            foreach (var site in IslandChart.All)
            {
                var live = new SkiffRig(site);
                var resumed = new SkiffRig(site);
                var first = new List<string>();
                var second = new List<string>();
                live.Trace = first.Add;
                resumed.Trace = second.Add;
                live.Run(false);
                resumed.Run(true);
                CollectionAssert.AreEqual(first, second);
                Assert.AreEqual(0, live.blocked);
                Assert.AreEqual(0, live.limited);
                Assert.Greater(live.sailed, 12);
                Assert.Greater(live.high - live.low, .015);
                Assert.AreEqual(0, live.Mother.CargoMass);
            }
        }

        [Test]
        public void Skiff_OffshoreDepartureAndWestPierRemainLocal()
        {
            foreach (var site in IslandChart.All)
            {
                var offshore = new SkiffRig(site, 2, 8);
                Assert.IsNull(IslandChart.MooredAt(offshore.Mother));
                offshore.Run(true);
                Assert.AreEqual(0, offshore.blocked);
                Assert.Less(offshore.maxRange, SkiffSession.MaxRadius);
                var west = new SkiffRig(site) { eastAllowed = false };
                Assert.AreEqual(SkiffResult.Ready, west.Craft.Plan(SkiffSide.Port, out var course));
                Assert.IsFalse(course.EastPier);
                west.Run(true);
                Assert.AreEqual(0, west.blocked);
            }
        }

        [Test]
        public void Skiff_RequiresAnchoredMotherNearbyCaptainAndFreeRail()
        {
            var rig = new SkiffRig(IslandChart.Town);
            var craft = rig.Craft;
            Assert.AreEqual(SkiffResult.Ready, craft.Plan(SkiffSide.Port, out var course));
            Assert.AreEqual(SkiffResult.NoRoute, craft.Plan(SkiffSide.Starboard, out _));
            Assert.AreEqual(SkiffResult.NotCaptain, craft.Launch(SkiffSide.Port,
                new SkiffFoot("other", SkiffSurface.MotherDeck, 0, .51, .6)));
            Assert.AreEqual(SkiffResult.TooFar, craft.Launch(SkiffSide.Port,
                new SkiffFoot(SkiffRig.Captain, SkiffSurface.MotherDeck, -1.4, .51, -.6)));
            Assert.AreEqual(SkiffResult.TooFar, craft.Launch(SkiffSide.Port, course.Pier.Foot));
            rig.Mother.AssignHelm(HelmSource.Player);
            Assert.AreEqual(SkiffResult.ReleaseHelm, craft.Plan(SkiffSide.Port, out _));
            rig.Mother.Command(HelmSource.Player, VesselCommand.WeighAnchor);
            Assert.AreEqual(SkiffResult.AnchorFirst, craft.Plan(SkiffSide.Port, out _));
            rig.Mother.Command(HelmSource.Player, VesselCommand.DropAnchor);
            rig.Mother.AssignHelm(HelmSource.None);
            rig.shoreAllowed = false;
            Assert.AreEqual(SkiffResult.NoRoute, craft.Plan(SkiffSide.Port, out _));
            rig.shoreAllowed = true;
            Assert.AreEqual(SkiffResult.Launched, craft.Launch(SkiffSide.Port, course.Mother.Foot));
            var duplicate = new SkiffSession(SkiffRig.Captain, SkiffRig.ShipId, rig.Mother, rig.Clock, rig.Sea, rig.Access);
            Assert.AreEqual(SkiffResult.WrongMode, duplicate.Launch(SkiffSide.Port, course.Mother.Foot));
            Assert.AreEqual(SkiffResult.WrongMode, craft.Launch(SkiffSide.Port, course.Mother.Foot));
            Assert.AreEqual(SkiffResult.TooFar, craft.Land(SkiffRig.Captain));
            Assert.AreEqual(SkiffResult.NotCaptain, craft.Recover("other"));
            Assert.AreEqual(SkiffResult.Recovered, craft.Recover(SkiffRig.Captain));
            Assert.IsNull(craft.Capture());
            Assert.AreEqual(SkiffResult.Ready, duplicate.Plan(SkiffSide.Port, out _));
            Assert.AreEqual(SkiffResult.OutOfArea, new SkiffRig(rig.Site, 100, 100).Craft.Plan(SkiffSide.Port, out _));
        }

        [Test]
        public void Skiff_TransferRequiresPhysicalContactOnSamePier()
        {
            var rig = new SkiffRig(IslandChart.Islet);
            rig.Launch();
            rig.ToPier();
            var c = rig.Craft;
            string initial = SaveJson.Stringify(c.Capture().ToFields());
            rig.shoreAllowed = false;
            Assert.AreEqual(SkiffResult.Unsafe, c.Land(SkiffRig.Captain));
            Assert.AreEqual(initial, SaveJson.Stringify(c.Capture().ToFields()));
            rig.shoreAllowed = true;
            Assert.AreEqual(SkiffResult.Landed, c.Land(SkiffRig.Captain));
            Assert.AreEqual(SkiffResult.WrongMode, c.Recover(SkiffRig.Captain));
            Assert.AreEqual(SkiffResult.TooFar, c.Board(new SkiffFoot(SkiffRig.Captain, SkiffSurface.Shore,
                rig.Site.LandingX, rig.Site.LandingY, rig.Site.LandingZ)));
            Assert.AreEqual(SkiffResult.NotCaptain, c.Board(new SkiffFoot("crew", SkiffSurface.Shore,
                c.Route.Pier.Foot.X, c.Route.Pier.Foot.Y, c.Route.Pier.Foot.Z)));
            Assert.Throws<InvalidOperationException>(() => c.Capture());
            Assert.Throws<FormatException>(() => c.Capture(new SkiffFoot(SkiffRig.Captain, SkiffSurface.Shore,
                IslandChart.Village.LandingX, .28, IslandChart.Village.LandingZ)));
            double x = c.X, z = c.Z;
            Assert.AreEqual(SkiffResult.WrongMode, rig.Paddle(1, 1));
            Assert.AreEqual(x, c.X);
            Assert.AreEqual(z, c.Z);
            var foot = c.Route.Pier.Foot;
            Assert.AreEqual(SkiffResult.Boarded, c.Board(foot));
            Assert.AreEqual(SkiffResult.TooFar, c.Recover(SkiffRig.Captain));
            rig.Home();
            rig.deckAllowed = false;
            Assert.AreEqual(SkiffResult.Unsafe, c.Recover(SkiffRig.Captain));
            rig.deckAllowed = true;
            Assert.AreEqual(SkiffResult.Recovered, c.Recover(SkiffRig.Captain));
        }

        [Test]
        public void Skiff_WorldStepAndMotherAuthorityCannotBeBypassed()
        {
            var rig = new SkiffRig(IslandChart.Village);
            rig.Launch();
            var c = rig.Craft;
            Assert.AreEqual(SkiffResult.OutOfSequence, c.Step(SkiffRig.Captain));
            rig.WorldStep();
            Assert.AreEqual(SkiffResult.Invalid, c.Step(SkiffRig.Captain, double.NaN));
            Assert.AreEqual(SkiffResult.Invalid, c.Step(SkiffRig.Captain, 1.1));
            Assert.AreEqual(SkiffResult.Invalid, c.Step(SkiffRig.Captain, 0, 0, -1));
            Assert.AreEqual(SkiffResult.NotCaptain, c.Step("other", 1));
            Assert.AreEqual(SkiffResult.Advanced, c.Step(SkiffRig.Captain, 1));
            Assert.AreEqual(SkiffResult.OutOfSequence, c.Step(SkiffRig.Captain, 1));
            double x = c.X, z = c.Z;
            rig.Mother.AssignHelm(HelmSource.Player);
            rig.Mother.Command(HelmSource.Player, VesselCommand.WeighAnchor);
            rig.Mother.Step(rig.Clock.Next, rig.Sea);
            rig.Clock.Advance();
            Assert.AreEqual(SkiffResult.MotherChanged, c.Step(SkiffRig.Captain, 1));
            Assert.Throws<InvalidOperationException>(() => c.Capture());
            Assert.AreEqual(x, c.X);
            Assert.AreEqual(z, c.Z);
            Assert.IsFalse(rig.Mother.IsAnchored);
            Assert.IsTrue(c.HoldsMother);
        }

        [Test]
        public void Skiff_DistanceBoundaryStopsCrossIslandShortcut()
        {
            var rig = new SkiffRig(IslandChart.Town);
            rig.Launch();
            SkiffResult result = SkiffResult.Ready;
            for (int i = 0; i < 3000 && result != SkiffResult.Limit; i++) result = rig.Paddle(1, 0);
            Assert.AreEqual(SkiffResult.Limit, result);
            Assert.LessOrEqual(rig.maxRange, SkiffSession.MaxRadius);
            Assert.AreEqual(0, rig.Craft.Speed);
            Assert.AreEqual(SkiffResult.TooFar, rig.Craft.Land(SkiffRig.Captain));
            Assert.AreEqual(SkiffResult.Advanced, rig.Paddle(-1, 0));
        }

        [Test]
        public void Skiff_RealHullPierAndShoreCannotBeCrossed()
        {
            foreach (var site in IslandChart.All)
            {
                var rig = new SkiffRig(site);
                rig.Launch();
                var c = rig.Craft;
                for (int i = 0; i < 250 && rig.blocked == 0; i++) rig.Paddle(0, 1);
                Assert.Greater(rig.blocked, 0);
                Assert.IsTrue(SkiffWater.Clear(rig.Mother, site, c.X, c.Z, c.Heading));
                Assert.IsFalse(SkiffWater.Clear(rig.Mother, site, rig.Mother.X, rig.Mother.Z, c.Heading));
                Assert.IsFalse(SkiffWater.Clear(rig.Mother, site, site.BerthX, site.PierNorth, 90));
                var beach = new SkiffRig(site);
                beach.Launch();
                beach.ToPier();
                for (int i = 0; i < 2200 && beach.blocked == 0; i++)
                    beach.Paddle(1, SkiffRig.Clip(SkiffRig.Delta(180, beach.Craft.Heading) / 12));
                Assert.Greater(beach.blocked, 0);
                Assert.Less(beach.Craft.Z, site.PierSouth);
                Assert.IsTrue(SkiffWater.Clear(beach.Mother, site, beach.Craft.X, beach.Craft.Z, beach.Craft.Heading));
                Assert.AreEqual(0, beach.Craft.Speed);
            }
        }

        [Test]
        public void Skiff_WeatherPowerAndUnknownDepthRemainDistinct()
        {
            var full = new SkiffRig(IslandChart.Town);
            var low = new SkiffRig(IslandChart.Town);
            var drift = new SkiffRig(IslandChart.Town);
            full.Launch();
            low.Launch();
            drift.Launch();
            for (int i = 0; i < 200; i++)
            {
                full.Paddle(1, 0);
                low.Paddle(1, 0, .55);
                drift.Paddle(0, 0);
            }
            Assert.Greater(full.sailed, low.sailed);
            Assert.Greater(low.sailed, drift.sailed);
            Assert.Greater(drift.sailed, .005);
            Assert.Greater(drift.high - drift.low, .015);
            Assert.IsFalse(drift.Craft.DepthKnown);
            var unknown = new SkiffRig(IslandChart.Town, depth: (x,z) => null);
            Assert.AreEqual(SkiffResult.NoRoute, unknown.Craft.Plan(SkiffSide.Port, out _));
            var shallow = new SkiffRig(IslandChart.Town, depth: (x,z) => .04);
            Assert.AreEqual(SkiffResult.NoRoute, shallow.Craft.Plan(SkiffSide.Port, out _));
            var deep = new SkiffRig(IslandChart.Town, depth: (x,z) => 2);
            deep.Launch();
            Assert.IsTrue(deep.Craft.DepthKnown);
        }

        [Test]
        public void Skiff_FastTransferAndUnsoundChannelAreRejected()
        {
            var rig = new SkiffRig(IslandChart.Village);
            rig.Launch();
            while (rig.Craft.Speed < .41 && rig.Clock.Tick < 50) rig.Paddle(1, 0);
            Assert.Less(rig.Craft.Route.Mother.Water.Distance(rig.Craft.X, rig.Craft.Z), .32);
            Assert.AreEqual(SkiffResult.TooFast, rig.Craft.Recover(SkiffRig.Captain));
            Assert.AreEqual(SkiffMode.Rowing, rig.Craft.Mode);
            // 水面中心和目标都够深，中间却存在首尾方向的浅水区。
            var hazard = new SkiffRig(IslandChart.Town, depth: (x,z) =>
                Math.Abs(x) > 1.5 && Math.Abs(x) < 2.2 ? .01 : 2);
            Assert.AreEqual(SkiffResult.NoRoute, hazard.Craft.Plan(SkiffSide.Port, out _));
            var fallback = new SkiffRig(IslandChart.Town, depth: (x,z) => x > 7 && x < 10 ? .01 : 2);
            Assert.AreEqual(SkiffResult.Ready, fallback.Craft.Plan(SkiffSide.Port, out var route));
            Assert.IsFalse(route.EastPier);
        }

        [Test]
        public void Skiff_SnapshotRequiresCorrectMotherClockAndRole()
        {
            var rig = new SkiffRig(IslandChart.Islet);
            rig.Launch();
            for (int i = 0; i < 160; i++) rig.Paddle(1, 0);
            var saved = rig.Craft.Capture();
            var copy = saved.ToFields();
            copy["x"] = double.NaN;
            Assert.Throws<FormatException>(() => SkiffSnapshot.FromFields(copy));
            copy = saved.ToFields();
            copy.Remove("motherZ");
            Assert.Throws<FormatException>(() => SkiffSnapshot.FromFields(copy));
            copy = saved.ToFields();
            copy["version"] = 2L;
            Assert.Throws<FormatException>(() => SkiffSnapshot.FromFields(copy));
            Assert.Throws<InvalidOperationException>(() => SkiffSession.Restore(saved, SkiffRig.Captain, SkiffRig.ShipId,
                rig.Mother, rig.Clock, rig.Sea, rig.Access));
            foreach (var key in new[] { "captain", "ship", "site", "tick", "seed", "motherX", "x" })
            {
                var data = saved.ToFields();
                if (key == "captain" || key == "ship") data[key] = "wrong";
                else if (key == "site") data[key] = IslandChart.Village.Id;
                else if (key == "tick" || key == "seed") data[key] = (long)data[key] + 1;
                else data[key] = (double)data[key] + 200;
                var state = SkiffSnapshot.FromFields(data);
                var mother = FishingBoat.Restore(rig.Mother.ExportSnapshot());
                Assert.Throws<FormatException>(() => SkiffSession.Restore(state, SkiffRig.Captain, SkiffRig.ShipId,
                    mother, rig.Clock, rig.Sea, rig.Access));
            }
        }
    }
}
