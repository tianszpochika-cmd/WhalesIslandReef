using System;
using System.Collections.Generic;

namespace Whalebone.Systems.Crew
{
    /// <summary>每个活动世界只由一个宿主持有。写入口限所属线程，读数不会执行交班或派发命令。</summary>
    internal sealed class CrewWatch : IWatchReadings
    {
        internal const int Hour = 60000 / 24;
        internal const int Shift = 4 * Hour;
        private readonly string shipId;
        private readonly object owner = new object();
        private readonly int thread = Environment.CurrentManagedThreadId;
        private Dictionary<string, Entry> roster;
        private WatchDuty duty;
        private bool advancing;
        /// <inheritdoc/>
        public long Tick { get; private set; }

        private sealed class Entry
        {
            internal readonly CrewMember Member;
            internal long Since;
            internal int Present, Worked;
            internal bool WasWorking;
            internal Entry(CrewMember member, long since) { Member = member; Since = since; }
        }

        private CrewWatch(string ship, long tick, WatchDuty actual)
        {
            if (string.IsNullOrWhiteSpace(ship)) throw new ArgumentException("缺少船只标识", nameof(ship));
            if (tick < 0 || tick == long.MaxValue) throw new ArgumentOutOfRangeException(nameof(tick));
            shipId = ship;
            Tick = tick;
            duty = actual;
        }

        /// <summary>只用于首次启用值更，不追补启用以前的工时。已有记录必须经 Restore。</summary>
        internal static CrewWatch Open(string shipId, long tick, int capacity, IReadOnlyList<string> manifest,
            IReadOnlyList<CrewMember> members, WatchDuty actual)
        {
            var clock = new CrewWatch(shipId, tick, actual);
            clock.Install(clock.CheckRoster(capacity, manifest, members));
            return clock;
        }

        /// <summary>与同一世界同一时刻的人员和船舶一起恢复，先核对全部字段再绑定。</summary>
        internal static CrewWatch Restore(WatchSnapshot saved, string shipId, long tick, int capacity,
            IReadOnlyList<string> manifest, IReadOnlyList<CrewMember> members, WatchDuty actual)
        {
            if (saved == null || saved.Version != WatchSnapshot.CurrentVersion || saved.ShipId != shipId ||
                tick != saved.Tick || !saved.Duty.Same(actual))
                throw new ArgumentException("值更快照与当前船只或时刻不符");
            var clock = new CrewWatch(shipId, tick, actual);
            var next = clock.CheckRoster(capacity, manifest, members);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            int part = (int)(tick % Hour);
            long total = 0;
            int priorCount = 0;
            foreach (var record in saved.Records)
            {
                if (record.Id == null || !next.TryGetValue(record.Id, out var entry) || !seen.Add(record.Id) ||
                    record.Present < 0 || record.Present > part || record.Worked < 0 || record.Worked > record.Present ||
                    record.Since < 0 || record.Since > tick || record.Present < Math.Min(part, tick - record.Since) ||
                    record.WasWorking && record.Since == tick)
                    throw new ArgumentException("值更名册或时长异常");
                long uninterrupted = Math.Min(record.Present, tick - record.Since);
                if (record.WasWorking ? record.Worked < uninterrupted :
                    record.Present - record.Worked < uninterrupted)
                    throw new ArgumentException("连续执勤时长与记录不符");
                total += record.Worked;
                entry.Present = record.Present;
                entry.Worked = record.Worked;
                entry.Since = record.Since;
                entry.WasWorking = record.WasWorking;
                if (record.WasWorking) priorCount++;
            }
            if (seen.Count != next.Count || total > 2 * part || priorCount > 2)
                throw new ArgumentException("值更记录缺失或超出岗位总工时");
            clock.Install(next);
            return clock;
        }

