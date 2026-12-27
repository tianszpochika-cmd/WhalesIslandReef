using System;
using System.Collections.Generic;
using Whalebone.Systems.Events;
using Whalebone.Systems.Navigation;

namespace Whalebone.Systems.Economy
{
    /// <summary>没有对应记录时返回空对象。跨过本地午夜，旧消息一律标记为过时。</summary>
    public enum NewsAge { Unknown, EarlierToday, Outdated }

    /// <summary>船长在另一港口真实完成的一笔买卖。整单净额含税，绝非该港的现行报价。</summary>
    public sealed class PortTradeNews
    {
        public long DayNumber { get; }
        public NewsAge Age { get; }
        public string ItemId { get; }
        public TradeSide Side { get; }
        public int Units { get; }
        public long Tax { get; }
        public long NetDelta { get; }

        internal PortTradeNews(TradeReceipt receipt, long day)
        {
            long when = MarketRulesV1.DayAt(receipt.Tick);
            DayNumber = when + 1;
            Age = when == day ? NewsAge.EarlierToday : NewsAge.Outdated;
            var terms = receipt.Quote;
            ItemId = terms.ItemId;
            Side = terms.Side;
            Units = terms.Units;
            Tax = terms.Tax;
            NetDelta = terms.Delta;
        }
    }

    /// <summary>已发生的亲历见闻。最近岛屿仅作方位提示，不代表已到港或市场受影响。</summary>
    public sealed class PortEventNews
    {
        public long DayNumber { get; }
        public NewsAge Age { get; }
        public string NearIslandId { get; }
        public VoyageEvent Kind { get; }

        internal PortEventNews(EventRecord entry, long day)
        {
            long when = MarketRulesV1.DayAt(entry.Tick);
            DayNumber = when + 1;
            Age = when == day ? NewsAge.EarlierToday : NewsAge.Outdated;
            NearIslandId = entry.IslandId;
            Kind = entry.Kind;
        }
    }

    /// <summary>仅展示此刻一件整包的可行性。实际交易要回市场重新报价、确认与核单。</summary>
    public sealed class PortItemNews
    {
        public string ItemId { get; }
        /// <summary>本港账簿未推进至今日时为 null，不把旧库存当成当前现货。</summary>
        public int? Stock { get; }
        public int Held { get; }
        public TradeStatus BuyStatus { get; }
        public TradeStatus SellStatus { get; }
        public long? BuyCost { get; }
        public long? SellProceeds { get; }
        public PortTradeNews OtherTrade { get; }
        public NewsAge OtherTradeAge => OtherTrade?.Age ?? NewsAge.Unknown;

        internal PortItemNews(TradeContext local, string item, PortTradeNews history)
        {
            ItemId = item;
            OtherTrade = history;
            local.Hold.Cargo.TryGetValue(item, out int units);
            Held = units;
            if (local.Port.DayCursor != local.Day)
            {
                BuyStatus = SellStatus = TradeStatus.InvalidClock;
                return;
            }
            Stock = local.Port.Stock[item];
            BuyStatus = Check(TradeSide.Buy, out long cost);
            SellStatus = Check(TradeSide.Sell, out long sale);
            if (BuyStatus == TradeStatus.Ready) BuyCost = -cost;
            if (SellStatus == TradeStatus.Ready) SellProceeds = sale;

            TradeStatus Check(TradeSide side, out long delta)
            {
                delta = 0;
                var price = Market.PriceAt(local, side, item, 1);
                if (price.Status != TradeStatus.Ready) return price.Status;
                // 与柜台复核共用余额、装载、商户现款与税费约束。预检不持有交易宿主，也不提交订单。
                var preview = Market.Prepare(local, "news_preview", price.Quote, out _);
                if (preview.Status == TradeStatus.Ready) delta = price.Quote.Delta;
                return preview.Status;
            }
        }
    }

    /// <summary>本次问询的只读事实。只持有本港投影及已确认的个人旧闻，不向表现层交出账簿或订单。</summary>
    public sealed class PortNews
    {
        public string PortId { get; }
        public string OtherPortId { get; }
        public long Tick { get; }
        /// <summary>当地第一天从 1 开始，和市场按同一午夜换日。</summary>
        public long DayNumber { get; }
        /// <summary>风吹往的方向，北为 0 度，东为 90 度。</summary>
        public double WindToward { get; }
        /// <summary>米每秒。</summary>
        public double WindSpeed { get; }
        public WeatherKind Weather { get; }
        /// <summary>本港单品价格对应的气象档。与用于描述天空的图标分别展示。</summary>
        public MarketWeather MarketWeather { get; }
        public bool NeedsMarketRefresh { get; }
        public IReadOnlyList<PortItemNews> Items { get; }
        /// <summary>当前可买一件的最低含税花费，同价按商品 ID 序。仅供小额采购比较。</summary>
        public PortItemNews SuggestedPurchase { get; }
        /// <summary>船上现货卖出一件的最高净收，同价按商品 ID 序。没有扣除历史采购成本。</summary>
        public PortItemNews SuggestedSale { get; }
        public PortTradeNews OtherTrade { get; }
        public PortEventNews OtherEvent { get; }
        public NewsAge OtherTradeAge => OtherTrade?.Age ?? NewsAge.Unknown;
        public NewsAge OtherEventAge => OtherEvent?.Age ?? NewsAge.Unknown;

