using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;

// Ground truth comes from the market opening, not from the current purse.
// Use the real v2 upgrade, v3 port, weather, clocks and transaction code on synthetic worlds only.
internal sealed partial class RefitBookChecks
{
    private static int checks;
    private static PlayerState Player => GameState.CurrentPlayer;
    private static ShipState Ship => GameState.CurrentShip;
    private static IslandSite Town => IslandChart.Town;
    private string file;
    private FishingBoat boat;
    private WeatherClock clock;
    private SaveSystem.SavedTradeHost counter;
    private SaveSystem.SavedPassageLog log;
    private SaveSystem.SavedHullHost damage;
    private bool atHelm;
    private readonly SeaSampler sea = new SeaSampler();

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException("Failure: " + message);
        Console.WriteLine("PASS " + message);
        checks++;
    }

    private void Sql(string script)
    {
        using var db = new SqliteDb(file);
        db.Execute(script);
    }

    private long Rows()
    {
        using var db = new SqliteDb(file, readOnly:true);
        return (long)db.Query("SELECT count(*) AS n FROM asset_postings WHERE kind='refit-v1'").Single()["n"];
    }

    private VoyageSnapshot Frame()
    {
        return atHelm
            ? new VoyageSnapshot(clock.Seed,clock.Tick,boat.ExportSnapshot(),"helm",-1.1,
                Ship.ShipTypeId == "sloop" ? 1.2 : .51,0,90)
            : new VoyageSnapshot(clock.Seed,clock.Tick,boat.ExportSnapshot(),"shore",Town.LandingX,Town.LandingY,Town.LandingZ,0);
    }

    private void Bind()
    {
        var saved = GameState.Voyage;
        atHelm = saved?.Mode == "helm";
        boat = saved == null ? FishingBoat.AtBerth(Town,Ship.ShipTypeId) : FishingBoat.Restore(saved.Boat);
        clock = new WeatherClock(68,saved?.Tick ?? 1,Ship.Climate);
        if (saved == null) boat.Step(clock.Current,sea);
        damage = SaveSystem.OpenHullHost(boat,clock,Frame);
        log = SaveSystem.OpenPassageLog(boat,Frame);
        counter = SaveSystem.OpenTradeHost(boat,Frame,()=>atHelm ? null : Goods.Town);
        if (saved == null) Check(log.Observe()==PassageStatus.Registered,"registered " + Path.GetFileName(file));
    }

    private void Setup(string name, int opening=12000, bool emptySlots=false)
    {
        file=Path.GetFullPath(name+".db");
        if (File.Exists(file) || !File.Exists(".refit-book")) throw new IOException("fresh lab required");
        GameState.Reset();
        SaveSystem.DbPath=file;
        SaveSystem.LegacyDbPath=null;
        if (SaveSystem.ResolveDbPath()!=file) throw new IOException("test save binding");
        SaveSystem.NewGame(new NewGameParams { CaptainName="改装核账" });
        if (opening!=500 || emptySlots)
        {
            Sql("DROP TABLE asset_postings; DROP TABLE trade_receipts; DROP TABLE market_state;"+
                "PRAGMA user_version=2; UPDATE players SET money="+opening+";"+
                (emptySlots ? "UPDATE ships SET upgrades_json='{}';" : ""));
            GameState.Reset();
            var preview=SaveSystem.Preview();
            Check(preview.RequiresUpgrade && SaveSystem.UpgradeAndLoad(preview).Succeeded,"synthetic v2 upgrade");
        }
        Bind();
        Check(Player.Money==opening && Ship.Installed==TrialRefit.None,"original opening");
    }

    private void Reload()
    {
        string id=Ship.Id;
        int balance=Player.Money;
        var slot=Ship.Installed;
        GameState.Reset();
        Check(SaveSystem.LoadCurrent(SaveSystem.Preview()),"full v3 cold read");
        Check(Ship.Id==id && Ship.Installed==slot && Player.Money==balance,"registration, refit and wallet preserved");
        Bind();
    }

    private void Fit(TrialRefit item,int cost)
    {
        var previous=Ship.Installed;
        var amount=Player.Money;
        long count=Rows();
        var old=counter;
        var order=old.ReviewRefit(item,true);
        Check(order!=null && order.Available && order.Before==previous && order.After==item &&
            order.Charge==cost && order.Remaining==amount-cost,"authorized " + item+" cost "+cost);
        Check(old.AcceptRefit(order)==DeliveryResult.Applied,"applied once " + item);
        Check(Ship.Installed==item && Player.Money==amount-cost && Rows()==count+1,"correct posting " + item);
        Check(old.AcceptRefit(order)==DeliveryResult.Unavailable && Rows()==count+1,"stale host cannot debit again");
        Reload();
        Check(boat.Fitted==item,"rebound actual vessel");
    }

    private void Swap()
    {
        int balance=Player.Money;
        var offer=counter.ReviewSloop();
        Check(offer?.CanPay==true && offer.Price.Due==2775,"eligible trade-in");
        Check(counter.AcceptSloop(offer)==DeliveryResult.Applied,"exchange committed");
        Check(Ship.ShipTypeId=="sloop" && Ship.Installed==TrialRefit.None &&
            Player.Money==balance-2775,"trade-in takes old equipment");
        Reload();
    }

    private void Trade(TradeSide side,string id,string item,int n)
    {
        var market=new Market(counter);
        var q=market.Quote(side,item,n);
        Check(q.Status==TradeStatus.Ready,"quote "+id+" "+q.Status);
        int before=Player.Money;
        Check(market.Execute(id,q.Quote).Status==TradeStatus.Applied &&
            Player.Money==before+q.Quote.Delta,"actual settlement "+id);
    }

    private void Budget()
    {
        Setup("starter",500);
        Check(counter.ReviewRefit(TrialRefit.CargoRacks,true)==null &&
            counter.ReviewRefit(TrialRefit.Sailcloth,true)==null,"fishing only accepts pump");
        Fit(TrialRefit.BilgePump,36);
        var view=log.Read().Current;
        Check(view.RefitSpend==36 && view.YardSpend==0 && view.CashAfter==464 &&
            view.TradeCashChange==0 && view.TradeResult==0 && view.OperatingBeforeWages==0,
            "refit is not a trading loss");
        var take=counter.ReviewRefit(TrialRefit.BilgePump,true);
        Check(take?.Available==false,"second pump cannot stack");
        Fit(TrialRefit.None,0);
        Check(Player.Money==464 && log.Read().Current.RefitSpend==36,"removal has no refund");
        Setup("low",35,true);
        var offer=counter.ReviewRefit(TrialRefit.BilgePump,true);
        Check(offer!=null && !offer.Available && offer.Remaining==-1 &&
            counter.AcceptRefit(offer)==DeliveryResult.CannotPay && Rows()==0,"insufficient funds");
        Setup("exact",36,true);
        Check(Ship.Upgrades.Count==0,"empty upgrade dictionary retained");
        Fit(TrialRefit.BilgePump,36);
        Fit(TrialRefit.None,0);
        Check(Player.Money==0 && !counter.ReviewRefit(TrialRefit.BilgePump,true).Available,
            "exact funds, zero-cost removal");
    }

    private void Stowage()
    {
        Setup("capacity");
        Fit(TrialRefit.BilgePump,36);
        Swap();
        Fit(TrialRefit.Sailcloth,360);
        Check(!counter.ReviewRefit(TrialRefit.CargoRacks,true).Available,"cannot switch occupied slot directly");
        Fit(TrialRefit.None,0);
        Fit(TrialRefit.CargoRacks,360);
        var capital=log.Read().Current;
        Check(capital.RefitSpend==756 && capital.YardSpend==2775 && capital.CashAfter==8469 &&
            capital.TradeCashChange==0 && capital.Receipts.Count==0,"same-tick order retained across exchange");
        Trade(TradeSide.Buy,"stock_a","rum",38);
        Trade(TradeSide.Buy,"stock_b","sugar",42);
        Trade(TradeSide.Buy,"stock_c","tobacco",14);
        Reload();
        int used,kg;
        var hold=counter.Read(null).Hold;
        Check(hold.MaxSlots==132 && hold.MaxKilograms==9000 && hold.TryGetUsage(out used,out kg) &&
            used==132 && kg==1794 && boat.CargoMass==kg,"132 occupied, real cargo mass, 9 t limit unchanged");
        var overflow=new Market(counter);
        var offer=overflow.Quote(TradeSide.Buy,"tobacco",1);
        Check(offer.Status==TradeStatus.Capacity || (offer.Status==TradeStatus.Ready &&
            overflow.Execute("too_many",offer.Quote).Status==TradeStatus.Capacity),"133rd slot refused");
        int balance=Player.Money;
        var attempted=counter.ReviewRefit(TrialRefit.None,true);
        Check(attempted.Status==YardStatus.CargoSlots && counter.AcceptRefit(attempted)==DeliveryResult.CannotPay &&
            Player.Money==balance && Rows()==4,"loaded rack removal refused");
        Trade(TradeSide.Sell,"unload","tobacco",12);
        Fit(TrialRefit.None,0);
        var report=log.Read().Current;
        Check(counter.Read(null).Hold.MaxSlots==120 && report.Receipts.Count==4 &&
            report.RefitSpend==756 && report.YardSpend==2775 && report.CashAfter==Player.Money,
            "132-slot historical trades replay after 120-slot downgrade");
        Check(report.Purchases==report.CostOfKnownSales+report.RemainingCost &&
            report.TradeCashChange==report.Sales-report.Purchases,"FIFO and capital stay separate");
        Fit(TrialRefit.CargoRacks,360);
        Trade(TradeSide.Buy,"restock","tobacco",12);
        Reload();
        Check(Ship.Cargo["tobacco"]==14 && log.Read().Current.RefitSpend==1116,
            "reinstalled racks charge once and refill");
    }
    private HullNotice Step(bool obstacle=false)
    {
        string type=boat.ShipTypeId;
        var sailing=boat.Step(clock.Next,sea,(x,z,h)=>!obstacle && IslandChart.CanOccupy(type,x,z,h));
        clock.Advance();
        if (sailing==VesselStepResult.InvalidEnvironment || sailing==VesselStepResult.OutOfSequence)
            throw new InvalidOperationException("Physical clock failed " + sailing);
        var status=damage.Step();
        if (status==HullNotice.Refused || status==HullNotice.Reload || status==HullNotice.Retry)
            throw new InvalidOperationException("Boat host refused "+clock.Tick+" "+status+" kg="+boat.CargoMass);
        return status;
    }

    private void StartSailing()
    {
        atHelm=true;
        boat.AssignHelm(HelmSource.Player);
        boat.Command(HelmSource.Player,VesselCommand.WeighAnchor);
        boat.Command(HelmSource.Player,VesselCommand.Sail,1);
    }

    private void Crash()
    {
        StartSailing();
        bool away=false;
        for (int i=0; i<35000; i++)
        {
            var status=Step(away && boat.Speed>=3.12);
            if (!away && log.OutsideHarbor(Town.Id))
            {
                Check(log.Observe()==PassageStatus.Departed,"recorded real departure before test obstacle");
                away=true;
            }
            if (status!=HullNotice.Breach) continue;
            Check(away && Ship.Hull==0 && boat.ImpactMillimetresPerSecond>=3100,
                "actual impact "+clock.Tick+" "+boat.ShipTypeId+" at "+boat.X+","+boat.Z);
            boat.Command(HelmSource.Player,VesselCommand.Sail,0);
            Check(boat.Command(HelmSource.Player,VesselCommand.DropAnchor)==VesselCommandResult.Applied,
                "anchored after impact");
            return;
        }
        throw new Exception("No breach");
    }

    private void Work(HullWork action)
    {
        Check(damage.StartWork(action)==HullNotice.Working,"started "+action);
        long until=clock.Tick+1200;
        while(damage.Busy && !damage.Sunk && clock.Tick<until) Step();
        Check(!damage.Busy && !damage.Sunk,"completed "+action);
    }

    private void ReturnHome()
    {
        // Use only the live ship controls. Lead the lateral correction while reversing at low speed.
        double tx=Town.MoorX(boat.ShipTypeId), tz=Town.MoorZ(boat.ShipTypeId);
        boat.Command(HelmSource.Player,VesselCommand.WeighAnchor);
        long end=clock.Tick+120000;
        while(clock.Tick<end)
        {
            double dx=boat.X-tx, dz=tz-boat.Z;
            if (dx*dx+dz*dz<.23*.23 && boat.Speed<.70 && Math.Abs(boat.Heading-90)<7) break;
            double correction=Math.Atan2(dz-boat.VelocityNorth*13,Math.Max(6,Math.Min(18,dx-4)))*180/Math.PI;
            double aim=90+Math.Clamp(correction,-18,18);
            double turn=(aim-boat.Heading-boat.YawRate*.75)/13;
            boat.Command(HelmSource.Player,VesselCommand.Rudder,-Math.Clamp(turn,-1,1));
            if (boat.Speed<=1.2) boat.Row(HelmSource.Player,Math.Clamp((boat.Speed-.54)*10,-1,1),0);
            Step();
        }
        boat.Command(HelmSource.Player,VesselCommand.DropAnchor);
        Check(IslandChart.MooredAt(boat)==Town,"return to legal berth "+clock.Tick+" "+boat.X+","+boat.Z);
    }

    private void Ashore()
    {
        Check(log.Observe()==PassageStatus.Returned,"return recorded");
        atHelm=false;
        boat.AssignHelm(HelmSource.None);
    }

    private void RackDamage()
    {
        int money=Player.Money;
        Crash();
        long deadline=clock.Tick+30000;
        while(!damage.Sunk && clock.Tick<deadline && damage.Read().Units==0) Step();
        Check(!damage.Sunk && damage.Read().Units==1 && Ship.Cargo["rum"]==37,
            "first unit slid off the rack, >120 slots remain");
        Reload();
        Check(boat.Fitted==TrialRefit.CargoRacks && damage.Read().Water>0 &&
            !damage.Sunk,"wreck work restored above normal slot limit");
        Work(HullWork.Patch);
        Work(HullWork.Pump);
        int lost=38-Ship.Cargo["rum"];
        Check(lost>=1 && lost<6 && boat.CargoMass>0,"lost "+lost+" with rack, still above original limit");
        int weight=(int)boat.CargoMass;
        var impairment=log.Read().Current;
        Check(impairment.LostUnits==lost && impairment.LostCargoCost>0 && impairment.RefitSpend==1116,
            "loss and yard charges recorded separately");
        for (int batch=0;batch<lost;batch++)
        {
            Work(HullWork.Salvage);
            Reload();
            Check(boat.CargoMass==weight+24*(batch+1),"salvage weight reconciled");
        }
        Check(damage.StartWork(HullWork.Salvage)==HullNotice.Refused &&
            Ship.Cargo["rum"]==38 && boat.CargoMass==1794 && Player.Money==money,
            "actual rack salvaged back to 132 slots, no repeated grant");
        ReturnHome();
        Ashore();
        Check(counter.ReviewRefit(TrialRefit.None,true).Status==YardStatus.PassageOpen,
            "returned but unsettled voyage prevents work");
        Trade(TradeSide.Repair,"repair1","hull",75);
        Trade(TradeSide.Repair,"repair2","hull",75);
        Trade(TradeSide.Sell,"sell_salvaged","rum",38);
        var report=log.Read();
        var line=report.Current;
        Check(line.LostUnits==lost && line.SalvagedUnits==lost && line.UnitsWithoutCost==lost &&
            line.TradeResult==null && line.LostCargoCost==impairment.LostCargoCost &&
            line.RefitSpend==1116 && line.YardSpend==2775 &&
            line.TradeCashChange==line.Sales-line.Purchases-line.Repairs,
            "resale flags unknown cost while preserving FIFO, repairs and work charges");
        Check(log.Confirm("bank_wages",report,PayChoice.Wages)==PassageStatus.Confirmed,
            "wages after salvage");
        long when=clock.Tick;
        Fit(TrialRefit.None,0);
        Fit(TrialRefit.Sailcloth,360);
        Check(when==clock.Tick && log.Read().Closed[0].RefitSpend==1116 &&
            log.Read().Current.RefitSpend==360 && log.Read().Current.LostUnits==0,
            "same-step wage and next refit recorded in correct passage");
        Crash();
        Reload();
        Check(log.Read().Current.HullEvents==1 && log.Read().Closed[0].SalvagedUnits==lost &&
            Ship.Installed==TrialRefit.Sailcloth,"second departure under sailcloth retains historical rack");
    }

    private void PumpDamage()
    {
        Setup("pump_then_yard");
        Fit(TrialRefit.BilgePump,36);
        Trade(TradeSide.Buy,"small_hold","sugar",10);
        Crash();
        Check(damage.Read().Leak==53,"pump reduces actual fishing inflow to 53 kg/s");
        for (int i=0;i<100;i++) Step();
        Check(damage.FloodKg==106,"exact measured inflow after two seconds");
        SaveSystem.SaveVoyage(Frame());
        Reload();
        Check(damage.Read().Leak==53 && damage.FloodKg==106,"pump remains active after cold read");
        long end=clock.Tick+5000;
        while(!damage.Sunk && clock.Tick<end) Step();
        Check(damage.Sunk,"pump alone cannot save destroyed hull");
        Reload();
        Check(damage.RequestTow()==HullNotice.Towed,"tow still authorized");
        Reload();
        Check(Ship.Installed==TrialRefit.BilgePump && boat.Fitted==Ship.Installed,"tow retained pump");
        Ashore();
        Trade(TradeSide.Repair,"repair","hull",60);
        long when=clock.Tick;
        var report=log.Read();
        Check(report.Current.TradeResult==-139-report.Current.Repairs && report.Current.RefitSpend==36 &&
            report.Current.YardSpend==0,"repair and impairment are operating costs, pump is not");
        Check(log.Confirm("wages",report,PayChoice.Wages)==PassageStatus.Confirmed,"wages before exchange");
        Reload();
        Swap();
        Fit(TrialRefit.Sailcloth,360);
        var next=log.Read();
        Check(clock.Tick==when && next.Current.YardSpend==2775 && next.Current.RefitSpend==360 &&
            next.Current.TradeResult==0 && next.Closed[0].RefitSpend==36 && next.Closed[0].LostCargoCost==139 &&
            next.Closed[0].TradeResult==report.Current.TradeResult,
            "repair, payroll, trade-in and reinstallation in one physical step");
    }


    private void HistoryControls()
    {
        // The only inputs here are copies generated by Setup, Stowage and RackDamage in this process.
        // Each variant changes one application-level accounting fact and retains valid SQLite structure.
        string baseline=file;
        byte[] good=File.ReadAllBytes(baseline);
        string[] variants={
            "UPDATE ships SET upgrades_json='{}'",
            "UPDATE ships SET upgrades_json=json_set(upgrades_json,'$.cargoRacks',1)",
            "UPDATE players SET money=money+1",
            "UPDATE asset_postings SET tick=tick+1 WHERE kind='refit-v1' AND sequence=1",
            "DELETE FROM asset_postings WHERE kind='refit-v1' AND sequence=1",
            "UPDATE market_state SET town_json=json_remove(town_json,'$.refitV1')",
            "UPDATE market_state SET town_json=json_remove(town_json,'$.refitV1[0]')",
            "UPDATE market_state SET town_json=json_set(town_json,'$.refitV1[1].after',0)",
            "UPDATE market_state SET town_json=json_set(town_json,'$.refitV1[1].before',1)",
            "UPDATE market_state SET town_json=json_set(town_json,'$.refitV1[3].slots',2)",
            "UPDATE market_state SET town_json=json_set(town_json,'$.refitV1[0].type','sloop')",
            "UPDATE market_state SET town_json=json_set(town_json,'$.refitV1[0].port','cove_village')",
            "UPDATE market_state SET town_json=json_set(town_json,'$.refitV1[0].balance',12000)",
            "UPDATE market_state SET town_json=json_set(town_json,'$.refitV1[0].charge',35)",
            "UPDATE market_state SET town_json=json_set(town_json,'$.refitV1[0].hull',59)",
            "UPDATE market_state SET town_json=json_set(town_json,'$.refitV1[2].kg',1)",
            "UPDATE market_state SET town_json=json_set(town_json,'$.refitV1[1].through',1)",
            "UPDATE market_state SET town_json=json_set(town_json,'$.refitV1[1].number',2)",
            "UPDATE market_state SET town_json=json_set(town_json,'$.refitV1[0].ship','other')",
            "UPDATE market_state SET town_json=json_set(town_json,'$.refitV1[0].owner','other')",
            "UPDATE market_state SET town_json=json_set(town_json,'$.refitV1[0].id','other')",
            "UPDATE market_state SET town_json=json_set(town_json,'$.refitV1[0].extra',1)",
            "UPDATE market_state SET town_json=json_set(town_json,'$.refitV1[0].tick',-1)",
            "UPDATE market_state SET town_json=json_set(town_json,'$.refitV1[0].revision',0)",
            "UPDATE market_state SET town_json=json_set(town_json,'$.refitV1[0].sequence',3)"
        };
        for(int i=0;i<variants.Length;i++)
        {
            string sample=Path.GetFullPath("variant_"+i+".db");
            File.Copy(baseline,sample);
            using(var db=new SqliteDb(sample))
            {
                db.Execute(variants[i]);
                if((long)db.Query("SELECT changes() AS n")[0]["n"]!=1 ||
                    db.Query("PRAGMA foreign_key_check").Count!=0 ||
                    db.Query("PRAGMA integrity_check")[0]["integrity_check"] as string!="ok")
                    throw new Exception("Invalid accounting sample "+i);
            }
            var initial=File.ReadAllBytes(sample);
            Check(SaveSystem.Inspect(sample).Status==SaveStatus.Corrupt &&
                initial.SequenceEqual(File.ReadAllBytes(sample)),"inconsistent ledger "+i+" refused without writes");
        }
        Check(good.SequenceEqual(File.ReadAllBytes(baseline)) && SaveSystem.Preview().Status==SaveStatus.Ready,
            "original synthetic voyage unchanged after all controls");
    }

    private void FailurePath()
    {
        Setup("failures",500);
        var order=counter.ReviewRefit(TrialRefit.BilgePump,true);
        var offer=counter.ReviewRefit(TrialRefit.BilgePump,true);
        Check(counter.AcceptRefit(order)==DeliveryResult.ReviewAgain && Rows()==0,
            "second approval supersedes first");
        Sql("CREATE TRIGGER fixture_stop BEFORE INSERT ON ships BEGIN SELECT RAISE(ABORT,'fixture'); END;");
        var source=File.ReadAllBytes(file);
        Check(counter.AcceptRefit(offer)==DeliveryResult.SaveFailed,"failed final write");
        Check(source.SequenceEqual(File.ReadAllBytes(file)) && Rows()==0 &&
            Ship.Installed==TrialRefit.None && Player.Money==500,"failed write rolls back work and capital");
        Sql("DROP TRIGGER fixture_stop");
        Fit(TrialRefit.BilgePump,36);
        Sql("CREATE TRIGGER fixture_stop BEFORE INSERT ON ships BEGIN SELECT RAISE(ABORT,'fixture'); END;");
        source=File.ReadAllBytes(file);
        Check(counter.AcceptRefit(counter.ReviewRefit(TrialRefit.None,true))==DeliveryResult.SaveFailed,
            "failed removal");
        Check(source.SequenceEqual(File.ReadAllBytes(file)) && Rows()==1 &&
            Ship.Installed==TrialRefit.BilgePump && Player.Money==464,"failed removal retains refit");
        Sql("DROP TRIGGER fixture_stop");
        Fit(TrialRefit.None,0);
        var sale=new Market(counter);
        var quote=sale.Quote(TradeSide.Buy,"sugar",1).Quote;
        Fit(TrialRefit.BilgePump,36);
        int money=Player.Money;
        Check(new Market(counter).Execute("old_quote",quote).Status!=TradeStatus.Applied &&
            Player.Money==money && Ship.Cargo.Count==0,"old trade price cannot settle after refit");
        Fit(TrialRefit.None,0);
        Setup("market_day",500);
        Fit(TrialRefit.BilgePump,36);
        while(clock.Tick<39999) Step();
        var fee=counter.ReviewRefit(TrialRefit.None,true);
        Check(fee.Expires==40000,"last tick before next day");
        Step();
        Check(counter.AcceptRefit(fee)==DeliveryResult.Expired && Rows()==1 && Player.Money==464,
            "midnight expiry no capital movement");
        Fit(TrialRefit.None,0);
        Fit(TrialRefit.BilgePump,36);
        Check(log.Read().Current.RefitSpend==72 && log.Read().Current.TradeResult==0,
            "only two installations charged across reset");
    }

    public static void Main()
    {
        var suite=new RefitBookChecks();
        suite.Budget();
        suite.PumpDamage();
        suite.Stowage();
        suite.RackDamage();
        suite.HistoryControls();
        suite.FailurePath();
        Console.WriteLine("Ledger checks "+checks);
        suite=new RefitBookChecks();
        suite.Lifecycle();
        suite.PeerSnapshot();
        suite.Day();
        suite.ExchangeClock();
        suite.Concurrent(false);
        suite.Concurrent(true);
        Console.WriteLine("Checks "+checks);
    }
}
