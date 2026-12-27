using System;
using Whalebone.Systems.Navigation;

namespace IslandTrial
{
    /// <summary>单桅船三岛试航控制器。每个已接受的物理步给出一次舵帆和人力意图。</summary>
    public sealed class SloopPilot : IIslandPilot
    {
        private const double Rad = Math.PI / 180;
        private readonly IslandSite from, to;
        private readonly (double x, double z)[] route;
        private long previous = -1, started = -1;
        private bool halfway;
        private double seaRange;
        /// <summary>当前航点，七表示已提交抛锚意图，下一步仍须核验泊位。</summary>
        public int Waypoint { get; private set; }

        /// <summary>从同一海图的两个已登记泊位规划，始终从西侧对准目的港。</summary>
        public SloopPilot(IslandSite origin, IslandSite destination)
        {
            if (origin == null || destination == null || origin == destination ||
                IslandChart.Find(origin.Id) != origin || IslandChart.Find(destination.Id) != destination)
                throw new ArgumentException("需要两个不同的已登记岛屿");
            from = origin;
            to = destination;
            double x = from.MoorX("sloop"), z = from.MoorZ("sloop");
            double tx = to.MoorX("sloop"), tz = to.MoorZ("sloop");
            double exit = x + from.PierHalfWidth + 17;
            // 先平行离开长栈桥。西行时先向北绕开出发港，再到目标西侧向东进港。
            route = tx > x ? new[]
            {
                (exit,z), (x+53,z+22), (x+76,z+45), (tx-107,tz-21),
                (tx-90,tz), (tx-55,tz), (tx,tz)
            } : new[]
            {
                (exit,z), (exit+6,z+55), (x-82,z+60), (tx-112,tz+56),
                (tx-130,tz-8), (tx-65,tz), (tx,tz)
            };
        }

        private static double Delta(double target, double current) => (target-current+540)%360-180;
        private static double Limit(double x) => Math.Min(1,Math.Max(-1,x));

        /// <summary>调度下一物理步。在确已抛锚且位于目标泊位之后才返回 false。</summary>
        public bool TryPlan(FishingBoat boat, WeatherFrame next, out PilotInput input)
        {
            input = default;
            if (boat == null || boat.ShipTypeId != "sloop" || next.Tick < 1 || !(next.Visibility > 0) ||
                next.Tick <= previous || boat.LastTick >= 0 && next.Tick != boat.LastTick + 1)
                throw new InvalidOperationException("单桅船或天气步序不符");
            if (Waypoint == route.Length)
            {
                if (IslandChart.MooredAt(boat) != to || boat.Sail != 0) throw new InvalidOperationException("目的泊位未确认");
                return false;
            }
            if (boat.Helm != HelmSource.Player || !boat.AutoTrim)
                throw new InvalidOperationException("本次试航要求船长持舵与自动配平");
            bool first = previous < 0;
            if (!first && boat.IsAnchored) throw new InvalidOperationException("试航中途意外停锚");
            if (first)
            {
                if (IslandChart.MooredAt(boat) != from || boat.Sail != 0)
                    throw new InvalidOperationException("应从指定泊位收帆抛锚出发");
                started = next.Tick;
            }
            if (next.Tick-started > 175000) throw new TimeoutException("未抵达目标");
            previous = next.Tick;

            double dx, dz, distance;
            while (true)
            {
                dx = route[Waypoint].x-boat.X;
                dz = route[Waypoint].z-boat.Z;
                distance = Math.Sqrt(dx*dx+dz*dz);
                if (Waypoint == 6 || distance > (Waypoint == 0 ? 1 : Waypoint == 3 ? 11 : 7)) break;
                Waypoint++;
            }

            bool mark = false;
            if (Waypoint == 3)
            {
                if (seaRange == 0) seaRange = distance;
                if (!halfway && distance < .52*seaRange) { mark = true; halfway = true; }
            }
            if (Waypoint == 6 && distance < .22 && Math.Abs(boat.Heading-90) < 7 && boat.Speed <= .70)
            {
                input = new PilotInput(drop:true);
                ++Waypoint;
                return true;
            }

            // 重船接近航点时仍会横漂。按实际速度预测未来 13 秒的侧移量，提前修舵。
            double bearing = Math.Atan2(dx,dz) / Rad;
            double cross = boat.VelocityEast*Math.Cos(bearing*Rad) - boat.VelocityNorth*Math.Sin(bearing*Rad);
            double lead = Math.Atan2(cross*13, Math.Max(6,distance-boat.Speed*12))/Rad;
            double desired = bearing-lead;
            if (Waypoint == 0 || Waypoint == 6)
            {
                // 泊位两侧只做有限航向修正，避免越过目标后回转扫碰栈桥。
                double correction = Math.Atan2(dz-boat.VelocityNorth*14,Math.Max(5,Math.Min(18,dx-4)))/Rad;
                desired = 90-Math.Max(-10,Math.Min(10,correction));
            }
            double error = Delta(desired,boat.Heading);
            double steer = Limit((error-.75*boat.YawRate)/13);
            double goal = Waypoint == 3 && distance > 135 ? 1.05 : Waypoint >= 4 ? .54 : .63;
            if (Math.Abs(error)>60) goal=.36;
            double shortage = goal-boat.Speed;
            // 给收帆减速预留足够距离。迎风时以低速人力配合舵面，不额外施加转矩。
            bool sail = Waypoint > 0 && Waypoint <= 3 && next.WindSpeed > 0 && Math.Abs(error)<25 && shortage>.01 &&
                        Math.Abs(Delta(next.WindBearing,boat.Heading)) < 70;
            double area = sail ? Math.Min(1,180*Math.Min(.5,shortage)/(next.WindSpeed*next.WindSpeed)) : 0;
            bool row = !sail && boat.Speed<=1.2;
            input = new PilotInput(weigh:first, row:row, halfway:mark, sail:area,
                rudder:steer, drive:row?Limit(10*shortage):0);
            return true;
        }
    }
}
