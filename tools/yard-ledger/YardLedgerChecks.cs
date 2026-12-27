using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;

internal static class YardLedgerChecks
{
    static int tests;
    static void Check(bool ok, string label)
    {
        if (!ok) throw new Exception(label);
        ++tests;
        Console.WriteLine("PASS " + label);
    }

    static VoyageSnapshot At(string type, long tick, int kilograms = 0, IslandSite site = null)
    {
        site ??= IslandChart.Town;
        var boat = FishingBoat.AtBerth(site, type, kilograms);
        if (tick > 0) boat.Step(new WeatherClock(68,tick,WeatherModel.Coastal).Current, new SeaSampler(), IslandChart.CanOccupy);
        return new VoyageSnapshot(68,tick,boat.ExportSnapshot(),"shore",site.LandingX,site.LandingY,site.LandingZ,0);
    }

    static void Throws(Action check, string label)
    {
        try { check(); }
        catch (Exception e) when (e is InvalidDataException || e is InvalidOperationException ||
            e is ArgumentException || e is FormatException || e is OverflowException || e is KeyNotFoundException)
        { Check(true,label); return; }
        throw new Exception("Unexpected acceptance " + label);
    }

    static void Open(string name, string type="small_fishing", int funds=500, int hull=60)
    {
        var file=Path.GetFullPath(name+".db");
        if (File.Exists(file)) throw new IOException("New lab required");
        SaveSystem.DbPath = file;
        SaveSystem.LegacyDbPath = null;
        SaveSystem.NewGame(new NewGameParams { CaptainName="试航", ShipTypeId=type });
        if (funds!=500 || hull!=60)
        {
            // Synthetic funded/damaged opening only, before registration or any posting.
            using var db = new SqliteDb(file);
            var data = SaveJson.ParseDict((string)db.Query("SELECT opening_json FROM market_state")[0]["opening_json"]);
            data["money"] = funds;
            data["hull"] = hull;
            db.WriteTransaction(() =>
            {
                db.Execute("UPDATE players SET money=?",funds);
                db.Execute("UPDATE ships SET hull=?",hull);
                db.Execute("UPDATE market_state SET opening_json=?",SaveJson.Stringify(data));
            });
            Check(SaveSystem.LoadCurrent(SaveSystem.Preview()),"cold synthetic opening " + name);
        }
    }

    static VoyageSnapshot Here(FishingBoat boat)
    {
        var site=IslandChart.Town;
        return new VoyageSnapshot(68,boat.LastTick,boat.ExportSnapshot(),"shore",site.LandingX,site.LandingY,site.LandingZ,0);
    }

    static void SailAndPay(FishingBoat boat, string confirmation)
    {
        var town=IslandChart.Town;
        var type=boat.ShipTypeId;
        var clock=new WeatherClock(68,boat.LastTick,WeatherModel.Coastal);
        var water=new SeaSampler(false);
        bool helm=true;
        VoyageSnapshot Capture()=>helm ? new VoyageSnapshot(68,clock.Tick,boat.ExportSnapshot(),"helm",
            -1.1,type=="sloop" ? 1.1 : .51,0,90) : Here(boat);
        var log=SaveSystem.OpenPassageLog(boat,Capture);
        boat.AssignHelm(HelmSource.Player);
        boat.Command(HelmSource.Player,VesselCommand.WeighAnchor);
        void Step(double effort)
        {
            if(boat.Row(HelmSource.Player,effort,0)!=VesselCommandResult.Applied ||
               boat.Step(clock.Next,water,(x,z,h)=>IslandChart.CanOccupy(type,x,z,h))!=VesselStepResult.Advanced)
                throw new InvalidOperationException("failed sailing step "+clock.Tick);
            clock.Advance();
        }
        long limit=clock.Tick+60000;
        while(!log.OutsideHarbor(town.Id) && clock.Tick<limit)Step(1);
        var departure=log.Observe();
        Check(departure==PassageStatus.Departed,"physical departure "+type+" "+departure);
        double start=town.MoorX(type);
        while((boat.X-start>.16 || boat.Speed>.7) && clock.Tick<limit)
        {
            double target=Math.Min(.85,Math.Sqrt(Math.Max(.001,(boat.X-start)*.1)));
            Step(Math.Max(-1,Math.Min(1,(-target-boat.VelocityEast)*8)));
        }
        Check(boat.Command(HelmSource.Player,VesselCommand.DropAnchor)==VesselCommandResult.Applied &&
              IslandChart.MooredAt(boat)==town,"physical return "+type+" tick="+clock.Tick);
        var arrival=log.Observe();
        Check(arrival==PassageStatus.Returned,"return logged "+type+" "+arrival);
        boat.AssignHelm(HelmSource.None);
        helm=false;
        if(type=="small_fishing")
        {
            var blocked=SaveSystem.OpenTradeHost(boat,Capture,()=>Goods.Town).ReviewSloop();
            Check(blocked?.Status==YardStatus.PassageOpen && !blocked.CanPay,"unpaid return cannot upgrade");
        }
        var report=log.Read();
        Check(report!=null && report.CanConfirm,"ready for wages "+type);
        var before=GameState.CurrentPlayer.Money;
        var outcome=log.Confirm(confirmation,report,PayChoice.Wages);
        Check(outcome==PassageStatus.Confirmed && GameState.CurrentPlayer.Money==before-1 &&
              log.FindPayment(confirmation).MoneyAfter==before-1,"payroll on "+type+" "+outcome);
    }

