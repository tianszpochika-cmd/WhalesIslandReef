using System;
using System.Collections.Generic;

namespace Whalebone.Systems.Navigation
{
    /// <summary>小艇子记录。母船坐标只用来核对同一帧的实际母船，不能用本记录重建或移动母船。</summary>
    public sealed class SkiffSnapshot
    {
        private readonly Dictionary<string, object> data;
        public string CaptainId => (string)data["captain"];
        public string ShipId => (string)data["ship"];
        public string SiteId => (string)data["site"];
        public int Seed => (int)(long)data["seed"];
        public WeatherModel Model => (WeatherModel)(long)data["model"];
        public long Tick => (long)data["tick"];
        public SkiffMode Mode => (SkiffMode)(long)data["mode"];
        public SkiffSide Side => (SkiffSide)(long)data["side"];
        public bool East => (bool)data["eastEnd"];
        public bool TowardBow => (bool)data["towardBow"];
        public SkiffPoint Mother => new SkiffPoint((double)data["motherX"], (double)data["motherZ"], (double)data["motherHeading"]);
        public SkiffPoint Boat => new SkiffPoint((double)data["x"], (double)data["z"], (double)data["heading"]);
        public double VelocityEast => (double)data["vx"];
        public double VelocityNorth => (double)data["vz"];
        public double YawRate => (double)data["yawRate"];
        public SkiffFoot? ShoreFoot => Mode != SkiffMode.Ashore ? (SkiffFoot?)null :
            new SkiffFoot(CaptainId, SkiffSurface.Shore, (double)data["footX"], (double)data["footY"],
                (double)data["footZ"], (double)data["footYaw"]);

        private SkiffSnapshot(Dictionary<string, object> fields) { data = fields; }
        public Dictionary<string, object> ToFields() => new Dictionary<string, object>(data, StringComparer.Ordinal);

        public static SkiffSnapshot FromFields(IDictionary<string, object> fields)
        {
            if (fields == null) throw new FormatException("小艇记录缺失");
            var d = new Dictionary<string, object>(fields, StringComparer.Ordinal);
            long Integer(string key) => d.TryGetValue(key, out object value) && value is long n ? n :
                throw new FormatException("小艇整数字段损坏 " + key);
            double Number(string key, double limit)
            {
                if (!d.TryGetValue(key, out object value)) throw new FormatException("缺少小艇字段 " + key);
                double n = value is long i ? i : value is double real ? real : double.NaN;
                if (!(Math.Abs(n) <= limit)) throw new FormatException("小艇数值越界 " + key);
                d[key] = n;
                return n;
            }
            void Id(string key)
            {
                if (!d.TryGetValue(key, out object value) || !(value is string text) || string.IsNullOrWhiteSpace(text))
                    throw new FormatException("小艇归属字段缺失 " + key);
            }
            void Angle(string key)
            {
                double value = Number(key, 360);
                if (value < 0 || value >= 360) throw new FormatException("角度越界 " + key);
            }
            Id("captain");
            Id("ship");
            Id("site");
            long mode = Integer("mode");
            long model = Integer("model");
            if (Integer("version") != 1 || Integer("tick") < 0 || Integer("tick") == long.MaxValue ||
                (mode != (long)SkiffMode.Rowing && mode != (long)SkiffMode.Ashore) ||
                (model != (long)WeatherModel.Coastal && model != (long)WeatherModel.Legacy) ||
                Integer("seed") < int.MinValue || Integer("seed") > int.MaxValue ||
                (Integer("side") != 1 && Integer("side") != -1) || IslandChart.Find((string)d["site"]) == null ||
                !d.TryGetValue("eastEnd", out var east) || !(east is bool) ||
                !d.TryGetValue("towardBow", out var bow) || !(bow is bool))
                throw new FormatException("小艇身份、版本、时钟或泊位不符");
            Number("motherX", 1e6);
            Number("motherZ", 1e6);
            Angle("motherHeading");
            Number("x", 1e6);
            Number("z", 1e6);
            Angle("heading");
            double vx = Number("vx", 3), vz = Number("vz", 3);
            double yawRate = Number("yawRate", 55);
            if (vx * vx + vz * vz > 9) throw new FormatException("小艇速度异常");
            bool ashore = mode == (long)SkiffMode.Ashore;
            if (d.Count != (ashore ? 24 : 20)) throw new FormatException("未知小艇字段");
            if (ashore)
            {
                if (vx != 0 || vz != 0 || yawRate != 0) throw new FormatException("系缆小艇不能继续行进");
                double px = Number("footX", 1e6), pz = Number("footZ", 1e6);
                if (Number("footY", 16) < .06 || IslandChart.ShoreAt(px, pz)?.Id != (string)d["site"])
                    throw new FormatException("船长岸点不属于本岛");
                Angle("footYaw");
            }
            return new SkiffSnapshot(d);
        }
    }

