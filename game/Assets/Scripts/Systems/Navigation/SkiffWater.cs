using System;

namespace Whalebone.Systems.Navigation
{
    /// <summary>小艇与母船共用岛图、泊位和水位。干侧使用栈桥东西端，避开南侧栏杆与中部跳板。</summary>
    internal static class SkiffWater
    {
        internal const double L = 1.08, B = .48;
        internal const double Rad = Math.PI / 180;
        internal const double Reach = 36;
        private const double SideGap = 1.86, PierGap = .76;
        private const double Skin = .02;
        internal static double Bearing(double a) => (a % 360 + 360) % 360;
        internal static double Parallel(double a, double b) => Math.Abs((a - b + 630) % 180 - 90);

        internal static bool InBasin(FishingBoat mother, IslandSite site)
            => site != null && IslandChart.Nearest(mother.X, mother.Z) == site &&
               Math.Abs(mother.X - site.BerthX) <= site.PierHalfWidth + 8 &&
               mother.Z >= site.BerthZ - .5 && mother.Z <= site.BerthZ + 20 &&
               IslandChart.CanOccupy(mother.X, mother.Z, mother.Heading);

        internal static bool Within(FishingBoat ship, double x, double z)
        {
            double dx = x - ship.X, dz = z - ship.Z;
            return dx * dx + dz * dz <= Reach * Reach;
        }

        /// <summary>用船长、船宽的投影做椭圆保守外廓检查。另对母船执行四轴分离检查。</summary>
        internal static bool Clear(FishingBoat ship, IslandSite site, double x, double z, double heading)
        {
            if (!(Math.Abs(x) <= 1e6 && Math.Abs(z) <= 1e6 && heading >= 0 && heading < 360)) return false;
            double s = Math.Sin(heading * Rad), c = Math.Cos(heading * Rad);
            double ex = Math.Abs(s) * L + Math.Abs(c) * B + Skin;
            double ez = Math.Abs(c) * L + Math.Abs(s) * B + Skin;
            double dx = Math.Max(0, Math.Abs(x - site.CenterX) - ex);
            double dz = Math.Max(0, Math.Abs(z - site.CenterZ) - ez);
            if (dx * dx / (site.RadiusX * site.RadiusX) + dz * dz / (site.RadiusZ * site.RadiusZ) <= 1 ||
                dx <= site.PierHalfWidth && z + ez >= site.PierSouth && z - ez <= site.PierNorth ||
                dx <= 2.2 && Math.Abs(z - site.RampZ) <= .67 + ez) return false;
            if (IslandChart.MooredAt(ship) == site && Math.Abs(x - site.FootX) <= 1.35 + ex &&
                z + ez >= site.FootZ && z - ez <= ship.Z) return false;

            double mx = x - ship.X, mz = z - ship.Z;
            double a = Math.Sin(ship.Heading * Rad), b = Math.Cos(ship.Heading * Rad);
            double along = Math.Abs(a * s + b * c), across = Math.Abs(a * c - b * s);
            const double ml = IslandSite.HalfLength, mb = IslandSite.HalfBeam;
            return Math.Abs(mx * a + mz * b) > ml + L * along + B * across + Skin ||
                Math.Abs(mx * b - mz * a) > mb + L * across + B * along + Skin ||
                Math.Abs(mx * s + mz * c) > L + ml * along + mb * across + Skin ||
                Math.Abs(mx * c - mz * s) > B + ml * across + mb * along + Skin;
        }

        internal static bool Segment(FishingBoat ship, IslandSite site, SkiffPoint a, SkiffPoint b, double spacing)
        {
            double dh = (b.Heading - a.Heading + 540) % 360 - 180;
            double sweep = a.Distance(b.X, b.Z) + 1.2 * Math.Abs(dh) * Rad;
            int n = Math.Max(1, (int)Math.Ceiling(sweep / spacing));
            for (int i = 1; i <= n; i++)
            {
                double f = i / (double)n;
                double x = a.X + f * (b.X - a.X), z = a.Z + f * (b.Z - a.Z);
                if (!Within(ship, x, z) || !Clear(ship, site, x, z, Bearing(a.Heading + dh * f))) return false;
            }
            return true;
        }

        private static bool Pivot(FishingBoat ship, IslandSite site, SkiffPoint p)
        {
            for (int i = 0; i < 180; i += 5)
                if (!Clear(ship, site, p.X, p.Z, i)) return false;
            return Within(ship, p.X, p.Z);
        }

        private static bool Leg(FishingBoat ship, IslandSite site, SkiffPoint p, SkiffPoint q, double yaw)
            => Segment(ship, site, new SkiffPoint(p.X, p.Z, yaw), new SkiffPoint(q.X, q.Z, yaw), .08);

        internal static SkiffRoute Plan(string captain, FishingBoat ship, IslandSite site, SkiffSide side,
            bool east, int direction, Func<SkiffGate, bool> access)
        {
            int end = east ? 1 : -1;
            double sin = Math.Sin(ship.Heading * Rad), cos = Math.Cos(ship.Heading * Rad);
            double heading = Bearing(ship.Heading + (direction < 0 ? 180 : 0));
            var launch = new SkiffPoint(ship.X - (int)side * cos * SideGap,
                ship.Z + (int)side * sin * SideGap, heading);
            var deck = new SkiffGate(launch, new SkiffFoot(captain, SkiffSurface.MotherDeck, 0, .51, (int)side * .60, 90));
            double z = (site.PierNorth + site.PierSouth) * .5;
            var pier = new SkiffGate(new SkiffPoint(site.BerthX + end * (site.PierHalfWidth + PierGap), z, 180),
                new SkiffFoot(captain, SkiffSurface.Shore, site.BerthX + end * (site.PierHalfWidth - .38), site.PierY, z,
                    east ? 270 : 90));
            if (!Clear(ship, site, launch.X, launch.Z, heading) || !access(deck) || !access(pier)) return null;

            // 先沿船舷脱离船头或船尾，再转到开阔水域。转向区要求小艇能完整旋转。
            var clear = new SkiffPoint(launch.X + sin * direction * 4.6, launch.Z + cos * direction * 4.6, heading);
            double line = Math.Max(clear.Z, Math.Max(ship.Z + 4.2, site.BerthZ + 5.0));
            var outer = new SkiffPoint(clear.X, line, 0);
            var approach = new SkiffPoint(pier.Water.X, line, 180);
            if (!Pivot(ship, site, clear) || !Pivot(ship, site, outer) || !Pivot(ship, site, approach) ||
                !Leg(ship, site, launch, clear, heading) || !Leg(ship, site, clear, outer, 0) ||
                !Leg(ship, site, outer, approach, 90) || !Leg(ship, site, approach, pier.Water, 180)) return null;
            return new SkiffRoute(site, side, east, deck, pier, clear, outer, approach);
        }
    }
}
