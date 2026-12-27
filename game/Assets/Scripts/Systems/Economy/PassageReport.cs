using System;
using System.Collections.Generic;

namespace Whalebone.Systems.Economy
{
    /// <summary>海港整备、真实离泊和待确认返港。历史账本本身不能证明到港。</summary>
    public enum PassagePhase { Unregistered, Preparing, AtSea, Returned }

    /// <summary>返港记录、确认、重试与重新审核的完整状态。</summary>
    public enum PassageStatus { Registered, Departed, Confirmed, Replay, Unchanged, NotReturned, ReviewAgain,
        Conflict, Unavailable, Invalid, SaveFailed, Returned, Ready, InsufficientFunds, NoProfit, MissingCost,
        RosterChanged, NoCrew, MissingReturn, MissingCrew }

    /// <summary>可追溯到采购单的余货。期初无凭证的货物，来源订单和剩余成本均为空。</summary>
    public sealed class InventoryLot
    {
        public string ItemId { get; }
        public string BuyOrderId { get; }
        public int Units { get; }
        public long? Cost { get; }

        internal InventoryLot(string item, string order, int units, long? cost)
        {
            ItemId = item;
            BuyOrderId = order;
            Units = units;
            Cost = cost;
        }
    }

    /// <summary>一次销售按来源批次拆分的份额。净收款以同一销售订单为分母。</summary>
    public sealed class SoldLot
    {
        public string BuyOrderId { get; }
        public string SellOrderId { get; }
        public string ItemId { get; }
        public int Units { get; }
        public long Proceeds { get; }
        public long? Cost { get; }

        internal SoldLot(string source, TradeReceipt sale, int units, long proceeds, long? cost)
        {
            BuyOrderId = source;
            SellOrderId = sale.OrderId;
            ItemId = sale.Quote.ItemId;
            Units = units;
            Proceeds = proceeds;
            Cost = cost;
        }
    }

    /// <summary>按已售与损失批次核算经营结果。所有金额为整数银币，税已包含在收付内。</summary>
    public sealed class TradeStatement
    {
        public string PassageId { get; }
        public string ConfirmationId { get; }
        public string HomePort { get; }
        public int AfterSequence { get; }
        public int ThroughSequence { get; }
        public long? FirstTradeTick => Receipts.Count == 0 ? (long?)null : Receipts[0].Tick;
        public long? DepartureTick { get; }
        public long? ClosedTick { get; }
        public long CashBefore { get; }
        public long CashAfter { get; }
        public long CashChange => checked(CashAfter - CashBefore);
        public long Purchases { get; }
        public long Sales { get; }
        public long Repairs { get; }
        /// <summary>本账期实际付给柜台的食水采购价及该单税，不对免费收集或消耗再次定价。</summary>
        public long ProvisionSpend { get; }
        public long? OperatingBeforeWages => checked(TradeResult - ProvisionSpend);
        public long TaxesIncluded { get; }
        public long Fines { get; }
        public long SeizedUnits { get; }
        public long CostOfKnownSales { get; }
        public long ProceedsWithoutCost { get; }
        public long UnitsWithoutCost { get; }
        public long OpeningCost { get; }
        public long RemainingCost { get; }
        /// <summary>本航次已核验的船货事件数，不计入贸易货单数量。</summary>
        public int HullEvents { get; }
        public long LostUnits { get; }
        public long SalvagedUnits { get; }
        public long UnknownLostUnits { get; }
        /// <summary>按原始采购顺序分摊的落货账面成本，不重复扣减现金。</summary>
        public long LostCargoCost { get; }
        /// <summary>港口装炮及补弹的实际银币支出，独立于贸易利润。</summary>
        public long SeaSpend { get; }
        /// <summary>收降得到的实物件数。不计入销售额。</summary>
        public long PrizeUnits { get; }
        /// <summary>主动交货或战败实际转给对方的件数。</summary>
        public long SurrenderedUnits { get; }
        /// <summary>按同一货物批次先入先出计算，已转让的货物不能再次落海或打捞。</summary>
        public long SurrenderedCost { get; }
        public long UnknownSurrenderedUnits { get; }
        public long KnownTradeResult => checked(Sales - ProceedsWithoutCost - CostOfKnownSales - Repairs - Fines -
            LostCargoCost - SurrenderedCost);
        /// <summary>售出或损失缺少成本凭证的货物时，真实利润未知，无法据此发放比例奖金。</summary>
        public long? TradeResult => UnitsWithoutCost > 0 || UnknownLostUnits > 0 || UnknownSurrenderedUnits > 0 ? (long?)null : KnownTradeResult;
        public long? ReturnTick { get; }
        public PayrollReceipt Payment { get; }
        public bool PayrollApplied => Payment != null && !Payment.Refused;
        /// <summary>换船差额属于资本支出，单列且不扣减本航次营业利润或分红基数。</summary>
        public long YardSpend { get; }
        /// <summary>装件工费计入资本支出，不进入航次经营损益或分成。</summary>
        public long RefitSpend { get; }
        public long TradeCashChange => checked(CashChange + ProvisionSpend + YardSpend + RefitSpend + SeaSpend + (Payment?.Total ?? 0));
        public IReadOnlyList<TradeReceipt> Receipts { get; }
        public IReadOnlyList<SoldLot> SalesByLot { get; }
        public IReadOnlyList<InventoryLot> Inventory { get; }
        public IReadOnlyList<string> CrewIds { get; }

