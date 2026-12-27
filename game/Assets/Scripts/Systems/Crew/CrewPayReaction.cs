using System;
using System.Linq;

namespace Whalebone.Systems.Crew
{
    /// <summary>仅接收经济所有者已裁决的整笔支付事实。个人分摊不得推断或修改船长余额。</summary>
    public readonly struct CrewPayment
    {
        /// <summary>出发名册中的收款人。</summary>
        public string CrewId { get; }
        /// <summary>同一次结算中所有收款人共享的稳定标识。</summary>
        public string SettlementId { get; }
        /// <summary>账本裁决的应付工资。</summary>
        public int WagesDue { get; }
        /// <summary>实际支付的工资。</summary>
        public int WagesPaid { get; }
        /// <summary>该成员分得的应付分红或犒赏。</summary>
        public int DividendDue { get; }
        /// <summary>实际支付的分红或犒赏。</summary>
        public int DividendPaid { get; }
        /// <summary>是否明确拒付。</summary>
        public bool Refused { get; }
        /// <summary>本次航次起始物理步。</summary>
        public long FromTick { get; }
        /// <summary>本次航次到达物理步。</summary>
        public long ToTick { get; }
        /// <summary>额外犒赏由结算选项显式指定。</summary>
        public bool Reward { get; }

        /// <summary>工资只允许全额支付或明确拒付。犒赏与普通分红的个人分配均由账本传入。</summary>
        public CrewPayment(string crewId, string settlementId, int wagesDue, int wagesPaid,
            int dividendDue, int dividendPaid, bool refused, long fromTick, long toTick, bool reward = false)
        {
            if (string.IsNullOrWhiteSpace(crewId) || string.IsNullOrEmpty(settlementId) || settlementId.Length > 64 ||
                settlementId.Any(c => !(c >= '0' && c <= '9' || c >= 'a' && c <= 'z' ||
                    c >= 'A' && c <= 'Z' || c == '_' || c == '-')))
                throw new ArgumentException("收款人或结算标识无效");
            if (fromTick < 0 || toTick <= fromTick || toTick == long.MaxValue || wagesDue <= 0 ||
                dividendDue < 0 || dividendPaid != dividendDue || (long)wagesDue + dividendDue > int.MaxValue ||
                (refused ? wagesPaid != 0 || dividendPaid != 0 || reward : wagesPaid != wagesDue))
                throw new ArgumentException("薪酬时段、应付或实付不符");
            CrewId = crewId;
            SettlementId = settlementId;
            WagesDue = wagesDue;
            WagesPaid = wagesPaid;
            DividendDue = dividendDue;
            DividendPaid = dividendPaid;
            Refused = refused;
            FromTick = fromTick;
            ToTick = toTick;
            Reward = reward;
        }

        internal string Describe()
        {
            long day = ToTick / 60000 + (ToTick % 60000 + 20000) / 60000 + 1;
            string share = Reward ? "犒赏" : "分红";
            string action = Refused ? "船长拒付" : "已结算";
            return FormattableString.Invariant($"第{day}日，航次 {FromTick}–{ToTick} 步，{action}。工资应付{WagesDue}、实收{WagesPaid}，{share}应付{DividendDue}、实收{DividendPaid}银币。");
        }
    }

    /// <summary>单名成员的实际反应。首次结算结果随经济账本保存，重复请求不得再给角色记账。</summary>
    public readonly struct CrewPayResult
    {
        /// <summary>收款成员标识。</summary>
        public string Id { get; }
        /// <summary>与付款输入相同的船员标识。</summary>
        public string CrewId => Id;
        /// <summary>航次结算唯一标识。</summary>
        public string SettlementId { get; }
        /// <summary>边界钳制和正向特质修正后的实际士气变化。</summary>
        public float MoraleDelta { get; }
        /// <summary>边界钳制后的实际忠诚变化。</summary>
        public float LoyaltyDelta { get; }
        /// <summary>已核验的船员记忆文本。</summary>
        public string EventText { get; }
        /// <summary>原结算已有同笔内容时为真。</summary>
        public bool Replayed { get; }

        internal CrewPayResult(CrewPayment payment, float morale, float loyalty, string text, bool replay)
        {
            Id = payment.CrewId;
            SettlementId = payment.SettlementId;
            MoraleDelta = morale;
            LoyaltyDelta = loyalty;
            EventText = text;
            Replayed = replay;
        }
    }

    /// <summary>只在当前成员的独立副本试算。存档宿主提交前验证，事务成功后在原对象上发布。</summary>
    internal sealed class CrewPayReaction
    {
        internal const string Prefix = "payroll:";
        private readonly CrewMember target;
        private readonly CrewSnapshot before, after;
        private bool published;
        internal CrewSnapshot Before => new CrewMember(before).Capture();
        internal CrewSnapshot After => new CrewMember(after).Capture();
        /// <summary>供账本保存的实际变化。</summary>
        public CrewPayResult Result { get; }

        internal static CrewPayReaction Seal(CrewMember member, CrewPayment payment)
        {
            if (member == null || member.Id != payment.CrewId || payment.WagesDue <= 0)
                throw new ArgumentException("收入不能归属于其他船员");
            return new CrewPayReaction(member, payment);
        }

        private CrewPayReaction(CrewMember member, CrewPayment payment)
        {
            target = member;
            before = member.PaymentBaseline();
            var copy = new CrewMember(before);
            string kind = Prefix + payment.SettlementId;
            string text = payment.Describe();
            var prior = before.Memory.Events.SingleOrDefault(e => e.Kind == kind);
            if (prior != null && prior.Text != text)
                throw new InvalidOperationException("同一结算标识已有不同的收款记录");
            if (prior == null)
            {
                copy.Stats.ApplyPayment(payment);
                copy.Memory.AppendPayment(new MemoryEvent(kind, text, payment.Refused ? .95f : .8f));
            }
            after = copy.Capture();
            Result = new CrewPayResult(payment, after.Morale - before.Morale, after.Loyalty - before.Loyalty,
                text, prior != null);
        }

        internal bool Validate(CrewMember member) => ReferenceEquals(member, target) && member.CheckPayment(this, false);
        internal bool Publish() => target.CheckPayment(this, true);

        // 由 CrewMember 在原有角色锁内调用，避免提交和对话、退役或其他工资候选交错。
        internal bool CheckLocked(CrewMember member, bool commit)
        {
            if (published || !ReferenceEquals(member, target) || !System.Threading.Monitor.IsEntered(target.PaymentGate)) return false;
            var current = member.Capture();
            if (current.Role != before.Role || current.Morale != before.Morale || current.Loyalty != before.Loyalty ||
                current.Fatigue != before.Fatigue || current.Health != before.Health || current.Affinity != before.Affinity ||
                current.Memory.TurnCount != before.Memory.TurnCount || current.Memory.Events.Count != before.Memory.Events.Count)
                return false;
            if (!commit) return true;
            if (Result.Replayed) return false;
            member.Memory.AppendPayment(after.Memory.Events[after.Memory.Events.Count - 1].Copy());
            member.Stats.PublishPayment(after.Morale, after.Loyalty);
            published = true;
            return true;
        }
    }
}
