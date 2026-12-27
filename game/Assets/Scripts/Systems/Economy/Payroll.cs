using System;
using System.Collections.Generic;

namespace Whalebone.Systems.Economy
{
    /// <summary>只付工资、分红、犒赏、明确拒付。数字属于历史凭证，不能重新排序。</summary>
    public enum PayChoice { Wages = 0, Share = 1, Reward = 2, Refuse = 3 }

    /// <summary>单名成员的应收、实收及船员系统裁决的反应。金额单位为银币。</summary>
    public sealed class PayLine
    {
        public string CrewId { get; }
        public string Name { get; }
        public int WagesDue { get; }
        public int WagesPaid { get; }
        public int Bonus { get; }
        public int Total => checked(WagesPaid + Bonus);
        public float MoraleDelta { get; }
        public float LoyaltyDelta { get; }
        public string EventText { get; }

        internal PayLine(string crewId, string name, int due, int paid, int bonus,
            float morale = 0, float loyalty = 0, string text = "")
        {
            CrewId = crewId;
            Name = name;
            WagesDue = due;
            WagesPaid = paid;
            Bonus = bonus;
            MoraleDelta = morale;
            LoyaltyDelta = loyalty;
            EventText = text;
        }

        internal PayLine WithReaction(float morale, float loyalty, string text) =>
            new PayLine(CrewId, Name, WagesDue, WagesPaid, Bonus, morale, loyalty, text);
    }

    /// <summary>仅为本次复核提供的不可变预览。提交不接受 UI 指定任何金额。</summary>
    public class PayrollPreview
    {
        public PassageStatus Status { get; }
        public bool CanConfirm => Status == PassageStatus.Ready;
        public PayChoice Choice { get; }
        public string PassageId { get; }
        public long DepartureTick { get; }
        public long ReturnTick { get; }
        public int Days { get; }
        /// <summary>旧档出港人员在现有名册中缺席的人数。存在缺席时不能销账。</summary>
        public int MissingCrewCount { get; }
        public int WagesDue { get; }
        public int WagesPaid { get; }
        public int Bonus { get; }
        public int Total => checked(WagesPaid + Bonus);
        public int MoneyBefore { get; }
        public int MoneyAfter { get; }
        public long? ProfitAfterWages { get; }
        public IReadOnlyList<PayLine> Members { get; }
        public bool Refused => Choice == PayChoice.Refuse;

        internal PayrollPreview(PassageStatus status, PayChoice choice, string passageId = null,
            long departure = 0, long returned = 0, int days = 0, int due = 0, int paid = 0, int bonus = 0,
            int moneyBefore = 0, int moneyAfter = 0, long? margin = null, IReadOnlyList<PayLine> members = null, int missingCrew = 0)
        {
            Status = status;
            Choice = choice;
            PassageId = passageId;
            DepartureTick = departure;
            ReturnTick = returned;
            Days = days;
            MissingCrewCount = missingCrew;
            WagesDue = due;
            WagesPaid = paid;
            Bonus = bonus;
            MoneyBefore = moneyBefore;
            MoneyAfter = moneyAfter;
            ProfitAfterWages = margin;
            Members = new List<PayLine>(members ?? Array.Empty<PayLine>()).AsReadOnly();
        }

        internal PayrollPreview(PayrollPreview quote, IReadOnlyList<PayLine> members, PassageStatus status) :
            this(status, quote.Choice, quote.PassageId, quote.DepartureTick, quote.ReturnTick, quote.Days,
                quote.WagesDue, quote.WagesPaid, quote.Bonus, quote.MoneyBefore, quote.MoneyAfter, quote.ProfitAfterWages, members) { }
    }

    /// <summary>已确认的整船凭证。船长仅扣一次总额，成员分配合计严格等于支出。</summary>
    public sealed class PayrollReceipt : PayrollPreview
    {
        public string ConfirmationId { get; }
        public long PaidTick { get; }
        public int ThroughSequence { get; }

