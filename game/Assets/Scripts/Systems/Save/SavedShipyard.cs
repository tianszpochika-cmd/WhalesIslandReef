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
    public enum DeliveryResult { Applied, ReviewAgain, Expired, CannotPay, Unavailable, SaveFailed }

    /// <summary>只读交船复核页。有效性取决于产生它的柜台、当前世界、船籍、时限和可交付状态。</summary>
    public sealed class DeliveryOffer
    {
        public YardStatus Status { get; }
        public ShipyardEstimate Price { get; }
        public long Expires { get; }
        public static long DayAt(long tick) => MarketRulesV1.DayAt(tick);
        public int CargoKg { get; }
        public int Hands { get; }
        public int Water { get; }
        public int Food { get; }
        public int MoneyBefore { get; }
        public bool Current => Revision==GameState.Revision;
        public bool CanPay => Status == YardStatus.Ready && Price?.Affordable == true;
        internal readonly long Issued, Day;
        internal readonly string Confirmation, Revision;

        internal DeliveryOffer(YardStatus status, ShipyardEstimate price, string revision, TradeContext context,
            int mass, ShipState ship)
        {
            Status=status;
            Price=price;
            Confirmation=Guid.NewGuid().ToString("N");
            Revision=revision;
            Day=context.Day;
            Issued=context.Tick;
            Expires=Expiry(Issued,Day);
            CargoKg=mass;
            Hands=ship.CrewIds.Count;
            MoneyBefore=context.Money;
            Water=ship.Supplies.TryGetValue("water",out var water) ? water : 0;
            Food=ship.Supplies.TryGetValue("food",out var food) ? food : 0;
        }

        internal static long Expiry(long issued,long day)
        {
            // 复用历史市场日定义。只有报价恰好跨日时才搜索首个无效步，避免界面倒计时虚长。
            long last=checked(issued+TradeQuote.LifetimeTicks);
            if (DayAt(last-1)!=day)
            {
                long first=issued;
                while (last-first>1)
                {
                    long middle=first+(last-first)/2;
                    if (DayAt(middle)==day) first=middle;
                    else last=middle;
                }
            }
            return last;
        }

        internal bool SameTerms(DeliveryOffer other) => other!=null && CanPay && other.CanPay &&
            other.Issued>=Issued && other.Issued<Expires && Revision==other.Revision && Day==other.Day &&
            CargoKg==other.CargoKg && Hands==other.Hands && Food==other.Food && Water==other.Water &&
            MoneyBefore==other.MoneyBefore && Price.Charge==other.Price.Charge &&
            Price.Allowance==other.Price.Allowance && Price.ProjectedBalance==other.Price.ProjectedBalance;
    }

    public static partial class SaveSystem
    {
        private static string DeliveredName(ShipState ship, YardReceipt yard) =>
            yard!=null && ship.Name==ShipTypeSeed.Find(yard.FromType).Name ? ShipTypeSeed.Find(yard.ToType).Name : ship.Name;

        // 保留船籍和既有船员，核对读回后的完整人物、岗位、物品与凭证，再提交 SQLite。
        private static void CheckDelivery(Snapshot next, Snapshot read)
        {
            var old=next.Ship;
            var ship=read.Ship;
            var record=next.Exchange;
            var type=ShipTypeSeed.Find(record.ToType);
            if (type==null || !record.Same(read.Book.Yard) || ship.Name!=DeliveredName(old,record) ||
                ship.CrewCapacity!=type.CrewMax || ship.HullMax!=type.HullMax || ship.Hull!=type.HullMax ||
                ship.Cannons!=old.Cannons || ship.LoadedCount!=old.LoadedCount ||
                ship.ShipTypeId!=record.ToType || read.Player.Money!=record.MoneyAfter ||
                !ship.CrewIds.SequenceEqual(old.CrewIds) || !EventStore.SameActors(next.Crew,read.Crew) ||
                !SupplyState.SameStores(AfterWork(old,record,null),ship.Upgrades) || ship.Installed!=TrialRefit.None ||
                !PassageTrail.Landed(read.Voyage,record.PortId) || read.Voyage.Boat.ShipTypeId!=record.ToType)
                throw new InvalidDataException("交船复核失败");
        }

        public sealed partial class SavedTradeHost
        {
            private DeliveryOffer pendingDelivery;

            private DeliveryOffer EvaluateDelivery(Snapshot saved, VoyageSnapshot frame)
            {
                var context=Context(saved.Book,frame,null);
                if (!AtWorkshop(saved,context,frame) || !context.Hold.TryGetUsage(out _,out int kg)) return null;
                var status=MarketStore.PreviewYard(saved.Book,player,ship,saved.Trail,frame,out var price);
                return new DeliveryOffer(status,price,saved.Revision,context,kg,ship);
            }

            /// <summary>在场景授权的原柜台重新询价。每次询价都会撤销前一份确认。</summary>
            public DeliveryOffer ReviewSloop()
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
                    var offer=EvaluateDelivery(saved,Capture(saved));
                    if (offer?.CanPay==true) pendingDelivery=offer;
                    return offer;
                }
                catch (Exception ex) when (IsReadError(ex) || ex is TradeChangedException) { return null; }
                finally { committing=false; }
            }

            public void CancelDelivery()
            {
                if (!committing && Environment.CurrentManagedThreadId==thread) pendingDelivery=null;
            }

            /// <summary>只接受本次柜台签发且未取消的复核。提交后旧宿主失效，场景须按已验证的新世界重建。</summary>
            public DeliveryResult AcceptSloop(DeliveryOffer offer)
            {
                if (!Bound || committing || RequiresReload) return DeliveryResult.Unavailable;
                if (offer==null || !ReferenceEquals(offer,pendingDelivery))
                    return offer!=null && !offer.CanPay ? DeliveryResult.CannotPay : DeliveryResult.ReviewAgain;
                pendingDelivery=null;
                if (offer.Revision!=GameState.Revision) return DeliveryResult.ReviewAgain;
                if (vessel.LastTick>=offer.Expires) return DeliveryResult.Expired;
                committing=true;
                try
                {
                    var candidate=new Snapshot { Player=player, Ship=ship, Crew=new List<CrewMember>(GameState.CrewAgents) };
                    Persist(candidate,offer.Revision,false,(db,old)=>
                    {
                        var site=Capture(old);
                        if (!offer.SameTerms(EvaluateDelivery(old,site))) throw new TradeChangedException();
                        MarketStore.RequireSameAssets(old.Player,old.Ship,player,ship);
                        var receipt=MarketStore.PrepareYard(old.Book,player,ship,old.Trail,site,offer.Confirmation);
                        if (!old.Trail.YardWindow(receipt) || receipt.Due!=offer.Price.Due ||
                            receipt.MoneyAfter!=offer.Price.ProjectedBalance) throw new TradeChangedException();

                        var vesselAfter=FishingBoat.AtBerth(IslandChart.Town,receipt.ToType,offer.CargoKg);
                        var weather=new WeatherClock(site.Seed,site.Tick,ship.Climate).Current;
                        if (vesselAfter.Step(weather,new SeaSampler())!=VesselStepResult.Anchored ||
                            IslandChart.MooredAt(vesselAfter)!=IslandChart.Town) throw new TradeChangedException();
                        candidate.Voyage=site;
                        candidate.Delivered=WithBoat(site,vesselAfter.ExportSnapshot());
                        candidate.Exchange=receipt;
                        if (!old.PassageBackup) ProtectPassage(db,old,candidate);
                        MarketStore.WriteYard(db,player.Id,old.Book,receipt);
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
