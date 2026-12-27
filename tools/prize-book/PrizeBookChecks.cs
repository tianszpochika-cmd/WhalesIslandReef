using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Save;
using Whalebone.Systems.Navigation;

// 本工具只创建独立的游戏账簿和合成资产。现场按钮、战斗判定、已装弹种与物理负载由主线实机另验。
internal sealed class PrizeBookChecks
{
    private static int checks;
    private static void Require(bool ok, string label)
    {
        if (!ok) throw new InvalidOperationException("Failed " + label);
        Console.WriteLine("PASS " + label);
        checks++;
    }

    private static void Reject(Action action, string label)
    {
        try { action(); }
        catch(Exception e) when (e is InvalidOperationException || e is ArgumentException ||
            e is InvalidDataException || e is KeyNotFoundException || e is OverflowException || e is FormatException)
        {
            Require(true,label);
            return;
        }
        throw new Exception("Unexpected success "+label);
    }

    private static Dictionary<string,int> Sugar(int n)
        => n==0 ? new Dictionary<string,int>() : new Dictionary<string,int> { ["sugar"]=n };

    private sealed class World : IDisposable
    {
        internal readonly SqliteDb Db;
        private readonly string fixture;
        internal readonly PlayerState Player=PlayerState.CreateNew("skipper","试航");
        internal readonly ShipState Ship=ShipState.CreateNew("vessel",ShipTypeSeed.Find("small_fishing"),"skipper");
        internal readonly PassageTrail Trail;
        internal readonly string Opening;
        internal MarketBook Book=MarketBook.Empty();
        internal long Tick=10;
        private VoyageSnapshot abroad;
        internal int Money=>Player.Money;
        internal string Battle=>Trail.PassageId(Trail.Number)+"_sea";
        private static IslandSite Town=>IslandChart.Town;
        private int Weight=>Ship.Cargo.Sum(item=>Goods.Data[item.Key].Kilograms*item.Value);
        private string[] Crew=>Ship.CrewIds.ToArray();

        internal World(string name,int money=18000)
        {
            fixture=name;
            string file=Path.GetFullPath(name+".db");
            if (!File.Exists(".prize-book") || File.Exists(file)) throw new IOException("New isolated directory required");
            Db=new SqliteDb(file);
            Player.ShipId=Ship.Id;
            Player.Money=money;
            Ship.CrewIds.Add("mate");
            Db.Execute("CREATE TABLE players(id TEXT PRIMARY KEY); INSERT INTO players VALUES('skipper');"+
                "CREATE TABLE ship_type_defs(id TEXT PRIMARY KEY,cargo_max INTEGER,crew_max INTEGER,"+
                "cannon_max INTEGER,hull_max INTEGER,price INTEGER)");
            foreach(var type in ShipTypeSeed.All)
                Db.Execute("INSERT INTO ship_type_defs VALUES(?,?,?,?,?,?)",type.Id,type.CargoMax,
                    type.CrewMax,type.CannonMax,type.HullMax,type.Price);
            MarketStore.Migrate(Db);
            Opening=MarketStore.MakeOpening(Player,Ship,"opening");
            MarketStore.Initialize(Db,Player.Id,Opening);
            Trail=PassageTrail.Start(Player.Id,Ship.Id,"opening",Crew,Site(),Array.Empty<TradeReceipt>());
        }

        private FishingBoat Moored()
        {
            var boat=FishingBoat.AtBerth(Town,Ship.ShipTypeId,Weight);
            boat.ApplyRefit(Book.Fitted);
            boat.Step(new WeatherClock(68,Tick,Ship.Climate).Current,new SeaSampler());
            return boat;
        }

        internal VoyageSnapshot Site()
        {
            if (abroad==null) return new VoyageSnapshot(68,Tick,Moored().ExportSnapshot(),"shore",
                Town.LandingX,Town.LandingY,Town.LandingZ,0);
            var hull=FishingBoat.Restore(abroad.Boat);
            hull.ApplyRefit(Book.Fitted);
            if (!hull.SetCargoMass(Weight)) throw new Exception("invalid projection");
            if (hull.LastTick<Tick)
            {
                var clock=new WeatherClock(68,hull.LastTick,Ship.Climate);
                var wave=new SeaSampler();
                while (clock.Tick<Tick)
                {
                    hull.Step(clock.Next,wave,IslandChart.CanOccupy);
                    clock.Advance();
                }
            }
            return new VoyageSnapshot(68,Tick,hull.ExportSnapshot(),"helm",-1.1,Ship.ShipTypeId=="sloop"?1.2:.51,0,90);
        }

