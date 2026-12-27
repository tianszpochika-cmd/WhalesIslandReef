using System;
using System.Collections.Generic;

namespace Whalebone.Systems.Economy
{
    /// <summary>对已通过 MarketStore 校验的交易回执顺序计算成本。只生成报表，不修改原账簿。</summary>
    internal sealed class TradeCosts
    {
        private sealed class Lot
        {
            internal readonly string Item, Order;
            internal readonly int Quantity;
            internal readonly long? Cost;
            internal int Taken;
            internal int Left => Quantity - Taken;

            internal Lot(string item, string order, int count, long? cost)
            {
                Item = item;
                Order = order;
                Quantity = count;
                Cost = cost;
            }
        }

        internal sealed class Part
        {
            internal int Start;
            internal long Before, After, Purchases, Sales, Repairs, Taxes, Sold, UnknownNet, UnknownCount, Fines, Seized;
            internal long Opening, Remaining, Provisions, YardSpend, RefitSpend, SeaSpend;
            internal long PrizeUnits, SurrenderedUnits, SurrenderedCost, UnknownSurrenderedUnits;
            internal long LostCargoCost, LostUnits, UnknownLostUnits, SalvagedUnits;
            internal int HullEvents;
            internal readonly List<TradeReceipt> Trades = new List<TradeReceipt>();
            internal readonly List<SoldLot> Splits = new List<SoldLot>();
            internal readonly List<InventoryLot> Lots = new List<InventoryLot>();
        }

        private readonly YardReceipt yard;
        private bool exchanged;
        private readonly IReadOnlyList<HullPosting> hulls;
        private int hullCursor;
        private readonly IReadOnlyList<RefitReceipt> refits;
        private int fitCursor;
        private readonly IReadOnlyList<SeaReceipt> seaOrders;
        private int seaCursor;
        private long cash;
        private int cursor;
        private readonly List<Lot> stock = new List<Lot>();
        private readonly IReadOnlyList<TradeReceipt> receipts;
        private readonly HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);

        internal TradeCosts(int money, IDictionary<string, int> cargo, IReadOnlyList<TradeReceipt> journal,
            YardReceipt yard = null, IReadOnlyList<HullPosting> hulls = null, IReadOnlyList<RefitReceipt> refits = null,
            IReadOnlyList<SeaReceipt> seaOrders = null)
        {
            if (money < 0) throw new ArgumentOutOfRangeException(nameof(money));
            cash = money;
            receipts = journal;
            this.yard = yard;
            this.hulls = hulls ?? Array.Empty<HullPosting>();
            this.refits = refits ?? Array.Empty<RefitReceipt>();
            this.seaOrders = seaOrders ?? Array.Empty<SeaReceipt>();
            var items = new List<string>(cargo.Keys);
            items.Sort(StringComparer.Ordinal);
            foreach (var item in items)
            {
                if (cargo[item] <= 0) throw new InvalidOperationException("期初货物数量非法");
                stock.Add(new Lot(item, null, cargo[item], null));
            }
        }

        // floor(total * end / n) - floor(total * begin / n)。
        // 整除与余数分别计算，整批分任意多次售出也不会多扣、漏扣或先乘溢出。
        internal static long Portion(long total, int n, int begin, int units)
        {
            if (total < 0 || n <= 0 || begin < 0 || units < 0 || begin > n - units)
                throw new ArgumentOutOfRangeException(nameof(units));
            long remainder = total % n;
            return checked(total / n * units + (remainder * (begin + units) / n - remainder * begin / n));
        }

        private static long? Cost(Lot lot, int count) =>
            lot.Cost.HasValue ? Portion(lot.Cost.Value, lot.Quantity, lot.Taken, count) : (long?)null;

