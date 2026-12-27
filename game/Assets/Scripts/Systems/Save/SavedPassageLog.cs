using System;
using System.Collections.Generic;
using System.IO;
using Whalebone.Systems.Crew;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Navigation;

namespace Whalebone.Systems.Save
{
    public static partial class SaveSystem
    {
        /// <summary>只在绑定当前场景与真实船只后使用。确认同时核对航次、账户与船员收款。</summary>
        public static SavedPassageLog OpenPassageLog(FishingBoat boat, Func<VoyageSnapshot> capture)
            => new SavedPassageLog(boat, capture);

        private static void ProtectPassage(SqliteDb db, Snapshot old, Snapshot state)
        {
            // 补给、值更、登记或首张支付凭证同次启用时，只保留一份原库备份。
            if (old.Ship.Provisions == null && state.Ship.SupplyBound || state.PassageBackup) return;
            string source = Path.GetFullPath(ResolveDbPath());
            string copy = CreateRecoveryCopy(source, Path.Combine(Path.GetDirectoryName(source), "Backups"));
            if (!Describe(db, old).SameSource(Inspect(copy)) || PathStatus() != SaveStatus.Ready)
                throw new InvalidDataException("航次备份无法核验");
            state.PassageBackup = true;
        }

        private static void StartPassage(SqliteDb db, Snapshot old, Snapshot state, string[] members, TradeReceipt[] receipts)
        {
            ProtectPassage(db, old, state);
            state.Trail = PassageTrail.Start(state.Player.Id, state.Ship.Id, old.Revision, members, state.Voyage, receipts);
        }

        private sealed class PassageRefused : Exception
        {
            internal readonly PassageStatus Status;
            internal PassageRefused(PassageStatus status) { Status = status; }
        }

        public sealed partial class SavedPassageLog
        {
            private readonly FishingBoat boat;
            private readonly Func<VoyageSnapshot> capture;
            private readonly PlayerState player;
            private readonly ShipState ship;
            private readonly int thread;
            private bool busy;
            public bool RequiresReload { get; private set; }

            internal SavedPassageLog(FishingBoat boat, Func<VoyageSnapshot> capture)
            {
                this.boat = boat ?? throw new ArgumentNullException(nameof(boat));
                this.capture = capture ?? throw new ArgumentNullException(nameof(capture));
                player = GameState.CurrentPlayer ?? throw new InvalidOperationException("无所属角色");
                ship = GameState.CurrentShip ?? throw new InvalidOperationException("无所属船只");
                thread = Environment.CurrentManagedThreadId;
            }

            private bool Attached => thread == Environment.CurrentManagedThreadId &&
                ReferenceEquals(player, GameState.CurrentPlayer) && ReferenceEquals(ship, GameState.CurrentShip) &&
                ship.Id == player.ShipId && !RequiresReload;

            private bool Bound => Attached && PathStatus() == SaveStatus.Ready;

            /// <summary>准备阶段按已读报表的本港判断是否需要调用 Observe。本判断不读盘、不授予确认权限。</summary>
            public bool OutsideHarbor(string homePort) => Attached && !busy &&
                PassageTrail.Outside(IslandChart.Find(homePort), boat);

            private static string[] Members(ShipState ship)
            {
                var ids = ship.CrewIds.ToArray();
                Array.Sort(ids, StringComparer.Ordinal);
                return ids;
            }

            private bool SameCrew(Snapshot stored, string[] crew)
            {
                if (!PassageTrail.SameMembers(crew, Members(stored.Ship))) return false;
                var ids = new HashSet<string>(crew, StringComparer.Ordinal);
                if (ids.Count != crew.Length || ids.Count != GameState.CrewAgents.Count) return false;
                foreach (var member in GameState.CrewAgents) if (!ids.Remove(member.Id)) return false;
                return ids.Count == 0;
            }

