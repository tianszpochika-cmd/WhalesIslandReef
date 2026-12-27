using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Events;
using Whalebone.Systems.Factions;
using Whalebone.Systems.Navigation;

namespace Whalebone.Systems.Save
{
    /// <summary>每个航次每港最多一份巡查记录。活动舰保留完整运动快照，历史保留查验位置与凭证。</summary>
    internal static class PatrolStore
    {
        internal const string Key="patrolV1",Marker="_patrol1";

        internal static Dictionary<string,object> Encode(PatrolJournal journal,string owner,string ship,VoyageSnapshot frame)
        {
            var rows=new List<object>();
            foreach (var c in journal.Cases)
            {
                rows.Add(new object[]{c.Leg,c.Port,(int)c.Flag,c.VesselType,c.Start,c.Decision,c.Ended,
                    (int)c.Result,c.Receipt,c.Units,c.Amount,c.East,c.North,c.ShipX,c.ShipZ,c.OtherX,c.OtherZ});
            }
            var d=new Dictionary<string,object>
            {
                ["version"]=1,["owner"]=owner,["ship"]=ship,["seed"]=frame.Seed,["tick"]=frame.Tick,
                ["cases"]=rows,["vessel"]=journal.Cutter==null?null:EncounterStore.Pose(journal.Cutter.Vessel)
            };
            d.Add("check",EncounterStore.Seal(d));
            return d;
        }

        private static void Require(bool ok)
        {
            if (!ok) throw new InvalidDataException("巡查船、处置或航次记录不一致");
        }

        private static double Coordinate(long bits)
        {
            var n=BitConverter.Int64BitsToDouble(bits);
            Require(!double.IsNaN(n) && Math.Abs(n)<1000000);
            return n;
        }

        private static double Distance(long x,long z,double east,double north)
        {
            var dx=Coordinate(x)-east;
            var dz=Coordinate(z)-north;
            return Math.Sqrt(dx*dx+dz*dz);
        }

        private static PatrolCase Decode(List<object> row)
        {
            Require(row!=null && row.Count==17);
            long L(int i)=>row[i] is long v?v:throw new InvalidDataException("巡查整数缺失");
            int I(int i)=>checked((int)L(i));
            string S(int i)=>row[i] as string??throw new InvalidDataException("巡查字段缺失");
            return new PatrolCase{Leg=I(0),Port=S(1),Flag=(MaritimePower)I(2),VesselType=S(3),
                Start=L(4),Decision=L(5),Ended=L(6),Result=(PatrolResult)I(7),Receipt=S(8),
                Units=I(9),Amount=I(10),East=L(11),North=L(12),ShipX=L(13),ShipZ=L(14),
                OtherX=L(15),OtherZ=L(16)};
        }