        internal void Depart()
        {
            var boat=Moored();
            boat.AssignHelm(HelmSource.Player);
            boat.Command(HelmSource.Player,VesselCommand.WeighAnchor);
            var clock=new WeatherClock(68,Tick,Ship.Climate);
            var sea=new SeaSampler();
            for(int k=0;k<10000 && !PassageTrail.Outside(Town,boat);k++)
            {
                boat.Row(HelmSource.Player,1,0);
                boat.Step(clock.Next,sea,IslandChart.CanOccupy);
                clock.Advance();
            }
            Tick=clock.Tick;
            abroad=new VoyageSnapshot(68,Tick,boat.ExportSnapshot(),"helm",-1.1,Ship.ShipTypeId=="sloop"?1.2:.51,0,90);
            Require(Trail.CanDepart(abroad),"real departure "+Trail.Number);
            Trail.Record("sail_"+Trail.Number,"departed_"+Trail.Number,Crew,abroad,MarketOrders());
        }

        private TradeReceipt[] MarketOrders()=>PassageTrail.Ordered(Db,Book);

        internal void Return()
        {
            Tick+=50;
            abroad=null; // 仅供会计边界测试的本港返回样本，非玩家航行入口。
            Trail.SetReturn(Site(),Crew);
        }

        internal void Pay()
        {
            int n=Trail.Number;
            var report=Report();
            var decision=PayrollRulesV1.Quote(PayChoice.Wages,Trail.PassageId(n),
                report.Current.DepartureTick.Value,Tick,Money,report.Current.OperatingBeforeWages,Crew,Crew);
            string id="wage_"+n;
            var payment=new PayrollReceipt(decision,decision.Members.Select(m=>m.WithReaction(0,0,"paid")).ToArray(),
                id,Tick,Book.Count);
            Db.WriteTransaction(()=>MarketStore.WritePayroll(Db,Player.Id,Book,payment));
            Trail.Record(id,"closed_"+n,Crew,Site(),MarketOrders(),payment);
            Player.Money=payment.MoneyAfter;
        }

        internal void Exchange()
        {
            var change=MarketStore.PrepareYard(Book,Player,Ship,Trail,Site(),"swap");
            Db.WriteTransaction(()=>MarketStore.WriteYard(Db,Player.Id,Book,change));
            Player.Money=change.MoneyAfter;
            Ship.Upgrades=RefitRules.With(Ship.ShipTypeId,Ship.Upgrades,TrialRefit.None);
            Ship.ShipTypeId=change.ToType;
            var type=HullDesign.Find(Ship.ShipTypeId);
            Ship.Hull=Ship.HullMax=type.MaxHull;
            Ship.CrewCapacity=type.CrewLimit;
        }

        internal void Fit(TrialRefit item,string id)
        {
            RefitReceipt receipt=null;
            Db.WriteTransaction(()=>receipt=MarketStore.PostRefit(Db,Book,Player,Ship,Trail,Site(),id,item));
            Ship.Upgrades=RefitRules.With(Ship.ShipTypeId,Ship.Upgrades,item);
            Player.Money=receipt.MoneyAfter;
        }

        internal void Trade(string id,TradeSide side,string good,int count)
        {
            Book.Advance(MarketRulesV1.DayAt(Tick));
            var hold=VesselLoading.Describe(Ship.Id,RefitRules.Slots(Ship.ShipTypeId,Book.Fitted),
                Ship.Hull,Ship.HullMax,Ship.Cargo,Ship.ShipTypeId,Book.Fitted);
            var context=new TradeContext(Player.Id,Player.Id,Book.Revision,Tick,Book.Day,true,
                Money,hold,Book.Town).ObserveWeather(68,Ship.Climate);
            var price=Market.PriceAt(context,side,good,count);
            var status=Market.Prepare(context,id,price.Quote,out var post).Status;
            if (status!=TradeStatus.Ready) throw new InvalidOperationException("trade "+id+" "+status);
            Db.WriteTransaction(()=>{Book.Record(post.Receipt);MarketStore.Write(Db,Player.Id,Book,post.Receipt);});
            Player.Money=post.MoneyAfter;
            Ship.Hull=post.HullAfter;
            if (post.CargoAfter==0) Ship.Cargo.Remove(good);
            else if(post.CargoAfter.HasValue) Ship.Cargo[good]=post.CargoAfter.Value;
        }