    static void Integration()
    {
        Open("native","sloop");
        Check(SaveSystem.Preview().Status==SaveStatus.LegacyReadOnly,"native unregistered seed readable");
        var nativeSite=At("sloop",1);
        var nativeLog=PassageTrail.Start(GameState.CurrentPlayer.Id,GameState.CurrentShip.Id,"registered",
            GameState.CurrentShip.CrewIds.ToArray(),nativeSite,Array.Empty<TradeReceipt>());
        using(var native=new SqliteDb(SaveSystem.DbPath,readOnly:true))
        {
            Throws(()=>MarketStore.Read(native,GameState.CurrentPlayer,GameState.CurrentShip,nativeSite,nativeLog,out _),
                   "registered native sloop without exchange rejected");
        }
        Open("normal");
        var boat=FishingBoat.Restore(At("small_fishing",10).Boat);
        var unready=SaveSystem.OpenTradeHost(boat,()=>Here(boat),()=>Goods.Town);
        Check(unready.ReviewSloop()?.CanPay!=true,"unregistered cannot purchase");
        var register=SaveSystem.OpenPassageLog(boat,()=>Here(boat)).Observe();
        Check(register==PassageStatus.Registered,"initial registered "+register);
        var broke=unready.ReviewSloop();
        Check(broke!=null && !broke.CanPay && broke.Price.Due==2775 &&
              unready.AcceptSloop(broke)==DeliveryResult.CannotPay, "budget does not suppress estimate");
        Open("predeparture","small_fishing",2775);
        var initial=At("small_fishing",0);
        var early=FishingBoat.Restore(initial.Boat);
        var log=SaveSystem.OpenPassageLog(early,()=>initial);
        Check(log.Observe()==PassageStatus.Registered,"tick zero registration");
        var kiosk=SaveSystem.OpenTradeHost(early,()=>initial,()=>Goods.Town);
        var reviewed=kiosk.ReviewSloop();
        Check(reviewed?.CanPay==true && reviewed.Price.Due==2775,"exact funds before first departure");
        var delivered=kiosk.AcceptSloop(reviewed);
        Check(delivered==DeliveryResult.Applied && GameState.CurrentPlayer.Money==0,
              "first departure upgrade and zero balance "+delivered);
        Check(SaveSystem.LoadCurrent(SaveSystem.Preview()),"cold read with no prior orders or payroll");
        var nn=FishingBoat.Restore(GameState.Voyage.Boat);
        var preparatory=SaveSystem.OpenPassageLog(nn,()=>Here(nn)).Read();
        Check(preparatory!=null && preparatory.Current.YardSpend==2775 && preparatory.Current.CashAfter==0 &&
            preparatory.Current.TradeResult==0,"empty opening segment contains only yard expense");
        Open("funded","small_fishing",9000,42);
        var ship=GameState.CurrentShip;
        var owner=GameState.CurrentPlayer;
        var vessel=FishingBoat.Restore(At("small_fishing",20).Boat);
        Check(SaveSystem.OpenPassageLog(vessel,()=>Here(vessel)).Observe()==PassageStatus.Registered,"register funded");
        var host=SaveSystem.OpenTradeHost(vessel,()=>Here(vessel),()=>Goods.Town);
        var market=new Market(host);
        var price=market.Quote(TradeSide.Buy,"sugar",10);
        var purchase=market.Execute("sugar_before",price.Quote);
        Check(owner.Money==8861 && ship.Cargo["sugar"]==10,"old cargo order "+purchase.Status);
        var fix=market.Quote(TradeSide.Repair,"hull",3);
        var r=market.Execute("repair_before",fix.Quote);
        Check(ship.Hull==45,"repair before yard "+r.Status);
        var over=new Market(host).Quote(TradeSide.Buy,"rum",21);
        Check(over.Status==TradeStatus.Ready && market.Execute("too_large",over.Quote).Status==TradeStatus.Capacity,"old slots enforce capacity");
        SailAndPay(vessel,"first_wages");
        var prior=owner.Money;
        var offer=host.ReviewSloop();
        Check(offer?.CanPay==true && offer.Price.Allowance==168 && offer.Price.Due==2832 && offer.CargoKg==180,
            "live damaged trade-in amount "+offer?.Status);
        void Sql(string sql)
        {
            using var db=new SqliteDb(SaveSystem.DbPath);
            db.Execute(sql);
        }
        Sql("CREATE TRIGGER fail_yard BEFORE UPDATE ON market_state BEGIN SELECT RAISE(ABORT,'no post'); END;");
        var rejected=host.AcceptSloop(offer);
        Check(rejected==DeliveryResult.SaveFailed && owner.Money==prior && ship.ShipTypeId=="small_fishing" &&
              ship.Cargo["sugar"]==10 && SaveSystem.Preview().Status==SaveStatus.Ready,
              "transaction rollback preserves old money and cargo "+rejected);
        using(var db=new SqliteDb(SaveSystem.DbPath,readOnly:true))
            Check((long)db.Query("SELECT count(*) AS n FROM asset_postings WHERE kind='shipyard-v1'")[0]["n"]==0,
                  "rolled back shipyard posting");
        Sql("DROP TRIGGER fail_yard");
        Check(host.AcceptSloop(offer)!=DeliveryResult.Applied,"failed authorization cannot replay");
        offer=host.ReviewSloop();
        var accept=host.AcceptSloop(offer);
        Check(accept==DeliveryResult.Applied,"delivery "+accept);
        Check(host.AcceptSloop(offer)!=DeliveryResult.Applied,"same offer not payable twice");
        Check(GameState.CurrentPlayer.Id==owner.Id && GameState.CurrentShip.Id==ship.Id &&
            GameState.CurrentShip.ShipTypeId=="sloop" && GameState.CurrentPlayer.Money==prior-2832 &&
            GameState.CurrentShip.Hull==150 && GameState.CurrentShip.Cargo["sugar"]==10 &&
            GameState.CurrentShip.CrewIds[0]==ship.CrewIds[0],"new hull same registration cargo and roster");
        Check(SaveSystem.LoadCurrent(SaveSystem.Preview()),"cold read after delivery");
        var next=FishingBoat.Restore(GameState.Voyage.Boat);
        var rebound=SaveSystem.OpenTradeHost(next,()=>Here(next),()=>Goods.Town);
        var report=SaveSystem.OpenPassageLog(next,()=>Here(next)).Read();
        Check(report!=null && report.Current.YardSpend==2832 && report.Current.TradeCashChange==0 && report.Closed.Count==1 && report.Closed[0].YardSpend==0 && report.Closed[0].CashAfter==prior &&
            report.Current.CashAfter==prior-2832,"yard expenditure separate from trade");
        Check(rebound.FindReceipt("sugar_before")?.Quote.ShipId==ship.Id && rebound.ReviewSloop()?.CanPay!=true,
              "receipt history and second upgrade denied");
        var later=new Market(rebound);
        var ask=later.Quote(TradeSide.Sell,"sugar",10);
        var sale=later.Execute("sugar_after",ask.Quote);
        Check(GameState.CurrentShip.Cargo.Count==0 && GameState.CurrentPlayer.Money==prior-2832+ask.Quote.Delta,
              "sale after yard "+sale.Status);
        var bigger=later.Quote(TradeSide.Buy,"rum",21);
        Check(bigger.Status==TradeStatus.Ready && later.Execute("larger_cargo",bigger.Quote).Status==TradeStatus.Applied &&
            next.CargoMass==504,"sloop accepts 42 slots and carries real 504 kg");
        Check(SaveSystem.LoadCurrent(SaveSystem.Preview()),"cold read after trade");
        var fresh=FishingBoat.Restore(GameState.Voyage.Boat);
        SailAndPay(fresh,"second_wages");
        Check(SaveSystem.LoadCurrent(SaveSystem.Preview()),"cold read after second payroll");
        var final=FishingBoat.Restore(GameState.Voyage.Boat);
        var finalReport=SaveSystem.OpenPassageLog(final,()=>Here(final)).Read();
        Check(finalReport!=null && finalReport.Closed.Count==2 && finalReport.Closed[0].YardSpend==0 &&
             finalReport.Closed[1].YardSpend==2832 && finalReport.Current.YardSpend==0 &&
             finalReport.Closed[1].Payment.MoneyAfter==GameState.CurrentPlayer.Money,
             "both payroll records projected around yard purchase");
    }

