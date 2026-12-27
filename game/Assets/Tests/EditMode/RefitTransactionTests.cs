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
    public sealed class RefitTransactionTests
    {
        private string folder,file;
        private FishingBoat boat;
        private WeatherClock clock;
        private SaveSystem.SavedTradeHost counter;
        private SaveSystem.SavedHullHost damage;
        private SaveSystem.SavedPassageLog log;
        private bool accessible;
        private static IslandSite Town=>IslandChart.Town;
        private static ShipState Ship=>GameState.CurrentShip;
        private static int Silver=>GameState.CurrentPlayer.Money;
        private const TrialRefit Pump=TrialRefit.BilgePump, Canvas=TrialRefit.Sailcloth,
            Racks=TrialRefit.CargoRacks, Empty=TrialRefit.None;

        [SetUp]
        public void Start()
        {
            folder=Path.GetFullPath(Path.Combine(Path.GetTempPath(),"wir-workshop-"+Guid.NewGuid().ToString("N")));
            file=Path.Combine(folder,"save.db");
            SaveSystem.DbPath = file;
            SaveSystem.LegacyDbPath = null;
            Assert.AreEqual(file, SaveSystem.ResolveDbPath());
            Assert.IsFalse(File.Exists(file));
            GameState.Reset();
            SaveSystem.NewGame(new NewGameParams{CaptainName="帆匠"});
            accessible=true;
        }

        [TearDown]
        public void End()
        {
            GameState.Reset();
            SaveSystem.DbPath=SaveSystem.LegacyDbPath=null;
            if (Directory.Exists(folder)) Directory.Delete(folder,true);
        }

        private void Sql(string statement)
        {
            using var db=new SqliteDb(file);
            db.Execute(statement);
        }

        private int Entries()
        {
            using var db=new SqliteDb(file,readOnly:true);
            return db.Query("SELECT sequence FROM asset_postings WHERE kind='refit-v1'").Count;
        }

        private VoyageSnapshot Capture() => new VoyageSnapshot(clock.Seed,clock.Tick,boat.ExportSnapshot(),
            "shore",Town.LandingX,Town.LandingY,Town.LandingZ,90);

        private void Bind(long tick=1)
        {
            var saved=GameState.Voyage;
            boat=saved==null ? FishingBoat.AtBerth(Town,Ship.ShipTypeId) : FishingBoat.Restore(saved.Boat);
            clock=new WeatherClock(68,saved?.Tick??tick,Ship.Climate);
            if (boat.LastTick<0) Assert.AreEqual(VesselStepResult.Anchored,boat.Step(clock.Current,new SeaSampler()));
            damage=SaveSystem.OpenHullHost(boat,clock,Capture);
            counter=SaveSystem.OpenTradeHost(boat,Capture,()=>accessible?Goods.Town:null);
            log=SaveSystem.OpenPassageLog(boat,Capture);
            if (saved==null) Assert.AreEqual(PassageStatus.Registered,log.Observe());
        }

        private void Reload()
        {
            GameState.Reset();
            var p=SaveSystem.Preview();
            Assert.AreEqual(SaveStatus.Ready,p.Status);
            Assert.IsTrue(SaveSystem.LoadCurrent(p));
            Bind();
        }

        // 在新建的空白测试库里构造不同金额的旧版期初记录。后续必须通过实际审批、交易和船厂。
        private void Opening(int amount)
        {
            Sql("DROP TABLE asset_postings; DROP TABLE trade_receipts; DROP TABLE market_state;"+
                "PRAGMA user_version=2; UPDATE players SET money="+amount+";");
            GameState.Reset();
            Assert.IsTrue(SaveSystem.UpgradeAndLoad(SaveSystem.Preview()).Succeeded);
            Bind();
        }

        private void Exchange()
        {
            var permit=counter.ReviewSloop();
            Assert.IsTrue(permit.CanPay);
            Assert.AreEqual(DeliveryResult.Applied,counter.AcceptSloop(permit));
            Reload();
        }

        private void Fit(TrialRefit part)
        {
            var permit=counter.ReviewRefit(part,true);
            Assert.NotNull(permit);
            Assert.IsTrue(permit.Available,permit.Status.ToString());
            int balance=Silver-permit.Charge;
            var former=counter;
            Assert.AreEqual(DeliveryResult.Applied,counter.AcceptRefit(permit));
            Assert.AreEqual(balance,Silver);
            Assert.AreEqual(part,Ship.Installed);
            Assert.AreEqual(DeliveryResult.Unavailable,former.AcceptRefit(permit));
            Reload();
            Assert.AreEqual(balance,Silver);
            Assert.AreEqual(part,boat.Fitted);
        }

        private void Order(string item,int count,TradeSide side=TradeSide.Buy)
        {
            var market=new Market(counter);
            var price=market.Quote(side,item,count);
            Assert.AreEqual(TradeStatus.Ready,price.Status);
            Assert.AreEqual(TradeStatus.Applied,market.Execute(Guid.NewGuid().ToString("N"),price.Quote).Status);
        }

        [Test]
        public void Workshop_NewBoatPumpAndFreeRemovalKeepHistory()
        {
            Bind();
            var crew=GameState.CrewAgents.Single();
            crew.Memory.RecordEvent("promise","到岸检查水泵",.85f);
            Order("sugar",10);
            Assert.AreEqual(361,Silver);
            Assert.IsNull(counter.ReviewRefit(Canvas,true));
            Assert.IsNull(counter.ReviewRefit(Racks,true));
            var id=Ship.Id;
            Fit(Pump);
            Assert.AreEqual(325,Silver);
            Assert.AreEqual(7,damage.Read().AutoPump);
            Assert.AreEqual(180,boat.CargoMass);
            Assert.IsFalse(counter.ReviewRefit(Pump,true).Available);
            Assert.AreEqual(36,log.Read().Current.RefitSpend);
            Assert.AreEqual(0,log.Read().Current.TradeResult);
            Assert.AreEqual(id,Ship.Id);
            Assert.AreEqual(crew.Id,GameState.CrewAgents.Single().Id);
            Assert.AreEqual("到岸检查水泵",GameState.CrewAgents.Single().Memory.ExportSnapshot().Events.Single().Text);
            Fit(Empty);
            Assert.AreEqual(325,Silver);
            Assert.AreEqual(2,Entries());
            Assert.AreEqual(0,damage.Read().AutoPump);
            Assert.AreEqual(36,log.Read().Current.RefitSpend);
        }

        [Test]
        public void Workshop_SaleResetsPumpButRetainsCapitalSpending()
        {
            Opening(5000);
            Fit(Pump);
            Exchange();
            Assert.AreEqual("sloop",Ship.ShipTypeId);
            Assert.AreEqual(Empty,Ship.Installed);
            Assert.AreEqual(0,Ship.Upgrades["hull"]);
            Assert.AreEqual(2189,Silver);
            Fit(Canvas);
            Assert.AreEqual(1829,Silver);
            Assert.AreEqual(108,RefitRules.SailArea(boat.ShipTypeId,boat.Fitted),.00001);
            Assert.IsFalse(counter.ReviewRefit(Racks,true).Available);
            var report=log.Read().Current;
            Assert.AreEqual(396,report.RefitSpend);
            Assert.AreEqual(2775,report.YardSpend);
            Assert.AreEqual(0,report.TradeResult);
            Assert.AreEqual(0,report.TradeCashChange);
        }

        [Test]
        public void Workshop_RackCapacitySurvivesReloadAndRequiresUnloading()
        {
            Opening(30000);
            Exchange();
            Fit(Racks);
            Order("sugar",42);
            Order("rum",38);
            Order("tobacco",14);
            Reload();
            var hold=counter.Read(null).Hold;
            Assert.IsTrue(hold.TryGetUsage(out var used,out int kg));
            Assert.AreEqual(132,used);
            Assert.AreEqual(132,hold.MaxSlots);
            Assert.AreEqual(9000,hold.MaxKilograms);
            Assert.AreEqual(kg,boat.CargoMass);
            Assert.AreEqual(kg,SaveSystem.GetCargoMassKg(Ship));
            var copy=File.ReadAllBytes(file);
            var removal=counter.ReviewRefit(Empty,true);
            Assert.AreEqual(YardStatus.CargoSlots,removal.Status);
            Assert.AreEqual(DeliveryResult.CannotPay,counter.AcceptRefit(removal));
            CollectionAssert.AreEqual(copy,File.ReadAllBytes(file));
            Order("tobacco",12,TradeSide.Sell);
            Fit(Empty);
            Assert.AreEqual(120,counter.Read(null).Hold.MaxSlots);
            Assert.AreEqual(2,Ship.Cargo["tobacco"]);
            Assert.AreEqual(2,Entries());
        }

        [TestCase(35,false)]
        [TestCase(36,true)]
        public void Workshop_ExactChargeBoundary(int balance,bool allowed)
        {
            Opening(balance);
            var copy=File.ReadAllBytes(file);
            var q=counter.ReviewRefit(Pump,true);
            Assert.AreEqual(allowed,q.Available);
            if (allowed)
            {
                Assert.AreEqual(DeliveryResult.Applied,counter.AcceptRefit(q));
                Reload();
                Assert.AreEqual(0,Silver);
            }
            else
            {
                Assert.AreEqual(DeliveryResult.CannotPay,counter.AcceptRefit(q));
                CollectionAssert.AreEqual(copy,File.ReadAllBytes(file));
            }
        }

        [Test]
        public void Workshop_OnlyActiveCounterCanCommitReviewedWork()
        {
            Bind();
            var original=File.ReadAllBytes(file);
            var browse=counter.ReviewRefit(Pump,false);
            Assert.AreEqual(DeliveryResult.ReviewAgain,counter.AcceptRefit(browse));
            var approved=counter.ReviewRefit(Pump,true);
            var peer=SaveSystem.OpenTradeHost(boat,Capture,()=>Goods.Town);
            Assert.AreEqual(DeliveryResult.ReviewAgain,peer.AcceptRefit(approved));
            counter.CancelRefit();
            Assert.AreEqual(DeliveryResult.ReviewAgain,counter.AcceptRefit(approved));
            approved=counter.ReviewRefit(Pump,true);
            counter.ReviewSloop();
            Assert.AreEqual(DeliveryResult.ReviewAgain,counter.AcceptRefit(approved));
            approved=counter.ReviewRefit(Pump,true);
            accessible=false;
            Assert.AreEqual(DeliveryResult.ReviewAgain,counter.AcceptRefit(approved));
            CollectionAssert.AreEqual(original,File.ReadAllBytes(file));
        }

        [Test]
        public void Workshop_QuoteExpiresAtMidnight()
        {
            Bind(39999);
            var approved=counter.ReviewRefit(Pump,true);
            Assert.AreEqual(40000,approved.Expires);
            clock.Advance();
            boat.Step(clock.Current,new SeaSampler());
            damage.Step();
            Assert.AreEqual(DeliveryResult.Expired,counter.AcceptRefit(approved));
            Assert.AreEqual(0,Entries());
        }

        [Test]
        public void Workshop_AnotherWindowRequiresReloadAndCannotCharge()
        {
            Bind();
            var old=counter.ReviewRefit(Pump,true);
            Sql("UPDATE save_revision SET revision=replace(revision,'snapshot','peer')");
            Assert.AreEqual(SaveStatus.Ready,SaveSystem.Preview().Status);
            var copy=File.ReadAllBytes(file);
            Assert.AreEqual(DeliveryResult.ReviewAgain,counter.AcceptRefit(old));
            Assert.IsTrue(counter.RequiresReload);
            Assert.IsNull(counter.ReviewRefit(Pump,true));
            CollectionAssert.AreEqual(copy,File.ReadAllBytes(file));
            Assert.AreEqual(0,Entries());
            Assert.AreEqual(500,Silver);
        }

        [Test]
        public void Workshop_SettledTradeInvalidatesOldQuote()
        {
            Bind();
            var old=counter.ReviewRefit(Pump,true);
            Assert.IsTrue(old.Current);
            Order("sugar",10);
            Assert.IsFalse(old.Current);
            Assert.AreEqual(DeliveryResult.ReviewAgain,counter.AcceptRefit(old));
            Assert.AreEqual(0,Entries());
            Assert.AreEqual(361,Silver);
        }

        [TestCase("BEFORE INSERT ON ships BEGIN SELECT RAISE(ABORT,'refused'); END")]
        [TestCase("AFTER INSERT ON ships BEGIN UPDATE ships SET upgrades_json='{}'; END")]
        [TestCase("AFTER INSERT ON players BEGIN UPDATE players SET money=123; END")]
        public void Workshop_TransactionFailureKeepsCurrentWorld(string fault)
        {
            Bind();
            Sql("CREATE TRIGGER reject_refit "+fault);
            var bytes=File.ReadAllBytes(file);
            var original=Ship;
            Assert.AreEqual(DeliveryResult.SaveFailed,counter.AcceptRefit(counter.ReviewRefit(Pump,true)));
            CollectionAssert.AreEqual(bytes,File.ReadAllBytes(file));
            Assert.AreSame(original,Ship);
            Assert.AreEqual(500,Silver);
            Assert.AreEqual(0,Entries());
            Assert.AreEqual(Empty,boat.Fitted);
            Sql("DROP TRIGGER reject_refit");
            Fit(Pump);
        }

        [Test]
        public void Workshop_MissingEquipmentReceiptIsNotLoadable()
        {
            Bind();
            Fit(Pump);
            Sql("DELETE FROM asset_postings WHERE kind='refit-v1'");
            Assert.AreEqual(SaveStatus.Corrupt,SaveSystem.Preview().Status);
            Assert.IsFalse(SaveSystem.Load());
        }
    }
}
