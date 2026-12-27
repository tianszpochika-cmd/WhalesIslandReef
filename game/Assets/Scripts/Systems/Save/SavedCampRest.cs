using System;
using System.Collections.Generic;
using System.IO;
using Whalebone.Systems.Crew;
using Whalebone.Systems.Ecology;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Survival;

namespace Whalebone.Systems.Save
{
    public static partial class SaveSystem
    {
        /// <summary>先绑定值更。atSpring 检查场景物件、身份与视线，系统再次核验坐标和状态。</summary>
        public static SavedCampRest OpenCampRest(FishingBoat boat, WeatherClock clock,
            Func<VoyageSnapshot> capture, Func<bool> atSpring)
            => new SavedCampRest(boat, clock, capture, atSpring, null);

        /// <summary>position 返回同一船长当前世界脚底坐标。仅连续检测使用，开始与结算仍需完整现场。</summary>
        public static SavedCampRest OpenCampRest(FishingBoat boat, WeatherClock clock,
            Func<VoyageSnapshot> capture, Func<bool> atSpring, Func<(double x, double y, double z)> position)
            => new SavedCampRest(boat, clock, capture, atSpring, position);

        /// <summary>只使用已接受的世界步。开始、完成和中断通过独立事务提交。</summary>
        public sealed class SavedCampRest
        {
            private readonly PlayerState player;
            private readonly ShipState ship;
            private readonly FishingBoat boat;
            private readonly WeatherClock clock;
            private readonly Func<VoyageSnapshot> capture;
            private readonly Func<bool> atSpring;
            private readonly Func<(double x, double y, double z)> position;
            private readonly SavedWatchHost watch;
            private readonly int thread = Environment.CurrentManagedThreadId;
            private CampRecord current, pending;
            private CampStatus? delayed, lost;
            private long checkedThrough, retry;
            private bool busy;

            internal SavedCampRest(FishingBoat vessel, WeatherClock time, Func<VoyageSnapshot> read, Func<bool> access,
                Func<(double x, double y, double z)> feet)
            {
                player = GameState.CurrentPlayer ?? throw new InvalidOperationException("没有活动船长");
                ship = GameState.CurrentShip ?? throw new InvalidOperationException("没有活动船只");
                boat = vessel ?? throw new ArgumentNullException(nameof(vessel));
                clock = time ?? throw new ArgumentNullException(nameof(time));
                capture = read ?? throw new ArgumentNullException(nameof(read));
                atSpring = access ?? throw new ArgumentNullException(nameof(access));
                position = feet;
                watch = ship.WatchHost ?? throw new InvalidOperationException("请先绑定值更时钟");
                if (watch.Camp != null || !watch.MatchesCamp(boat, clock))
                    throw new InvalidOperationException("休息与当前值更、船舶或时钟不一致");
                current = ship.WatchState?.Camp;
                checkedThrough = clock.Tick;
                watch.Camp = this;
            }

            public bool RequiresReload { get; private set; }
            public bool Active => Bound && current?.Active == true && !lost.HasValue;
            private bool Bound => thread == Environment.CurrentManagedThreadId && !RequiresReload &&
                player == GameState.CurrentPlayer && ship == GameState.CurrentShip && ship.Id == player.ShipId &&
                ship.WatchHost == watch && watch.Camp == this;
            private bool Synchronized => watch.MatchesCamp(boat, clock) && watch.Readings.Tick == clock.Tick;
            private bool Continuous(long tick) => tick >= checkedThrough && tick - checkedThrough <= 1;

            private List<string> Eligible()
            {
                var ids = new List<string>();
                foreach (var actor in GameState.CrewAgents)
                    if (ship.CrewIds.Contains(actor.Id) && !watch.DutyForCamp.Working(actor.Id) && actor.Stats.Fatigue > 0)
                        ids.Add(actor.Id);
                ids.Sort(StringComparer.Ordinal);
                return ids;
            }

            private VoyageSnapshot Frame()
            {
                var frame = capture();
                if (frame == null || !Bound || !Synchronized || frame.Tick != clock.Tick || frame.Seed != clock.Seed ||
                    !MarketStore.SameVessel(frame.Boat, boat.ExportSnapshot())) throw new InvalidOperationException("现场时钟已变化");
                return frame;
            }

            private CampStatus Reason(VoyageSnapshot frame, CampRecord group)
            {
                if (SkiffStore.Away(ship)) return CampStatus.TooFar;
                var reason = CampStore.Check(frame, ship, ship.Provisions, watch.DutyForCamp, group);
                if (reason != CampStatus.Ready) return reason;
                return atSpring() ? CampStatus.Ready : CampStatus.TooFar;
            }

