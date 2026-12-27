using System;
using System.Collections.Generic;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Events;
using Whalebone.Systems.Factions;
using Whalebone.Systems.Navigation;

namespace Whalebone.Systems.Save
{
    public enum PatrolResult { None, Hailed, Cleared, Paid, Held, Served, Passed, Recalled }
    public enum PatrolReply { None, Papers, Pay, Wait }

    /// <summary>船长可查阅的已提交巡查摘要。时间、数量与结论取自同一航次凭证。</summary>
    public sealed class PatrolEntry
    {
        public int Passage { get; }
        public int Pieces { get; }
        public int Fine { get; }
        public string Port { get; }
        public string Cargo { get; }
        public MaritimePower Power { get; }
        public long Contact { get; }
        public long Decision { get; }
        public long End { get; }
        public PatrolResult Outcome { get; }
        internal PatrolEntry(PatrolCase item)
        {
            Passage=item.Leg;
            Port=item.Port;
            Power=item.Flag;
            Pieces=item.Units;
            Fine=item.Amount;
            Cargo=item.Port==Goods.Town?"tobacco":"dye";
            Contact=item.Start;
            Decision=item.Decision;
            End=item.Ended;
            Outcome=item.Result;
        }
    }

    internal sealed class PatrolCase
    {
        internal int Leg,Units,Amount;
        internal long Start,Decision,Ended;
        internal string Port,VesselType,Receipt="";
        internal MaritimePower Flag;
        internal PatrolResult Result;
        internal long East,North,ShipX,ShipZ,OtherX,OtherZ;
        internal bool Open=>Result==PatrolResult.Hailed || Result==PatrolResult.Held;
        internal PatrolCase Copy()=>(PatrolCase)MemberwiseClone();
        internal void Witness(FishingBoat own,FishingBoat patrol)
        {
            ShipX=BitConverter.DoubleToInt64Bits(own.X);
            ShipZ=BitConverter.DoubleToInt64Bits(own.Z);
            OtherX=BitConverter.DoubleToInt64Bits(patrol.X);
            OtherZ=BitConverter.DoubleToInt64Bits(patrol.Z);
        }
    }

    internal sealed class PatrolJournal
    {
        internal readonly List<PatrolCase> Cases;
        internal readonly PatrolCutter Cutter;
        internal PatrolCase Last=>Cases[Cases.Count-1];
        internal PatrolJournal(List<PatrolCase> history,PatrolCutter cutter)
        {
            Cases=history;
            Cutter=cutter;
        }
        internal bool Has(int number,string port)=>Cases.Exists(c=>c.Leg==number&&c.Port==port);
        internal PatrolJournal Replace(PatrolCase tail)
        {
            var updated=new List<PatrolCase>(Cases);
            updated[updated.Count-1]=tail;
            return new PatrolJournal(updated,tail.Open?Cutter:null);
        }
    }

    public static partial class SaveSystem
    {
        public static PatrolHost OpenPatrolHost(FishingBoat vessel,WeatherClock time)=>
            new PatrolHost(vessel,time);

