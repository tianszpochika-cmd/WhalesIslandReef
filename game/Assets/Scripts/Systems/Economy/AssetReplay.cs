using System;
using System.Collections.Generic;
using Whalebone.Systems.Navigation;

namespace Whalebone.Systems.Economy
{
    /// <summary>仅在校验事务或读档时存在的历史投影，无活动余额写入权限。</summary>
    internal sealed class AssetReplay
    {
        private int money;
        private int hull;
        private readonly Dictionary<string, int> cargo = new Dictionary<string, int>(StringComparer.Ordinal);
        private TradeHold original;
        internal string ShipTypeId { get; private set; }
        internal int Capacity => original.MaxSlots;

        internal AssetReplay(int balance, TradeHold opening, string shipTypeId = YardReceipt.Original)
        {
            if (balance < 0 || opening.Hull < 0 || opening.Hull > opening.MaxHull)
                throw new InvalidOperationException("资产开账值无效");
            original = opening;
            ShipTypeId = shipTypeId;
            money = balance;
            hull = opening.Hull;
            foreach (var p in opening.Cargo) cargo.Add(p.Key, p.Value);
        }

        internal bool Matches(int balance, int durability, IDictionary<string, int> goods)
        {
            if (money != balance || hull != durability || goods.Count != cargo.Count) return false;
            foreach (var pair in goods)
                if (!cargo.TryGetValue(pair.Key, out int n) || n != pair.Value) return false;
            return true;
        }

        // 仅在交易所在序号切换舱限与耐久。前序订单必须一直按原船重算。
        internal YardReceipt ReplayYard(MarketBook book, string owner, string confirmation,
            string passageId, int number, long tick)
        {
            var previous = HullDesign.Find(YardReceipt.Original);
            var target = HullDesign.Find(YardReceipt.Replacement);
            if (ShipTypeId != YardReceipt.Original || original.MaxHull != previous.MaxHull ||
                original.MaxSlots != previous.CargoSlots)
                throw new InvalidOperationException("原船不满足首船换购条件");
            var yard = new YardReceipt(book, owner, original.ShipId, confirmation,
                passageId, number, tick, money, hull);
            VesselLoading.CheckMass(cargo, target.CargoSlots, null, target.Id);
            var next = VesselLoading.Describe(original.ShipId, target.CargoSlots, target.MaxHull, target.MaxHull, cargo, target.Id);
            book.RecordYard(yard);
            original = next;
            money = yard.MoneyAfter;
            hull = target.MaxHull;
            ShipTypeId = target.Id;
            return yard;
        }

        internal SeaReceipt ReplaySea(MarketBook book, string owner, string passageId, int number,
            long tick, string id, SeaTrade kind, string battleId, int solid, int chain, int grape,
            IDictionary<string,int> after)
        {
            var entry = new SeaReceipt(book, owner, original.ShipId, ShipTypeId, passageId,
                number, tick, id, kind, battleId, solid, chain, grape, money, cargo, after);
            book.RecordSea(entry);
            money = entry.MoneyAfter;
            cargo.Clear();
            foreach (var pair in entry.CargoAfter) cargo.Add(pair.Key, pair.Value);
            return entry;
        }

        internal RefitReceipt ReplayRefit(MarketBook book, string owner, string passageId,
            int number, long tick, string id, TrialRefit target)
        {
            var receipt = new RefitReceipt(book, owner, original.ShipId, ShipTypeId, passageId,
                number, tick, id, target, money, hull, cargo);
            var hold = VesselLoading.Describe(original.ShipId, RefitRules.Slots(ShipTypeId, target),
                hull, original.MaxHull, cargo, ShipTypeId, target);
            book.RecordRefit(receipt);
            original = hold;
            money = receipt.MoneyAfter;
            return receipt;
        }

        internal HullPosting ReplayHull(MarketBook book, string owner, string passageId, int number, long tick,
            string id, string kind, string recovered, int hullAfter, IDictionary<string,int> cargoAfter)
        {
            var entry = new HullPosting(book, owner, original.ShipId, ShipTypeId, passageId, number, tick,
                id, kind, recovered, hull, cargo, hullAfter, cargoAfter);
            book.RecordHull(entry);
            hull = entry.HullAfter;
            cargo.Clear();
            foreach (var item in entry.CargoAfter) cargo.Add(item.Key, item.Value);
            return entry;
        }

        internal void ReplayPayroll(MarketBook book, PayrollReceipt receipt)
        {
            if (receipt.MoneyBefore != money || receipt.MoneyAfter != money - receipt.Total ||
                receipt.MoneyAfter < 0 || receipt.ThroughSequence != book.Count)
                throw new InvalidOperationException("薪酬流水与余额不一致");
            money = receipt.MoneyAfter;
            book.RecordPayroll();
        }

        internal void ReplayTrade(MarketBook book, string playerId, string orderId, string portId,
            TradeSide side, string itemId, int units, long revision, long issued, long tick,
            long gross, long tax, long delta, int? seed, WeatherModel model,bool governed=false,bool covert=false,SearchPenalty search=SearchPenalty.None)
        {
            var hold = new TradeHold(original.ShipId, original.MaxSlots, original.MaxKilograms,
                hull, original.MaxHull, cargo);
            // 首张新港令之前的历史成交沿用签发时版本。之后不能通过换回旧来源避开封锁。
            bool apply=governed || book.Office.Entries>0 && (side==TradeSide.Buy || side==TradeSide.Sell);
            if (apply && !seed.HasValue) throw new InvalidOperationException("新航次缺失报价来源");
            var issuedAt = new TradeContext(playerId, playerId, book.Revision, issued, book.Day, true,
                money, hold, book.Port(portId));
            if (seed.HasValue) issuedAt = issuedAt.ObserveWeather(seed.Value,model,apply?book.Office.Policy(portId,issued):null,search==SearchPenalty.None);
            TradeQuote q;
            if (side == TradeSide.Provision)
            {
                if (!ProvisionRulesV1.Identify(itemId, out var kind)) throw new InvalidOperationException("未知港口补给");
                q = ProvisionRulesV1.Quote(issuedAt, book.Provisions, kind, units).Quote;
            }
            else q = Market.QuoteAt(issuedAt,side,itemId,units,covert,search).Quote;
            if (q == null || governed!=(q.Warrant!=null) || q.Gross != gross || q.Tax != tax || q.Delta != delta || q.Revision != revision)
                throw new InvalidOperationException("成交回执无法复核");
            var settledAt = new TradeContext(playerId, playerId, book.Revision, tick, book.Day, true,
                money, hold, book.Port(portId));
            if (seed.HasValue) settledAt = settledAt.ObserveWeather(seed.Value,model,apply?book.Office.Policy(portId,tick):null,search==SearchPenalty.None);
            TradePost post;
            var status = side == TradeSide.Provision
                ? ProvisionRulesV1.Prepare(settledAt, book.Provisions, orderId, q, out post)
                : Market.Prepare(settledAt, orderId, q, out post).Status;
            if (status != TradeStatus.Ready)
                throw new InvalidOperationException("无法重放资金、货物或修理变化");
            book.Record(post.Receipt);
            money = post.MoneyAfter;
            hull = post.HullAfter;
            if (post.CargoAfter == 0) cargo.Remove(itemId);
            else if (post.CargoAfter.HasValue) cargo[itemId] = post.CargoAfter.Value;
        }
    }
}
