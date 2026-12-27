using Whalebone.Systems.Factions;
namespace Whalebone.Systems.Economy
{
    /// <summary>以船长视角区分买入、卖出、修理与采购船用补给。</summary>
    public enum TradeSide { Buy, Sell, Repair, Provision }

    /// <summary>海上扣货裁决。一般港口与私货窗口没有海上查扣权限。</summary>
    public enum SearchPenalty { None, Fine, Custody }

    /// <summary>绑定原交易对象、版本和时间窗的不可变报价，不保留余额或货舱引用。</summary>
    public sealed class TradeQuote
    {
        /// <summary>限时十五秒，按现行 50 Hz 物理时钟计。</summary>
        public const int LifetimeTicks = MarketRulesV1.Lifetime;
        /// <summary>世界 ID。</summary>
        public string WorldId { get; }
        /// <summary>玩家 ID。</summary>
        public string PlayerId { get; }
        /// <summary>船 ID。</summary>
        public string ShipId { get; }
        /// <summary>港口 ID。</summary>
        public string PortId { get; }
        /// <summary>生成时的世界修订号。</summary>
        public long Revision { get; }
        /// <summary>首次可用的物理步。</summary>
        public long Issued { get; }
        /// <summary>到达此步即失效。</summary>
        public long Expires { get; }
        /// <summary>交易方向。</summary>
        public TradeSide Side { get; }
        /// <summary>包装 ID，维修时为 hull。</summary>
        public string ItemId { get; }
        /// <summary>包装件数或修理点数。</summary>
        public int Units { get; }
        /// <summary>货物报价的天气档。无此来源的旧单、修理和船用补给均为空。</summary>
        public MarketWeather Weather { get; }
        public PortWarrant Warrant { get; }
        public bool Covert { get; }
        public SearchPenalty Search { get; }
        public bool Seized => Covert && Warrant?.Inspection==true;
        public long Fine => Seized ? Tax : 0;
        /// <summary>逐件定价的税前总和。</summary>
        public long Gross { get; }
        /// <summary>本单税款。</summary>
        public long Tax { get; }
        /// <summary>玩家金币的有符号变化。</summary>
        public long Delta { get; }

        internal TradeQuote(TradeContext context, TradeSide side, string item, int units,
            long gross, long tax, long delta,bool covert=false,SearchPenalty search=SearchPenalty.None)
        {
            WorldId = context.WorldId;
            PlayerId = context.PlayerId;
            ShipId = context.Hold.ShipId;
            PortId = context.Port.Id;
            Revision = context.Revision;
            Issued = context.Tick;
            Expires = checked(context.Tick + LifetimeTicks);
            Side = side;
            Weather = side == TradeSide.Buy || side == TradeSide.Sell ? context.Weather : null;
            ItemId = item;
            Units = units;
            Warrant=context.Terms(side,item);
            Covert=covert;
            Search=search;
            Gross = gross;
            Tax = tax;
            Delta = delta;
        }

        internal bool SameRequest(TradeQuote other) => other != null &&
            WorldId == other.WorldId && PlayerId == other.PlayerId && ShipId == other.ShipId &&
            PortId == other.PortId && Revision == other.Revision && Issued == other.Issued &&
            Expires == other.Expires && Side == other.Side && ItemId == other.ItemId &&
            MarketWeather.Match(Weather, other.Weather) &&
            Covert==other.Covert && Search==other.Search && PortWarrant.Same(Warrant,other.Warrant) &&
            Units == other.Units && Gross == other.Gross && Tax == other.Tax && Delta == other.Delta;
    }
}
