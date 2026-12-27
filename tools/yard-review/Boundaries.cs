using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;
using Whalebone.Systems.Economy;

internal sealed class Boundaries
{
    static PlayerState Owner=>GameState.CurrentPlayer;
    static ShipState Ship=>GameState.CurrentShip;
    static VoyageSnapshot Site=>GameState.Voyage;
    static string Input(string name)=>Path.GetFullPath(name+".db");
    int tests;
    void Expect(bool ok,string label)
    {
        if(!ok)throw new InvalidOperationException(label);
        tests++;
        Console.WriteLine("PASS "+label);
    }
    string Clone(string source,string name)
    {
        var file=Input(name);
        File.Copy(Input(source),file);
        return file;
    }
    void Load(string file)
    {
        SaveSystem.DbPath=file;
        SaveSystem.LegacyDbPath=null;
        var preview=SaveSystem.Preview();
        if(preview.Status!=SaveStatus.Ready || !SaveSystem.LoadCurrent(preview))
            throw new InvalidOperationException("Fixture did not load: "+preview.Status);
    }
    static SaveSystem.SavedTradeHost Counter(FishingBoat boat,VoyageSnapshot pose)
        =>SaveSystem.OpenTradeHost(boat,()=>pose,()=>Goods.Town);
    static string Text(SqliteDb db,string key,string table="market_state")
        =>(string)db.Query("SELECT "+key+" AS field FROM "+table)[0]["field"];

    void Reject(string change,Action<SqliteDb> mutate)
    {
        var copy=Clone("after",change);
        using(var db=new SqliteDb(copy))
        {
            db.WriteTransaction(()=>mutate(db));
            if(!db.Query("PRAGMA integrity_check").Single().Values.Single().Equals("ok") ||
               db.Query("PRAGMA foreign_key_check").Count!=0)throw new Exception("Bad SQLite control");
        }
        SaveSystem.DbPath=copy;
        var bytes=File.ReadAllBytes(copy);
        var page=SaveSystem.Preview();
        Expect(page.Status==SaveStatus.Corrupt && !SaveSystem.LoadCurrent(page) &&
               bytes.SequenceEqual(File.ReadAllBytes(copy)),"valid SQLite rejected "+change);
    }

