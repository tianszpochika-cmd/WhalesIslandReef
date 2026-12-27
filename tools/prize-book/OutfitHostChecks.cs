using System;
using System.IO;
using System.Linq;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;
using Whalebone.Systems.Survival;
using Whalebone.Systems.Events;

// Real in-process save, shipyard, provisions and wage services; no test controls on the released player.
internal sealed class OutfitHostChecks
{
    private static int checks;
    private static PlayerState Player=>GameState.CurrentPlayer;
    private static ShipState Ship=>GameState.CurrentShip;
    private static IslandSite Town=>IslandChart.Town;
    private string file;
    private bool helm,near;
    private FishingBoat boat;
    private WeatherClock clock;
    private readonly SeaSampler sea=new SeaSampler();
    private SaveSystem.SavedHullHost damage;
    private SaveSystem.SavedTradeHost counter;
    private SaveSystem.SavedSupplyHost stores;
    private SaveSystem.SavedWatchHost watch;
    private SaveSystem.SavedEventHost events;
    private SaveSystem.SavedSeaHost combat;
    private SaveSystem.SavedPassageLog log;

    private static void Check(bool condition,string reason)
    {
        if (!condition) throw new Exception(reason);
        ++checks;
        Console.WriteLine("PASS "+reason);
    }

    private VoyageSnapshot Capture()
    {
        if (helm) return new VoyageSnapshot(68,clock.Tick,boat.ExportSnapshot(),"helm",-4.8,1.20,0,90);
        return new VoyageSnapshot(68,clock.Tick,boat.ExportSnapshot(),"shore",Town.LandingX,Town.LandingY,Town.LandingZ,0);
    }

    private void Bind()
    {
        var frame=GameState.Voyage;
        near=true;
        helm=frame?.Mode=="helm";
        boat=frame==null ? FishingBoat.AtBerth(Town,Ship.ShipTypeId) : FishingBoat.Restore(frame.Boat);
        clock=new WeatherClock(68,frame?.Tick??0,Ship.Climate);
        damage=SaveSystem.OpenHullHost(boat,clock,Capture);
        stores=SaveSystem.OpenSupplyHost(boat,Capture,()=>false);
        watch=SaveSystem.OpenWatchHost(boat,clock,()=>null,()=>true);
        events=SaveSystem.OpenEventHost(boat,clock,Capture,stores,watch);
        log=SaveSystem.OpenPassageLog(boat,Capture);
        counter=SaveSystem.OpenTradeHost(boat,Capture,()=>near && !helm && IslandChart.MooredAt(boat)==Town ? Town.Id : null);
        combat=SaveSystem.OpenSeaHost(boat,clock,watch);
        if (frame==null)
        {
            Step();
            Check(log.Observe()==PassageStatus.Registered,"registered home");
        }
    }

    private void Reload()
    {
        var registration=Ship.Id;
        int cash=Player.Money;
        var crew=Ship.CrewIds.ToArray();
        GameState.Reset();
        var view=SaveSystem.Preview();
        Check(view.Status==SaveStatus.Ready && SaveSystem.LoadCurrent(view),"published save can be read");
        Check(Ship.Id==registration && Ship.CrewIds.SequenceEqual(crew) && Player.Money==cash,
            "same registration, crew and funds");
        Bind();
    }

    private void Sql(string command)
    {
        using var db=new SqliteDb(file);
        db.Execute(command);
    }

    private long Orders()
    {
        using var db=new SqliteDb(file,readOnly:true);
        return (long)db.Query("SELECT COUNT(*) AS n FROM asset_postings WHERE kind='sea-v1'").Single()["n"];
    }

    private void Start(string name,int opening)
    {
        file=Path.GetFullPath(name+".db");
        if (!File.Exists(".prize-book") || File.Exists(file)) throw new IOException("New fixture required");
        GameState.Reset();
        SaveSystem.DbPath=file;
        SaveSystem.LegacyDbPath=null;
        if (SaveSystem.ResolveDbPath()!=file) throw new IOException("Wrong simulation path");
        SaveSystem.NewGame(new NewGameParams{CaptainName="整备试算"});
        // Synthetic v2 opening only. All purchases and later funds use production services.
        Sql("DROP TABLE asset_postings; DROP TABLE trade_receipts; DROP TABLE market_state;"+
            "PRAGMA user_version=2; UPDATE players SET money="+opening+";");
        GameState.Reset();
        var preview=SaveSystem.Preview();
        Check(preview.RequiresUpgrade && SaveSystem.UpgradeAndLoad(preview).Succeeded,"test opening migrated");
        Bind();
        Check(counter.ReviewOutfit(true)==null && Player.Money==opening,"fishing boat excluded");
        var sell=counter.ReviewSloop();
        Check(sell.CanPay && sell.Price.Due==2775 && counter.AcceptSloop(sell)==DeliveryResult.Applied,
            "paid fishing-to-sloop transfer");
        Reload();
        Check(Ship.ShipTypeId=="sloop" && Ship.Cannons==0 && !combat.Equipped && Ship.LoadedCount==0,"new vessel empty");
    }

