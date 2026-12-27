using System;
using System.Collections.Generic;

namespace Whalebone.Systems.Crew
{
    /// <summary>营火休息状态。持久值只能向末尾追加。</summary>
    public enum CampStatus
    {
        Ready, Started, Active, Completed, Cancelled, TooFar, NeedFire, Rain, NeedStores,
        NoEligibleCrew, DutyChanged, Interrupted, Unavailable, Invalid, SaveFailed, BackupFailed, Conflict, Replay
    }

    /// <summary>一次连续休息半个游戏小时，额外疲劳减免只在完整结束时结算。</summary>
    public static class CampRestRules
    {
        public const int DurationTicks = 1250;
        public const float Recovery = 2f;
    }

    /// <summary>只读界面信息。Recovered 为本次全部参与者的实际额外减免总和。</summary>
    public sealed class CampRestView
    {
        public bool Active => Status == CampStatus.Active;
        public bool CanBegin => !Active && Reason == CampStatus.Ready;
        public CampStatus Status { get; }
        public CampStatus Reason { get; }
        public long StartTick { get; }
        public long EndTick { get; }
        public long RemainingTicks { get; }
        public int ParticipantCount => CrewIds.Count;
        public float Recovered { get; }
        public string Id { get; }
        public IReadOnlyList<string> CrewIds { get; }

        internal CampRestView(CampRecord record, CampStatus status, CampStatus reason, long now,
            IReadOnlyList<string> available)
        {
            Status = status;
            Reason = reason;
            Id = record?.Id;
            StartTick = record?.Start ?? 0;
            EndTick = record?.End ?? 0;
            RemainingTicks = Active ? Math.Max(0, EndTick - now) : 0;
            Recovered = record?.Recovered ?? 0;
            CrewIds = new List<string>(record?.Participants ?? available ?? Array.Empty<string>()).AsReadOnly();
        }
    }

    /// <summary>名册、参与者与命令号在开始时冻结。结束后的旧命令仍不得再次开始。</summary>
    internal sealed class CampRecord
    {
        internal long Start { get; }
        internal long End => checked(Start + CampRestRules.DurationTicks);
        internal long Stopped { get; }
        internal CampStatus Status { get; }
        internal float Recovered { get; }
        internal IReadOnlyList<string> Participants { get; }
        internal IReadOnlyList<string> Roster { get; }
        internal IReadOnlyList<string> History { get; }
        internal string Id => History[History.Count - 1];
        internal bool Active => Status == CampStatus.Active;

        internal CampRecord(long start, long stopped, CampStatus status, float recovered,
            IEnumerable<string> participants, IEnumerable<string> roster, IEnumerable<string> history)
        {
            Start = start;
            Stopped = stopped;
            Status = status;
            Recovered = recovered;
            Participants = new List<string>(participants).AsReadOnly();
            Roster = new List<string>(roster).AsReadOnly();
            History = new List<string>(history).AsReadOnly();
        }

        internal bool Contains(string id)
        {
            for (int i = 0; i < History.Count; i++)
                if (History[i] == id) return true;
            return false;
        }

        internal CampRecord Stop(long now, CampStatus status, float recovered = 0)
        {
            if (!Active) throw new InvalidOperationException("休息已经结束");
            return new CampRecord(Start, now, status, recovered, Participants, Roster, History);
        }
    }

    /// <summary>在离线成员副本上计算一次真实减免。提交后只向原角色发布该减免。</summary>
    internal sealed class CampRecovery
    {
        private readonly CrewMember member;
        internal CrewMember Candidate { get; }
        internal float Recovered { get; }

        internal CampRecovery(CrewMember actor)
        {
            member = actor;
            Candidate = new CrewMember(actor.Capture());
            Recovered = Candidate.Stats.RestByFire();
        }

        internal void Publish() => member.Stats.RestByFire();
    }
}