        // 船坞和船货变动均不生成贸易货单。在同一航次、同一货单游标内仍按全部资产流水的原序扣款。
        private void ApplyAssets(Part part, int passage)
        {
            while (true)
            {
                var loss = hullCursor < hulls.Count ? hulls[hullCursor] : null;
                var refit = fitCursor < refits.Count ? refits[fitCursor] : null;
                long exchangeOrder = !exchanged && yard != null ? yard.PostingSequence : long.MaxValue;
                long refitOrder = refit?.PostingSequence ?? long.MaxValue;
                long hullOrder = loss?.PostingSequence ?? long.MaxValue;
                var sea = seaCursor < seaOrders.Count ? seaOrders[seaCursor] : null;
                if (sea != null && sea.PostingSequence < exchangeOrder &&
                    sea.PostingSequence < refitOrder && sea.PostingSequence < hullOrder)
                {
                    if (sea.PassageNumber != passage || sea.ThroughSequence != cursor) return;
                    if (!seen.Add(sea.Id) || cash != sea.MoneyBefore || cash-sea.Charge != sea.MoneyAfter)
                        throw new InvalidOperationException("战斗账簿与余额不符");
                    cash = sea.MoneyAfter;
                    part.SeaSpend = checked(part.SeaSpend + sea.Charge);
                    foreach (var pair in sea.Transferred)
                    {
                        if (sea.Kind == SeaTrade.Prize)
                        {
                            // 收降取得实物，不产生采购成本。后续出售不能据此虚增分红基数。
                            stock.Add(new Lot(pair.Key, null, pair.Value, null));
                            part.PrizeUnits = checked(part.PrizeUnits + pair.Value);
                        }
                        else Lose(pair.Key, pair.Value, part, true);
                    }
                    ++seaCursor;
                    continue;
                }
                if (exchangeOrder < refitOrder && exchangeOrder < hullOrder)
                {
                    if (yard.PassageNumber != passage || cursor != yard.ThroughSequence) return;
                    if (cash != yard.MoneyBefore || cash - yard.Due != yard.MoneyAfter)
                        throw new InvalidOperationException("船坞差额与航次现金不符");
                    cash = yard.MoneyAfter;
                    part.YardSpend = yard.Due;
                    exchanged = true;
                    continue;
                }
                if (refitOrder < hullOrder)
                {
                    if (refit.PassageNumber != passage || refit.ThroughSequence != cursor) return;
                    if (!seen.Add(refit.Id) || cash != refit.MoneyBefore || cash - refit.Charge != refit.MoneyAfter)
                        throw new InvalidOperationException("改装工费与航次现金不符");
                    cash = refit.MoneyAfter;
                    part.RefitSpend = checked(part.RefitSpend + refit.Charge);
                    fitCursor++;
                    continue;
                }
                if (loss == null || loss.PassageNumber != passage || loss.ThroughSequence != cursor) return;
                if (!seen.Add(loss.Id)) throw new InvalidOperationException("重复的船货流水");
                part.HullEvents++;
                foreach (var pair in loss.LostCargo) Lose(pair.Key, pair.Value, part);
                if (loss.Kind == "salvage")
                    foreach (var pair in loss.CargoAfter)
                    {
                        loss.CargoBefore.TryGetValue(pair.Key, out int before);
                        int added = pair.Value - before;
                        if (added <= 0) continue;
                        // 沉没时已确认原批次损失。回舱另开无采购凭证批次，不返还已扣利润，不创造零成本收入。
                        stock.Add(new Lot(pair.Key, null, added, null));
                        part.SalvagedUnits = checked(part.SalvagedUnits + added);
                    }
                hullCursor++;
            }
        }

        private void Lose(string item, int units, Part part, bool surrender = false)
        {
            int remaining = units;
            for (int i = 0; i < stock.Count && remaining > 0;)
            {
                var lot = stock[i];
                if (lot.Item != item) { i++; continue; }
                int take = Math.Min(remaining, lot.Left);
                long? cost = Cost(lot, take);
                if (surrender)
                {
                    if (cost.HasValue) part.SurrenderedCost = checked(part.SurrenderedCost + cost.Value);
                    else part.UnknownSurrenderedUnits = checked(part.UnknownSurrenderedUnits + take);
                    part.SurrenderedUnits = checked(part.SurrenderedUnits + take);
                }
                else
                {
                    if (cost.HasValue) part.LostCargoCost = checked(part.LostCargoCost + cost.Value);
                    else part.UnknownLostUnits = checked(part.UnknownLostUnits + take);
                    part.LostUnits = checked(part.LostUnits + take);
                }
                lot.Taken += take;
                remaining -= take;
                if (lot.Left == 0) stock.RemoveAt(i);
                else i++;
            }
            if (remaining != 0) throw new InvalidOperationException("落货数量超过在册采购批次");
        }

