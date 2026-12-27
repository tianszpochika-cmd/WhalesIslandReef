using System;
using System.Collections.Generic;
using Whalebone.Systems.Crew;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Navigation;

namespace Whalebone.Systems.Save
{
    public static partial class SaveSystem
    {
        /// <summary>仅由本地停靠系统装配。离港、换船、换档或没有符合条件的交易点时不得授权。</summary>
        public static SavedTradeHost OpenTradeHost(FishingBoat vessel, Func<VoyageSnapshot> capture,
            Func<string> authorizedPort) => new SavedTradeHost(vessel, capture, authorizedPort);

        private sealed class TradeChangedException : Exception { }

        /// <summary>活动船与交易规则之间的同步事务边界。创建于游戏线程，切档后必须重新绑定。</summary>
        public sealed partial class SavedTradeHost : ITradeHost
        {
            private readonly PlayerState player;
            private readonly ShipState ship;
            private readonly FishingBoat vessel;
            private readonly Func<VoyageSnapshot> capture;
            private readonly Func<string> authorizedPort;
            private readonly int thread;
            private bool committing;

            /// <summary>其他进程已提交。此宿主只可再次读取既有回执，重新 Load 并重建宿主后才能再报价。</summary>
            public bool RequiresReload { get; private set; }

            internal SavedTradeHost(FishingBoat live, Func<VoyageSnapshot> read, Func<string> access)
            {
                player = GameState.CurrentPlayer ?? throw new InvalidOperationException("没有活动玩家");
                ship = GameState.CurrentShip ?? throw new InvalidOperationException("没有活动船只");
                vessel = live ?? throw new ArgumentNullException(nameof(live));
                capture = read ?? throw new ArgumentNullException(nameof(read));
                authorizedPort = access ?? throw new ArgumentNullException(nameof(access));
                thread = Environment.CurrentManagedThreadId;
            }

            private bool Bound => Environment.CurrentManagedThreadId == thread &&
                ReferenceEquals(player, GameState.CurrentPlayer) && ReferenceEquals(ship, GameState.CurrentShip) &&
                player.ShipId == ship.Id && PathStatus() == SaveStatus.Ready;

            private VoyageSnapshot Capture(Snapshot old)
            {
                if (!Bound || old == null || old.Player.Id != player.Id || old.Ship.Id != ship.Id ||
                    old.Revision != GameState.Revision) throw new TradeChangedException();
                MarketStore.RequireSameAssets(old.Player, old.Ship, player, ship);
                var frame = capture();
                if (old.Ship.Climate != ship.Climate || frame == null || frame.Skiff != null || SkiffStore.Away(ship) || !Bound || frame.Boat.LastTick != vessel.LastTick ||
                    old.Voyage != null && (old.Voyage.Seed != frame.Seed || old.Voyage.Tick > frame.Tick))
                    throw new TradeChangedException();
                // 船只状态只能采信绑定的船体，现场提供角色局部坐标与同一帧时钟。
                return WithBoat(frame, vessel.ExportSnapshot());
            }

            private static VoyageSnapshot WithBoat(VoyageSnapshot frame, VesselSnapshot boat)
                => new VoyageSnapshot(frame.Seed, frame.Tick, boat, frame.Mode, frame.X, frame.Y, frame.Z, frame.Yaw);

            private TradeContext Context(MarketBook book, VoyageSnapshot frame, string orderId)
            {
                string port = authorizedPort();
                if (vessel.LastTick != frame.Boat.LastTick || !MarketStore.SameVessel(frame.Boat, vessel.ExportSnapshot()))
                    throw new TradeChangedException();
                var shipType = ShipTypeSeed.Find(ship.ShipTypeId);
                if (!Bound || shipType == null || vessel.ShipTypeId != ship.ShipTypeId ||
                    frame.Boat.ShipTypeId != ship.ShipTypeId) throw new TradeChangedException();
                if (vessel.Fitted!=ship.Installed || book.Fitted!=ship.Installed) throw new TradeChangedException();
                var hold = VesselLoading.Describe(ship.Id,RefitRules.Slots(ship.ShipTypeId,ship.Installed),
                    ship.Hull,ship.HullMax,ship.Cargo,ship.ShipTypeId,ship.Installed);
                long day = MarketRulesV1.DayAt(frame.Tick);
                // 现场回调负责柜台距离、跳板和可见性。岸上交易须再核对所属岛和实际泊位。
                bool eligible = ship.HullHost?.Unsafe!=true && !SkiffStore.Away(ship) && vessel.IsAnchored && (frame.Mode != "shore" ||
                    IslandChart.Find(port)?.HasMarket == true && frame.ShoreId == port && frame.BerthId == port);
                return new TradeContext(player.Id, player.Id, book.Revision, frame.Tick, day, eligible,
                    player.Money, hold, book.Port(port), book.Find(orderId)).ObserveWeather(frame.Seed, ship.Climate,
                        port==Goods.Town || port==Goods.Village ? book.Office.Policy(port,frame.Tick) : null,
                        eligible && frame.Mode=="shore" && frame.Skiff==null && vessel.Helm==HelmSource.None &&
                        IslandChart.MooredAt(vessel)?.Id==port);
            }

