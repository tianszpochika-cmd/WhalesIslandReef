using System;
using System.Collections.Generic;
using Whalebone.Systems.Navigation;

namespace Whalebone.Systems.Survival
{
    /// <summary>区分未保存配给记录、记录尚不足一轮和可复核的历史。</summary>
    public enum RationHistoryStatus { NoHistory, AwaitingMeal, Ready }

    /// <summary>整船已完成配给轮次的只读观察。没有个人摄入、疾病、药品或奖励结论。</summary>
    public sealed class RationSummary
    {
        /// <summary>未启用记录时不能把零值解释成没有进食。</summary>
        public RationHistoryStatus Status { get; }
        /// <summary>本次展示窗口，按游戏时刻由早到晚排列，最多三轮。</summary>
        public IReadOnlyList<RationRound> Rounds { get; }
        /// <summary>自这份配给记录起点以来完成的轮次，可能多于展示数量。</summary>
        public long TotalRounds { get; }
        /// <summary>最近几轮当时的应配份数之和，含船长，按每餐实际人数计算。</summary>
        public int PortionsDue { get; }
        /// <summary>展示窗口内实际发餐的鲜食份数，含该步直接补足欠额的鲜果或现做餐。</summary>
        public int FreshServed { get; }
        /// <summary>窗口内另行补足旧欠额的鲜食份数，不重复算作正餐。</summary>
        public int LateFresh { get; }
        /// <summary>发餐时鲜食份额覆盖整船的轮数。</summary>
        public int FullFreshRounds { get; }
        /// <summary>窗口内易腐食物报损份数。不能由此区分鱼和水果。</summary>
        public long Spoiled { get; }
        /// <summary>现场时钟已到下一轮但尚未提交。此时不预测下一轮的分配。</summary>
        public bool Pending { get; }

        internal RationSummary(SupplyState stores, string world, string ship, int seed,
            WeatherModel model, bool pending)
        {
            Pending = pending;
            TotalRounds = stores == null ? 0 : (stores.Tick - stores.Origin) / SupplyRules.FoodInterval;
            Status = stores == null ? RationHistoryStatus.NoHistory :
                TotalRounds == 0 ? RationHistoryStatus.AwaitingMeal : RationHistoryStatus.Ready;
            var entries = new RationRound[(int)Math.Min(3L, TotalRounds)];
            for (int i = 0; i < entries.Length; ++i)
            {
                checked
                {
                    long number = TotalRounds - entries.Length + i + 1;
                    long close = stores.Origin + number * SupplyRules.FoodInterval;
                    var meal = stores.InspectRound(world, ship, seed, model, close);
                    entries[i] = meal;
                    PortionsDue += meal.People;
                    FreshServed += meal.FreshServed;
                    LateFresh += meal.LateFresh;
                    FullFreshRounds += meal.FullFresh ? 1 : 0;
                    Spoiled += meal.Spoiled;
                }
            }
            Rounds = Array.AsReadOnly(entries);
        }
    }
}
