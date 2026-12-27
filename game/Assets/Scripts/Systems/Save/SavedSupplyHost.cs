using System;
using System.IO;
using System.Collections.Generic;
using Whalebone.Systems.Crew;
using Whalebone.Systems.Ecology;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Survival;

namespace Whalebone.Systems.Save
{
    public static partial class SaveSystem
    {
        /// <summary>绑定当前真实船只及场景检查。绑定和预览均不进库，不提前发放任何物资。</summary>
        public static SavedSupplyHost OpenSupplyHost(FishingBoat boat, Func<VoyageSnapshot> capture, Func<bool> atSpring)
            => new SavedSupplyHost(boat, capture, atSpring);

        private sealed class SupplyBackupException : IOException
        {
            internal SupplyBackupException(Exception cause) : base("无法备份原补给存档", cause) { }
        }

        private sealed class SupplyRejected : Exception
        {
            internal readonly SupplyStatus Status;
            internal SupplyRejected(SupplyStatus status) { Status = status; }
        }

        /// <summary>每个世界绑定一次。仅在第一次有效写入时启用新版补给记录。</summary>
        public sealed class SavedSupplyHost
        {
            private readonly FishingBoat boat;
            private readonly PlayerState player;
            private readonly ShipState ship;
            private readonly Func<VoyageSnapshot> capture;
            private readonly Func<bool> atSpring;
            private readonly SupplyState opening;
            private readonly int ownerThread;
            private bool committing;
            private long retryAt;

            /// <summary>存档已被其他会话更新，需要重新加载并绑定。</summary>
            public bool RequiresReload { get; private set; }

            internal SavedSupplyHost(FishingBoat vessel, Func<VoyageSnapshot> read, Func<bool> reachable)
            {
                player = GameState.CurrentPlayer ?? throw new InvalidOperationException("没有活动玩家");
                ship = GameState.CurrentShip ?? throw new InvalidOperationException("没有活动船只");
                boat = vessel ?? throw new ArgumentNullException(nameof(vessel));
                capture = read ?? throw new ArgumentNullException(nameof(read));
                atSpring = reachable ?? throw new ArgumentNullException(nameof(reachable));
                ownerThread = Environment.CurrentManagedThreadId;
                opening = ship.Provisions ?? SupplyState.Open(GameState.Voyage?.Tick ?? 0, ship.CrewIds.Count + 1, ship.Supplies);
                ship.SupplyBound = true;
            }

            private SupplyState Current => ship.Provisions ?? opening;
            private bool Bound => ownerThread == Environment.CurrentManagedThreadId &&
                ReferenceEquals(player, GameState.CurrentPlayer) && ReferenceEquals(ship, GameState.CurrentShip) &&
                player.ShipId == ship.Id;

            /// <summary>空闲帧只读数字，不分配对象，不访问 SQLite，也不调用场景快照。</summary>
            public long NextDueTick => !Bound || RequiresReload ? long.MaxValue : Math.Max(Current.NextDue, retryAt);

            private VoyageSnapshot Frame()
            {
                var frame = capture();
                if (!Bound || frame == null || frame.Boat.LastTick != boat.LastTick ||
                    !MarketStore.SameVessel(frame.Boat, boat.ExportSnapshot()) ||
                    frame.Tick < Current.Tick || frame.ConflictingIslandId != null ||
                    GameState.Voyage != null && GameState.Voyage.Seed != frame.Seed)
                    throw new SupplyRejected(SupplyStatus.Unavailable);
                return frame;
            }

            private SupplyView DescribeFrame(SupplyState state, VoyageSnapshot frame)
            {
                bool connected = frame.Skiff == null && !SkiffStore.Away(ship);
                bool at = connected && frame.Mode == "shore" && frame.ShoreId == IslandChart.Islet.Id &&
                    frame.BerthId == frame.ShoreId && IslandChart.MooredAt(boat) == IslandChart.Islet &&
                    ReefPatch.InRange(frame.X, frame.Y, frame.Z) && atSpring();
                bool deck = connected && frame.Mode == "deck" && frame.Boat.ShipTypeId == ship.ShipTypeId &&
                    OnFishingDeck(frame);
                return new SupplyView(state, frame.Tick, at, deck, boat.IsAnchored && !boat.IsGrounded,
                    new WeatherClock(frame.Seed, frame.Tick, ship.Climate).Current.Rain > 0);
            }

