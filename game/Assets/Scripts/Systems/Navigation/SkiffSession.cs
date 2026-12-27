using System;
using System.Runtime.CompilerServices;

namespace Whalebone.Systems.Navigation
{
    /// <summary>一人小艇。母船先通过正常物理步，世界时钟推进一次，随后调用本对象 Step。</summary>
    public sealed partial class SkiffSession
    {
        public const double Length = SkiffWater.L * 2;
        public const double Beam = SkiffWater.B * 2;
        public const double MaxRadius = SkiffWater.Reach;
        public const double MaxTransferSpeed = .4;
        public const double Draft = .16;
        private const double Dt = 1d / WeatherClock.TicksPerSecond;
        private const double Mass = 146;
        private static readonly ConditionalWeakTable<FishingBoat, SkiffSession> Active =
            new ConditionalWeakTable<FishingBoat, SkiffSession>();
        private readonly int thread = Environment.CurrentManagedThreadId;
        private readonly string captainId, shipId;
        private readonly FishingBoat mother;
        private readonly WeatherClock clock;
        private readonly SeaSampler sea;
        private readonly Func<SkiffGate, bool> canCross;
        private readonly Func<double, double, double?> depthAt;
        private double originX, originZ, originHeading;
        private bool busy;

        public SkiffMode Mode { get; private set; }
        public SkiffRoute Route { get; private set; }
        /// <summary>调用方须据此拒绝母船交舵、起锚与隔海装卸，不能在艇上伪装成母船甲板。</summary>
        public bool HoldsMother => Mode != SkiffMode.Stowed;
        public double X { get; private set; }
        public double Z { get; private set; }
        public double Height { get; private set; }
        public double Heading { get; private set; }
        public double Pitch { get; private set; }
        public double Roll { get; private set; }
        public double YawRate { get; private set; }
        public double VelocityEast { get; private set; }
        public double VelocityNorth { get; private set; }
        public double Speed => Math.Sqrt(VelocityEast * VelocityEast + VelocityNorth * VelocityNorth);
        public long Tick { get; private set; } = -1;
        public bool DepthKnown { get; private set; }

        public SkiffSession(string captainId, string shipId, FishingBoat mother, WeatherClock clock,
            SeaSampler sea, Func<SkiffGate, bool> canCross, Func<double, double, double?> depthAt = null)
        {
            if (string.IsNullOrWhiteSpace(captainId) || string.IsNullOrWhiteSpace(shipId))
                throw new ArgumentException("小艇必须绑定实际船长和船只");
            this.captainId = captainId;
            this.shipId = shipId;
            this.mother = mother ?? throw new ArgumentNullException(nameof(mother));
            this.clock = clock ?? throw new ArgumentNullException(nameof(clock));
            this.sea = sea ?? throw new ArgumentNullException(nameof(sea));
            this.canCross = canCross ?? throw new ArgumentNullException(nameof(canCross));
            this.depthAt = depthAt;
        }

        private bool OwnThread => thread == Environment.CurrentManagedThreadId;
        private bool Synchronized => mother.LastTick == clock.Tick || clock.Tick == 0 && mother.LastTick == -1;
        private bool Secured => mother.IsAnchored && !mother.IsGrounded && mother.Helm == HelmSource.None &&
            mother.X == originX && mother.Z == originZ && mother.Heading == originHeading;

        private bool Claim()
        {
            lock (Active)
            {
                if (Active.TryGetValue(mother, out _)) return false;
                Active.Add(mother, this);
                return true;
            }
        }

        private SkiffResult CheckLaunch()
        {
            if (mother.CommitPaused || mother.UnderInspection) return SkiffResult.Unsafe;
            if (!OwnThread || HoldsMother || Active.TryGetValue(mother, out _)) return SkiffResult.WrongMode;
            if (!Synchronized) return SkiffResult.OutOfSequence;
            if (!mother.IsAnchored) return SkiffResult.AnchorFirst;
            if (mother.Helm != HelmSource.None) return SkiffResult.ReleaseHelm;
            if (mother.IsGrounded || Math.Abs(mother.Pitch) > 15 || Math.Abs(mother.Roll) > 18) return SkiffResult.Unsafe;
            if (!SkiffWater.InBasin(mother, IslandChart.Nearest(mother.X, mother.Z))) return SkiffResult.OutOfArea;
            return SkiffResult.Ready;
        }

