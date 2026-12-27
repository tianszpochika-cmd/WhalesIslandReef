using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;

// Tests exercise the market transaction boundary. The synthetic vessel owner below supplies before/after
// views. It does not authorize any game action or change the live player.
internal static class HullLedgerChecks
{
    static int checks;

    static void Check(bool ok, string reason)
    {
        if (!ok) throw new Exception(reason);
        ++checks;
        Console.WriteLine("PASS "+reason);
    }

    static void Reject(Action action,string reason)
    {
        try { action(); }
        catch(Exception e) when(e is InvalidOperationException || e is InvalidDataException ||
            e is ArgumentException || e is OverflowException || e is KeyNotFoundException || e is FormatException)
        {
            Check(true,reason);
            return;
        }
        throw new Exception("Unexpected acceptance: "+reason);
    }

    static Dictionary<string,int> Hold(int sugar=0, int herbs=0, int rum=0)
    {
        var items=new Dictionary<string,int>();
        if(sugar!=0)items.Add("sugar",sugar);
        if(herbs!=0)items.Add("herbs",herbs);
        if(rum!=0)items.Add("rum",rum);
        return items;
    }

    sealed class World : IDisposable
    {
        internal readonly SqliteDb Db;
        internal readonly PlayerState Player=PlayerState.CreateNew("owner","试航");
        internal readonly ShipState Ship=ShipState.CreateNew("registry",ShipTypeSeed.Find("small_fishing"),"owner");
        internal readonly PassageTrail Trail;
        internal readonly string Opening;
        internal MarketBook Book=MarketBook.Empty();
        internal long Tick=20;
        internal int Cash=>Player.Money;

        internal World(string name,int openingSugar=0)
        {
            Db=new SqliteDb(Path.GetFullPath(name+".db"));
            Ship.Cargo=Hold(openingSugar);
            Ship.CrewIds.Add("crew");
            Player.ShipId=Ship.Id;
            Player.Money=9000;
            Db.Execute("CREATE TABLE players(id TEXT PRIMARY KEY); INSERT INTO players VALUES('owner');"+
                "CREATE TABLE ship_type_defs(id TEXT PRIMARY KEY,cargo_max INTEGER,crew_max INTEGER,"+
                "cannon_max INTEGER,hull_max INTEGER,price INTEGER)");
            foreach(var type in ShipTypeSeed.All)
                Db.Execute("INSERT INTO ship_type_defs VALUES(?,?,?,?,?,?)",type.Id,type.CargoMax,type.CrewMax,
                    type.CannonMax,type.HullMax,type.Price);
            MarketStore.Migrate(Db);
            Opening=MarketStore.MakeOpening(Player,Ship,"first");
            MarketStore.Initialize(Db,Player.Id,Opening);
            Trail=PassageTrail.Start(Player.Id,Ship.Id,"first",Ship.CrewIds.ToArray(),Site(),Array.Empty<TradeReceipt>());
        }

        internal VoyageSnapshot Site()
        {
            var port=IslandChart.Town;
            int mass=Ship.Cargo.Sum(pair=>Goods.Data[pair.Key].Kilograms*pair.Value);
            var boat=FishingBoat.AtBerth(port,Ship.ShipTypeId,mass);
            boat.Step(new WeatherClock(68,Tick,WeatherModel.Coastal).Current,new SeaSampler());
            return new VoyageSnapshot(68,Tick,boat.ExportSnapshot(),"shore",port.LandingX,port.LandingY,port.LandingZ,0);
        }

        internal MarketBook Read()=>MarketStore.Read(Db,Player,Ship,Site(),Trail,out _);

        internal PassageReport Report()
        {
            var current=Read();
            if(!current.SameJournal(Book))throw new Exception("Replay mismatch");
            var orders=PassageTrail.Ordered(Db,current);
            Trail.ValidateOrders(orders);
            return PassageTrail.Project(Trail,Opening,orders,Player.Id,"current",Ship,Cash,
                Ship.CrewIds.ToArray(),Site(),current.Yard,current.HullPostings);
        }

        internal void Trade(string id, TradeSide side, string item, int n)
        {
            var design=HullDesign.Find(Ship.ShipTypeId);
            var hold=VesselLoading.Describe(Ship.Id,design.CargoSlots,Ship.Hull,Ship.HullMax,Ship.Cargo,Ship.ShipTypeId);
            Book.Advance(MarketRulesV1.DayAt(Tick));
            var context=new TradeContext(Player.Id,Player.Id,Book.Revision,Tick,Book.Day,true,Cash,hold,Book.Town)
                .ObserveWeather(68,WeatherModel.Coastal);
            var quote=Market.PriceAt(context,side,item,n);
            var status=Market.Prepare(context,id,quote.Quote,out var post).Status;
            if(status!=TradeStatus.Ready)throw new InvalidOperationException("Trade not ready "+status);
            Db.WriteTransaction(()=>
            {
                Book.Record(post.Receipt);
                MarketStore.Write(Db,Player.Id,Book,post.Receipt);
            });
            Player.Money=post.MoneyAfter;
            Ship.Hull=post.HullAfter;
            if(post.CargoAfter==0)Ship.Cargo.Remove(item);
            else if(post.CargoAfter.HasValue)Ship.Cargo[item]=post.CargoAfter.Value;
        }

