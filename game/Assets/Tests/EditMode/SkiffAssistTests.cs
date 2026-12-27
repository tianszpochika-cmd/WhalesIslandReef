using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Whalebone.Systems.Navigation;

namespace Save.Tests
{
    /// <summary>只使用原船舶控制入口。测试驱动与实际辅助器分别编译，结果须由真实物理步产生。</summary>
    internal sealed class AssistRig
    {
        internal readonly SkiffRig rig;
        internal SkiffAssist assist;
        internal double travelled, maxStep, targetError, targetSpeed;
        internal int ticks, resumes, blocks;
        internal Action<string> Trace { get; set; }
        internal SkiffSession Boat => rig.Craft;
        internal AssistRig(SkiffRig sample)
        {
            rig = sample;
            assist = new SkiffAssist(Boat);
        }

        internal void Begin(bool toPier)
        {
            rig.Need(assist.Begin(toPier), "begin " + assist.Status);
        }

        internal void Restart()
        {
            bool toPier = assist.ToPier;
            rig.Restore();
            assist = new SkiffAssist(Boat);
            rig.Need(!assist.Active && assist.Status == SkiffAssistStatus.Idle, "unrequested resume");
            resumes++;
            Begin(toPier);
        }

        internal bool Advance(double power, bool report = true)
        {
            double x = Boat.X, z = Boat.Z, heading = Boat.Heading;
            long tick = Boat.Tick;
            rig.WorldStep();
            bool input = assist.Row(out var drive, out var turn);
            rig.Need(Boat.X == x && Boat.Z == z && Boat.Heading == heading && Boat.Tick == tick,
                "assist mutated the skiff");
            rig.Need(Math.Abs(drive) <= 1 && Math.Abs(turn) <= 1, "invalid input");
            rig.Need(input || drive == 0 && turn == 0, "control retained after stop");
            rig.Need(assist.Row(out double d2, out double t2) == input && drive == d2 && turn == t2, "same step changed");
            var result = Boat.Step(SkiffRig.Captain, drive, turn, power);
            if (report) assist.Report(result);
            if (result != SkiffResult.Advanced) blocks++;
            double dx = Boat.X - x, dz = Boat.Z - z;
            double moved = Math.Sqrt(dx * dx + dz * dz);
            travelled += moved;
            maxStep = Math.Max(maxStep, moved);
            ticks++;
            if (ticks % 25 == 0 || !assist.Active)
                Trace?.Invoke(FormattableString.Invariant(
                    $"{Boat.Tick},{assist.ToPier},{assist.Status},{Boat.X:R},{Boat.Z:R},{Boat.Heading:R},{Boat.Speed:R},{drive:R},{turn:R},{power:R},{result}"));
            return assist.Active;
        }

        internal void Travel(bool toPier, double power = 1, int restartAt = 0)
        {
            Begin(toPier);
            Finish(power, restartAt);
        }

        internal void Finish(double power, int restartAt = 0)
        {
            int elapsed = 0;
            while (assist.Active && elapsed < 9200)
            {
                if (restartAt > 0 && elapsed == restartAt) Restart();
                Advance(power);
                elapsed++;
            }
            var destination = assist.ToPier ? Boat.Route.Pier.Water : Boat.Route.Mother.Water;
            targetError = destination.Distance(Boat.X, Boat.Z);
            targetSpeed = Boat.Speed;
            rig.Need(assist.Status == SkiffAssistStatus.Arrived,
                $"not arrived {assist.Status} toPier={assist.ToPier} power={power} gap={targetError} elapsed={elapsed}");
            rig.Need(Boat.Mode == SkiffMode.Rowing && !assist.Active && targetSpeed <= SkiffSession.MaxTransferSpeed &&
                targetError < .32 && maxStep < .055 && blocks == 0, "false transfer");
        }

        internal void Return(double power, int restoreAt = 0)
        {
            rig.Launch();
            Travel(true, power, restoreAt);
            rig.Need(Boat.Land(SkiffRig.Captain) == SkiffResult.Landed, "player landing");
            var feet = Boat.Route.Pier.Foot;
            for (int i = 0; i < 65; i++) rig.Need(rig.Paddle(0,0) == SkiffResult.Tied, "landed");
            rig.Need(!assist.Begin(false) && assist.Status == SkiffAssistStatus.NotAboard, "transport without player");
            rig.Need(Boat.Board(feet) == SkiffResult.Boarded, "reboard");
            Travel(false, power, restoreAt);
            rig.Need(Boat.Recover(SkiffRig.Captain) == SkiffResult.Recovered, "player recovery");
            rig.Need(!Boat.HoldsMother && rig.Mother.IsAnchored && rig.Mother.Helm == HelmSource.None, "mother changed");
        }
    }

    public sealed class SkiffAssistTests
    {
        [Test]
        public void Assist_RoundsEveryIslandThroughExplicitTransfers()
        {
            foreach (var site in IslandChart.All)
            {
                new AssistRig(new SkiffRig(site)).Return(1);
                new AssistRig(new SkiffRig(site) { eastAllowed = false }).Return(1);
                new AssistRig(new SkiffRig(site, 2, 8)).Return(1);
            }
        }

        [Test]
        public void Assist_LowerPowerAndColdRestartUseTheSameLegalInput()
        {
            foreach (var site in IslandChart.All)
            foreach (double power in new[] { 1.0, .85, .70, .55 })
            {
                var rig = new AssistRig(new SkiffRig(site));
                rig.Return(power, 166);
                Assert.AreEqual(2, rig.resumes);
            }
        }

