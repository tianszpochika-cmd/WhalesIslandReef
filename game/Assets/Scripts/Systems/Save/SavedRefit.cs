using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Whalebone.Systems.Crew;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Survival;

namespace Whalebone.Systems.Save
{
    /// <summary>柜台复核用的不可变读数。报价、可用格数和实船作业能力均由所属系统计算。</summary>
    public sealed class RefitOffer
    {
        public TrialRefit Before { get; }
        public TrialRefit After { get; }
        public YardStatus Status { get; }
        public string Type { get; }
        public int Hull { get; }
        public int Maximum { get; }
        public int UsedSlots { get; }
        public int CargoKg { get; }
        public int Money { get; }
        public int Charge { get; }
        public int Remaining => Money-Charge;
        public int SlotsBefore => RefitRules.Slots(Type,Before);
        public int SlotsAfter => RefitRules.Slots(Type,After);
        public int PumpBefore => RefitRules.Pump(Type,Before);
        public int PumpAfter => RefitRules.Pump(Type,After);
        public double SailBefore => RefitRules.SailArea(Type,Before);
        public double SailAfter => RefitRules.SailArea(Type,After);
        public int Kilograms => (int)HullDesign.Find(Type).CargoLimitKg;
        public long Expires { get; }
        public bool Current => Revision==GameState.Revision;
        public bool Available => Status==YardStatus.Ready && Remaining>=0;
        internal readonly string Revision,Id;
        internal readonly long Issued,Day;

        internal RefitOffer(YardStatus status,TrialRefit before,TrialRefit after,TradeContext context,
            ShipState ship,int usedSlots,int cargoKg,string revision)
        {
            Status=status;
            Id=Guid.NewGuid().ToString("N");
            Type=ship.ShipTypeId;
            Before=before;
            After=after;
            Hull=ship.Hull;
            Maximum=ship.HullMax;
            UsedSlots=usedSlots;
            CargoKg=cargoKg;
            Money=context.Money;
            Charge=after==TrialRefit.None ? 0 : ShipyardEstimate.Refit(Money,HullDesign.Find(Type).ListPrice).Due;
            Issued=context.Tick;
            Day=context.Day;
            Expires=DeliveryOffer.Expiry(Issued,Day);
            Revision=revision;
        }

        internal bool Matches(RefitOffer next) => Available && next?.Available==true &&
            next.Issued>=Issued && next.Issued<Expires && next.Day==Day && next.Revision==Revision &&
            next.Before==Before && next.After==After && next.Hull==Hull && next.Maximum==Maximum &&
            next.Type==Type && next.UsedSlots==UsedSlots && next.CargoKg==CargoKg &&
            next.Charge==Charge && next.Money==Money;
    }

    public static partial class SaveSystem
    {
        private static Dictionary<string,int> AfterWork(ShipState ship,YardReceipt exchange,RefitReceipt order)
        {
            if (order!=null) return RefitRules.With(ship.ShipTypeId,ship.Upgrades,order.After);
            if (exchange!=null && ship.Installed!=TrialRefit.None)
                return RefitRules.With(ship.ShipTypeId,ship.Upgrades,TrialRefit.None);
            return ship.Upgrades;
        }

        // 只替换已确认的改装。重挂场景前核验原船、实际清单和船员身份。
        private static void CheckRefit(Snapshot draft, Snapshot saved)
        {
            var receipt=draft.Refit;
            var before=draft.Ship;
            var after=saved.Ship;
            if (receipt.Owner!=saved.Player.Id || receipt.ShipId!=after.Id || receipt.ShipTypeId!=after.ShipTypeId ||
                after.ShipTypeId!=before.ShipTypeId || after.Name!=before.Name || after.Hull!=before.Hull ||
                after.Cannons!=before.Cannons || after.LoadedCount!=before.LoadedCount ||
                receipt.MoneyAfter!=saved.Player.Money || receipt.MoneyBefore!=draft.Player.Money ||
                !after.CrewIds.SequenceEqual(before.CrewIds) || !EventStore.SameActors(draft.Crew,saved.Crew) ||
                !SupplyState.SameStores(AfterWork(before,null,receipt),after.Upgrades) ||
                after.Installed!=receipt.After || saved.Book.Refits.Count==0 ||
                saved.Book.Refits[saved.Book.Refits.Count-1].Id!=receipt.Id ||
                !PassageTrail.Landed(saved.Voyage,Goods.Town))
                throw new InvalidDataException("船坞改装回读失败");
        }

        public sealed partial class SavedTradeHost
        {
            private RefitOffer pendingRefit;