        internal void Hull(string id,string kind,int after,Dictionary<string,int> cargo,string from=null)
        {
            int funds=Cash;
            var town=Book.Town.Cash;
            var village=Book.Village.Cash;
            Db.WriteTransaction(()=>MarketStore.PostHull(Db,Book,Player,Ship,Trail,Site(),id,kind,after,cargo,from));
            if(Cash!=funds || Book.Town.Cash!=town || Book.Village.Cash!=village)
                throw new Exception("Hull transition changed cash");
            Ship.Hull=after;
            Ship.Cargo=new Dictionary<string,int>(cargo);
        }

        internal void Yard()
        {
            var receipt=MarketStore.PrepareYard(Book,Player,Ship,Trail,Site(),"new_boat");
            Db.WriteTransaction(()=>MarketStore.WriteYard(Db,Player.Id,Book,receipt));
            Player.Money=receipt.MoneyAfter;
            Ship.ShipTypeId=receipt.ToType;
            var design=HullDesign.Find(receipt.ToType);
            Ship.Hull=Ship.HullMax=design.MaxHull;
            Ship.CrewCapacity=design.CrewLimit;
        }

        internal void CloseFirst()
        {
            var crew=Ship.CrewIds.ToArray();
            var orders=PassageTrail.Ordered(Db,Book);
            var port=IslandChart.Town;
            var boat=FishingBoat.AtBerth(port,Ship.ShipTypeId,
                Ship.Cargo.Sum(pair=>Goods.Data[pair.Key].Kilograms*pair.Value));
            boat.AssignHelm(HelmSource.Player);
            boat.Command(HelmSource.Player,VesselCommand.WeighAnchor);
            var weather=new WeatherClock(68,Tick,WeatherModel.Coastal);
            var sea=new SeaSampler(false);
            while(!PassageTrail.Outside(port,boat) && weather.Tick<Tick+7000)
            {
                boat.Row(HelmSource.Player,1,0);
                boat.Step(weather.Next,sea,IslandChart.CanOccupy);
                weather.Advance();
            }
            var offshore=new VoyageSnapshot(68,weather.Tick,boat.ExportSnapshot(),"helm",-1,.51,0,90);
            if(!Trail.CanDepart(offshore))throw new Exception("No correct departure");
            Trail.Record("out","outgoing",crew,offshore,orders);
            Tick=weather.Tick+100;
            Trail.SetReturn(Site(),crew);
            var profit=Report().Current.OperatingBeforeWages;
            var preview=PayrollRulesV1.Quote(PayChoice.Wages,Trail.PassageId(1),weather.Tick,Tick,Cash,profit,crew,crew);
            var pay=new PayrollReceipt(preview,preview.Members.Select(m=>m.WithReaction(0,0,"wage")).ToArray(),
                "first_wage",Tick,Book.Count);
            Db.WriteTransaction(()=>MarketStore.WritePayroll(Db,Player.Id,Book,pay));
            Trail.Record("first_wage","closed",crew,Site(),orders,pay);
            Player.Money=pay.MoneyAfter;
        }

        internal void Corrupt(string field,Action<Dictionary<string,object>> change)
        {
            Db.Execute("SAVEPOINT only_copy");
            try
            {
                var raw=SaveJson.ParseDict((string)Db.Query("SELECT town_json FROM market_state")[0]["town_json"]);
                change(raw);
                Db.Execute("UPDATE market_state SET town_json=?",SaveJson.Stringify(raw));
                Reject(()=>Read(),"reject modified "+field);
            }
            finally { Db.Execute("ROLLBACK TO only_copy; RELEASE only_copy"); }
        }

        public void Dispose()=>Db.Dispose();
    }

