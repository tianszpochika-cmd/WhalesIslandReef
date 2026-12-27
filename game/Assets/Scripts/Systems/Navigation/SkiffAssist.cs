using System;

namespace Whalebone.Systems.Navigation
{
    public enum SkiffAssistStatus { Idle, Running, Arrived, Cancelled, NotAboard, OffRoute, Blocked, TimedOut, Interrupted }

    public sealed partial class SkiffSession
    {
        // 仅查询当前放艇所绑定的实船、时钟和安全落脚点。绝不在此执行 Step 或位置移交。
        internal bool AssistFrameValid => OwnThread && !busy && Mode == SkiffMode.Rowing && Route != null &&
            Secured && Synchronized && clock.Tick >= Tick && clock.Tick - Tick <= 1;

        // 在窄水道预估侧风漂移，用于选取桨向。主程的速度与受力仍由 Step 唯一裁决。
        internal double AssistDrift(double s, double c)
        {
            var frame = clock.Current;
            var water = CoastalWater.At(X, Z, frame);
            double wx = frame.WindEast - VelocityEast, wz = frame.WindNorth - VelocityNorth;
            double wind = .075 * Math.Sqrt(wx * wx + wz * wz) * (wx * c - wz * s) / 190;
            return wind + water.CurrentEast * c - water.CurrentNorth * s;
        }

        internal double AssistOutboard(double s, double c)
        {
            var p = Route.Mother.Water;
            return Math.Sign((p.X - mother.X) * c - (p.Z - mother.Z) * s);
        }

        internal bool AssistCanPivot()
        {
            for (int heading = 0; heading < 180; heading += 5)
                if (!SkiffWater.Clear(mother, Route.Site, X, Z, heading)) return false;
            return true;
        }

        internal bool AssistGateOpen(SkiffGate target, bool arrival)
        {
            if (!AssistFrameValid || !canCross(target) || !AssistFrameValid) return false;
            var point = arrival ? new SkiffPoint(X, Z, Heading) : target.Water;
            return Water(point, out var sample) && (!arrival || SafeHeight(target, sample.Height));
        }
    }

    /// <summary>只输出意图的小艇桨向辅助器。需要玩家明确开始，取消、失效、已靠近目标时不再出桨。</summary>
    public sealed class SkiffAssist
    {
        private readonly SkiffSession craft;
        private SkiffRoute route;
        private int leg, sign;
        private long began, legStarted, lastTick, improved;
        private double best, nominal, previousX, previousZ, drive, turn;
        private int stationary;

        public SkiffAssistStatus Status { get; private set; }
        public bool Active => Status == SkiffAssistStatus.Running;
        public bool ToPier { get; private set; }

        public SkiffAssist(SkiffSession session)
        {
            craft = session ?? throw new ArgumentNullException(nameof(session));
        }

        private static double Clip(double value) => Math.Max(-1, Math.Min(1, value));
        private static double Delta(double target, double now) => (target - now + 540) % 360 - 180;
        private SkiffGate Destination => ToPier ? route.Pier : route.Mother;
        private bool Narrow => leg == 0 || leg == 3;
        private bool Final => ToPier ? leg == 3 : leg == 0;
        private SkiffPoint Target
        {
            get
            {
                var p = Point(ToPier ? leg + 1 : leg);
                if (ToPier || leg != 1) return p;
                // 大风回船时，先在转弯区留出迎风余量，避开母船侧舷。
                double yaw = route.Mother.Water.Heading * SkiffWater.Rad;
                double s = Math.Sin(yaw), c = Math.Cos(yaw);
                double drift = craft.AssistDrift(s, c);
                double outward = craft.AssistOutboard(s, c);
                double aim = outward * Math.Max(0, Math.Min(.42, (-outward * drift - .025) * 10));
                return new SkiffPoint(p.X + aim * c, p.Z - aim * s, p.Heading);
            }
        }
        private SkiffPoint Point(int index) => index switch
        {
            0 => route.Mother.Water,
            1 => route.ClearSide,
            2 => route.Outer,
            3 => route.Approach,
            4 => route.Pier.Water,
            _ => throw new ArgumentOutOfRangeException(nameof(index))
        };

        private double Offset(int segment)
        {
            var a = Point(segment);
            var b = Point(segment + 1);
            double dx = b.X - a.X, dz = b.Z - a.Z;
            double length = dx * dx + dz * dz;
            if (length < .0001) return a.Distance(craft.X, craft.Z);
            double u = Math.Max(0, Math.Min(1, ((craft.X - a.X) * dx + (craft.Z - a.Z) * dz) / length));
            return a.Distance(craft.X - dx * u, craft.Z - dz * u);
        }

