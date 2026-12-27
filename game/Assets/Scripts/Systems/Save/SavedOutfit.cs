using System;
using System.Collections.Generic;
using Whalebone.Systems.Crew;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Navigation;

namespace Whalebone.Systems.Save
{
    /// <summary>登记港工单。装设一对船炮或按实际缺额补齐游戏弹药；不售给已有未知弹种的旧船。</summary>
    public sealed class OutfitOffer
    {
        internal readonly string Id,Revision;
        internal readonly Locker Prior;
        internal readonly long Issued;
        public long Expires { get; }
        public int Funds { get; }
        public int Fee { get; }
        public bool Installed=>Prior.Guns>0;
        public bool Current=>Revision==GameState.Revision;
        public bool Available=>Fee>0 && Funds>=Fee;
        internal OutfitOffer(TradeContext at,Locker stock,string revision)
        {
            Id=Guid.NewGuid().ToString("N");
            Revision=revision;
            Issued=at.Tick;
            Expires=DeliveryOffer.Expiry(at.Tick,at.Day);
            Prior=stock;
            Funds=at.Money;
            Fee=Installed ? SeaReceipt.RestockFee(stock.Solid,stock.Chain,stock.Grape) : SeaReceipt.OutfitFee;
        }

        internal bool Same(OutfitOffer other)=>other?.Available==true && Available && Current &&
            other.Revision==Revision && Prior.Same(other.Prior) && other.Issued>=Issued &&
            other.Issued<Expires && Funds==other.Funds && other.Fee==Fee;
    }

    public static partial class SaveSystem
    {
        public sealed partial class SavedTradeHost
        {
            private OutfitOffer outfit;
            private OutfitOffer ReadOutfit(Snapshot data,VoyageSnapshot frame)
            {
                var at=Context(data.Book,frame,null);
                if (ship.ShipTypeId!=FishingBoat.SloopType || ship.LoadedCount!=0 ||
                    ship.Cannons!=data.Book.Guns || !ship.Magazine.Same(new Locker(data.Book)) ||
                    !AtWorkshop(data,at,frame) || data.Trail.Departed || ship.Hull*2<ship.HullMax ||
                    ship.SeaHost?.Active==true || ship.SeaHost?.Waiting==true) return null;
                return new OutfitOffer(at,ship.Magazine,data.Revision);
            }

            public OutfitOffer ReviewOutfit(bool authorize)
            {
                if (!Bound || committing || RequiresReload) return null;
                outfit=null;
                pendingDelivery=null;
                pendingRefit=null;
                committing=true;
                try
                {
                    using var db=new SqliteDb(ResolveDbPath(),readOnly:true);
                    db.Execute("BEGIN");
                    var saved=ReadSnapshot(db);
                    if (saved==null || Describe(db,saved).Status!=SaveStatus.Ready) return null;
                    RequiresReload=saved.Revision!=GameState.Revision;
                    if (RequiresReload) return null;
                    var offer=ReadOutfit(saved,Capture(saved));
                    if (authorize && offer?.Available==true) outfit=offer;
                    return offer;
                }
                catch (Exception ex) when (IsReadError(ex) || ex is TradeChangedException) { return null; }
                finally { committing=false; }
            }

            public void CancelOutfit()
            {
                if (!committing && Environment.CurrentManagedThreadId==thread) outfit=null;
            }

            public DeliveryResult AcceptOutfit(OutfitOffer order)
            {
                if (!Bound || RequiresReload || committing) return DeliveryResult.Unavailable;
                if (order==null || !ReferenceEquals(outfit,order)) return DeliveryResult.ReviewAgain;
                outfit=null;
                if (!order.Current) return DeliveryResult.ReviewAgain;
                if (vessel.LastTick>=order.Expires) return DeliveryResult.Expired;
                committing=true;
                try
                {
                    var next=new Snapshot { Player=player,Ship=ship,Crew=new List<CrewMember>(GameState.CrewAgents) };
                    Persist(next,order.Revision,false,(db,old)=>
                    {
                        var frame=Capture(old);
                        if (!order.Same(ReadOutfit(old,frame))) throw new TradeChangedException();
                        next.Voyage=frame;
                        ProtectPassage(db,old,next);
                        var receipt=MarketStore.PostSea(db,old.Book,player,ship,old.Trail,frame,order.Id,
                            order.Installed?SeaTrade.Restock:SeaTrade.Outfit,null,0,0,0,ship.Cargo);
                        if (receipt.Charge!=order.Fee || receipt.MoneyAfter!=order.Funds-order.Fee)
                            throw new TradeChangedException();
                        next.SeaOrder=receipt;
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
