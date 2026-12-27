using System;
using System.Collections.Generic;
using Whalebone.Systems.Navigation;

namespace Whalebone.Systems.Economy
{
    /// <summary>一次有偿安装或免费拆除。只记录应付差额，现场宿主负责整笔提交后发布。</summary>
    internal sealed class RefitReceipt
    {
        internal const string Source = "refit-v1";
        internal string Id { get; }
        internal string Owner { get; }
        internal string ShipId { get; }
        internal string ShipTypeId { get; }
        internal string PortId => Goods.Town;
        internal string PassageId { get; }
        internal int PassageNumber { get; }
        internal int ThroughSequence { get; }
        internal long PostingSequence { get; }
        internal long Revision { get; }
        internal long Tick { get; }
        internal TrialRefit Before { get; }
        internal TrialRefit After { get; }
        internal int Hull { get; }
        internal int SlotsUsed { get; }
        internal int Kilograms { get; }
        internal int Charge { get; }
        internal int MoneyBefore { get; }
        internal int MoneyAfter { get; }

        internal RefitReceipt(MarketBook book, string owner, string ship, string type, string passage,
            int number, long tick, string id, TrialRefit target, int money, int hull, IDictionary<string,int> cargo)
        {
            if (book == null || book.AwaitingTow || !Market.ValidId(id) || book.Find(id) != null ||
                book.FindHull(id) != null || book.Yard?.ConfirmationId == id || book.HasRefit(id) ||
                string.IsNullOrWhiteSpace(owner) || string.IsNullOrWhiteSpace(ship) ||
                !Market.ValidId(passage) || number < 1 || tick < 0 || tick == long.MaxValue ||
                type != (book.Yard?.ToType ?? YardReceipt.Original) || money < 0 || cargo == null)
                throw new InvalidOperationException("改装归属、船型或确认编号不符");
            var design = HullDesign.Find(type) ?? throw new InvalidOperationException("未知改装船型");
            long day = MarketRulesV1.DayAt(tick);
            Before = book.Fitted;
            After = target;
            if (day < book.Day || hull < 0 || hull > design.MaxHull || hull * 2 < design.MaxHull ||
                (Before == TrialRefit.None) == (After == TrialRefit.None) || !HullSurvey.Allows(design, After))
                throw new InvalidOperationException("船况或改装位不允许本次变化");

            // 每笔历史按当时的有效舱限重算。货架只扩格，不改变吨位；拆架须保证原舱容纳全部货物。
            int original = RefitRules.Slots(type, Before);
            var hold = VesselLoading.Describe(ship, original, hull, design.MaxHull, cargo, type, Before);
            if (!hold.TryGetUsage(out int slots, out int kg) || slots > original || kg > design.CargoLimitKg)
                throw new InvalidOperationException("改装前实载不符");
            VesselLoading.CheckMass(cargo, RefitRules.Slots(type, After), null, type, After);
            int fee = After == TrialRefit.None ? 0 : ShipyardEstimate.Refit(money, design.ListPrice).Charge;
            if (fee > money) throw new InvalidOperationException("不能支付改装工费");
            Id = id;
            Owner = owner;
            ShipId = ship;
            ShipTypeId = type;
            PassageId = passage;
            PassageNumber = number;
            ThroughSequence = book.Count;
            PostingSequence = checked(book.PostingCount + 1);
            Revision = checked(PostingSequence + day);
            Tick = tick;
            Hull = hull;
            SlotsUsed = slots;
            Kilograms = kg;
            Charge = fee;
            MoneyBefore = money;
            MoneyAfter = checked(money-fee);
        }

        internal bool Same(RefitReceipt other) => other != null && Id == other.Id && Owner == other.Owner &&
            ShipId == other.ShipId && ShipTypeId == other.ShipTypeId && PassageId == other.PassageId &&
            PassageNumber == other.PassageNumber && ThroughSequence == other.ThroughSequence &&
            PostingSequence == other.PostingSequence && Revision == other.Revision && Tick == other.Tick &&
            Before == other.Before && After == other.After && Hull == other.Hull &&
            SlotsUsed == other.SlotsUsed && Kilograms == other.Kilograms && Charge == other.Charge &&
            MoneyBefore == other.MoneyBefore && MoneyAfter == other.MoneyAfter;
    }
}
