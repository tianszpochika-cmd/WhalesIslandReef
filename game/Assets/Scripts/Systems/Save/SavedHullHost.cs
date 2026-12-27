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
        /// <summary>每个航行现场只绑定一次。无损船不会产生附加记录。</summary>
        public static SavedHullHost OpenHullHost(FishingBoat boat,WeatherClock clock,Func<VoyageSnapshot> capture)
            => new SavedHullHost(boat,clock,capture);

        private static void PrepareDamage(Snapshot state,Snapshot old)
        {
            var live=state.Ship.HullHost;
            var prior=old.Ship.Damage;
            var stored=state.Ship.Damage;
            if ((prior==null)!=(stored==null) || stored!=null &&
                (stored.Count!=prior.Count || stored.LastId!=prior.LastId ||
                 state.Ship.State["tilt"]!=old.Ship.State["tilt"] ||
                 state.Ship.State["flooding"]!=old.Ship.State["flooding"]))
                throw new InvalidOperationException("活动船况与存档不符");
            if (live==null && prior==null && state.Casualty==null) return;
            var frame=state.Voyage;
            if (live==null)
            {
                if (state.Casualty!=null || state.LoadPlan!=null || state.Exchange!=null ||
                    !MarketStore.SameVoyage(frame,old.Voyage))
                    throw new InvalidOperationException("需先恢复船损现场");
                state.DamagePlan=prior;
                return;
            }
            var current=live.Freeze(frame,state.Casualty);
            if (current==null)
            {
                if (prior!=null || old.Book.HullPostingCount!=0) throw new InvalidOperationException("缺少损管现场");
                return;
            }
            if (frame==null || state.Trail==null || current.Count!=old.Book.HullPostingCount ||
                current.LastId!=old.Book.LastHullId || old.Voyage!=null &&
                (old.Voyage.Tick>frame.Tick || old.Voyage.Seed!=frame.Seed))
                throw new InvalidOperationException("船损无法对齐当前账簿");
            if (state.Casualty==null && state.Combat==null && current.Unsafe(state.Ship.HullMax,state.Ship.Hull) &&
                (state.LoadPlan!=null || state.Exchange!=null || state.Refit!=null || frame.Skiff!=null))
                throw new InvalidOperationException("先完成船上抢险");
            if (current.Sunk && state.Casualty==null && (!MarketStore.SameVoyage(frame,old.Voyage) ||
                state.Approved!=null || state.Payroll!=null || state.ApprovedRoster!=null))
                throw new InvalidOperationException("等待拖救时不能改变世界");
            var next=state.Exchange==null ? current.Copy() : current.AfterExchange();
            next.Debris.RemoveAll(l=>!l.Active(frame.Tick));
            if (!next.Sunk) next.Refreshed(state.Ship.HullMax,state.LoadPlan?.Hull ?? state.Ship.Hull);
            state.DamagePlan=next;
        }

        private static bool DamageMatches(Snapshot check,Snapshot pending)
        {
            var expected=pending.DamagePlan;
            var seen=check.Ship.Damage;
            if (expected==null || seen==null) return expected==seen;
            string Stamp(HullCondition d) => (string)DamageStore.Encode(d,check.Ship.Id,check.Ship.Hull,check.Voyage)["check"];
            return Stamp(expected)==Stamp(seen);
        }

        /// <summary>受控操作。每次按物理步先计算船况，再统一提交需过账的变化。失败后须在同一步重试。</summary>
        public sealed class SavedHullHost
        {
            private readonly ShipState ship;
            private readonly PlayerState player;
            private readonly FishingBoat boat;
            private readonly WeatherClock clock;
            private readonly Func<VoyageSnapshot> capture;
            private readonly int thread;
            private long observed;
            private HullCondition state;
            private HullChange pending;
            private VoyageSnapshot frozen;
            private bool busy;
            public bool RequiresReload { get; private set; }
            internal bool Tracks(FishingBoat vessel,WeatherClock time)=>Bound && boat==vessel && clock==time;
            public bool NeedsRetry => pending!=null || ship.SeaHost?.Pending!=null || ship.PatrolHost?.Pending!=null;
            public bool Sunk => state?.Sunk==true;
            public bool Unsafe => state?.Unsafe(ship.HullMax,ship.Hull)==true || NeedsRetry;
            public bool Busy => state!=null && state.Job!=HullWork.None;
            public int FloodKg => state?.Flood ?? 0;
            public int Side => state?.Side ?? 0;
            public double Heel => boat.Roll+60.0*Side*FloodKg/Limit;
            public int Limit => checked((int)Math.Ceiling(design.Freeboard*design.WaterMassPerMetre)-(int)boat.CargoMass);
            private readonly HullDesign design;

            internal SavedHullHost(FishingBoat live,WeatherClock time,Func<VoyageSnapshot> read)
            {
                ship=GameState.CurrentShip ?? throw new InvalidOperationException("缺少实船");
                player=GameState.CurrentPlayer ?? throw new InvalidOperationException("缺少船长");
                boat=live ?? throw new ArgumentNullException(nameof(live));
                clock=time ?? throw new ArgumentNullException(nameof(time));
                capture=read ?? throw new ArgumentNullException(nameof(read));
                thread=Environment.CurrentManagedThreadId;
                design=HullDesign.Find(boat.ShipTypeId);
                if (ship.HullHost!=null || boat.IsTrial || player.ShipId!=ship.Id || ship.ShipTypeId!=boat.ShipTypeId ||
                    !SameTime || clock.Model!=ship.Climate || GetCargoMassKg(ship)!=boat.CargoMass ||
                    GameState.Voyage!=null && (GameState.Voyage.Tick!=clock.Tick || GameState.Voyage.Seed!=clock.Seed ||
                    GameState.Voyage.Boat.X!=boat.X || GameState.Voyage.Boat.Z!=boat.Z))
                    throw new InvalidOperationException("无法将损管绑定到该船");
                boat.ApplyRefit(ship.Installed);
                state=ship.Damage;
                observed=clock.Tick;
                state?.ApplyLoad(boat);
                ship.HullHost=this;
            }

            private bool SameTime => boat.LastTick==clock.Tick || boat.LastTick==-1 && clock.Tick==0;
            private bool Bound => Environment.CurrentManagedThreadId==thread && !RequiresReload &&
                ReferenceEquals(ship,GameState.CurrentShip) && ReferenceEquals(player,GameState.CurrentPlayer) &&
                ReferenceEquals(ship.HullHost,this) && ship.Id==player.ShipId && SameTime;

            internal VoyageSnapshot CurrentFrame()
            {
                if (!Bound || observed!=clock.Tick) throw new InvalidOperationException("船况与物理步不同步");
                var frame=capture();
                if (frame==null || frame.Tick!=observed || frame.Seed!=clock.Seed ||
                    !Bound || !MarketStore.SameVessel(frame.Boat,boat.ExportSnapshot()))
                    throw new InvalidOperationException("实时船体与交付快照不符");
                return frame;
            }

            internal HullCondition Freeze(VoyageSnapshot frame,HullChange candidate)
            {
                if (!Bound || !ReferenceEquals(pending,candidate) || observed!=clock.Tick ||
                    frame==null || frame.Tick!=clock.Tick || frame.Seed!=clock.Seed)
                    throw new InvalidOperationException("未处理完本步船损，禁止跨时钟写入");
                return candidate?.Condition ?? state;
            }

            internal void Published(HullCondition committed)
            {
                state=committed;
                committed.ApplyLoad(boat);
            }

            /// <summary>供水面显示使用的最近一批漂浮货物。无目标返回零，避免每帧创建整张损管报表。</summary>
            public int NearestDrift(out double east,out double north,out double distance)
            {
                east=north=0;
                distance=-1;
                if (!Bound || state==null) return 0;
                var lot=state.Nearest(boat.X,boat.Z,clock.Tick);
                if (lot==null) return 0;
                east=lot.X(clock.Tick);
                north=lot.Z(clock.Tick);
                distance=lot.Distance(boat.X,boat.Z,clock.Tick);
                int units=0;
                foreach (var pair in lot.Items) units+=pair.Value;
                return units;
            }

            private bool Aboard()
            {
                var pose=capture();
                return pose!=null && pose.Tick==clock.Tick && pose.Seed==clock.Seed &&
                    (pose.Mode=="helm" || pose.Mode=="deck") && pose.Skiff==null &&
                    MarketStore.SameVessel(pose.Boat,boat.ExportSnapshot());
            }

            public HullReadings Read() => Bound ? new HullReadings(boat,ship,state,clock.Tick,NeedsRetry,Aboard()) : null;

            public HullNotice Step()
            {
                if (!Bound || busy || NeedsRetry || Sunk || observed+1!=clock.Tick) return HullNotice.Refused;
                observed=clock.Tick;
                var change=state!=null || HullRules.MayStrike(boat,null) && ship.Hull>0 &&
                    GameState.Revision.EndsWith(PassageTrail.Marker,StringComparison.Ordinal)
                    ? HullRules.Step(state,boat,ship.Hull,ship.Cargo) : null;
                bool patrol=ship.PatrolHost!=null && ship.PatrolHost.Step(change);
                bool battle=!patrol && ship.PatrolHost?.Active!=true &&
                    ship.SeaHost!=null && ship.SeaHost.Step(state,ref change);
                if (change?.Record==true) return Submit(change);
                if (change!=null)
                {
                    state=change.Condition;
                    state.ApplyLoad(boat);
                }
                return battle || patrol ? Commit() : change?.Notice??HullNotice.None;
            }

            public HullNotice StartWork(HullWork work)
            {
                if (!Ready() || SkiffStore.Away(ship) || !Aboard() ||
                    ship.PatrolHost?.Active==true && work==HullWork.Salvage) return HullNotice.Refused;
                var action=HullRules.Order(state,boat,ship.Hull,ship.Cargo,work);
                return action==null ? HullNotice.Refused : Submit(action);
            }

            public HullNotice RequestTow()
            {
                if (!Ready() || !Sunk || SkiffStore.Away(ship)) return HullNotice.Refused;
                return Submit(HullRules.Tow(state));
            }

            private bool Ready() => Bound && !busy && !NeedsRetry && observed==clock.Tick;

            public HullNotice Retry() => Bound && !busy && NeedsRetry && observed==clock.Tick
                ? Commit() : HullNotice.Refused;

            private HullNotice Submit(HullChange change)
            {
                pending=change;
                frozen=null;
                if (change.Kind!=null)
                {
                    change.Id=NewId("hull");
                    change.Condition.Count++;
                    change.Condition.LastId=change.Id;
                    if (change.PriorToShot.HasValue)
                    {
                        change.ShotId=NewId("hit");
                        change.Condition.Count++;
                        change.Condition.LastId=change.ShotId;
                    }
                }
                return Commit();
            }

            private void Prepare(SqliteDb db,Snapshot old,Snapshot candidate)
            {
                var frame=CurrentFrame();
                if (old.Trail==null || frame.Skiff!=null || SkiffStore.Away(ship) ||
                    !MarketStore.SameVoyage(frozen,frame))
                    throw new InvalidOperationException("船损快照已失效");
                if (pending==null)
                {
                    candidate.Voyage=frame;
                    return;
                }
                if (old.Ship.Damage==null || pending.Kind=="wreck" || pending.Kind=="tow")
                    ProtectPassage(db,old,candidate);
                candidate.Voyage=frame;
                if (pending.Kind==null) return;
                var items=pending.Cargo ?? ship.Cargo;
                MarketStore.PostHull(db,old.Book,player,ship,old.Trail,frame,pending.Id,pending.Kind,
                    pending.PriorToShot??pending.Hull,items,pending.RecoveredFrom);
                var last=old.Book.HullPostings[old.Book.HullPostingCount-1];
                if (last.LostCargo.Count>0 && !pending.Condition.Debris.Exists(l=>l.Id==last.Id))
                    pending.Condition.Debris.Add(new DriftLot(last.Id,observed,checked((int)Math.Round(boat.X*1000)),
                        checked((int)Math.Round(boat.Z*1000)),last.LostCargo));
                if (pending.PriorToShot.HasValue)
                {
                    var first=new VesselLoading(boat,pending.PriorToShot.Value,items);
                    MarketStore.PostHull(db,old.Book,player,ship.ForPosting(first),old.Trail,ReplaceHold(frame,first),
                        pending.ShotId,"broadside",pending.Hull,items,null);
                }
                var plan=new VesselLoading(boat,pending.Hull,items);
                candidate.LoadPlan=plan;
                var next=plan.Snapshot;
                if (pending.Kind=="tow")
                {
                    // 拖救只对候选船员结算。提交回读和 COMMIT 均成功后才整体发布，不修改旧世界。
                    candidate.Crew=candidate.Crew.ConvertAll(original=>
                    {
                        var survivor=new CrewMember(original.Capture());
                        survivor.Stats.ApplyIncident(CrewIncident.Shipwreck);
                        survivor.Memory.RecordEvent("wreck_rescue","船沉后获救，带伤随船拖回登记港。",.95f);
                        return survivor;
                    });
                    var home=IslandChart.Find(old.Trail.Home);
                    var tug=FishingBoat.AtBerth(home,boat.ShipTypeId);
                    tug.ApplyRefit(ship.Installed);
                    tug.AssignHelm(boat.Helm);
                    if (tug.Step(clock.Current,new SeaSampler())!=VesselStepResult.Anchored)
                        throw new InvalidOperationException("拖救终点不可用");
                    next=tug.ExportSnapshot();
                    if (frame.Mode=="shore")
                    {
                        candidate.Voyage=new VoyageSnapshot(frame.Seed,frame.Tick,next,"shore",
                            home.LandingX,home.LandingY,home.LandingZ,0);
                        return;
                    }
                }
                candidate.Voyage=new VoyageSnapshot(frame.Seed,frame.Tick,next,frame.Mode,frame.X,frame.Y,frame.Z,frame.Yaw);
            }

            private HullNotice Commit()
            {
                busy=true;
                try
                {
                    frozen ??= CurrentFrame();
                    var candidate=new Snapshot { Player=player, Ship=ship, Crew=new List<CrewMember>(GameState.CrewAgents),
                        Casualty=pending,Combat=ship.SeaHost?.Pending,Inspection=ship.PatrolHost?.Pending };
                    var revision=Persist(candidate,GameState.Revision,false,(db,old)=>
                    {
                        Prepare(db,old,candidate);
                        SettleEncounter(db,old,candidate,boat);
                        SettlePatrol(db,old,candidate,boat);
                    });
                    var result=pending?.Notice??HullNotice.None;
                    pending=null;
                    frozen=null;
                    if (result!=HullNotice.Towed)
                    {
                        GameState.Revision=revision;
                        GameState.Voyage=candidate.Voyage;
                        player.Location=candidate.Voyage.ToLocation();
                    }
                    return result;
                }
                catch (TradeChangedException)
                {
                    RequiresReload=true;
                    return HullNotice.Reload;
                }
                catch (Exception ex) when (IsReadError(ex)) { return HullNotice.Retry; }
                finally
                {
                    // 保存失败时封住所有操纵入口，重试只接受待提交的原始现场。
                    boat.CommitPaused=NeedsRetry;
                    busy=false;
                }
            }
        }
    }
}
