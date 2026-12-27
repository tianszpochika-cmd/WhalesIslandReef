using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Whalebone.Agent;
using Whalebone.Systems.Crew;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;

namespace Whalebone.Gameplay
{
    /// <summary>一个在岗角色的一次交互。只负责会话生命周期，舵权与命令由各系统裁决。</summary>
    internal sealed class CrewConversation : IDisposable
    {
        private const string Pledge = "captain_pledge";
        private readonly PlayerState owner;
        private readonly ShipState ship;
        private readonly CrewOrders orders;
        private readonly HarborGatewayClient gateway;
        private readonly DialogueSession session;
        private readonly Func<bool> inReach;
        private CancellationTokenSource pending;
        private long orderId;
        private long requestId;
        private bool closed;
        private AgentReply proposal;

        internal CrewMember Member { get; }
        internal bool Eligible => !closed && ReferenceEquals(GameState.CurrentPlayer, owner) &&
            ReferenceEquals(GameState.CurrentShip, ship) && ship.CrewIds.Contains(Member.Id) &&
            GameState.CrewAgents.Contains(Member) && inReach();
        internal bool Busy => pending != null;
        internal bool Available => gateway.Available;
        internal ChatTransportStatus Status => gateway.Status;
        internal float AffinityDelta => session.LastAffinityDelta;
        internal bool HasProposal => proposal != null;
        internal string ProposedAction => proposal?.Action;
        internal string[] ProposedArgs => proposal?.ActionArgs;

        internal CrewConversation(CrewMember member, FishingBoat boat, Func<bool> inReach)
        {
            owner = GameState.CurrentPlayer ?? throw new InvalidOperationException("没有船长");
            ship = GameState.CurrentShip ?? throw new InvalidOperationException("没有船只");
            Member = member;
            this.inReach = inReach;
            orders = new CrewOrders(boat, member, () => Eligible);
            gateway = HarborGatewayClient.ForSession(member.Id);
            session = new DialogueSession(member, gateway, retryInvalid: false, timeoutMs: 24000, canCommit: () => Eligible);
        }

        // 只投影船长自己记录的承诺。摘要、隐藏事件和私人关系不进入 UI。
        internal IReadOnlyList<string> Pledges() => Member.Memory.ExportSnapshot().Events
            .Where(e => e.Kind == Pledge).Reverse().Take(3).Select(e => e.Text).ToArray();

        internal bool Promise(string statement)
        {
            if (!Eligible || Busy || string.IsNullOrWhiteSpace(statement) || statement.Length > 160) return false;
            if (Member.Memory.ExportSnapshot().Events.Any(e => e.Kind == Pledge && e.Text == statement))
                return false;
            Member.Memory.RecordEvent(Pledge, statement, .95f);
            proposal = null;
            return true;
        }

        internal async Task<AgentReply> Send(string statement)
        {
            if (!Eligible || Busy) throw new InvalidOperationException("会话不可用");
            proposal = null;
            var lease = pending = new CancellationTokenSource();
            try
            {
                var reply = await session.SpeakAsync(statement, checked(++requestId), lease.Token);
                lease.Token.ThrowIfCancellationRequested();
                if (!Eligible) throw new OperationCanceledException();
                if (reply.IsValid && reply.Action != "none") proposal = reply;
                return reply;
            }
            finally
            {
                if (pending == lease) pending = null;
                lease.Dispose();
            }
        }

        internal OrderOutcome Confirm()
        {
            var accepted = proposal;
            proposal = null;
            return accepted == null ? OrderOutcome.None : Issue(accepted.Action, accepted.ActionArgs);
        }

        internal OrderOutcome Issue(string action, params string[] args)
        {
            proposal = null;
            return Busy ? OrderOutcome.Refused : orders.Issue(checked(++orderId), action, args);
        }

        internal OrderOutcome HandOver(bool toCrew)
        {
            proposal = null;
            return Busy ? OrderOutcome.Refused : orders.HandOver(checked(++orderId), toCrew);
        }

        internal void Cancel()
        {
            proposal = null;
            pending?.Cancel();
        }

        public void Dispose()
        {
            if (closed) return;
            closed = true;
            Cancel();
            session.Dispose();
            gateway.Dispose();
        }
    }
}
