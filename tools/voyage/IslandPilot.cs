using System;
using Whalebone.Systems.Navigation;

namespace IslandTrial
{
    /// <summary>试航夹具单步意图。由调用者提交给现有船舶接口，控制器不写船、时钟或存档。</summary>
    public readonly struct PilotInput
    {
        public readonly bool Weigh, Drop, Row, Halfway;
        public readonly double Sail, Rudder, Drive, Turn;
        internal PilotInput(bool weigh = false, bool drop = false, bool row = false, bool halfway = false,
            double sail = 0, double rudder = 0, double drive = 0, double turn = 0)
        {
            Weigh = weigh;
            Drop = drop;
            Row = row;
            Halfway = halfway;
            Sail = sail;
            Rudder = rudder;
            Drive = drive;
            Turn = turn;
        }
    }

    public interface IIslandPilot
    {
        int Waypoint { get; }
        bool TryPlan(FishingBoat boat, WeatherFrame next, out PilotInput input);
    }

    /// <summary>
    /// 三岛试验水域的确定性航行控制器。一次只负责一段港到港航行。仅在隔离验证中复用。
    /// 先确认起始泊位、已收帆、有舵权。逐个已接受的物理步采样，遇到碰撞或输入拒绝即结束试验。
    /// </summary>
    public sealed class IslandPilot : IIslandPilot
    {
        private readonly (double x, double z, bool cruise)[] waypoints;
        private readonly IslandSite origin, destination;
        private double initialRange;
        private int stable;
        private long end, previous = -1;
        private bool first = true;
        private bool midway;
        public int Waypoint { get; private set; }

        public IslandPilot(IslandSite origin, IslandSite destination)
        {
            if (origin == null || destination == null || origin == destination)
                throw new ArgumentException("需要两个不同的已登记岛屿");
            this.origin = origin;
            this.destination = destination;
            int sign = Math.Sign(destination.BerthX - origin.BerthX);
            double departure = origin.BerthX + origin.PierHalfWidth + 4;
            double approach = destination.BerthX - destination.PierHalfWidth - 4;
            double outerA = origin.BerthZ + 28, outerB = destination.BerthZ + 28;
            waypoints = new[]
            {
                (departure, origin.BerthZ, false),
                (departure, outerA, false),
                (origin.BerthX + sign * (origin.RadiusX + 48), outerA, false),
                (destination.BerthX - sign * (destination.RadiusX + 48), outerB, true),
                (approach, outerB, false),
                (approach, destination.BerthZ, false),
                (destination.BerthX, destination.BerthZ, false)
            };
        }

        private static double Delta(double target, double current) => (target - current + 540) % 360 - 180;
        private static double Clamp(double n) => Math.Max(-1, Math.Min(n, 1));

        /// <summary>输入下一帧天气。返回 false 只表示已停妥在目标泊位，无须再推进一帧。</summary>
        public bool TryPlan(FishingBoat boat, WeatherFrame next, out PilotInput input)
        {
            input = default;
            if (boat == null || next.Tick < 1 || next.Tick <= previous ||
                (boat.LastTick >= 0 && next.Tick != boat.LastTick + 1))
                throw new InvalidOperationException("航行步与天气时钟不连续");
            if (Waypoint == waypoints.Length)
            {
                if (IslandChart.MooredAt(boat) != destination)
                    throw new InvalidOperationException("未在目标泊位停妥");
                return false;
            }

            previous = next.Tick;
            var target = waypoints[Waypoint];
            double dx = target.x - boat.X, dz = target.z - boat.Z;
            double distance = Math.Sqrt(dx * dx + dz * dz);
            double bearing = Math.Atan2(dx, dz) * 180 / Math.PI;
            double error = Delta(bearing, boat.Heading);
            if (first)
            {
                if (!boat.IsAnchored || boat.Sail != 0 || !boat.AutoTrim || boat.Helm == HelmSource.None)
                    throw new InvalidOperationException("需停船收帆、自动配平并有舵权");
                if (Waypoint == 0 && IslandChart.MooredAt(boat) != origin)
                    throw new InvalidOperationException("不在指定出发港");
                initialRange = distance;
                end = checked(next.Tick + (long)(12000 + initialRange * 160));
                stable = 0;
            }
            if (next.Tick >= end) throw new TimeoutException("没有抵达航点 " + Waypoint);
            if (stable < 3)
            {
                stable = Math.Abs(error) < .3 && Math.Abs(boat.YawRate) < .4 ? stable + 1 : 0;
                input = new PilotInput(weigh: first, row: true, turn: Clamp(error * .14 - boat.YawRate * .15));
                first = false;
                return true;
            }
            if (distance <= .16 && boat.Speed <= .7)
            {
                // 下一帧必须真实抛锚，速度由船只系统裁决。
                input = new PilotInput(drop: true);
                Waypoint++;
                first = true;
                return true;
            }

            // 离岸且来风合适时启帆。逆风或近岸收帆用桨，超人力航速上限时等待水阻减速。
            bool sail = target.cruise && distance > 55 && boat.Speed < 1.65 && next.WindSpeed > 0 &&
                Math.Abs(Delta(next.WindBearing, boat.Heading)) < 75 && Math.Abs(error) < 6;
            double area = sail ? Math.Min(1, 24 / (next.WindSpeed * next.WindSpeed)) : 0;
            bool row = !sail && boat.Speed <= 1.2;
            double desired = Math.Min(.91, Math.Sqrt(.12 * Math.Max(0, distance - .05)));
            bool checkpoint = target.cruise && !midway && distance < initialRange * .48;
            midway |= checkpoint;
            input = new PilotInput(row: row, halfway: checkpoint, sail: area,
                rudder: row ? 0 : Clamp((error - boat.YawRate * .38) / 13),
                drive: row ? Clamp((desired - boat.Speed) * 9) : 0,
                turn: row ? Clamp((error - boat.YawRate * .50) / 6) : 0);
            return true;
        }
    }
}
