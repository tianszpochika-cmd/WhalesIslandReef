using System;
using System.Collections.Generic;
using Whalebone.Systems.Crew;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Navigation;

namespace Whalebone.Systems.Save
{
    public enum HiringStatus { Ready, Signed, AlreadyAboard, Away, Full, Unpaid, ReviewAgain, SaveFailed }

    public static partial class SaveSystem
    {
        public static SavedHiringDesk OpenHiringDesk(FishingBoat boat, Func<VoyageSnapshot> capture)
            => new SavedHiringDesk(boat, capture);

        /// <summary>贸易镇的三份雇佣契约。仅在整备期签约，雇期跟随下一次实际出港。</summary>
        public sealed class SavedHiringDesk
        {
            private readonly PlayerState player;
            private readonly ShipState ship;
            private readonly FishingBoat boat;
            private readonly Func<VoyageSnapshot> capture;
            private readonly int thread = Environment.CurrentManagedThreadId;
            private readonly string[] candidates = new string[3];
            private bool busy;

            internal SavedHiringDesk(FishingBoat boat, Func<VoyageSnapshot> capture)
            {
                this.boat = boat ?? throw new ArgumentNullException(nameof(boat));
                this.capture = capture ?? throw new ArgumentNullException(nameof(capture));
                player = GameState.CurrentPlayer ?? throw new InvalidOperationException("无船长");
                ship = GameState.CurrentShip ?? throw new InvalidOperationException("无船只");
                // 只生成稳定的世界内实例 ID。旧版已签约的实体保留原有 ID 和所有关联。
                using var digest = System.Security.Cryptography.SHA256.Create();
                for (int i=0;i<candidates.Length;i++)
                {
                    string slot=i.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    string legacy="crew_"+player.Id+"_"+slot;
                    if (ship.CrewIds.Contains(legacy)) { candidates[i]=legacy; continue; }
                    byte[] data=System.Text.Encoding.UTF8.GetBytes("harbor-hire-v1/"+player.Id+"/"+slot);
                    candidates[i]="crew_"+BitConverter.ToString(digest.ComputeHash(data),0,16)
                        .Replace("-","").ToLowerInvariant();
                }
            }

            public int Count => candidates.Length;

            /// <summary>看样时返回副本。签约只接受选项号，禁止从界面带入技能或角色状态。</summary>
            public CrewMember Offer(int index)
            {
                if (index<0 || index>=Count) throw new ArgumentOutOfRangeException(nameof(index));
                string id = candidates[index];
                return index switch
                {
                    0 => CrewRecruitment.Candidate(id, "Mateo", "deckhand", "spa", 167511),
                    1 => CrewRecruitment.Candidate(id, "Luc", "lookout", "fra", 167516),
                    2 => CrewRecruitment.Candidate(id, "Ivo", "deckhand", "por", 167523),
                    _ => throw new ArgumentOutOfRangeException(nameof(index))
                };
            }

            public HiringStatus Check(int index, PassageReport approval)
            {
                if (busy || thread != Environment.CurrentManagedThreadId || index < 0 || index >= Count ||
                    !ReferenceEquals(GameState.CurrentPlayer, player) || !ReferenceEquals(GameState.CurrentShip, ship) ||
                    approval == null || approval.WorldId != player.Id || approval.ShipId != ship.Id ||
                    approval.SaveRevision != GameState.Revision) return HiringStatus.ReviewAgain;
                if (ship.CrewIds.Contains(Offer(index).Id)) return HiringStatus.AlreadyAboard;
                if (ship.CrewIds.Count >= ship.CrewCapacity) return HiringStatus.Full;
                if (approval.Current?.DepartureTick != null) return HiringStatus.Unpaid;
                return AtDesk(capture()) ? HiringStatus.Ready : HiringStatus.Away;
            }

            private bool AtDesk(VoyageSnapshot frame) => !SkiffStore.Away(ship) &&
                PassageTrail.Landed(frame, IslandChart.Town.Id) &&
                MarketStore.SameVessel(frame.Boat, boat.ExportSnapshot()) &&
                IslandChart.MooredAt(boat) == IslandChart.Town && boat.Helm == HelmSource.None;

            public HiringStatus Sign(int index, PassageReport approval)
            {
                var status = Check(index, approval);
                if (status != HiringStatus.Ready) return status;
                busy = true;
                try
                {
                    var member = Offer(index);
                    var draft = ship.WithRecruit(member.Id);
                    var state = new Snapshot
                    {
                        Ship = draft, Player = player, Crew = new List<CrewMember>(GameState.CrewAgents) { member },
                        ApprovedRoster = draft.CrewIds.ToArray()
                    };
                    string revision = Persist(state, approval.SaveRevision, false, (db, old) =>
                    {
                        var frame = capture();
                        if (PathStatus() != SaveStatus.Ready || old.Trail?.Departed == true ||
                            old.Ship.Id != ship.Id || old.Ship.CrewCapacity != ship.CrewCapacity ||
                            old.Ship.CrewIds.Count != ship.CrewIds.Count || !AtDesk(frame) ||
                            !new HashSet<string>(old.Ship.CrewIds, StringComparer.Ordinal).SetEquals(ship.CrewIds) ||
                            old.Voyage != null && (frame.Seed != old.Voyage.Seed || frame.Tick < old.Voyage.Tick) ||
                            !ReferenceEquals(GameState.CurrentPlayer, player) || !ReferenceEquals(GameState.CurrentShip, ship))
                            throw new TradeChangedException();
                        state.Voyage = frame;
                        if (state.Trail == null)
                        {
                            var registered = draft.CrewIds.ToArray();
                            Array.Sort(registered, StringComparer.Ordinal);
                            StartPassage(db, old, state, registered, PassageTrail.Ordered(db, old.Book));
                        }
                    });
                    ship.Provisions = draft.Provisions;
                    ship.Supplies = draft.Supplies;
                    ship.CrewIds.Add(member.Id);
                    GameState.PublishCrew(new[] { member });
                    GameState.Revision = revision;
                    GameState.Voyage = state.Voyage;
                    player.Location = state.Voyage.ToLocation();
                    return HiringStatus.Signed;
                }
                catch (TradeChangedException) { return HiringStatus.ReviewAgain; }
                catch (Exception e) when (IsReadError(e)) { return HiringStatus.SaveFailed; }
                finally { busy = false; }
            }
        }
    }
}
