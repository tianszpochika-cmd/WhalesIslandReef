using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Whalebone.Systems.Combat;
using Whalebone.Systems.Crew;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Events;
using Whalebone.Systems.Navigation;

namespace Whalebone.Systems.Save
{
    /// <summary>暴露给界面的命令状态。输入只确认意图，结算在下一次物理步。</summary>
    public enum SeaDecision { Ready, Waiting, Declined, Closed, Saved, Failed, Changed }

    internal sealed class SeaDraft
    {
        internal SeaRecord Next;
        internal BattleChange Change;
        internal string FireId,FinishId;
        internal int Loaded;
    }

    public static partial class SaveSystem
    {
        public static SavedSeaHost OpenSeaHost(FishingBoat vessel,WeatherClock clock,SavedWatchHost watches)
            => new SavedSeaHost(vessel,clock,watches);

        /// <summary>战局与船损共用一名协调者和同一份已确认航程。每物理步最多一项玩家意图。</summary>
        public sealed class SavedSeaHost
        {
            private readonly ShipState ship;
            private readonly PlayerState player;
            private readonly FishingBoat boat;
            private readonly WeatherClock clock;
            private readonly SavedWatchHost watch;
            private readonly SeaSampler water=new SeaSampler();
            private readonly int thread;
            private SeaRecord live;
            private BattleCommand queued;
            internal SeaDraft Pending { get; private set; }
            private RivalVoyage lastRival;
            public FishingBoat Opponent => (live?.Rival ?? lastRival)?.Boat;
            public bool Active=>live?.Active==true;
            public bool Waiting=>queued.Action!=BattleAction.None || Pending!=null;
            public bool RequiresReload { get; private set; }
            public Verdict LastVerdict { get; private set; }
            public long ChangeNumber { get; private set; }
            public int EnemyHull=>(live?.Rival ?? lastRival)?.Hull??0;
            public BattleOutcome Result=>live?.Result??BattleOutcome.None;
            public int PrizeUnits=>live?.PrizeUnits??0;
            public int GivenUnits=>live?.GivenUnits??0;
            public int Solid=>ship.Magazine.Solid;
            public int Chain=>ship.Magazine.Chain;
            public int Grape=>ship.Magazine.Grape;
            public bool Equipped=>ship.Magazine.Guns!=0;
            public bool UnknownLoad=>ship.Cannons!=ship.Magazine.Guns;
            public long ReducedUntil=>live?.SailUntil??0;
            public int PlayerFired { get; private set; }
            public int PlayerHit { get; private set; }
            public int EnemyFired { get; private set; }
            public int EnemyHit { get; private set; }
            // 两船在连续物理步开火时，各自的回执必须保留到表现帧读取。
            public long PlayerShotTick { get; private set; }=-1;
            public long EnemyShotTick { get; private set; }=-1;
            public int Ransom => SeaReceipt.Transfer(SeaTrade.Surrender,ship.ShipTypeId,ship.Installed,ship.Cargo)
                .Aggregate(ship.Cargo.Values.Sum(),(remaining,pair)=>remaining-pair.Value);
            public int PrizeRoom=>SeaReceipt.Transfer(SeaTrade.Prize,ship.ShipTypeId,ship.Installed,ship.Cargo)
                .Values.Sum()-ship.Cargo.Values.Sum();
            private bool Acceptable(int flood) =>
                flood < ship.HullHost.Limit-PrizeRoom*MarketRulesV1.Data["rum"].Kilograms;
            public bool SafePrize=>Acceptable(ship.HullHost.FloodKg);
            public bool CanChangePost=>Bound && !Waiting && !Active && ship.PatrolHost?.Active!=true && Equipped && !SkiffStore.Away(ship) &&
                !ship.HullHost.Unsafe && boat.IsAnchored && GameState.CrewAgents.Any(member=>member.CanMuster());
            public string Gunner => GameState.CrewAgents.FirstOrDefault(a=>a.Role=="gunner")?.DisplayName;
            public bool OnLane=>PennantEvent.InReach(boat);
            public bool ResolvedHere=>live!=null && live.Id==ship.SeaKey && !live.Active;
            public bool NearWatch=>!Active && !ResolvedHere && boat.X>=30 && boat.X<110 && Math.Abs(boat.Z)<35;
            private bool Bound=>thread==Environment.CurrentManagedThreadId && !RequiresReload &&
                ReferenceEquals(player,GameState.CurrentPlayer) && ReferenceEquals(ship,GameState.CurrentShip) &&
                ReferenceEquals(ship.SeaHost,this) && ship.Id==player.ShipId &&
                ship.WatchHost==watch && watch.MatchesCamp(boat,clock);