        private bool Finish(SkiffAssistStatus why)
        {
            drive = turn = 0;
            Status = why;
            return false;
        }

        private bool SetLeg(int id)
        {
            leg = id;
            var target = Target;
            best = target.Distance(craft.X, craft.Z);
            legStarted = improved = craft.Tick;
            nominal = Math.Atan2(target.X - craft.X, target.Z - craft.Z) / SkiffWater.Rad;
            sign = Narrow && !ToPier ? -1 : 1;
            if (sign < 0) nominal += 180;
            nominal = SkiffWater.Bearing(nominal);
            if (Narrow)
            {
                var mouth = leg == 0 ? route.Mother.Water : route.Pier.Water;
                // 在离舷和贴岸的狭窄通道内不做调头。已经反向时改用倒桨。
                nominal = mouth.Heading;
                if (mouth.Distance(craft.X, craft.Z) < 2.7)
                {
                    if (SkiffWater.Parallel(craft.Heading, mouth.Heading) > 24)
                        return Finish(SkiffAssistStatus.OffRoute);
                    if (Math.Abs(Delta(mouth.Heading, craft.Heading)) > 90)
                    {
                        nominal = SkiffWater.Bearing(mouth.Heading + 180);
                        sign = -sign;
                    }
                    else nominal = mouth.Heading;
                }
            }
            return true;
        }

        /// <summary>从冻结水路的最近航段继续。true 往原栈桥，false 往母船。不会凭岛名重算其他路线。</summary>
        public bool Begin(bool toPier)
        {
            ToPier = toPier;
            route = craft.Route;
            if (craft.Mode != SkiffMode.Rowing || route == null) return Finish(SkiffAssistStatus.NotAboard);
            if (!craft.AssistFrameValid) return Finish(SkiffAssistStatus.Interrupted);
            if (!craft.AssistGateOpen(Destination, false)) return Finish(SkiffAssistStatus.Blocked);

            double closest = double.PositiveInfinity;
            int index = -1;
            for (int i = 0; i < 4; i++)
            {
                var a = Point(i);
                var b = Point(i + 1);
                if (a.Distance(b.X, b.Z) < .1) continue;
                double distance = Offset(i);
                if (distance < closest)
                {
                    index = i;
                    closest = distance;
                }
            }
            if (index < 0 || closest > (index == 0 || index == 3 ? .48 : 1.20))
                return Finish(SkiffAssistStatus.OffRoute);
            lastTick = -1;
            began = craft.Tick;
            stationary = 0;
            previousX = craft.X;
            previousZ = craft.Z;
            drive = turn = 0;
            Status = SkiffAssistStatus.Running;
            return SetLeg(index);
        }

        /// <summary>手动输入、开关面板或离开驾驶位时由调用者取消。</summary>
        public void Cancel()
        {
            if (Active) Finish(SkiffAssistStatus.Cancelled);
        }

        /// <summary>提交实际 Step 的反馈，阻挡、失去母船或时钟失败后即刻让出控制。</summary>
        public void Report(SkiffResult result)
        {
            if (!Active || result == SkiffResult.Advanced) return;
            Finish(result == SkiffResult.Blocked || result == SkiffResult.Limit || result == SkiffResult.Unsafe
                ? SkiffAssistStatus.Blocked : SkiffAssistStatus.Interrupted);
        }

        /// <summary>在实船物理步之前读取。返回 false 时两轴均为零，只有 Arrived 才能提示玩家尝试转移。</summary>
        public bool Row(out double drive, out double turn)
        {
            drive = turn = 0;
            if (!Active || !Compute()) return false;
            drive = this.drive;
            turn = this.turn;
            return true;
        }

