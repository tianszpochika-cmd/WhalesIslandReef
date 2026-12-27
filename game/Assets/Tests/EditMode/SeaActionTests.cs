using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Whalebone.Systems.Combat;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;

namespace Save.Tests
{
#if !UNITY_5_3_OR_NEWER
    [NonParallelizable]
#endif
    public sealed class SeaActionTests
    {
        private string directory,file;
        private WeatherClock clock;
        private FishingBoat boat;
        private readonly SeaSampler water=new SeaSampler();
        private SaveSystem.SavedWatchHost watch;
        private SaveSystem.SavedHullHost hull;
        private SaveSystem.SavedSeaHost action;
        private SaveSystem.SavedTradeHost market;
        private SaveSystem.SavedSupplyHost stores;
        private SaveSystem.SavedPassageLog log;
        private bool ashore;
        private static ShipState Ship=>GameState.CurrentShip;
        private static int Money=>GameState.CurrentPlayer.Money;
        private static IslandSite Town=>IslandChart.Town;

        [SetUp]
        public void Begin()
        {
            directory=Path.GetFullPath(Path.Combine(Path.GetTempPath(),"wir-pennant-"+Guid.NewGuid().ToString("N")));
            file=Path.Combine(directory,"save.db");
            SaveSystem.DbPath = file;
            SaveSystem.LegacyDbPath = null;
            Assert.AreEqual(file, SaveSystem.ResolveDbPath());
            Assert.IsFalse(File.Exists(file));
            GameState.Reset();
            SaveSystem.NewGame(new NewGameParams{CaptainName="远帆"});
        }

        [TearDown]
        public void End()
        {
            GameState.Reset();
            SaveSystem.DbPath=SaveSystem.LegacyDbPath=null;
            if (Directory.Exists(directory)) Directory.Delete(directory,true);
        }

        private void Sql(string text)
        {
            using var db=new SqliteDb(file);
            db.Execute(text);
        }

        private int Entries()
        {
            using var db=new SqliteDb(file,true);
            return db.Query("SELECT sequence FROM asset_postings WHERE kind='sea-v1'").Count;
        }

        private VoyageSnapshot Pose() => ashore ?
            new VoyageSnapshot(68,clock.Tick,boat.ExportSnapshot(),"shore",Town.LandingX,Town.LandingY,Town.LandingZ,10) :
            new VoyageSnapshot(68,clock.Tick,boat.ExportSnapshot(),"helm",boat.ShipTypeId=="sloop"?-4.8:-1.1,
                boat.ShipTypeId=="sloop"?1.2:.51,0,90);

        private void Bind()
        {
            var frame=GameState.Voyage;
            ashore=frame==null || frame.Mode=="shore";
            clock=new WeatherClock(68,frame?.Tick??1,Ship.Climate);
            boat=frame==null?FishingBoat.AtBerth(Town,Ship.ShipTypeId):FishingBoat.Restore(frame.Boat);
            if (frame==null) Assert.AreEqual(VesselStepResult.Anchored,boat.Step(clock.Current,water));
            hull=SaveSystem.OpenHullHost(boat,clock,Pose);
            stores=SaveSystem.OpenSupplyHost(boat,Pose,()=>false);
            watch=SaveSystem.OpenWatchHost(boat,clock,()=>null,()=>true);
            action=SaveSystem.OpenSeaHost(boat,clock,watch);
            market=SaveSystem.OpenTradeHost(boat,Pose,()=>ashore ? Goods.Town : null);
            log=SaveSystem.OpenPassageLog(boat,Pose);
            if (frame==null) Assert.AreEqual(PassageStatus.Registered,log.Observe());
        }

        private void Reload()
        {
            GameState.Reset();
            var preview=SaveSystem.Preview();
            Assert.AreEqual(SaveStatus.Ready,preview.Status);
            Assert.IsTrue(SaveSystem.LoadCurrent(preview));
            Bind();
        }

