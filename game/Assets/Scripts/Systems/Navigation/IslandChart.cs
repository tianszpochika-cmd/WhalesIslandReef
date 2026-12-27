using System;
using System.Collections.Generic;
using Whalebone.Systems.Economy;

namespace Whalebone.Systems.Navigation
{
    /// <summary>连续海面上的一个岛与一个北岸泊位。平面位置均为世界 XZ 米。</summary>
    public sealed class IslandSite
    {
        /// <summary>岛屿稳定标识，与地点存档共用。</summary>
        public string Id { get; }
        /// <summary>只表示此岛设有市场，交易授权仍需现场的角色、船只和柜台检查。</summary>
        public bool HasMarket { get; }
        public double CenterX => BerthX;
        public double CenterZ => BerthZ - 6.45 - RadiusZ;
        public double RadiusX { get; }
        public double RadiusZ { get; }
        public double BerthX { get; }
        public double BerthZ { get; }
        public double PierHalfWidth { get; }

        /// <summary>按船型给出船中泊位东坐标，单桅船的舷门与原跳板落脚横坐标对齐。</summary>
        public double MoorX(string type) => type switch
        {
            FishingBoat.FishingType => BerthX,
            FishingBoat.SloopType => BerthX + .29,
            _ => throw new ArgumentException("该船型没有泊位", nameof(type))
        };

        /// <summary>按船型给出船中泊位北坐标，单桅船的船中距栈桥北边缘 4.12 米。</summary>
        public double MoorZ(string type) => type switch
        {
            FishingBoat.FishingType => BerthZ,
            FishingBoat.SloopType => BerthZ + 2.07,
            _ => throw new ArgumentException("该船型没有泊位", nameof(type))
        };
        public double PierY => .48;
        public double LandingY => .28;
        public double PierNorth => BerthZ - 2.05;
        public double PierSouth => BerthZ - 5.45;
        public double RampZ => BerthZ - 5.95;
        public double FootX => BerthX - .86;
        public double FootZ => BerthZ - 2.24;
        public double LandingX => FootX;
        public double LandingZ => BerthZ - 7.95;

        internal IslandSite(string id, bool market, double x, double z, double rx, double rz, double pier)
        {
            Id = id;
            HasMarket = market;
            BerthX = x;
            BerthZ = z;
            RadiusX = rx;
            RadiusZ = rz;
            PierHalfWidth = pier;
        }

        // 仅判定存档/交互所属岛。最终落脚点由场景碰撞体与行走逻辑确认。
        internal bool IncludesShore(double x, double z)
        {
            // 允许潮线上尚可落脚的网格外缘，另覆盖桥面、岸坡与活动跳板的整个扫掠范围。
            double dx = (x - CenterX) / (RadiusX + 1);
            double dz = (z - CenterZ) / (RadiusZ + 1);
            return dx * dx + dz * dz <= 1 ||
                Math.Abs(x - BerthX) <= PierHalfWidth + .01 && z >= PierSouth - .01 && z <= PierNorth + .01 ||
                Math.Abs(x - BerthX) <= 2.21 && Math.Abs(z - RampZ) <= .68 ||
                Math.Abs(x - FootX) <= 2.05 && z >= FootZ - .61 && z <= BerthZ + 1.58;
        }

