using System;
using System.Collections.Generic;
using Whalebone.Systems.Economy;

namespace Whalebone.Systems.Navigation
{
    /// <summary>损管状态只由船舶系统推进。舱底水是质量，原船舶快照的 Roll 仍只表示波浪横摇。</summary>
    public enum HullWork { None, Pump, Patch, Salvage }

    /// <summary>已完成的现场变化。待写入时保留物理现场，禁止以其他保存动作绕过。</summary>
    public enum HullNotice { None, Struck, Breach, Sliding, Lost, Sunk, Working, Patched, Dry, Recovered, Towed, Interrupted, Refused, Retry, Reload }

    /// <summary>一份未取回的落水物。只保存出事点和原始过账标识，货物种类与数量由已核验的流水恢复。</summary>
    internal sealed class DriftLot
    {
        internal const long Lifetime = 180000;
        internal readonly string Id;
        internal readonly long Tick;
        internal readonly int EastMm, NorthMm;
        internal readonly Dictionary<string,int> Items;
        internal DriftLot(string id, long tick, int eastMm, int northMm, IEnumerable<KeyValuePair<string,int>> items)
        {
            Id=id;
            Tick=tick;
            EastMm=eastMm;
            NorthMm=northMm;
            Items=new Dictionary<string,int>(StringComparer.Ordinal);
            foreach (var pair in items) Items.Add(pair.Key,pair.Value);
        }

        internal bool Active(long time) => time>=Tick && time-Tick<Lifetime;

        // 在事故附近随潮汐摆动，采用出事后经过的步数，重开不会重新掷点或把漂浮物推离可达范围。
        internal double X(long time) => EastMm*.001+2.5*Math.Sin((time-Tick)*.0007);
        internal double Z(long time) => NorthMm*.001+1.5*Math.Sin((time-Tick)*.0011);
        internal double Distance(double x,double z,long time)
        {
            double dx=X(time)-x, dz=Z(time)-z;
            return Math.Sqrt(dx*dx+dz*dz);
        }
    }

    internal sealed class HullCondition
    {
        internal const int Steps=WeatherClock.TicksPerSecond;
        internal const int SafeSpeed=1500;
        internal const int PickupMetres=12;
        internal int Flood, Side, LastSpeed, Count;
        internal bool Patched, Sunk;
        internal long ImpactTick, NextLoss, Finish;
        internal string LastId, WorkTarget;
        internal HullWork Job;
        internal List<DriftLot> Debris = new List<DriftLot>();

        internal HullCondition Copy()
        {
            var draft=(HullCondition)MemberwiseClone();
            draft.Debris=new List<DriftLot>(Debris);
            return draft;
        }

        internal DriftLot Nearest(double x,double z,long time)
        {
            DriftLot best=null;
            double range=double.MaxValue;
            foreach (var lot in Debris)
            {
                if (!lot.Active(time)) continue;
                double distance=lot.Distance(x,z,time);
                if (distance>=range) continue;
                best=lot;
                range=distance;
            }
            return best;
        }

        internal HullSurvey Inspect(string type,int hull,int cargo,TrialRefit refit=TrialRefit.None) =>
            new HullSurvey(HullDesign.Find(type),hull,cargo,Flood,Side,refit);

        // 净入水为零不代表没有破口。封堵资格与航行安全按真实破口判定。
        internal bool HasBreach(int maximum,int hull) => !Sunk && !Patched && maximum>2*hull;
        internal int Inflow(int maximum,int hull,TrialRefit refit=TrialRefit.None) => HasBreach(maximum,hull)
            ? Math.Max(0,maximum-2*hull-HullSurvey.PumpCapacity(maximum,refit)) : 0;
        internal bool Unsafe(int maximum,int hull) => Sunk || Job!=HullWork.None || Flood>0 || HasBreach(maximum,hull);
        internal static int PumpRate(int limit) => (limit+19)/20;
        internal void StopWork()
        {
            Job=HullWork.None;
            Finish=0;
            WorkTarget=null;
        }

        internal void Refreshed(int maximum,int hull)
        {
            if (2*hull>=maximum)
            {
                Patched=false;
                if (Flood==0) Side=0;
            }
        }

        internal void ApplyLoad(FishingBoat boat) => boat.SetFloodLoad(Flood,Side);

        // 旧船的伤痕和临时修补不能转移到新船，更换船型后不再暴露原船的落水物。
        internal HullCondition AfterExchange() => new HullCondition { LastId=LastId, Count=Count };
    }

    // 一次候选变动，可在事务失败后以同一张过账编号重试。无出入舱或耐久变化时不写资产流水。
    internal sealed class HullChange
    {
        internal HullCondition Condition;
        internal HullNotice Notice;
        internal int Hull;
        internal Dictionary<string,int> Cargo;
        internal string Kind, Id, RecoveredFrom;
        internal int? PriorToShot;
        internal string ShotId;
        internal bool Record;
        internal HullChange(HullCondition current,int hull)
        {
            Condition=current?.Copy() ?? new HullCondition();
            Hull=hull;
        }
    }

