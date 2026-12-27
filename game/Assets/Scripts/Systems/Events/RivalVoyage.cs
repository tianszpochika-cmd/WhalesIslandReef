using System;
using System.Collections.Generic;
using Whalebone.Systems.Crew;
using Whalebone.Systems.Combat;
using Whalebone.Systems.Navigation;

namespace Whalebone.Systems.Events
{
    /// <summary>红旗巡船只在首镇以东的争议航道出现。航次标识和时刻由宿主提供。</summary>
    internal static class PennantEvent
    {
        internal const double West=110, East=245, South=-25, North=30;
        internal static bool InReach(FishingBoat ship) =>
            !ship.IsTrial && !ship.IsAnchored && !ship.IsGrounded && ship.X>=West && ship.X<=East &&
            ship.Z>=South && ship.Z<=North && ship.Helm!=HelmSource.None;
        internal static string Key(string passage)=>passage+"_sea";
        internal static string Opponent(string key)=>key+"_rival";
    }

    /// <summary>只在首次发现时确定来船位置。以后的转向、追逐和退避均使用实际舵帆和船体受力。</summary>
    internal sealed class RivalVoyage
    {
        internal const int StartingHull=85, RumKg=12*24;
        internal readonly string Id;
        internal readonly FishingBoat Boat;
        internal readonly CrewMember[] Hands;
        internal readonly CrewWatch Watch;
        internal readonly int Seed;
        internal readonly WeatherModel Model;
        internal int Hull, Water, Solid, Chain, Grape;
        private readonly Func<long,WatchConditions> sample;
        private FishingBoat obstacle;
        private readonly Func<double,double,double,bool> clear;

        internal RivalVoyage(string id,FishingBoat vessel,int seed,WeatherModel climate,int hull,int water,
            int solid,int chain,int grape,CrewMember[] roster)
        {
            Id=id;
            Boat=vessel;
            Seed=seed;
            Model=climate;
            Hull=hull;
            Water=water;
            Solid=solid;
            Chain=chain;
            Grape=grape;
            Hands=roster;
            Boat.SetFloodLoad(water,1);
            Watch=CrewWatch.Open(id,Boat.LastTick,12,new[]{Hands[0].Id,Hands[1].Id},Hands,new WatchDuty(true));
            sample=Conditions;
            clear=Clear;
        }

        private WatchConditions Conditions(long tick)
        {
            var at=new WeatherClock(Seed,tick,Model).Current;
            return new WatchConditions(tick,at.WindSpeed,at.Rain,at.Visibility,false,false);
        }

        internal static RivalVoyage Meet(string id,FishingBoat own,WeatherFrame frame,SeaSampler water)
        {
            // 来船伏泊于航道左侧，使用同一环境求出首个浮态。上一次航次的船只不再出现。
            double a=own.Heading*Math.PI/180;
            double lead=Math.Min(9,Math.Max(2.5,own.Speed*3));
            double x=own.X+lead*Math.Sin(a)-24*Math.Cos(a);
            double z=own.Z+lead*Math.Cos(a)+24*Math.Sin(a);
            var vessel=FishingBoat.Meet(x,z,(own.Heading+180)%360,RumKg,frame,water);
            if (vessel==null) return null;
            string name=PennantEvent.Opponent(id);
            var hands=new[]{CrewMember.Create("red_watch","洛伦","gunner","fra"),
                CrewMember.Create("red_deck","安东","deckhand","spa")};
            return new RivalVoyage(name,vessel,frame.Seed,frame.Model,StartingHull,0,4,2,2,hands);
        }

        private bool Clear(double x,double z,double heading) =>
            Separate(x,z,heading,Boat.ShipTypeId,obstacle);