        // 小渔船保守外廓，含护舷。先用轴对齐包围盒排除远处船位。
        internal const double HalfLength = 2.34;
        internal const double HalfBeam = 1.13;
        internal bool Blocks(double x, double z, double s, double c, double halfX, double halfZ,
            double lengthExtent, double beamExtent, bool legacy)
        {
            const double epsilon = 1e-9;
            double dx = Math.Max(0, Math.Abs(x - CenterX) - halfX);
            double dz = Math.Max(0, Math.Abs(z - CenterZ) - halfZ);
            bool pier = dx <= PierHalfWidth && z + halfZ >= PierSouth && z - halfZ <= PierNorth;
            bool ramp = dx <= 2.2 && Math.Abs(z - RampZ) <= .67 + halfZ;
            bool land = dx * dx / (RadiusX * RadiusX) + dz * dz / (RadiusZ * RadiusZ) <= 1;
            if (!pier && !ramp && !land) return false;
            // 原港保留已经验证的阻挡范围。新岛有旧版海上船位，斜靠时不能仅凭包围盒判冲突。
            if (legacy && this == IslandChart.Town) return true;
            if (pier && IntersectsBox((PierNorth + PierSouth) * .5, PierHalfWidth, (PierNorth - PierSouth) * .5) ||
                ramp && IntersectsBox(RampZ, 2.2, .67)) return true;
            if (!land) return false;

            // 同时缩放世界与船体，把椭圆归一为单位圆。测试船中与四条线段的最近点。
            double px = (x - CenterX) / (RadiusX + epsilon), pz = (z - CenterZ) / (RadiusZ + epsilon);
            double ux = s * lengthExtent / (RadiusX + epsilon), uz = c * lengthExtent / (RadiusZ + epsilon);
            double vx = c * beamExtent / (RadiusX + epsilon), vz = -s * beamExtent / (RadiusZ + epsilon);
            return px * px + pz * pz <= 1 ||
                EdgeHits(px + ux, pz + uz, vx, vz) || EdgeHits(px - ux, pz - uz, vx, vz) ||
                EdgeHits(px + vx, pz + vz, ux, uz) || EdgeHits(px - vx, pz - vz, ux, uz);

            // 世界两轴已在粗测中相交。补测船身两轴，避免桥角误拒绝。
            bool IntersectsBox(double centerZ, double width, double length)
            {
                double east = x - BerthX, north = z - centerZ;
                return Math.Abs(east * s + north * c) <= lengthExtent + Math.Abs(s) * width + Math.Abs(c) * length + epsilon &&
                    Math.Abs(east * c - north * s) <= beamExtent + Math.Abs(c) * width + Math.Abs(s) * length + epsilon;
            }
        }

        private static bool EdgeHits(double x, double z, double dx, double dz)
        {
            double t = Math.Max(-1, Math.Min(1, -(x * dx + z * dz) / (dx * dx + dz * dz)));
            x += t * dx;
            z += t * dz;
            return x * x + z * z <= 1;
        }
    }

    /// <summary>当前航区。+X 为东，+Z 为北。查询不改变人物、船舶、时钟或存档。</summary>
    public static class IslandChart
    {
        /// <summary>同一版的泊位都朝东。新方向需同步更新跳板、泊位容差与存档判定。</summary>
        public const double BerthHeading = 90;
        public static readonly IslandSite Town = new IslandSite(Goods.Town, true, 0, 3.45, 35, 23, 13);
        public static readonly IslandSite Village = new IslandSite(Goods.Village, true, 650, 340, 27, 18, 9);
        public static readonly IslandSite Islet = new IslandSite("reef_islet", false, 255, 460, 17, 12, 5);
        private static readonly IslandSite[] Sites = { Town, Village, Islet };
        public static IReadOnlyList<IslandSite> All { get; } = Array.AsReadOnly(Sites);

        /// <summary>精确按 ID 查询，查不到返回 null。</summary>
        public static IslandSite Find(string id)
        {
            foreach (var site in Sites)
                if (site.Id == id) return site;
            return null;
        }

        /// <summary>距船根最近的泊位。仅用于导航和环境音，不据此接通跳板或授权。</summary>
        public static IslandSite Nearest(double x, double z)
        {
            double best = double.PositiveInfinity;
            IslandSite nearest = null;
            foreach (var site in Sites)
            {
                double dx = x - site.BerthX, dz = z - site.BerthZ;
                double distance = dx * dx + dz * dz;
                if (distance < best)
                {
                    nearest = site;
                    best = distance;
                }
            }
            return nearest;
        }

        /// <summary>世界坐标所处的岸区。海上与歧义位置均返回 null。</summary>
        public static IslandSite ShoreAt(double x, double z)
        {
            IslandSite found = null;
            foreach (var site in Sites)
                if (site.IncludesShore(x, z))
                {
                    if (found != null) return null;
                    found = site;
                }
            return found;
        }