    static void PreviewChecks()
    {
        var ship=ShipState.CreateNew("registered_ship",ShipTypeSeed.Find("small_fishing"),"owner");
        var player=PlayerState.CreateNew("owner","试航");
        player.ShipId=ship.Id;
        player.Money=2775;
        var book=MarketBook.Empty();
        var start=At("small_fishing",0);
        var trail=PassageTrail.Start(player.Id,ship.Id,"opening",Array.Empty<string>(),start,Array.Empty<TradeReceipt>());
        var status=MarketStore.PreviewYard(book,player,ship,trail,start,out var preview);
        Check(status==YardStatus.Ready && preview.Affordable && preview.ProjectedBalance==0,"legal tick-zero opening");
        Check(MarketStore.PreviewYard(book,player,ship,trail,At("small_fishing",1,0,IslandChart.Village),out _)
              ==YardStatus.NoAccess,"village delivery blocked");
        ship.Hull=30;
        var day19=At("small_fishing",1179999);
        var day20=At("small_fishing",1180000);
        Check(MarketStore.PreviewYard(book,player,ship,trail,day19,out var earlier)==YardStatus.Ready &&
              earlier.Allowance==112,"day nineteen appraisal");
        Check(MarketStore.PreviewYard(book,player,ship,trail,day20,out var later)==YardStatus.Ready &&
              later.Allowance==111 && !later.Affordable && later.ProjectedBalance==-114,
              "day twenty depreciation and true hull");
        Throws(()=>MarketStore.PrepareYard(book,player,ship,trail,day20,"broke"),"no credit on shortfall");
        Check(book.Yard==null && book.Day==0 && book.PostingCount==0 && player.Money==2775,
              "preview never advances or mutates");
        player.Money=6000;
        ship.Cargo.Add("sugar",1);
        Check(MarketStore.PreviewYard(book,player,ship,trail,day20,out _)==YardStatus.InvalidManifest,
              "live cargo weight required");
        ship.Cargo.Clear();
        var receipt=MarketStore.PrepareYard(book,player,ship,trail,day20,"valid");
        Check(receipt.AgeDays==20 && receipt.Due==2889 && receipt.Revision==21 && receipt.PostingSequence==1,
            "depreciation receipt");
        var stale=MarketBook.Empty();
        stale.RecordPayroll();
        Throws(()=>stale.RecordYard(receipt),"wrong posting sequence");
        book.RecordYard(receipt);
        Check(book.Revision==22 && book.Count==0 && book.PostingCount==1,"only posting cursor advances");
        Throws(()=>book.RecordYard(receipt),"second delivery");
        var wrong=new TradeCosts(6000,ship.Cargo,Array.Empty<TradeReceipt>(),receipt);
        wrong.Through(0,0);
        Throws(()=>wrong.VerifyEnd(6000,ship.Cargo),"unassigned yard spending cannot vanish");
        var wounded=VesselLoading.Describe("ship",120,147,150,ship.Cargo,"sloop");
        var context=new TradeContext("owner","owner",book.Revision,day20.Tick,20,true,6000,wounded,book.Town);
        var ask=Market.PriceAt(context,TradeSide.Repair,"hull",3);
        Check(ask.Status==TradeStatus.Ready && Market.Prepare(context,"fix",ask.Quote,out var post).Status==TradeStatus.Ready &&
              post.HullAfter==150 && post.MoneyAfter<6000,"sloop repairs to actual 150 maximum");
    }

