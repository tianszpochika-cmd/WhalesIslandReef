using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using IslandTrial;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Events;
using Whalebone.Systems.Survival;

internal sealed class Earn
{
    static IslandSite town=>IslandChart.Town;
    static IslandSite village=>IslandChart.Village;
    static PlayerState Player=>GameState.CurrentPlayer;
    static ShipState Ship=>GameState.CurrentShip;
    IslandSite site=town;
    FishingBoat boat;
    WeatherClock clock;
    readonly SeaSampler sea=new SeaSampler();
    SaveSystem.SavedTradeHost host;
    SaveSystem.SavedPassageLog log;
    SaveSystem.SavedSupplyHost stores;
    SaveSystem.SavedWatchHost watch;
    SaveSystem.SavedEventHost incidents;
    Market market;
    bool helm;
    int orders;
    long villageCash=1800;
    double effort=1;
    string path;
    VoyageSnapshot Frame()=>new VoyageSnapshot(68,clock.Tick,boat.ExportSnapshot(),helm?"helm":"shore",
        helm?-1.1:site.LandingX,helm?.51:site.LandingY,helm?0:site.LandingZ,helm?90:0);
    string Authorized()=>!helm && IslandChart.MooredAt(boat)==site ? site.Id : null;
    void Check(bool condition,string text)
    {
        if(!condition)throw new InvalidOperationException(text+" at step "+clock.Tick+", money "+Player.Money);
    }
    void Bind()
    {
        var saved=GameState.Voyage;
        boat=saved==null ? FishingBoat.AtBerth(town,"small_fishing"):FishingBoat.Restore(saved.Boat);
        clock=new WeatherClock(68,saved?.Tick??0,Ship.Climate);
        stores=SaveSystem.OpenSupplyHost(boat,Frame,()=>false);
        watch=SaveSystem.OpenWatchHost(boat,clock,()=>null,()=>true);
        incidents=SaveSystem.OpenEventHost(boat,clock,Frame,stores,watch);
        log=SaveSystem.OpenPassageLog(boat,Frame);
        host=SaveSystem.OpenTradeHost(boat,Frame,Authorized);
        market=new Market(host);
    }
    void Step()
    {
        var result=boat.Step(clock.Next,sea,IslandChart.CanOccupy);
        Check(result==VesselStepResult.Advanced || result==VesselStepResult.Anchored,"boat "+result);
        clock.Advance();
        if(!watch.Advance())throw new Exception("watch not advanced");
        if(clock.Tick>=stores.NextDueTick)
        {
            var applied=stores.Advance();
            Check(applied.Status==SupplyStatus.Applied || applied.Status==SupplyStatus.Ready,"stores "+applied.Status);
            effort=stores.Read().OarPower;
        }
        if(clock.Tick>=incidents.NextDueTick)
        {
            var evt=incidents.Step();
            Check(evt!=EventStatus.Stale && evt!=EventStatus.Rejected,"incident "+evt);
            effort=stores.Read().OarPower;
        }
    }
    void Sail(IslandSite dest)
    {
        var pilot=new IslandPilot(site,dest);
        bool leaving=site==town, reach=false;
        helm=true;
        boat.AssignHelm(HelmSource.Player);
        Check(watch.SyncDuty(),"watch at helm");
        void OrderBoat(VesselCommand op,double amount=0)
        {
            var res=boat.Command(HelmSource.Player,op,amount);
            if(res!=VesselCommandResult.Applied && res!=VesselCommandResult.AlreadySet)
                throw new Exception(op+" "+res);
        }
        while(pilot.TryPlan(boat,clock.Next,out var cmd))
        {
            if(cmd.Weigh)OrderBoat(VesselCommand.WeighAnchor);
            OrderBoat(VesselCommand.Sail,cmd.Sail);
            OrderBoat(VesselCommand.Rudder,cmd.Rudder);
            if(cmd.Row && boat.Row(HelmSource.Player,cmd.Drive,cmd.Turn,effort)!=VesselCommandResult.Applied)
                throw new Exception("oars");
            if(cmd.Drop)OrderBoat(VesselCommand.DropAnchor);
            Step();
            if(leaving && !reach && log.OutsideHarbor(town.Id))
            {
                var move=log.Observe();
                Check(move==PassageStatus.Departed,"departure "+move);
                reach=true;
            }
        }
        Check(IslandChart.MooredAt(boat)==dest,"wrong berth");
        site=dest;
        if(site==town)
        {
            var returned=log.Observe();
            Check(returned==PassageStatus.Returned,"return "+returned);
        }
        boat.AssignHelm(HelmSource.None);
        helm=false;
        Check(watch.SyncDuty(),"watch ashore");
        Step();
        Check(host.AdvanceMarketDay()==TradeCommit.Committed,"market day");
    }
    void WaitBand(bool sell)
    {
        // Let real simulation steps pass while moored. Stop at six minutes even without the preferred band.
        long limit=clock.Tick+18000;
        while(clock.Tick<limit)
        {
            var rate=new MarketWeather(68,clock.Tick,Ship.Climate);
            if((sell && rate.BasisPoints==11200 || !sell && rate.BasisPoints==10000) &&
                rate.SameBand(new MarketWeather(68,clock.Tick+250,Ship.Climate)))break;
            Step();
        }
        Check(host.AdvanceMarketDay()==TradeCommit.Committed,"weather market day");
    }
    void Deal(bool buy,string item,int count)
    {
        if(count<=0)return;
        var side=buy?TradeSide.Buy:TradeSide.Sell;
        var quote=market.Quote(side,item,count);
        if(quote.Status!=TradeStatus.Ready)throw new Exception("quote "+item+" "+count+" "+quote.Status);
        var result=market.Execute("order_"+(++orders),quote.Quote);
        Check(result.Status==TradeStatus.Applied,"commit "+item+" "+count+" "+result.Status);
    }
    void SellAll()
    {
        WaitBand(true);
        foreach(var pair in Ship.Cargo.ToArray())Deal(false,pair.Key,pair.Value);
        Check(Ship.Cargo.Count==0,"remaining goods");
    }
    void Refill()
    {
        foreach(var type in new[]{ProvisionKind.Water,ProvisionKind.Food})
        {
            var view=host.ReadProvisions();
            Check(view!=null,"no stores desk");
            int missing=type==ProvisionKind.Water ? 20-view.Water : 14-view.Food;
            if(missing<4)continue;
            int count=Math.Min(view.Available(type),missing);
            var q=host.QuoteProvision(type,count);
            Check(q.Status==TradeStatus.Ready,"provision "+q.Status);
            var post=host.BuyProvisions("stores_"+(++orders),q.Quote);
            Check(post.Status==TradeStatus.Applied,"supplies "+post.Status);
        }
        effort=stores.Read().OarPower;
    }
    // A round trip normally spans about two market days. Limit each good to four packages
    // and cap the expected sales by the village merchant's most recently observed cash.
    void Fill()
    {
        WaitBand(false);
        var plan=site==town ?
            new[]{("sugar",4,24),("rum",4,44),("silk",4,135),("spice",4,75)}:
            new[]{("cocoa",4,0),("hides",4,0),("herbs",4,0),("timber",4,0),("dye",4,0)};
        long available=villageCash;
        foreach(var (item,max,cap) in plan)
        {
            var c=host.Read(null);
            int amount=Math.Min(max,c.Port.Stock[item]);
            if(!c.Hold.TryGetUsage(out var used,out var mass))throw new Exception("load");
            amount=Math.Min(amount,(c.Hold.MaxSlots-used)/Goods.Data[item].Slots);
            if(cap!=0)amount=Math.Min(amount,(int)(available/cap));
            while(amount>0)
            {
                var can=Market.PriceAt(c,TradeSide.Buy,item,amount);
                if(can.Status==TradeStatus.Ready && -can.Quote.Delta<=c.Money-12)break;
                amount--;
            }
            Deal(true,item,amount);
            available-=cap*amount;
        }
        if(site==village)villageCash=host.Read(null).Port.Cash;
        Check(Ship.Cargo.Count>0,"no affordable route");
    }
    void Pay()
    {
        var current=log.Read();
        Check(current.CanConfirm,"no settlement");
        var value=log.Confirm("wages_"+current.Closed.Count,current,PayChoice.Wages);
        Check(value==PassageStatus.Confirmed,"payroll "+value);
    }
    public bool CrossDay(out string detail)
    {
        string file=Path.GetFullPath("across.db");
        File.Copy("before.db",file);
        SaveSystem.DbPath=file;
        SaveSystem.LegacyDbPath=null;
        if(!SaveSystem.LoadCurrent(SaveSystem.Preview()))throw new Exception("No prior save");
        Bind();
        long next=checked((MarketRulesV1.DayAt(clock.Tick)+1)*60000-20000);
        while(clock.Tick<next-1)Step();
        Check(host.AdvanceMarketDay()==TradeCommit.Committed,"synchronize day");
        var quote=host.ReviewSloop();
        Check(quote?.CanPay==true,"valid prev-day estimate");
        var cash=Player.Money;
        Step();
        var bytes=File.ReadAllBytes(file);
        var result=host.AcceptSloop(quote);
        var refreshed=host.ReviewSloop();
        detail=$"day boundary {next} displayed expiry {quote.Expires}, result {result}, reopened expiry {refreshed?.Expires}";
        return next==RouteTarget.NextDay && quote.Issued==next-1 && quote.Expires==next &&
              result==DeliveryResult.Expired && refreshed?.CanPay==true &&
              refreshed.Expires==next+TradeQuote.LifetimeTicks &&
              Player.Money==cash && bytes.SequenceEqual(File.ReadAllBytes(file));
    }