            private static bool OnFishingDeck(VoyageSnapshot frame)
            {
                if (frame.Boat.ShipTypeId == "small_fishing")
                    return Math.Abs(frame.X) <= 1.8 && Math.Abs(frame.Z) <= .8 && Math.Abs(frame.Y - .51) <= .2;
                if (frame.Boat.ShipTypeId != "sloop" || Math.Abs(frame.Y - 1.20) > .2 ||
                    frame.X < -6.69 || frame.X > 6.42) return false;
                // 以 ship_sloop_v1_boxes.csv 的 Walk00–10 取局部甲板保守内界。
                // 真实脚点和障碍物仍由场景判定，不能把收尖船艏视作满宽矩形。
                double halfWidth = frame.X switch
                {
                    < -5.12 => 1.30, < -3.76 => 1.62, < -2.06 => 1.78, < 1.15 => 1.86,
                    < 2.77 => 1.74, < 3.87 => 1.53, < 4.71 => 1.30, < 5.48 => .99,
                    < 6.14 => .62, _ => .43
                };
                return Math.Abs(frame.Z) <= halfWidth;
            }

            /// <summary>以当前现场检查已提交库存。只在打开面板、刷新或接到结果时调用。</summary>
            public SupplyView Read()
            {
                if (!Bound || RequiresReload || committing) return null;
                try { return DescribeFrame(Current, Frame()); }
                catch (Exception e) when (e is SupplyRejected || IsReadError(e)) { return null; }
            }

            /// <summary>未到期时不访问磁盘，失败后退避。频繁读取不触发消费。</summary>
            public SupplyResult Advance()
            {
                if (!Bound || RequiresReload || committing) return new SupplyResult(SupplyStatus.Unavailable);
                if (boat.LastTick < NextDueTick) return new SupplyResult(SupplyStatus.Ready);
                var result = Commit(null, 0);
                if (result.Status != SupplyStatus.Applied)
                    retryAt = boat.LastTick > long.MaxValue - SupplyRules.RetryDelay ? long.MaxValue : boat.LastTick + SupplyRules.RetryDelay;
                return result;
            }

            /// <summary>对一次玩家确认分配唯一 ID。重复提交原动作返回同一数量，不再改变时间或库存。</summary>
            public SupplyResult Execute(string id, SupplyAction action)
            {
                if (!Bound || RequiresReload || committing) return new SupplyResult(SupplyStatus.Unavailable);
                if (!Market.ValidId(id) || action < SupplyAction.Water || action > SupplyAction.Torch)
                    return new SupplyResult(SupplyStatus.Invalid);
                if (Current.Find(id, out var entry))
                {
                    if (entry.Action != action) return new SupplyResult(SupplyStatus.Invalid);
                    // 缓存回执只能用于同一份仍有效的世界。此处只在明确重交旧指令时读盘。
                    var latest = Preview();
                    if (latest.Status != SaveStatus.Ready || latest.Version != SchemaVersion)
                        return new SupplyResult(SupplyStatus.Unavailable);
                    if (latest.Revision != GameState.Revision)
                    {
                        RequiresReload = true;
                        return new SupplyResult(SupplyStatus.Conflict);
                    }
                    return new SupplyResult(SupplyStatus.Replay, entry.Amount, Read());
                }
                var view = Read();
                if (view == null) return new SupplyResult(SupplyStatus.Unavailable);
                if (view.Tick < Current.NextDue && !view.CanExecute(action))
                    return new SupplyResult(view.Check(action), 0, view);
                return Commit(id, action);
            }