        internal Part Through(int end, int passageNumber = 0)
        {
            if (end < cursor || end > receipts.Count) throw new InvalidOperationException("航次边界越界");
            var part = new Part { Start = cursor, Before = cash };
            checked
            {
                foreach (var lot in stock) part.Opening += Cost(lot, lot.Left) ?? 0;
                while (cursor < end)
                {
                    ApplyAssets(part, passageNumber);
                    var trade = receipts[cursor++];
                    if (!seen.Add(trade.OrderId)) throw new InvalidOperationException("重复的成交回执");
                    var q = trade.Quote;
                    cash += q.Delta;
                    if (cash < 0 || cash > int.MaxValue) throw new InvalidOperationException("现金流越界");
                    part.Trades.Add(trade);
                    part.Taxes += q.Tax-q.Fine;
                    part.Fines+=q.Fine;
                    if (q.Seized) part.Seized+=q.Units;
                    switch (q.Side)
                    {
                        case TradeSide.Buy:
                            part.Purchases -= q.Delta;
                            stock.Add(new Lot(q.ItemId, trade.OrderId, q.Units, -q.Delta));
                            break;
                        case TradeSide.Provision:
                            part.Provisions -= q.Delta;
                            break;
                        case TradeSide.Repair:
                            part.Repairs -= q.Delta;
                            break;
                        case TradeSide.Sell:
                            part.Sales += q.Delta+q.Fine;
                            Sell(trade, part);
                            break;
                        default: throw new InvalidOperationException("未登记的收支来源");
                    }
                }
                ApplyAssets(part, passageNumber);
                foreach (var lot in stock)
                {
                    long? cost = Cost(lot, lot.Left);
                    part.Lots.Add(new InventoryLot(lot.Item, lot.Order, lot.Left, cost));
                    part.Remaining += cost ?? 0;
                }
            }
            part.After = cash;
            return part;
        }

        private void Sell(TradeReceipt receipt, Part part)
        {
            var q = receipt.Quote;
            int sold = 0;
            long allocated = 0;
            checked
            {
                // 实舱受格数约束，保留全局采购顺序，并只取出当前品类最早的可用批次。
                for (int index = 0; index < stock.Count && sold < q.Units;)
                {
                    var lot = stock[index];
                    if (lot.Item != q.ItemId) { index++; continue; }
                    int take = Math.Min(lot.Left, q.Units - sold);
                    long? cost = Cost(lot, take);
                    long proceeds = Portion(q.Delta+q.Fine, q.Units, sold, take);
                    part.Splits.Add(new SoldLot(lot.Order, receipt, take, proceeds, cost));
                    if (cost.HasValue) part.Sold += cost.Value;
                    else
                    {
                        part.UnknownNet += proceeds;
                        part.UnknownCount += take;
                    }
                    allocated += proceeds;
                    sold += take;
                    lot.Taken += take;
                    if (lot.Left == 0) stock.RemoveAt(index);
                    else index++;
                }
            }
            if (sold != q.Units || allocated != q.Delta+q.Fine) throw new InvalidOperationException("销售份额或税后收入不符");
        }

        internal void ApplyPayroll(Part part, PayrollReceipt receipt)
        {
            if (receipt == null || receipt.MoneyBefore != cash || receipt.MoneyAfter != cash - receipt.Total ||
                receipt.ThroughSequence != cursor || receipt.MoneyAfter < 0)
                throw new InvalidOperationException("薪酬余额与航次范围不符");
            part.After = cash = receipt.MoneyAfter;
        }

        internal void VerifyEnd(int balance, IDictionary<string, int> cargo)
        {
            if (cursor != receipts.Count || hullCursor != hulls.Count || fitCursor != refits.Count || seaCursor != seaOrders.Count ||
                cash != balance || (yard != null && !exchanged)) throw new InvalidOperationException("期末资金与回执不符");
            var totals = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var lot in stock)
            {
                totals.TryGetValue(lot.Item, out int count);
                totals[lot.Item] = checked(count + lot.Left);
            }
            if (totals.Count != cargo.Count) throw new InvalidOperationException("期末货种不符");
            foreach (var pair in cargo)
                if (!totals.TryGetValue(pair.Key, out int count) || pair.Value != count)
                    throw new InvalidOperationException("期末存货与回执不符");
        }
    }
}