        private Dictionary<string, Entry> CheckRoster(int capacity, IReadOnlyList<string> manifest,
            IReadOnlyList<CrewMember> members)
        {
            if (manifest == null || members == null || capacity < 0 || members.Count > capacity ||
                manifest.Count != members.Count)
                throw new ArgumentException("船员数与船舶名册或定员不符");
            var ids = new HashSet<string>(manifest, StringComparer.Ordinal);
            var entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
            foreach (var member in members)
            {
                if (member == null || !ids.Remove(member.Id)) throw new ArgumentException("船员身份未登记或重复");
                Entry entry;
                if (roster != null && roster.TryGetValue(member.Id, out entry))
                {
                    if (!ReferenceEquals(member, entry.Member) || !member.OnWatchRoster(owner))
                        throw new ArgumentException("不可按同名旧对象切换世界");
                }
                else entry = new Entry(member, Tick);
                entries.Add(member.Id, entry);
            }
            if (ids.Count != 0 || !StationsMatch(entries, duty))
                throw new ArgumentException("活动岗位与船员名册不符");
            return entries;
        }

        private static bool StationsMatch(Dictionary<string, Entry> members, WatchDuty actual)
            => (actual.HelmId == null || members.TryGetValue(actual.HelmId, out var helm) && helm.Member.Role == "helmsman")
            && (actual.LookoutId == null || members.TryGetValue(actual.LookoutId, out var lookout) && lookout.Member.Role == "lookout");

        // 已登记人员保留原时长。分批认领失败时撤销本次新增的绑定，不破坏原宿主。
        private void Install(Dictionary<string, Entry> next)
        {
            var claimed = new List<CrewMember>();
            foreach (var pair in next)
            {
                if (roster != null && roster.ContainsKey(pair.Key)) continue;
                var member = pair.Value.Member;
                if (!member.ClaimWatch(owner))
                {
                    foreach (var prior in claimed) prior.ReleaseWatch(owner);
                    throw new InvalidOperationException("船员已停用或已有值更计时器");
                }
                claimed.Add(member);
            }
            if (roster != null)
                foreach (var pair in roster)
                    if (!next.ContainsKey(pair.Key)) pair.Value.Member.ReleaseWatch(owner);
            roster = next;
        }

        /// <summary>上船随时可登记。离队须先交班并结清当前小时，避免丢失或转嫁未结工时。</summary>
        internal void Rebind(long tick, int capacity, IReadOnlyList<string> manifest, IReadOnlyList<CrewMember> members)
        {
            CheckThread();
            if (tick != Tick) throw new ArgumentException("人员变动与值更时间不同步");
            var next = CheckRoster(capacity, manifest, members);
            foreach (var pair in roster)
                if (!next.ContainsKey(pair.Key) && pair.Value.Present != 0)
                    throw new InvalidOperationException("待当前小时结清后再离队");
            Install(next);
        }

        // 与值更使用同一时钟和在册实例。序号只用于该步的重复占位检查，不是存档身份。
        internal bool CanReadPosts(string ship, long tick)
        {
            if (ship != shipId || tick != Tick || advancing || thread != Environment.CurrentManagedThreadId ||
                !StationsMatch(roster, duty)) return false;
            foreach (var entry in roster.Values)
                if (!entry.Member.OnWatchRoster(owner)) return false;
            return true;
        }

        internal CrewDecision AssessBoarder(string ship,long tick,CrewMember actor)
        {
            if (actor==null || !CanReadPosts(ship,tick) || !roster.TryGetValue(actor.Id,out var entry) ||
                !ReferenceEquals(entry.Member,actor)) return CrewDecision.Unauthorized;
            return duty.Working(actor.Id) ? CrewDecision.WrongRole : actor.AssessBoarding();
        }

        internal CrewDecision AssessGunner(string ship, long tick, CrewMember actor, out int number)
        {
            number = 0;
            if (actor == null || !CanReadPosts(ship, tick) || !roster.TryGetValue(actor.Id, out var entry) ||
                !ReferenceEquals(actor, entry.Member)) return CrewDecision.Unauthorized;
            if (duty.Working(actor.Id)) return CrewDecision.WrongRole;
            var decision = actor.AssessGunnery();
            if (decision != CrewDecision.Allowed) return decision;
            number = 1;
            foreach (string id in roster.Keys)
                if (string.CompareOrdinal(id, actor.Id) < 0) number++;
            return decision;
        }