        private void Purchase(bool sloop)
        {
            if (sloop)
            {
                // 只改变独立的旧版期初样本。购船、装配与消费均走正式柜台。
                Sql("DROP TABLE asset_postings; DROP TABLE trade_receipts; DROP TABLE market_state;"+
                    "PRAGMA user_version=2; UPDATE players SET money=5000;");
                GameState.Reset();
                Assert.IsTrue(SaveSystem.UpgradeAndLoad(SaveSystem.Preview()).Succeeded);
            }
            Bind();
            var shop=new Market(market);
            var order=shop.Quote(TradeSide.Buy,"sugar",10);
            Assert.AreEqual(TradeStatus.Applied,shop.Execute("supply_1",order.Quote).Status);
            Assert.IsNull(market.ReviewOutfit(true));
            if (!sloop) return;
            Assert.AreEqual(DeliveryResult.Applied,market.AcceptSloop(market.ReviewSloop()));
            Reload();
            var first=market.ReviewOutfit(true);
            Assert.IsTrue(first.Available);
            Assert.AreEqual(120,first.Fee);
            market.CancelOutfit();
            Assert.AreEqual(DeliveryResult.ReviewAgain,market.AcceptOutfit(first));
            Assert.AreEqual(DeliveryResult.Applied,market.AcceptOutfit(market.ReviewOutfit(true)));
            Reload();
            Assert.AreEqual(2,Ship.Cannons);
            Assert.AreEqual(24,boat.MagazineKg);
            Assert.AreEqual(1966,Money);
            Assert.IsFalse(market.ReviewOutfit(true).Available);
            Assert.AreEqual(SeaDecision.Saved,action.ChangePost());
            Assert.AreEqual("gunner",GameState.CrewAgents.Single().Role);
            Assert.AreEqual(Whalebone.Systems.Crew.CrewDecision.WrongRole,
                GameState.CrewAgents.Single().TryVolunteer("helmsman",true));
            Assert.AreEqual(1,Entries());
        }

        private HullNotice Step(bool fail=false)
        {
            bool Clear(double x,double z,double a)=>IslandChart.CanOccupy(boat.ShipTypeId,x,z,a) && action.CanMove(x,z,a);
            var result=boat.Step(clock.Next,water,Clear);
            if (result==VesselStepResult.OutOfSequence || result==VesselStepResult.InvalidEnvironment)
                Assert.Fail("unavailable physics");
            clock.Advance();
            if (!watch.Advance()) Assert.Fail("watch not current");
            var status=hull.Step();
            if (!fail && (hull.NeedsRetry || status==HullNotice.Refused)) Assert.Fail(status+" at "+clock.Tick);
            if (!hull.NeedsRetry && !hull.Sunk && clock.Tick>=stores.NextDueTick) stores.Advance();
            return status;
        }

        private void Leave()
        {
            ashore=false;
            boat.AssignHelm(HelmSource.Player);
            Assert.IsTrue(watch.SyncDuty());
            boat.Command(HelmSource.Player,VesselCommand.WeighAnchor);
            bool marked=false;
            for (int i=0;!action.Active && i<22000;i++)
            {
                boat.Row(HelmSource.Player,1,0);
                Step();
                if (!marked && log.OutsideHarbor(Town.Id))
                {
                    Assert.AreEqual(PassageStatus.Departed,log.Observe());
                    marked=true;
                }
            }
            Assert.IsTrue(action.Active,"no rival at "+boat.X+" "+boat.Z);
            if (boat.Speed>.75)
            {
                for(int i=0;i<180 && boat.Speed>.68;i++)
                {
                    boat.Row(HelmSource.Player,-1,0);
                    Step();
                }
            }
            Assert.AreEqual(VesselCommandResult.Applied,boat.Command(HelmSource.Player,VesselCommand.DropAnchor));
            Assert.NotNull(action.Read());
        }

        private void Send(BattleAction intent,Ammunition round=Ammunition.Empty)
        {
            Assert.AreEqual(SeaDecision.Ready,action.Request(intent,0,round));
            Assert.AreEqual(SeaDecision.Waiting,action.Request(intent,0,round));
            Step();
            Assert.AreEqual(Verdict.Accepted,action.LastVerdict);
        }

        [Test]
        public void Encounter_FishingSurrendersThreeItemsExactlyOnce()
        {
            Purchase(false);
            Leave();
            Assert.AreEqual(3,action.Ransom);
            SaveSystem.SaveVoyage(Pose());
            Reload();
            Assert.IsTrue(action.Active);
            Send(BattleAction.Surrender);
            Assert.AreEqual(7,Ship.Cargo["sugar"]);
            Assert.AreEqual(126,boat.CargoMass);
            Assert.AreEqual(361,Money);
            Assert.AreEqual(1,Entries());
            for (int i=0;i<2;i++)
            {
                Reload();
                Step();
                Assert.AreEqual(BattleOutcome.Surrender,action.Result);
                Assert.AreEqual(SeaDecision.Declined,action.Request(BattleAction.Surrender));
                Assert.AreEqual(1,Entries());
                Assert.AreEqual(1,GameState.CrewAgents.Single().Memory.ExportSnapshot().Events.Count(e=>e.Kind=="sea_encounter"));
            }
        }

