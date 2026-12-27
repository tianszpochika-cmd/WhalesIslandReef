using System;
using System.Collections.Generic;
using Whalebone.Systems.Ecology;
using Whalebone.Systems.Navigation;
using static Whalebone.Systems.Survival.SupplyRules;

namespace Whalebone.Systems.Survival
{
    /// <summary>发放回执。Action 为 0 时只记录本步结算后的随船人数变化，不能由玩家指令直接产生。</summary>
    internal readonly struct SupplyEntry
    {
        internal readonly long Tick;
        internal readonly string Id;
        internal readonly SupplyAction Action;
        internal readonly int Amount;

        internal SupplyEntry(long tick, string id, SupplyAction action, int amount)
        {
            Tick = tick;
            Id = id;
            Action = action;
            Amount = amount;
        }
    }

    /// <summary>生存系统的单世界状态。只推进事务内的独立候选，不改货舱、角色数据或货币。</summary>
    internal sealed partial class SupplyState
    {
        internal readonly long Origin;
        internal readonly int StartingPeople, StartingWater, StartingFood;
        internal readonly ReefPatch Patch;
        private readonly List<long> fruit = new List<long>();
        private readonly List<long> fish = new List<long>();
        private readonly Dictionary<string, SupplyEntry> receipts = new Dictionary<string, SupplyEntry>(StringComparer.Ordinal);
        internal readonly List<SupplyEntry> History = new List<SupplyEntry>();
        internal int People { get; private set; }
        internal int Water { get; private set; }
        internal int Food { get; private set; }
        internal int Wood { get; private set; }
        internal int Fruit => fruit.Count;
        internal int Fish => fish.Count;
        internal bool Tool { get; private set; }
        internal long Tick { get; private set; }
        internal long NextWater { get; private set; }
        internal long NextFood { get; private set; }
        internal long NextFish { get; private set; }
        internal long FireUntil { get; private set; }
        internal long TorchUntil { get; private set; }
        internal long FruitExpires => Fruit == 0 ? 0 : fruit[0];
        internal long FishExpires => Fish == 0 ? 0 : fish[0];
        internal int WaterDebt { get; private set; }
        internal int FoodDebt { get; private set; }
        internal long WaterMissed { get; private set; }
        internal long FoodMissed { get; private set; }
        internal long Spoiled { get; private set; }

        internal long NextDue
        {
            get
            {
                long next = Math.Min(NextWater, NextFood);
                if (Fruit > 0) next = Math.Min(next, FruitExpires);
                if (Fish > 0) next = Math.Min(next, FishExpires);
                if (FireUntil > 0) next = Math.Min(next, FireUntil);
                if (TorchUntil > 0) next = Math.Min(next, TorchUntil);
                if (Patch.Water < WaterSourceMax || Patch.Fruit < FruitSourceMax || Patch.Wood < WoodSourceMax)
                    next = Math.Min(next, Patch.NextRefresh);
                return next;
            }
        }

        internal SupplyState(long origin, int people, int water, int food)
        {
            if (origin < 0 || origin == long.MaxValue || people < 1 || water < 0 || water > WaterMax ||
                food < 0 || food > FoodMax) throw new ArgumentOutOfRangeException(nameof(origin), "初始补给无效");
            Origin = Tick = origin;
            StartingPeople = People = people;
            StartingWater = Water = water;
            StartingFood = Food = food;
            NextWater = After(Tick, WaterInterval);
            NextFood = After(Tick, FoodInterval);
            Patch = new ReefPatch(Tick);
        }

        internal static bool SupportsLegacy(Dictionary<string, int> supplies)
            => supplies != null && supplies.Count == 2 && supplies.TryGetValue("water", out int water) &&
               supplies.TryGetValue("food", out int food) && water >= 0 && water <= WaterMax && food >= 0 && food <= FoodMax;

        internal static SupplyState Open(long tick, int people, Dictionary<string, int> supplies)
        {
            if (!SupportsLegacy(supplies)) throw new InvalidOperationException("原补给字段不兼容");
            return new SupplyState(tick, people, supplies["water"], supplies["food"]);
        }

        internal Dictionary<string, int> ExportStores() => new Dictionary<string, int>
        {
            ["water"] = Water, ["food"] = Food, ["fruit"] = Fruit, ["fish"] = Fish, ["wood"] = Wood
        };

        internal static bool SameStores(Dictionary<string, int> a, Dictionary<string, int> b)
        {
            if (a == null || b == null || a.Count != b.Count) return false;
            foreach (var pair in a)
                if (!b.TryGetValue(pair.Key, out int count) || pair.Value != count) return false;
            return true;
        }

        internal bool Find(string id, out SupplyEntry entry) => receipts.TryGetValue(id, out entry);

        // 上一段航时按实际随船人数结算。新入队的人不追溯扣除历史配给。
        internal void SetPeople(int count)
        {
            if (count < 1) throw new InvalidOperationException("随船人数无效");
            if (count == People) return;
            People = count;
            WaterDebt = Math.Min(WaterDebt, count);
            FoodDebt = Math.Min(FoodDebt, count);
            History.Add(new SupplyEntry(Tick, "", 0, count));
        }