        /// <summary>已停妥的唯一泊位。抛锚、方向、位置和实际船型净空必须同时合格。</summary>
        public static IslandSite MooredAt(FishingBoat boat) => boat == null || boat.IsTrial || boat.IsGrounded ? null :
            MooredAt(boat.ShipTypeId, boat.IsAnchored, boat.X, boat.Z, boat.Heading);

        /// <summary>校验存档船位时复用同一船型泊位规则，不构造活动船。</summary>
        public static IslandSite MooredAt(VesselSnapshot snapshot) => snapshot == null || snapshot.IsGrounded ? null :
            MooredAt(snapshot.ShipTypeId, snapshot.IsAnchored, snapshot.X, snapshot.Z, snapshot.Heading);

        internal static IslandSite MooredAt(bool anchored, double x, double z, double heading)
            => MooredAt(FishingBoat.FishingType, anchored, x, z, heading);

        private static IslandSite MooredAt(string type, bool anchored, double x, double z, double heading)
        {
            if (!anchored || !Supported(type)) return null;
            foreach (var site in Sites)
                if (PortAccess.Moored(true, x - site.MoorX(type), z - site.MoorZ(type), heading) &&
                    CanOccupy(type, x, z, heading)) return site;
            return null;
        }

        private static bool Supported(string id) => id == FishingBoat.FishingType || id == FishingBoat.SloopType;

        // 船首为正，艉向偏置以正数给出。单桅船的水面投影含舵和每侧 5 厘米护舷，
        // 纵向范围 [−7.55,+7.05]，水面以上的斜桅不进入此包络。
        internal static (double length, double beam, double aft) Waterline(string type) => type switch
        {
            FishingBoat.FishingType => (IslandSite.HalfLength, IslandSite.HalfBeam, 0d),
            FishingBoat.SloopType => (7.30, 2.15, .25),
            _ => throw new ArgumentException("未知的实船水面包络", nameof(type))
        };

        /// <summary>旧渔船的船位回调，保留签名及原港边界。</summary>
        public static bool CanOccupy(double x, double z, double heading)
            => CanOccupy(FishingBoat.FishingType, x, z, heading);

        /// <summary>按实际船体包络检查候选位置。拒绝未知船型、非法位置和方向。</summary>
        public static bool CanOccupy(string shipTypeId, double x, double z, double heading)
        {
            if (!Supported(shipTypeId) || !(Math.Abs(x) <= 1e6 && Math.Abs(z) <= 1e6 && heading >= 0 && heading < 360))
                return false;
            return Obstruction(shipTypeId, x, z, heading, false) == null;
        }

        /// <summary>旧渔船是否与新岛岸线冲突，保留原兼容性判定。</summary>
        public static IslandSite ExpansionConflict(double x, double z, double heading)
            => ExpansionConflict(FishingBoat.FishingType, x, z, heading);

        /// <summary>只报告新增岛岸、栈桥或斜坡的占用，不能代替全图 CanOccupy 校验。</summary>
        public static IslandSite ExpansionConflict(string shipTypeId, double x, double z, double heading)
        {
            if (!Supported(shipTypeId) || !(Math.Abs(x) <= 1e6 && Math.Abs(z) <= 1e6 && heading >= 0 && heading < 360))
                return null;
            return Obstruction(shipTypeId, x, z, heading, true);
        }

        private static IslandSite Obstruction(string type, double x, double z, double heading, bool additionsOnly)
        {
            double radians = heading * Math.PI / 180;
            double s = Math.Sin(radians), c = Math.Cos(radians);
            bool legacy = type == FishingBoat.FishingType;
            var (length, beam, aft) = Waterline(type);
            if (!legacy)
            {
                x -= aft * s;
                z -= aft * c;
            }
            double halfX = Math.Abs(s) * length + Math.Abs(c) * beam + 1e-9;
            double halfZ = Math.Abs(c) * length + Math.Abs(s) * beam + 1e-9;
            foreach (var site in Sites)
                if ((!additionsOnly || site != Town) && site.Blocks(x, z, s, c, halfX, halfZ, length, beam, legacy))
                    return site;
            return null;
        }
    }
}
