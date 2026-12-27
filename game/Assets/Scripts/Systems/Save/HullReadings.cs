using System;
using Whalebone.Systems.Navigation;

namespace Whalebone.Systems.Save
{
    /// <summary>只读损管观测。命令提交时仍按最新现场复核，表现层不能直接扣货或修复耐久。</summary>
    public sealed class HullReadings
    {
        public int Hull { get; }
        public int Maximum { get; }
        public int Water { get; }
        public int Limit { get; }
        public int Side { get; }
        public int Leak { get; }
        public bool Breached { get; }
        public int AutoPump { get; }
        public TrialRefit Fitted { get; }
        public int CargoKg { get; }
        public int SpeedAtImpact { get; }
        public bool Patched { get; }
        public bool Sunk { get; }
        public bool Anchored { get; }
        public double Heel { get; }
        public DeckExposure Exposure { get; }
        public HullWork Job { get; }
        public int WorkSeconds { get; }
        public int Units { get; }
        public double Distance { get; } = -1;
        public double East { get; }
        public double North { get; }
        public double Bearing { get; }
        public bool CanPump { get; }
        public bool CanPatch { get; }
        public bool CanTow { get; }
        public bool CanSalvage { get; }
        public bool HasSpace { get; }
        public bool Registered { get; }
        public bool OnBoard { get; }

        internal HullReadings(FishingBoat boat,ShipState ship,HullCondition active,long tick,bool pending,bool aboard)
        {
            var s=active ?? new HullCondition();
            Hull=ship.Hull;
            Maximum=ship.HullMax;
            CargoKg=(int)boat.CargoMass;
            Water=s.Flood;
            Side=s.Side;
            SpeedAtImpact=s.LastSpeed;
            var survey=s.Inspect(boat.ShipTypeId,Hull,CargoKg);
            Limit=survey.FloodLimitKg;
            Heel=survey.Heel(boat.Roll);
            Exposure=survey.Exposure(boat.Roll);
            Patched=s.Patched;
            Sunk=s.Sunk;
            Anchored=boat.IsAnchored;
            Fitted=boat.Fitted;
            AutoPump=RefitRules.Pump(boat.ShipTypeId,Fitted);
            Breached=active!=null && s.HasBreach(Maximum,Hull);
            Leak=active==null ? 0 : s.Inflow(Maximum,Hull,Fitted);
            Job=s.Job;
            WorkSeconds=(int)Math.Max(0,(s.Finish-tick+HullCondition.Steps-1)/HullCondition.Steps);
            Registered=GameState.Revision!=null && GameState.Revision.EndsWith(PassageTrail.Marker,StringComparison.Ordinal);
            OnBoard=aboard;
            bool ready=!pending && Job==HullWork.None && !SkiffStore.Away(ship);
            CanTow=ready && Sunk;
            bool safe=ready && Anchored && !Sunk && OnBoard;
            CanPump=safe && Water>0 && !Breached;
            CanPatch=safe && Breached;
            var lot=s.Nearest(boat.X,boat.Z,tick);
            if (lot==null) return;
            East=lot.X(tick);
            North=lot.Z(tick);
            Distance=lot.Distance(boat.X,boat.Z,tick);
            Bearing=(Math.Atan2(East-boat.X,North-boat.Z)*180/Math.PI+360)%360;
            foreach (var qty in lot.Items.Values) Units+=qty;
            HasSpace=HullRules.Fits(boat.ShipTypeId,Hull,ship.Cargo,lot,Fitted);
            CanSalvage=safe && Water==0 && !Breached && HasSpace && Distance<=HullCondition.PickupMetres &&
                tick-lot.Tick<DriftLot.Lifetime-4*HullCondition.Steps;
        }
    }
}