            private VoyageSnapshot Site(Snapshot state)
            {
                if (state == null || state.Player.Id != player.Id || state.Ship.Id != ship.Id ||
                    state.Revision != GameState.Revision) throw new TradeChangedException();
                if (!Bound || state.Ship.Climate != ship.Climate || !SameCrew(state, Members(ship)))
                    throw new PassageRefused(PassageStatus.ReviewAgain);
                MarketStore.RequireSameAssets(state.Player, state.Ship, player, ship);
                var frame = capture();
                if (frame == null || frame.Skiff != null || SkiffStore.Away(ship) ||
                    !Bound || frame.ConflictingIslandId != null ||
                    !MarketStore.SameVessel(frame.Boat, boat.ExportSnapshot()) ||
                    state.Voyage != null && (state.Voyage.Seed != frame.Seed || frame.Tick < state.Voyage.Tick))
                    throw new PassageRefused(PassageStatus.Unavailable);
                return frame;
            }

            private Snapshot InspectCurrent(SqliteDb db)
            {
                db.Execute("BEGIN");
                if (VersionOf(db) != SchemaVersion) throw new PassageRefused(PassageStatus.Unavailable);
                var data = ReadSnapshot(db);
                if (Describe(db, data).Status != SaveStatus.Ready) throw new PassageRefused(PassageStatus.Unavailable);
                return data;
            }

            /// <summary>只读、无发放。尚未登记的历史订单单列，库存成本照常向后结转。</summary>
            public PassageReport Read()
            {
                if (!Bound || busy || SkiffStore.Away(ship)) return null;
                busy = true;
                try
                {
                    using var db = new SqliteDb(ResolveDbPath(), readOnly: true);
                    var state = InspectCurrent(db);
                    var site = Site(state);
                    return PassageTrail.Project(state.Trail, state.Opening, PassageTrail.Ordered(db, state.Book),
                        player.Id, state.Revision, state.Ship, state.Player.Money, Members(state.Ship), site, state.Book.Yard, state.Book.HullPostings, state.Book.Refits, state.Book.SeaOrders);
                }
                catch (TradeChangedException) { RequiresReload = ChangedOnDisk(); return null; }
                catch (PassageRefused) { return null; }
                catch (Exception e)
                {
                    // IL2CPP 下异常筛选器与嵌套的只读连接释放存在兼容问题。
                    if (!IsReadError(e)) throw;
                    return null;
                }
                finally { busy = false; }
            }

            /// <summary>在首次实际靠岸或离开本港泊区后调用。不要由 Update 高频轮询数据库。</summary>
            public PassageStatus Observe() => Submit(null, null, null);

            /// <summary>历史无薪报表兼容检查专用。实际游戏入口必须提供支付选择。</summary>
            internal PassageStatus Confirm(string id, PassageReport approved)
            {
                if (!Market.ValidId(id) || approved == null || approved.Current == null) return PassageStatus.Invalid;
                if (approved.WorldId != player.Id || approved.ShipId != ship.Id) return PassageStatus.Conflict;
                return Submit(id, approved, null);
            }