    void History()
    {
        using var before=new SqliteDb(Input("before"),readOnly:true);
        var oldPayload=Text(before,"state_json","ships");
        var old=SaveJson.ParseDict(oldPayload);
        var oldPose=(Dictionary<string,object>)old["voyage"];
        Load(Input("after"));
        using var after=new SqliteDb(Input("after"),readOnly:true);
        var raw=SaveJson.ParseDict(Text(after,"state_json","ships"));
        var now=(Dictionary<string,object>)raw["voyage"];
        var registers=(Dictionary<string,object>)raw["passages"];
        var trail=PassageTrail.Decode(registers,Owner.Id,Ship.Id,Site);
        var book=MarketStore.Read(after,Owner,Ship,Site,trail,out var opening);
        var yard=book.Yard;
        Expect(Owner.Money==RouteTarget.After && yard!=null && yard.MoneyBefore==RouteTarget.Before && yard.AgeDays==RouteTarget.Age && yard.Tick==RouteTarget.Tick &&
               yard.Allowance==222 && yard.Due==2778,$"day {RouteTarget.Age} depreciation from actual seed");
        Expect(yard.PassageNumber==RouteTarget.Voyages+1 && yard.PassageId==trail.PassageId(RouteTarget.Voyages+1) && trail.YardWindow(yard) &&
            yard.ThroughSequence==RouteTarget.Through && yard.PostingSequence==RouteTarget.Sequence && book.Count==RouteTarget.Through && book.PayrollCount==RouteTarget.Voyages,
            $"preparation after {RouteTarget.Through} orders and {RouteTarget.Voyages} payrolls");
        Expect(Text(before,"opening_json")==opening && !trail.AllPosesMatch("sloop") &&
               trail.AllPosesMatch("small_fishing"),"unchanged opening and all previous poses");
        var log=SaveSystem.OpenPassageLog(FishingBoat.Restore(Site.Boat),()=>Site);
        var report=log.Read();
        Expect(report!=null && report.Closed.Count==RouteTarget.Voyages && report.Closed.All(p=>p.Payment!=null && p.YardSpend==0)
            && report.Closed[^1].Payment.PaidTick==yard.Tick && report.Closed[^1].CashAfter==RouteTarget.Before &&
            report.Current.YardSpend==2778 && report.Current.CashBefore==RouteTarget.Before && report.Current.CashAfter==RouteTarget.After &&
            report.Current.TradeResult==0 && report.Current.Purchases==0,
            "same-tick final wage and upgrade are in separate passages");
        Expect((long)oldPose["tick"]==(long)now["tick"] && (long)oldPose["tick"]==yard.Tick,
            "same tick pre-delivery and post-delivery observations");
        Reject("smallPoseOnNewHull",db=>
        {
            var state=SaveJson.ParseDict(Text(db,"state_json","ships"));
            state["voyage"]=oldPose;
            db.Execute("UPDATE ships SET state_json=?",SaveJson.Stringify(state));
        });
        Reject("originalSequenceAfterPayment",db=>
        {
            db.Execute("UPDATE asset_postings SET sequence=999 WHERE sequence=?",RouteTarget.Sequence);
            db.Execute("UPDATE asset_postings SET sequence=? WHERE sequence=?",RouteTarget.Sequence,RouteTarget.Sequence-1);
            db.Execute("UPDATE asset_postings SET sequence=? WHERE sequence=999",RouteTarget.Sequence-1);
        });
        Reject("previousPassage",db=>
        {
            var town=SaveJson.ParseDict(Text(db,"town_json"));
            var proof=(Dictionary<string,object>)town["shipyardV1"];
            proof["number"]=RouteTarget.Voyages;
            proof["passage"]=trail.PassageId(RouteTarget.Voyages);
            db.Execute("UPDATE market_state SET town_json=?",SaveJson.Stringify(town));
        });
        Reject("earlierGoodsCursor",db=>
        {
            var town=SaveJson.ParseDict(Text(db,"town_json"));
            ((Dictionary<string,object>)town["shipyardV1"])["through"]=RouteTarget.Through-1;
            db.Execute("UPDATE market_state SET town_json=?",SaveJson.Stringify(town));
        });
        Reject("priorMarketAfterDelivery",db=>db.Execute(
            "UPDATE market_state SET town_json=?,revision=revision-1",Text(before,"town_json")));
        Reject("postDeliveryNativeType",db=>
        {
            db.Execute("DELETE FROM asset_postings WHERE kind='shipyard-v1'");
            var fresh=SaveJson.ParseDict(opening);
            fresh["type"]="sloop";fresh["max_hull"]=150;fresh["slots"]=120;
            db.Execute("UPDATE market_state SET opening_json=?,town_json=?,revision=revision-1",
                       SaveJson.Stringify(fresh),Text(before,"town_json"));
            db.Execute("UPDATE players SET money=?",RouteTarget.Before);
        });
    }

