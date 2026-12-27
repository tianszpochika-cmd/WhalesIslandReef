using System;
using System.Collections.Generic;
using NUnit.Framework;
using Whalebone.Systems.Navigation;

namespace Navigation.Tests
{
    public class NavigationTests
    {
        [Test]
        public void Weather_PauseAndRestorePreserveState()
        {
            var clock = new WeatherClock(1675);
            clock.Advance(2675);
            WeatherFrame before = clock.Current;
            clock.Advance(1000, paused: true);
            Assert.AreEqual(before, clock.Current);
            var restored = new WeatherClock(before.Seed, before.Tick);
            for (int i = 0; i < 1000; ++i)
            {
                WeatherFrame next = clock.Next;
                Assert.AreEqual(clock.Tick + 1, next.Tick);
                clock.Advance();
                restored.Advance();
                Assert.AreEqual(next, clock.Current);
                Assert.AreEqual(clock.Current, restored.Current);
            }
        }

        [Test]
        public void Weather_SeedAndClockRepeatAcrossDays()
        {
            var clock = new WeatherClock(1675);
            var peer = new WeatherClock(1675);
            var kinds = new HashSet<WeatherKind>();
            Assert.AreEqual(8, clock.Current.Hour);
            Assert.AreNotEqual(new WeatherClock(1676).Current.WindBearing, clock.Current.WindBearing);
            clock.Advance(10000);
            Assert.AreEqual(1, clock.Current.Daylight, 1e-10);
            clock.Advance(30000);
            Assert.AreEqual(1, clock.Current.Day);
            Assert.AreEqual(0, clock.Current.Hour);
            Assert.AreEqual(0, clock.Current.Daylight);
            clock.Advance(20000);
            Assert.AreEqual(8, clock.Current.Hour);
            peer.Advance(60000);
            for (int i = 0; i < 40; ++i)
            {
                kinds.Add(clock.Current.Kind);
                Assert.AreEqual(peer.Current, clock.Current);
                clock.Advance(3000);
                for (int j = 0; j < 3000; ++j) peer.Advance();
            }
            Assert.AreEqual(3, kinds.Count);
        }

        [Test]
        public void Weather_TransitionsAreBoundedAndCrossNorth()
        {
            var clock = new WeatherClock(0);
            bool crossed = false;
            WeatherFrame previous = clock.Current;
            double maxSpeedRate = 0, maxAngleRate = 0;
            for (int i = 0; i < 60000; ++i)
            {
                clock.Advance();
                WeatherFrame now = clock.Current;
                double angle = Math.Abs(previous.WindBearing - now.WindBearing);
                crossed |= angle > 180;
                maxAngleRate = Math.Max(maxAngleRate, Math.Min(angle, 360-angle) * WeatherClock.TicksPerSecond);
                maxSpeedRate = Math.Max(maxSpeedRate, Math.Abs(now.WindSpeed - previous.WindSpeed)
                    * WeatherClock.TicksPerSecond);
                Assert.That(now.Visibility, Is.InRange(1800.0, 12000.0));
                Assert.That(now.Rain, Is.InRange(0.0, 1.0));
                Assert.AreEqual(now.WindSpeed * now.WindSpeed,
                    now.WindEast * now.WindEast + now.WindNorth * now.WindNorth, 1e-9);
                previous = now;
            }
            Assert.IsTrue(crossed);
            Assert.Less(maxSpeedRate, .834);
            Assert.Less(maxAngleRate, 6.334);
        }