        /// <summary>由船况宿主按步推进巡查和待保存的决定。按钮只提交意图。</summary>
        public sealed class PatrolHost
        {
            private readonly PlayerState player;
            private readonly ShipState ship;
            private readonly FishingBoat boat;
            private readonly WeatherClock clock;
            private readonly SeaSampler water=new SeaSampler();
            private readonly int thread=Environment.CurrentManagedThreadId;
            private PatrolJournal live;
            private PatrolReply requested;
            private FishingBoat retired;
            internal PatrolJournal Pending { get; private set; }
            private bool Bound=>thread==Environment.CurrentManagedThreadId &&
                ReferenceEquals(player,GameState.CurrentPlayer) && ReferenceEquals(ship,GameState.CurrentShip) &&
                ReferenceEquals(ship.PatrolHost,this) && player.ShipId==ship.Id &&
                clock.Model==ship.Climate && ship.HullHost.Tracks(boat,clock);
            public bool Active=>live?.Last.Open==true;
            public bool Waiting=>requested!=PatrolReply.None || Pending!=null;
            public bool Held=>Result==PatrolResult.Held;
            public FishingBoat Vessel=>live?.Cutter?.Vessel??retired;
            public string Port=>live?.Last.Port;
            public PatrolResult Result=>live?.Last.Result??PatrolResult.None;
            public MaritimePower Flag=>live?.Last.Flag??MaritimePower.Anchor;
            public long ReleaseAt=>Held?live.Last.Decision+1500:0;
            public string Restricted=>Port==Goods.Town?"tobacco":"dye";
            public int Pieces=>Active && !Held ? Count : live?.Last.Units??0;
            public int Fine=>Active && !Held ? 6*Count : live?.Last.Amount??0;
            public bool CanPay=>MayBoard && Count>0 && player.Money>=Fine;
            public bool MayBoard=>Bound && Active && !Held && !Waiting && boat.Helm==HelmSource.Player &&
                !ship.HullHost.Unsafe && !ship.HullHost.Busy && live.Cutter.CanInspect(boat,clock.Current);
            public double Range=>Vessel==null ? 0 : PatrolCutter.Distance(boat,Vessel);
            public bool Stopped=>boat.IsAnchored;
            public bool Delegated=>boat.Helm==HelmSource.Crew;
            public int Cases=>live?.Cases.Count??0;
            public int ClosedCount=>Cases-(Active?1:0);
            public PatrolEntry Entry(int index)=>Bound && index>=0 && index<ClosedCount ?
                new PatrolEntry(live.Cases[index]):null;
            private int Count=>ship.Cargo.TryGetValue(Restricted,out int n)?n:0;

            internal PatrolHost(FishingBoat vessel,WeatherClock time)
            {
                player=GameState.CurrentPlayer;
                ship=GameState.CurrentShip;
                boat=vessel;
                clock=time;
                if (player==null || ship==null || ship.HullHost==null || ship.PatrolHost!=null ||
                    boat==null || boat.IsTrial || boat.ShipTypeId!=ship.ShipTypeId || clock==null ||
                    !ship.HullHost.Tracks(boat,clock)) throw new InvalidOperationException("巡查未绑定同一艘船");
                live=ship.Patrol;
                ship.PatrolHost=this;
                boat.SetInspection(Active,Held);
            }

            public bool CanMove(double x,double z,double heading) => !Active ||
                RivalVoyage.Separate(x,z,heading,boat.ShipTypeId,Vessel);

            public bool Request(PatrolReply choice)
            {
                if (!MayBoard || (Count==0 ? choice!=PatrolReply.Papers :
                    choice!=PatrolReply.Wait && (choice!=PatrolReply.Pay || !CanPay))) return false;
                requested=choice;
                return true;
            }

