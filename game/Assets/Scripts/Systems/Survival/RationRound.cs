using System;
using Whalebone.Systems.Navigation;
using static Whalebone.Systems.Survival.SupplyRules;

namespace Whalebone.Systems.Survival
{
    /// <summary>按配给周期复核的整船事实。没有个人分餐记录，不据此宣称某人实际吃过鲜食。</summary>
    public sealed class RationRound
    {
        internal readonly int Seed;
        internal readonly WeatherModel Model;
        internal readonly string World, Ship;

        /// <summary>配给账的原始起点，重建时不随进入场景的时刻改变。</summary>
        public long Origin { get; }
        /// <summary>本次已完成的定时配给步。与航海日的午夜刷新相互独立。</summary>
        public long Tick { get; }
        /// <summary>配给时人数，含船长。之后同一步增补的人员不追溯分餐。</summary>
        public int People { get; }
        /// <summary>本轮实际从鲜果批次扣除的份数，以及同一步直接填补食物缺额的鲜果与现做餐。</summary>
        public int FreshServed { get; }
        /// <summary>上一餐之后、本餐之前，用鲜物直接填补旧欠额的份数，不充作本餐。</summary>
        public int LateFresh { get; }
        /// <summary>本轮配给后仍欠的食物份数。</summary>
        public int FoodDebt { get; }
        /// <summary>本轮结束时仍欠的水份数。</summary>
        public int WaterDebt { get; }
        /// <summary>本轮期间报损的易腐批次数量，包含鱼和果。</summary>
        public long Spoiled { get; }
        /// <summary>所有在餐名额都有可确认的鲜食份额。</summary>
        public bool FullFresh => FreshServed == People;

        internal RationRound(string world, string ship, int seed, WeatherModel model, long origin, long tick,
            int people, int fresh, int lateFresh, int foodDebt, int waterDebt, long spoiled)
        {
            World = world;
            Ship = ship;
            Seed = seed;
            Model = model;
            Origin = origin;
            Tick = tick;
            People = people;
            FreshServed = fresh;
            LateFresh = lateFresh;
            FoodDebt = foodDebt;
            WaterDebt = waterDebt;
            Spoiled = spoiled;
        }
    }

    internal sealed partial class SupplyState
    {
        // 仅从已核验的补给历史重建一餐，不在存档中增加新的计数。应由世界宿主提供同源身份。
        internal RationRound InspectRound(string world, string ship, int seed, WeatherModel model, long tick)
        {
            if (string.IsNullOrWhiteSpace(world) || string.IsNullOrWhiteSpace(ship) ||
                model != WeatherModel.Legacy && model != WeatherModel.Coastal)
                throw new ArgumentException("配给观察缺少世界、船只或气象来源");
            if (tick <= Origin || tick > Tick || (tick - Origin) % FoodInterval != 0)
                throw new ArgumentOutOfRangeException(nameof(tick));

            var copy = new SupplyState(Origin, StartingPeople, StartingWater, StartingFood);
            int cursor = 0;
            // 跨过没有操作的长航使用原来的批量推进，耗时取决于实际回执数。
            long previous = tick - FoodInterval;
            while (cursor < History.Count && History[cursor].Tick <= previous)
                Replay(History[cursor++]);
            copy.Advance(previous);
            long expiredBefore = copy.Spoiled;
            int lateFresh = 0;
            while (cursor < History.Count && History[cursor].Tick < tick)
                lateFresh += Replay(History[cursor++]);

            int people = copy.People;
            int edible = 0;
            foreach (long expires in copy.fruit)
                if (expires > tick) edible++;
            copy.Advance(tick);
            int fresh = edible - copy.Fruit;
            while (cursor < History.Count && History[cursor].Tick == tick)
                fresh += Replay(History[cursor++]);

            if (fresh < 0 || fresh > people || tick == Tick && (cursor != History.Count ||
                copy.People != People || copy.FoodDebt != FoodDebt || copy.WaterDebt != WaterDebt ||
                copy.Spoiled != Spoiled || copy.FoodMissed != FoodMissed || copy.WaterMissed != WaterMissed ||
                !SameStores(copy.ExportStores(), ExportStores())))
                throw new InvalidOperationException("配给记录无法复核");
            return new RationRound(world, ship, seed, model, Origin, tick, people, fresh, lateFresh, copy.FoodDebt,
                copy.WaterDebt, copy.Spoiled - expiredBefore);

            int Replay(SupplyEntry row)
            {
                copy.Advance(row.Tick);
                int debt = copy.FoodDebt;
                if (row.Action == 0)
                {
                    if (row.Id != "" || row.Amount == copy.People) throw new InvalidOperationException("无效定员变更");
                    copy.SetPeople(row.Amount);
                }
                else if (Paid(row.Action)) copy.Receive(row.Id, Kind(row.Action), row.Amount);
                else if (copy.Apply(seed, model, row.Id, row.Action) != row.Amount)
                    throw new InvalidOperationException("补给流水数量与回执不符");
                // 烹饪入仓后已混为普通口粮，只有当次直接消除的欠额能归为现做餐。
                return row.Action == SupplyAction.Fruit || row.Action == SupplyAction.Cook
                    ? debt - copy.FoodDebt : 0;
            }
        }
    }
}
