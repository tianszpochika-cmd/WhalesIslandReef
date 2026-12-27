using Whalebone.Systems.Factions;
using System;
using System.Collections.Generic;
using Whalebone.Systems.Navigation;

namespace Whalebone.Systems.Economy
{
    /// <summary>本地账簿工作副本。初始供需、跨日补库、历史成交与现场成交都由经济规则推进。</summary>
    internal sealed class MarketBook
    {
        private readonly Dictionary<string, TradeReceipt> receipts = new Dictionary<string, TradeReceipt>(StringComparer.Ordinal);
        private readonly List<TradeReceipt> weatherOrders = new List<TradeReceipt>();
        internal IReadOnlyList<TradeReceipt> WeatherOrders => weatherOrders;
        internal TradePort Town { get; private set; }
        internal TradePort Village { get; private set; }
        internal readonly ProvisionStock Provisions = new ProvisionStock();
        internal readonly ForeignOffice Office=new ForeignOffice();
        internal int Count => receipts.Count;
        internal long Day => Town.DayCursor;
        // 一天一次调度，日数和资产流水数完全决定账簿修订号，快进不改变结果。
        internal int PayrollCount { get; private set; }
        internal YardReceipt Yard { get; private set; }
        private readonly List<SeaReceipt> sea = new List<SeaReceipt>();
        private readonly HashSet<string> seaIds = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> ended = new HashSet<string>(StringComparer.Ordinal);
        internal IReadOnlyList<SeaReceipt> SeaOrders => sea;
        internal bool HasSea(string id) => seaIds.Contains(id);
        internal bool SeaClosed(string battle) => ended.Contains(battle);
        internal int Guns { get; private set; }
        // 余量始终含挂在炮位上但尚未发射的整件。同一件从库转到炮位不会重复计重或计费。
        internal int Solid { get; private set; }
        internal int Chain { get; private set; }
        internal int Grape { get; private set; }
        private string activeBattle;
        private readonly List<RefitReceipt> refits = new List<RefitReceipt>();
        private readonly HashSet<string> refitIds = new HashSet<string>(StringComparer.Ordinal);
        internal IReadOnlyList<RefitReceipt> Refits => refits;
        internal TrialRefit Fitted { get; private set; }
        internal bool HasRefit(string id) => refitIds.Contains(id);
        private readonly List<HullPosting> losses = new List<HullPosting>();
        private readonly Dictionary<string, HullPosting> sources =
            new Dictionary<string, HullPosting>(StringComparer.Ordinal);
        private readonly HashSet<string> salvaged = new HashSet<string>(StringComparer.Ordinal);
        internal IReadOnlyList<HullPosting> HullPostings => losses;
        internal int HullPostingCount => losses.Count;
        internal string LastHullId => losses.Count == 0 ? null : losses[losses.Count - 1].Id;
        internal bool AwaitingTow => losses.Count > 0 && losses[losses.Count - 1].Kind == "wreck";
        internal bool Recovered(string id) => salvaged.Contains(id);
        internal HullPosting FindHull(string id) =>
            id != null && sources.TryGetValue(id, out var record) ? record : null;
        internal long PostingCount => checked((long)Count + PayrollCount + HullPostingCount + refits.Count + sea.Count + (Yard == null ? 0 : 1));
        internal long Revision => checked(1 + Day + PostingCount);

        internal void RecordSea(SeaReceipt receipt)
        {
            var prior = sea.Count == 0 ? null : sea[sea.Count-1];
            if (receipt == null || AwaitingTow || receipt.PostingSequence != PostingCount+1 ||
                receipt.ThroughSequence != Count || receipt.Revision != 1+PostingCount+MarketRulesV1.DayAt(receipt.Tick) ||
                receipt.ShipTypeId != (Yard?.ToType ?? YardReceipt.Original) || HasSea(receipt.Id) ||
                receipt.GunsBefore != Guns || activeBattle != null && activeBattle != receipt.BattleId ||
                prior != null && (prior.Owner != receipt.Owner || prior.ShipId != receipt.ShipId ||
                    prior.PassageNumber > receipt.PassageNumber || prior.Tick > receipt.Tick ||
                    prior.Kind == SeaTrade.Fire && receipt.Kind == SeaTrade.Fire && prior.Tick == receipt.Tick))
                throw new InvalidOperationException("海上流水的归属、动作次序或装备不符");
            Advance(MarketRulesV1.DayAt(receipt.Tick));
            sea.Add(receipt);
            seaIds.Add(receipt.Id);
            Guns = receipt.GunsAfter;
            Solid = receipt.SolidAfter;
            Chain = receipt.ChainAfter;
            Grape = receipt.GrapeAfter;
            if (receipt.Kind == SeaTrade.Fire) activeBattle = receipt.BattleId;
            else if (!receipt.AtPort)
            {
                ended.Add(receipt.BattleId);
                activeBattle = null;
            }
        }

