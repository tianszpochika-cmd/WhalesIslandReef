using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;

namespace Save.Tests
{
#if !UNITY_5_3_OR_NEWER
    [NonParallelizable]
#endif
    public sealed class PumpHostTests
    {
        private string folder,file;
        private WeatherClock time;
        private FishingBoat boat;
        private SaveSystem.SavedHullHost hull;
        private SaveSystem.SavedTradeHost shop;
        private SaveSystem.SavedSupplyHost stores;
        private SaveSystem.SavedWatchHost watch;
        private SaveSystem.SavedEventHost events;
        private readonly SeaSampler sea=new SeaSampler();
        private bool ashore;
        private int balance;
        private static IslandSite Town=>IslandChart.Town;
        private static ShipState Ship=>GameState.CurrentShip;
        private const HelmSource Player=HelmSource.Player;

        [TearDown] public void Close()
        {
            GameState.Reset();
            SaveSystem.DbPath=SaveSystem.LegacyDbPath=null;
            if (folder!=null && Directory.Exists(folder)) Directory.Delete(folder,true);
        }

        private VoyageSnapshot Capture() => ashore
            ? new VoyageSnapshot(time.Seed,time.Tick,boat.ExportSnapshot(),"shore",Town.LandingX,Town.LandingY,Town.LandingZ,90)
            : new VoyageSnapshot(time.Seed,time.Tick,boat.ExportSnapshot(),"helm",-1.1,.51,0,90);

        private void Bind()
        {
            hull=SaveSystem.OpenHullHost(boat,time,Capture);
            shop=SaveSystem.OpenTradeHost(boat,Capture,()=>ashore?Goods.Town:null);
            stores=SaveSystem.OpenSupplyHost(boat,Capture,()=>false);
            watch=SaveSystem.OpenWatchHost(boat,time,()=>null,()=>true);
            events=SaveSystem.OpenEventHost(boat,time,Capture,stores,watch);
        }

        private void Restore()
        {
            GameState.Reset();
            var p=SaveSystem.Preview();
            Assert.AreEqual(SaveStatus.Ready,p.Status);
            Assert.IsTrue(SaveSystem.LoadCurrent(p));
            var saved=GameState.Voyage;
            ashore=saved.Mode=="shore";
            time=new WeatherClock(saved.Seed,saved.Tick,Ship.Climate);
            boat=FishingBoat.Restore(saved.Boat);
            Assert.AreEqual(TrialRefit.None,boat.Fitted);
            Bind();
            Assert.AreEqual(TrialRefit.BilgePump,boat.Fitted);
            Assert.AreEqual(7,hull.Read().AutoPump);
            Assert.AreEqual(balance,GameState.CurrentPlayer.Money);
            Assert.AreEqual(SaveSystem.GetCargoMassKg(Ship),boat.CargoMass);
            using var db=new SqliteDb(file,true);
            Assert.AreEqual(1,db.Query("SELECT sequence FROM asset_postings WHERE kind='refit-v1'").Count);
        }

        private void Checkpoint()
        {
            var before=hull.Read();
            var t=time.Tick;
            var draft=boat.Draft;
            SaveSystem.SaveVoyage(Capture());
            Restore();
            var after=hull.Read();
            Assert.AreEqual(t,time.Tick);
            Assert.AreEqual(before.Water,after.Water);
            Assert.AreEqual(before.Leak,after.Leak);
            Assert.AreEqual(before.Job,after.Job);
            Assert.AreEqual(before.WorkSeconds,after.WorkSeconds);
            Assert.AreEqual(before.Patched,after.Patched);
            Assert.AreEqual(draft,boat.Draft);
        }

        private HullNotice Step()
        {
            time.Advance();
            var motion=boat.Step(time.Current,sea,IslandChart.CanOccupy);
            if(motion==VesselStepResult.OutOfSequence || motion==VesselStepResult.InvalidEnvironment)Assert.Fail("invalid motion");
            if(!watch.Advance())Assert.Fail("watch "+time.Tick);
            var n=hull.Step();
            if(hull.NeedsRetry || n==HullNotice.Refused)Assert.Fail("refused "+time.Tick);
            if(!hull.Sunk){
                if(time.Tick>=stores.NextDueTick)stores.Advance();
                if(time.Tick>=events.NextDueTick)events.Step();
                if(stores.RequiresReload || events.RequiresReload)Assert.Fail("boundary "+time.Tick);
            }
            return n;
        }

        private void Until(long tick)
        {
            while (time.Tick<tick)
            {
                if (hull.Sunk) Assert.Fail("无法推进已经沉没的船只");
                Step();
            }
        }

