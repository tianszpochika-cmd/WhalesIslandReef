using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Whalebone.Systems.Combat;
using Whalebone.Systems.Crew;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Events;
using Whalebone.Systems.Navigation;

namespace Whalebone.Systems.Save
{
    /// <summary>含占用在炮位上的整件。已用量从资产账簿恢复，不能从旧装填总数推测弹种。</summary>
    internal readonly struct Locker
    {
        internal readonly int Guns,Solid,Chain,Grape;
        internal int Units=>Solid+Chain+Grape;
        internal Locker(MarketBook book)
        {
            Guns=book.Guns;
            Solid=book.Solid;
            Chain=book.Chain;
            Grape=book.Grape;
        }
        internal bool Same(Locker other)=>Guns==other.Guns && Solid==other.Solid &&
            Chain==other.Chain && Grape==other.Grape;
    }

    /// <summary>每航次一场。进行中保存完整对手和读数，结案后只留结案索引与剩余减帆时间。</summary>
    internal sealed class SeaRecord
    {
        internal string Id;
        internal long Started,Ended,SailUntil;
        internal int PrizeUnits,GivenUnits;
        internal BattleOutcome Result;
        internal BattleState Battle;
        internal RivalVoyage Rival;
        internal bool Active=>Result==BattleOutcome.None;

        internal static BattleFrame Frame(string world,VesselSnapshot body,ShipState ship,
            IReadOnlyList<CrewMember> crew,IWatchReadings watch,WeatherFrame at,
            RivalVoyage rival,int hp,bool sunk,HullWork work,int ready,int enemyReady)
        {
            var contact=new CombatContact(world,ship.Id,ship.ShipTypeId,at.Seed,at.Model,
                body,ship.Cannons,ready,sunk,work);
            var other=new CombatContact(world,rival.Id,rival.Boat.ShipTypeId,at.Seed,at.Model,
                rival.Boat.ExportSnapshot(),1,enemyReady,rival.Sunk,HullWork.None);
            var box=ship.Magazine;
            return new BattleFrame(at,
                new BattleSide(contact,hp,watch,crew,box.Solid,box.Chain,box.Grape),
                new BattleSide(other,rival.Hull,rival.Watch,rival.Hands,rival.Solid,rival.Chain,rival.Grape));
        }
    }

    internal static class EncounterStore
    {
        internal const string Key="redPennantV1", Marker="_pennant1";
        internal static string Passage(PassageTrail trail) => trail?.Departed==true && !trail.ReturnTick.HasValue
            ? PennantEvent.Key(trail.PassageId(trail.Number)) : null;

        // 双精度运动量按逐位整数保存，避免两种运行库的十进制输出差异。
        internal static Dictionary<string,object> Pose(FishingBoat vessel)
        {
            var data=vessel.ExportSnapshot().ToFields();
            foreach (var key in new List<string>(data.Keys))
                if (data[key] is double d) data[key]=BitConverter.DoubleToInt64Bits(d);
            return data;
        }

        internal static FishingBoat Restore(Dictionary<string,object> data)
        {
            var copy=new Dictionary<string,object>(data);
            foreach(var k in new List<string>(copy.Keys))
                if (k!="version" && k!="lastTick" && k!="helm" && copy[k] is long bits)
                    copy[k]=BitConverter.Int64BitsToDouble(bits);
            return FishingBoat.Restore(VesselSnapshot.FromFields(copy));
        }

        private static Dictionary<string,object> Enemy(RivalVoyage rival)
        {
            var actors=new List<object>();
            foreach(var member in rival.Hands)
            {
                var v=member.Stats;
                actors.Add(new object[]{member.Id,member.Role,BitConverter.SingleToInt32Bits(v.Health),
                    BitConverter.SingleToInt32Bits(v.Fatigue),BitConverter.SingleToInt32Bits(v.Morale)});
            }
            return new Dictionary<string,object>
            {
                ["pose"]=Pose(rival.Boat),["hp"]=rival.Hull,["water"]=rival.Water,["crew"]=actors,
                ["solid"]=rival.Solid,["chain"]=rival.Chain,["grape"]=rival.Grape
            };
        }

        internal static string Seal(Dictionary<string,object> fields)
        {
            using var digest=SHA256.Create();
            return Convert.ToBase64String(digest.ComputeHash(Encoding.UTF8.GetBytes(SaveJson.Stringify(fields))));
        }

        internal static Dictionary<string,object> Encode(SeaRecord action,string owner,string ship,
            VoyageSnapshot voyage)
        {
            var data=new Dictionary<string,object>
            {
                ["version"]=1,["world"]=owner,["ship"]=ship,["seed"]=voyage.Seed,["tick"]=voyage.Tick,
                ["key"]=action.Id,["start"]=action.Started,["end"]=action.Ended,["result"]=(int)action.Result,
                ["ready"]=action.Active?action.Battle.EnemyLoaded:0,["until"]=action.SailUntil,["prize"]=action.PrizeUnits,["given"]=action.GivenUnits,
                ["battle"]=action.Active? action.Battle.Encode() : null,
                ["other"]=action.Active? Enemy(action.Rival) : null
            };
            data["check"]=Seal(data);
            return data;
        }

        private static void Require(bool ok)
        {
            if (!ok) throw new InvalidDataException("红旗遭遇、对手、时钟或战果凭证不一致");
        }