            private bool AtWorkshop(Snapshot saved,TradeContext context,VoyageSnapshot frame)
                => context.Reachable && context.Port?.Id==Goods.Town && vessel.Helm==HelmSource.None &&
                   PassageTrail.Landed(frame,Goods.Town) && !vessel.IsTrial &&
                   saved.Trail!=null && saved.Trail.Home==Goods.Town &&
                   ship.CrewIds.SequenceEqual(saved.Ship.CrewIds) &&
                   SupplyState.SameStores(saved.Ship.Supplies,ship.Supplies) &&
                   SupplyState.SameStores(saved.Ship.Upgrades,ship.Upgrades) &&
                   ship.Cannons==saved.Ship.Cannons && ship.LoadedCount==saved.Ship.LoadedCount &&
                   ship.State.TryGetValue("flooding",out var flood) && flood==0 &&
                   ship.HullHost?.Unsafe!=true && vessel.Fitted==ship.Installed &&
                   ship.Installed==saved.Book.Fitted && saved.Ship.Installed==saved.Book.Fitted;

            private RefitOffer EvaluateRefit(Snapshot saved,VoyageSnapshot frame,TrialRefit target)
            {
                var context=Context(saved.Book,frame,null);
                if (!AtWorkshop(saved,context,frame) || !context.Hold.TryGetUsage(out var used,out var kg))
                    return null;
                var design=HullDesign.Find(ship.ShipTypeId);
                if (!HullSurvey.Allows(design,target)) return null;
                var weather=new WeatherClock(frame.Seed,frame.Tick,ship.Climate).Current;
                var request=new YardVisit(Goods.Town,true,saved.Trail.Departed,used,ship.CrewIds.Count,
                    ship.Cannons,2*IslandChart.Town.PierHalfWidth,5,2.5+weather.Tide);
                var current=new HullSurvey(design,ship.Hull,kg,refit:ship.Installed);
                var status=RefitRules.Plan(request,current,target,out _);
                return new RefitOffer(status,ship.Installed,target,context,ship,used,kg,saved.Revision);
            }

            /// <summary>列表试算不获付款权限。进入复核时重新签发一次性确认，并使旧换船或改装授权失效。</summary>
            public RefitOffer ReviewRefit(TrialRefit target,bool confirm)
            {
                if (!Bound || committing || RequiresReload) return null;
                pendingDelivery=null;
                pendingRefit=null;
                outfit=null;
                committing=true;
                try
                {
                    using var db=new SqliteDb(ResolveDbPath(),readOnly:true);
                    db.Execute("BEGIN");
                    var saved=ReadSnapshot(db);
                    if (saved==null || Describe(db,saved).Status!=SaveStatus.Ready) return null;
                    RequiresReload |= saved.Revision!=GameState.Revision;
                    if (RequiresReload) return null;
                    var offer=EvaluateRefit(saved,Capture(saved),target);
                    if (confirm && offer?.Available==true) pendingRefit=offer;
                    return offer;
                }
                catch (Exception ex) when (IsReadError(ex) || ex is TradeChangedException) { return null; }
                finally { committing=false; }
            }

            public void CancelRefit()
            {
                if (!committing && Environment.CurrentManagedThreadId==thread) pendingRefit=null;
            }

            private DeliveryResult YardConflict()
            {
                // 离柜、天气切换允许再次核对。其他窗口已提交时必须重新载入存档。
                if (Bound && ChangedOnDisk()) RequiresReload=true;
                return DeliveryResult.ReviewAgain;
            }

            public DeliveryResult AcceptRefit(RefitOffer offer)
            {
                if (!Bound || committing || RequiresReload) return DeliveryResult.Unavailable;
                if (offer==null || !ReferenceEquals(offer,pendingRefit))
                    return offer!=null && !offer.Available ? DeliveryResult.CannotPay : DeliveryResult.ReviewAgain;
                pendingRefit=null;
                if (offer.Revision!=GameState.Revision) return DeliveryResult.ReviewAgain;
                if (vessel.LastTick>=offer.Expires) return DeliveryResult.Expired;
                committing=true;
                try
                {
                    var draft=new Snapshot { Player=player, Ship=ship, Crew=new List<CrewMember>(GameState.CrewAgents) };
                    Persist(draft,offer.Revision,false,(db,old)=>
                    {
                        var site=Capture(old);
                        if (!offer.Matches(EvaluateRefit(old,site,offer.After))) throw new TradeChangedException();
                        MarketStore.RequireSameAssets(old.Player,old.Ship,player,ship);
                        draft.Voyage=site;
                        if (!old.PassageBackup) ProtectPassage(db,old,draft);
                        var receipt=MarketStore.PostRefit(db,old.Book,player,ship,old.Trail,site,offer.Id,offer.After);
                        if (receipt.Charge!=offer.Charge || receipt.Before!=offer.Before ||
                            receipt.After!=offer.After || receipt.MoneyAfter!=offer.Remaining)
                            throw new TradeChangedException();
                        draft.Refit=receipt;
                    });
                    return DeliveryResult.Applied;
                }
                catch (TradeChangedException) { return YardConflict(); }
                catch (Exception ex) when (IsReadError(ex)) { return DeliveryResult.SaveFailed; }
                finally { committing=false; }
            }
        }
    }
}