    private void Step()
    {
        var result=boat.Step(clock.Next,sea,IslandChart.CanOccupy);
        if (result!=VesselStepResult.Advanced && result!=VesselStepResult.Anchored)
            throw new Exception("unexpected steering state "+result);
        clock.Advance();
        if (!watch.Advance()) throw new Exception("watch delayed");
        var loss=damage.Step();
        if (loss!=HullNotice.None || combat.Active) throw new Exception("unexpected combat or loss "+loss);
        if (clock.Tick>=stores.NextDueTick)
        {
            var supply=stores.Advance().Status;
            if (supply!=SupplyStatus.Applied && supply!=SupplyStatus.Ready) throw new Exception("supply "+supply);
        }
        if (clock.Tick>=events.NextDueTick)
        {
            var step=events.Step();
            if (step==EventStatus.Stale || step==EventStatus.Rejected) throw new Exception("events "+step);
        }
    }

    private void Install()
    {
        var cash=Player.Money;
        var offer=counter.ReviewOutfit(true);
        var old=counter;
        Check(offer!=null && offer.Current && offer.Available && !offer.Installed && offer.Fee==120,
            "original service confirms 120");
        Check(counter.AcceptOutfit(offer)==DeliveryResult.Applied,"real equipment checkout");
        Check(old.AcceptOutfit(offer)==DeliveryResult.Unavailable && Player.Money==cash-120 && Orders()==1,
            "old counter cannot repeat charge");
        Reload();
        Check(combat.Equipped && !combat.UnknownLoad && Ship.Cannons==2 && Ship.LoadedCount==0 &&
            combat.Solid==4 && combat.Chain==2 && combat.Grape==2,"full magazine and empty loading positions");
        var full=counter.ReviewOutfit(true);
        Check(full.Installed && !full.Available && full.Fee==0 && counter.AcceptOutfit(full)!=DeliveryResult.Applied &&
            Player.Money==cash-120 && Orders()==1,"full magazine cannot be sold twice");
    }

    private void Budget()
    {
        Start("short",2894);
        var poor=counter.ReviewOutfit(true);
        Check(!poor.Available && poor.Fee==120 && poor.Funds==119 &&
            counter.AcceptOutfit(poor)!=DeliveryResult.Applied && Orders()==0,"one missing coin");
        Start("exact",2895);
        Install();
        Check(Player.Money==0 && log.Read().Current.SeaSpend==120 && log.Read().Current.TradeResult==0,
            "last coin and truthful trade result");
    }