        internal SeaReceipt Sea(SeaTrade kind,string id,int solid=0,int chain=0,int grape=0,
            Dictionary<string,int> after=null,string battle=null)
        {
            SeaReceipt Change()
            {
                var manifest=after ?? SeaReceipt.Transfer(kind,Ship.ShipTypeId,Book.Fitted,Ship.Cargo);
                bool atPort=kind==SeaTrade.Outfit || kind==SeaTrade.Restock;
                return MarketStore.PostSea(Db,Book,Player,Ship,Trail,Site(),id,kind,
                    battle ?? (atPort ? null : Battle),solid,chain,grape,manifest);
            }
            SeaReceipt receipt=null;
            Db.WriteTransaction(()=>receipt=Change());
            Publish(receipt);
            return receipt;
        }

        private void Publish(SeaReceipt receipt)
        {
            Player.Money=receipt.MoneyAfter;
            Ship.Cannons=receipt.GunsAfter;
            Ship.Cargo=receipt.CargoAfter.ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal);
        }

        internal void ResolveSameTick()
        {
            var frame=Site();
            var q=new Dictionary<string,int>(Ship.Cargo);
            // Separate post-impact projection; no changes are applied to the active vessel before commit.
            var projected=ShipState.CreateNew(Ship.Id,ShipTypeSeed.Find(Ship.ShipTypeId),Player.Id);
            projected.CrewIds.AddRange(Ship.CrewIds);
            projected.Hull=Ship.Hull-12;
            projected.Cargo=q;
            projected.Cannons=Ship.Cannons;
            projected.Installed=Ship.Installed;
            projected.Upgrades=new Dictionary<string,int>(Ship.Upgrades);
            SeaReceipt paid=null;
            Db.WriteTransaction(()=>
            {
                MarketStore.PostHull(Db,Book,Player,Ship,Trail,frame,"broadside", "broadside",projected.Hull,q,null);
                MarketStore.PostSea(Db,Book,Player,projected,Trail,frame,"first",SeaTrade.Fire,Battle,1,0,0,q);
                var prize=SeaReceipt.Transfer(SeaTrade.Prize,Ship.ShipTypeId,Book.Fitted,q);
                paid=MarketStore.PostSea(Db,Book,Player,projected,Trail,frame,"settled",SeaTrade.Prize,Battle,0,0,0,prize);
            });
            var live=FishingBoat.Restore(frame.Boat);
            live.ApplyRefit(Book.Fitted);
            var load=new VesselLoading(live,projected.Hull,paid.CargoAfter.ToDictionary(p=>p.Key,p=>p.Value));
            projected.Cargo=load.Cargo;
            Require(MarketStore.MatchesApproved(Player,projected,Player,Ship,null,load,null,null,null,paid),
                "same-tick hull, fire and prize accepted together");
            Ship.Hull=projected.Hull;
            Publish(paid);
        }

        internal MarketBook Read()=>MarketStore.Read(Db,Player,Ship,Site(),Trail,out _);

        internal PassageReport Report()
        {
            var restored=Read();
            if (!Book.SameJournal(restored)) throw new InvalidOperationException("journal changed");
            var orders=PassageTrail.Ordered(Db,restored);
            Trail.ValidateOrders(orders);
            return PassageTrail.Project(Trail,Opening,orders,Player.Id,"report",Ship,Money,Crew,Site(),
                restored.Yard,restored.HullPostings,restored.Refits,restored.SeaOrders);
        }

