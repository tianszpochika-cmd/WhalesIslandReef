using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Whalebone.Systems.Crew;
using Whalebone.Systems.Events;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Survival;

namespace Whalebone.Systems.Save
{
    public static partial class SaveSystem
    {
        /// <summary>每个活动世界只绑定一次。创建和读取不触发事件或写入档案。</summary>
        public static SavedEventHost OpenEventHost(FishingBoat boat, WeatherClock clock, Func<VoyageSnapshot> capture,
            SavedSupplyHost supplies, SavedWatchHost watch) => new SavedEventHost(boat, clock, capture, supplies, watch);

        /// <summary>三岛航区的单船事件服务。只在游戏小时中点确认现场，未命中不触发 SQLite 事务。</summary>
        public sealed class SavedEventHost
        {
            private readonly PlayerState player;
            private readonly ShipState ship;
            private readonly FishingBoat boat;
            private readonly WeatherClock clock;
            private readonly Func<VoyageSnapshot> capture;
            private readonly SavedSupplyHost supplies;
            private readonly SavedWatchHost watch;
            private readonly EventJournal journal;
            private readonly Writer writer;
            private readonly int thread = Environment.CurrentManagedThreadId;
            private bool busy;
            private long next;
            private VoyageSnapshot pose;

            /// <summary>事务发生跨进程冲突后，原服务不再提交。</summary>
            public bool RequiresReload { get; private set; }
            /// <summary>最早需要采样的步。供每帧判断，无日志复制、数据库访问或场景采样。</summary>
            public long NextDueTick => Bound && !RequiresReload ? next : long.MaxValue;
            /// <summary>最近八次已生效记录，倒序。仅在成功提交后重建。</summary>
            public IReadOnlyList<EventRecord> Recent { get; private set; }
            /// <summary>无已触发事件时为空。</summary>
            public EventRecord? Latest => Recent.Count == 0 ? (EventRecord?)null : Recent[0];
            /// <summary>当前世界已生效的事件总数。</summary>
            public int Count => journal.Capture().Entries.Count;

            internal SavedEventHost(FishingBoat vessel, WeatherClock time, Func<VoyageSnapshot> read,
                SavedSupplyHost stores, SavedWatchHost duties)
            {
                player = GameState.CurrentPlayer ?? throw new InvalidOperationException("无活动船长");
                ship = GameState.CurrentShip ?? throw new InvalidOperationException("无活动船舶");
                boat = vessel ?? throw new ArgumentNullException(nameof(vessel));
                clock = time ?? throw new ArgumentNullException(nameof(time));
                capture = read ?? throw new ArgumentNullException(nameof(read));
                supplies = stores ?? throw new ArgumentNullException(nameof(stores));
                watch = duties ?? throw new ArgumentNullException(nameof(duties));
                if (ship.Events != null || ship.WatchHost != watch || !ship.SupplyBound ||
                    clock.Model != ship.Climate || watch.Readings.Tick != clock.Tick ||
                    GameState.Voyage != null && GameState.Voyage.Seed != clock.Seed)
                    throw new InvalidOperationException("事件与世界或时钟不匹配");
                journal = ship.EventHistory == null ? new EventJournal(player.Id, ship.Id, clock) :
                    EventJournal.Restore(ship.EventHistory, player.Id, ship.Id, clock);
                writer = new Writer(this);
                next = NextCheck(clock.Tick);
                Refresh();
                ship.Events = this;
            }

            private bool Bound => Environment.CurrentManagedThreadId == thread && ship.Events == this &&
                GameState.CurrentPlayer == player && GameState.CurrentShip == ship && player.ShipId == ship.Id;

            private static long NextCheck(long tick)
            {
                const int window = EventRules.Window;
                long gap = window / 2 - tick % window;
                if (gap <= 0) gap += window;
                return tick >= long.MaxValue - gap ? long.MaxValue : tick + gap;
            }

            private void Refresh()
            {
                var all = journal.Capture().Entries;
                var recent = new EventRecord[Math.Min(all.Count, 8)];
                for (int i = 0; i < recent.Length; i++) recent[i] = all[all.Count - i - 1];
                Recent = Array.AsReadOnly(recent);
            }

            private EventFrame Scene()
            {
                if (!Bound || clock.Tick != boat.LastTick || clock.Tick != watch.Readings.Tick ||
                    supplies.RequiresReload || clock.Tick >= supplies.NextDueTick) throw new TradeChangedException();
                var observed = capture();
                var stores = supplies.Read();
                if (!Bound || observed == null || stores == null || observed.Tick != clock.Tick || observed.Seed != clock.Seed ||
                    observed.ConflictingIslandId != null || !MarketStore.SameVessel(observed.Boat, boat.ExportSnapshot()) ||
                    pose != null && !MarketStore.SameVoyage(pose, observed) ||
                    stores.AtSpring && (observed.Mode != "shore" || observed.ShoreId != IslandChart.Islet.Id ||
                        !Ecology.ReefPatch.InRange(observed.X, observed.Y, observed.Z)))
                    throw new TradeChangedException();
                pose = observed;
                return new EventFrame(player.Id, ship.Id, clock, boat, stores, ship.CrewIds, GameState.CrewAgents, watch.Readings);
            }