        internal void RecordRefit(RefitReceipt receipt)
        {
            var prior = refits.Count == 0 ? null : refits[refits.Count-1];
            if (receipt == null || AwaitingTow || receipt.PostingSequence != PostingCount + 1 ||
                receipt.ThroughSequence != Count || receipt.Before != Fitted ||
                receipt.Revision != 1 + PostingCount + MarketRulesV1.DayAt(receipt.Tick) ||
                receipt.ShipTypeId != (Yard?.ToType ?? YardReceipt.Original) ||
                HasSea(receipt.Id) || HasRefit(receipt.Id) || Find(receipt.Id) != null || FindHull(receipt.Id) != null ||
                Yard?.ConfirmationId == receipt.Id || prior != null && (prior.Tick > receipt.Tick ||
                    prior.PassageNumber > receipt.PassageNumber || prior.Owner != receipt.Owner ||
                    prior.ShipId != receipt.ShipId))
                throw new InvalidOperationException("改装过账与已登记的船只或流水不符");
            Advance(MarketRulesV1.DayAt(receipt.Tick));
            refits.Add(receipt);
            refitIds.Add(receipt.Id);
            Fitted = receipt.After;
        }

        internal void RecordHull(HullPosting record)
        {
            var previous = losses.Count == 0 ? null : losses[losses.Count - 1];
            string exchange = record?.Kind == "broadside" ? record.PassageId + "_sea" : null;
            if (exchange != null && (SeaClosed(exchange) || activeBattle != null && activeBattle != exchange))
                throw new InvalidOperationException("已结案或其他战局不能继续结算本船战损");
            if (record == null || record.PostingSequence != PostingCount + 1 || record.ThroughSequence != Count ||
                record.Revision != 1 + PostingCount + MarketRulesV1.DayAt(record.Tick) ||
                record.ShipTypeId != (Yard?.ToType ?? YardReceipt.Original) ||
                AwaitingTow != (record.Kind == "tow") || sources.ContainsKey(record.Id) || HasRefit(record.Id) || HasSea(record.Id) ||
                previous != null && (previous.Tick > record.Tick || previous.PassageNumber > record.PassageNumber ||
                    previous.Owner != record.Owner || previous.ShipId != record.ShipId) ||
                record.RecoveredFrom != null && (Recovered(record.RecoveredFrom) || FindHull(record.RecoveredFrom) == null))
                throw new InvalidOperationException("损失流水的顺序、船籍或来源重复");
            Advance(MarketRulesV1.DayAt(record.Tick));
            sources.Add(record.Id, record);
            losses.Add(record);
            if (record.RecoveredFrom != null) salvaged.Add(record.RecoveredFrom);
            if (exchange != null) activeBattle = exchange;
            if (record.Kind == "wreck" && activeBattle != null)
            {
                ended.Add(activeBattle);
                activeBattle = null;
            }
        }

        internal void RecordPayroll()
        {
            if (AwaitingTow || activeBattle != null) throw new InvalidOperationException("未拖救或战斗未结束，不能发薪");
            PayrollCount = checked(PayrollCount + 1);
        }