            private SupplyResult Commit(string id, SupplyAction action)
            {
                committing = true;
                int amount = 0;
                SupplyView resultView = null;
                try
                {
                    var state = new Snapshot
                    {
                        Player = player, Ship = ship, Crew = new List<CrewMember>(GameState.CrewAgents)
                    };
                    string revision = Persist(state, GameState.Revision, false, (db, old) =>
                    {
                        if (old.Revision != GameState.Revision) throw new TradeChangedException();
                        if (!Bound || old.Player.Id != player.Id || old.Ship.Id != ship.Id)
                            throw new SupplyRejected(SupplyStatus.Unavailable);
                        var frame = Frame();
                        state.Voyage = frame;
                        state.ChangeSupply = plan =>
                        {
                            var current = DescribeFrame(plan, frame);
                            if (id != null)
                            {
                                var status = current.Check(action);
                                if (status != SupplyStatus.Ready) throw new SupplyRejected(status);
                                amount = plan.Apply(frame.Seed, ship.Climate, id, action);
                            }
                            if (!Bound || !MarketStore.SameVoyage(frame, Frame()))
                                throw new SupplyRejected(SupplyStatus.Unavailable);
                            resultView = new SupplyView(plan, frame.Tick, current.AtSpring, current.OnDeck,
                                current.Anchored, current.Raining);
                        };
                    });
                    GameState.Revision = revision;
                    GameState.Voyage = state.Voyage;
                    player.Location = state.Voyage.ToLocation();
                    retryAt = 0;
                    return new SupplyResult(SupplyStatus.Applied, amount, resultView);
                }
                catch (SupplyRejected e) { return new SupplyResult(e.Status); }
                catch (SupplyBackupException) { return new SupplyResult(SupplyStatus.BackupFailed); }
                catch (TradeChangedException)
                {
                    RequiresReload = Bound && ChangedOnDisk();
                    return new SupplyResult(RequiresReload ? SupplyStatus.Conflict : SupplyStatus.Unavailable);
                }
                catch (Exception e) when (IsReadError(e)) { return new SupplyResult(SupplyStatus.SaveFailed); }
                finally { committing = false; }
            }
        }

        private static void ProtectSupply(SqliteDb db, Snapshot old, Snapshot state, bool hasCapture)
        {
            if (state.Ship.Provisions == null && !SupplyState.SupportsLegacy(state.Ship.Supplies))
                throw new InvalidOperationException("补给种类或数量超出原船储位");
            if (VersionOf(db) < SchemaVersion) return; // 旧格式由 ProtectLegacy 负责备份。
            if (!SupplyState.SameStores(old.Ship.Supplies, state.Ship.Supplies) ||
                !SupplyStore.Same(old.Ship.Provisions, state.Ship.Provisions))
                throw new InvalidOperationException("活动补给与最后一次完整存档不一致");
            if (old.Ship.Provisions != null || !state.Ship.SupplyBound || state.Voyage == null && !hasCapture) return;
            try
            {
                string source = Path.GetFullPath(ResolveDbPath());
                string folder = Path.Combine(Path.GetDirectoryName(source), "Backups");
                string backup = CreateRecoveryCopy(source, folder);
                if (!Describe(db, old).SameSource(Inspect(backup)) || PathStatus() != SaveStatus.Ready)
                    throw new IOException("首次补给写入前备份不一致");
            }
            catch (Exception e) when (IsReadError(e)) { throw new SupplyBackupException(e); }
        }

        private static void PrepareSupply(Snapshot state, Snapshot old)
        {
            var plan = old.Ship.Provisions;
            var frame = state.Voyage;
            if (plan == null && (!state.Ship.SupplyBound || frame == null)) return;
            if (frame == null || old.Voyage != null && (old.Voyage.Tick > frame.Tick || old.Voyage.Seed != frame.Seed))
                throw new InvalidOperationException("补给不能回退日期或切换天气种子");
            plan ??= SupplyState.Open(old.Voyage?.Tick ?? 0, old.Crew.Count + 1, old.Ship.Supplies);
            plan.Advance(frame.Tick);
            plan.SetPeople(state.Crew.Count + 1);
            state.ChangeSupply?.Invoke(plan);
            state.SupplyPlan = plan;
            state.SupplyStores = plan.ExportStores();
        }
    }
}
