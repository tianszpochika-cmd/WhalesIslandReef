using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Whalebone.Systems.Economy
{
    /// <summary>船舶所有者提供的装载和修理约束。重量预算须已扣除其他固定负载。</summary>
    public sealed class TradeHold
    {
        /// <summary>船实例 ID。</summary>
        public string ShipId { get; }
        /// <summary>可用于交易货物的格数上限。</summary>
        public int MaxSlots { get; }
        /// <summary>可用于交易货物的重量上限，千克。</summary>
        public int MaxKilograms { get; }
        /// <summary>当前耐久。</summary>
        public int Hull { get; }
        /// <summary>船型与改装决定的耐久上限。</summary>
        public int MaxHull { get; }
        /// <summary>只读货舱数量。</summary>
        public IReadOnlyDictionary<string, int> Cargo { get; }

        /// <summary>用定价规则的包装定义整船核算，未知货物或异常总量不能显示成空舱。</summary>
        public bool TryGetUsage(out int slots, out int kilograms)
        {
            long used = 0, mass = 0;
            slots = kilograms = 0;
            foreach (var pair in Cargo)
            {
                if (pair.Value <= 0 || !MarketRulesV1.Data.TryGetValue(pair.Key, out var item)) return false;
                used += (long)pair.Value * item.Slots;
                mass += (long)pair.Value * item.Kilograms;
                if (used > int.MaxValue || mass > int.MaxValue) return false;
            }
            slots = (int)used;
            kilograms = (int)mass;
            return true;
        }

        /// <summary>复制已批准的当前装载。不持有船体写入权限。</summary>
        public TradeHold(string shipId, int maxSlots, int maxKilograms, int hull, int maxHull,
            IDictionary<string, int> cargo)
        {
            ShipId = shipId;
            MaxSlots = maxSlots;
            MaxKilograms = maxKilograms;
            Hull = hull;
            MaxHull = maxHull;
            Cargo = new ReadOnlyDictionary<string, int>(new Dictionary<string, int>(cargo, StringComparer.Ordinal));
        }
    }
}