    private void Failure()
    {
        Start("retry",5000);
        var first=counter.ReviewOutfit(true);
        counter.CancelOutfit();
        Check(counter.AcceptOutfit(first)==DeliveryResult.ReviewAgain,"cancelled request");
        first=counter.ReviewOutfit(true);
        counter.ReviewRefit(TrialRefit.BilgePump,false);
        Check(counter.AcceptOutfit(first)!=DeliveryResult.Applied,"preview switches invalidate equipment");
        first=counter.ReviewOutfit(true);
        near=false;
        Check(counter.AcceptOutfit(first)==DeliveryResult.ReviewAgain && !counter.RequiresReload,
            "leaving counter rejects without locking world");
        near=true;
        first=counter.ReviewOutfit(true);
        Sql("CREATE TRIGGER stop_install BEFORE INSERT ON ships BEGIN SELECT RAISE(ABORT,'fixture stop'); END;");
        var bytes=File.ReadAllBytes(file);
        Check(counter.AcceptOutfit(first)==DeliveryResult.SaveFailed && bytes.SequenceEqual(File.ReadAllBytes(file)) &&
            Ship.Cannons==0 && Player.Money==2225 && Orders()==0,"failed ship write rolls back entire charge");
        Sql("DROP TRIGGER stop_install");
        Check(counter.AcceptOutfit(first)==DeliveryResult.ReviewAgain,"failed authorization cannot be reused");
        Install();
    }
    private void ShortVoyage()
    {
        Start("roundtrip",6200);
        var fitting=counter.ReviewRefit(TrialRefit.CargoRacks,true);
        Check(fitting.Available && counter.AcceptRefit(fitting)==DeliveryResult.Applied,"rack before equipment");
        Reload();
        Install();
        Check(counter.Read(null).Hold.MaxSlots==132 && Ship.Installed==TrialRefit.CargoRacks,
            "rack remains available after equipment");
        int cash=Player.Money;
        var water=counter.QuoteProvision(ProvisionKind.Water,2);
        Check(water.Status==TradeStatus.Ready &&
            counter.BuyProvisions("water",water.Quote).Status==TradeStatus.Applied &&
            Player.Money==cash+water.Quote.Delta && Ship.Supplies["water"]==22,
            "paid water after equipping");
        var sale=new Market(counter);
        var sugar=sale.Quote(TradeSide.Buy,"sugar",10);
        Check(sugar.Status==TradeStatus.Ready && sale.Execute("goods",sugar.Quote).Status==TradeStatus.Applied &&
            boat.CargoMass==180 && Ship.Cannons==2,"real goods independent from dedicated magazine");
        Reload();
        helm=true;
        boat.AssignHelm(HelmSource.Player);
        Check(watch.SyncDuty(),"helm staffed");
        boat.Command(HelmSource.Player,VesselCommand.WeighAnchor);
        for(int i=0;i<12000 && !log.OutsideHarbor(Town.Id);i++)
        {
            boat.Row(HelmSource.Player,1,0);
            Step();
        }
        Check(log.OutsideHarbor(Town.Id) && log.Observe()==PassageStatus.Departed &&
            !combat.OnLane && !combat.Active && counter.ReviewOutfit(true)==null,
            "offshore in safe area at x="+boat.X+" tick="+clock.Tick);
        SaveSystem.SaveVoyage(Capture());
        Reload();
        Check(helm && combat.Equipped && Ship.LoadedCount==0 && !combat.Active &&
            combat.Solid+combat.Chain+combat.Grape==8 && boat.CargoMass==180,
            "departure, duties, stores and installation restored");
        var tx=Town.MoorX("sloop");
        var tz=Town.MoorZ("sloop");
        // Stop the initial drift at anchor, then back into the registered berth under steering commands.
        if (boat.Speed>.75) throw new Exception("expected low-speed departure");
        boat.Command(HelmSource.Player,VesselCommand.DropAnchor);
        boat.Command(HelmSource.Player,VesselCommand.WeighAnchor);
        var end=clock.Tick+30000;
        while(clock.Tick<end)
        {
            double dx=boat.X-tx,dz=tz-boat.Z;
            if (dx*dx+dz*dz<.25*.25 && boat.Speed<.70 && Math.Abs(boat.Heading-90)<7)break;
            var aim=90+Math.Clamp(Math.Atan2(dz-boat.VelocityNorth*13,Math.Max(6,Math.Min(18,dx-4)))*
                180/Math.PI,-18,18);
            boat.Command(HelmSource.Player,VesselCommand.Rudder,
                -Math.Clamp((aim-boat.Heading-boat.YawRate*.75)/13,-1,1));
            if(boat.Speed<=1.2)boat.Row(HelmSource.Player,Math.Clamp((boat.Speed-.54)*10,-1,1),0);
            Step();
        }
        boat.Command(HelmSource.Player,VesselCommand.DropAnchor);
        Check(IslandChart.MooredAt(boat)==Town && log.Observe()==PassageStatus.Returned,
            "returned via legal controls at x="+boat.X+" tick="+clock.Tick);
        helm=false;
        boat.AssignHelm(HelmSource.None);
        Check(watch.SyncDuty(),"stood down safely");
        Check(counter.ReviewOutfit(true)==null,"unsettled voyage cannot approve service");
        var sheet=log.Read();
        var line=sheet.Current;
        Check(line.SeaSpend==120 && line.RefitSpend==360 && line.YardSpend==2775 &&
            line.ProvisionSpend==-water.Quote.Delta && line.TradeCashChange==sugar.Quote.Delta &&
            line.TradeResult==0 && line.OperatingBeforeWages==water.Quote.Delta,
            "real shipyard, equipment and provisions reconciled before payroll");
        var before=Player.Money;
        Check(log.Confirm("pay",sheet,PayChoice.Wages)==PassageStatus.Confirmed,"wage paid");
        Reload();
        sheet=log.Read();
        var first=sheet.Closed.Single();
        Check(first.SeaSpend==120 && first.CashAfter==before-first.Payment.Total &&
            first.Payment.Total==1 && sheet.Current.SeaSpend==0 && Player.Money==first.CashAfter &&
            Ship.Cannons==2 && combat.Solid==4 && combat.Chain==2 && combat.Grape==2 && Orders()==1,
            "wages, gear and goods stable on next passage; silver "+Player.Money);
        var order=counter.ReviewOutfit(true);
        Check(order!=null && order.Installed && !order.Available && order.Fee==0,"counter reopens full");
    }

    private void DueAndExpiry()
    {
        Start("clock",5000);
        long first=stores.NextDueTick;
        while(clock.Tick<first-75)Step();
        var order=counter.ReviewOutfit(true);
        Check(order.Current&&order.Available,"pre-supply order");
        while(clock.Tick<first)Step();
        Check(clock.Tick<order.Expires && !order.Current &&
            counter.AcceptOutfit(order)==DeliveryResult.ReviewAgain && Orders()==0,
            "automatic supply rollover invalidates old order without charge");
        while(clock.Tick<39999)Step();
        Check(counter.AdvanceMarketDay()==TradeCommit.Committed,"market current before midnight");
        order=counter.ReviewOutfit(true);
        Check(order.Current && order.Expires==40000,"deadline exactly at next market day");
        Step();
        Check(counter.AcceptOutfit(order)==DeliveryResult.Expired && Orders()==0 && Player.Money==2225,
            "expired order rejected");
        Check(counter.AdvanceMarketDay()==TradeCommit.Committed,"market current after midnight");
        Install();
    }

    public static void Main()
    {
        var world=new OutfitHostChecks();
        world.Budget();
        world.Failure();
        world.ShortVoyage();
        world.DueAndExpiry();
        Console.WriteLine("Checks "+checks);
    }
}