        [Test]
        public void Encounter_OutfitLoadResumeAndTakePrize()
        {
            Purchase(true);
            Leave();
            Send(BattleAction.Load,Ammunition.Solid);
            for(int i=0;i<150;i++) Step();
            int progress=action.Read().Slots[0].Progress;
            Assert.Greater(progress,0);
            SaveSystem.SaveVoyage(Pose());
            Reload();
            Assert.AreEqual(progress,action.Read().Slots[0].Progress);
            Assert.AreEqual(24,boat.MagazineKg);
            for(int shot=0;shot<4;shot++)
            {
                if (shot>0) Send(BattleAction.Load,Ammunition.Solid);
                for(int t=0;t<1500 && !action.Read().Slots[0].Ready;t++) Step();
                Assert.AreEqual(1,Ship.LoadedCount);
                // 初段雨势会盖住准星。保持下锚，等到风雨和横摇均适合炮击。
                for(int t=0;t<4500 && (clock.Current.Rain>.25 || action.Read().Slots[0].Score<5);t++) Step();
                Assert.IsTrue(action.Read().Slots[0].CanFire);
                Assert.GreaterOrEqual(action.Read().Slots[0].Score,5);
                Send(BattleAction.Fire,Ammunition.Solid);
                long ours=action.PlayerShotTick;
                Assert.AreEqual(clock.Tick,ours);
                if (shot<3)
                {
                    for (int wait=0;wait<12;wait++) Step();
                    Assert.AreEqual(ours,action.PlayerShotTick);
                    Assert.AreEqual(1,action.PlayerHit);
                }
                Assert.AreEqual(3-shot,action.Solid);
                Assert.AreEqual(0,Ship.LoadedCount);
                Assert.AreEqual(21-3*shot,boat.MagazineKg);
                Assert.AreEqual(85-12*(shot+1),action.EnemyHull);
                Reload();
            }
            Assert.IsTrue(action.Read().EnemySurrendered);
            Send(BattleAction.Accept);
            Assert.AreEqual(3,Ship.Cargo["rum"]);
            Assert.AreEqual(252,boat.CargoMass);
            Assert.AreEqual(6,Entries());
            Assert.AreEqual(1966,Money);
            Assert.AreEqual(120,log.Read().Current.SeaSpend);
            Reload();
            Assert.AreEqual(BattleOutcome.Prize,action.Result);
            Assert.AreEqual(SeaDecision.Declined,action.Request(BattleAction.Accept));
            Assert.AreEqual(3,Ship.Cargo["rum"]);
        }

        [Test]
        public void Encounter_PartialLoadExpiresWithoutInventingARefund()
        {
            Purchase(true);
            Leave();
            Send(BattleAction.Load,Ammunition.Chain);
            Send(BattleAction.Retreat);
            SaveSystem.SaveVoyage(Pose());
            Reload();
            Assert.IsTrue(action.Read().Retreating);
            for (int tick=0;action.Active && tick<6100;tick++) Step();
            Assert.AreEqual(BattleOutcome.Escape,action.Result);
            Assert.AreEqual(0,Ship.LoadedCount);
            Assert.AreEqual(2,action.Chain);
            Assert.AreEqual(24,boat.MagazineKg);
            Assert.AreEqual(2,Entries());
            Reload();
            Assert.IsTrue(action.ResolvedHere);
            for (int i=0;i<10;i++) Step();
            Assert.IsFalse(action.Active);
            Assert.AreEqual(10,Ship.Cargo["sugar"]);
        }

        [Test]
        public void Encounter_RejectsChangedRivalWithoutRewritingCheckpoint()
        {
            Purchase(false);
            Leave();
            SaveSystem.SaveVoyage(Pose());
            Sql("UPDATE ships SET state_json=json_set(state_json,'$.redPennantV1.other.hp',84)");
            var bytes=File.ReadAllBytes(file);
            Assert.AreEqual(SaveStatus.Corrupt,SaveSystem.Preview().Status);
            Assert.IsFalse(SaveSystem.Load());
            CollectionAssert.AreEqual(bytes,File.ReadAllBytes(file));
        }

        [Test]
        public void Encounter_FailedSettlementFreezesExactStep()
        {
            Purchase(false);
            Leave();
            Sql("CREATE TRIGGER no_sea BEFORE INSERT ON asset_postings WHEN NEW.kind='sea-v1' BEGIN SELECT RAISE(ABORT,'test'); END");
            var before=File.ReadAllBytes(file);
            Assert.AreEqual(SeaDecision.Ready,action.Request(BattleAction.Surrender));
            Assert.AreEqual(HullNotice.Retry,Step(true));
            Assert.AreEqual(10,Ship.Cargo["sugar"]);
            Assert.AreEqual(0,Entries());
            Assert.Throws<InvalidOperationException>(()=>SaveSystem.SaveVoyage(Pose()));
            CollectionAssert.AreEqual(before,File.ReadAllBytes(file));
            Sql("DROP TRIGGER no_sea");
            Assert.AreEqual(HullNotice.None,hull.Retry());
            Assert.AreEqual(HullNotice.Refused,hull.Retry());
            Assert.AreEqual(1,Entries());
            Reload();
            Assert.AreEqual(7,Ship.Cargo["sugar"]);
        }
    }
}