        private static RivalVoyage ReadRival(string key,Dictionary<string,object> raw,VoyageSnapshot pose,WeatherModel model)
        {
            Require(raw!=null);
            SaveJson.RequireFields(raw,"pose","hp","water","crew","solid","chain","grape");
            int N(string name)=>SaveJson.GetInt(raw,name);
            var entries=raw["crew"] as List<object>;
            Require(entries!=null && entries.Count==2);
            var members=new CrewMember[2];
            for (int i=0;i<2;i++)
            {
                var parts=entries[i] as List<object>;
                string id=i==0?"red_watch":"red_deck",role=i==0?"gunner":"deckhand";
                Require(parts!=null && parts.Count==5 && (parts[0] as string)==id && (parts[1] as string)==role);
                float Value(int j)=>BitConverter.Int32BitsToSingle(SaveJson.ReadInt(parts[j]));
                members[i]=new CrewMember(new CrewSnapshot{ Id=id, Role=role, Name=i==0?"洛伦":"安东",
                    Culture=i==0?"fra":"spa",Health=Value(2),Fatigue=Value(3),Morale=Value(4)});
            }
            if (!(raw["pose"] is Dictionary<string,object> fields)) throw new InvalidDataException("缺少来船");
            var boat=Restore(fields);
            Require(boat.ShipTypeId==FishingBoat.SloopType && boat.CargoMass==RivalVoyage.RumKg &&
                boat.LastTick==pose.Tick && boat.Helm==HelmSource.Player && N("hp")>=0 && N("hp")<=RivalVoyage.StartingHull &&
                RivalVoyage.Separate(pose.Boat.X,pose.Boat.Z,pose.Boat.Heading,pose.Boat.ShipTypeId,boat));
            return new RivalVoyage(PennantEvent.Opponent(key),boat,pose.Seed,model,N("hp"),N("water"),
                N("solid"),N("chain"),N("grape"),members);
        }

        internal static void Read(object raw,string revision,PlayerState player,ShipState ship,MarketBook book,
            PassageTrail trail,VoyageSnapshot voyage,List<CrewMember> crew)
        {
            ship.Magazine=new Locker(book);
            ship.SeaKey=Passage(trail);
            Require((raw!=null)==revision.Contains(Marker));
            if (raw==null)
            {
                foreach (var order in book.SeaOrders) Require(order.AtPort);
                if (book.Guns>0) Require(ship.LoadedCount==0);
                return;
            }
            var d=raw as Dictionary<string,object>;
            Require(d!=null && voyage!=null && trail!=null);
            SaveJson.RequireFields(d,"version","world","ship","seed","tick","key","start","end","result",
                "ready","until","prize","given","battle","other","check");
            int N(string k)=>SaveJson.GetInt(d,k);
            long L(string k)=>d[k] is long number ? number : throw new InvalidDataException(k);
            string S(string k)=>SaveJson.RequiredString(d,k);
            var record=new SeaRecord{Id=S("key"),Started=L("start"),Ended=L("end"),Result=(BattleOutcome)N("result"),
                SailUntil=L("until"),PrizeUnits=N("prize"),GivenUnits=N("given")};
            Require(S("world")==player.Id && S("ship")==ship.Id && N("version")==1 &&
                N("seed")==voyage.Seed && L("tick")==voyage.Tick && Enum.IsDefined(typeof(BattleOutcome),record.Result) &&
                record.Started>=0 && record.Started<=voyage.Tick && record.SailUntil>=0 &&
                record.SailUntil<=checked(voyage.Tick+500));
            if (record.Active)
            {
                Require(record.Id==ship.SeaKey && record.Ended==0 && record.GivenUnits==0 && record.PrizeUnits==0 &&
                    voyage.Skiff==null && voyage.Mode!="shore" && !book.SeaClosed(record.Id) &&
                    ship.WatchState!=null && ship.Damage?.Sunk!=true);
                var other=ReadRival(record.Id,d["other"] as Dictionary<string,object>,voyage,ship.Climate);
                var battle=d["battle"] as Dictionary<string,object>;
                Require(battle!=null);
                var at=new WeatherClock(voyage.Seed,voyage.Tick,ship.Climate).Current;
                var frame=SeaRecord.Frame(player.Id,voyage.Boat,ship,crew,null,at,other,ship.Hull,
                    false,ship.Damage?.Job??HullWork.None,ship.LoadedCount,N("ready"));
                record.Battle=BattleState.Decode(battle,frame);
                Require(record.Battle.Id==record.Id && record.Battle.Outcome==BattleOutcome.None &&
                    record.Battle.StartTick==record.Started && record.Battle.PlayerSailUntil==record.SailUntil);
                record.Rival=other;
            }
            else
            {
                Require(d["battle"]==null && d["other"]==null && ship.LoadedCount==0 &&
                    record.Ended>=record.Started && record.Ended<=voyage.Tick);
                bool confirmed=false;
                if (record.Result==BattleOutcome.Wreck)
                {
                    foreach (var item in book.HullPostings)
                        if (item.Kind=="wreck" && item.Tick==record.Ended &&
                            PennantEvent.Key(item.PassageId)==record.Id) confirmed=true;
                    Require(record.GivenUnits==0 && record.PrizeUnits==0);
                }
                else
                {
                    foreach (var order in book.SeaOrders)
                        if (order.BattleId==record.Id && order.Tick==record.Ended && order.Kind.ToString()==record.Result.ToString())
                        {
                            int n=0;
                            foreach (var pair in order.Transferred) n+=pair.Value;
                            Require(record.PrizeUnits==(order.Kind==SeaTrade.Prize?n:0) &&
                                record.GivenUnits==(order.Kind==SeaTrade.Prize?0:n));
                            confirmed=true;
                        }
                }
                Require(confirmed);
            }
            var encoded=Encode(record,player.Id,ship.Id,voyage);
            Require((string)encoded["check"]==S("check"));
            ship.Encounter=record;
        }
    }
}
