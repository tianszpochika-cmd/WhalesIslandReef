using System;

namespace Whalebone.Systems.Navigation
{
    /// <summary>单一潮位基准与局部潮流。只提供环境输入，不推断水深或决定船能否通行。</summary>
    public readonly struct CoastalWater
    {
        /// <summary>相对平均海平面的潮位，米。</summary>
        public double Tide { get; }
        /// <summary>相对物理秒的潮位变化率，米/秒。</summary>
        public double TideRate { get; }
        /// <summary>局部东向与北向流速，米/秒。</summary>
        public double CurrentEast { get; }
        public double CurrentNorth { get; }
        public bool IsFallback { get; }

        private CoastalWater(WeatherFrame frame, double east, double north, bool invalid)
        {
            Tide = frame.Tide;
            TideRate = frame.TideRate;
            CurrentEast = east;
            CurrentNorth = north;
            IsFallback = invalid;
        }

        // 两个近半日周期的试验参数，非实测水文。游戏日 60000 步，周期先取模再转弧度。
        // 全航区同潮高，避免水面斜率和船只吃水使用不同假设；最大潮差 7 厘米。
        internal static (double tide, double rate) TideAt(int seed, long tick)
        {
            const int first = 30000, second = 31050;
            const double tau = 2 * Math.PI;
            double a = tau * ((tick % first + seed % first) / (double)first);
            double b = tau * ((tick % second + (long)seed * 113 % second) / (double)second);
            double tide = .024 * Math.Sin(a) + .011 * Math.Sin(b);
            double rate = tau * WeatherClock.TicksPerSecond *
                (.024 / first * Math.Cos(a) + .011 / second * Math.Cos(b));
            return (tide, rate);
        }

        /// <summary>位置单位为世界米。泊位与进港操纵区无流，沿岸缓慢起流，外海逐渐衰减。</summary>
        public static CoastalWater At(double x, double z, WeatherFrame frame)
        {
            if (!(frame.Visibility > 0 && Math.Abs(x) <= 1e6 && Math.Abs(z) <= 1e6))
                return new CoastalWater(default, 0, 0, true);
            if (frame.Model != WeatherModel.Coastal) return default;
            double east = 0, north = 0;
            for (int i = 0; i < IslandChart.All.Count; ++i)
            {
                var site = IslandChart.All[i];
                double dx = x - site.CenterX, dz = z - site.CenterZ;
                double squared = dx * dx + dz * dz;
                // 以包络圆保护整座岛和栈桥两侧的转向水域。只施加切向流，不把船直接推向岸心。
                double radius = Math.Max(site.RadiusX, site.RadiusZ);
                if (squared <= (radius + 6) * (radius + 6) ||
                    squared >= (radius + 180) * (radius + 180)) continue;
                double r = Math.Sqrt(squared);
                // 北岸港池与外侧进港操纵区受遮蔽。向南逐渐过渡到无遮蔽岛侧的近岸流。
                double shelter = Smooth((dz / r + .32) / .64);
                double inner = radius + 6 + 94 * shelter;
                if (r <= inner) continue;
                double envelope = Smooth((r - inner) / 37) * Smooth((radius + 180 - r) / 40);
                // 潮流随涨落反转，平潮过零。当前 3 个环带互不重叠，峰值约 0.044 m/s。
                double rate = 120 * frame.TideRate * envelope / r;
                east += dz * rate;
                north -= dx * rate;
            }
            return new CoastalWater(frame, east, north, false);
        }

        private static double Smooth(double t) => t <= 0 ? 0 : t >= 1 ? 1 : t * t * (3 - 2 * t);
    }
}