    static void Cost()
    {
        using var w=new World("cost");
        Check(w.Report().Current.HullEvents==0 && w.Book.LastHullId==null,"old opening with no hull entries");
        w.Trade("one",TradeSide.Buy,"sugar",10);
        Check(w.Cash==8861,"original purchase includes tax");
        var copy=Hold(9);
        w.Hull("lost","overboard",60,copy);
        copy["sugar"]=999;
        var first=w.Report().Current;
        Check(first.HullEvents==1 && first.LostCargoCost==13 && first.RemainingCost==126 &&
            first.TradeResult==-13 && first.CashChange==-139,"one loss allocated by FIFO without another debit");
        Check(w.Book.HullPostings[0].CargoAfter["sugar"]==9 && w.Book.HullPostings[0].LostCargo["sugar"]==1,
            "immutable manifest and recovered source");
        w.Hull("collision","impact",58,Hold(9));
        w.Trade("fix",TradeSide.Repair,"hull",2);
        Check(w.Ship.Hull==60 && w.Report().Current.Repairs==7,"impact then repair reaches prior limit");
        w.Hull("found","salvage",60,Hold(10),"lost");
        Check(w.Report().Current.TradeResult==-20 && w.Report().Current.SalvagedUnits==1,
            "salvage does not mint operating profit");
        w.Trade("sold",TradeSide.Sell,"sugar",10);
        var total=w.Report().Current;
        Check(total.CostOfKnownSales==126 && total.LostCargoCost==13 && total.RemainingCost==0 &&
              total.UnitsWithoutCost==1 && total.TradeResult==null && total.CashAfter==w.Cash,
              "recovered package remains unknown on resale");
        Check(PayrollRulesV1.Quote(PayChoice.Share,"p",1,5,w.Cash,total.OperatingBeforeWages,
              new[]{"one"},new[]{"one"}).Status==PassageStatus.MissingCost,"unpriced resale cannot earn share");
        Check(w.Book.Count==3 && w.Book.HullPostingCount==3 && w.Book.PostingCount==6 &&
              w.Book.LastHullId=="found","asset cursor independent from order count");
        Reject(()=>w.Hull("again","salvage",60,Hold(1),"lost"),"cannot recover again after sale");
    }

    static void Wreck()
    {
        using var w=new World("wreck");
        w.Trade("one",TradeSide.Buy,"sugar",10);
        w.Trade("two",TradeSide.Buy,"herbs",4);
        int basis=9000-w.Cash;
        w.Hull("sunk","wreck",0,Hold());
        Check(w.Book.AwaitingTow && w.Report().Current.LostCargoCost==basis,"wreck clears all cargo and recognizes cost");
        Reject(()=>w.Hull("repeat","wreck",0,Hold()),"duplicate wreck while awaiting tow");
        Reject(()=>w.Hull("skip","salvage",0,Hold(10,4),"sunk"),"salvage cannot precede tow");
        Reject(()=>w.Hull("grant","tow",1,Hold()),"tow cannot repair");
        Reject(()=>w.Hull("gift","tow",0,Hold(1)),"tow cannot grant cargo");
        Reject(()=>w.Trade("early",TradeSide.Repair,"hull",2),"no repair before tow");
        w.Hull("rescue","tow",0,Hold());
        Check(!w.Book.AwaitingTow && w.Ship.Hull==0 && w.Cash==9000-basis,"tow without cargo money or hull");
        Reject(()=>w.Hull("tow2","tow",0,Hold()),"tow cannot repeat");
        Reject(()=>w.Hull("partial","salvage",0,Hold(10),"sunk"),"partial wreck cargo rejected");
        w.Trade("repair",TradeSide.Repair,"hull",60);
        w.Trade("bulk",TradeSide.Buy,"rum",17);
        Reject(()=>w.Hull("overflow","salvage",60,Hold(10,4,17),"sunk"),"salvage cannot overload current hull");
        w.Trade("clear",TradeSide.Sell,"rum",17);
        w.Hull("all","salvage",60,Hold(10,4),"sunk");
        w.Hull("again","wreck",0,Hold());
        w.Hull("home","tow",0,Hold());
        var final=w.Report().Current;
        Check(final.LostCargoCost==basis && final.LostUnits==28 && final.UnknownLostUnits==14 &&
            final.SalvagedUnits==14 && final.TradeResult==null,"repeated loss does not charge original cost twice");
        w.Hull("empty","wreck",0,Hold());
        w.Hull("home2","tow",0,Hold());
        Reject(()=>w.Hull("nothing","salvage",0,Hold(),"empty"),"empty wreck has nothing to recover");
        Check(w.Report().Current.HullEvents==7,"zero hull empty wreck replay");
    }