        internal TradeStatement(TradeCosts.Part part, string passage, string home, long? departure,
            long? close, string confirmation, IReadOnlyList<string> crew,
            long? returnTick = null, PayrollReceipt payment = null)
        {
            PassageId = passage;
            HomePort = home;
            ConfirmationId = confirmation;
            DepartureTick = departure;
            ClosedTick = close;
            ReturnTick = returnTick;
            Payment = payment;
            AfterSequence = part.Start;
            ThroughSequence = checked(part.Start + part.Trades.Count);
            CashBefore = part.Before;
            CashAfter = part.After;
            Purchases = part.Purchases;
            Sales = part.Sales;
            Repairs = part.Repairs;
            ProvisionSpend = part.Provisions;
            YardSpend = part.YardSpend;
            RefitSpend = part.RefitSpend;
            SeaSpend = part.SeaSpend;
            PrizeUnits = part.PrizeUnits;
            SurrenderedUnits = part.SurrenderedUnits;
            SurrenderedCost = part.SurrenderedCost;
            UnknownSurrenderedUnits = part.UnknownSurrenderedUnits;
            HullEvents = part.HullEvents;
            LostUnits = part.LostUnits;
            SalvagedUnits = part.SalvagedUnits;
            UnknownLostUnits = part.UnknownLostUnits;
            LostCargoCost = part.LostCargoCost;
            TaxesIncluded = part.Taxes;
            Fines=part.Fines;
            SeizedUnits=part.Seized;
            CostOfKnownSales = part.Sold;
            ProceedsWithoutCost = part.UnknownNet;
            UnitsWithoutCost = part.UnknownCount;
            OpeningCost = part.Opening;
            RemainingCost = part.Remaining;
            Receipts = part.Trades.AsReadOnly();
            SalesByLot = part.Splits.AsReadOnly();
            Inventory = part.Lots.AsReadOnly();
            CrewIds = new List<string>(crew).AsReadOnly();
            checked
            {
                if (TradeCashChange != Sales - Purchases - Repairs - Fines ||
                    OpeningCost + Purchases != CostOfKnownSales + LostCargoCost + SurrenderedCost + RemainingCost ||
                    TradeCashChange != KnownTradeResult + ProceedsWithoutCost + OpeningCost - RemainingCost)
                    throw new InvalidOperationException("航次收支或存货成本不守恒");
            }
        }
    }

    /// <summary>绑定一份已提交的真实世界。历史未登记期间无法凭商户 ID 反推航线。</summary>
    public sealed class PassageReport
    {
        public string WorldId { get; }
        public string ShipId { get; }
        public string SaveRevision { get; }
        public PassagePhase Phase { get; }
        public TradeStatement BeforeRegistration { get; }
        public IReadOnlyList<TradeStatement> Closed { get; }
        public TradeStatement Current { get; }
        public bool CanConfirm => Phase == PassagePhase.Returned;

        /// <summary>仅累加确有收款凭证的旧航次。拒付和未计薪的历史记录均不发放。</summary>
        public long PaidTo(string crewId)
        {
            long total = 0;
            foreach (var account in Closed)
                if (account.Payment != null)
                    foreach (var member in account.Payment.Members)
                        if (member.CrewId == crewId) total = checked(total + member.Total);
            return total;
        }

        internal PassageReport(string world, string ship, string revision, PassagePhase phase,
            TradeStatement prior, List<TradeStatement> closed, TradeStatement current)
        {
            WorldId = world;
            ShipId = ship;
            SaveRevision = revision;
            Phase = phase;
            BeforeRegistration = prior;
            Closed = closed.AsReadOnly();
            Current = current;
        }
    }
}