            /// <summary>只读当前世界，不升级旧档。若账簿或现场不可用则不能产生有效报价。</summary>
            public TradeContext Read(string orderId)
            {
                if (!Bound || committing) return null;
                try
                {
                    using var db = new SqliteDb(ResolveDbPath(), readOnly: true);
                    db.Execute("BEGIN");
                    var state = ReadSnapshot(db);
                    if (state == null || state.Player.Id != player.Id || state.Ship.Id != ship.Id) return null;
                    RequiresReload |= state.Revision != GameState.Revision;
                    // 已提交回执属于当前玩家和世界。访问不重新授权交易，也不依赖已关闭的场景回调。
                    if (state.Book.Find(orderId) is TradeReceipt previous)
                        return new TradeContext(player.Id, player.Id, state.Book.Revision, 0, 0, false,
                            player.Money, null, null, previous);
                    if (RequiresReload) return null;
                    var frame = Capture(state);
                    return Context(state.Book, frame, orderId);
                }
                catch (Exception e) when (e is TradeChangedException || IsReadError(e)) { return null; }
            }

            /// <summary>查询同一玩家已经提交的订单，不接受其他玩家的订单身份。</summary>
            public TradeReceipt FindReceipt(string orderId)
            {
                if (!Bound || committing || !Market.ValidId(orderId)) return null;
                try
                {
                    using var db = new SqliteDb(ResolveDbPath(), readOnly: true);
                    db.Execute("BEGIN");
                    var state = ReadSnapshot(db);
                    if (state == null || state.Player.Id != player.Id || state.Ship.Id != ship.Id) return null;
                    RequiresReload |= state.Revision != GameState.Revision;
                    return state.Book.Find(orderId);
                }
                catch (Exception e) when (IsReadError(e)) { return null; }
            }

            /// <summary>按当前时刻一次补齐跨日外部产销。无跨日变化不重写存档。</summary>
            public TradeCommit AdvanceMarketDay()
            {
                var state = Read(null);
                if (state?.Port == null || !state.Reachable) return TradeCommit.Failed;
                if (state.Day == state.Port.DayCursor) return TradeCommit.Committed;
                return Commit(null);
            }

            /// <summary>只信任原始报价与订单号。事务内重新计算差量，不接受外部写回的候选金额。</summary>
            public TradeCommit TryCommit(TradePost post) => post == null || post.Receipt.Quote.Covert ?
                TradeCommit.Failed : Commit(post.Receipt);

            private TradeCommit Commit(TradeReceipt request,bool covert=false)
            {
                if (!Bound || committing || RequiresReload) return TradeCommit.Conflict;
                committing = true;
                try
                {
                    var state = new Snapshot
                    {
                        Player = player, Ship = ship, Crew = new List<CrewMember>(GameState.CrewAgents)
                    };
                    string revision = Persist(state, GameState.Revision, false, (db, old) =>
                    {
                        var frame = Capture(old);
                        var book = old.Book;
                        var context = Context(book, frame, request?.OrderId);
                        if (context.Port == null || !context.Reachable ||
                            request!=null && (request.Quote.Covert!=covert || !covert && request.Tick!=context.Tick) ||
                            covert && (request==null || frame.Mode!="shore" || vessel.Helm!=HelmSource.None ||
                                IslandChart.MooredAt(vessel)?.Id!=context.Port.Id)) throw new TradeChangedException();
                        state.Voyage = frame;
                        if (request == null)
                        {
                            if (context.Day <= book.Day) throw new TradeChangedException();
                            book.Advance(context.Day);
                        }
                        else
                        {
                            if (Market.Prepare(context, request.OrderId, request.Quote, out var post).Status
                                != TradeStatus.Ready) throw new TradeChangedException();
                            VesselLoading.CheckMass(ship.Cargo, context.Hold.MaxSlots, frame.Boat,ship.ShipTypeId,ship.Installed);
                            // 旧格式升级已由 ProtectLegacy 备份。其余首笔新来源共享同事务的原库保护。
                            if (!old.PassageBackup && (post.Receipt.Quote.Weather!=null && book.WeatherOrders.Count==0 ||
                                post.Receipt.Quote.Warrant!=null && book.Office.Entries==0))
                                ProtectPassage(db, old, state);
                            if (post.Receipt.Quote.Warrant!=null && book.Office.Entries==0 &&
                                book.Office.UsesReservedKey(player.Reputation)) throw new TradeChangedException();
                            state.Approved = post;
                            state.LoadPlan = new VesselLoading(vessel, post, ship.Cargo, ship.Hull, ship.HullMax);
                            state.Voyage = WithBoat(frame, state.LoadPlan.Snapshot);
                            book.Record(post.Receipt);
                        }
                        MarketStore.Write(db, player.Id, book, state.Approved?.Receipt);
                    });
                    // 沿用当前对象，保留船员会话身份。任一前置或 SQLite COMMIT 失败都到不了这里。
                    if (state.Approved != null)
                    {
                        state.Approved.PublishBalance(ref player.Money);
                        state.LoadPlan.Publish(ref ship.Hull, ref ship.Cargo);
                    }
                    GameState.Revision = revision;
                    GameState.Voyage = state.Voyage;
                    player.Location = state.Voyage.ToLocation();
                    return TradeCommit.Committed;
                }
                catch (TradeChangedException) { return TradeCommit.Conflict; }
                catch (Exception e) when (IsReadError(e)) { return TradeCommit.Failed; }
                finally { committing = false; }
            }
        }
    }
}
