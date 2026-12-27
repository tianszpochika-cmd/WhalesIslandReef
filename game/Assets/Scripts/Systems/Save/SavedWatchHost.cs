using System;
using Whalebone.Systems.Crew;
using Whalebone.Systems.Navigation;

namespace Whalebone.Systems.Save
{
    public static partial class SaveSystem
    {
        /// <summary>只绑定当前世界，不开数据库、不补算旧工时。舵位必须取自实际控制器。</summary>
        public static SavedWatchHost OpenWatchHost(FishingBoat boat, WeatherClock clock,
            Func<CrewMember> confirmedHelmsman, Func<bool> canAssign) =>
            new SavedWatchHost(boat, clock, confirmedHelmsman, canAssign);

        /// <summary>持有当前船员值更时钟。只接受已经发生的舵权交接，不给船赋权。</summary>
        public sealed class SavedWatchHost
        {
            private readonly PlayerState player;
            private readonly ShipState ship;
            private readonly FishingBoat boat;
            private readonly WeatherClock clock;
            private readonly Func<CrewMember> helmsman;
            private readonly Func<bool> canAssign;
            private readonly CrewWatch watch;
            private readonly Func<long, WatchConditions> sample;
            private readonly int thread;
            private WatchDuty actual;
            private CrewMember lookout;
            private bool busy;

            /// <summary>表现层仅获取只读建议。</summary>
            public IWatchReadings Readings => watch;
            /// <summary>已确认在岗的瞭望员。读数不改变权限。</summary>
            public CrewMember Lookout => Bound ? lookout : null;
            /// <summary>需由原授权控制器接回舵位。本属性绝不交舵。</summary>
            public bool NeedsHelmRelief
            {
                get
                {
                    if (!Bound || actual.HelmId == null) return false;
                    for (int i = 0; i < GameState.CrewAgents.Count; i++)
                    {
                        var member = GameState.CrewAgents[i];
                        if (member.Id == actual.HelmId)
                            return member.Role != "helmsman" || member.AssessWatch(WatchPost.Helm) != CrewDecision.Allowed;
                    }
                    return true;
                }
            }

            internal SavedWatchHost(FishingBoat boat, WeatherClock clock, Func<CrewMember> confirmed, Func<bool> permission)
            {
                ship = GameState.CurrentShip ?? throw new InvalidOperationException("没有活动船舶");
                player = GameState.CurrentPlayer ?? throw new InvalidOperationException("没有活动玩家");
                this.boat = boat ?? throw new ArgumentNullException(nameof(boat));
                this.clock = clock ?? throw new ArgumentNullException(nameof(clock));
                helmsman = confirmed ?? throw new ArgumentNullException(nameof(confirmed));
                canAssign = permission ?? throw new ArgumentNullException(nameof(permission));
                sample = Conditions;
                thread = Environment.CurrentManagedThreadId;
                var saved = ship.WatchState;
                if (ship.Tender != null && !ship.Tender.Matches(boat, clock) ||
                    ship.WatchHost != null || ship.Id != player.ShipId || !SameTime || clock.Model != ship.Climate ||
                    GameState.Voyage != null && (clock.Seed != GameState.Voyage.Seed || clock.Tick != GameState.Voyage.Tick))
                    throw new InvalidOperationException("值更与本船、时钟或船舶快照不符");
                if (saved?.Duty.LookoutId != null)
                    foreach (var actor in GameState.CrewAgents)
                        if (actor.Id == saved.Duty.LookoutId) lookout = actor;
                if (!TryDuty(out actual, out _)) throw new InvalidOperationException("找不到已确认的持舵人");
                watch = saved == null
                    ? CrewWatch.Open(ship.Id, clock.Tick, ship.CrewCapacity, ship.CrewIds, GameState.CrewAgents, actual)
                    : CrewWatch.Restore(saved, ship.Id, clock.Tick, ship.CrewCapacity, ship.CrewIds, GameState.CrewAgents, actual);
                ship.WatchHost = this;
            }

            private bool SameTime => boat.LastTick == clock.Tick || boat.LastTick == -1 && clock.Tick == 0;
            private bool Bound => thread == Environment.CurrentManagedThreadId && player == GameState.CurrentPlayer &&
                ship == GameState.CurrentShip && player.ShipId == ship.Id && ship.WatchHost == this;
            private bool Aboard(CrewMember actor)
            {
                if (actor == null || !ship.CrewIds.Contains(actor.Id)) return false;
                for (int i = 0; i < GameState.CrewAgents.Count; i++)
                    if (ReferenceEquals(actor, GameState.CrewAgents[i])) return true;
                return false;
            }

            private bool TryDuty(out WatchDuty duty, out CrewMember observed)
            {
                duty = default;
                var holder = helmsman();
                observed = lookout;
                if (boat.Helm == HelmSource.Crew)
                {
                    if (!Aboard(holder) || holder.Role != "helmsman") return false;
                    if (holder == observed) observed = null;
                }
                else if (holder != null) return false;
                if (observed != null && (!Aboard(observed) || observed.Role != "lookout")) return false;
                duty = new WatchDuty(boat.Helm == HelmSource.Player, holder?.Id, observed?.Id);
                return true;
            }

