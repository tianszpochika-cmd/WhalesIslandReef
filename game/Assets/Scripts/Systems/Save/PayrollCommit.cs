using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Whalebone.Systems.Crew;
using Whalebone.Systems.Economy;

namespace Whalebone.Systems.Save
{
    /// <summary>统一锁序直到回读校验、COMMIT 和内存发布完成。仅用于本机主线程同步支付。</summary>
    internal sealed class PayrollLocks : IDisposable
    {
        private readonly CrewMember[] members;
        private int acquired;

        internal PayrollLocks(IReadOnlyList<CrewMember> source)
        {
            members = new List<CrewMember>(source).ToArray();
            Array.Sort(members, (a, b) => string.CompareOrdinal(a.Id, b.Id));
            try
            {
                foreach (var member in members)
                {
                    Monitor.Enter(member.PaymentGate);
                    acquired++;
                }
            }
            catch { Dispose(); throw; }
        }

        public void Dispose()
        {
            while (acquired > 0) Monitor.Exit(members[--acquired].PaymentGate);
        }
    }

    /// <summary>分别请求经济与船员系统的候选。存档只协调持久化与核对，不计算金额或态度。</summary>
    internal sealed class PayrollCommit
    {
        internal readonly PayrollReceipt Receipt;
        private readonly Dictionary<string, CrewPayReaction> changes = new Dictionary<string, CrewPayReaction>(StringComparer.Ordinal);
        private readonly Dictionary<string, CrewMember> live = new Dictionary<string, CrewMember>(StringComparer.Ordinal);

        internal PayrollCommit(PayrollPreview calculation, string id, long tick, int through,
            IReadOnlyList<CrewMember> crew)
        {
            foreach (var member in crew) live.Add(member.Id, member);
            var lines = new List<PayLine>();
            foreach (var planned in calculation.Members)
            {
                var member = live[planned.CrewId];
                var change = CrewPayReaction.Seal(member, PayrollCodec.CrewInput(id, calculation, planned));
                if (!change.Validate(member) || change.Result.Replayed)
                    throw new InvalidDataException("船员状态已变或收款记忆与流水不符");
                changes.Add(member.Id, change);
                var result = change.Result;
                lines.Add(planned.WithReaction(result.MoraleDelta, result.LoyaltyDelta, result.EventText));
            }
            Receipt = new PayrollReceipt(calculation, lines, id, tick, through);
        }

        internal CrewSnapshot After(CrewMember member)
        {
            // 只有 v1 增员过渡路径允许存在不参加本次薪酬的在船人员。
            if (!changes.TryGetValue(member.Id, out var change))
            {
                if (!ReferenceEquals(live[member.Id], member)) throw new InvalidOperationException("非收款成员被替换");
                return member.Capture();
            }
            if (!change.Validate(member)) throw new InvalidOperationException("提交前船员状态已变");
            return change.After;
        }

        internal bool Matches(IReadOnlyList<CrewMember> saved)
        {
            if (saved.Count != live.Count) return false;
            foreach (var member in saved)
            {
                if (!live.TryGetValue(member.Id, out var original)) return false;
                string expected = SaveJson.Stringify(CrewAgentCodec.ToRow(After(original)));
                string actual = SaveJson.Stringify(CrewAgentCodec.ToRow(member.Capture()));
                if (actual != expected) return false;
            }
            return true;
        }

        internal void Publish(PlayerState player)
        {
            // 成员锁覆盖整个交易，提交和发布之间无场景回调。
            foreach (var change in changes.Values)
                if (!change.Publish()) throw new InvalidOperationException("成员收款已落盘，内存失效，请重新载入");
            Receipt.PublishBalance(ref player.Money);
        }
    }
}