            internal SavedSeaHost(FishingBoat vessel,WeatherClock time,SavedWatchHost watches)
            {
                ship=GameState.CurrentShip ?? throw new InvalidOperationException("缺少登记船只");
                player=GameState.CurrentPlayer ?? throw new InvalidOperationException("缺少船长");
                boat=vessel;
                clock=time;
                watch=watches;
                thread=Environment.CurrentManagedThreadId;
                if (ship.HullHost==null || ship.SeaHost!=null || !watches.MatchesCamp(boat,clock) ||
                    ship.WatchHost!=watches || vessel.IsTrial || ship.ShipTypeId!=vessel.ShipTypeId)
                    throw new InvalidOperationException("战局与实船不同步");
                live=ship.Encounter;
                ship.SeaHost=this;
                boat.SetMagazine(ship.Magazine.Units,ReducedUntil);
            }

            public bool CanMove(double x,double z,double heading) => !Active ||
                RivalVoyage.Separate(x,z,heading,boat.ShipTypeId,live.Rival.Boat);

            private BattleFrame Frame(RivalVoyage opponent,int ready,int theirs,int hp,bool lost,HullWork job) =>
                SeaRecord.Frame(player.Id,boat.ExportSnapshot(),ship,GameState.CrewAgents,watch.Readings,clock.Current,
                    opponent,hp,lost,job,ready,theirs);

            public BattleView Read()
            {
                if (!Active || !Bound || Pending!=null || live.Battle.Tick!=clock.Tick) return null;
                return live.Battle.Read(Frame(live.Rival,live.Battle.PlayerLoaded,live.Battle.EnemyLoaded,ship.Hull,
                    false,ship.HullHost.Busy?ship.HullHost.Read().Job:HullWork.None));
            }

            public SeaDecision Request(BattleAction action,int position=0,Ammunition round=Ammunition.Empty)
            {
                if (!Bound || !Active || ship.HullHost.NeedsRetry || ship.HullHost.Sunk ||
                    action==BattleAction.None || live.Battle.Tick!=clock.Tick) return SeaDecision.Declined;
                if (Waiting) return SeaDecision.Waiting;
                queued=new BattleCommand(action,clock.Tick+1,live.Battle.LastSequence+1,position,round);
                return SeaDecision.Ready;
            }

            internal bool Step(HullCondition current,ref HullChange physical)
            {
                if (!Bound || Pending!=null) throw new InvalidOperationException("遭遇时钟未准备好");
                if (!Active)
                {
                    if (ship.SeaKey==null || (ship.Hull<=0 && current==null) || ResolvedHere || physical!=null || !OnLane || UnknownLoad ||
                        ship.LoadedCount!=0 || SkiffStore.Away(ship) || ship.HullHost.Unsafe ||
                        clock.Current.Visibility<30 || clock.Tick<ReducedUntil) return false;
                    var other=RivalVoyage.Meet(ship.SeaKey,boat,clock.Current,water);
                    if (other==null) return false;
                    var frame=Frame(other,0,0,ship.Hull,false,HullWork.None);
                    var first=BattleState.Start(ship.SeaKey,frame);
                    Pending=new SeaDraft{Next=new SeaRecord{Id=ship.SeaKey,Started=clock.Tick,Rival=other,Battle=first}};
                    return true;
                }
                var enemy=live.Rival;
                enemy.Move(boat,clock.Current,water,live.Battle);
                var condition=physical?.Condition??current;
                var facts=Frame(enemy,live.Battle.PlayerLoaded,live.Battle.EnemyLoaded,physical?.Hull??ship.Hull,
                    condition?.Sunk==true,condition?.Job??HullWork.None);
                // 本步进水会改变可承担的载重。危险时保留降旗窗口，不让收货把船压沉。
                bool deny=queued.Action==BattleAction.Accept && !Acceptable(condition?.Flood??0);
                var change=live.Battle.Advance(facts,deny?default:queued,IslandChart.MooredAt(boat)!=null);
                if (!change.Advanced) throw new InvalidOperationException("战局未推进 "+change.Status);
                if (queued.Action!=BattleAction.None)
                {
                    LastVerdict=deny?Verdict.NoRoom:change.Status;
                    ChangeNumber++;
                }
                queued=default;
                if (change.PlayerDamage>0)
                {
                    double rad=boat.Heading*Math.PI/180;
                    double across=(enemy.Boat.X-boat.X)*Math.Cos(rad)-(enemy.Boat.Z-boat.Z)*Math.Sin(rad);
                    physical=HullRules.Hit(current,physical,boat,ship.Hull,change.PlayerDamage,across<0?-1:1);
                }
                enemy.Resolve(change);
                bool ended=change.Outcome!=BattleOutcome.None;
                var next=new SeaRecord{Id=live.Id,Started=live.Started,Ended=ended?clock.Tick:0,
                    SailUntil=change.PlayerSailUntil,Rival=enemy,Battle=change.Next,Result=change.Outcome};
                if (!change.Record && physical?.Record!=true && !ended)
                {
                    live=next;
                    return false;
                }
                Pending=new SeaDraft{Next=next,Change=change,Loaded=change.PlayerLoaded,
                    FireId=NewId("volley"),FinishId=NewId("result")};
                return true;
            }