    static void Rules()
    {
        using var w=new World("rules",2);
        w.Trade("purchased",TradeSide.Buy,"sugar",10);
        Reject(()=>w.Hull("a","impact",60,Hold(12)),"no unchanged impact");
        Reject(()=>w.Hull("b","impact",61,Hold(12)),"no repair as impact");
        Reject(()=>w.Hull("c","impact",-1,Hold(12)),"negative damage result");
        Reject(()=>w.Hull("d","impact",58,Hold(11)),"cannot smuggle cargo with impact");
        Reject(()=>w.Hull("e","overboard",60,Hold(10)),"cannot lose two at once");
        Reject(()=>w.Hull("f","overboard",59,Hold(11)),"cannot combine impact and overboard");
        Reject(()=>w.Hull("g","overboard",60,Hold(11,1)),"no substitution at loss");
        Reject(()=>w.Hull("h","wreck",0,Hold(1)),"no retained cargo on wreck");
        Reject(()=>w.Hull("i","salvage",60,Hold(13),"missing"),"cannot invent salvage source");
        Reject(()=>w.Hull("j","impact",58,Hold(12),"wrong"),"source only valid for salvage");
        Reject(()=>w.Hull("k","other",58,Hold(12)),"unknown kind rejected");
        Reject(()=>w.Hull("purchased","overboard",60,Hold(11)),"no reused trade id");
        w.Hull("old","overboard",60,Hold(11));
        Reject(()=>w.Hull("old","overboard",60,Hold(10)),"duplicate loss id rejected");
        w.Hull("another","overboard",60,Hold(10));
        w.Hull("first_paid","overboard",60,Hold(9));
        Check(w.Report().Current.LostCargoCost==13 && w.Report().Current.UnknownLostUnits==2,
              "opening unknown goods lost before known purchase");
        w.Hull("broken","impact",0,Hold(9));
        Check(w.Report().Current.LostUnits==3 && w.Ship.Hull==0,"zero hull allowed before sinking");
        w.Hull("sunk","wreck",0,Hold());
        w.Hull("towed","tow",0,Hold());
        w.Hull("recover","salvage",0,Hold(1),"first_paid");
        Check(w.Report().Current.SalvagedUnits==1,"separate earlier source still redeemable once");
    }

    static void Across()
    {
        using var w=new World("passage");
        w.Trade("first",TradeSide.Buy,"sugar",10);
        w.Hull("a","overboard",60,Hold(9));
        w.CloseFirst();
        int paid=w.Cash;
        w.Hull("b","impact",45,Hold(9));
        w.Yard();
        Check(w.Ship.ShipTypeId=="sloop" && w.Cash==paid-2832,"damage then exchange uses actual durability");
        Reject(()=>w.Hull("old_salvage","salvage",150,Hold(10),"a"),"wrong type salvage after exchange");
        w.Hull("c","impact",140,Hold(9));
        w.Trade("fix_new",TradeSide.Repair,"hull",10);
        w.Hull("d","overboard",150,Hold(8));
        var report=w.Report();
        Check(report.Closed.Count==1 && report.Closed[0].HullEvents==1 &&
              report.Closed[0].LostCargoCost==13 && report.Closed[0].Payment.MoneyAfter==paid,
              "old payroll retained with loss");
        Check(report.Current.HullEvents==3 && report.Current.YardSpend==2832 &&
              report.Current.LostCargoCost==14 && report.Current.CashBefore==paid &&
              report.Current.CashAfter==w.Cash && report.Current.RemainingCost==112,
              "new passage same-tick damage, yard and sloop inventory");
        Check(w.Book.HullPostings[1].ShipTypeId=="small_fishing" && w.Book.HullPostings[2].ShipTypeId=="sloop",
            "active hull switches only at the exchange");
        foreach(var field in new[]{"id","kind","owner","ship","type","passage","number","through","sequence",
                "revision","tick","hullBefore","hullAfter","cargoBefore","cargoAfter","recoveredFrom","seal"})
        {
            w.Corrupt(field,data=>
            {
                var row=(Dictionary<string,object>)((List<object>)data["hullV1"])[2];
                if(row[field] is long v)row[field]=v+1;
                else if(row[field] is Dictionary<string,object> cargo)cargo["sugar"]=10;
                else row[field]="changed";
            });
        }
        w.Corrupt("missing ledger",data=>data.Remove("hullV1"));
        w.Corrupt("missing last",data=>((List<object>)data["hullV1"]).RemoveAt(3));
        w.Corrupt("duplicate",data=>{var rows=(List<object>)data["hullV1"];rows.Add(rows[0]);});
        w.Corrupt("out of order",data=>((List<object>)data["hullV1"]).Reverse());
        Check(w.Report().Current.HullEvents==3,"positive control after isolated negatives");
    }

    public static int Main()
    {
        if(!File.Exists(".hull-lab"))return 2;
        try
        {
            Cost();
            Wreck();
            Rules();
            Across();
            Console.WriteLine("Checks passed "+checks);
            return 0;
        }
        catch(Exception e){Console.WriteLine(e);return 1;}
    }
}
