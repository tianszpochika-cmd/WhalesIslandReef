using System;
using System.Collections.Generic;

namespace Whalebone.Systems.Crew
{
    /// <summary>首艘渔船只排掌舵与瞭望。炮位由将来的武装船型另行声明。</summary>
    public enum WatchPost { Helm, Lookout }
    /// <summary>值更现况。船长在舵时即使有建议，也不得自动交出操作权。</summary>
    public enum WatchNeed { Vacant, CaptainSteering, Staffed, ReliefDue, Unfit }
    /// <summary>候选状态。Suggested 只表明本次查询有人选，不代表岗位已变动。</summary>
    public enum WatchChoice { NoAlternative, Suggested, UnknownMember, AlreadyOnDuty, Reserved, Rejected }

    /// <summary>可交给界面的只读能力，没有授舵、结算或存档写入口。</summary>
    public interface IWatchReadings
    {
        /// <summary>上次核算到的世界物理步。</summary>
        long Tick { get; }
        /// <summary>指定人选若不合格，仅回报原因，不自动改派他人。</summary>
        WatchReading Recommend(WatchPost post, string preferredId = null);
        /// <summary>同时安排两个岗位时生成互斥建议，不重复分配同一人。</summary>
        WatchPlan Plan(string helmChoice = null, string lookoutChoice = null);
    }

    /// <summary>双岗一次查询的结果。建议的候补不会占用真实岗位。</summary>
    public readonly struct WatchPlan
    {
        /// <summary>舵位的现况与候补。</summary>
        public WatchReading Helm { get; }
        /// <summary>瞭望岗位的现况与候补。</summary>
        public WatchReading Lookout { get; }
        internal WatchPlan(WatchReading helm, WatchReading lookout) { Helm = helm; Lookout = lookout; }
    }

    /// <summary>供表现层读取的建议。没有权限句柄，不会保留或交出船只操作权。</summary>
    public readonly struct WatchReading
    {
        /// <summary>查询的岗位。</summary>
        public WatchPost Post { get; }
        /// <summary>当前是空岗、船长在舵、有人执勤、需要轮值或不适任。</summary>
        public WatchNeed Need { get; }
        /// <summary>实际执勤人员。空岗和船长在舵时为空。</summary>
        public string CurrentId { get; }
        /// <summary>执勤者连续在岗的实际物理步数，跨岗无休时不归零。</summary>
        public long ContinuousTicks { get; }
        /// <summary>建议状态。</summary>
        public WatchChoice Choice { get; }
        /// <summary>候选 ID；未推荐时为空。</summary>
        public string SuggestedId { get; }
        /// <summary>特定人选不适任时给出现行接令规则的原因。</summary>
        public CrewDecision? Rejection { get; }
        /// <summary>当前岗位船员的适任结果；无实际值班船员时为空。</summary>
        public CrewDecision? Incumbent { get; }

        internal WatchReading(WatchPost post, WatchNeed need, string current, long served,
            WatchChoice choice, string suggested, CrewDecision? rejection, CrewDecision? incumbent)
        {
            Post = post;
            Need = need;
            CurrentId = current;
            ContinuousTicks = served;
            Choice = choice;
            SuggestedId = suggested;
            Rejection = rejection;
            Incumbent = incumbent;
        }
    }

    // 由船只和实际岗位所有者提供已生效的事实。两个 ID 都为空表示没有船员执勤。
    internal readonly struct WatchDuty
    {
        internal readonly bool CaptainAtHelm;
        internal readonly string HelmId, LookoutId;
        internal WatchDuty(bool captainAtHelm, string helmId = null, string lookoutId = null)
        {
            if ((captainAtHelm && helmId != null) || (helmId != null && helmId == lookoutId) ||
                (helmId != null && string.IsNullOrWhiteSpace(helmId)) ||
                (lookoutId != null && string.IsNullOrWhiteSpace(lookoutId)))
                throw new ArgumentException("一人不能兼任两岗，船长与船员不能同时持舵");
            CaptainAtHelm = captainAtHelm;
            HelmId = helmId;
            LookoutId = lookoutId;
        }

        internal bool Working(string id) => id == HelmId || id == LookoutId;
        internal bool Same(WatchDuty other) => CaptainAtHelm == other.CaptainAtHelm &&
            HelmId == other.HelmId && LookoutId == other.LookoutId;
    }

    // 仅输入事实，避免在纯船员程序集依赖天气、补给或船舶类型。
    internal readonly struct WatchConditions
    {
        internal readonly long Tick;
        internal readonly bool Valid;
        internal readonly int Work, Recovery;

        internal WatchConditions(long tick, double windSpeed, double rain, double visibility, bool hungry, bool thirsty)
        {
            if (tick < 0 || !(windSpeed >= 0 && windSpeed <= 40 && rain >= 0 && rain <= 1 &&
                visibility > 0 && visibility <= double.MaxValue))
                throw new ArgumentOutOfRangeException(nameof(tick), "缺少有效的值更环境");
            Tick = tick;
            Valid = true;
            int hardship = (hungry ? 1 : 0) + (thirsty ? 1 : 0);
            Work = 4 + hardship + (windSpeed >= 12 || rain >= .5 || visibility < 500 ? 1 : 0);
            Recovery = 3 - hardship;
        }
    }

    /// <summary>当前未结算小时中的在册和执勤时间。Since 是最近一次开始或结束执勤的时刻。</summary>
    internal readonly struct WatchRecord
    {
        internal readonly string Id;
        internal readonly int Present, Worked;
        internal readonly long Since;

        internal readonly bool WasWorking;

        internal WatchRecord(string id, int present, int worked, long since, bool wasWorking)
        {
            Id = id;
            Present = present;
            Worked = worked;
            Since = since;
            WasWorking = wasWorking;
        }
    }

    /// <summary>不可变值更快照，只保存恢复所需的时钟、岗位和部分工时。数值仍只存 CrewStats。</summary>
    internal sealed class WatchSnapshot
    {
        internal const int CurrentVersion = 1;
        internal int Version { get; }
        internal string ShipId { get; }
        internal long Tick { get; }
        internal WatchDuty Duty { get; }
        internal IReadOnlyList<WatchRecord> Records { get; }
        internal CampRecord Camp { get; }
        internal WatchSnapshot WithCamp(CampRecord camp) => new WatchSnapshot(Version, ShipId, Tick, Duty, Records, camp);

        internal WatchSnapshot(int version, string shipId, long tick, WatchDuty duty, IEnumerable<WatchRecord> records, CampRecord camp = null)
        {
            Version = version;
            ShipId = shipId;
            Tick = tick;
            Duty = duty;
            Records = new List<WatchRecord>(records).AsReadOnly();
            Camp = camp;
        }
    }
}
