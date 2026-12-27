using System;

namespace Whalebone.Systems.Navigation
{
    /// <summary>平水和局部叠加波共用同一采样入口，采样本身不推进时钟。</summary>
    public sealed class SeaSampler
    {
        /// <summary>与初始港口的静态水面一致，单位米。</summary>
        public const double MeanLevel = -.02;
        private readonly bool waves;

        /// <summary>传 false 可关闭波动，以复测静水与载重。</summary>
        public SeaSampler(bool waves = true)
        {
            this.waves = waves;
        }

        /// <summary>
        /// 输入东、北坐标、同一物理步的天气帧和可选的局部环境。
        /// 沿岸版自动应用潮位与流场。显式潮位和流速为额外偏移量，平均水深相对静水测量。
        /// </summary>
        public SeaSample Sample(double x, double z, WeatherFrame weather, double tide = 0,
            double currentEast = 0, double currentNorth = 0, double? meanDepth = null)
        {
            if (weather.Model == WeatherModel.Coastal)
            {
                var coastal = CoastalWater.At(x, z, weather);
                if (coastal.IsFallback || !(Math.Abs(tide) <= 100 &&
                    Math.Abs(currentEast) <= 100 && Math.Abs(currentNorth) <= 100))
                    return new SeaSample(MeanLevel, 0, 0, 0, 0, 0, null, true);
                tide += coastal.Tide;
                currentEast += coastal.CurrentEast;
                currentNorth += coastal.CurrentNorth;
            }
            return SampleResolved(x, z, weather, tide, currentEast, currentNorth, meanDepth);
        }

        // 船体已解析船根流速与全局潮位，避免五点吃水探测时重复施加。
        internal SeaSample SampleResolved(double x, double z, WeatherFrame weather, double tide,
            double currentEast, double currentNorth, double? meanDepth)
        {
            // 白名单同时排除非有限数、意外传入的默认帧和局部试验域外的坐标。
            if (!(weather.Visibility > 0 && Math.Abs(x) <= 1e6 && Math.Abs(z) <= 1e6
                && Math.Abs(tide) <= 100 && Math.Abs(currentEast) <= 100 && Math.Abs(currentNorth) <= 100
                && (!meanDepth.HasValue || (meanDepth >= 0 && meanDepth <= 1e6))))
                return new SeaSample(MeanLevel, 0, 0, 0, 0, 0, null, true);

            double offset = tide, dx = 0, dz = 0, vertical = weather.TideRate;
            if (waves)
            {
                AddWave(195, 0, .55, 0);
                AddWave(110, 32, .30, 1.37);
                AddWave(48, -48, .15, 3.11);
            }
            double? depth = meanDepth.HasValue ? Math.Max(0, meanDepth.Value + offset) : (double?)null;
            return new SeaSample(MeanLevel + offset, dx, dz, vertical, currentEast, currentNorth, depth, false);

            void AddWave(int periodTicks, double relativeBearing, double weight, double phase)
            {
                const double tau = 2 * Math.PI;
                double angle = (weather.PrevailingBearing + relativeBearing) * (Math.PI / 180);
                double east = Math.Sin(angle), north = Math.Cos(angle);
                double omega = tau * WeatherClock.TicksPerSecond / periodTicks;
                double k = omega * omega / 9.81;
                // 先按周期取模，避免数百小时后相位因浮点累加漂移。
                double theta = k * (x * east + z * north) + phase - tau * (weather.Tick % periodTicks) / periodTicks;
                double sine = Math.Sin(theta), cosine = Math.Cos(theta);
                double amplitude = .008 * weight * weather.WindSpeed;
                offset += amplitude * sine;
                dx += amplitude * cosine * k * east;
                dz += amplitude * cosine * k * north;
                // 风速平滑变化时，振幅的导数也会影响水面垂向速度。
                vertical += .008 * weight * weather.WindAcceleration * sine - omega * amplitude * cosine;
            }
        }
    }
}
