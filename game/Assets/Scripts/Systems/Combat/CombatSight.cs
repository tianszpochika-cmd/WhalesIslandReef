using System;
using System.Collections.Generic;
using Whalebone.Systems.Navigation;

namespace Whalebone.Systems.Combat
{
    /// <summary>由宿主从同一现场的船籍、时钟与船体快照组装。无写入、命令或授予物品能力。</summary>
    internal readonly struct CombatContact
    {
        internal readonly string World, Ship, Type;
        internal readonly int Seed, Installed, Loaded;
        internal readonly WeatherModel Climate;
        internal readonly VesselSnapshot Body;
        internal readonly bool Sunk;
        internal readonly HullWork Work;

        internal CombatContact(string world, string ship, string type, int seed, WeatherModel climate,
            VesselSnapshot body, int installed, int loaded, bool sunk, HullWork work)
        {
            World = world;
            Ship = ship;
            Type = type;
            Seed = seed;
            Climate = climate;
            Body = body;
            Installed = installed;
            Loaded = loaded;
            Sunk = sunk;
            Work = work;
        }

        internal Verdict Check(string world, in WeatherFrame frame)
        {
            if (string.IsNullOrWhiteSpace(World) || world != World || string.IsNullOrWhiteSpace(Ship) ||
                Body == null || Type != Body.ShipTypeId || Sunk) return Verdict.Invalid;
            if (Seed != frame.Seed || Climate != frame.Model || Body.LastTick != frame.Tick)
                return Verdict.BadTick;
            var design = HullDesign.Find(Type);
            if (design == null || Installed < 0 || Installed > design.CannonLimit ||
                Loaded < 0 || Loaded > Installed) return Verdict.BadPosition;
            return IslandChart.CanOccupy(Type, Body.X, Body.Z, Body.Heading)
                ? Verdict.Accepted : Verdict.BadObservation;
        }
    }

    /// <summary>二维海图上的船心视线。投影沿用实船偏心包络，不从画面或近似步进采样推断遮挡。</summary>
    internal static class CombatSight
    {
        private readonly struct Box
        {
            private const double Epsilon = 1e-9;
            private readonly double x, z, s, c, halfLength, halfBeam;

            private Box(double east, double north, double sin, double cos, double length, double beam)
            {
                x = east;
                z = north;
                s = sin;
                c = cos;
                halfLength = length;
                halfBeam = beam;
            }

            internal static Box Hull(VesselSnapshot body)
            {
                var (length, beam, aft) = IslandChart.Waterline(body.ShipTypeId);
                double angle = body.Heading * Math.PI / 180;
                double sin = Math.Sin(angle), cos = Math.Cos(angle);
                return new Box(body.X - aft * sin, body.Z - aft * cos, sin, cos, length, beam);
            }

            internal static Box Line(VesselSnapshot a, VesselSnapshot b, double distance)
            {
                // 极细的闭线段，避免岛岸椭圆边缘最近点计算出现零长度的短边。
                return new Box((a.X + b.X) * .5, (a.Z + b.Z) * .5, (b.X - a.X) / distance,
                    (b.Z - a.Z) / distance, distance * .5, Epsilon);
            }

            private double Extent(double east, double north) => halfLength * Math.Abs(s * east + c * north)
                + halfBeam * Math.Abs(c * east - s * north);

            private bool Separated(in Box other, double east, double north) =>
                Math.Abs((x - other.x) * east + (z - other.z) * north) >
                Extent(east, north) + other.Extent(east, north) + Epsilon;

            internal bool Touches(in Box other) =>
                !Separated(other, s, c) && !Separated(other, c, -s) &&
                !Separated(other, other.s, other.c) && !Separated(other, other.c, -other.s);

            private double PointDistance(double east, double north)
            {
                double dx = east - x, dz = north - z;
                double forward = Math.Max(0, Math.Abs(dx * s + dz * c) - halfLength);
                double right = Math.Max(0, Math.Abs(dx * c - dz * s) - halfBeam);
                return Math.Sqrt(forward * forward + right * right);
            }

            private double Corners(in Box other)
            {
                double nearest = double.MaxValue;
                for (int i = -1; i <= 1; i += 2)
                    for (int j = -1; j <= 1; j += 2)
                        nearest = Math.Min(nearest, other.PointDistance(x + i * s * halfLength + j * c * halfBeam,
                            z + i * c * halfLength - j * s * halfBeam));
                return nearest;
            }

            internal double Gap(in Box other) => Touches(other) ? 0 : Math.Min(Corners(other), other.Corners(this));

            internal bool BlockedByShore()
            {
                double halfX = Extent(1, 0) + Epsilon, halfZ = Extent(0, 1) + Epsilon;
                foreach (var site in IslandChart.All)
                    if (site.Blocks(x, z, s, c, halfX, halfZ, halfLength, halfBeam, false)) return true;
                return false;
            }
        }