            internal bool Step(HullChange physical)
            {
                if (!Bound || Pending!=null) throw new InvalidOperationException("巡船或时钟不同步");
                var reply=requested;
                requested=PatrolReply.None;
                bool unsafeNow=ship.HullHost.Unsafe || ship.HullHost.Busy || physical?.Record==true ||
                    physical?.Condition?.Sunk==true || ship.SeaHost?.Active==true || ship.SeaHost?.Waiting==true ||
                    SkiffStore.Away(ship);
                if (!Active)
                {
                    if (unsafeNow || ship.Hull<=0 || ship.PatrolLeg==0 || ship.SeaKey==null ||
                        boat.Helm==HelmSource.None) return false;
                    var dock=PatrolCutter.InRoads(boat);
                    if (dock==null || live?.Has(ship.PatrolLeg,dock.Id)==true) return false;
                    var duty=player.Office.Policy(dock.Id,clock.Tick);
                    if (!duty.Inspection || duty.Detained ||
                        !duty.Wanted && !ship.Cargo.ContainsKey(duty.Embargo) && !ship.Cargo.ContainsKey(duty.Supply)) return false;
                    if (player.Office.Entries==0 && player.Office.UsesReservedKey(player.Reputation)) return false;
                    var cutter=PatrolCutter.Hail(boat,clock.Current,water,dock.Id);
                    if (cutter==null) return false;
                    var cases=live==null?new List<PatrolCase>():new List<PatrolCase>(live.Cases);
                    cases.Add(new PatrolCase{Leg=ship.PatrolLeg,Start=clock.Tick,Port=dock.Id,Flag=duty.Authority,
                        VesselType=boat.ShipTypeId,Result=PatrolResult.Hailed,
                        East=BitConverter.DoubleToInt64Bits(boat.X),North=BitConverter.DoubleToInt64Bits(boat.Z)});
                    Pending=new PatrolJournal(cases,cutter);
                    return true;
                }

                var active=live.Last;
                if (Held)
                {
                    if (clock.Tick<ReleaseAt && !unsafeNow)
                    {
                        live.Cutter.Step(boat,clock.Current,water);
                        return false;
                    }
                    return Finish(unsafeNow?PatrolResult.Recalled:PatrolResult.Served);
                }
                var rule=player.Office.Policy(Port,clock.Tick);
                if (unsafeNow || !rule.Inspection || rule.Authority!=Flag || rule.Detained ||
                    IslandChart.MooredAt(boat)!=null || boat.Helm==HelmSource.None)
                    return Finish(PatrolResult.Recalled);
                if (PatrolCutter.Near(boat,IslandChart.Find(Port))>97 || Range>75)
                    return Finish(PatrolResult.Passed);
                live.Cutter.Step(boat,clock.Current,water);
                if (reply==PatrolReply.None || !MayBoard) return false;
                if (reply==PatrolReply.Papers && Count==0) return Finish(PatrolResult.Cleared);
                if (Count==0 || reply!=PatrolReply.Wait && (reply!=PatrolReply.Pay || !CanPay)) return false;
                var resolution=active.Copy();
                resolution.Units=Count;
                resolution.Decision=clock.Tick;
                resolution.Amount=reply==PatrolReply.Pay?Fine:0;
                resolution.Result=reply==PatrolReply.Pay?PatrolResult.Paid:PatrolResult.Held;
                resolution.Ended=resolution.Open?0:clock.Tick;
                resolution.Receipt=NewId("boarding");
                resolution.Witness(boat,Vessel);
                Pending=live.Replace(resolution);
                return true;
            }

            private bool Finish(PatrolResult result)
            {
                var end=live.Last.Copy();
                end.Ended=clock.Tick;
                end.Result=result;
                if (result==PatrolResult.Cleared)
                {
                    end.Decision=clock.Tick;
                    end.Witness(boat,Vessel);
                }
                Pending=live.Replace(end);
                return true;
            }

            internal PatrolJournal Freeze(VoyageSnapshot site,PatrolJournal draft)
            {
                if (!Bound || !ReferenceEquals(Pending,draft))
                    throw new InvalidOperationException("待结案的巡查不可跨步保存");
                var record=draft??live;
                if (record?.Last.Open==true && (site==null || site.Tick!=clock.Tick || site.Seed!=clock.Seed ||
                    record.Cutter.Vessel.LastTick!=clock.Tick || site.Skiff!=null || site.Mode!="helm" ||
                    draft==null && !MarketStore.SameVessel(site.Boat,boat.ExportSnapshot())))
                    throw new InvalidOperationException("巡查与现场不一致");
                return record;
            }

            internal void Published(PatrolJournal record)
            {
                if (Pending==null) return;
                retired=record.Last.Open?null:live?.Cutter?.Vessel;
                live=record;
                Pending=null;
                boat.SetInspection(Active,Held);
            }
        }
    }
}
