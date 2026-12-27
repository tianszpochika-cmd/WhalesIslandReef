using System;
using Whalebone.Systems.Navigation;

namespace Whalebone.Systems.Economy
{
    /// <summary>首船换购的独立资本支出凭证。登记号不变，货舱、船员与既有回执不重新开账。</summary>
    public sealed class YardReceipt
    {
        internal const string Source = "shipyard-v1";
        internal const string Original = "small_fishing";
        internal const string Replacement = "sloop";
        public string ConfirmationId { get; }
        public string Owner { get; }
        public string ShipId { get; }
        public string PortId => Goods.Town;
        public string FromType => Original;
        public string ToType => Replacement;
        public string PassageId { get; }
        public int PassageNumber { get; }
        /// <summary>已成交货单游标，不计薪酬和本次换船。</summary>
        public int ThroughSequence { get; }
        /// <summary>包含本次换船的全资产流水序号。</summary>
        public long PostingSequence { get; }
        public long Revision { get; }
        public long Tick { get; }
        public int AgeDays { get; }
        public int OldHull { get; }
        public int Charge { get; }
        public int Allowance { get; }
        public int Due => Charge - Allowance;
        public int MoneyBefore { get; }
        public int MoneyAfter { get; }

        internal YardReceipt(MarketBook book, string owner, string shipId, string confirmation,
            string passageId, int number, long tick, int funds, int hull)
        {
            long day = MarketRulesV1.DayAt(tick);
            var current = HullDesign.Find(Original);
            var target = HullDesign.Find(Replacement);
            if (book.Yard != null || number < 1 || day < book.Day || string.IsNullOrWhiteSpace(owner) ||
                string.IsNullOrWhiteSpace(shipId) || !Market.ValidId(confirmation) || !Market.ValidId(passageId) ||
                book.Find(confirmation) != null || current == null || target == null ||
                current.ListPrice != 300 || current.MaxHull != 60 || target.ListPrice != 3000 || target.MaxHull != 150)
                throw new InvalidOperationException("船坞报价与首船规则不符");
            AgeDays = checked((int)day);
            var price = ShipyardEstimate.Exchange(funds, current.ListPrice, AgeDays, hull, current.MaxHull, target.ListPrice);
            if (!price.Affordable || price.Due <= 0) throw new InvalidOperationException("换船差额或余额无效");
            ConfirmationId = confirmation;
            Owner = owner;
            ShipId = shipId;
            PassageId = passageId;
            PassageNumber = number;
            ThroughSequence = book.Count;
            PostingSequence = checked(book.PostingCount + 1);
            Revision = checked(PostingSequence + day);
            Tick = tick;
            OldHull = hull;
            MoneyBefore = funds;
            MoneyAfter = checked((int)price.ProjectedBalance);
            Charge = price.Charge;
            Allowance = price.Allowance;
        }

        internal bool Same(YardReceipt other) => other != null && other.ConfirmationId == ConfirmationId &&
            other.Owner == Owner && other.ShipId == ShipId && other.PassageId == PassageId &&
            other.PassageNumber == PassageNumber && other.ThroughSequence == ThroughSequence &&
            other.PostingSequence == PostingSequence && other.Revision == Revision && other.Tick == Tick &&
            other.AgeDays == AgeDays && other.OldHull == OldHull && other.Charge == Charge &&
            other.Allowance == Allowance && other.MoneyBefore == MoneyBefore && other.MoneyAfter == MoneyAfter;
    }
}