        internal static double Gap(VesselSnapshot a, VesselSnapshot b) => Box.Hull(a).Gap(Box.Hull(b));

        internal static double RelativeSpeed(VesselSnapshot a, VesselSnapshot b)
        {
            var x = a.ToFields();
            var y = b.ToFields();
            double east = (double)x["east"] - (double)y["east"];
            double north = (double)x["north"] - (double)y["north"];
            return Math.Sqrt(east * east + north * north);
        }

        internal static Verdict Observe(in CombatContact source, in CombatContact target, in WeatherFrame weather,
            IReadOnlyList<CombatContact> others, out GameSight sight)
        {
            sight = default;
            if (others == null || source.Ship == target.Ship || weather.Tick < 0 || weather.Tick == long.MaxValue ||
                weather.Model != WeatherModel.Legacy && weather.Model != WeatherModel.Coastal)
                return Verdict.BadObservation;
            var origin = source.Check(source.World, weather);
            if (origin != Verdict.Accepted) return origin;
            var destination = target.Check(source.World, weather);
            if (destination != Verdict.Accepted) return destination;

            // WeatherFrame 是值类型。拒绝缺测或与该世界时钟不符的替代观测，不从天气图标猜测。
            var measured = new WeatherClock(weather.Seed, weather.Tick, weather.Model).Current;
            if (weather.Visibility != measured.Visibility || weather.Rain != measured.Rain)
                return Verdict.BadObservation;

            var a = source.Body;
            var b = target.Body;
            double dx = b.X - a.X, dz = b.Z - a.Z;
            double distance = Math.Sqrt(dx * dx + dz * dz);
            var own = Box.Hull(a);
            var opponent = Box.Hull(b);
            bool separate = distance > 0 && !own.Touches(opponent);
            var path = separate ? Box.Line(a, b, distance) : default;
            bool clear = separate && !path.BlockedByShore();
            for (int i = 0; i < others.Count; i++)
            {
                var contact = others[i];
                var status = contact.Check(source.World, weather);
                if (status != Verdict.Accepted) return status;
                if (contact.Ship == source.Ship || contact.Ship == target.Ship) return Verdict.BadObservation;
                for (int j = 0; j < i; j++)
                    if (others[j].Ship == contact.Ship) return Verdict.BadObservation;
                var hull = Box.Hull(contact.Body);
                if (clear && (path.Touches(hull) || own.Touches(hull) || opponent.Touches(hull))) clear = false;
            }

            double bearing = Math.Atan2(dx, dz) * 180 / Math.PI - a.Heading;
            if (bearing < -180) bearing += 360;
            if (bearing > 180) bearing -= 360;
            sight = new GameSight(weather.Tick, distance, bearing, weather.Visibility, a.Roll, weather.Rain, clear, separate);
            return clear ? Verdict.Accepted : Verdict.Obstructed;
        }
    }
}