    public void Run(int rounds)
    {
        path=Path.GetFullPath("ordinary.db");
        if(File.Exists(path)||!File.Exists(".review"))throw new Exception("new test folder required");
        SaveSystem.DbPath=path;
        SaveSystem.LegacyDbPath=null;
        SaveSystem.NewGame(new NewGameParams{CaptainName="试航"});
        Bind();
        Check(Player.Money==500,"starter money");
        Step();
        Check(log.Observe()==PassageStatus.Registered,"register");
        var output="cycle,tick,day,money,due,cargo,village,town,water,food,orders,events,ready";
        File.WriteAllText("route.csv",output+"\n");
        for(int cycle=0;cycle<=rounds;cycle++)
        {
            var offer=host.ReviewSloop();
            Check(offer?.Price!=null,"not offered");
            var current=host.Read(null);
            var ration=stores.Read();
            var line=$"{cycle},{clock.Tick},{current.Day},{Player.Money},{offer.Price.Due},{Ship.Cargo.Count},{villageCash},{current.Port.Cash},{ration.Water},{ration.Food},{orders},{incidents.Count},{offer.CanPay}";
            File.AppendAllText("route.csv",line+"\n"); Console.WriteLine(line);
            if(offer.CanPay)
            {
                var finish=host.AcceptSloop(offer);
                Check(finish==DeliveryResult.Applied,"delivery "+finish);
                Check(SaveSystem.LoadCurrent(SaveSystem.Preview()) && Ship.ShipTypeId=="sloop","cold reload");
                Console.WriteLine("PURCHASED after "+cycle+" voyages. Final "+Player.Money);
                return;
            }
            if(cycle==rounds) break;
            Refill();
            Fill();
            Sail(village);
            SellAll();
            Fill();
            Sail(town);
            SellAll();
            Pay();
            Check(SaveSystem.LoadCurrent(SaveSystem.Preview()),"cold reload");
            Bind();
        }
    }
}