    /// <summary>50 Hz 步序，碰撞冲量按撞前速度分档，进水按整秒结算。输入来自真实船只和现有库存。</summary>
    internal static class HullRules
    {
        internal static bool MayStrike(FishingBoat boat, HullCondition current)
            => boat.ImpactMillimetresPerSecond>=HullCondition.SafeSpeed &&
               (current==null || current.LastSpeed==0 || boat.LastTick-current.ImpactTick>=2*HullCondition.Steps);

        internal static int Points(int maximum,int speed)
        {
            if (speed<HullCondition.SafeSpeed) return 0;
            // 1.5 m/s 开始计损，约 2.1 m/s 时达到半耐久，3.1 m/s 则足以击穿完好船壳。
            return (int)Math.Min(maximum,((long)speed-1050)*maximum/2000);
        }

        internal static bool Fits(string type,int hull,IDictionary<string,int> cargo,DriftLot lot,
            TrialRefit refit=TrialRefit.None)
        {
            if (lot==null) return false;
            var items=Recover(cargo,lot);
            var design=RefitRules.Design(type,refit);
            int capacity=HullSurvey.SlotCount(design,refit);
            var hold=VesselLoading.Describe("hold",capacity,hull,design.MaxHull,items,type,refit);
            return hold.TryGetUsage(out var slots,out var kg) && slots<=capacity && kg<=design.CargoLimitKg;
        }

        private static Dictionary<string,int> Recover(IDictionary<string,int> cargo,DriftLot lot)
        {
            var items=new Dictionary<string,int>(cargo);
            foreach (var pair in lot.Items)
            {
                items.TryGetValue(pair.Key,out int count);
                items[pair.Key]=checked(count+pair.Value);
            }
            return items;
        }

        internal static HullChange Order(HullCondition source,FishingBoat boat,int hull,IDictionary<string,int> items,
            HullWork job)
        {
            if (source==null || source.Sunk || !boat.IsAnchored || source.Job!=HullWork.None) return null;
            var candidate=new HullChange(source,hull);
            var s=candidate.Condition;
            var survey=s.Inspect(boat.ShipTypeId,hull,(int)boat.CargoMass,boat.Fitted);
            long tick=boat.LastTick;
            int seconds;
            switch(job)
            {
                case HullWork.Patch:
                    if (!s.HasBreach(survey.Design.MaxHull,hull)) return null;
                    seconds=6;
                    break;
                case HullWork.Pump:
                    if (s.Flood==0 || s.HasBreach(survey.Design.MaxHull,hull)) return null;
                    int rate=HullCondition.PumpRate(survey.FloodLimitKg);
                    seconds=(s.Flood+rate-1)/rate;
                    break;
                case HullWork.Salvage:
                    if (s.Unsafe(survey.Design.MaxHull,hull)) return null;
                    var lot=s.Nearest(boat.X,boat.Z,tick);
                    if (lot==null || lot.Distance(boat.X,boat.Z,tick)>HullCondition.PickupMetres ||
                        tick-lot.Tick>=DriftLot.Lifetime-4*HullCondition.Steps || !Fits(boat.ShipTypeId,hull,items,lot,boat.Fitted)) return null;
                    s.WorkTarget=lot.Id;
                    seconds=4;
                    break;
                default:return null;
            }
            s.Job=job;
            s.Finish=checked(tick+seconds*HullCondition.Steps);
            candidate.Notice=HullNotice.Working;
            candidate.Record=true;
            return candidate;
        }

        internal static HullChange Tow(HullCondition source)
        {
            if (source?.Sunk!=true) return null;
            var candidate=new HullChange(source,0){Kind="tow",Record=true,Notice=HullNotice.Towed};
            var s=candidate.Condition;
            s.Flood=s.Side=0;
            s.Sunk=false;
            s.Patched=true;
            s.NextLoss=0;
            s.StopWork();
            return candidate;
        }

        // 先记录当步的触礁或滑货，再由已确认战局施加本步命中。两条凭证同一事务发布。
        internal static HullChange Hit(HullCondition current,HullChange earlier,FishingBoat vessel,
            int hull,int damage,int side)
        {
            if (damage<=0 || earlier?.Condition.Sunk==true) return earlier;
            var change=earlier ?? new HullChange(current,hull);
            var s=change.Condition;
            if (change.Hull>0)
            {
                if (change.Kind==null) change.Kind="broadside";
                else change.PriorToShot=change.Hull;
                change.Hull=Math.Max(0,change.Hull-damage);
            }
            s.Patched=false;
            s.Side=side<0?-1:1;
            s.StopWork();
            s.ImpactTick=vessel.LastTick;
            s.LastSpeed=0;
            change.Record=true;
            change.Notice=change.Hull*2<HullDesign.Find(vessel.ShipTypeId).MaxHull?HullNotice.Breach:HullNotice.Struck;
            return change;
        }

