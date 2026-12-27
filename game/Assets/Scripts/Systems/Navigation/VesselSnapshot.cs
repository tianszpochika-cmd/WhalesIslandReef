using System;
using System.Collections.Generic;

namespace Whalebone.Systems.Navigation
{
    /// <summary>实船单步状态的只读快照。时钟及世界种子由外层保存并校对。</summary>
    public sealed class VesselSnapshot
    {
        private readonly Dictionary<string, object> fields;

        /// <summary>v1 只对应原小渔船；v2 必须显式标记单桅纵帆船。</summary>
        public string ShipTypeId => fields.TryGetValue("shipTypeId", out var id) ? (string)id : FishingBoat.FishingType;
        /// <summary>是否已抛锚。泊位授权还要核对位置、方向与净空。</summary>
        public bool IsAnchored => (bool)fields["anchored"];
        /// <summary>触底不能视为合法停靠。</summary>
        public bool IsGrounded => (bool)fields["grounded"];
        /// <summary>快照所记录的实船货载，千克。</summary>
        public double CargoMass => (double)fields["cargo"];
        /// <summary>最后一次消费的物理步，−1 表示尚未推进。</summary>
        public long LastTick => (long)fields["lastTick"];
        /// <summary>船中东向位置，米。</summary>
        public double X => (double)fields["x"];
        /// <summary>船中北向位置，米。</summary>
        public double Z => (double)fields["z"];
        /// <summary>设计水线原点的世界高度，米。</summary>
        public double Height => (double)fields["height"];
        /// <summary>航向，度。</summary>
        public double Heading => (double)fields["heading"];
        /// <summary>纵倾，度。</summary>
        public double Pitch => (double)fields["pitch"];
        /// <summary>横倾，度。</summary>
        public double Roll => (double)fields["roll"];

        private VesselSnapshot(Dictionary<string, object> validated) => fields = validated;

        /// <summary>返回独立的基本类型字段副本，调用方不能改动原快照。</summary>
        public Dictionary<string, object> ToFields() => new Dictionary<string, object>(fields);

        /// <summary>先校验全部版本、类型、范围及关联，再发布快照。非法快照抛 FormatException。</summary>
        public static VesselSnapshot FromFields(Dictionary<string, object> data)
        {
            if (data == null) throw new FormatException("缺少船只快照");
            var d = new Dictionary<string, object>(data, StringComparer.Ordinal);
            long Integer(string key)
            {
                if (d.TryGetValue(key, out object value) && value is long n) return n;
                throw new FormatException("船只快照整数缺失或类型错误 " + key);
            }
            bool Flag(string key)
            {
                if (d.TryGetValue(key, out object value) && value is bool b) return b;
                throw new FormatException("船只快照标记缺失或类型错误 " + key);
            }
            double Number(string key, double low, double high)
            {
                d.TryGetValue(key, out object value);
                // JSON 无小数位时会被解析为长整数，只有连续量允许归一成 double。
                double n = value is long i ? i : value is double real ? real : double.NaN;
                if (!(n >= low && n <= high)) throw new FormatException("船只快照数值无效 " + key);
                d[key] = n;
                return n;
            }

            long version = Integer("version");
            HullDesign hull = null;
            if (version == 2)
            {
                if (!d.TryGetValue("shipTypeId", out var id) || !(id is string type) || type != FishingBoat.SloopType)
                    throw new FormatException("新版船只快照船型不符");
                hull = HullDesign.Find(type) ?? throw new FormatException("缺少船型参数");
            }
            else if (version != 1 || d.ContainsKey("shipTypeId")) throw new FormatException("不支持的船只快照版本");
            if (d.Count != (version == 1 ? 21 : 22) || Integer("lastTick") < -1)
                throw new FormatException("船只快照结构或步序错误");
            long helm = Integer("helm");
            if (helm < 0 || helm > (long)HelmSource.Crew) throw new FormatException("舵权无效");
            Number("x", -1e6, 1e6);
            Number("z", -1e6, 1e6);
            Number("height", -6, 6);
            if (Number("heading", 0, 360) == 360) throw new FormatException("航向越界");
            Number("pitch", -30, 30);
            Number("roll", -30, 30);
            double east = Number("east", -100, 100);
            double north = Number("north", -100, 100);
            Number("vertical", -50, 50);
            double turnLimit = hull == null ? 34 : 34 * (hull.TurnRating / 6);
            double rate = Number("yawRate", -turnLimit, turnLimit);
            double rudder = Number("rudder", -1, 1);
            Number("sail", 0, 1);
            Number("trim", 0, 90);
            Number("cargo", 0, hull?.CargoLimitKg ?? FishingBoat.CargoLimit);
            Flag("autoTrim");
            Flag("depthKnown");
            bool anchored = Flag("anchored"), grounded = Flag("grounded");
            if ((anchored || grounded) && (east != 0 || north != 0 || rate != 0))
                throw new FormatException("受限船只不能保留水平速度");
            if (helm == (long)HelmSource.None && rudder != 0)
                throw new FormatException("无舵权时舵量应归零");
            return new VesselSnapshot(d);
        }
    }
}