    public sealed partial class SkiffSession
    {
        /// <summary>收艇后返回 null，沿用原版主船快照。划艇时船长必须在唯一座位，上岸时提供实际世界脚底。</summary>
        public SkiffSnapshot Capture(SkiffFoot? shoreFoot = null)
        {
            if (Mode == SkiffMode.Stowed) return null;
            if (!OwnThread || busy || !Secured || !Synchronized || clock.Tick != Tick)
                throw new InvalidOperationException("母船和小艇不是同一物理步");
            if ((Mode == SkiffMode.Ashore) != shoreFoot.HasValue ||
                shoreFoot.HasValue && (!shoreFoot.Value.Valid || shoreFoot.Value.Surface != SkiffSurface.Shore ||
                    shoreFoot.Value.CaptainId != captainId))
                throw new InvalidOperationException("船长所属参照系不符");
            var d = new Dictionary<string, object>
            {
                ["version"] = 1L, ["tick"] = Tick, ["seed"] = (long)clock.Seed, ["model"] = (long)clock.Model,
                ["mode"] = (long)Mode, ["captain"] = captainId, ["ship"] = shipId, ["site"] = Route.Site.Id,
                ["side"] = (long)Route.Side, ["eastEnd"] = Route.EastPier,
                ["towardBow"] = Math.Cos((Route.Mother.Water.Heading - originHeading) * SkiffWater.Rad) > 0,
                ["motherX"] = originX, ["motherZ"] = originZ, ["motherHeading"] = originHeading,
                ["x"] = X, ["z"] = Z, ["heading"] = Heading, ["vx"] = VelocityEast,
                ["vz"] = VelocityNorth, ["yawRate"] = YawRate
            };
            if (shoreFoot.HasValue)
            {
                d.Add("footX", shoreFoot.Value.X);
                d.Add("footY", shoreFoot.Value.Y);
                d.Add("footZ", shoreFoot.Value.Z);
                d.Add("footYaw", shoreFoot.Value.Yaw);
            }
            return SkiffSnapshot.FromFields(d);
        }

        /// <summary>先按船舶系统实际快照恢复母船，随后再核对小艇和岛岸。失败不移动任何一方。</summary>
        public static SkiffSession Restore(SkiffSnapshot saved, string captainId, string shipId, FishingBoat mother,
            WeatherClock clock, SeaSampler sea, Func<SkiffGate, bool> canCross, Func<double, double, double?> depthAt = null)
        {
            if (saved == null) throw new ArgumentNullException(nameof(saved));
            var result = new SkiffSession(captainId, shipId, mother, clock, sea, canCross, depthAt);
            var site = IslandChart.Find(saved.SiteId);
            if (saved.CaptainId != captainId || saved.ShipId != shipId || saved.Seed != clock.Seed ||
                saved.Model != clock.Model || saved.Tick != clock.Tick || !result.Synchronized ||
                saved.Mother.X != mother.X || saved.Mother.Z != mother.Z || saved.Mother.Heading != mother.Heading ||
                !SkiffWater.InBasin(mother, site) || !SkiffWater.Within(mother, saved.Boat.X, saved.Boat.Z) ||
                !SkiffWater.Clear(mother, site, saved.Boat.X, saved.Boat.Z, saved.Boat.Heading))
                throw new FormatException("船只、时钟、位置或归属不匹配");
            result.originX = saved.Mother.X;
            result.originZ = saved.Mother.Z;
            result.originHeading = saved.Mother.Heading;
            if (!result.Secured || !result.Water(saved.Boat, out var sample))
                throw new FormatException("母船不再停稳或该水面不可用");
            var route = SkiffWater.Plan(captainId, mother, site, saved.Side, saved.East, saved.TowardBow ? 1 : -1, canCross);
            if (route == null || saved.Mode == SkiffMode.Ashore &&
                (route.Pier.Water.Distance(saved.Boat.X, saved.Boat.Z) > .32 ||
                 SkiffWater.Parallel(saved.Boat.Heading, route.Pier.Water.Heading) > 13))
                throw new FormatException("无法确认原岸点和系泊位置");
            if (!result.Secured || !result.Synchronized || saved.Tick != clock.Tick || !result.Claim())
                throw new InvalidOperationException("母船已经绑定小艇或保存现场已改变");
            result.Route = route;
            result.Mode = saved.Mode;
            result.Tick = saved.Tick;
            result.X = saved.Boat.X;
            result.Z = saved.Boat.Z;
            result.Heading = saved.Boat.Heading;
            result.VelocityEast = saved.VelocityEast;
            result.VelocityNorth = saved.VelocityNorth;
            result.YawRate = saved.YawRate;
            result.Float(sample);
            return result;
        }
    }
}