        private void BuyPumpAndHit(int count,int seed,int start,int turn,int at,int speed)
        {
            folder=Path.Combine(Path.GetTempPath(),"pump-audit-"+Guid.NewGuid().ToString("N"));
            file=Path.Combine(folder,"synthetic.db");
            SaveSystem.DbPath = file;
            SaveSystem.LegacyDbPath = null;
            Assert.AreEqual(file, SaveSystem.ResolveDbPath());
            Assert.IsFalse(File.Exists(file));
            GameState.Reset();
            SaveSystem.NewGame(new NewGameParams{CaptainName="泵匠"});
            if(count==40)
            {
                // 仅用新建的空白合成库构造旧版期初款。装备、货物和船损全部用真实操作。
                GameState.Reset();
                using(var db=new SqliteDb(file))
                    db.Execute("DROP TABLE asset_postings; DROP TABLE trade_receipts; DROP TABLE market_state; PRAGMA user_version=2; UPDATE players SET money=5000;");
                Assert.IsTrue(SaveSystem.UpgradeAndLoad(SaveSystem.Preview()).Succeeded);
            }
            boat=FishingBoat.AtBerth(Town,"small_fishing");
            time=new WeatherClock(seed,start,Ship.Climate);
            ashore=true;
            Assert.AreEqual(VesselStepResult.Anchored,boat.Step(time.Current,sea,IslandChart.CanOccupy));
            Bind();
            Assert.AreEqual(PassageStatus.Registered,SaveSystem.OpenPassageLog(boat,Capture).Observe());
            var market=new Market(shop);
            TradeStatus Buy(int amount,string order)=>market.Execute(order,market.Quote(TradeSide.Buy,"sugar",amount).Quote).Status;
            Assert.AreEqual(TradeStatus.Applied,Buy(count,"sugar"));
            if(count==40)Assert.AreEqual(TradeStatus.Capacity,Buy(1,"one_more"));
            var offer=shop.ReviewRefit(TrialRefit.BilgePump,true);
            Assert.IsTrue(offer.Available);
            Assert.AreEqual(36,offer.Charge);
            balance=GameState.CurrentPlayer.Money-offer.Charge;
            Assert.AreEqual(DeliveryResult.Applied,shop.AcceptRefit(offer));
            Restore();
            Assert.AreEqual(count,Ship.Cargo["sugar"]);
            ashore=false;boat.AssignHelm(Player);
            Assert.IsTrue(watch.SyncDuty());
            Assert.AreEqual(VesselCommandResult.Applied,boat.Command(Player,VesselCommand.WeighAnchor));
            for(int i=0;time.Tick<at;i++)
            {
                boat.Command(Player,VesselCommand.Sail,Math.Min(1f,(float)boat.Sail+.02f*.65f));
                if(i==turn)boat.Command(Player,VesselCommand.Rudder,1);
                var result=Step();
                if(time.Tick==at)Assert.AreEqual(HullNotice.Breach,result);
            }
            Assert.AreEqual(speed,boat.ImpactMillimetresPerSecond);
            boat.Command(Player,VesselCommand.Rudder,0);
            Assert.AreEqual(VesselCommandResult.Applied,boat.Command(Player,VesselCommand.DropAnchor));
        }

        [Test] public void OffsetLeakStillRequiresPatch()
        {
            BuyPumpAndHit(10,68,15000,442,15475,2087);
            Until(15600);
            Checkpoint();
            var v=hull.Read();
            Assert.AreEqual(29,v.Hull);
            Assert.AreEqual(0,v.Leak);
            Assert.AreEqual(0,v.Water);
            Assert.IsTrue(v.Breached && hull.Unsafe && v.CanPatch && !v.CanPump);
            Assert.AreEqual(HullNotice.Refused,hull.StartWork(HullWork.Pump));
            Assert.AreEqual(HullNotice.Working,hull.StartWork(HullWork.Patch));
            Until(15723);Checkpoint();
            Until(15900);Checkpoint();
            Assert.IsTrue(hull.Read().Patched && !hull.Unsafe);
        }

