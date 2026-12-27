using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Whalebone.Systems.Economy
{
    /// <summary>历史规则归档。现有存档按规则号选取，调价必须另建版本，不改此表或公式。</summary>
    internal static class MarketRulesV1
    {
        internal const int Version = 1;
        internal const int Lifetime = 750;
        internal const int StockLimit = 96;
        internal const string Town = "santa_margarita";
        internal const string Village = "cove_village";

        // 记录首版物理时钟纪元。天气更新不能改变旧订单归属的游戏日。
        internal static long DayAt(long tick)
        {
            if (tick < 0) throw new ArgumentOutOfRangeException(nameof(tick));
            return tick / 60000 + (tick % 60000 + 20000) / 60000;
        }

        internal static TradePort StartingPort(bool town)
        {
            var stock = new Dictionary<string, int>();
            foreach (var pair in Data)
                stock.Add(pair.Key, town ? pair.Value.TownStock : pair.Value.VillageStock);
            return new TradePort(town ? Town : Village, town ? 6000 : 1800, 0, town ? 500 : 250, 10000, 0, stock);
        }

        internal static IReadOnlyDictionary<string, TradeGood> Data { get; } =
            new ReadOnlyDictionary<string, TradeGood>(new Dictionary<string, TradeGood>(StringComparer.Ordinal)
            {
                ["sugar"] = new TradeGood(16, 18, 1, 42, 10),
                ["rum"] = new TradeGood(32, 24, 2, 38, 12),
                ["tobacco"] = new TradeGood(38, 9, 1, 30, 18),
                ["timber"] = new TradeGood(20, 36, 2, 12, 44),
                ["dye"] = new TradeGood(28, 12, 1, 18, 31),
                ["cocoa"] = new TradeGood(25, 14, 1, 10, 40),
                ["hides"] = new TradeGood(22, 18, 1, 13, 37),
                ["herbs"] = new TradeGood(18, 6, 1, 10, 43),
                ["spice"] = new TradeGood(54, 7, 1, 33, 14),
                ["silk"] = new TradeGood(80, 5, 1, 28, 5)
            });

        /// <summary>从已提交日序到当前日序的外部产销净变化。与新游标同事务提交，重放同一日返回零。</summary>
        internal static int SupplyDelta(string port, string item, int stock, long cursor, long day)
        {
            if (port != Town && port != Village) throw new ArgumentException("非交易港", nameof(port));
            if (!Data.TryGetValue(item, out var good)) throw new ArgumentException("未知商品", nameof(item));
            if (stock < 0 || stock > StockLimit) throw new ArgumentOutOfRangeException(nameof(stock));
            if (cursor < 0 || day < cursor) throw new ArgumentOutOfRangeException(nameof(day));
            int gap = (port == Town ? good.TownStock : good.VillageStock) - stock;
            int budget = (int)Math.Min(StockLimit, day - cursor) * 2;
            return Math.Sign(gap) * Math.Min(Math.Abs(gap), budget);
        }

        internal static TradeStatus Price(TradeContext c, TradeSide side, string itemId, int units,
            out long gross, out long tax, out long delta)
        {
            gross = tax = delta = 0;
            if (c == null || !c.Reachable || c.Hold == null || c.Port == null ||
                (c.Port.Id != Town && c.Port.Id != Village)) return TradeStatus.Unavailable;
            var port = c.Port;
            if (c.Day < 0 || c.Tick < 0 || c.Day != port.DayCursor) return TradeStatus.InvalidClock;
            if (string.IsNullOrWhiteSpace(c.WorldId) || string.IsNullOrWhiteSpace(c.PlayerId) ||
                string.IsNullOrWhiteSpace(c.Hold.ShipId) || c.Revision < 0 || c.Money < 0 ||
                port.Cash < 0 || port.Treasury < 0 || port.TariffBps < 0 || port.TariffBps > 2500 ||
                port.EventBps < 7500 || port.EventBps > 15000) return TradeStatus.InvalidContext;
            if (string.IsNullOrEmpty(itemId) || units <= 0 || units > StockLimit)
                return TradeStatus.Invalid;

            // 包装、库存、政策均有上界。逐件取整使一次整批的毛额等于顺次成交的毛额。
            checked
            {
                if (side == TradeSide.Repair)
                {
                    if (port.Id != Town) return TradeStatus.Unavailable;
                    if (itemId != "hull") return TradeStatus.Invalid;
                    gross = units * 3L;
                }
                else
                {
                    if ((side != TradeSide.Buy && side != TradeSide.Sell) ||
                        !Data.TryGetValue(itemId, out var item)) return TradeStatus.Invalid;
                    if (!port.Stock.TryGetValue(itemId, out int stock) || stock < 0 || stock > StockLimit)
                        return TradeStatus.InvalidContext;
                    bool buy = side == TradeSide.Buy;
                    if (buy && units > stock) return TradeStatus.NoStock;
                    if (!buy && units > StockLimit - stock) return TradeStatus.PortFull;
                    for (int i = 0; i < units; ++i)
                    {
                        // 卖回刚买的一件时，取补回后的库存，使往返同一件共用同一供需基线。
                        int level = buy ? stock - i : stock + i + 1;
                        long demand = Math.Max(6500, Math.Min(15500, 10000 + (24 - level) * 180));
                        long amount = item.Price * demand * port.EventBps * (buy ? 10500 : 9500);
                        const long divisor = 1_000_000_000_000L;
                        gross += buy ? (amount + divisor - 1) / divisor : amount / divisor;
                    }
                }
                tax = (gross * port.TariffBps + 9999) / 10000;
                delta = side == TradeSide.Sell ? gross - tax : -(gross + tax);
            }
            return gross < 1 || side == TradeSide.Sell && delta <= 0 ? TradeStatus.Invalid : TradeStatus.Ready;
        }

        // 当前结算和按历史回执重建港口必须走同一计算。
        internal static TradePort ProjectPort(TradePort port, TradeQuote quote)
        {
            var stock = new System.Collections.Generic.Dictionary<string, int>();
            foreach (var item in port.Stock) stock.Add(item.Key, item.Value);
            if (quote.Side != TradeSide.Repair)
                stock[quote.ItemId] += quote.Side == TradeSide.Buy ? -quote.Units : quote.Units;
            long cash = checked(port.Cash + (quote.Side == TradeSide.Sell ? -quote.Gross : quote.Gross));
            return new TradePort(port.Id, cash, checked(port.Treasury + quote.Tax), port.TariffBps,
                port.EventBps, port.DayCursor, stock);
        }

    }
}
