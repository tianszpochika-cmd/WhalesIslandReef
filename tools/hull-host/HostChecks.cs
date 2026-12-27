using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;

internal sealed class HostChecks
{
    static int count;
    static readonly IslandSite Port=IslandChart.Town;
    static PlayerState Captain=>GameState.CurrentPlayer;
    static ShipState Ship=>GameState.CurrentShip;
    FishingBoat boat;
    WeatherClock clock;
    SaveSystem.SavedHullHost hull;
    SaveSystem.SavedTradeHost counter;
    SaveSystem.SavedPassageLog log;
    bool steering;
    readonly SeaSampler water=new SeaSampler();
    string name;
    int lost;
    bool exerciseRollback;

    static void Check(bool condition,string text)
    {
        if(!condition) throw new Exception("FAIL "+text);
        count++;
        Console.WriteLine("PASS "+text);
    }

    VoyageSnapshot Frame()
    {
        double y=boat.ShipTypeId=="sloop"?1.1:.51;
        return new VoyageSnapshot(clock.Seed,clock.Tick,boat.ExportSnapshot(),steering?"helm":"shore",
            steering?-1.1:Port.LandingX,steering?y:Port.LandingY,steering?0:Port.LandingZ,steering?90:0);
    }

    void Bind(bool first=false)
    {
        var site=GameState.Voyage;
        steering=site?.Mode=="helm";
        boat=site==null?FishingBoat.AtBerth(Port,"small_fishing"):FishingBoat.Restore(site.Boat);
        clock=new WeatherClock(68,site?.Tick??0,Ship.Climate);
        hull=SaveSystem.OpenHullHost(boat,clock,Frame);
        log=SaveSystem.OpenPassageLog(boat,Frame);
        counter=SaveSystem.OpenTradeHost(boat,Frame,()=>!steering && IslandChart.MooredAt(boat)==Port?Port.Id:null);
        if(first)
        {
            Step();
            Check(log.Observe()==PassageStatus.Registered,"registered");
        }
    }

    void Load(string message)
    {
        var p=SaveSystem.Preview();
        Check(p.Status==SaveStatus.Ready && SaveSystem.LoadCurrent(p),message+" "+p.Status);
        Bind();
    }

    void Open(string filename)
    {
        name=filename;
        SaveSystem.DbPath=Path.GetFullPath(name+".db");
        SaveSystem.LegacyDbPath=null;
        if(File.Exists(SaveSystem.DbPath))throw new IOException("fresh test required");
        SaveSystem.NewGame(new NewGameParams{CaptainName="损管试航"});
        // Independent v2 test opening before the first registration or posting.
        using(var db=new SqliteDb(SaveSystem.DbPath))
            db.Execute("DROP TABLE asset_postings;DROP TABLE trade_receipts;DROP TABLE market_state;"+
                "PRAGMA user_version=2;UPDATE players SET money=9000");
        GameState.Reset();
        SaveSystem.UpgradeAndLoad(SaveSystem.Preview());
        Bind(true);
    }

    HullNotice Step(bool impact=false)
    {
        string type=boat.ShipTypeId;
        // The independent collision fixture denies a physical move only after the current hull
        // has really accelerated under the weather clock. No injected damage or cargo quantities.
        var result=boat.Step(clock.Next,water,(x,z,h)=>!impact && IslandChart.CanOccupy(type,x,z,h));
        if(result==VesselStepResult.InvalidEnvironment || result==VesselStepResult.OutOfSequence)
            throw new Exception("unusable physical step "+result);
        clock.Advance();
        var status=hull.Step();
        if(status==HullNotice.Retry && exerciseRollback)
        {
            exerciseRollback=false;
            long at=clock.Tick;
            Check(hull.NeedsRetry && Ship.Cargo["sugar"]==10 && boat.CargoMass==180,
                "failed overboard write did not publish cargo or mass");
            using(var db=new SqliteDb(SaveSystem.DbPath))
            {
                Check((long)db.Query("SELECT count(*) AS n FROM asset_postings WHERE kind='hull-v1'")[0]["n"]==1,
                    "failed overboard write left only initial impact");
                db.Execute("DROP TRIGGER block_loss");
            }
            Check(SaveSystem.Preview().Status==SaveStatus.Ready,"former snapshot still valid");
            status=hull.Retry();
            Check(status==HullNotice.Lost && clock.Tick==at && !hull.NeedsRetry &&
                  Ship.Cargo["sugar"]==9 && boat.CargoMass==162,"retry accepted just one loss on original step");
            Check(hull.Retry()==HullNotice.Refused,"repeated retry without pending work rejected");
        }
        if(status==HullNotice.Refused || status==HullNotice.Retry || status==HullNotice.Reload)
            throw new Exception("host "+status+" tick="+clock.Tick+" hull="+Ship.Hull+" water="+hull.FloodKg);
        if(status==HullNotice.Lost) ++lost;
        return status;
    }