        public void Dispose()
        {
            try
            {
                long wages=Trail.Payments.Sum(p=>p.Total);
                var row=new object[]{fixture,Money,wages,Ship.ShipTypeId,Ship.Hull,Ship.Cannons,Book.Solid,
                    Book.Chain,Book.Grape,Ship.Cargo.Values.Sum(),Weight,Book.PostingCount};
                File.AppendAllText("closing.csv",string.Join(",",row)+"\n");
            }
            finally { Db.Dispose(); }
        }
    }

    private static void Arms()
    {
        using var w=new World("same-tick");
        Reject(()=>w.Sea(SeaTrade.Outfit,"bad_type"),"no armament on a fishing boat");
        Reject(()=>w.Sea(SeaTrade.Prize,"no_departure"),"no prize before departure");
        w.Fit(TrialRefit.BilgePump,"old_pump");
        w.Exchange();
        w.Fit(TrialRefit.CargoRacks,"rack");
        int prior=w.Money;
        Reject(()=>w.Sea(SeaTrade.Restock,"early"),"must outfit before refill");
        w.Ship.LoadedCount=1;
        Reject(()=>w.Sea(SeaTrade.Outfit,"old_round"),"unclassified loaded items cannot be converted");
        w.Ship.LoadedCount=0;
        var outfit=w.Sea(SeaTrade.Outfit,"installation");
        Require(outfit.Charge==120 && outfit.GunsAfter==2 && w.Money==prior-120 &&
            w.Book.Solid==4 && w.Book.Chain==2 && w.Book.Grape==2,"pair costs 120 and includes 4/2/2");
        Reject(()=>w.Sea(SeaTrade.Outfit,"reinstall"),"no duplicate installation");
        Reject(()=>w.Sea(SeaTrade.Restock,"full"),"no charge for full magazine");
        Reject(()=>w.Sea(SeaTrade.Fire,"in_port",1),"cannot fire from port");
        w.Trade("buy",TradeSide.Buy,"sugar",10);
        w.Depart();
        Reject(()=>w.Sea(SeaTrade.Fire,"wrong_battle",1,battle:"unknown"),"wrong encounter refused");
        Reject(()=>w.Sea(SeaTrade.Fire,"wrong_round",1,1),"one attack cannot debit two items");
        Reject(()=>w.Sea(SeaTrade.Fire,"zero"),"one attack cannot be free");
        Reject(()=>w.Sea(SeaTrade.Fire,"negative",-1),"negative consumption refused");
        Reject(()=>w.Sea(SeaTrade.Fire,"item",1,after:Sugar(9)),"firing cannot take merchant cargo");
        Reject(()=>w.Sea(SeaTrade.Prize,"extra",after:new Dictionary<string,int>{{"sugar",10},{"rum",4}}),
            "opponent cannot transfer a fourth item");
        string first=w.Battle;
        w.ResolveSameTick();
        var firstRead=w.Report().Current;
        Require(w.Money==prior-120-139 && w.Ship.Cargo["sugar"]==10 && w.Ship.Cargo["rum"]==3 &&
            w.Book.Solid==3 && w.Ship.Hull==138 && w.Book.SeaClosed(first),"prize transfers three physical items and no silver");
        Require(firstRead.RefitSpend==396 && firstRead.YardSpend==2775 && firstRead.SeaSpend==120 &&
            firstRead.HullEvents==1 && firstRead.PrizeUnits==3 && firstRead.TradeResult==0,
            "separate costs and no phantom profit");
        Reject(()=>w.Sea(SeaTrade.Fire,"too_late",1),"cannot fire after settlement");
        for(int i=0;i<10;i++)Reject(()=>w.Sea(SeaTrade.Prize,"repeat_"+i),"prize already held "+i);
        w.Return();
        Reject(()=>w.Sea(SeaTrade.Restock,"before_pay"),"unpaid voyage blocks restock");
        w.Trade("dispose",TradeSide.Sell,"rum",3);
        var sold=w.Report().Current;
        Require(sold.UnitsWithoutCost==3 && sold.TradeResult==null && sold.PrizeUnits==3,
            "prize resale has unknown cost");
        w.Pay();
        var priorSalary=w.Money;
        var refill=w.Sea(SeaTrade.Restock,"one_shot");
        var report=w.Report();
        Require(refill.Charge==2 && w.Money==priorSalary-2 && report.Closed[0].SeaSpend==120 &&
            report.Current.SeaSpend==2 && report.Current.TradeResult==0 && report.Current.TradeCashChange==0,
            "refill after wages assigned to the next passage");
        w.Depart();
        for(int i=0;i<8;i++)
        {
            ++w.Tick;
            w.Sea(SeaTrade.Fire,"shot_"+i,i<4?1:0,i>=4&&i<6?1:0,i>=6?1:0);
        }
        Require(w.Book.Solid==0 && w.Book.Chain==0 && w.Book.Grape==0 &&
            SeaReceipt.RestockFee(0,0,0)==16,"all eight rounds consumed");
        Reject(()=>w.Sea(SeaTrade.Fire,"overspend",0,0,1),"empty magazine cannot fire");
        w.Sea(SeaTrade.Defeat,"lost");
        Require(w.Ship.Cargo["sugar"]==7,"defeat transfers three of ten");
        var loss=w.Report().Current;
        Require(loss.SurrenderedCost==41 && loss.SurrenderedUnits==3 && loss.KnownTradeResult==-41 &&
            loss.RemainingCost==98 && loss.LostCargoCost==0,"FIFO costs retained after second departure");
        w.Return();
        w.Pay();
        Require(w.Sea(SeaTrade.Restock,"replenish").Charge==16,"actual full replenishment");
        Require(w.Report().Closed.Count==2 && w.Book.SeaClosed(first) && w.Book.Guns==2,"replay two salaries and equipment");
    }

    private static void Loser()
    {
        using var w=new World("surrender",500);
        w.Trade("load",TradeSide.Buy,"sugar",10);
        w.Depart();
        int money=w.Money;
        var receipt=w.Sea(SeaTrade.Surrender,"surrender");
        var line=w.Report().Current;
        Require(receipt.Transferred["sugar"]==3 && w.Ship.Cargo["sugar"]==7 &&
            w.Money==money && line.SurrenderedCost==41 && line.TradeResult==-41 &&
            line.PrizeUnits==0 && line.TradeCashChange==-139,"original vessel surrenders by item count");
        w.Return();
        w.Pay();
        w.Depart();
        w.Sea(SeaTrade.Release,"release");
        Require(w.Report().Current.SurrenderedUnits==0 && w.Ship.Cargo["sugar"]==7,
            "release transfers nothing");
        w.Return();
        w.Pay();
        w.Depart();
        w.Sea(SeaTrade.Escape,"escape");
        Require(w.Report().Current.SeaSpend==0 && w.Ship.Cargo["sugar"]==7 &&
            w.Book.SeaClosed(w.Battle),"escape closes battle without bonus");
    }

    private static void Capacity()
    {
        // 样本按同一船货规格直接验证转移上界与数量守恒，不靠 UI 的预期余额倒推。
        string[] hulls={"small_fishing","sloop"};
        var combinations=0;
        foreach (var type in hulls)
        foreach (TrialRefit kit in Enum.GetValues(typeof(TrialRefit)))
        {
            var design=HullDesign.Find(type);
            if (!HullSurvey.Allows(design,kit)) continue;
            int limit=RefitRules.Slots(type,kit);
            for(int used=0;used<=limit;used++)
            {
                var inventory=Sugar(used);
                var prior=inventory.Values.Sum();
                var won=SeaReceipt.Transfer(SeaTrade.Prize,type,kit,inventory);
                int moved=won.TryGetValue("rum",out int n)?n:0;
                var surrendered=SeaReceipt.Transfer(SeaTrade.Surrender,type,kit,inventory);
                if(moved!=Math.Min(3,(limit-used)/2) || inventory.Values.Sum()!=prior ||
                    won.Values.Sum()!=prior+moved || surrendered.Values.Sum()!=used-(used+3)/4)
                    throw new Exception("Mismatch with occupancy "+type+" "+kit+" "+used);
                combinations++;
            }
        }
        Require(combinations==578,"all legal free slot counts on two types and six fittings");
        var mixed=new Dictionary<string,int> { ["tobacco"]=4,["sugar"]=3,["dye"]=1,["cocoa"]=2 };
        var rest=SeaReceipt.Transfer(SeaTrade.Defeat,"small_fishing",TrialRefit.None,mixed);
        Require(rest.Count==2 && rest["sugar"]==3 && rest["tobacco"]==4,"stable ordinal quarter");
        var unavailable=new Dictionary<string,int> { ["water"]=1 };
        Reject(()=>SeaReceipt.Transfer(SeaTrade.Surrender,"small_fishing",TrialRefit.None,unavailable),
            "protected stores are not trade cargo");
        Reject(()=>SeaReceipt.Transfer(SeaTrade.Prize,"sloop",TrialRefit.None,Sugar(121)),"overloaded input");
        Reject(()=>SeaReceipt.Transfer((SeaTrade)99,"sloop",TrialRefit.None,Sugar(1)),"unknown result");
        Reject(()=>SeaReceipt.RestockFee(5,0,0),"impossible magazine");
        Reject(()=>SeaReceipt.RestockFee(0,-1,0),"negative magazine");

        using var w=new World("rack");
        w.Exchange();
        w.Fit(TrialRefit.CargoRacks,"rails");
        w.Trade("sugar",TradeSide.Buy,"sugar",42);
        w.Trade("rum",TradeSide.Buy,"rum",38);
        w.Trade("leaf",TradeSide.Buy,"tobacco",12);
        w.Depart();
        w.Sea(SeaTrade.Prize,"chest");
        var report=w.Report().Current;
        Require(report.PrizeUnits==1 && w.Ship.Cargo["rum"]==39,"rack had room for only one unit");
        w.Return();
        w.Pay();
        w.Depart();
        w.Sea(SeaTrade.Prize,"full");
        Require(w.Report().Current.PrizeUnits==0 && w.Book.SeaClosed(w.Battle),
            "no room closes encounter with zero goods");
        Reject(()=>w.Sea(SeaTrade.Prize,"full_again"),"empty result still final");
    }

    private static void Bounds()
    {
        using(var low=new World("low",2775+119))
        {
            low.Exchange();
            Reject(()=>low.Sea(SeaTrade.Outfit,"no_cash"),"one silver short");
            Require(low.Read().Guns==0 && low.Money==119 && low.Book.SeaOrders.Count==0,"no debit on refused order");
        }
        using(var exact=new World("exact",2775+120))
        {
            exact.Exchange();
            exact.Sea(SeaTrade.Outfit,"last_coin");
            Require(exact.Report().Current.SeaSpend==120 && exact.Money==0,"last coin accepted");
        }
        using var w=new World("lifecycle");
        w.Exchange();
        w.Fit(TrialRefit.Sailcloth,"sail");
        Reject(()=>w.Sea(SeaTrade.Outfit,"sail"),"refit ID cannot also buy equipment");
        Reject(()=>w.Sea(SeaTrade.Outfit,"swap"),"exchange ID cannot also buy equipment");
        Reject(()=>w.Sea(SeaTrade.Outfit,"wrong",battle:"fake"),"port order cannot carry encounter identifier");
        w.Sea(SeaTrade.Outfit,"equipment");
        Require(w.Report().Current.SeaSpend==120,"equipment confirmed");
        w.Depart();
        Reject(()=>w.Sea(SeaTrade.Fire,"equipment",1),"same installation and shot identifier refused");
        w.Sea(SeaTrade.Fire,"one",1);
        Reject(()=>w.Sea(SeaTrade.Fire,"two",1),"second shot on same step refused");
        ++w.Tick;
        Reject(()=>w.Sea(SeaTrade.Fire,"one",1),"same shot identifier cannot be reused");
        Reject(()=>w.Sea(SeaTrade.Restock,"at_sea"),"no restock at sea");
        Reject(()=>w.Sea(SeaTrade.Escape,"late",after:Sugar(1)),"escape grants no goods");
        w.Sea(SeaTrade.Escape,"fled");
        Require(w.Report().Current.PrizeUnits==0 && w.Read().Solid==3,"failed orders leave magazine unchanged");
    }

    private static void Wreck()
    {
        using var w=new World("wreck");
        w.Exchange();
        w.Sea(SeaTrade.Outfit,"install");
        w.Trade("cargo",TradeSide.Buy,"sugar",10);
        w.Depart();
        w.Sea(SeaTrade.Fire,"shot",0,1);
        w.Db.WriteTransaction(()=>MarketStore.PostHull(w.Db,w.Book,w.Player,w.Ship,w.Trail,w.Site(),
            "lost","wreck",0,Sugar(0),null));
        w.Ship.Hull=0;
        w.Ship.Cargo.Clear();
        Require(w.Book.SeaClosed(w.Battle) && w.Report().Current.LostCargoCost==139 &&
            w.Read().AwaitingTow,"wreck closes open battle, charges cargo once");
        Reject(()=>w.Sea(SeaTrade.Prize,"reward"),"no prize while sunk");
        w.Db.WriteTransaction(()=>MarketStore.PostHull(w.Db,w.Book,w.Player,w.Ship,w.Trail,w.Site(),
            "towed","tow",0,Sugar(0),null));
        var journal=w.Read();
        Require(journal.SeaClosed(w.Battle) && !journal.AwaitingTow && journal.Guns==2 && journal.Chain==1,
            "tow retains installed equipment and fired ammunition");
        Reject(()=>w.Sea(SeaTrade.Prize,"towed_prize"),"tow cannot reopen ended encounter");
    }

    private static void Atomic()
    {
        using var w=new World("atomic");
        w.Exchange();
        int old=w.Money;
        w.Db.Execute("CREATE TRIGGER stop_update BEFORE UPDATE ON market_state BEGIN SELECT RAISE(ABORT,'reject'); END;");
        Reject(()=>w.Sea(SeaTrade.Outfit,"attempt"),"failed update aborts entire transaction");
        w.Db.Execute("DROP TRIGGER stop_update");
        w.Book=w.Read();
        Require(w.Book.SeaOrders.Count==0 && w.Book.Guns==0 && old==w.Money,"unpublished work discarded after error");
        w.Sea(SeaTrade.Outfit,"attempt");
        w.Depart();
        w.Db.Execute("CREATE TRIGGER stop_final BEFORE INSERT ON asset_postings WHEN NEW.source_id='settled' "+
            "BEGIN SELECT RAISE(ABORT,'reject'); END;");
        Reject(()=>w.ResolveSameTick(),"simultaneous hull and prize writes aborted");
        w.Db.Execute("DROP TRIGGER stop_final");
        w.Book=w.Read();
        Require(w.Book.HullPostingCount==0 && w.Book.Solid==4 && w.Ship.Hull==150 &&
            w.Ship.Cargo.Count==0 && w.Money==old-120 && !w.Book.SeaClosed(w.Battle),"rollback left no partial settlement");
        w.ResolveSameTick();
        Require(w.Read().Solid==3 && w.Ship.Cargo["rum"]==3 && w.Report().Current.PrizeUnits==3,
            "retry of same encounter delivered once");
        foreach (var name in new[]{"number","owner","type","ship","tick","battle","sequence","through","revision",
            "before","after","fee","spentSolid","spentChain","spentGrape","solid","grape","chain","installed","cargoBefore","cargoAfter"})
        {
            w.Db.Execute("SAVEPOINT variant");
            try
            {
                w.Db.Execute("UPDATE market_state SET town_json=json_remove(town_json,'$.seaV1[2]."+name+"')");
                Reject(()=>w.Read(),"missing field rejected "+name);
            }
            finally { w.Db.Execute("ROLLBACK TO variant; RELEASE variant;"); }
        }
        Require(w.Read().SameJournal(w.Book) && w.Db.Query("PRAGMA foreign_key_check").Count==0,
            "restored baseline remains valid after controls");
    }

    private static void Window()
    {
        using var w=new World("berth");
        w.Exchange();
        w.Sea(SeaTrade.Outfit,"install");
        void Broadside(string id)
        {
            w.Db.WriteTransaction(()=>MarketStore.PostHull(w.Db,w.Book,w.Player,w.Ship,w.Trail,w.Site(),
                id,"broadside",w.Ship.Hull-12,w.Ship.Cargo,null));
            w.Ship.Hull-=12;
        }
        Reject(()=>Broadside("at_port"),"encounter damage denied before departure");
        w.Depart();
        Broadside("struck");
        Require(w.Read().HullPostingCount==1 && w.Ship.Hull==138,"valid damage before player's first shot");
        w.Sea(SeaTrade.Fire,"shot",0,0,1);
        w.Return();
        ++w.Tick;
        Reject(()=>w.Sea(SeaTrade.Prize,"dock_bonus"),"cannot claim after reaching home");
        Reject(()=>Broadside("dock_damage"),"no ship combat damage on the pier");
        w.Sea(SeaTrade.Escape,"moored_escape");
        Require(w.Read().SeaClosed(w.Battle) && w.Book.Grape==1 && w.Report().Current.SeaSpend==120,
            "return mark precedes escape, no reward or duplicate use");
        w.Pay();
        w.Depart();
        w.Sea(SeaTrade.Release,"decline");
        Reject(()=>Broadside("late_damage"),"incoming damage refused after encounter already closed");
        Require(w.Ship.Hull==138 && w.Read().HullPostingCount==1 && w.Report().Current.HullEvents==0,
            "no retroactive damage from closed encounter");
        w.Return();
        w.Pay();
        w.Depart();
        Broadside("broadside_only");
        w.Db.WriteTransaction(()=>MarketStore.PostHull(w.Db,w.Book,w.Player,w.Ship,w.Trail,w.Site(),
            "wreck_without_firing","wreck",0,Sugar(0),null));
        w.Ship.Hull=0;
        Require(w.Read().SeaClosed(w.Battle) && w.Book.AwaitingTow,
            "incoming damage then wreck closes without player fire");
    }

    private static void EmptyAndUnknown()
    {
        using var w=new World("unknown");
        w.Depart();
        w.Sea(SeaTrade.Surrender,"empty");
        Require(w.Report().Current.SurrenderedUnits==0 && w.Book.SeaClosed(w.Battle),
            "empty cargo still ends an encounter");
        w.Return();
        w.Pay();
        w.Depart();
        w.Sea(SeaTrade.Prize,"gain");
        w.Return();
        w.Pay();
        w.Depart();
        w.Sea(SeaTrade.Defeat,"lose");
        var line=w.Report().Current;
        Require(line.SurrenderedUnits==1 && line.UnknownSurrenderedUnits==1 && line.SurrenderedCost==0 &&
            line.TradeResult==null && w.Ship.Cargo["rum"]==2,"prize inventory lost in a later voyage retains unknown cost");
    }

    private static void SuppliesAndCombat()
    {
        using var w=new World("provisions");
        w.Exchange();
        w.Fit(TrialRefit.CargoRacks,"cargo");
        w.Sea(SeaTrade.Outfit,"outfit");
        w.Trade("goods",TradeSide.Buy,"sugar",10);
        var ship=w.Ship;
        ship.Provisions=Whalebone.Systems.Survival.SupplyState.Open(w.Tick,2,ship.Supplies);
        var hold=VesselLoading.Describe(ship.Id,132,ship.Hull,ship.HullMax,ship.Cargo,ship.ShipTypeId,w.Book.Fitted);
        var counter=new TradeContext(w.Player.Id,w.Player.Id,w.Book.Revision,w.Tick,w.Book.Day,true,
            w.Money,hold,w.Book.Town);
        var quote=ProvisionRulesV1.Quote(counter,w.Book.Provisions,ProvisionKind.Water,2);
        Require(ProvisionRulesV1.Prepare(counter,w.Book.Provisions,"water",quote.Quote,out var post)==TradeStatus.Ready,
            "provision receipt follows refit and ordnance");
        w.Db.WriteTransaction(()=>
        {
            ship.Provisions.Receive("water",ProvisionKind.Water,2);
            w.Book.Record(post.Receipt);
            MarketStore.Write(w.Db,w.Player.Id,w.Book,post.Receipt);
        });
        w.Player.Money=post.MoneyAfter;
        ship.Supplies=ship.Provisions.ExportStores();
        int previous=w.Money;
        w.Depart();
        w.Sea(SeaTrade.Fire,"opening",1);
        w.Sea(SeaTrade.Surrender,"close");
        var report=w.Report().Current;
        Require(w.Read().Provisions.Orders==1 && ship.Provisions.Water==22 && w.Money==previous &&
            w.Ship.Cargo["sugar"]==7 && report.SurrenderedCost==41 && report.SeaSpend==120 &&
            report.ProvisionSpend==-quote.Quote.Delta && report.YardSpend==2775 && report.RefitSpend==360 &&
            report.OperatingBeforeWages==-41+quote.Quote.Delta,
            "provisions, sea costs, transfer, rack and exchange keep separate amounts");
        w.Return();
        w.Pay();
        Require(w.Report().Closed.Single().SeaSpend==120 && w.Report().Current.ProvisionSpend==0,
            "wages settle voyage with supplies and combat together");
    }

    public static void Main()
    {
        if (!File.Exists(".prize-book")) throw new IOException("Run from an isolated directory");
        File.WriteAllText("closing.csv","fixture,cash,wages,ship,hull,guns,solid,chain,grape,units,kg,postings\n");
        Arms();
        Loser();
        Capacity();
        Bounds();
        Wreck();
        Atomic();
        Window();
        EmptyAndUnknown();
        SuppliesAndCombat();
        Console.WriteLine("Checks "+checks);
    }
}