    void Authority()
    {
        var file=Clone("before","freshPaid");
        Load(file);
        string registry=Ship.Id,owner=Owner.Id;
        var p=Site;
        var boat=FishingBoat.Restore(p.Boat);
        var first=Counter(boat,p);
        var second=Counter(boat,p);
        var a=first.ReviewSloop();
        var b=second.ReviewSloop();
        var prior=File.ReadAllBytes(file);
        Expect(a.CanPay && b.CanPay && second.AcceptSloop(a)==DeliveryResult.ReviewAgain &&
            File.ReadAllBytes(file).SequenceEqual(prior),"foreign offer cannot authorize a second counter");
        Expect(first.AcceptSloop(a)==DeliveryResult.Applied && Ship.Id==registry && Owner.Id==owner &&
            Ship.ShipTypeId=="sloop" && Owner.Money==RouteTarget.After,"only the issuing host can commit");
        var next=File.ReadAllBytes(file);
        Expect(second.AcceptSloop(b)==DeliveryResult.Unavailable && second.ReviewSloop()==null &&
               first.AcceptSloop(a)==DeliveryResult.Unavailable && first.Read(null)==null &&
               next.SequenceEqual(File.ReadAllBytes(file)),
               "all old hosts detached despite same player and registry");
        bool refused=false;
        try{SaveSystem.SaveVoyage(p);}
        catch(Exception ex)when(ex is InvalidOperationException || ex is InvalidDataException || ex is ArgumentException)
        {refused=true;}
        Expect(refused && next.SequenceEqual(File.ReadAllBytes(file)) && Site.Boat.ShipTypeId=="sloop",
               "old physically valid snapshot cannot overwrite sloop");
        var wrong=Counter(boat,p);
        Expect(wrong.ReviewSloop()==null && wrong.Read(null)==null,"new host cannot rebind old vessel");
        var right=Counter(FishingBoat.Restore(Site.Boat),Site);
        Expect(right.ReviewSloop()?.CanPay!=true && right.Read(null)?.Hold.MaxSlots==120,
               "clean rebound uses 120 slots and cannot buy again");
        var counter=new Market(right);
        var quote=counter.Quote(TradeSide.Buy,"sugar",1);
        Expect(quote.Status==TradeStatus.Ready,"post-upgrade live quote");
        var original=counter.Execute("new_sale",quote.Quote);
        int afterCash=Owner.Money;
        var repeated=counter.Execute("new_sale",quote.Quote);
        Expect(original.Status==TradeStatus.Applied && repeated.Status==TradeStatus.Replay &&
            Owner.Money==afterCash && Ship.Cargo["sugar"]==1,"post-upgrade idempotent replay");
        Load(file);
        var final=SaveSystem.OpenPassageLog(FishingBoat.Restore(Site.Boat),()=>Site).Read();
        Expect(final.Closed.Count==RouteTarget.Voyages && final.Current.YardSpend==2778 && final.Current.Receipts.Count==1 &&
               final.Current.CashAfter==afterCash && final.Current.TradeResult==0,"same passage retains one new order and one upgrade");
    }

    void OtherWorld()
    {
        string old=Clone("before","priorHost");
        Load(old);
        var original=Counter(FishingBoat.Restore(Site.Boat),Site);
        var q=original.ReviewSloop();
        var replacement=Input("differentWorld");
        SaveSystem.DbPath=replacement;
        SaveSystem.NewGame(new NewGameParams{CaptainName="另一航线"});
        var untouched=File.ReadAllBytes(replacement);
        Expect(original.AcceptSloop(q)==DeliveryResult.Unavailable &&
               untouched.SequenceEqual(File.ReadAllBytes(replacement)) && Owner.Money==500,
               "other valid world cannot inherit an offer");
        Load(old);
        var current=Counter(FishingBoat.Restore(Site.Boat),Site);
        var offer=current.ReviewSloop();
        File.Copy(Input("after"),old,true);
        var bytes=File.ReadAllBytes(old);
        Expect(current.AcceptSloop(offer)!=DeliveryResult.Applied && bytes.SequenceEqual(File.ReadAllBytes(old)) &&
               SaveSystem.Preview().Status==SaveStatus.Ready,"valid peer delivery cannot be charged again");
        Load(old);
        Expect(Owner.Money==RouteTarget.After && Ship.ShipTypeId=="sloop","peer result recovered after explicit cold read");
    }

    internal void Run()
    {
        History();
        Authority();
        OtherWorld();
        bool safe=new Earn().CrossDay(out string cutoff);
        Expect(safe,cutoff);
        Console.WriteLine("Verified boundary cases "+tests);
    }
}