    void Trade(string id,TradeSide side,string item,int quantity)
    {
        var market=new Market(counter);
        var price=market.Quote(side,item,quantity);
        Check(price.Status==TradeStatus.Ready,"quote "+id+" "+price.Status);
        var sale=market.Execute(id,price.Quote);
        Check(sale.Status==TradeStatus.Applied,"commit "+id+" "+sale.Status);
    }

    void Upgrade()
    {
        var quote=counter.ReviewSloop();
        var original=Ship.Id;
        int cash=Captain.Money;
        Check(quote?.CanPay==true && counter.AcceptSloop(quote)==DeliveryResult.Applied,
              "purchase sloop "+quote?.Status);
        Check(Ship.Id==original && Ship.ShipTypeId=="sloop" && Captain.Money==cash-quote.Price.Due,
              "unchanged registry and true payment");
        Load("new ship saved");
    }

    void SailToBarrier()
    {
        steering=true;
        boat.AssignHelm(HelmSource.Player);
        boat.Command(HelmSource.Player,VesselCommand.WeighAnchor);
        boat.Command(HelmSource.Player,VesselCommand.Sail,1);
        long limit=clock.Tick+35000;
        bool away=false;
        while(clock.Tick<limit)
        {
            var outcome=Step(away && boat.Speed>3.12);
            if(!away && log.OutsideHarbor(Port.Id))
            {
                Check(log.Observe()==PassageStatus.Departed,"outside harbor");
                away=true;
            }
            if(outcome==HullNotice.Breach)
            {
                Check(away && Ship.Hull==0 && boat.ImpactMillimetresPerSecond>=3050,
                    "impact at "+clock.Tick+" speed="+boat.ImpactMillimetresPerSecond);
                boat.Command(HelmSource.Player,VesselCommand.Sail,0);
                Check(boat.Command(HelmSource.Player,VesselCommand.DropAnchor)==VesselCommandResult.Applied,
                    "anchor after impact");
                return;
            }
        }
        throw new Exception("failed to reach barrier; speed "+boat.Speed+" pos "+boat.X+"/"+boat.Z);
    }

    void Wreck(bool original=false)
    {
        Open(original ? "first-hull-loss" : "exchange-wreck");
        Trade("loaded",TradeSide.Buy,"sugar",10);
        if(!original)Upgrade();
        var withMoney=Captain.Money;
        SailToBarrier();
        long deadline=clock.Tick+60000;
        while(!hull.Sunk && clock.Tick<deadline)Step();
        Check(hull.Sunk && Ship.Cargo.Count==0 && boat.CargoMass==0 && Ship.Hull==0 &&
              Captain.Money==withMoney,"wreck records complete loss "+lost+" single drops");
        Load("sunk state cold read");
        Check(hull.Sunk,"sunk after restart");
        var report=log.Read()?.Current;
        Check(report?.YardSpend==(original?0:2775) && report.LostUnits==10 && report.LostCargoCost==139 &&
              report.CashAfter==withMoney && report.KnownTradeResult==-139 &&
              report.HullEvents==lost+2,"one FIFO loss and no second cash charge");
        var notice=hull.RequestTow();
        Check(notice==HullNotice.Towed,"towed "+notice);
        Load("towed cold read");
        Check(!hull.Sunk && hull.FloodKg==0 && Ship.Hull==0 && Ship.Cargo.Count==0 &&
              IslandChart.MooredAt(boat)==Port && Captain.Money==withMoney,"home after tow");
        if(steering)
        {
            var result=log.Observe();
            Check(result==PassageStatus.Returned || result==PassageStatus.Unchanged,"return after tow "+result);
            steering=false;
            boat.AssignHelm(HelmSource.None);
        }
        if(original)Trade("refit1",TradeSide.Repair,"hull",60);
        else
        {
            Trade("refit1",TradeSide.Repair,"hull",75);
            Trade("refit2",TradeSide.Repair,"hull",75);
        }
        Check(Ship.Hull==Ship.HullMax,"paid repair to true maximum");
        var ready=log.Read();
        Check(ready.Current.LostCargoCost==139 && ready.Current.HullEvents==lost+3 &&
              ready.Current.TradeResult==-139-ready.Current.Repairs,"damage accounting after repair");
        var payroll=log.Confirm("return",ready,PayChoice.Wages);
        Check(payroll==PassageStatus.Confirmed,"payroll after tow "+payroll);
        Load("closed voyage after tow");
        Check(log.Read().Closed.Single().LostCargoCost==139 &&
              log.Read().Current.LostCargoCost==0,"no double impairment in new passage");
        if(original)
        {
            Upgrade();
            Check(log.Read().Current.YardSpend==2775 && log.Read().Closed[0].LostCargoCost==139,
                  "old casualty plus settled payroll survive upgrade");
            Trade("second_purchase",TradeSide.Buy,"sugar",4);
            SailToBarrier();
            Load("new vessel damage after prior wreck");
            var record=log.Read();
            Check(Ship.ShipTypeId=="sloop" && Ship.Hull==0 && record.Current.HullEvents==1 &&
                  record.Closed[0].LostCargoCost==139 && record.Current.YardSpend==2775,
                  "new damage assigned to second voyage and sloop");
        }
    }