            /// <summary>真实交舵、船长上舵或离舵成功后，在同一物理步同步。</summary>
            public bool SyncDuty()
            {
                if (!Bound || busy || !SameTime || clock.Tick != watch.Tick) return false;
                busy = true;
                try
                {
                    if (!TryDuty(out var duty, out var next) || !Bound ||
                        !watch.Observe(clock.Tick, duty, true)) return false;
                    actual = duty;
                    lookout = next;
                    return true;
                }
                finally { busy = false; }
            }

            /// <summary>传 null 主动解除瞭望。不能撤下舵手，不给未入队成员授权。</summary>
            public CrewDecision AssignLookout(CrewMember member)
            {
                if (!Bound || busy || !SameTime || clock.Tick != watch.Tick) return CrewDecision.Unauthorized;
                busy = true;
                try
                {
                    if (!canAssign() || !Bound || !TryDuty(out var duty, out _) || !actual.Same(duty))
                        return CrewDecision.Unauthorized;
                    if (member != null)
                    {
                        if (!Aboard(member)) return CrewDecision.Unauthorized;
                        if (member.Id == actual.HelmId) return CrewDecision.WrongRole;
                        var fit = member.AssessWatch(WatchPost.Lookout);
                        if (fit != CrewDecision.Allowed) return fit;
                    }
                    return ChangeLookout(member);
                }
                finally { busy = false; }
            }

            private CrewDecision ChangeLookout(CrewMember next)
            {
                if (lookout == next) return CrewDecision.Allowed;
                var priorRole = next?.Role;
                if (next != null)
                {
                    var decision = next.TryVolunteer("lookout", true);
                    if (decision != CrewDecision.Allowed) return decision;
                }
                var duty = new WatchDuty(actual.CaptainAtHelm, actual.HelmId, next?.Id);
                if (!watch.Observe(watch.Tick, duty, true))
                {
                    if (priorRole == "deckhand") next.TryVolunteer("deckhand", true);
                    return CrewDecision.Unauthorized;
                }
                lookout?.TryVolunteer("deckhand", true);
                actual = duty;
                lookout = next;
                return CrewDecision.Allowed;
            }

            // 固定步接入。取整点前最后一个时刻已经结算的缺额，新一轮配给在 Advance 返回后处理。
            private WatchConditions Conditions(long tick)
            {
                var weather = new WeatherClock(clock.Seed, tick, clock.Model).Current;
                var food = ship.Provisions;
                if (food != null && food.Tick > tick) throw new InvalidOperationException("补给与值更时间错位");
                return new WatchConditions(tick, weather.WindSpeed, weather.Rain, weather.Visibility,
                    food?.FoodDebt > 0, food?.WaterDebt > 0);
            }

            /// <summary>每一成功物理步在时钟前进后、补给结算前调用一次。同一时刻重复调用无副作用。</summary>
            public bool Advance()
            {
                if (!Bound || busy || !SameTime || clock.Tick < watch.Tick || clock.Tick - watch.Tick > 1) return false;
                if (watch.Tick == clock.Tick) return true;
                busy = true;
                try
                {
                    if (!TryDuty(out var duty, out _) || !Bound || !actual.Same(duty)) return false;
                    watch.Advance(clock.Tick, sample);
                    if (lookout != null && lookout.AssessWatch(WatchPost.Lookout) != CrewDecision.Allowed)
                        return ChangeLookout(null) == CrewDecision.Allowed;
                    return true;
                }
                finally { busy = false; }
            }

            /// <summary>招募提交且真实名册发布后调用。保留所有原班次的累计时长。</summary>
            public bool Rebind()
            {
                if (!Bound || busy || !SameTime || watch.Tick != clock.Tick) return false;
                try
                {
                    watch.Rebind(clock.Tick, ship.CrewCapacity, ship.CrewIds, GameState.CrewAgents);
                    return SyncDuty();
                }
                catch (Exception e) when (e is ArgumentException || e is InvalidOperationException) { return false; }
            }

            internal WatchSnapshot Freeze(ShipState candidate, VoyageSnapshot voyage)
            {
                if (!Bound || busy || candidate.Id != ship.Id || candidate.ShipTypeId != ship.ShipTypeId ||
                    voyage == null || voyage.Tick != clock.Tick || voyage.Seed != clock.Seed || watch.Tick != clock.Tick ||
                    !SameTime || !TryDuty(out var duty, out _) || !actual.Same(duty))
                    throw new InvalidOperationException("船舶或值更已变更");
                return watch.Capture();
            }

            internal WatchDuty DutyForCamp => actual;
            internal bool MatchesCamp(FishingBoat vessel, WeatherClock time) =>
                ReferenceEquals(boat, vessel) && ReferenceEquals(clock, time) && Bound && SameTime;
            internal SavedCampRest Camp { get; set; }
            internal void Published(WatchSnapshot snapshot)
            {
                ship.WatchState = snapshot;
                // 只有提交成功且候选已解除瞭望时才修改原对象。船员舵权仍由原指挥入口接回。
                if (lookout != null && snapshot.Duty.LookoutId == null) ChangeLookout(null);
                Camp?.OnPublished(snapshot);
            }
        }
    }
}
