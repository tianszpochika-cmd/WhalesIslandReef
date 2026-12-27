using System;
using System.Collections.Generic;
using Whalebone.Systems.Crew;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Navigation;

namespace Whalebone.Systems.Save
{
    public static partial class SaveSystem
    {
        public sealed partial class SavedPassageLog
        {
            /// <summary>实际返抵本港后的工资方案。只展开船员系统在候选副本上给出的反应，不改变账目。</summary>
            public PayrollPreview PreviewPayroll(PassageReport approved, PayChoice choice)
            {
                if (busy || !Bound || SkiffStore.Away(ship)) return new PayrollPreview(PassageStatus.Unavailable, choice);
                if (approved?.Current == null || approved.ShipId != ship.Id || approved.WorldId != player.Id)
                    return new PayrollPreview(PassageStatus.Invalid, choice);
                busy = true;
                try
                {
                    using var db = new SqliteDb(ResolveDbPath(), readOnly: true);
                    var state = InspectCurrent(db);
                    var frame = Site(state);
                    Check(state, frame, approved);
                    var orders = PassageTrail.Ordered(db, state.Book);
                    if (!PassageTrail.MatchesOrders(approved.Current, orders))
                        return new PayrollPreview(PassageStatus.ReviewAgain, choice);
                    var preview = QuotePayroll(state, approved, choice);
                    if (!preview.CanConfirm) return preview;
                    var pending = new PayrollCommit(preview, Guid.NewGuid().ToString("N"), frame.Tick, orders.Length,
                        GameState.CrewAgents);
                    return new PayrollPreview(preview, pending.Receipt.Members, PassageStatus.Ready);
                }
                catch (PassageRefused e) { return new PayrollPreview(e.Status, choice); }
                catch (TradeChangedException)
                {
                    RequiresReload = ChangedOnDisk();
                    return new PayrollPreview(PassageStatus.ReviewAgain, choice);
                }
                catch (Exception e) when (IsReadError(e)) { return new PayrollPreview(PassageStatus.Unavailable, choice); }
                finally { busy = false; }
            }

            private PayrollPreview QuotePayroll(Snapshot state, PassageReport approved, PayChoice choice)
            {
                var report = approved.Current;
                if (!report.DepartureTick.HasValue || !report.ReturnTick.HasValue)
                    return new PayrollPreview(PassageStatus.MissingReturn, choice);
                if (state.Trail == null || !PassageTrail.SameMembers(report.CrewIds, state.Trail.LockedCrew) ||
                    !SameCrew(state, Members(ship)))
                    return new PayrollPreview(PassageStatus.RosterChanged, choice);
                var names = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var member in GameState.CrewAgents) names.Add(member.Id, member.DisplayName);
                var original = state.Trail.DepartureCrew;
                var ordered = new string[original.Count];
                int missing = 0;
                for (int i = 0; i < ordered.Length; i++)
                    if (!names.TryGetValue(original[i], out ordered[i])) missing++;
                if (missing > 0)
                    return PayrollRulesV1.Missing(choice, report, state.Player.Money, original.Count, missing);
                return PayrollRulesV1.Quote(choice, report.PassageId, report.DepartureTick.Value, report.ReturnTick.Value,
                    state.Player.Money, report.OperatingBeforeWages, original, ordered);
            }

            /// <summary>用同一确认号重试。工资、分红和角色反应均在最新现场重新计算。</summary>
            public PassageStatus Confirm(string id, PassageReport approved, PayChoice choice)
            {
                if (!Market.ValidId(id) || approved?.Current == null || choice < PayChoice.Wages || choice > PayChoice.Refuse)
                    return PassageStatus.Invalid;
                if (approved.WorldId != player.Id || approved.ShipId != ship.Id) return PassageStatus.Conflict;
                if (!Bound || busy) return PassageStatus.Unavailable;
                using var locks = new PayrollLocks(GameState.CrewAgents);
                return Submit(id, approved, choice);
            }

            /// <summary>只查同一世界和同一船的已提交支付。查历史不依赖船长仍在现场。</summary>
            public PayrollReceipt FindPayment(string id)
            {
                if (!Market.ValidId(id) || busy || thread != Environment.CurrentManagedThreadId ||
                    !ReferenceEquals(player, GameState.CurrentPlayer) || !ReferenceEquals(ship, GameState.CurrentShip) ||
                    PathStatus() != SaveStatus.Ready) return null;
                try
                {
                    using var db = new SqliteDb(ResolveDbPath(), readOnly: true);
                    var data = InspectCurrent(db);
                    RequiresReload |= data.Revision != GameState.Revision;
                    return data.Player.Id == player.Id && data.Ship.Id == ship.Id ? data.Trail?.FindPayment(id) : null;
                }
                catch (Exception e) when (e is PassageRefused || IsReadError(e)) { return null; }
            }
        }
    }
}