        private void CheckThread()
        {
            if (thread != Environment.CurrentManagedThreadId || advancing)
                throw new InvalidOperationException("值更不能跨线程或嵌套提交");
        }

        private void RequireActive()
        {
            if (!StationsMatch(roster, duty)) throw new InvalidOperationException("先同步已确认的交班结果");
            foreach (var pair in roster)
                if (!pair.Value.Member.OnWatchRoster(owner))
                    throw new InvalidOperationException("不能继续使用已停用的船员");
        }

        /// <summary>只记录此刻已被外层核实的舵权与岗位。失败时维持旧值，调用者不得把建议当作事实。</summary>
        internal bool Observe(long tick, WatchDuty actual, bool authorized)
        {
            CheckThread();
            if (!authorized || tick != Tick || !StationsMatch(roster, actual)) return false;
            foreach (var entry in roster.Values)
            {
                var member = entry.Member;
                if (!member.OnWatchRoster(owner)) return false;
                if (actual.HelmId == member.Id && duty.HelmId != member.Id &&
                    member.AssessWatch(WatchPost.Helm) != CrewDecision.Allowed) return false;
                if (actual.LookoutId == member.Id && duty.LookoutId != member.Id &&
                    member.AssessWatch(WatchPost.Lookout) != CrewDecision.Allowed) return false;
            }
            // 同一物理步内反复交接不产生实际休息。连续时间在下一个非空区间才更新。
            duty = actual;
            return true;
        }

        /// <summary>以实际岗位覆盖区间 [Tick, through)，仅在跨整点时调用环境提供者一次。</summary>
        internal void Advance(long through, Func<long, WatchConditions> sample, bool paused = false)
        {
            CheckThread();
            if (through < Tick || through == long.MaxValue || through - Tick > int.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(through));
            if (through == Tick || paused) return;
            if (sample == null) throw new ArgumentNullException(nameof(sample));
            RequireActive();
            advancing = true;
            try
            {
                while (Tick < through)
                {
                    int left = Hour - (int)(Tick % Hour);
                    int elapsed = (int)Math.Min(through - Tick, left);
                    bool close = elapsed == left;
                    var conditions = close ? sample(Tick + elapsed - 1) : default;
                    if (close)
                    {
                        if (!conditions.Valid || conditions.Tick != Tick + elapsed - 1)
                            throw new InvalidOperationException("必须提供该小时最后一个物理步的环境");
                        RequireActive();
                    }
                    // 先核实环境，再结算此整点。失败时已完成的小时不回退，重试只从最后一次提交继续。
                    foreach (var pair in roster)
                    {
                        var entry = pair.Value;
                        bool working = duty.Working(pair.Key);
                        if (entry.WasWorking != working)
                        {
                            entry.Since = Tick;
                            entry.WasWorking = working;
                        }
                        entry.Present += elapsed;
                        if (working) entry.Worked += elapsed;
                        if (!close) continue;
                        entry.Member.Stats.SettleWatch(entry.Present, entry.Worked, conditions);
                        entry.Present = entry.Worked = 0;
                    }
                    Tick += elapsed;
                }
            }
            finally { advancing = false; }
        }

        /// <summary>优先明确点名，再依不适任、空缺、轮换到期顺序。船长在舵时默认保留船长。</summary>
        public WatchPlan Plan(string helmChoice = null, string lookoutChoice = null)
        {
            var helm = Recommend(WatchPost.Helm, helmChoice);
            var lookout = Recommend(WatchPost.Lookout, lookoutChoice);
            if (helm.SuggestedId != null && helm.SuggestedId == lookout.SuggestedId)
            {
                bool helmFirst = helmChoice != null || lookoutChoice == null && Priority(helm.Need) >= Priority(lookout.Need);
                if (helmFirst) lookout = Rank(WatchPost.Lookout, lookoutChoice, helm.SuggestedId);
                else helm = Rank(WatchPost.Helm, helmChoice, lookout.SuggestedId);
            }
            return new WatchPlan(helm, lookout);

            int Priority(WatchNeed need) => need switch
            {
                WatchNeed.Unfit => 4, WatchNeed.Vacant => 3, WatchNeed.ReliefDue => 2,
                WatchNeed.Staffed => 1, _ => 0
            };
        }