        /// <summary>只使用实际母船位置确定当前岛。优先近端，逐步核验临水舷、栈桥和转向区。</summary>
        public SkiffResult Plan(SkiffSide side, out SkiffRoute route)
        {
            route = null;
            if (!OwnThread || busy) return SkiffResult.WrongMode;
            if (side != SkiffSide.Port && side != SkiffSide.Starboard) return SkiffResult.Invalid;
            var check = CheckLaunch();
            if (check != SkiffResult.Ready) return check;
            busy = true;
            try
            {
                long at = clock.Tick;
                var site = IslandChart.Nearest(mother.X, mother.Z);
                bool nearEast = mother.X >= site.BerthX;
                for (int n = 0; n < 4; n++)
                {
                    bool east = n < 2 ? nearEast : !nearEast;
                    int dir = Math.Sin(mother.Heading * SkiffWater.Rad) >= 0 == east ? 1 : -1;
                    if (n % 2 != 0) dir = -dir;
                    var candidate = SkiffWater.Plan(captainId, mother, site, side, east, dir, canCross);
                    if (candidate == null || !Water(candidate.Mother.Water, out _) ||
                        !Water(candidate.Pier.Water, out _) || !Soundings(candidate)) continue;
                    if (clock.Tick != at || CheckLaunch() != SkiffResult.Ready) return SkiffResult.MotherChanged;
                    route = candidate;
                    return SkiffResult.Ready;
                }
                return SkiffResult.NoRoute;
            }
            finally { busy = false; }
        }

        public SkiffResult Launch(SkiffSide side, SkiffFoot feet)
        {
            if (feet.CaptainId != captainId) return SkiffResult.NotCaptain;
            var status = Plan(side, out var route);
            if (status != SkiffResult.Ready) return status;
            if (!AtFoot(feet, route.Mother.Foot)) return SkiffResult.TooFar;
            var p = route.Mother.Water;
            if (!Water(p, out var sample) || !SafeHeight(route.Mother, sample.Height) ||
                CheckLaunch() != SkiffResult.Ready) return SkiffResult.Unsafe;
            if (!Claim()) return SkiffResult.WrongMode;
            originX = mother.X;
            originZ = mother.Z;
            originHeading = mother.Heading;
            Route = route;
            X = p.X;
            Z = p.Z;
            Heading = p.Heading;
            Tick = clock.Tick;
            Mode = SkiffMode.Rowing;
            Stop();
            Float(sample);
            return SkiffResult.Launched;
        }

        private static bool AtFoot(SkiffFoot actual, SkiffFoot required)
        {
            if (!actual.Valid || actual.Surface != required.Surface || Math.Abs(actual.Y - required.Y) > .14) return false;
            double dx = actual.X - required.X, dz = actual.Z - required.Z;
            if (actual.Surface == SkiffSurface.MotherDeck)
                return Math.Abs(dx) <= .4 && Math.Abs(dz) <= .16 && Math.Abs(actual.Z) <= .72;
            return dx * dx + dz * dz <= .32 * .32;
        }

        private bool SafeHeight(SkiffGate gate, double level)
        {
            bool ship = gate.Foot.Surface == SkiffSurface.MotherDeck;
            if (ship && (Math.Abs(mother.Roll) > 18 || Math.Abs(mother.Pitch) > 15)) return false;
            double rail = gate.Foot.Y + (ship ? mother.Height + gate.Foot.Z * Math.Sin(mother.Roll * SkiffWater.Rad) : 0);
            return Math.Abs(rail - (level + .25)) <= .55;
        }

        private bool Water(SkiffPoint p, out SeaSample result)
        {
            result = sea.Sample(p.X, p.Z, clock.Current, meanDepth: depthAt?.Invoke(p.X, p.Z));
            if (result.IsFallback) return false;
            if (depthAt == null) return true;
            if (!result.Depth.HasValue || result.Depth.Value <= Draft) return false;
            double s = Math.Sin(p.Heading * SkiffWater.Rad), c = Math.Cos(p.Heading * SkiffWater.Rad);
            return Wet(p.X + .86 * s, p.Z + .86 * c) && Wet(p.X - .86 * s, p.Z - .86 * c) &&
                Wet(p.X + .35 * c, p.Z - .35 * s) && Wet(p.X - .35 * c, p.Z + .35 * s);
        }

