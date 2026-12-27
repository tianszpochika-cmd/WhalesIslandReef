using System;
using Whalebone.Systems.Navigation;

namespace Whalebone.Systems.Events
{
    /// <summary>以海面与船舶的同一时钟推进执勤船。只产生靠近、离开和能否登检的读数。</summary>
    internal sealed class PatrolCutter
    {
        internal const int Load=72;
        internal readonly FishingBoat Vessel;
        internal readonly string Port;
        private FishingBoat obstacle;
        private readonly Func<double,double,double,bool> clear;

        internal PatrolCutter(FishingBoat vessel,string port)
        {
            Vessel=vessel;
            Port=port;
            clear=Clear;
        }

        internal static double Distance(FishingBoat a,FishingBoat b)
        {
            double dx=a.X-b.X,dz=a.Z-b.Z;
            return Math.Sqrt(dx*dx+dz*dz);
        }

        internal static double Near(FishingBoat boat,IslandSite site)
        {
            double dx=boat.X-site.BerthX,dz=boat.Z-site.BerthZ;
            return Math.Sqrt(dx*dx+dz*dz);
        }

        internal static IslandSite InRoads(FishingBoat boat)
        {
            var site=IslandChart.Nearest(boat.X,boat.Z);
            if (site==null || !site.HasMarket || boat.IsTrial || boat.IsAnchored ||
                boat.IsGrounded || boat.Helm==HelmSource.None) return null;
            double d=Near(boat,site);
            return d>=40 && d<=84 ? site : null;
        }

        internal static PatrolCutter Hail(FishingBoat player,WeatherFrame weather,SeaSampler sea,string port)
        {
            if (weather.Visibility<40) return null;
            double a=player.Heading*Math.PI/180;
            // 从航向侧前方的开阔水面接近。两侧都没有足够净空时不生成。
            double cross=weather.WindEast*Math.Cos(a)-weather.WindNorth*Math.Sin(a);
            for(int attempt=0;attempt<2;attempt++)
            {
                int side=(cross>0?-1:1)*(attempt==0?1:-1);
                double x=player.X+4*Math.Sin(a)+22*side*Math.Cos(a);
                double z=player.Z+4*Math.Cos(a)-22*side*Math.Sin(a);
                double course=(Math.Atan2(player.X-x,player.Z-z)*180/Math.PI+360)%360;
                var cutter=FishingBoat.Meet(x,z,course,Load,weather,sea);
                if (cutter==null || !RivalVoyage.Separate(x,z,course,cutter.ShipTypeId,player)) continue;
                return new PatrolCutter(cutter,port);
            }
            return null;
        }

        private bool Clear(double x,double z,double heading)=>
            RivalVoyage.Separate(x,z,heading,Vessel.ShipTypeId,obstacle);

        internal void Step(FishingBoat player,WeatherFrame weather,SeaSampler sea)
        {
            obstacle=player;
            var boat=Vessel;
            double dx=player.X-boat.X,dz=player.Z-boat.Z;
            double gap=Distance(boat,player);
            double bearing=Math.Atan2(dx,dz)*180/Math.PI;
            double delta=(bearing-boat.Heading+900)%360-180;
            bool hold=gap<=17.8 && player.IsAnchored || gap<=14;
            if (boat.IsAnchored && (!hold && gap>19))
                boat.Command(HelmSource.Player,VesselCommand.WeighAnchor);
            if (!boat.IsAnchored)
            {
                bool aligned=Math.Abs(delta)<38;
                double turn=Math.Clamp(delta/14,-1,1);
                // 先取上风侧接近，收帆后用桨控制余速，直到满足真实下锚门槛。
                double canvas=!hold && aligned && gap>18.5 && boat.Speed<(gap>36?1.4:.60) ?
                    Math.Clamp((gap-17.8)*.11,.2,.60) : 0;
                boat.Command(HelmSource.Player,VesselCommand.Sail,canvas);
                boat.Command(HelmSource.Player,VesselCommand.Rudder,turn);
                if (canvas==0 && boat.Speed<=1.18)
                    boat.Row(HelmSource.Player,hold?-.5:aligned?1:0,turn);
                if (hold && boat.Speed<=.72)
                    boat.Command(HelmSource.Player,VesselCommand.DropAnchor);
            }
            var movement=boat.Step(weather,sea,clear);
            if (movement is VesselStepResult.OutOfSequence or VesselStepResult.InvalidEnvironment)
                throw new InvalidOperationException("巡船时钟或海况异常");
        }

        internal bool CanInspect(FishingBoat player,WeatherFrame at) =>
            player.IsAnchored && Vessel.IsAnchored && !player.IsGrounded && !Vessel.IsGrounded &&
            Distance(player,Vessel)<=19 && Distance(player,Vessel)<=at.Visibility;
    }
}