        [Test]
        public void Assist_ReverseCourseBeforeArrivalWithoutMovingTheBoat()
        {
            var rig = new AssistRig(new SkiffRig(IslandChart.Town));
            rig.rig.Launch();
            rig.Begin(true);
            for (int i = 0; i < 120; i++) rig.Advance(1);
            double x = rig.Boat.X, z = rig.Boat.Z;
            rig.assist.Cancel();
            Assert.AreEqual(SkiffAssistStatus.Cancelled, rig.assist.Status);
            Assert.IsFalse(rig.assist.Row(out var d, out var t));
            Assert.AreEqual(0, d);
            Assert.AreEqual(0, t);
            rig.Begin(false);
            Assert.AreEqual(x, rig.Boat.X);
            Assert.AreEqual(z, rig.Boat.Z);
            rig.Finish(1);
            Assert.AreEqual(SkiffMode.Rowing, rig.Boat.Mode);
        }

        [Test]
        public void Assist_NoGateOrOffsetNeverCreatesAShortcut()
        {
            var rig = new AssistRig(new SkiffRig(IslandChart.Islet));
            Assert.IsFalse(rig.assist.Begin(true));
            Assert.AreEqual(SkiffAssistStatus.NotAboard, rig.assist.Status);
            rig.rig.Launch();
            rig.rig.shoreAllowed = false;
            Assert.IsFalse(rig.assist.Begin(true));
            Assert.AreEqual(SkiffAssistStatus.Blocked, rig.assist.Status);
            rig.rig.shoreAllowed = true;
            for (int i = 0; i < 520; i++) rig.rig.Paddle(1, 0);
            Assert.IsFalse(rig.assist.Begin(true));
            Assert.AreEqual(SkiffAssistStatus.OffRoute, rig.assist.Status);
            Assert.IsFalse(rig.assist.Row(out var drive, out var turn));
            Assert.AreEqual(0, drive);
            Assert.AreEqual(0, turn);
        }

        [Test]
        public void Assist_RejectsShallowWaterAndStopsWhenStuck()
        {
            bool open = true;
            var rig = new AssistRig(new SkiffRig(IslandChart.Village, depth: (x,z) => open ? 2 : .01));
            rig.rig.Launch();
            rig.Begin(true);
            open = false;
            rig.Advance(1);
            Assert.AreEqual(SkiffAssistStatus.Blocked, rig.assist.Status);
            Assert.IsFalse(rig.assist.Begin(true));
            open = true;
            rig.Begin(true);
            open = false;
            for (int i = 0; i < 10 && rig.assist.Active; i++) rig.Advance(1, false);
            Assert.AreEqual(SkiffAssistStatus.Blocked, rig.assist.Status);
        }

        [Test]
        public void Assist_GaleCrosswindKeepsWestPierClearWithLowPower()
        {
            foreach (var site in IslandChart.All)
            {
                var sample = new SkiffRig(site) { eastAllowed = false };
                sample.Clock = new WeatherClock(68, 30000, WeatherModel.Coastal);
                Assert.AreEqual(WeatherKind.Gale, sample.Clock.Current.Kind);
                sample.Mother.Step(sample.Clock.Current, sample.Sea, IslandChart.CanOccupy);
                sample.Craft = new SkiffSession(SkiffRig.Captain, SkiffRig.ShipId, sample.Mother,
                    sample.Clock, sample.Sea, sample.Access);
                var rig = new AssistRig(sample);
                rig.Return(.55, 550);
                Assert.AreEqual(0, rig.blocks);
                Assert.AreEqual(2, rig.resumes);
            }
        }

        [Test]
        public void Assist_NoPowerAbortsAndStaysOffUntilRequested()
        {
            var rig = new AssistRig(new SkiffRig(IslandChart.Town));
            rig.rig.Launch();
            rig.Begin(true);
            for (int i = 0; i < 9200 && rig.assist.Active; i++) rig.Advance(0);
            Assert.IsFalse(rig.assist.Active);
            Assert.IsTrue(rig.assist.Status == SkiffAssistStatus.TimedOut ||
                rig.assist.Status == SkiffAssistStatus.OffRoute || rig.assist.Status == SkiffAssistStatus.Blocked);
            Assert.IsFalse(rig.assist.Row(out var drive, out var turn));
            Assert.AreEqual(0, drive);
            Assert.AreEqual(0, turn);
            Assert.AreEqual(SkiffMode.Rowing, rig.Boat.Mode);
        }

        [Test]
        public void Assist_FailedClockAndMotherReleaseControl()
        {
            var rig = new AssistRig(new SkiffRig(IslandChart.Town));
            rig.rig.Launch();
            rig.Begin(true);
            rig.Advance(1);
            rig.rig.Paddle(0, 0);
            Assert.IsFalse(rig.assist.Row(out var drive, out var turn));
            Assert.AreEqual(SkiffAssistStatus.Interrupted, rig.assist.Status);
            Assert.AreEqual(0, drive);
            Assert.AreEqual(0, turn);
            rig.Begin(true);
            rig.rig.Mother.AssignHelm(HelmSource.Player);
            Assert.IsFalse(rig.assist.Row(out _, out _));
            Assert.AreEqual(SkiffAssistStatus.Interrupted, rig.assist.Status);
            Assert.AreEqual(HelmSource.Player, rig.rig.Mother.Helm);
        }
    }
}