        // 有实测深度提供者时，按现潮位检查建议水路；每个物理步仍须独立复核。
        private bool Soundings(SkiffRoute course)
        {
            if (depthAt == null) return true;
            return Leg(course.Mother.Water, course.ClearSide, course.Mother.Water.Heading) &&
                Leg(course.ClearSide, course.Outer, 0) && Leg(course.Outer, course.Approach, 90) &&
                Leg(course.Approach, course.Pier.Water, 180);

            bool Leg(SkiffPoint start, SkiffPoint finish, double direction)
            {
                int steps = Math.Max(1, (int)Math.Ceiling(start.Distance(finish.X, finish.Z) / .15));
                for (int i = 0; i <= steps; i++)
                {
                    double p = i / (double)steps;
                    var point = new SkiffPoint(start.X + (finish.X - start.X) * p, start.Z + (finish.Z - start.Z) * p, direction);
                    if (!Water(point, out _)) return false;
                }
                return true;
            }
        }

        private bool Wet(double x, double z)
        {
            var sample = sea.Sample(x, z, clock.Current, meanDepth: depthAt(x, z));
            return !sample.IsFallback && sample.Depth.HasValue && sample.Depth.Value > Draft;
        }

        private void Stop() => VelocityEast = VelocityNorth = YawRate = 0;

        private void Float(SeaSample sample)
        {
            double s = Math.Sin(Heading * SkiffWater.Rad), c = Math.Cos(Heading * SkiffWater.Rad);
            Height = sample.Height;
            Pitch = Math.Atan2(-sample.NormalX * s - sample.NormalZ * c, sample.NormalY) / SkiffWater.Rad;
            Roll = Math.Atan2(sample.NormalX * c - sample.NormalZ * s, sample.NormalY) / SkiffWater.Rad;
            DepthKnown = sample.Depth.HasValue;
        }

        /// <summary>正桨前进，正转向右转，两轴共享一份出力。零输入保留惯性、风压和潮流。</summary>
        public SkiffResult Step(string captain, double drive = 0, double turn = 0, double power = 1)
        {
            if (!OwnThread || busy || !HoldsMother) return SkiffResult.WrongMode;
            if (captain != captainId) return SkiffResult.NotCaptain;
            if (!(Math.Abs(drive) <= 1 && Math.Abs(turn) <= 1 && power >= 0 && power <= 1)) return SkiffResult.Invalid;
            if (!Synchronized || clock.Tick - Tick != 1) return SkiffResult.OutOfSequence;
            if (!Secured) return SkiffResult.MotherChanged;
            busy = true;
            try
            {
                var prior = new SkiffPoint(X, Z, Heading);
                if (!Water(prior, out var current))
                {
                    Tick = clock.Tick;
                    Stop();
                    return SkiffResult.Unsafe;
                }
                if (Mode == SkiffMode.Ashore)
                {
                    Tick = clock.Tick;
                    Float(current);
                    return drive == 0 && turn == 0 ? SkiffResult.Tied : SkiffResult.WrongMode;
                }
                double s = Math.Sin(Heading * SkiffWater.Rad), c = Math.Cos(Heading * SkiffWater.Rad);
                var weather = clock.Current;
                double wx = weather.WindEast - VelocityEast, wz = weather.WindNorth - VelocityNorth;
                double pressure = .075 * Math.Sqrt(wx * wx + wz * wz);
                double vx = VelocityEast - current.CurrentEast, vz = VelocityNorth - current.CurrentNorth;
                double axial = vx * s + vz * c, sideways = vx * c - vz * s;
                double budget = power / Math.Max(1, Math.Abs(drive) + Math.Abs(turn));
                double thrust = 132 * drive * budget * (1 - Math.Min(1, Math.Max(0, axial * Math.Sign(drive) / 2.2)));
                axial = Damp(axial, thrust + pressure * (wx * s + wz * c), 25, 35);
                sideways = Damp(sideways, pressure * (wx * c - wz * s), 190, 150);
                double rate = YawRate + (turn * budget * 55 - YawRate) * (Dt / .26);
                double east = axial * s + sideways * c + current.CurrentEast;
                double north = axial * c - sideways * s + current.CurrentNorth;
                var next = new SkiffPoint(X + east * Dt, Z + north * Dt, SkiffWater.Bearing(Heading + rate * Dt));
                bool within = SkiffWater.Within(mother, next.X, next.Z);
                bool clear = within && SkiffWater.Segment(mother, Route.Site, prior, next, .02);
                var sample = current;
                if (clear) clear = Water(next, out sample);
                if (!Secured || !Synchronized || clock.Tick != weather.Tick) return SkiffResult.MotherChanged;
                Tick = clock.Tick;
                if (!clear)
                {
                    // 受阻时允许就地安全转向脱困。不能把玩家夹在距离上限或持续侧风下。
                    var pivot = new SkiffPoint(X, Z, next.Heading);
                    if (SkiffWater.Segment(mother, Route.Site, prior, pivot, .02) && Water(pivot, out _))
                    {
                        Heading = next.Heading;
                        YawRate = rate;
                    }
                    else YawRate = 0;
                    VelocityEast = VelocityNorth = 0;
                    Float(current);
                    return within ? SkiffResult.Blocked : SkiffResult.Limit;
                }
                X = next.X;
                Z = next.Z;
                Heading = next.Heading;
                VelocityEast = east;
                VelocityNorth = north;
                YawRate = rate;
                Float(sample);
                return SkiffResult.Advanced;
            }
            finally { busy = false; }
        }