    void Rescue()
    {
        Open("salvage");
        Trade("loaded",TradeSide.Buy,"sugar",10);
        Upgrade();
        var balance=Captain.Money;
        SailToBarrier();
        using(var db=new SqliteDb(SaveSystem.DbPath))
            db.Execute("CREATE TRIGGER block_loss BEFORE INSERT ON ships WHEN "+
                "(SELECT COUNT(*) FROM asset_postings WHERE kind='hull-v1')=2 "+
                "BEGIN SELECT RAISE(ABORT,'simulated loss failure'); END;");
        exerciseRollback=true;
        long bound=clock.Tick+40000;
        while(!hull.Sunk && lost==0 && clock.Tick<bound)Step();
        Check(!exerciseRollback && lost==1 && !hull.Sunk && Ship.Cargo["sugar"]==9,"one package overboard before intervention");
        var status=hull.StartWork(HullWork.Patch);
        Check(status==HullNotice.Working,"working on patch "+status);
        while(hull.Busy && !hull.Sunk && clock.Tick<bound)Step();
        Check(!hull.Sunk && !hull.Busy,"breach patched");
        status=hull.StartWork(HullWork.Pump);
        Check(status==HullNotice.Working,"pumping "+status);
        while(hull.Busy && !hull.Sunk && clock.Tick<bound)Step();
        Check(!hull.Unsafe && hull.FloodKg==0,"safe after pumping");
        Load("cold read while salvage possible");
        int originalLoss=lost;
        var before=log.Read().Current;
        Check(before.LostCargoCost==139L*lost/10 && before.LostUnits==lost,
              "exact FIFO charge for "+lost+" packages");
        for(int i=0;i<originalLoss;i++)
        {
            status=hull.StartWork(HullWork.Salvage);
            Check(status==HullNotice.Working,"salvage work begun "+status);
            while(hull.Busy && clock.Tick<bound)Step();
            Check(!hull.Busy && Captain.Money==balance,"no funding created by dive");
        }
        Check(hull.StartWork(HullWork.Salvage)==HullNotice.Refused,"cannot collect a second time");
        Load("cold read after recovery");
        var result=log.Read().Current;
        Check(Ship.Cargo["sugar"]==10 && boat.CargoMass==180 && result.SalvagedUnits==lost &&
              result.LostCargoCost==before.LostCargoCost && result.KnownTradeResult==-result.LostCargoCost &&
              result.HullEvents==1+2*lost && result.TradeCashChange==-139 && result.CashAfter==balance,
              "rescue restores exact weight without crediting lost costs");
    }

    public static int Main()
    {
        if(!File.Exists(".hull-lab"))return 2;
        try
        {
            new HostChecks().Wreck();
            new HostChecks().Rescue();
            new HostChecks().Wreck(true);
            Console.WriteLine("Host checks passed "+count);
            return 0;
        }
        catch(Exception e){Console.WriteLine(e);return 1;}
    }
}