        internal PayrollReceipt(PayrollPreview quote, IReadOnlyList<PayLine> members, string id, long tick, int through)
            : base(quote, members, PassageStatus.Confirmed)
        {
            if (!quote.CanConfirm || !Market.ValidId(id) || tick < ReturnTick || through < 0 ||
                members.Count != quote.Members.Count) throw new InvalidOperationException("薪酬凭证无效");
            ConfirmationId = id;
            PaidTick = tick;
            ThroughSequence = through;
            for (int i = 0; i < members.Count; i++)
            {
                var a = members[i];
                var b = quote.Members[i];
                if (a.CrewId != b.CrewId || a.Name != b.Name || a.WagesDue != b.WagesDue ||
                    a.WagesPaid != b.WagesPaid || a.Bonus != b.Bonus || string.IsNullOrEmpty(a.EventText) ||
                    !(Math.Abs(a.MoraleDelta) <= 100 && Math.Abs(a.LoyaltyDelta) <= 100))
                    throw new InvalidOperationException("成员收款与核准方案不符");
            }
        }

        internal void PublishBalance(ref int balance) => balance = MoneyAfter;
    }

    /// <summary>薪酬规则 1。试算、提交和历史回放共用。本规则与行情报价互相独立。</summary>
    internal static class PayrollRulesV1
    {
        internal const int Version = 1;
        internal const string Source = "payroll-v1";
        internal const int DayTicks = 60000;

        internal static PayrollPreview Missing(PayChoice choice, TradeStatement report, int money,
            int departedCount, int missingCount)
        {
            long start = report.DepartureTick.Value, stop = report.ReturnTick.Value;
            try
            {
                int days = checked((int)(1 + (stop - start - 1) / DayTicks));
                int due = checked(days * departedCount);
                return new PayrollPreview(PassageStatus.MissingCrew, choice, report.PassageId, start, stop, days, due,
                    moneyBefore: money, moneyAfter: money, margin: checked(report.OperatingBeforeWages - due), missingCrew: missingCount);
            }
            catch (OverflowException) { return new PayrollPreview(PassageStatus.MissingCrew, choice, missingCrew: missingCount); }
        }

        internal static PayrollPreview Quote(PayChoice choice, string passageId, long start, long stop,
            int money, long? tradeResult, IReadOnlyList<string> ids, IReadOnlyList<string> names)
        {
            if (choice < PayChoice.Wages || choice > PayChoice.Refuse || string.IsNullOrWhiteSpace(passageId) ||
                start < 0 || stop <= start || stop == long.MaxValue || money < 0 || ids == null || names == null ||
                ids.Count != names.Count) return new PayrollPreview(PassageStatus.Invalid, choice);
            // 真正的空出港名册允许船长显式确认空工资单，不生成任何船员收款事件。
            if (ids.Count == 0 && choice != PayChoice.Wages) return new PayrollPreview(PassageStatus.NoCrew, choice);
            try
            {
                checked
                {
                    int days = (int)(1 + (stop - start - 1) / DayTicks);
                    int due = days * ids.Count;
                    int paid = choice == PayChoice.Refuse ? 0 : due;
                    long? margin = tradeResult - due;
                    int bonus = 0;
                    var status = PassageStatus.Ready;
                    if (choice == PayChoice.Share || choice == PayChoice.Reward)
                    {
                        if (!margin.HasValue) status = PassageStatus.MissingCost;
                        else if (margin.Value <= 0) status = PassageStatus.NoProfit;
                        else
                        {
                            // 先对全体的奖金池向下取整，再按稳定 ID 分摊余数。
                            int parts = choice == PayChoice.Reward ? 2 : 1;
                            bonus = (int)(margin.Value / 5 * parts + margin.Value % 5 * parts / 5);
                            if (bonus == 0) status = PassageStatus.NoProfit;
                        }
                    }
                    int total = paid + bonus;
                    if (status == PassageStatus.Ready && money < total) status = PassageStatus.InsufficientFunds;
                    var lines = new List<PayLine>(ids.Count);
                    for (int i = 0; i < ids.Count; i++)
                    {
                        if (string.IsNullOrWhiteSpace(ids[i]) || string.IsNullOrWhiteSpace(names[i]) ||
                            i > 0 && string.CompareOrdinal(ids[i - 1], ids[i]) >= 0)
                            return new PayrollPreview(PassageStatus.RosterChanged, choice);
                        lines.Add(new PayLine(ids[i], names[i], days, paid == 0 ? 0 : days,
                            bonus / ids.Count + (i < bonus % ids.Count ? 1 : 0)));
                    }
                    return new PayrollPreview(status, choice, passageId, start, stop, days, due, paid, bonus,
                        money, status == PassageStatus.Ready ? money - total : money, margin, lines);
                }
            }
            catch (OverflowException) { return new PayrollPreview(PassageStatus.Invalid, choice); }
        }
    }
}