            private CampStatus CheckStep()
            {
                if (SkiffStore.Away(ship)) return CampStatus.TooFar;
                if (position == null) return Reason(Frame(), current);
                var point = position();
                if (IslandChart.MooredAt(boat) != IslandChart.Islet ||
                    !ReefPatch.InRange(point.x, point.y, point.z)) return CampStatus.TooFar;
                var reason = CampStore.Conditions(clock.Tick, clock.Current.Rain, ship, ship.Provisions,
                    watch.DutyForCamp, current);
                if (reason != CampStatus.Ready) return reason;
                return atSpring() ? CampStatus.Ready : CampStatus.TooFar;
            }

            /// <summary>只读当前状态。完成后可以查看上次参与者和实际恢复总量。</summary>
            public CampRestView Read()
            {
                if (!Bound || !Synchronized || busy)
                    return new CampRestView(current, CampStatus.Unavailable, CampStatus.Unavailable, clock.Tick, null);
                try
                {
                    var ids = Eligible();
                    var reason = Reason(Frame(), Active ? current : null);
                    if (reason == CampStatus.Ready && !Active && ids.Count == 0) reason = CampStatus.NoEligibleCrew;
                    if (lost.HasValue) reason = CampStatus.SaveFailed;
                    return new CampRestView(current, lost ?? current?.Status ?? CampStatus.Ready, reason, clock.Tick, ids);
                }
                catch (Exception e) when (IsReadError(e))
                {
                    return new CampRestView(current, CampStatus.Unavailable, CampStatus.Unavailable, clock.Tick, null);
                }
            }

            public CampStatus Begin(string id)
            {
                if (!Bound || !Synchronized || busy) return CampStatus.Unavailable;
                if (!Market.ValidId(id) || clock.Tick >= long.MaxValue - CampRestRules.DurationTicks)
                    return CampStatus.Invalid;
                if (current?.Contains(id) == true) return CampStatus.Replay;
                if (lost.HasValue) return CampStatus.SaveFailed;
                if (Active) return CampStatus.Active;
                var view = Read();
                if (!view.CanBegin) return view.Reason;
                return Commit(CampStatus.Started, id);
            }

            public CampStatus Cancel()
            {
                if (!Bound || !Synchronized || busy) return CampStatus.Unavailable;
                return Active ? Finish(CampStatus.Cancelled) : CampStatus.Ready;
            }

            /// <summary>值更、补给与本步事件均结清后调用。空闲不查数据库和场景。</summary>
            public CampStatus Step()
            {
                if (!Bound || busy) return CampStatus.Unavailable;
                if (delayed.HasValue)
                {
                    var status = delayed.Value;
                    delayed = null;
                    return status;
                }
                if (current?.Active != true) return CampStatus.Ready;
                if (lost.HasValue)
                    return clock.Tick < retry ? CampStatus.Ready : Finish(lost.Value);
                if (!Synchronized || !Continuous(clock.Tick)) return Finish(CampStatus.Interrupted);
                try
                {
                    var reason = CheckStep();
                    if (reason != CampStatus.Ready) return Finish(reason);
                    checkedThrough = clock.Tick;
                    if (clock.Tick > current.End + 1) return Finish(CampStatus.Interrupted);
                    return clock.Tick >= current.End ? Finish(CampStatus.Completed) : CampStatus.Active;
                }
                catch (Exception e) when (IsReadError(e)) { return Finish(CampStatus.Interrupted); }
            }

            private CampStatus Finish(CampStatus outcome)
            {
                var result = Commit(outcome, null);
                if (result == outcome || RequiresReload) return result;
                // 资格中断或结束写入失败时，禁止在条件恢复后追领该段休息。
                lost = CampStore.CanStop(outcome) ? outcome : CampStatus.Interrupted;
                retry = clock.Tick > long.MaxValue - 500 ? long.MaxValue : clock.Tick + 500;
                return result;
            }