        /// <summary>限定当前版本支持的两岗。指定人选不合格时返回具体原因，绝不静默换人。</summary>
        public WatchReading Recommend(WatchPost post, string preferredId = null) => Rank(post, preferredId, null);

        private WatchReading Rank(WatchPost post, string preferredId, string reserved)
        {
            CheckThread();
            if (post != WatchPost.Helm && post != WatchPost.Lookout)
                throw new ArgumentOutOfRangeException(nameof(post));
            RequireActive();
            string current = post == WatchPost.Helm ? duty.HelmId : duty.LookoutId;
            long served = current != null && roster[current].WasWorking ? Tick - roster[current].Since : 0;
            CrewDecision? incumbent = null;
            WatchNeed need = post == WatchPost.Helm && duty.CaptainAtHelm ? WatchNeed.CaptainSteering : WatchNeed.Vacant;
            if (current != null)
            {
                var actor = roster[current].Member;
                incumbent = actor.AssessWatch(post);
                need = incumbent != CrewDecision.Allowed ? WatchNeed.Unfit :
                    served >= Shift || actor.Stats.Fatigue >= 60 ? WatchNeed.ReliefDue : WatchNeed.Staffed;
            }

            if (preferredId != null)
            {
                if (!roster.TryGetValue(preferredId, out var requested)) return Result(WatchChoice.UnknownMember);
                if (preferredId == reserved) return Result(WatchChoice.Reserved);
                if (duty.Working(preferredId)) return Result(WatchChoice.AlreadyOnDuty);
                var decision = requested.Member.AssessWatch(post);
                return decision == CrewDecision.Allowed ? Result(WatchChoice.Suggested, preferredId) :
                    Result(WatchChoice.Rejected, null, decision);
            }

            Entry best = null;
            double bestScore = double.NegativeInfinity;
            long bestRest = 0;
            var skill = post == WatchPost.Helm ? SkillType.Sailing : SkillType.Navigation;
            foreach (var entry in roster.Values)
            {
                var member = entry.Member;
                if (member.Id == reserved || duty.Working(member.Id) || member.AssessWatch(post) != CrewDecision.Allowed) continue;
                // 只用于排序。相同分数优先休息更久的人，再用稳定 ID 打破并列。
                double score = 6d * member.Stats.EffectiveSkill(skill) - member.Stats.Fatigue;
                long rest = entry.WasWorking ? 0 : Tick - entry.Since;
                if (best == null || score > bestScore || score == bestScore && (rest > bestRest ||
                    rest == bestRest && string.CompareOrdinal(member.Id, best.Member.Id) < 0))
                {
                    best = entry;
                    bestRest = rest;
                    bestScore = score;
                }
            }
            return best == null ? Result(WatchChoice.NoAlternative) : Result(WatchChoice.Suggested, best.Member.Id);

            WatchReading Result(WatchChoice choice, string id = null, CrewDecision? reason = null)
                => new WatchReading(post, need, current, served, choice, id, reason, incumbent);
        }

        internal WatchSnapshot Capture()
        {
            CheckThread();
            RequireActive();
            var records = new List<WatchRecord>(roster.Count);
            foreach (var pair in roster)
                records.Add(new WatchRecord(pair.Key, pair.Value.Present, pair.Value.Worked,
                    pair.Value.Since, pair.Value.WasWorking));
            records.Sort((x, y) => string.CompareOrdinal(x.Id, y.Id));
            return new WatchSnapshot(WatchSnapshot.CurrentVersion, shipId, Tick, duty, records);
        }
    }
}