            private PassageStatus Submit(string id, PassageReport approved, PayChoice? choice)
            {
                if (busy || !Bound || SkiffStore.Away(ship)) return PassageStatus.Unavailable;
                busy = true;
                try
                {
                    PassageStatus expected;
                    using (var db = new SqliteDb(ResolveDbPath(), readOnly: true))
                    {
                        var current = InspectCurrent(db);
                        if (current.Player.Id != player.Id || current.Ship.Id != ship.Id) throw new TradeChangedException();
                        if (id != null && current.Trail?.Previous(id, approved, choice) is PassageStatus prior)
                        {
                            RequiresReload = current.Revision != GameState.Revision;
                            return prior;
                        }
                        if (current.Revision != GameState.Revision) throw new TradeChangedException();
                        expected = Check(current, Site(current), approved);
                        if (expected == PassageStatus.Unchanged) return expected;
                        if (choice.HasValue)
                        {
                            var plan = QuotePayroll(current, approved, choice.Value);
                            if (!plan.CanConfirm) return plan.Status;
                        }
                    }

                    var state = new Snapshot
                    {
                        Player = player, Ship = ship, Crew = new List<CrewMember>(GameState.CrewAgents)
                    };
                    string revision = Persist(state, GameState.Revision, false, (db, old) =>
                    {
                        var frame = Site(old);
                        if (Check(old, frame, approved) != expected)
                            throw new PassageRefused(PassageStatus.ReviewAgain);
                        var receipts = PassageTrail.Ordered(db, old.Book);
                        var crew = Members(ship);
                        if (approved != null && !PassageTrail.MatchesOrders(approved.Current, receipts))
                            throw new PassageRefused(PassageStatus.ReviewAgain);
                        state.ApprovedRoster = crew;
                        state.Voyage = frame;
                        if (expected == PassageStatus.Registered)
                        {
                            StartPassage(db, old, state, crew, receipts);
                        }
                        else if (expected == PassageStatus.Returned)
                        {
                            if (!state.Trail.HasPayrollData) ProtectPassage(db, old, state);
                            state.Trail.SetReturn(frame, crew);
                        }
                        else if (expected == PassageStatus.Departed && state.Trail.Departed)
                            state.Trail.InvalidateReturn(frame);
                        else
                        {
                            if (choice.HasValue)
                            {
                                var basis = PassageTrail.Project(old.Trail, old.Opening, receipts, player.Id, old.Revision,
                                    old.Ship, old.Player.Money, crew, frame, old.Book.Yard, old.Book.HullPostings, old.Book.Refits, old.Book.SeaOrders);
                                if (basis.Current.TradeResult != approved.Current.TradeResult ||
                                    basis.Current.ProvisionSpend != approved.Current.ProvisionSpend ||
                                    basis.Current.HullEvents != approved.Current.HullEvents ||
                                    basis.Current.LostCargoCost != approved.Current.LostCargoCost ||
                                    basis.Current.LostUnits != approved.Current.LostUnits ||
                                    basis.Current.SalvagedUnits != approved.Current.SalvagedUnits ||
                                    basis.Current.CashAfter != approved.Current.CashAfter)
                                    throw new PassageRefused(PassageStatus.ReviewAgain);
                                var plan = QuotePayroll(old, basis, choice.Value);
                                if (!plan.CanConfirm) throw new PassageRefused(plan.Status);
                                state.Payroll = new PayrollCommit(plan, id, frame.Tick, receipts.Length, state.Crew);
                                MarketStore.WritePayroll(db, player.Id, old.Book, state.Payroll.Receipt);
                            }
                            state.Trail.Record(id ?? "", old.Revision, crew, frame, receipts, state.Payroll?.Receipt);
                        }
                        if (!MarketStore.SameVoyage(frame, Site(old)) || !SameCrew(old, crew))
                            throw new PassageRefused(PassageStatus.ReviewAgain);
                    });
                    GameState.Revision = revision;
                    GameState.Voyage = state.Voyage;
                    player.Location = state.Voyage.ToLocation();
                    return expected;
                }
                catch (PassageRefused e) { return e.Status; }
                catch (TradeChangedException)
                {
                    RequiresReload = ChangedOnDisk();
                    return PassageStatus.ReviewAgain;
                }
                catch (Exception e) when (IsReadError(e)) { return PassageStatus.SaveFailed; }
                finally { busy = false; }
            }

            private PassageStatus Check(Snapshot old, VoyageSnapshot site, PassageReport approved)
            {
                if (approved == null)
                {
                    if (old.Trail == null)
                        return PassageTrail.Landed(site, site.ShoreId) ? PassageStatus.Registered : PassageStatus.Unchanged;
                    if (old.Trail.Departed)
                    {
                        if (old.Trail.ReturnTick.HasValue)
                            return site.BerthId == old.Trail.Home ? PassageStatus.Unchanged : PassageStatus.Departed;
                        return old.Trail.CanReturn(site) ? PassageStatus.Returned : PassageStatus.Unchanged;
                    }
                    return old.Trail.CanDepart(site)
                        ? PassageStatus.Departed : PassageStatus.Unchanged;
                }

                var item = approved.Current;
                if (old.Trail == null || approved.SaveRevision != old.Revision ||
                    item.PassageId != old.Trail.PassageId(old.Trail.Number) || item.HomePort != old.Trail.Home ||
                    item.AfterSequence != old.Trail.StartCursor || item.ThroughSequence != old.Book.Count ||
                    item.ReturnTick != old.Trail.ReturnTick ||
                    !PassageTrail.SameMembers(item.CrewIds, Members(ship)))
                    throw new PassageRefused(PassageStatus.ReviewAgain);
                if (!approved.CanConfirm || !old.Trail.Departed || !PassageTrail.Landed(site, old.Trail.Home) ||
                    site.Tick <= item.DepartureTick)
                    throw new PassageRefused(PassageStatus.NotReturned);
                return PassageStatus.Confirmed;
            }
        }
    }
}