        internal void RecordYard(YardReceipt receipt)
        {
            if (receipt == null || Yard != null || AwaitingTow || FindHull(receipt.ConfirmationId) != null ||
                receipt.ThroughSequence != Count || HasRefit(receipt.ConfirmationId) || HasSea(receipt.ConfirmationId) ||
                receipt.PostingSequence != PostingCount + 1 || receipt.AgeDays < Day ||
                receipt.Revision != 1 + receipt.AgeDays + PostingCount || Find(receipt.ConfirmationId) != null)
                throw new InvalidOperationException("船坞凭证过期、重复或顺序不符");
            Advance(receipt.AgeDays);
            Yard = receipt;
            Fitted = TrialRefit.None; // 旧改装随旧船收回，初次交付的新船没有实装件。
        }

        internal const int RulesVersion = MarketRulesV1.Version;
        internal static MarketBook Empty() => new MarketBook
        {
            Town = MarketRulesV1.StartingPort(true),
            Village = MarketRulesV1.StartingPort(false)
        };

        // 事务回读必须逐项核验全部原始报价和订单身份，不能只比较账簿合计。
        internal bool SameJournal(MarketBook other)
        {
            if (other == null || !Provisions.Same(other.Provisions) || Revision != other.Revision || Day != other.Day || Count != other.Count) return false;
            if (PayrollCount != other.PayrollCount || (Yard == null ? other.Yard != null : !Yard.Same(other.Yard))) return false;
            if (Guns != other.Guns || Solid != other.Solid || Chain != other.Chain || Grape != other.Grape ||
                activeBattle != other.activeBattle || sea.Count != other.sea.Count) return false;
            for (int i = 0; i < sea.Count; ++i)
                if (!sea[i].Same(other.sea[i])) return false;
            if (Fitted != other.Fitted || refits.Count != other.refits.Count) return false;
            for (int i = 0; i < refits.Count; i++)
                if (!refits[i].Same(other.refits[i])) return false;
            if (HullPostingCount != other.HullPostingCount) return false;
            for (int i = 0; i < losses.Count; i++)
                if (!losses[i].Same(other.losses[i])) return false;
            foreach (var pair in receipts)
            {
                var actual = other.Find(pair.Key);
                if (actual == null || actual.Tick != pair.Value.Tick || actual.Revision != pair.Value.Revision ||
                    !pair.Value.Quote.SameRequest(actual.Quote)) return false;
            }
            return true;
        }

        internal TradePort Port(string id) => id == MarketRulesV1.Town ? Town : id == MarketRulesV1.Village ? Village : null;

        internal TradeReceipt Find(string id) =>
            id != null && receipts.TryGetValue(id, out var receipt) ? receipt : null;

        internal void Advance(long day)
        {
            if (day == Day) return;
            Provisions.Refresh(day - Day);
            Town = Refresh(Town);
            Village = Refresh(Village);

            TradePort Refresh(TradePort port)
            {
                var stock = new Dictionary<string, int>();
                foreach (var pair in port.Stock)
                    stock.Add(pair.Key, pair.Value + MarketRulesV1.SupplyDelta(port.Id, pair.Key, pair.Value, port.DayCursor, day));
                return new TradePort(port.Id, port.Cash, port.Treasury, port.TariffBps, port.EventBps, day, stock);
            }
        }

        internal void Record(TradeReceipt receipt)
        {
            var q = receipt.Quote;
            if (AwaitingTow || activeBattle != null || HasSea(receipt.OrderId) || HasRefit(receipt.OrderId) || FindHull(receipt.OrderId) != null || !Market.ValidId(receipt.OrderId) ||
                Yard?.ConfirmationId == receipt.OrderId || q.Revision != Revision ||
                receipt.Tick < q.Issued || receipt.Tick >= q.Expires || Find(receipt.OrderId) != null)
                throw new InvalidOperationException("订单时间、版本或身份不合法");
            var port = Port(q.PortId) ?? throw new InvalidOperationException("交易港不存在");
            var after = q.Side == TradeSide.Provision ? Provisions.Deliver(port, q) : WarrantPrice.AfterOrder(port, q);
            if (after.Cash < 0) throw new InvalidOperationException("商户无力支付");
            Office.Record(receipt);
            if (port.Id == MarketRulesV1.Town) Town = after;
            else Village = after;
            receipts.Add(receipt.OrderId, receipt);
            if (q.Weather != null) weatherOrders.Add(receipt);
        }
    }
}
