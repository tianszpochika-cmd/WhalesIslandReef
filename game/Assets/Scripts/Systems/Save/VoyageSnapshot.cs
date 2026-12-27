using System;
using System.Collections.Generic;
using Whalebone.Systems.Navigation;

namespace Whalebone.Systems.Save
{
    /// <summary>一次物理步结束时的一致快照。仅传输状态，不参与物理或天气结算。</summary>
    public sealed class VoyageSnapshot
    {
        private const int OriginalVersion = 1;
        private const int ShoreVersion = 2;
        private const int SkiffVersion = 3;

        /// <summary>离艇时的唯一子记录。Boat 始终是母船，收艇后本字段为空。</summary>
        public SkiffSnapshot Skiff { get; }

        /// <summary>岸上人物所在岛，甲板和掌舵时为空。</summary>
        public string ShoreId { get; }
        /// <summary>通过锚泊、净空与姿态检查的泊位岛 ID。每岛仅有一个北岸泊位。</summary>
        public string BerthId { get; }
        /// <summary>旧海图船位被哪座新岛覆盖。仅标识冲突，不改变船位或天气步。</summary>
        public string ConflictingIslandId { get; }

        /// <summary>天气时钟的原始种子。</summary>
        public int Seed { get; }
        /// <summary>已完成的物理步，按 64 位整数存储。</summary>
        public long Tick { get; }
        /// <summary>船只系统提供的完整只读状态。</summary>
        public VesselSnapshot Boat { get; }
        /// <summary>shore 为岸上，deck 为甲板，helm 为掌舵，skiff 为唯一划艇座位。</summary>
        public string Mode { get; }
        /// <summary>岸上为世界坐标，船上为渔船局部坐标，单位米。</summary>
        public double X { get; }
        /// <summary>同一参照系下的角色高度，单位米。</summary>
        public double Y { get; }
        /// <summary>同一参照系下的前向位置，单位米。</summary>
        public double Z { get; }
        /// <summary>同一参照系下的角色朝向，单位度。</summary>
        public double Yaw { get; }

        /// <summary>仅允许同一时刻的输入。初次物理步前，船只 LastTick 为 −1，天气 Tick 为 0。</summary>
        public VoyageSnapshot(int seed, long tick, VesselSnapshot boat, string mode, double x, double y, double z, double yaw)
            : this(seed, tick, boat, mode, x, y, z, yaw, null) { }

        /// <summary>划艇时四项局部坐标均为零。系缆后使用与艇记录相同的船长世界脚底。</summary>
        public VoyageSnapshot(int seed, long tick, VesselSnapshot boat, string mode, double x, double y,
            double z, double yaw, SkiffSnapshot skiff)
        {
            if (boat == null) throw new ArgumentNullException(nameof(boat));
            if (tick < 0 || tick == long.MaxValue ||
                (tick != boat.LastTick && !(tick == 0 && boat.LastTick == -1)))
                throw new ArgumentOutOfRangeException(nameof(tick), "船体和天气时钟不同步");
            if (skiff != null)
            {
                if (boat.ShipTypeId != "small_fishing" || skiff.Seed != seed || skiff.Tick != tick || skiff.Mother.X != boat.X || skiff.Mother.Z != boat.Z ||
                    skiff.Mother.Heading != boat.Heading || (skiff.Mode == SkiffMode.Rowing
                        ? mode != "skiff" || x != 0 || y != 0 || z != 0 || yaw != 0
                        : mode != "shore" || !(skiff.ShoreFoot is SkiffFoot foot) ||
                          foot.X != x || foot.Y != y || foot.Z != z || foot.Yaw != yaw))
                    throw new ArgumentException("船长、母船或小艇记录不是同一现场");
                Skiff = skiff;
            }
            else if (!(mode is "shore" or "deck" or "helm")) throw new ArgumentException("未知位置模式", nameof(mode));
            // 大船的舵位和甲板超出小渔船的局部范围，不能同时放宽旧船的坐标限制。
            if (boat.ShipTypeId == "sloop" && mode != "shore")
            {
                if (!(x >= -7.05 && x <= 7.05)) throw new ArgumentOutOfRangeException(nameof(x));
                if (!(y >= .88 && y <= 1.65)) throw new ArgumentOutOfRangeException(nameof(y));
                if (!(Math.Abs(z) <= 2.18)) throw new ArgumentOutOfRangeException(nameof(z));
            }
            else
            {
                double radius = mode == "shore" ? 1e6 : 5;
                if (!(Math.Abs(x) <= radius)) throw new ArgumentOutOfRangeException(nameof(x));
                if (!(Math.Abs(y) <= radius)) throw new ArgumentOutOfRangeException(nameof(y));
                if (!(Math.Abs(z) <= radius)) throw new ArgumentOutOfRangeException(nameof(z));
            }
            if (double.IsNaN(yaw) || double.IsInfinity(yaw)) throw new ArgumentOutOfRangeException(nameof(yaw));
            ConflictingIslandId = IslandChart.ExpansionConflict(boat.ShipTypeId, boat.X, boat.Z, boat.Heading)?.Id;
            var fields = boat.ToFields();
            bool moored = (bool)fields["anchored"] && !(bool)fields["grounded"];
            BerthId = IslandChart.MooredAt(boat)?.Id;
            if (Skiff != null && (!moored || (HelmSource)(long)fields["helm"] != HelmSource.None ||
                BerthId != null && BerthId != Skiff.SiteId))
                throw new ArgumentException("离艇期间母船必须原地抛锚且无人持舵");
            if (mode == "shore")
            {
                ShoreId = IslandChart.ShoreAt(x, z)?.Id;
                // v1 可保存初始港岸点与未靠泊的旧船。扩展岛登岸必须有实际同岛泊位。
                if (ShoreId == null || (Skiff != null ? ShoreId != Skiff.SiteId :
                    ShoreId != BerthId && (BerthId != null || ShoreId != PlayerState.StartingPortId)))
                    throw new ArgumentException("岸上位置与已登记岛屿或船只泊位不符");
            }
            Seed = seed;
            Tick = tick;
            Boat = boat;
            Mode = mode;
            X = x;
            Y = y;
            Z = z;
            Yaw = yaw % 360;
            if (Yaw < 0) Yaw += 360;
            if (Yaw >= 360) Yaw = 0;
        }

