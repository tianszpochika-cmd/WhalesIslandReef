using System;
using Whalebone.Systems.Navigation;

namespace Whalebone.Systems.Ecology
{
    /// <summary>三岛首批八种动物。种类和小组内序号一起标识同一个可见个体。</summary>
    public enum AnimalKind { Humpback, Bottlenose, ReefShark, GreenTurtle, Manta, Iguana, Macaw, HermitCrab }

    /// <summary>瞬时行为提示。觅食、调查和筑巢都不产生资源或奖励。</summary>
    public enum AnimalAction
    {
        Migrate, Surface, Escort, Dive, Patrol, Approach, Investigate, Flee,
        Forage, Nest, Leap, Bask, Alert, Shelter, Landward, Return, Perch
    }

    /// <summary>水中、陆地或飞行，决定表现层如何确定垂直位置。</summary>
    public enum AnimalMedium { Water, Ground, Air }

    /// <summary>已发生的外部线索。调用方仅传入本世界实际确认过的观测，不从捕捞或战斗文本推断。</summary>
    public readonly struct AnimalCue
    {
        private readonly int seed;
        private readonly WeatherModel model;
        private readonly bool valid;
        internal readonly long Tick;
        internal readonly double X, Z;

        /// <summary>使用观测发生时的天气帧。重新采样时必须保持原发生步不变。</summary>
        public AnimalCue(WeatherFrame when, double x, double z)
        {
            if (!FaunaView.Valid(when, x, z)) throw new ArgumentException("动物线索缺少有效时空来源");
            valid = true;
            seed = when.Seed;
            model = when.Model;
            Tick = when.Tick;
            X = x;
            Z = z;
        }

        internal bool Active(WeatherFrame now, int duration) => valid && seed == now.Seed && model == now.Model &&
            Tick <= now.Tick && now.Tick - Tick < duration;
    }

    /// <summary>同一步的只读观察输入。仅摘取船体所需数值，不持有可变船舶或存档引用。</summary>
    public readonly struct FaunaView
    {
        internal readonly WeatherFrame Weather;
        internal readonly SeaSampler Sea;
        internal readonly Func<double, double, double?> DepthAt;
        internal readonly double X, Z, BoatX, BoatZ, Heading, Speed;
        internal readonly bool Underway, HasVessel, Sloop;
        // 单桅船从船中到艉舵 7.55 米，半宽 2.15 米，另留满载横倾的投影余量。
        internal double VesselRadius => Sloop ? 8.2 : 2.8;
        internal readonly double KeelFloor;
        internal readonly AnimalCue Blood, Danger;

        /// <summary>观察者坐标为世界 XZ 米。可选水深来自静水海床查询，未提供时保持未知。</summary>
        public FaunaView(WeatherFrame weather, SeaSampler sea, double observerX, double observerZ,
            FishingBoat vessel = null, AnimalCue blood = default, AnimalCue danger = default,
            Func<double, double, double?> depthAt = null)
        {
            if (!Valid(weather, observerX, observerZ)) throw new ArgumentException("无效的动物观察位置或时刻");
            if (vessel != null && vessel.LastTick != weather.Tick && !(weather.Tick == 0 && vessel.LastTick == -1))
                throw new ArgumentException("船只与观察时钟不同步", nameof(vessel));
            Weather = weather;
            Sea = sea ?? throw new ArgumentNullException(nameof(sea));
            DepthAt = depthAt;
            X = observerX;
            Z = observerZ;
            BoatX = vessel?.X ?? 0;
            BoatZ = vessel?.Z ?? 0;
            Heading = vessel?.Heading ?? 0;
            Speed = vessel?.Speed ?? 0;
            HasVessel = vessel != null;
            Sloop = vessel?.ShipTypeId == "sloop";
            Underway = HasVessel && !vessel.IsAnchored && !vessel.IsGrounded && Speed >= .9;
            // 即使锚泊或低速也占据水下空间。取静水和实际升沉中较低的船根，
            // 保守扣除装载后吃水以及两个倾角同时造成的低舷下沉量。
            const double rad = Math.PI / 180;
            KeelFloor = !HasVessel ? 0 : Math.Min(SeaSampler.MeanLevel, vessel.Height) - vessel.Draft
                - (Sloop ? 7.55 : IslandSite.HalfLength) * Math.Abs(Math.Sin(vessel.Pitch * rad))
                - (Sloop ? 2.15 : IslandSite.HalfBeam) * Math.Abs(Math.Sin(vessel.Roll * rad));
            Blood = blood;
            Danger = danger;
        }

        internal static bool Valid(WeatherFrame frame, double x, double z)
            => frame.Tick >= 0 && frame.Visibility > 0 && frame.WindSpeed >= 0 && frame.WindSpeed <= 40 &&
               Math.Abs(x) <= 1e6 && Math.Abs(z) <= 1e6;
    }

    /// <summary>某一步的空间和动作提示。没有背包、战利品、伤害或领取接口。</summary>
    public readonly struct AnimalPose
    {
        /// <summary>世界内的稳定槽号。重复采样应更新同一实例，不按帧新建实例。</summary>
        public int Track { get; }
        /// <summary>对应的展示物种。</summary>
        public AnimalKind Kind { get; }
        /// <summary>表现层使用的体长试值，米。鲸群尾部为较小个体。</summary>
        public double Length => Kind switch
        {
            AnimalKind.Humpback => Track == 2 ? 9 : 11,
            AnimalKind.Bottlenose => 2.5,
            AnimalKind.ReefShark => 2.4,
            AnimalKind.GreenTurtle => 1,
            AnimalKind.Manta => 2.8,
            AnimalKind.Iguana => 1.1,
            AnimalKind.Macaw => .73,
            _ => .09
        };
        /// <summary>此刻应表现的行为。</summary>
        public AnimalAction Action { get; }
        /// <summary>用于选择模型贴地或水面适配方式。</summary>
        public AnimalMedium Medium { get; }
        /// <summary>世界东向位置，米。</summary>
        public double X { get; }
        /// <summary>水中和飞行使用世界高度。陆地需要场景实际射线贴地，留空。</summary>
        public double? Y { get; }
        /// <summary>世界北向位置，米。</summary>
        public double Z { get; }
        /// <summary>朝向角，北为零度，顺时针增加。</summary>
        public double Heading { get; }
        /// <summary>水中个体躯干中轴相对当前波面的有符号高度，米。陆生与飞行时为零。</summary>
        public double SurfaceOffset { get; }
        /// <summary>摆尾周期的归一相位，范围为左闭右开的 0 至 1，供表现层插值。</summary>
        public double StrokePhase { get; }
        /// <summary>躯干纵倾角，度，正值表示抬头。</summary>
        public double Pitch { get; }
        /// <summary>当前点是否有真实水深输入。未知水深不能用于航行判定。</summary>
        public bool DepthKnown { get; }

        internal AnimalPose(AnimalKind kind, int member, AnimalAction action, AnimalMedium medium,
            double x, double? y, double z, double heading, bool depthKnown = false,
            double surfaceOffset = 0, double strokePhase = 0, double pitch = 0)
        {
            Track = (int)kind * 10 + member;
            Kind = kind;
            Action = action;
            Medium = medium;
            X = x;
            Y = y;
            Z = z;
            Heading = (heading % 360 + 360) % 360;
            DepthKnown = depthKnown;
            SurfaceOffset = surfaceOffset;
            StrokePhase = strokePhase;
            Pitch = pitch;
        }
    }
}
