using Whalebone.Systems.Navigation;

namespace Whalebone.Systems.Economy
{
    /// <summary>计价依据，供柜台本地化。与表现层的 WeatherKind 图标相互独立。</summary>
    public enum MarketCondition { Normal = 0, Rain = 1, LowVisibility = 2, HighWind = 3 }

    /// <summary>只读的货价扰动。基于原始天气观测，不接收外部指定的价格或系数。</summary>
    public sealed class MarketWeather
    {
        // 已写入流水的历史口径。更改阈值、顺序或系数时增加来源版本。
        internal const string Source = "trade-weather-v1";
        internal int Seed { get; }
        internal WeatherModel Model { get; }

        /// <summary>这一档的原因，取最强的一项，不叠加。</summary>
        public MarketCondition Condition { get; }
        /// <summary>在原有逐件取整之前使用的倍率，10000 表示原价。</summary>
        public int BasisPoints { get; }

        internal MarketWeather(int seed, long tick, WeatherModel model)
        {
            Seed = seed;
            Model = model;
            var frame = new WeatherClock(seed, tick, model).Current;
            // 取渐变后的风速、能见度、雨量。微小变化不使确认中的报价每帧失效。
            if (frame.WindSpeed >= 12) (Condition, BasisPoints) = (MarketCondition.HighWind, 11200);
            else if (frame.Visibility <= 500) (Condition, BasisPoints) = (MarketCondition.LowVisibility, 10800);
            else if (frame.Rain >= .65) (Condition, BasisPoints) = (MarketCondition.Rain, 10400);
            else (Condition, BasisPoints) = (MarketCondition.Normal, 10000);
        }

        /// <summary>只比较本单所依赖的气象档与来源身份。订单、库存、时限仍需另行核验。</summary>
        public bool SameBand(MarketWeather other) => other != null && Seed == other.Seed &&
            Model == other.Model && Condition == other.Condition && BasisPoints == other.BasisPoints;

        internal static bool Match(MarketWeather a, MarketWeather b) => a == null ? b == null : a.SameBand(b);
    }
}