        private static double Damp(double velocity, double force, double linear, double quadratic) =>
            (velocity + Dt * force / Mass) / (1 + Dt * (linear + quadratic * Math.Abs(velocity)) / Mass);

        private SkiffResult Near(SkiffGate gate)
        {
            if (!Secured) return SkiffResult.MotherChanged;
            if (!Synchronized || clock.Tick != Tick) return SkiffResult.OutOfSequence;
            if (gate.Water.Distance(X, Z) > .32) return SkiffResult.TooFar;
            if (Speed > MaxTransferSpeed || Math.Abs(YawRate) > 12) return SkiffResult.TooFast;
            if (SkiffWater.Parallel(Heading, gate.Water.Heading) > 13) return SkiffResult.Align;
            busy = true;
            try
            {
                if (!Water(new SkiffPoint(X, Z, Heading), out var sample) || !SafeHeight(gate, sample.Height) ||
                    !canCross(gate)) return SkiffResult.Unsafe;
                return Secured && Synchronized && clock.Tick == Tick ? SkiffResult.Ready : SkiffResult.MotherChanged;
            }
            finally { busy = false; }
        }

        public SkiffResult Land(string captain)
        {
            if (!OwnThread || busy || Mode != SkiffMode.Rowing) return SkiffResult.WrongMode;
            if (captain != captainId) return SkiffResult.NotCaptain;
            var result = Near(Route.Pier);
            if (result != SkiffResult.Ready) return result;
            Stop();
            Mode = SkiffMode.Ashore;
            return SkiffResult.Landed;
        }

        public SkiffResult Board(SkiffFoot feet)
        {
            if (!OwnThread || busy || Mode != SkiffMode.Ashore) return SkiffResult.WrongMode;
            if (feet.CaptainId != captainId) return SkiffResult.NotCaptain;
            if (!AtFoot(feet, Route.Pier.Foot) || IslandChart.ShoreAt(feet.X, feet.Z) != Route.Site)
                return SkiffResult.TooFar;
            var result = Near(Route.Pier);
            if (result != SkiffResult.Ready) return result;
            Mode = SkiffMode.Rowing;
            return SkiffResult.Boarded;
        }

        public SkiffResult Recover(string captain)
        {
            if (!OwnThread || busy || Mode != SkiffMode.Rowing) return SkiffResult.WrongMode;
            if (captain != captainId) return SkiffResult.NotCaptain;
            var result = Near(Route.Mother);
            if (result != SkiffResult.Ready) return result;
            Stop();
            Mode = SkiffMode.Stowed;
            Route = null;
            lock (Active) Active.Remove(mother);
            return SkiffResult.Recovered;
        }
    }
}
