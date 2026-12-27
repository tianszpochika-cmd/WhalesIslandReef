using System;

namespace Whalebone.Systems.Navigation
{
    /// <summary>隔离试航。绑定一份载重与船况快照，不提供存档、交易或岗位转移接口。</summary>
    public sealed class VesselTrial
    {
        private readonly FishingBoat body;
        /// <summary>本次固定船况。</summary>
        public HullSurvey Survey { get; }
        /// <summary>当前船中东向位置，米。</summary>
        public double X => body.X;
        /// <summary>当前船中北向位置，米。</summary>
        public double Z => body.Z;
        /// <summary>船艏朝向，北为零度。</summary>
        public double Heading => body.Heading;
        /// <summary>当前对地速度，米每秒。</summary>
        public double Speed => body.Speed;
        /// <summary>偏航角速度，度每秒。</summary>
        public double YawRate => body.YawRate;
        /// <summary>含积水和货载的静态吃水，米。</summary>
        public double Draft => body.Draft;
        /// <summary>船根相对世界基准的高度，米。</summary>
        public double Height => body.Height;
        /// <summary>纵倾角，度。</summary>
        public double Pitch => body.Pitch;
        /// <summary>计入偏舷积水后的横倾角，度。</summary>
        public double Heel => Survey.Heel(body.Roll);
        /// <summary>货物安全风险提示，不结算掉落。</summary>
        public DeckExposure Exposure => Survey.Exposure(body.Roll);
        /// <summary>最近接受的物理步，初始值为 −1。</summary>
        public long LastTick => body.LastTick;

        /// <summary>按给定位置与航向建立独立、处于锚泊状态的试验船。</summary>
        public VesselTrial(HullSurvey survey, double x, double z, double heading)
        {
            Survey = survey ?? throw new ArgumentNullException(nameof(survey));
            body = new FishingBoat(x, z, heading, survey);
        }

        /// <summary>试航始于锚泊，仍通过现有舵权、帆量和起锚校验。</summary>
        public VesselCommandResult Command(VesselCommand instruction, double amount = 0)
            => body.Command(HelmSource.Player, instruction, amount);

        /// <summary>进水和受损先在独立快照估算，试航期间不自动增减。碰撞回调需按本船实际包络提供。</summary>
        public VesselStepResult Step(WeatherFrame frame, SeaSampler sea,
            Func<double, double, double, bool> canOccupy = null, Func<double, double, double?> depthAt = null)
            => body.Step(frame, sea, canOccupy, depthAt);
    }
}