        internal LocationRef ToLocation() => Mode == "shore"
            ? new LocationRef(ShoreId)
            : new LocationRef { Type = "open_sea", PortId = "", X = (float)(Skiff?.Boat.X ?? Boat.X), Y = (float)(Skiff?.Boat.Z ?? Boat.Z) };

        internal Dictionary<string, object> ToFields()
        {
            // 仍在单岛可表达范围内时沿用 v1。新地点使用显式双标识，旧读档器会停止覆盖。
            bool located = Skiff != null || BerthId != null && BerthId != PlayerState.StartingPortId;
            var fields = new Dictionary<string, object>
            {
                ["version"] = Skiff != null ? SkiffVersion : located ? ShoreVersion : OriginalVersion,
                ["seed"] = Seed, ["tick"] = Tick, ["boat"] = Boat.ToFields(),
                ["mode"] = Mode, ["x"] = X, ["y"] = Y, ["z"] = Z, ["yaw"] = Yaw
            };
            if (located)
            {
                fields.Add("shoreId", ShoreId ?? "");
                fields.Add("berthId", BerthId ?? "");
            }
            if (Skiff != null)
            {
                fields.Add("skiff", Skiff.ToFields());
                fields.Add("skiffCheck", SkiffStore.Stamp(fields));
            }
            return fields;
        }

        internal static VoyageSnapshot FromFields(object raw)
        {
            if (!(raw is Dictionary<string, object> fields)) throw new FormatException("航行快照应为对象");
            int version = SaveJson.GetInt(fields, "version");
            if (version == OriginalVersion)
                SaveJson.RequireFields(fields, "version", "seed", "tick", "boat", "mode", "x", "y", "z", "yaw");
            else if (version == ShoreVersion)
                SaveJson.RequireFields(fields, "version", "seed", "tick", "boat", "mode", "x", "y", "z", "yaw", "shoreId", "berthId");
            else if (version == SkiffVersion)
                SaveJson.RequireFields(fields, "version", "seed", "tick", "boat", "mode", "x", "y", "z", "yaw",
                    "shoreId", "berthId", "skiff", "skiffCheck");
            else throw new FormatException("未知航行版本");
            if (!(fields["tick"] is long tick) || !(fields["boat"] is Dictionary<string, object> boat))
                throw new FormatException("未知航行版本或错误的数据类型");

            double yaw = Number("yaw");
            if (!(yaw >= 0 && yaw < 360)) throw new FormatException("无效的角色朝向");
            var result = new VoyageSnapshot(SaveJson.GetInt(fields, "seed"), tick, VesselSnapshot.FromFields(boat),
                SaveJson.RequiredString(fields, "mode"), Number("x"), Number("y"), Number("z"), yaw,
                version == SkiffVersion ? SkiffSnapshot.FromFields(fields["skiff"] as Dictionary<string, object>) : null);
            if (version == SkiffVersion && SaveJson.RequiredString(fields, "skiffCheck") != (string)result.ToFields()["skiffCheck"])
                throw new FormatException("小艇与航行快照校验失败");
            if (version == OriginalVersion)
            {
                if (result.Mode == "shore" && result.ShoreId != PlayerState.StartingPortId)
                    throw new FormatException("原版存档只允许初始港岸点");
            }
            else if (SaveJson.RequiredString(fields, "shoreId") != (result.ShoreId ?? "") ||
                SaveJson.RequiredString(fields, "berthId") != (result.BerthId ?? "") ||
                result.Skiff == null && result.ShoreId == null && result.BerthId == null)
                throw new FormatException("航行位置与岛屿或泊位标识不一致");
            return result;

            double Number(string key) => fields[key] is double d ? d :
                fields[key] is long n ? n : throw new FormatException("无效的角色坐标");
        }
    }
}
