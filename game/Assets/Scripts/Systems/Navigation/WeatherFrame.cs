namespace Whalebone.Systems.Navigation
{
    /// <summary>天气类别只负责名称和图标。实际效果应读取渐变后的风、降水和能见度。</summary>
    public enum WeatherKind { Clear = 0, Rain = 1, Gale = 2, Cloudy = 3, Fog = 4 }

    /// <summary>缺少模型号的旧世界沿用原三型天气与无潮流海面。</summary>
    public enum WeatherModel { Legacy = 0, Coastal = 1 }

    /// <summary>给船舶、海面与表现层的时刻快照。数值只由 WeatherClock 产生。</summary>
    public readonly struct WeatherFrame
    {
        /// <summary>世界种子。</summary>
        public int Seed { get; }
        /// <summary>启动以来的物理步序号。</summary>
        public long Tick { get; }
        /// <summary>从开局日算起，第一天为 0。</summary>
        public long Day { get; }
        /// <summary>当地时刻，0 到 24 小时。</summary>
        public double Hour { get; }
        /// <summary>日照比例，夜间为 0。</summary>
        public double Daylight { get; }
        /// <summary>当前占主导的天气类型。</summary>
        public WeatherKind Kind { get; }
        /// <summary>风吹向，北为 0°，东为 90°。</summary>
        public double WindBearing { get; }
        /// <summary>风速，米每秒。</summary>
        public double WindSpeed { get; }
        /// <summary>正东向分量，米每秒。</summary>
        public double WindEast { get; }
        /// <summary>正北向分量，米每秒。</summary>
        public double WindNorth { get; }
        /// <summary>水平能见距离，米。</summary>
        public double Visibility { get; }
        /// <summary>降水比例，0 到 1。</summary>
        public double Rain { get; }

        /// <summary>恢复同一世界时必须使用同一模型。</summary>
        public WeatherModel Model { get; }
        /// <summary>云量和雾的混合权重，范围 0–1。两者均不能作为降雨或日照时刻的判据。</summary>
        public double CloudCover { get; }
        public double Fog { get; }
        /// <summary>潮位相对平均海面，米。TideRate 按物理秒求导。</summary>
        public double Tide { get; }
        public double TideRate { get; }

        internal double WindAcceleration { get; }
        internal double PrevailingBearing { get; }

        internal WeatherFrame(int seed, long tick, WeatherKind kind, double windOffset,
            double speed, double acceleration, double visibility, double rain,
            WeatherModel model = WeatherModel.Legacy, double cloudCover = 0, double fog = 0)
        {
            Seed = seed;
            Tick = tick;
            const int dayTicks = WeatherClock.TicksPerSecond * 1200;
            long local = tick % dayTicks + dayTicks / 3;
            Day = tick / dayTicks + local / dayTicks;
            Hour = (local % dayTicks) * (24.0 / dayTicks);
            Daylight = Hour > 6 && Hour < 18 ? System.Math.Sin((Hour - 6) * System.Math.PI / 12) : 0;
            Kind = kind;
            PrevailingBearing = (seed % 360 + 360) % 360;
            WindBearing = (PrevailingBearing + windOffset + 360) % 360;
            double radians = WindBearing * (System.Math.PI / 180);
            WindSpeed = speed;
            WindEast = speed * System.Math.Sin(radians);
            WindNorth = speed * System.Math.Cos(radians);
            WindAcceleration = acceleration;
            Visibility = visibility;
            Rain = rain;
            Model = model;
            CloudCover = model == WeatherModel.Coastal ? cloudCover : rain;
            Fog = fog;
            (Tide, TideRate) = model == WeatherModel.Coastal ? CoastalWater.TideAt(seed, tick) : (0d, 0d);
        }
    }
}
