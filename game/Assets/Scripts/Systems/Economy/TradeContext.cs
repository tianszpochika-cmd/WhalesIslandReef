using Whalebone.Systems.Factions;
using Whalebone.Systems.Navigation;

namespace Whalebone.Systems.Economy
{
    /// <summary>宿主从同一世界版本投影的短期输入。市场不缓存余额、角色或存档。</summary>
    public sealed class TradeContext
    {
        /// <summary>当前游戏世界。</summary>
        public string WorldId { get; }
        /// <summary>当前船长。</summary>
        public string PlayerId { get; }
        /// <summary>版本覆盖资格、账户、船舱、价格策略和港口账簿。</summary>
        public long Revision { get; }
        /// <summary>当前物理步。</summary>
        public long Tick { get; }
        /// <summary>当前游戏日序。</summary>
        public long Day { get; }
        /// <summary>由停靠系统核实的当前可达性和操作权限。</summary>
        public bool Reachable { get; }
        /// <summary>当前角色唯一余额的本次快照。</summary>
        public int Money { get; }
        /// <summary>当前船只装载。</summary>
        public TradeHold Hold { get; }
        /// <summary>当前港口，无商户时为空。</summary>
        public TradePort Port { get; }
        /// <summary>本次货价的气象依据。历史无气象来源的上下文为空。</summary>
        public MarketWeather Weather { get; }
        public PortWarrant Warrant { get; }
        internal bool AtCustoms { get; }
        internal PortWarrant Terms(TradeSide side,string item) =>
            (side==TradeSide.Buy || side==TradeSide.Sell) && Warrant?.Applies(item)==true ? Warrant : null;
        internal TradeContext WithRates(int duty,int demand) =>
            new TradeContext(WorldId,PlayerId,Revision,Tick,Day,Reachable,Money,Hold,Port.ForOrder(duty,demand),Previous);
        /// <summary>同世界、角色和订单号已经提交的回执，没有则为空。</summary>
        public TradeReceipt Previous { get; }

        /// <summary>从所有者读取时组装，交互层不提供余额、价格或时刻。</summary>
        public TradeContext(string worldId, string playerId, long revision, long tick, long day,
            bool reachable, int money, TradeHold hold, TradePort port, TradeReceipt previous = null)
        {
            WorldId = worldId;
            PlayerId = playerId;
            Revision = revision;
            Tick = tick;
            Day = day;
            Reachable = reachable;
            Money = money;
            Hold = hold;
            Port = port;
            Previous = previous;
        }

        // 复用不可变库存，投影只影响本次询价，不把临时天气写入永久港口账簿。
        private TradeContext(TradeContext source, MarketWeather weather,PortWarrant warrant,bool landed)
            : this(source.WorldId, source.PlayerId, source.Revision, source.Tick, source.Day,
                source.Reachable, source.Money, source.Hold, source.Port?.ForWeather(weather), source.Previous)
        {
            Weather = weather;
            Warrant=warrant;
            AtCustoms=landed;
        }

        internal TradeContext ObserveWeather(int seed, WeatherModel model,PortWarrant warrant=null,bool landed=true)
            => new TradeContext(this, new MarketWeather(seed, Tick, model),warrant,landed);
    }
}
