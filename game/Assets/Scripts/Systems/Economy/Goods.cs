using System.Collections.Generic;

namespace Whalebone.Systems.Economy
{
    /// <summary>M1 定价试验的一件不可拆包装，数值见 VOYAGE_ECONOMY §2。</summary>
    public readonly struct TradeGood
    {
        /// <summary>基础整数单价。</summary>
        public int Price { get; }
        /// <summary>完整包装的千克数。</summary>
        public int Kilograms { get; }
        /// <summary>所需舱位格数。</summary>
        public int Slots { get; }
        /// <summary>贸易镇目标库存。</summary>
        public int TownStock { get; }
        /// <summary>村落目标库存。</summary>
        public int VillageStock { get; }

        internal TradeGood(int price, int kg, int slots, int town, int village)
        {
            Price = price;
            Kilograms = kg;
            Slots = slots;
            TownStock = town;
            VillageStock = village;
        }
    }

    /// <summary>不可变的 M1 交易包装与港口 ID，未列出的地点没有商户。</summary>
    public static class Goods
    {
        /// <summary>沿用初始港口的持久 ID。</summary>
        public const string Town = MarketRulesV1.Town;
        /// <summary>村落市场候选 ID。</summary>
        public const string Village = MarketRulesV1.Village;
        /// <summary>当前试验的单品库存上限。</summary>
        public const int StockLimit = MarketRulesV1.StockLimit;
        /// <summary>当前包装定义的只读视图。</summary>
        public static IReadOnlyDictionary<string, TradeGood> Data => MarketRulesV1.Data;
        /// <summary>单品产销净变化量，需与日游标原子保存。</summary>
        public static int SupplyDelta(string port, string item, int stock, long cursor, long day)
            => MarketRulesV1.SupplyDelta(port, item, stock, cursor, day);
    }
}