            internal CampRecord Checkpoint(CampRecord before, VoyageSnapshot pose, ShipState candidate,
                SupplyState supplies, WatchDuty duty)
            {
                if (before?.Id != current?.Id || before?.Status != current?.Status)
                    throw new InvalidOperationException("营火记录已改变");
                if (pending != null && CampStore.CanStop(pending.Status)) return pending;
                var session = pending ?? current;
                if (session == null || !session.Active && pending == null) return session;
                if (!Bound || pose == null) throw new InvalidOperationException("营火现场不可用");
                if (pending == null && lost.HasValue) return current.Stop(pose.Tick, lost.Value);
                var reason = CampStore.Check(pose, candidate, supplies, duty, session);
                if (reason == CampStatus.Ready && !atSpring()) reason = CampStatus.TooFar;
                if (pending != null)
                {
                    if (reason != CampStatus.Ready || !MarketStore.SameVoyage(pose, Frame()))
                        throw new InvalidOperationException("休息提交前现场改变");
                    return pending;
                }
                if (!Continuous(pose.Tick) || pose.Tick > session.End) reason = CampStatus.Interrupted;
                return reason == CampStatus.Ready ? session : session.Stop(pose.Tick, reason);
            }

            internal void OnPublished(WatchSnapshot saved)
            {
                var updated = saved.Camp;
                if (current?.Active == true && updated != null && !updated.Active && pending == null)
                    delayed = updated.Status;
                current = updated;
                checkedThrough = saved.Tick;
                lost = null;
                retry = 0;
            }

            private CampStatus Commit(CampStatus result, string id)
            {
                if (!Bound || !Synchronized || busy) return CampStatus.Unavailable;
                busy = true;
                bool backup = false;
                try
                {
                    // 仅复用现有稳定的多角色锁序，不调用工资、市场或事件结算。
                    using var locks = new PayrollLocks(GameState.CrewAgents);
                    var changes = new List<CampRecovery>();
                    var state = new Snapshot
                    {
                        Player = player, Ship = ship, Crew = new List<CrewMember>(GameState.CrewAgents)
                    };
                    string revision = Persist(state, GameState.Revision, false, (db, old) =>
                    {
                        if (!Bound || old.Ship.Id != ship.Id || old.Player.Id != player.Id ||
                            old.Revision != GameState.Revision) throw new TradeChangedException();
                        var pose = Frame();
                        state.Voyage = pose;
                        if (result == CampStatus.Started)
                        {
                            if (Reason(pose, null) != CampStatus.Ready) throw new InvalidOperationException("休息条件已变");
                            var participants = Eligible();
                            if (participants.Count == 0) throw new InvalidOperationException("没有需要休息的船员");
                            if (old.Ship.WatchState != null && old.Ship.WatchState.Camp == null)
                            {
                                backup = true;
                                string source = Path.GetFullPath(ResolveDbPath());
                                string file = CreateRecoveryCopy(source, Path.Combine(Path.GetDirectoryName(source), "Backups"));
                                if (!Describe(db, old).SameSource(Inspect(file)) || PathStatus() != SaveStatus.Ready)
                                    throw new IOException("首次保存营火休息前备份失败");
                                backup = false;
                            }
                            var roster = ship.CrewIds.ToArray();
                            Array.Sort(roster, StringComparer.Ordinal);
                            var ids = current == null ? new List<string>() : new List<string>(current.History);
                            ids.Add(id);
                            pending = new CampRecord(pose.Tick, 0, CampStatus.Active, 0, participants, roster, ids);
                        }
                        else if (result == CampStatus.Completed)
                        {
                            if (!current.Active || !Continuous(pose.Tick) || pose.Tick < current.End ||
                                pose.Tick > current.End + 1 || Reason(pose, current) != CampStatus.Ready)
                                throw new InvalidOperationException("不满足连续营火休息");
                            float amount = 0;
                            foreach (string crewId in current.Participants)
                            {
                                int i = state.Crew.FindIndex(c => c.Id == crewId);
                                if (i < 0) throw new InvalidOperationException("参与者已离开");
                                var change = new CampRecovery(state.Crew[i]);
                                changes.Add(change);
                                amount += change.Recovered;
                                state.Crew[i] = change.Candidate;
                            }
                            pending = current.Stop(pose.Tick, result, amount);
                        }
                        else pending = current.Stop(pose.Tick, result);
                    });
                    foreach (var change in changes) change.Publish();
                    GameState.Revision = revision;
                    GameState.Voyage = state.Voyage;
                    player.Location = state.Voyage.ToLocation();
                    delayed = null;
                    return result;
                }
                catch (TradeChangedException)
                {
                    RequiresReload = ChangedOnDisk();
                    return RequiresReload ? CampStatus.Conflict : CampStatus.Unavailable;
                }
                catch (Exception e) when (IsReadError(e))
                {
                    return backup ? CampStatus.BackupFailed : CampStatus.SaveFailed;
                }
                finally { pending = null; busy = false; }
            }
        }
    }
}