        internal void Advance(long target)
        {
            if (target < Tick || target == long.MaxValue) throw new InvalidOperationException("补给时间回退");
            Patch.Refresh(target);
            if (FireUntil <= target) FireUntil = 0;
            if (TorchUntil <= target) TorchUntil = 0;
            Expire(fish, target);
            // 只有易腐水果还在仓内时逐餐处理，同步到期的批次先腐烂。循环次数受容量限制。
            while (Fruit > 0 && NextFood <= target)
            {
                Expire(fruit, NextFood);
                int eaten = Math.Min(People, Fruit);
                fruit.RemoveRange(0, eaten);
                int meal = Math.Min(People - eaten, Food);
                Food -= meal;
                FoodDebt = People - eaten - meal;
                FoodMissed = checked(FoodMissed + FoodDebt);
                NextFood = After(NextFood, FoodInterval);
            }
            Expire(fruit, target);
            // 无批次时直接计算跨过的配给次数。跳过数年也不逐日遍历。
            if (NextFood <= target)
            {
                long meals = (target - NextFood) / FoodInterval + 1;
                long demand = checked(meals * People);
                int used = (int)Math.Min(demand, Food);
                Food -= used;
                FoodDebt = (int)Math.Min(People, demand - used);
                FoodMissed = checked(FoodMissed + demand - used);
                NextFood = After(NextFood, meals * FoodInterval);
            }
            if (NextWater <= target)
            {
                long rounds = (target - NextWater) / WaterInterval + 1;
                long demand = checked(rounds * People);
                int used = (int)Math.Min(demand, Water);
                Water -= used;
                WaterDebt = (int)Math.Min(People, demand - used);
                WaterMissed = checked(WaterMissed + demand - used);
                NextWater = After(NextWater, rounds * WaterInterval);
            }
            Tick = target;
        }

        private void Expire(List<long> list, long target)
        {
            while (list.Count > 0 && list[0] <= target)
            {
                list.RemoveAt(0);
                Spoiled = checked(Spoiled + 1);
            }
        }

        // 只接收已经核验过地点与身份的请求。重放时再次核验天气、余量、消耗、冷却和入库数量。
        internal int Apply(int seed, WeatherModel climate, string id, SupplyAction action)
        {
            if (string.IsNullOrEmpty(id) || receipts.ContainsKey(id))
                throw new InvalidOperationException("补给操作编号冲突");
            var weather = new WeatherClock(seed, Tick, climate);
            var view = new SupplyView(this, Tick, true, true, true, weather.Current.Rain > 0);
            if (!view.CanExecute(action)) throw new InvalidOperationException("补给资源条件不符");
            int amount = 1;
            switch (action)
            {
                case SupplyAction.Water:
                    amount = Patch.DrawWater(Tick, WaterMax - Water + WaterDebt, Tool);
                    int drink = Math.Min(amount, WaterDebt);
                    WaterDebt -= drink;
                    Water += amount - drink;
                    break;
                case SupplyAction.Fruit:
                    amount = Patch.PickFruit(Tick, FruitMax - Fruit + FoodDebt, Tool);
                    int meal = Math.Min(amount, FoodDebt);
                    FoodDebt -= meal;
                    for (int i = meal; i < amount; i++) fruit.Add(After(Tick, FruitLife));
                    break;
                case SupplyAction.Wood:
                    amount = Patch.CollectWood(Tick, WoodMax - Wood, Tool);
                    Wood += amount;
                    break;
                case SupplyAction.Fish:
                    fish.Add(After(Tick, FishLife));
                    NextFish = After(Tick, FishCooldown);
                    break;
                case SupplyAction.Craft:
                    Wood -= CraftWood;
                    Tool = true;
                    break;
                case SupplyAction.Light:
                    Wood--;
                    FireUntil = BurnUntil(weather, FireTicks);
                    break;
                case SupplyAction.Torch:
                    Wood--;
                    TorchUntil = BurnUntil(weather, TorchTicks);
                    break;
                case SupplyAction.Cook:
                    fish.RemoveAt(0);
                    amount = CookYield;
                    int served = Math.Min(FoodDebt, amount);
                    FoodDebt -= served;
                    Food += amount - served;
                    break;
                case SupplyAction.Extinguish:
                    FireUntil = 0;
                    break;
                default: throw new InvalidOperationException("未知补给操作");
            }
            var entry = new SupplyEntry(Tick, id, action, amount);
            receipts.Add(id, entry);
            History.Add(entry);
            return amount;
        }

        private static long BurnUntil(WeatherClock weather, int duration)
        {
            long end = After(weather.Tick, duration);
            while (weather.Tick < end)
            {
                weather.Advance();
                if (weather.Current.Rain > 0) break;
            }
            return weather.Tick;
        }

        private static long After(long tick, long offset) => offset > long.MaxValue - tick ? long.MaxValue : tick + offset;
    }
}