        internal static void Read(object raw,string revision,PlayerState player,ShipState ship,
            PassageTrail trail,MarketBook book,VoyageSnapshot frame)
        {
            ship.PatrolLeg=ship.SeaKey==null?0:trail.Number;
            Require((raw!=null)==revision.Contains(Marker));
            var orders=book.WeatherOrders.Where(t=>t.Quote.Search!=SearchPenalty.None).ToArray();
            if (raw==null) { Require(orders.Length==0); return; }
            var data=raw as Dictionary<string,object>;
            Require(data!=null && trail!=null && frame!=null);
            SaveJson.RequireFields(data,"version","owner","ship","seed","tick","cases","vessel","check");
            var list=data["cases"] as List<object>;
            Require(SaveJson.GetInt(data,"version")==1 && SaveJson.RequiredString(data,"owner")==player.Id &&
                SaveJson.RequiredString(data,"ship")==ship.Id && SaveJson.GetInt(data,"seed")==frame.Seed &&
                data["tick"] is long tick && frame.Tick==tick && list!=null && list.Count>0 && list.Count<=2L*trail.Number);
            var history=new List<PatrolCase>();
            var keys=new HashSet<(int,string)>();
            long previous=-1;
            int used=0;
            foreach (var rawRow in list)
            {
                var c=Decode(rawRow as List<object>);
                var site=IslandChart.Find(c.Port);
                Require(site?.HasMarket==true && Enum.IsDefined(typeof(PatrolResult),c.Result) &&
                    c.Result!=PatrolResult.None && c.Start>previous && c.Start<=frame.Tick &&
                    keys.Add((c.Leg,c.Port)) && trail.HailWindow(c.Leg,c.VesselType,c.Start) &&
                    (c.Open?c.Ended==0 && history.Count==list.Count-1 && c.Leg==ship.PatrolLeg:
                        c.Ended>c.Start && c.Ended<=frame.Tick));
                var initial=book.Office.Policy(c.Port,c.Start);
                double origin=Distance(c.East,c.North,site.BerthX,site.BerthZ);
                Require(initial.War && initial.Authority==c.Flag && origin>=40 && origin<=84);
                if (c.Decision!=0)
                {
                    var release=checked(c.Decision+1500);
                    Require(c.Decision>c.Start && c.Decision<=frame.Tick &&
                        (c.Open || c.Decision<=c.Ended) &&
                        Distance(c.ShipX,c.ShipZ,site.BerthX,site.BerthZ)<=97 &&
                        Distance(c.OtherX,c.OtherZ,Coordinate(c.ShipX),Coordinate(c.ShipZ))<=19);
                    if (c.Result==PatrolResult.Cleared)
                        Require(c.Receipt=="" && c.Units==0 && c.Amount==0 && c.Decision==c.Ended);
                    else
                    {
                        bool paid=c.Result==PatrolResult.Paid;
                        Require(used<orders.Length && c.Units>0 &&
                            (paid?c.Decision==c.Ended && c.Amount==6L*c.Units:
                            c.Amount==0 && (c.Result==PatrolResult.Held && frame.Tick<release ||
                                c.Result==PatrolResult.Served && c.Ended==release ||
                                c.Result==PatrolResult.Recalled && c.Ended<=release)));
                        var r=orders[used++];
                        var q=r.Quote;
                        Require(q.Search==(paid?SearchPenalty.Fine:SearchPenalty.Custody) &&
                            r.OrderId==c.Receipt && q.PortId==c.Port && q.Warrant.Authority==c.Flag &&
                            r.Tick==c.Decision && q.Fine==c.Amount && q.Units==c.Units &&
                            q.Seized && q.ShipId==ship.Id);
                    }
                }
                else Require((c.Result==PatrolResult.Hailed || c.Result==PatrolResult.Passed ||
                    c.Result==PatrolResult.Recalled) && c.Units==0 && c.Amount==0 && c.Receipt=="" &&
                    c.ShipX==0 && c.ShipZ==0 && c.OtherX==0 && c.OtherZ==0);
                previous=c.Ended;
                history.Add(c);
            }
            Require(used==orders.Length);
            var last=history[history.Count-1];
            PatrolCutter active=null;
            if (last.Open)
            {
                Require(frame.Mode=="helm" && frame.Skiff==null && frame.BerthId==null &&
                    ship.Damage?.Sunk!=true && ship.Encounter?.Active!=true &&
                    frame.Boat.ShipTypeId==last.VesselType && data["vessel"] is Dictionary<string,object>);
                var other=EncounterStore.Restore((Dictionary<string,object>)data["vessel"]);
                var own=FishingBoat.Restore(frame.Boat);
                Require(own.Helm!=HelmSource.None && other.Helm==HelmSource.Player &&
                    other.LastTick==frame.Tick && other.ShipTypeId==FishingBoat.SloopType &&
                    other.CargoMass==PatrolCutter.Load && IslandChart.CanOccupy(other.ShipTypeId,other.X,other.Z,other.Heading) &&
                    RivalVoyage.Separate(own.X,own.Z,own.Heading,own.ShipTypeId,other));
                other.SetMagazine(8,0);
                active=new PatrolCutter(other,last.Port);
                if (last.Result==PatrolResult.Held)
                    Require(own.Helm==HelmSource.Player && own.IsAnchored && other.IsAnchored && Distance(last.ShipX,last.ShipZ,own.X,own.Z)<.001 &&
                        Distance(last.OtherX,last.OtherZ,other.X,other.Z)<.001);
                else
                    Require(book.Office.Policy(last.Port,frame.Tick).Inspection &&
                        PatrolCutter.Near(own,IslandChart.Find(last.Port))<=97 && PatrolCutter.Distance(own,other)<=76);
            }
            else Require(data["vessel"]==null);
            var journal=new PatrolJournal(history,active);
            Require((string)Encode(journal,player.Id,ship.Id,frame)["check"]==SaveJson.RequiredString(data,"check"));
            ship.Patrol=journal;
        }
    }
}