        // 水面矩形采用原泊位外廓，沿双方各自的纵横轴作投影。保留狭窄水隙供接舷判定。
        internal static bool Separate(double x,double z,double heading,string type,FishingBoat other)
        {
            var (len,beam,aft)=IslandChart.Waterline(type);
            var (span,width,shift)=IslandChart.Waterline(other.ShipTypeId);
            double a=heading*Math.PI/180,b=other.Heading*Math.PI/180;
            double s=Math.Sin(a),c=Math.Cos(a),u=Math.Sin(b),v=Math.Cos(b);
            double dx=x-aft*s-other.X+shift*u,dz=z-aft*c-other.Z+shift*v;
            double along=Math.Abs(s*u+c*v),across=Math.Abs(c*u-s*v);
            return Math.Abs(dx*s+dz*c)>len+span*along+width*across+.07 ||
                   Math.Abs(dx*c-dz*s)>beam+span*across+width*along+.07 ||
                   Math.Abs(dx*u+dz*v)>span+len*along+beam*across+.07 ||
                   Math.Abs(dx*v-dz*u)>width+len*across+beam*along+.07;
        }

        internal void Move(FishingBoat target,WeatherFrame weather,SeaSampler sea,BattleState battle)
        {
            obstacle=target;
            double dx=target.X-Boat.X,dz=target.Z-Boat.Z;
            double metres=Math.Sqrt(dx*dx+dz*dz);
            bool leaving=battle.EnemyRetreating;
            bool chase=metres>50 && !leaving;
            double bearing=Math.Atan2(dx,dz)*180/Math.PI;
            double desired=bearing+(leaving?180:chase?0:90);
            double delta=(desired-Boat.Heading+900)%360-180;
            if (Boat.IsAnchored && (leaving || chase || Math.Abs(delta)>24))
                Boat.Command(HelmSource.Player,VesselCommand.WeighAnchor);
            if (!Boat.IsAnchored)
            {
                double turn=Math.Max(-1,Math.Min(1,delta/14));
                double sail=(leaving || chase) && Math.Abs(delta)<45 ? (leaving ? .7 : .42) : 0;
                Boat.Command(HelmSource.Player,VesselCommand.Sail,sail);
                Boat.Command(HelmSource.Player,VesselCommand.Rudder,turn);
                if (sail==0 && Boat.Speed<1.18)
                    Boat.Row(HelmSource.Player,chase || leaving ? .75 : Boat.Speed>.25 ? -.5 : 0,turn);
                if (!chase && !leaving && Math.Abs(delta)<3 && Boat.Speed<.32)
                    Boat.Command(HelmSource.Player,VesselCommand.DropAnchor);
            }
            Boat.SetMagazine(Solid+Chain+Grape,battle.EnemySailUntil);
            var result=Boat.Step(weather,sea,clear);
            if (result==VesselStepResult.OutOfSequence || result==VesselStepResult.InvalidEnvironment)
                throw new InvalidOperationException("来船与航行时钟不同步");
            if (Boat.ImpactMillimetresPerSecond>=HullCondition.SafeSpeed)
                Hull=Math.Max(0,Hull-HullRules.Points(150,Boat.ImpactMillimetresPerSecond));
            if (weather.Tick%HullCondition.Steps==0 && Hull<75)
            {
                var next=new HullSurvey(HullDesign.Find(Boat.ShipTypeId),Hull,RumKg,Water,1).AdvanceFlood(1);
                Water=next.FloodKg;
                Boat.SetFloodLoad(Water,1);
            }
            Watch.Advance(weather.Tick,sample);
        }

        internal bool Sunk => Water>0 && new HullSurvey(HullDesign.Find(Boat.ShipTypeId),Hull,RumKg,Water,1).Sunk;
        internal void Resolve(BattleChange change)
        {
            Hull=Math.Max(0,Hull-change.EnemyDamage);
            foreach(var id in change.EnemyInjured)
                foreach(var actor in Hands) if(actor.Id==id) actor.Stats.WoundInBattle();
            var shot=change.EnemyShot;
            if (shot.Round==Ammunition.Solid) Solid-=shot.Spent;
            if (shot.Round==Ammunition.Chain) Chain-=shot.Spent;
            if (shot.Round==Ammunition.Grape) Grape-=shot.Spent;
            Boat.SetMagazine(Solid+Chain+Grape,change.EnemySailUntil);
        }
    }
}