            internal SeaRecord Freeze(VoyageSnapshot frame,SeaDraft draft)
            {
                if (!Bound || !ReferenceEquals(draft,Pending))
                    throw new InvalidOperationException("战局正在结算");
                var current=draft?.Next??live;
                if (current?.Active==true && (frame==null || frame.Tick!=current.Battle.Tick ||
                    frame.Seed!=clock.Seed || frame.Skiff!=null || frame.Mode=="shore" ||
                    !MarketStore.SameVessel(frame.Boat,boat.ExportSnapshot()) && draft==null))
                    throw new InvalidOperationException("交锋现场缺失或已过期");
                return current;
            }

            internal void Published(SeaDraft changes)
            {
                if (changes==null) return;
                var change=changes.Change;
                live=changes.Next;
                if (change!=null)
                {
                    if (change.PlayerShot.Spent!=0)
                    {
                        PlayerShotTick=clock.Tick;
                        PlayerFired=change.PlayerShot.FiredMask;
                        PlayerHit=change.PlayerShot.HitMask;
                    }
                    if (change.EnemyShot.Spent!=0)
                    {
                        EnemyShotTick=clock.Tick;
                        EnemyFired=change.EnemyShot.FiredMask;
                        EnemyHit=change.EnemyShot.HitMask;
                    }
                    if (!live.Active) lastRival=live.Rival;
                }
                else lastRival=null;
                ship.LoadedCount=changes.Loaded;
                boat.SetMagazine(ship.Magazine.Units,live.SailUntil);
                Pending=null;
            }

            public SeaDecision ChangePost()
            {
                if (!CanChangePost) return SeaDecision.Declined;
                var members=GameState.CrewAgents;
                var member=members.FirstOrDefault(m=>m.Role=="gunner" && m.CanMuster()) ??
                    members.FirstOrDefault(m=>m.CanMuster());
                if (member==null) return SeaDecision.Declined;
                var snapshot=new Snapshot{Player=player,Ship=ship,Crew=new List<CrewMember>(members)};
                try
                {
                    var actor=new CrewMember(member.Capture());
                    actor.Muster();
                    snapshot.Crew[snapshot.Crew.IndexOf(member)]=actor;
                    snapshot.Muster=member;
                    snapshot.Voyage=ship.HullHost.CurrentFrame();
                    GameState.Revision=Persist(snapshot,GameState.Revision,false);
                    GameState.Voyage=snapshot.Voyage;
                    player.Location=snapshot.Voyage.ToLocation();
                    return SeaDecision.Saved;
                }
                catch(Exception ex) when(IsReadError(ex))
                {
                    RequiresReload=ChangedOnDisk();
                    return RequiresReload?SeaDecision.Changed:SeaDecision.Failed;
                }
            }
        }
    }
}