        [Test]
        public void Weather_InvalidTimeIsRejected()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new WeatherClock(0, -1));
            var clock = new WeatherClock(-5, long.MaxValue);
            WeatherFrame before = clock.Current;
            Assert.Throws<ArgumentOutOfRangeException>(() => clock.Advance(-1));
            Assert.Throws<OverflowException>(() => { _ = clock.Next; });
            Assert.Throws<OverflowException>(() => clock.Advance());
            Assert.AreEqual(before, clock.Current);
        }

        [Test]
        public void Sea_FlatReferenceAndLocalConditions()
        {
            var sea = new SeaSampler(waves: false);
            WeatherFrame frame = new WeatherClock(1675, 98765).Current;
            SeaSample flat = sea.Sample(0, 3.45, frame);
            Assert.IsFalse(flat.IsFallback);
            Assert.AreEqual(-.02, flat.Height);
            Assert.AreEqual(0, flat.NormalX);
            Assert.AreEqual(1, flat.NormalY);
            Assert.AreEqual(0, flat.NormalZ);
            Assert.AreEqual(0, flat.VerticalSpeed);
            Assert.IsNull(flat.Depth);

            SeaSample shoal = sea.Sample(7, 12, frame, tide: .1, currentEast: -.5,
                currentNorth: 1.2, meanDepth: .37);
            Assert.AreEqual(.08, shoal.Height, 1e-12);
            Assert.AreEqual(-.5, shoal.CurrentEast);
            Assert.AreEqual(1.2, shoal.CurrentNorth);
            Assert.AreEqual(.47, shoal.Depth.Value, 1e-12);
            Assert.AreEqual(0, sea.Sample(7, 12, frame, tide: -.5, meanDepth: .37).Depth);
        }

        [Test]
        public void Sea_WavesIgnoreRenderCadenceAndRestoreExactly()
        {
            var sea = new SeaSampler();
            foreach (int rate in new[] { 30, 60, 120 })
            {
                var clock = new WeatherClock(1675);
                for (int i = 1; i <= 65 * rate; ++i)
                {
                    int targetTick = i * WeatherClock.TicksPerSecond / rate;
                    clock.Advance(targetTick - (int)clock.Tick);
                    SeaSample actual = sea.Sample(2.4, 1.7, clock.Current);
                    Assert.IsFalse(actual.IsFallback);
                    Assert.LessOrEqual(Math.Abs(actual.Height - SeaSampler.MeanLevel), .112);
                    if (i % rate != 0) continue;
                    var direct = new WeatherClock(1675, targetTick);
                    Assert.AreEqual(sea.Sample(2.4, 1.7, direct.Current), actual);
                }
            }
            var late = new WeatherClock(int.MinValue, long.MaxValue);
            Assert.IsFalse(sea.Sample(5, 12, late.Current).IsFallback);
        }

        [Test]
        public void Sea_NormalAndVelocityMatchFiniteDifferences()
        {
            var sea = new SeaSampler();
            const double x = 1.35, z = 3.90, h = 1e-4;
            double maxSpeed = 0;
            for (int tick = 1; tick < 9200; tick += 13)
            {
                var frame = new WeatherClock(1675, tick).Current;
                var sample = sea.Sample(x, z, frame);
                double dx = (sea.Sample(x+h, z, frame).Height - sea.Sample(x-h, z, frame).Height) / (2*h);
                double dz = (sea.Sample(x, z+h, frame).Height - sea.Sample(x, z-h, frame).Height) / (2*h);
                double before = sea.Sample(x, z, new WeatherClock(1675, tick-1).Current).Height;
                double after = sea.Sample(x, z, new WeatherClock(1675, tick+1).Current).Height;
                double speed = (after-before) * WeatherClock.TicksPerSecond / 2;
                double nx = sample.NormalX, ny = sample.NormalY, nz = sample.NormalZ;
                Assert.AreEqual(1, nx*nx + ny*ny + nz*nz, 1e-9);
                Assert.Greater(ny, 0);
                Assert.AreEqual(dx, -nx/ny, 1e-7);
                Assert.AreEqual(dz, -nz/ny, 1e-7);
                Assert.AreEqual(speed, sample.VerticalSpeed, .0007);
                maxSpeed = Math.Max(maxSpeed, Math.Abs(sample.VerticalSpeed));
            }
            Assert.Greater(maxSpeed, .04, "平水实现不能冒充波浪");
        }

        [Test]
        public void Sea_InvalidSamplesReturnSafeFallback()
        {
            var sea = new SeaSampler();
            var frame = new WeatherClock(3).Current;
            foreach (SeaSample bad in new[]
            {
                sea.Sample(0, 0, default),
                sea.Sample(double.NaN, 0, frame),
                sea.Sample(0, 1e7, frame),
                sea.Sample(0, 0, frame, tide: double.NegativeInfinity),
                sea.Sample(0, 0, frame, currentEast: double.PositiveInfinity),
                sea.Sample(0, 0, frame, currentNorth: double.NaN),
                sea.Sample(0, 0, frame, meanDepth: -1),
                sea.Sample(0, 0, frame, meanDepth: double.NaN)
            })
            {
                Assert.IsTrue(bad.IsFallback);
                Assert.AreEqual(SeaSampler.MeanLevel, bad.Height);
                Assert.AreEqual(1, bad.NormalY);
                Assert.AreEqual(0, bad.VerticalSpeed);
                Assert.IsNull(bad.Depth);
            }
        }
    }
}