        // 输入只接受本港、该世界已逐笔重放的成交和已验明的事件。没有远港账簿参数。
        internal PortNews(TradeContext local, WeatherFrame now, IReadOnlyList<TradeReceipt> receipts,
            IReadOnlyList<EventRecord> events)
        {
            if (local?.Hold == null || local.Port == null || !local.Reachable || local.Previous != null ||
                local.Port.Id != Goods.Town && local.Port.Id != Goods.Village ||
                local.Tick != now.Tick || local.Day != now.Day || local.Day != MarketRulesV1.DayAt(local.Tick) ||
                local.Port.DayCursor < 0 || local.Port.DayCursor > local.Day || receipts == null ||
                string.IsNullOrWhiteSpace(local.WorldId) || string.IsNullOrWhiteSpace(local.PlayerId) ||
                string.IsNullOrWhiteSpace(local.Hold.ShipId))
                throw new ArgumentException("找不到同一时刻的本港账簿");
            PortId = local.Port.Id;
            OtherPortId = PortId == Goods.Town ? Goods.Village : Goods.Town;
            Tick = now.Tick;
            DayNumber = now.Day + 1;
            WindToward = now.WindBearing;
            WindSpeed = now.WindSpeed;
            Weather = now.Kind;
            MarketWeather = local.Weather;
            if (MarketWeather != null && (MarketWeather.Seed != now.Seed || MarketWeather.Model != now.Model))
                throw new ArgumentException("价格和天气不是同一气象来源");
            NeedsMarketRefresh = local.Day != local.Port.DayCursor;

            // 资产流水顺序决定同一物理步内的先后。维修、作废报价和工资都不构成另一港的货物消息。
            var last = new Dictionary<string, PortTradeNews>(StringComparer.Ordinal);
            for (int i = receipts.Count - 1; i >= 0; --i)
            {
                var receipt = receipts[i];
                var q = receipt.Quote;
                if (q.WorldId != local.WorldId || q.PlayerId != local.PlayerId || q.ShipId != local.Hold.ShipId ||
                    q.PortId != OtherPortId || receipt.Tick > Tick || receipt.Tick < 0 || receipt.Revision > local.Revision ||
                    q.Side != TradeSide.Buy && q.Side != TradeSide.Sell || !Goods.Data.ContainsKey(q.ItemId) ||
                    q.Covert || last.ContainsKey(q.ItemId)) continue;
                var fact = new PortTradeNews(receipt, local.Day);
                if (OtherTrade == null) OtherTrade = fact;
                last.Add(q.ItemId, fact);
                if (last.Count == Goods.Data.Count) break;
            }

            // 只提供航海、探索和港口见闻。船上纠纷与个人记忆不进入商人消息。
            for (int i = (events?.Count ?? 0) - 1; i >= 0; --i)
            {
                var entry = events[i];
                if (entry.IslandId != OtherPortId || entry.Tick < 0 || entry.Tick > Tick ||
                    !(entry.Kind is VoyageEvent.Squall or VoyageEvent.FogWatch or VoyageEvent.WreckClue or
                      VoyageEvent.TavernQuarrel) || !entry.Hit) continue;
                OtherEvent = new PortEventNews(entry, local.Day);
                break;
            }

            var ids = new List<string>(Goods.Data.Keys);
            ids.Sort(StringComparer.Ordinal);
            var items = new List<PortItemNews>(ids.Count);
            foreach (string id in ids)
            {
                if (!local.Port.Stock.TryGetValue(id, out int stock) || stock < 0 || stock > Goods.StockLimit)
                    throw new ArgumentException("本港货物记录缺失");
                last.TryGetValue(id, out var previous);
                var row = new PortItemNews(local, id, previous);
                items.Add(row);
                if (row.BuyCost.HasValue && (SuggestedPurchase == null || row.BuyCost < SuggestedPurchase.BuyCost))
                    SuggestedPurchase = row;
                if (row.SellProceeds.HasValue && (SuggestedSale == null || row.SellProceeds > SuggestedSale.SellProceeds))
                    SuggestedSale = row;
            }
            Items = items.AsReadOnly();
        }
    }
}
