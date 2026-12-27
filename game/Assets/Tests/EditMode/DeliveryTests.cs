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
    public sealed class DeliveryTests
    {
        private string folder, file;
        private FishingBoat boat;
        private WeatherClock clock;
        private bool present;
        private SaveSystem.SavedTradeHost host;
        private SaveSystem.SavedPassageLog passage;
        private static IslandSite Town => IslandChart.Town;

        [SetUp]
        public void Start()
        {
            folder=Path.GetFullPath(Path.Combine(Path.GetTempPath(),"wir-delivery-"+Guid.NewGuid().ToString("N")));
            file=Path.Combine(folder,"save.db");
            SaveSystem.DbPath = file;
            SaveSystem.LegacyDbPath = null;
            Assert.AreEqual(file, SaveSystem.ResolveDbPath());
            Assert.IsFalse(File.Exists(file));
            GameState.Reset();
            SaveSystem.NewGame(new NewGameParams { CaptainName="银帆" });
            present=true;
        }

        [TearDown]
        public void End()
        {
            GameState.Reset();
            SaveSystem.DbPath=SaveSystem.LegacyDbPath=null;
            if (Directory.Exists(folder)) Directory.Delete(folder,true);
        }

        private void Sql(string command)
        {
            using var db=new SqliteDb(file);
            db.Execute(command);
        }

        private long Entries()
        {
            using var db=new SqliteDb(file,readOnly:true);
            return Convert.ToInt64(db.Query("SELECT count(*) AS n FROM asset_postings WHERE kind='shipyard-v1'").Single()["n"]);
        }

        private void Bind()
        {
            var p=GameState.Voyage;
            boat=p==null ? FishingBoat.AtBerth(Town,"small_fishing") : FishingBoat.Restore(p.Boat);
            clock=new WeatherClock(p?.Seed??68,p?.Tick??0,GameState.CurrentShip.Climate);
            if (boat.LastTick<0) Step(1);
            VoyageSnapshot Capture() => new VoyageSnapshot(clock.Seed,clock.Tick,boat.ExportSnapshot(),
                "shore",Town.LandingX,Town.LandingY,Town.LandingZ,10);
            host=SaveSystem.OpenTradeHost(boat,Capture,()=>present ? Goods.Town : null);
            passage=SaveSystem.OpenPassageLog(boat,Capture);
            if (p==null) Assert.AreEqual(PassageStatus.Registered,passage.Observe());
        }

        private void Step(int count)
        {
            var sea=new SeaSampler();
            for(int i=0;i<count;i++)
            {
                clock.Advance();
                Assert.AreEqual(VesselStepResult.Anchored,boat.Step(clock.Current,sea));
            }
        }

        // 收入仅作为合成 v2 存档的开账前提。先走完整升级流程，再确认实际交易。
        private void Prepare(int initial=5000)
        {
            Sql("DROP TABLE asset_postings; DROP TABLE trade_receipts; DROP TABLE market_state;"+
                "PRAGMA user_version=2; UPDATE players SET money="+initial+";");
            GameState.Reset();
            var preview=SaveSystem.Preview();
            Assert.IsTrue(preview.RequiresUpgrade);
            SaveSystem.UpgradeAndLoad(preview);
            Assert.AreEqual(initial,GameState.CurrentPlayer.Money);
            Bind();
        }

        private void Pay()
        {
            var offer=host.ReviewSloop();
            Assert.IsNotNull(offer);
            Assert.IsTrue(offer.CanPay,offer.Status.ToString());
            Assert.AreEqual(2775,offer.Price.Due);
            Assert.AreEqual(DeliveryResult.Applied,host.AcceptSloop(offer));
        }

        [Test]
        public void Transfer_StarterCannotSpendAndPreviewDoesNotWrite()
        {
            Bind();
            var old=File.ReadAllBytes(file);
            var offer=host.ReviewSloop();
            Assert.IsNotNull(offer);
            Assert.IsFalse(offer.CanPay);
            Assert.AreEqual(2775,offer.Price.Due);
            Assert.AreEqual(DeliveryResult.CannotPay,host.AcceptSloop(offer));
            Assert.AreEqual(0,Entries());
            CollectionAssert.AreEqual(old,File.ReadAllBytes(file));
        }

        [Test]
        public void Transfer_CargoMemoryAndCoinsContinueWithNewPhysics()
        {
            Prepare();
            var actor=GameState.CrewAgents.Single();
            actor.Memory.RecordDialogue("检查船底","已经检查过龙骨。");
            var market=new Market(host);
            var price=market.Quote(TradeSide.Buy,"sugar",10);
            Assert.AreEqual(TradeStatus.Applied,market.Execute("loading",price.Quote).Status);
            var original=GameState.CurrentShip;
            var offer=host.ReviewSloop();
            Assert.AreEqual(180,offer.CargoKg);
            Assert.AreEqual(4861,offer.MoneyBefore);
            var previous=GameState.Revision;
            Assert.AreEqual(DeliveryResult.Applied,host.AcceptSloop(offer));
            Assert.IsTrue(Directory.GetFiles(Path.Combine(folder,"Backups"),"*.db").Any(path=>
                SaveSystem.Inspect(path).Revision==previous));
            Assert.AreEqual(DeliveryResult.Unavailable,host.AcceptSloop(offer));
            Assert.IsNull(host.Read(null));
            Assert.AreEqual("small_fishing",original.ShipTypeId);
            Assert.AreEqual("small_fishing",boat.ShipTypeId);
            GameState.Reset();
            Assert.IsTrue(SaveSystem.LoadCurrent(SaveSystem.Preview()));
            Bind();
            var current=GameState.CurrentShip;
            Assert.AreEqual("sloop",boat.ShipTypeId);
            Assert.AreEqual(original.Id,current.Id);
            Assert.AreEqual(150,current.Hull);
            Assert.AreEqual(12,current.CrewCapacity);
            Assert.AreEqual(120,host.Read(null).Hold.MaxSlots);
            Assert.AreEqual(9000,host.Read(null).Hold.MaxKilograms);
            Assert.AreEqual(2086,GameState.CurrentPlayer.Money);
            Assert.AreEqual(180,boat.CargoMass);
            Assert.AreEqual(10,current.Cargo["sugar"]);
            Assert.AreEqual(actor.Id,GameState.CrewAgents.Single().Id);
            Assert.AreEqual(1,GameState.CrewAgents.Single().Memory.ExportSnapshot().TurnCount);
            CollectionAssert.AreEquivalent(original.Supplies,current.Supplies);
            Assert.AreEqual(Town,IslandChart.MooredAt(boat));
            Assert.AreEqual(YardStatus.SameDesign,host.ReviewSloop().Status);
            var result=passage.Read().Current;
            Assert.AreEqual(2775,result.YardSpend);
            Assert.AreEqual(-139,result.TradeCashChange);
            Assert.AreEqual(0,result.TradeResult);
            Assert.AreEqual(1,Entries());
            Step(5);
            market=new Market(host);
            price=market.Quote(TradeSide.Sell,"sugar",10);
            Assert.AreEqual(TradeStatus.Applied,market.Execute("sold",price.Quote).Status);
            Assert.AreEqual(2190,GameState.CurrentPlayer.Money);
            Assert.AreEqual(-35,passage.Read().Current.TradeResult);
            Assert.AreEqual(0,boat.CargoMass);
            Assert.IsTrue(SaveSystem.Load());
        }

        [Test]
        public void Transfer_ExactFundsAdmitted()
        {
            Prepare(2775);
            Pay();
            Assert.AreEqual(0,GameState.CurrentPlayer.Money);
            Assert.AreEqual(1,Entries());
        }

        [Test]
        public void Transfer_CancelAndNewPreviewRevokeApproval()
        {
            Prepare();
            var first=host.ReviewSloop();
            host.CancelDelivery();
            Assert.AreEqual(DeliveryResult.ReviewAgain,host.AcceptSloop(first));
            var second=host.ReviewSloop();
            var current=host.ReviewSloop();
            Assert.AreEqual(DeliveryResult.ReviewAgain,host.AcceptSloop(second));
            Assert.AreEqual(DeliveryResult.Applied,host.AcceptSloop(current));
            Assert.AreEqual(1,Entries());
        }

        [Test]
        public void Transfer_MustBeAtSameCounterAndWithinQuoteTime()
        {
            Prepare();
            var offer=host.ReviewSloop();
            present=false;
            Assert.AreEqual(DeliveryResult.ReviewAgain,host.AcceptSloop(offer));
            Assert.IsNull(host.ReviewSloop());
            present=true;
            offer=host.ReviewSloop();
            Step(TradeQuote.LifetimeTicks);
            Assert.AreEqual(DeliveryResult.Expired,host.AcceptSloop(offer));
            Assert.AreEqual(0,Entries());
            Assert.AreEqual(5000,GameState.CurrentPlayer.Money);
        }

        [Test]
        public void Transfer_QuoteExpiresOnFirstTickOfNextMarketDay()
        {
            Prepare();
            Step(39999-(int)clock.Tick);
            var offer=host.ReviewSloop();
            Assert.IsTrue(offer.CanPay);
            Assert.AreEqual(40000,offer.Expires);
            Step(1);
            Assert.AreEqual(DeliveryResult.Expired,host.AcceptSloop(offer));
            Assert.AreEqual(0,Entries());
            Assert.AreEqual(5000,GameState.CurrentPlayer.Money);
            Assert.AreEqual(40000+TradeQuote.LifetimeTicks,host.ReviewSloop().Expires);
        }

        [Test]
        public void Transfer_ExternalRevisionCannotOverwriteOtherWorld()
        {
            Prepare();
            var first=host.ReviewSloop();
            Sql("UPDATE save_revision SET revision=replace(revision,'snapshot','peer')");
            Assert.AreEqual(SaveStatus.Ready,SaveSystem.Preview().Status);
            Assert.AreNotEqual(GameState.Revision,SaveSystem.Preview().Revision);
            var old=File.ReadAllBytes(file);
            Assert.AreEqual(DeliveryResult.ReviewAgain,host.AcceptSloop(first));
            Assert.IsTrue(host.RequiresReload);
            CollectionAssert.AreEqual(old,File.ReadAllBytes(file));
            Assert.AreEqual(0,Entries());
        }

        [TestCase("BEFORE INSERT ON ships WHEN NEW.ship_type_id='sloop' BEGIN SELECT RAISE(ABORT,'blocked'); END")]
        [TestCase("AFTER INSERT ON ships WHEN NEW.ship_type_id='sloop' BEGIN UPDATE ships SET hull=59; END")]
        [TestCase("AFTER INSERT ON players BEGIN UPDATE players SET money=money+1; END")]
        [TestCase("AFTER INSERT ON crew_agents BEGIN UPDATE crew_agents SET name='other'; END")]
        public void Transfer_FailedWriteOrReadbackRollsBackWholeOrder(string fault)
        {
            Prepare();
            Sql("CREATE TRIGGER fail_delivery "+fault);
            var old=File.ReadAllBytes(file);
            var ship=GameState.CurrentShip;
            var offer=host.ReviewSloop();
            Assert.AreEqual(DeliveryResult.SaveFailed,host.AcceptSloop(offer));
            Assert.AreSame(ship,GameState.CurrentShip);
            Assert.AreEqual(5000,GameState.CurrentPlayer.Money);
            Assert.AreEqual(0,Entries());
            CollectionAssert.AreEqual(old,File.ReadAllBytes(file));
            Sql("DROP TRIGGER fail_delivery");
            Pay();
            Assert.AreEqual(2225,GameState.CurrentPlayer.Money);
        }

        [Test]
        public void Transfer_FailedBackupRefusesPurchase()
        {
            Prepare();
            var folderPath=Path.Combine(folder,"Backups");
            string other=Path.Combine(folder,"original-backups");
            if (Directory.Exists(folderPath)) Directory.Move(folderPath,other);
            File.WriteAllText(folderPath,"blocked");
            var before=File.ReadAllBytes(file);
            Assert.AreEqual(DeliveryResult.SaveFailed,host.AcceptSloop(host.ReviewSloop()));
            Assert.AreEqual(0,Entries());
            CollectionAssert.AreEqual(before,File.ReadAllBytes(file));
        }

        [Test]
        public void Transfer_AwaySloopCannotPublishDetachedTownPose()
        {
            Prepare();
            Pay();
            GameState.Reset();
            Assert.IsTrue(SaveSystem.LoadCurrent(SaveSystem.Preview()));
            Bind();
            Assert.AreEqual("sloop",boat.ShipTypeId);
            var previous=GameState.Voyage;
            string revision=GameState.Revision;
            var bytes=File.ReadAllBytes(file);
            var sea=new SeaSampler();
            boat.AssignHelm(HelmSource.Player);
            boat.Command(HelmSource.Player,VesselCommand.WeighAnchor);
            for(int i=0;i<2000;i++)
            {
                clock.Advance();
                if(boat.Row(HelmSource.Player,1,0)!=VesselCommandResult.Applied ||
                    boat.Step(clock.Current,sea)!=VesselStepResult.Advanced) Assert.Fail("离泊输入未执行");
            }
            Assert.AreEqual(VesselCommandResult.Applied,boat.Command(HelmSource.Player,VesselCommand.DropAnchor));
            boat.AssignHelm(HelmSource.None);
            Assert.IsNull(IslandChart.MooredAt(boat));
            var detached=new VoyageSnapshot(clock.Seed,clock.Tick,boat.ExportSnapshot(),"shore",
                Town.LandingX,Town.LandingY,Town.LandingZ,90);
            Assert.Throws<InvalidOperationException>(()=>SaveSystem.SaveVoyage(detached));
            Assert.AreSame(previous,GameState.Voyage);
            Assert.AreEqual(revision,GameState.Revision);
            CollectionAssert.AreEqual(bytes,File.ReadAllBytes(file));
            GameState.Reset();
            Assert.IsTrue(SaveSystem.LoadCurrent(SaveSystem.Preview()));
            Assert.AreEqual(Town.Id,GameState.Voyage.BerthId);
        }

        [Test]
        public void Transfer_RejectsLostPurchaseEvidence()
        {
            Prepare();
            Pay();
            Sql("DELETE FROM asset_postings WHERE kind='shipyard-v1'");
            Assert.AreEqual(SaveStatus.Corrupt,SaveSystem.Preview().Status);
            Assert.IsFalse(SaveSystem.Load());
        }
    }
}
