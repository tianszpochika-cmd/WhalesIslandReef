using Whalebone.Systems.Factions;
using System;

namespace Whalebone.Systems.Economy
{
    /// <summary>港口定价与结算规则。只保留宿主入口，库存、余额、时钟与回执都由当前世界提供。</summary>
    public sealed class Market
    {
        private readonly ITradeHost _host;

        /// <summary>注入当前世界的交易边界。没有生产宿主时不得替玩家创建钱包。</summary>
        public Market(ITradeHost host) => _host = host ?? throw new ArgumentNullException(nameof(host));

        /// <summary>获取限时报价，不锁货。资金、载重与船况在提交前按当前版本再验。</summary>
        public TradeResult Quote(TradeSide side, string itemId, int units)
            => PriceAt(_host.Read(null), side, itemId, units);

        /// <summary>在同一账簿上查看逐项价格，不锁定库存。提交仍通过真实宿主读取和重算。</summary>
        public static TradeResult PriceAt(TradeContext context, TradeSide side, string itemId, int units)
            => QuoteAt(context,side,itemId,units,false);

        internal static TradeResult QuoteAt(TradeContext context,TradeSide side,string itemId,int units,bool covert,SearchPenalty search=SearchPenalty.None)
        {
            var status = WarrantPrice.Price(context, side, itemId, units,covert,search, out long gross, out long tax, out long delta);
            if (status != TradeStatus.Ready) return new TradeResult(status);
            if (context.Tick > long.MaxValue - TradeQuote.LifetimeTicks) return new TradeResult(TradeStatus.Overflow);
            return new TradeResult(TradeStatus.Ready,
                new TradeQuote(context, side, itemId, units, gross, tax, delta,covert,search));
        }

        /// <summary>重复提交只返回原回执。竞争失败时重读一次，不自动改价或重试写入。</summary>
        public TradeResult Execute(string orderId, TradeQuote quote)
        {
            var context = _host.Read(orderId);
            var result = Prepare(context, orderId, quote, out var candidate);
            if (candidate == null) return result;
            switch (_host.TryCommit(candidate))
            {
                case TradeCommit.Committed:
                    return new TradeResult(TradeStatus.Applied, quote, candidate.Receipt);
                case TradeCommit.Conflict:
                    var latest = _host.Read(orderId);
                    return Prior(latest, orderId, quote) ?? new TradeResult(TradeStatus.Stale);
                default:
                    return new TradeResult(TradeStatus.SaveFailed);
            }
        }

        /// <summary>只计算候选差量和新值。可供宿主在事务内重新裁决，失败和回放都不会生成候选。</summary>
        public static TradeResult Prepare(TradeContext context, string orderId, TradeQuote quote, out TradePost candidate)
        {
            candidate = null;
            if (quote == null || !ValidId(orderId)) return new TradeResult(TradeStatus.Invalid);
            var previous = Prior(context, orderId, quote);
            if (previous.HasValue) return previous.Value;
            if (context.Hold?.ShipId != quote.ShipId || context.Port?.Id != quote.PortId || !context.Reachable)
                return new TradeResult(TradeStatus.Unavailable);
            if (context.Tick < quote.Issued) return new TradeResult(TradeStatus.InvalidClock);
            if (context.Tick >= quote.Expires) return new TradeResult(TradeStatus.Expired);
            if (context.Revision != quote.Revision) return new TradeResult(TradeStatus.Stale);
            // 即使舍入后金额碰巧相等，换档也要重新确认。已成交订单在此前已按原单回放。
            if ((quote.Side == TradeSide.Buy || quote.Side == TradeSide.Sell) &&
                !MarketWeather.Match(quote.Weather, context.Weather)) return new TradeResult(TradeStatus.Stale);

            if (!PortWarrant.Same(quote.Warrant,context.Terms(quote.Side,quote.ItemId)))
                return new TradeResult(TradeStatus.Stale);
            var status = WarrantPrice.Price(context, quote.Side, quote.ItemId, quote.Units,quote.Covert,quote.Search,
                out long gross, out long tax, out long delta);
            if (status != TradeStatus.Ready) return new TradeResult(status);
            if (gross != quote.Gross || tax != quote.Tax || delta != quote.Delta)
                return new TradeResult(TradeStatus.Mismatch);
            try
            {
                status = Settle(context, orderId, quote, out candidate);
                return new TradeResult(status, candidate == null ? null : quote);
            }
            catch (OverflowException)
            {
                return new TradeResult(TradeStatus.Overflow);
            }
        }

        internal static bool ValidId(string id)
        {
            if (string.IsNullOrEmpty(id) || id.Length > 64) return false;
            foreach (char ch in id)
                if (!(ch >= '0' && ch <= '9' || ch >= 'a' && ch <= 'z' || ch >= 'A' && ch <= 'Z' ||
                    ch == '-' || ch == '_')) return false;
            return true;
        }

        private static TradeResult? Prior(TradeContext context, string orderId, TradeQuote quote)
        {
            if (context == null || context.WorldId != quote.WorldId || context.PlayerId != quote.PlayerId)
                return new TradeResult(TradeStatus.Unavailable);
            var receipt = context.Previous;
            if (receipt == null) return null;
            if (receipt.OrderId != orderId || !quote.SameRequest(receipt.Quote))
                return new TradeResult(TradeStatus.Conflict);
            return new TradeResult(TradeStatus.Replay, receipt.Quote, receipt);
        }

        private static TradeStatus Settle(TradeContext c, string orderId, TradeQuote q, out TradePost post)
        {
            post = null;
            var hold = c.Hold;
            if (hold.MaxHull <= 0 || hold.Hull < 0 || hold.Hull > hold.MaxHull ||
                hold.MaxSlots < 0 || hold.MaxKilograms < 0) return TradeStatus.InvalidContext;
            checked
            {
                if (!hold.TryGetUsage(out int slots, out int kg)) return TradeStatus.InvalidContext;
                int hull = hold.Hull;
                int? cargo = null;
                if (q.Side == TradeSide.Repair)
                {
                    if (q.Units > hold.MaxHull - hull) return TradeStatus.RepairLimit;
                    hull += q.Units;
                }
                else
                {
                    var good = MarketRulesV1.Data[q.ItemId];
                    hold.Cargo.TryGetValue(q.ItemId, out int count);
                    int change = q.Side == TradeSide.Buy ? q.Units : -q.Units;
                    cargo = count + change;
                    if (cargo < 0) return TradeStatus.CargoMissing;
                    slots += good.Slots * change;
                    kg += good.Kilograms * change;
                    if (slots > hold.MaxSlots || kg > hold.MaxKilograms) return TradeStatus.Capacity;
                }
                int money = (int)(c.Money + q.Delta);
                if (money < 0) return TradeStatus.Unaffordable;
                var port = WarrantPrice.AfterOrder(c.Port, q);
                if (port.Cash < 0) return TradeStatus.NoBuyerFunds;
                int? stock = cargo.HasValue ? port.Stock[q.ItemId] : (int?)null;
                var receipt = new TradeReceipt(orderId, q, c.Tick);
                post = new TradePost(receipt, money, port.Cash, port.Treasury, stock, cargo, slots, kg, hull);
                return TradeStatus.Ready;
            }
        }
    }
}