        [TestCase(10,false)]
        [TestCase(10,true)]
        [TestCase(40,false)]
        public void Midnight(int count,bool early)
        {
            bool full=count==40;
            BuyPumpAndHit(count,52,39440,full?320:265,full?39828:39768,full?3351:3836);
            Assert.AreEqual(HullNotice.Working,hull.StartWork(HullWork.Patch));
            Until(39999);Checkpoint();
            Assert.AreEqual(0,time.Current.Day);
            Assert.AreEqual(full?159:212,hull.FloodKg);
            Until(40000);Checkpoint();
            Assert.AreEqual(1,time.Current.Day);
            Assert.AreEqual(full?212:265,hull.FloodKg);
            long end=full?40128:40068;
            Until(end);Checkpoint();
            Assert.AreEqual(318,hull.FloodKg);
            Assert.IsTrue(hull.Read().CanPump);
            if(early)
            {
                Until(42349);Checkpoint();
                Assert.AreEqual(3,hull.FloodKg);
                Assert.AreEqual(HullNotice.Working,hull.StartWork(HullWork.Pump));
                Checkpoint();
                Assert.AreEqual(HullNotice.Dry,Step());
            }
            else
            {
                Assert.AreEqual(HullNotice.Working,hull.StartWork(HullWork.Pump));
                Until(end+49);Checkpoint();
                Assert.AreEqual(311,hull.FloodKg);
                Until(end+50);Checkpoint();
                Assert.AreEqual(full?218:191,hull.FloodKg);
                Until(end+(full?200:150));
            }
            Checkpoint();
            Assert.IsFalse(hull.Busy || hull.Unsafe);
            Assert.AreEqual(0,hull.FloodKg);
            Assert.AreEqual(count,Ship.Cargo["sugar"]);
        }

        [Test] public void EarlyDryRetryDoesNotSpendTwice()
        {
            BuyPumpAndHit(10,68,33000,-1,33295,3810);
            Assert.AreEqual(HullNotice.Working,hull.StartWork(HullWork.Patch));
            Until(35849);Checkpoint();
            Assert.AreEqual(3,hull.FloodKg);
            Assert.AreEqual(HullNotice.Working,hull.StartWork(HullWork.Pump));
            Checkpoint();
            using(var db=new SqliteDb(file))
                db.Execute("CREATE TRIGGER block_dry BEFORE INSERT ON ships BEGIN SELECT RAISE(ABORT,'test'); END;");
            var original=File.ReadAllBytes(file);
            time.Advance();
            Assert.AreEqual(VesselStepResult.Anchored,boat.Step(time.Current,sea,IslandChart.CanOccupy));
            Assert.IsTrue(watch.Advance());
            Assert.AreEqual(HullNotice.Retry,hull.Step());
            Assert.AreEqual(HullNotice.Retry,hull.Retry());
            Assert.Throws<InvalidOperationException>(()=>SaveSystem.SaveVoyage(Capture()));
            CollectionAssert.AreEqual(original,File.ReadAllBytes(file));
            Assert.AreEqual(3,hull.FloodKg);
            Assert.IsTrue(hull.Busy && hull.NeedsRetry);
            using(var db=new SqliteDb(file))db.Execute("DROP TRIGGER block_dry;");
            Assert.AreEqual(HullNotice.Dry,hull.Retry());
            Assert.AreEqual(HullNotice.Refused,hull.Retry());
            Restore();
            Assert.AreEqual(35850,time.Tick);
            Assert.IsFalse(hull.Busy || hull.Unsafe);
            Assert.AreEqual(0,hull.FloodKg);
            Assert.AreEqual(10,Ship.Cargo["sugar"]);
        }

        [Test] public void WreckTowAndRecoverFullCargo()
        {
            BuyPumpAndHit(40,68,33000,-1,33333,3184);
            Until(34000);Checkpoint();
            int steps=0;
            while(!hull.Sunk && ++steps<5000)Step();
            Assert.IsTrue(hull.Sunk);Restore();
            Assert.AreEqual(0,boat.CargoMass);
            Assert.AreEqual(hull.Limit,hull.FloodKg);
            var old=hull;
            Assert.AreEqual(HullNotice.Towed,hull.RequestTow());
            Assert.AreEqual(HullNotice.Refused,old.RequestTow());
            Restore();
            Assert.AreSame(Town,IslandChart.MooredAt(boat));
            Assert.IsTrue(hull.Read().Patched);
            Assert.AreEqual(VesselCommandResult.Applied,boat.Command(Player,VesselCommand.WeighAnchor));
            for(int i=0;boat.X<4.5&&i<1500;i++){boat.Row(Player,1,0);Step();}
            for(int i=0;boat.Speed>.65&&i<200;i++){boat.Row(Player,-1,0);Step();}
            Assert.AreEqual(VesselCommandResult.Applied,boat.Command(Player,VesselCommand.DropAnchor));
            for(int i=0;i<5&&hull.Read().Units>0;i++){
                Assert.AreEqual(HullNotice.Working,hull.StartWork(HullWork.Salvage));
                Until(time.Tick+113);Checkpoint();
                Until(time.Tick+87);Restore();
            }
            Assert.AreEqual(40,Ship.Cargo["sugar"]);
            Assert.AreEqual(720,boat.CargoMass);
            Assert.AreEqual(HullNotice.Refused,hull.StartWork(HullWork.Salvage));
            Assert.AreEqual(1,GameState.CrewAgents.Single().Memory.ExportSnapshot().Events.Count(e=>e.Kind=="wreck_rescue"));
        }
    }
}