    static void NegativeChecks()
    {
        var main=SaveSystem.DbPath;
        int n=0;
        void Break(string label,Action<SqliteDb> change)
        {
            string copy=Path.GetFullPath("bad_"+(++n)+".db");
            File.Copy(main,copy);
            using(var db=new SqliteDb(copy))change(db);
            var before=File.ReadAllBytes(copy);
            SaveSystem.DbPath=copy;
            var status=SaveSystem.Preview().Status;
            Check(status==SaveStatus.Corrupt && before.SequenceEqual(File.ReadAllBytes(copy)),
                  "reject and preserve "+label+" "+status);
            SaveSystem.DbPath=main;
        }
        foreach(string field in new[]{"id","owner","ship","port","from","to","passage","number","through",
                "sequence","revision","tick","age","hull","before","charge","allowance","due","after","seal","extra","missing"})
        {
            Break("yard."+field,db=>
            {
                var data=SaveJson.ParseDict((string)db.Query("SELECT town_json FROM market_state")[0]["town_json"]);
                var row=(Dictionary<string,object>)data["shipyardV1"];
                if(field=="extra")row.Add("extra",0);
                else if(field=="missing")data.Remove("shipyardV1");
                else row[field]=row[field] is long a ? a+1 : "different";
                db.Execute("UPDATE market_state SET town_json=?",SaveJson.Stringify(data));
            });
        }
        Break("adulterated target type",db=>db.Execute("UPDATE ships SET ship_type_id='small_fishing'"));
        Break("old capacity altered",db=>db.Execute("UPDATE ship_type_defs SET cargo_max=120 WHERE id='small_fishing'"));
        Break("new maximum altered",db=>db.Execute("UPDATE ship_type_defs SET hull_max=200 WHERE id='sloop'"));
        Break("new price altered",db=>db.Execute("UPDATE ship_type_defs SET price=2999 WHERE id='sloop'"));
        Break("payment erased",db=>db.Execute("DELETE FROM asset_postings WHERE kind='shipyard-v1'"));
        Break("posting moved",db=>db.Execute("UPDATE asset_postings SET tick=tick+1 WHERE kind='shipyard-v1'"));
        Break("receipt ID changed",db=>db.Execute("UPDATE asset_postings SET source_id='renamed' WHERE kind='shipyard-v1'"));
        Break("extra yard",db=>db.Execute("INSERT INTO asset_postings SELECT player_id,MAX(sequence)+1,'shipyard-v1','second',MAX(tick) FROM asset_postings GROUP BY player_id"));
        Break("money refunded",db=>db.Execute("UPDATE players SET money=money+2832"));
        Break("opening swapped",db=>
        {
            var row=SaveJson.ParseDict((string)db.Query("SELECT opening_json FROM market_state")[0]["opening_json"]);
            row["type"]="sloop";row["max_hull"]=150;row["slots"]=120;
            db.Execute("UPDATE market_state SET opening_json=?",SaveJson.Stringify(row));
        });
        Break("second payroll changed",db=>db.Execute("UPDATE asset_postings SET source_id='artist' WHERE source_id='second_wages'"));
        Break("unknown source",db=>db.Execute("UPDATE asset_postings SET kind='other-v1' WHERE kind='shipyard-v1'"));
        Break("old trade after replacement",db=>db.Execute("UPDATE trade_receipts SET units=21 WHERE order_id='sugar_before'"));
        Check(SaveSystem.Preview().Status==SaveStatus.Ready,"untouched positive still valid");
    }

    public static int Main()
    {
        try { Run(); return 0; }
        catch(Exception e) { Console.WriteLine(e); return 1; }
    }
    static void Run()
    {
        if (!File.Exists(".yard-lab")) throw new InvalidOperationException("Use the isolated run.py launcher");
        Check(At("small_fishing",10).BerthId == Goods.Town,"initial mooring");
        Check(At("sloop",10).BerthId == Goods.Town,"replacement mooring");
        PreviewChecks();
        Integration();
        NegativeChecks();
        Console.WriteLine("Checks passed " + tests);
    }
}




