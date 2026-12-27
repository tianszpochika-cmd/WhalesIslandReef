using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Navigation;

namespace Whalebone.Systems.Save
{
    /// <summary>将抢险时钟与最后的船体过账交叉核验。落货数量始终取自已核准的原始凭证。</summary>
    internal static class DamageStore
    {
        internal const string Key="hullConditionV1", Marker="_leak1";

        internal static float ListDegrees(HullCondition s,string type,int cargo)
        {
            int limit=new HullSurvey(HullDesign.Find(type),0,cargo).FloodLimitKg;
            return (float)(60.0*s.Side*s.Flood/limit);
        }

        private static string Seal(Dictionary<string,object> fields)
        {
            using var digest=SHA256.Create();
            return Convert.ToBase64String(digest.ComputeHash(Encoding.UTF8.GetBytes(SaveJson.Stringify(fields))));
        }

        internal static Dictionary<string,object> Encode(HullCondition s,string ship,int hull,VoyageSnapshot frame)
        {
            var lots=new List<object>();
            foreach (var lot in s.Debris)
                lots.Add(new Dictionary<string,object>{{"id",lot.Id},{"east",lot.EastMm},{"north",lot.NorthMm}});
            var fields=new Dictionary<string,object>
            {
                ["version"]=1,["ship"]=ship,["type"]=frame.Boat.ShipTypeId,["seed"]=frame.Seed,
                ["tick"]=frame.Tick,["hull"]=hull,["cargo"]=(int)frame.Boat.CargoMass,
                ["count"]=s.Count,["last"]=s.LastId,["water"]=s.Flood,["side"]=s.Side,
                ["patched"]=s.Patched,["sunk"]=s.Sunk,["speed"]=s.LastSpeed,["hit"]=s.ImpactTick,
                ["loss"]=s.NextLoss,["job"]=(int)s.Job,["finish"]=s.Finish,["target"]=s.WorkTarget ?? "",
                ["lots"]=lots
            };
            fields.Add("check",Seal(fields));
            return fields;
        }

        private static void Require(bool ok)
        {
            if (!ok) throw new InvalidDataException("船损状态与航行或资产记录不符");
        }

        internal static void Read(object raw,string revision,ShipState ship,MarketBook book,VoyageSnapshot frame)
        {
            bool active=revision.IndexOf(Marker,StringComparison.Ordinal)>=0;
            Require((raw!=null)==active && (book.HullPostingCount!=0)==active);
            if (!active) return;
            var d=raw as Dictionary<string,object>;
            Require(d!=null && frame!=null);
            SaveJson.RequireFields(d,"version","ship","type","seed","tick","hull","cargo","count","last",
                "water","side","patched","sunk","speed","hit","loss","job","finish","target","lots","check");
            int N(string key) => SaveJson.GetInt(d,key);
            long L(string key) => d[key] is long n ? n : throw new InvalidDataException(key);
            bool B(string key) => d[key] is bool b ? b : throw new InvalidDataException(key);
            string S(string key) => SaveJson.RequiredString(d,key);
            var state=new HullCondition
            {
                Count=N("count"),LastId=S("last"),Flood=N("water"),Side=N("side"),Patched=B("patched"),
                Sunk=B("sunk"),LastSpeed=N("speed"),ImpactTick=L("hit"),NextLoss=L("loss"),
                Job=(HullWork)N("job"),Finish=L("finish"),WorkTarget=S("target")
            };
            if (state.WorkTarget.Length==0) state.WorkTarget=null;
            var now=frame.Tick;
            int kg=SaveSystem.GetCargoMassKg(ship);
            Require(N("version")==1 && S("ship")==ship.Id && S("type")==ship.ShipTypeId &&
                N("seed")==frame.Seed && L("tick")==now && N("hull")==ship.Hull && N("cargo")==kg &&
                state.Count==book.HullPostingCount && state.LastId==book.LastHullId);
            var survey=state.Inspect(ship.ShipTypeId,ship.Hull,kg);
            var last=book.HullPostings[state.Count-1];
            Require(state.Sunk==survey.Sunk && state.Sunk==(last.Kind=="wreck") &&
                (!state.Sunk || ship.Hull==0 && kg==0 && state.Job==HullWork.None && !state.Patched) &&
                (!state.Patched || survey.Breached) && state.LastSpeed>=0 && state.ImpactTick>=0 &&
                state.ImpactTick<=now && (state.LastSpeed==0 || state.LastSpeed>=HullCondition.SafeSpeed) &&
                state.NextLoss>=0 && state.NextLoss<=checked(now+8*HullCondition.Steps) &&
                (state.NextLoss==0 || state.NextLoss%HullCondition.Steps==0) &&
                (!state.Unsafe(ship.HullMax,ship.Hull) || frame.Skiff==null));
            Require(ship.State.TryGetValue("tilt",out float tilt) && tilt==ListDegrees(state,ship.ShipTypeId,kg) &&
                ship.State.TryGetValue("flooding",out float water) && water==state.Flood);
            Require(Enum.IsDefined(typeof(HullWork),state.Job) && (state.Job==HullWork.None
                ? state.Finish==0 : state.Finish>now && state.Finish-now<=20*HullCondition.Steps && frame.Boat.IsAnchored));
            Require((state.WorkTarget!=null)==(state.Job==HullWork.Salvage) &&
                (state.Job!=HullWork.Patch || survey.Breached && !state.Patched) &&
                (state.Job!=HullWork.Pump || state.Flood>0 && state.Inflow(ship.HullMax,ship.Hull)==0));

            var linked=new Dictionary<string,HullPosting>(StringComparer.Ordinal);
            foreach (var record in book.HullPostings)
            {
                if (record.Kind=="salvage")
                {
                    var origin=book.FindHull(record.RecoveredFrom);
                    Require(origin!=null && record.Tick>=origin.Tick && record.Tick-origin.Tick<DriftLot.Lifetime);
                }
                if (record.ShipTypeId!=ship.ShipTypeId || now-record.Tick>=DriftLot.Lifetime) continue;
                if (record.Kind=="salvage") linked.Remove(record.RecoveredFrom);
                else if (record.LostCargo.Count>0) linked.Add(record.Id,record);
            }
            var lots=d["lots"] as List<object>;
            Require(lots!=null && lots.Count==linked.Count);
            foreach (var row in lots)
            {
                var fields=row as Dictionary<string,object>;
                Require(fields!=null);
                SaveJson.RequireFields(fields,"id","east","north");
                string id=SaveJson.RequiredString(fields,"id");
                if (!linked.TryGetValue(id,out var origin)) throw new InvalidDataException("未知落货凭证");
                int x=SaveJson.GetInt(fields,"east"), z=SaveJson.GetInt(fields,"north");
                Require(Math.Abs((long)x)<=1000000000 && Math.Abs((long)z)<=1000000000);
                state.Debris.Add(new DriftLot(id,origin.Tick,x,z,origin.LostCargo));
                linked.Remove(id);
            }
            Require(linked.Count==0 && (state.WorkTarget==null || state.Debris.Exists(l=>l.Id==state.WorkTarget)));
            var encoded=Encode(state,ship.Id,ship.Hull,frame);
            Require((string)encoded["check"]==S("check"));
            ship.Damage=state;
        }
    }
}