            /// <summary>在 clock、watch 和补给成功同步之后调用。每窗最多一项，不跨场景追发。</summary>
            public EventStatus Step()
            {
                if (!Bound || busy || RequiresReload) return EventStatus.Stale;
                if (clock.Tick < next) return EventStatus.Ineligible;
                long due = next;
                next = NextCheck(clock.Tick);
                if (clock.Tick != due) return EventStatus.Stale;
                busy = true;
                try
                {
                    var frame = Scene();
                    bool anyEligible = false;
                    int offset = (int)(clock.Tick / EventRules.Window % 8);
                    for (int i = 0; i < 8; i++)
                    {
                        var kind = (VoyageEvent)(1 + (i + offset) % 8);
                        if (!EventRules.Eligible(kind, frame, out _, out int modifier)) continue;
                        anyEligible = true;
                        if (EventRules.Roll(clock.Seed, kind, clock.Tick) >= EventRules.BaseChance(kind) + modifier) continue;
                        var result = journal.Resolve(kind, frame, writer);
                        if (result == EventStatus.CoolingDown || result == EventStatus.Replay) continue;
                        if (result == EventStatus.Hit) Refresh();
                        return result;
                    }
                    return anyEligible ? EventStatus.Miss : EventStatus.Ineligible;
                }
                catch (Exception e) when (e is TradeChangedException || IsReadError(e))
                {
                    RequiresReload = ChangedOnDisk();
                    return RequiresReload ? EventStatus.Stale : EventStatus.Rejected;
                }
                finally { busy = false; pose = null; }
            }

            // 只供事件领域调用，不能从 UI 自行构造补给动作或提交指定事件。
            private sealed class Writer : IEventTransaction
            {
                private readonly SavedEventHost host;
                internal Writer(SavedEventHost owner) => host = owner;

                public SupplyState SupplyDraft(long tick)
                {
                    var ship = host.ship;
                    var stored = GameState.Voyage;
                    var data = ship.Provisions;
                    var draft = data == null
                        ? SupplyState.Open(stored?.Tick ?? 0, ship.CrewIds.Count + 1, ship.Supplies)
                        : SupplyStore.Read(SaveJson.ParseDict(SaveJson.Stringify(
                            SupplyStore.Encode(data, ship.Id, host.clock.Seed))), ship, stored);
                    draft.Advance(tick);
                    return draft;
                }

                public bool TryCommit(EventPlan candidate) => host.Commit(candidate);
            }

            private bool Commit(EventPlan candidate)
            {
                var entry = candidate.Record;
                var state = new Snapshot
                {
                    Player = player, Ship = ship, Crew = new List<CrewMember>(GameState.CrewAgents),
                    Voyage = pose, NextEvents = candidate.Next
                };
                if (!Bound || !busy || !entry.Hit || entry.Tick != clock.Tick ||
                    (ship.EventHistory?.Entries.Count ?? 0) != Count) return false;
                if (candidate.MemberAfter != null)
                {
                    int index = state.Crew.FindIndex(c => c.Id == entry.CrewId);
                    if (index < 0) return false;
                    // 用独立候选同时计算值更校验和船员行，避免旧疲劳与新疲劳分两次写入。
                    var actor = new CrewMember(candidate.MemberAfter);
                    state.Crew[index] = actor;
                    if (watch.Lookout?.Id == actor.Id && actor.AssessWatch(WatchPost.Lookout) != CrewDecision.Allowed)
                    {
                        actor.TryVolunteer("deckhand", true);
                        state.RelieveLookout = true;
                    }
                }
                string revision = Persist(state, GameState.Revision, false, (db, old) =>
                {
                    var live = Scene();
                    if (!EventRules.Eligible(entry.Kind, live, out var actor, out int adjustment) ||
                        actor?.Id != entry.CrewId || adjustment != entry.Modifier || live.Nearest.Id != entry.IslandId)
                        throw new TradeChangedException();
                    if (candidate.SupplyAfter != null)
                    {
                        state.ChangeSupply = draft =>
                        {
                            var action = EventRules.StoreAction(entry.Kind).Value;
                            if (!live.Stores.AtSpring || !live.Stores.CanExecute(action) ||
                                draft.Apply(clock.Seed, clock.Model, entry.EffectId, action) != entry.Amount ||
                                !SupplyStore.Same(draft, candidate.SupplyAfter))
                                throw new InvalidDataException("事件补给未获现场核准");
                        };
                    }
                });
                GameState.Revision = revision;
                GameState.Voyage = state.Voyage;
                player.Location = state.Voyage.ToLocation();
                return true;
            }
        }
    }
}