        private bool Compute()
        {
            if (craft.Mode != SkiffMode.Rowing || route != craft.Route) return Finish(SkiffAssistStatus.NotAboard);
            if (!craft.AssistFrameValid) return Finish(SkiffAssistStatus.Interrupted);
            long tick = craft.Tick;
            if (lastTick == tick) return true;
            if (lastTick >= 0 && tick - lastTick != 1) return Finish(SkiffAssistStatus.Interrupted);
            if (tick - began > 180 * WeatherClock.TicksPerSecond) return Finish(SkiffAssistStatus.TimedOut);
            if (craft.X == previousX && craft.Z == previousZ && Math.Abs(drive) > .15) stationary++;
            else stationary = 0;
            if (stationary >= 3) return Finish(SkiffAssistStatus.Blocked);
            lastTick = tick;
            previousX = craft.X;
            previousZ = craft.Z;

            // 允许零长度中间航段。只改变目标索引，不移动或重置船体。
            for (int n = 0; n < 4; n++)
            {
                var target = Target;
                double d = target.Distance(craft.X, craft.Z);
                if (d < best - .045)
                {
                    best = d;
                    improved = tick;
                }
                if (tick - improved > 10 * WeatherClock.TicksPerSecond ||
                    tick - legStarted > 90 * WeatherClock.TicksPerSecond)
                    return Finish(SkiffAssistStatus.TimedOut);
                if (Offset(leg) > (Narrow ? .8 : 1.6)) return Finish(SkiffAssistStatus.OffRoute);
                if (Final && (tick == legStarted || (tick - legStarted) % 25 == 0) &&
                    !craft.AssistGateOpen(Destination, false))
                    return Finish(SkiffAssistStatus.Blocked);
                if (Narrow)
                {
                    var mouth = leg == 0 ? route.Mother.Water : route.Pier.Water;
                    if (mouth.Distance(craft.X, craft.Z) < 2.7 &&
                        SkiffWater.Parallel(craft.Heading, mouth.Heading) > 28)
                        return Finish(SkiffAssistStatus.OffRoute);
                }
                double tolerance = Final ? .17 : .215;
                double speed = Final ? .135 : .22;
                // 从狭道退出后，若已到外侧转向线且船身能安全回转，就不要顶着横风追逐几厘米的侧向偏差。
                bool clear = !Final && Narrow && d <= .75 && Math.Abs(
                    (target.X - craft.X) * Math.Sin(nominal * SkiffWater.Rad) +
                    (target.Z - craft.Z) * Math.Cos(nominal * SkiffWater.Rad)) <= .17;
                if (craft.Speed <= speed && Math.Abs(craft.YawRate) <= 9 &&
                    (d <= tolerance || clear && craft.AssistCanPivot()) &&
                    (!Final || SkiffWater.Parallel(craft.Heading, target.Heading) <= 10))
                {
                    if (Final) return Finish(craft.AssistGateOpen(Destination, true) ?
                        SkiffAssistStatus.Arrived : SkiffAssistStatus.Blocked);
                    if (!SetLeg(leg + (ToPier ? 1 : -1))) return false;
                    continue;
                }
                double yaw = Math.Atan2(target.X - craft.X, target.Z - craft.Z) / SkiffWater.Rad;
                yaw = SkiffWater.Bearing(yaw + (sign < 0 ? 180 : 0));
                if (Narrow)
                {
                    double s = Math.Sin(nominal * SkiffWater.Rad), c = Math.Cos(nominal * SkiffWater.Rad);
                    double along = (target.X - craft.X) * s + (target.Z - craft.Z) * c;
                    double cross = (target.X - craft.X) * c - (target.Z - craft.Z) * s;
                    double lateral = craft.AssistDrift(s, c);
                    double outward = leg == 3 ? (route.EastPier ? 1 : -1) * c : craft.AssistOutboard(s, c);
                    if (outward * lateral < 0)
                    {
                        if (leg == 3) cross += outward * Math.Min(.10, Math.Abs(lateral) * 2.0);
                        else if (Final) cross += outward * Math.Min(.14, Math.Abs(lateral) * 3);
                    }
                    double max = Math.Abs(along) < .55 || leg == 0 && d < 2.7 && Final ? 7 : 13;
                    double correction = (Math.Atan(cross / Math.Max(.45, Math.Abs(along) * .28)) -
                        Math.Atan(lateral / .71)) / SkiffWater.Rad;
                    yaw = nominal + sign * Math.Max(-max, Math.Min(max, correction));
                }
                else if (d <= tolerance) yaw = craft.Heading;
                double error = Delta(yaw, craft.Heading);
                turn = Clip((error - .24 * craft.YawRate) / 15);
                double speedAlong = craft.VelocityEast * Math.Sin(craft.Heading * SkiffWater.Rad) +
                    craft.VelocityNorth * Math.Cos(craft.Heading * SkiffWater.Rad);
                double desired = Math.Min(.91, Math.Sqrt(Math.Max(0, .7 * (d - .045))));
                if (Math.Abs(error) > 35 || d <= tolerance) desired = 0;
                if (Narrow)
                {
                    double along = (target.X - craft.X) * Math.Sin(nominal * SkiffWater.Rad) +
                        (target.Z - craft.Z) * Math.Cos(nominal * SkiffWater.Rad);
                    desired *= Math.Sign(along);
                }
                else desired *= sign;
                drive = Clip((desired - speedAlong) * 5.8);
                return true;
            }
            return Finish(SkiffAssistStatus.OffRoute);
        }
    }
}