        internal static HullChange Step(HullCondition source,FishingBoat boat,int hull,IDictionary<string,int> cargo)
        {
            if (source?.Sunk==true) return null;
            long tick=boat.LastTick;
            bool strike=MayStrike(boat,source);
            if (!strike && source==null) return null;
            bool pulse=tick%HullCondition.Steps==0;
            bool working=source!=null && source.Job!=HullWork.None;
            bool pumpPulse=working && source.Job==HullWork.Pump && (source.Finish-tick)%HullCondition.Steps==0;
            if (!strike && !pulse && !pumpPulse && !(working && (!boat.IsAnchored || tick>=source.Finish))) return null;
            var type=HullDesign.Find(boat.ShipTypeId);
            if (!strike && !working && source.Flood==0 && source.Inflow(type.MaxHull,hull,boat.Fitted)==0) return null;
            var candidate=new HullChange(source,hull);
            var s=candidate.Condition;
            if (strike)
            {
                int speed=boat.ImpactMillimetresPerSecond;
                s.LastSpeed=speed;
                s.ImpactTick=tick;
                s.Patched=false;
                s.StopWork();
                s.Side=boat.ImpactSide!=0 ? boat.ImpactSide : boat.Roll<0 ? -1 : 1;
                candidate.Hull=Math.Max(0,hull-Points(type.MaxHull,speed));
                if (candidate.Hull!=hull) candidate.Kind="impact";
                candidate.Notice=candidate.Hull*2<type.MaxHull ? HullNotice.Breach : HullNotice.Struck;
                candidate.Record=true;
                return candidate;
            }
            if (working && !boat.IsAnchored)
            {
                s.StopWork();
                candidate.Notice=HullNotice.Interrupted;
                candidate.Record=true;
            }
            if (s.Job==HullWork.Patch && tick>=s.Finish)
            {
                s.Patched=true;
                s.StopWork();
                candidate.Notice=HullNotice.Patched;
                candidate.Record=true;
            }
            if (s.Job==HullWork.Salvage && tick>=s.Finish)
            {
                var lot=s.Debris.Find(item=>item.Id==s.WorkTarget);
                s.StopWork();
                candidate.Record=true;
                if (lot==null || !lot.Active(tick) || lot.Distance(boat.X,boat.Z,tick)>HullCondition.PickupMetres ||
                    !Fits(boat.ShipTypeId,hull,cargo,lot,boat.Fitted)) candidate.Notice=HullNotice.Interrupted;
                else
                {
                    candidate.Kind="salvage";
                    candidate.RecoveredFrom=lot.Id;
                    candidate.Cargo=Recover(cargo,lot);
                    candidate.Notice=HullNotice.Recovered;
                    s.Debris.Remove(lot);
                }
                return candidate;
            }
            var survey=s.Inspect(type.Id,hull,(int)boat.CargoMass,boat.Fitted);
            if (pulse)
            {
                s.Flood=survey.AdvanceFlood(1,s.Patched).FloodKg;
                // 自动泵可能在人工泵的下一次作业节拍之前就已排干，不能留下无水作业快照。
                if (survey.FloodKg>0 && s.Flood==0)
                {
                    if (s.Job==HullWork.Pump) s.StopWork();
                    if (candidate.Notice==HullNotice.None) candidate.Notice=HullNotice.Dry;
                    candidate.Record=true;
                }
            }
            if (s.Job==HullWork.Pump && (s.Finish-tick)%HullCondition.Steps==0)
            {
                s.Flood=Math.Max(0,s.Flood-HullCondition.PumpRate(survey.FloodLimitKg));
                if (s.Flood==0 || tick>=s.Finish)
                {
                    s.StopWork();
                    candidate.Notice=HullNotice.Dry;
                    candidate.Record=true;
                }
            }
            survey=s.Inspect(type.Id,hull,(int)boat.CargoMass,boat.Fitted);
            if (survey.Sunk)
            {
                s.Sunk=true;
                s.Patched=false;
                s.StopWork();
                s.NextLoss=0;
                // 船沉后水舱填满，无剩余货物排水量。恢复时仍能唯一复核沉没状态。
                s.Flood=new HullSurvey(type,0).FloodLimitKg;
                candidate.Hull=0;
                candidate.Cargo=new Dictionary<string,int>();
                candidate.Kind="wreck";
                candidate.Notice=HullNotice.Sunk;
                candidate.Record=true;
            }
            else if (pulse && cargo.Count>0 && survey.Exposure(boat.Roll)==DeckExposure.OverboardRisk)
            {
                // 保留三秒的首次抢险窗口。继续处于危险倾角时每八秒至多落一件。
                if (s.NextLoss==0) s.NextLoss=tick+3*HullCondition.Steps;
                else if (tick>=s.NextLoss)
                {
                    string chosen=null;
                    foreach (var key in cargo.Keys)
                        if (chosen==null || string.CompareOrdinal(key,chosen)<0) chosen=key;
                    candidate.Cargo=new Dictionary<string,int>(cargo);
                    if (--candidate.Cargo[chosen]==0) candidate.Cargo.Remove(chosen);
                    candidate.Kind="overboard";
                    candidate.Notice=HullNotice.Lost;
                    candidate.Record=true;
                    s.NextLoss=tick+8*HullCondition.Steps;
                }
            }
            else if (pulse) s.NextLoss=0;
            return candidate;
        }
    }
}
