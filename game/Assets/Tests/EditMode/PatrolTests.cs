using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Factions;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;

namespace Save.Tests
{
#if !UNITY_5_3_OR_NEWER
    [NonParallelizable]
#endif
    public sealed class PatrolTests
    {
        private string directory,file;
        private bool shore;
        private FishingBoat vessel;
        private WeatherClock clock;
        private readonly SeaSampler water=new SeaSampler();
        private SaveSystem.SavedHullHost hull;
        private SaveSystem.SavedWatchHost watch;
        private SaveSystem.SavedSupplyHost stores;
        private SaveSystem.SavedSeaHost battle;
        private SaveSystem.PatrolHost patrol;
        private SaveSystem.SavedPassageLog ledger;
        private static ShipState Ship=>GameState.CurrentShip;
        private static PlayerState Captain=>GameState.CurrentPlayer;
        private static IslandSite Town=>IslandChart.Town;
        private static int Memories=>GameState.CrewAgents.Single().Memory.ExportSnapshot()
            .Events.Count(item=>item.Kind=="customs_inspection");

        [SetUp]
        public void SetUp()
        {
            directory=Path.GetFullPath(Path.Combine(Path.GetTempPath(),"wir-roadstead-"+Guid.NewGuid().ToString("N")));
            file=Path.Combine(directory,"save.db");
            SaveSystem.DbPath = file;
            SaveSystem.LegacyDbPath = null;
            Assert.AreEqual(file, SaveSystem.ResolveDbPath());
            Assert.IsFalse(File.Exists(file));
            GameState.Reset();
            SaveSystem.NewGame(new NewGameParams{CaptainName="临检"});
            Bind();
        }

        [TearDown]
        public void TearDown()
        {
            GameState.Reset();
            SaveSystem.DbPath=SaveSystem.LegacyDbPath=null;
            if (Directory.Exists(directory)) Directory.Delete(directory,true);
        }

        private VoyageSnapshot Capture()=>shore?
            new VoyageSnapshot(68,clock.Tick,vessel.ExportSnapshot(),"shore",Town.LandingX,Town.LandingY,Town.LandingZ,10):
            new VoyageSnapshot(68,clock.Tick,vessel.ExportSnapshot(),"helm",-1.1,.51,0,90);

        private void Bind()
        {
            var pose=GameState.Voyage;
            shore=pose==null || pose.Mode=="shore";
            clock=new WeatherClock(68,pose?.Tick??9990,Ship.Climate);
            vessel=pose==null?FishingBoat.AtBerth(Town,Ship.ShipTypeId):FishingBoat.Restore(pose.Boat);
            if (pose==null) Assert.AreEqual(VesselStepResult.Anchored,vessel.Step(clock.Current,water));
            hull=SaveSystem.OpenHullHost(vessel,clock,Capture);
            stores=SaveSystem.OpenSupplyHost(vessel,Capture,()=>false);
            watch=SaveSystem.OpenWatchHost(vessel,clock,()=>null,()=>true);
            battle=SaveSystem.OpenSeaHost(vessel,clock,watch);
            patrol=SaveSystem.OpenPatrolHost(vessel,clock);
            ledger=SaveSystem.OpenPassageLog(vessel,Capture);
            if (pose==null) Assert.AreEqual(PassageStatus.Registered,ledger.Observe());
        }

        private void Reload()
        {
            GameState.Reset();
            var preview=SaveSystem.Preview();
            Assert.AreEqual(SaveStatus.Ready,preview.Status);
            Assert.IsTrue(SaveSystem.LoadCurrent(preview));
            Bind();
        }

        private void Execute(string sql)
        {
            using var db=new SqliteDb(file);
            db.Execute(sql);
        }

        private int Searches()
        {
            using var db=new SqliteDb(file,true);
            return db.Query("SELECT sequence FROM asset_postings WHERE kind IN ('trade-patrol-v1','trade-custody-v1')").Count;
        }

        private HullNotice Step(bool failure=false)
        {
            var result=vessel.Step(clock.Next,water,patrol.CanMove);
            if (result==VesselStepResult.OutOfSequence || result==VesselStepResult.InvalidEnvironment)
                Assert.Fail("vessel rejected step");
            clock.Advance();
            if (!watch.Advance()) Assert.Fail("duty clock");
            var status=hull.Step();
            if (!failure && (hull.NeedsRetry || status==HullNotice.Refused))
                Assert.Fail(status+" at "+clock.Tick+" during "+patrol.Result);
            if (!hull.NeedsRetry && clock.Tick>=stores.NextDueTick) stores.Advance();
            return status;
        }

        private void Approach(string product="tobacco",bool reload=false,int units=2,bool failHail=false)
        {
            var host=SaveSystem.OpenTradeHost(vessel,Capture,()=>shore?Goods.Town:null);
            var market=new Market(host);
            for(int n=0;n<2;n++)
            {
                var sale=market.Quote(TradeSide.Buy,product,n==0?1:units-1);
                Assert.AreEqual(TradeStatus.Applied,market.Execute("batch"+n,sale.Quote).Status);
            }
            while (clock.Tick<17600) Step();
            shore=false;
            vessel.AssignHelm(HelmSource.Player);
            Assert.IsTrue(watch.SyncDuty());
            vessel.Command(HelmSource.Player,VesselCommand.WeighAnchor);
            bool recorded=false,retried=false;
            if (failHail)
                Execute("CREATE TRIGGER refuse_hail BEFORE INSERT ON ships WHEN instr(NEW.state_json,'patrolV1')>0 BEGIN SELECT RAISE(ABORT,'stop'); END");
            for(int i=0;i<3800 && !patrol.Active;i++)
            {
                vessel.Row(HelmSource.Player,1,0);
                var result=Step(failHail);
                if (hull.NeedsRetry)
                {
                    Assert.AreEqual(HullNotice.Retry,result);
                    Assert.IsTrue(recorded && failHail && !retried);
                    var frozen=Capture();
                    Assert.IsFalse(patrol.Active);
                    Assert.AreEqual(VesselCommandResult.Unauthorized,vessel.OnDeck(VesselCommand.Sail,1));
                    Assert.AreEqual(VesselCommandResult.Unauthorized,vessel.Row(HelmSource.Player,1,0));
                    vessel.AssignHelm(HelmSource.Crew);
                    Assert.IsTrue(MarketStore.SameVoyage(frozen,Capture()));
                    Execute("DROP TRIGGER refuse_hail");
                    Assert.AreEqual(HullNotice.None,hull.Retry());
                    Assert.IsTrue(patrol.Active);
                    Assert.AreEqual(1,patrol.Cases);
                    Assert.AreEqual(frozen.Tick,GameState.Voyage.Tick);
                    retried=true;
                }
                if (!recorded && ledger.OutsideHarbor(Town.Id))
                {
                    Assert.AreEqual(PassageStatus.Departed,ledger.Observe());
                    recorded=true;
                }
            }
            Assert.AreEqual(failHail,retried);
            Assert.AreEqual(PatrolResult.Hailed,patrol.Result,"x="+vessel.X+" tick="+clock.Tick);
            Assert.IsTrue(patrol.Vessel.IsAnchored);
            Assert.IsFalse(patrol.Request(PatrolReply.Pay));
            for(int i=0;i<250 && vessel.Speed>.66;i++)
            {
                vessel.Row(HelmSource.Player,-1,0);
                Step();
            }
            Assert.AreEqual(VesselCommandResult.Applied,vessel.Command(HelmSource.Player,VesselCommand.DropAnchor));
            if (reload)
            {
                for(int i=0;i<160;i++) Step();
                Assert.IsFalse(patrol.Vessel.IsAnchored);
                var previous=patrol.Vessel.ExportSnapshot();
                SaveSystem.SaveVoyage(Capture());
                Reload();
                Assert.AreEqual(previous.X,patrol.Vessel.X);
                Assert.AreEqual(previous.Z,patrol.Vessel.Z);
                Assert.AreEqual(previous.Heading,patrol.Vessel.Heading);
            }
            for (int t=0;t<2300 && !patrol.MayBoard;t++) Step();
            Assert.IsTrue(patrol.MayBoard,"range "+patrol.Range+" at "+clock.Tick);
            Assert.LessOrEqual(patrol.Range,19);
            Assert.IsFalse(battle.Active);
        }

        [Test]
        public void Search_FineTakesBothLotsOnlyOnce()
        {
            Approach(reload:true);
            int before=Captain.Money;
            Assert.AreEqual(2,patrol.Pieces);
            Assert.IsFalse(patrol.Request(PatrolReply.Papers));
            Assert.IsTrue(patrol.Request(PatrolReply.Pay));
            Assert.IsFalse(patrol.Request(PatrolReply.Wait));
            Step();
            Assert.AreEqual(PatrolResult.Paid,patrol.Result);
            Assert.AreEqual(before-12,Captain.Money);
            Assert.AreEqual(0,vessel.CargoMass);
            Assert.AreEqual(-6,SaveSystem.Standing(MaritimePower.Anchor));
            Assert.IsFalse(SaveSystem.Signals(Goods.Town,clock.Tick).Detained);
            Assert.IsTrue(SaveSystem.Signals(Goods.Town,clock.Tick).Wanted);
            var log=ledger.Read().Current;
            Assert.AreEqual(2,log.SeizedUnits);
            Assert.AreEqual(12,log.Fines);
            Assert.AreEqual(0,log.Sales);
            Assert.AreEqual(1,Searches());
            Reload();
            Assert.IsFalse(patrol.Request(PatrolReply.Pay));
            Assert.AreEqual(before-12,Captain.Money);
            vessel.Command(HelmSource.Player,VesselCommand.WeighAnchor);
            for(int i=0;i<80;i++) Step();
            Assert.IsFalse(patrol.Active);
            Assert.AreEqual(1,Searches());
        }

        [Test]
        public void Search_CustodyPreservesExactDeadline()
        {
            Approach();
            int before=Captain.Money;
            Assert.IsTrue(patrol.Request(PatrolReply.Wait));
            Step();
            long end=clock.Tick+1500;
            Assert.IsTrue(patrol.Held);
            Assert.AreEqual(end,patrol.ReleaseAt);
            for(int t=0;t<300;t++) Step();
            SaveSystem.SaveVoyage(Capture());
            Reload();
            Assert.AreEqual(end,patrol.ReleaseAt);
            vessel.AssignHelm(HelmSource.Crew);
            Assert.AreEqual(HelmSource.Player,vessel.Helm);
            Assert.AreEqual(VesselCommandResult.Unauthorized,vessel.Command(HelmSource.Player,VesselCommand.WeighAnchor));
            Assert.AreEqual(HullNotice.Refused,hull.StartWork(HullWork.Salvage));
            Assert.AreEqual(VesselCommandResult.Unauthorized,vessel.OnDeck(VesselCommand.WeighAnchor));
            Assert.AreEqual(VesselCommandResult.Unauthorized,vessel.Row(HelmSource.Player,1,0));
            while(clock.Tick<end-1) Step();
            Assert.IsTrue(patrol.Held);
            Assert.IsFalse(patrol.Request(PatrolReply.Pay));
            Step();
            Assert.AreEqual(PatrolResult.Served,patrol.Result);
            Assert.AreEqual(before,Captain.Money);
            Assert.AreEqual(0,vessel.CargoMass);
            Assert.AreEqual(1,Searches());
            Reload();
            Assert.AreEqual(PatrolResult.Served,patrol.Result);
            Assert.AreEqual(0,ledger.Read().Current.Fines);
            Assert.AreEqual(1,Memories);
            Assert.AreEqual(VesselCommandResult.Applied,vessel.Command(HelmSource.Player,VesselCommand.WeighAnchor));
        }

        [Test]
        public void Search_PapersReleaseLawfulFreight()
        {
            Approach("timber");
            int before=Captain.Money;
            Assert.AreEqual(0,patrol.Pieces);
            Assert.IsFalse(patrol.Request(PatrolReply.Wait));
            Assert.IsTrue(patrol.Request(PatrolReply.Papers));
            Step();
            Reload();
            Assert.AreEqual(PatrolResult.Cleared,patrol.Result);
            Assert.AreEqual(before,Captain.Money);
            Assert.AreEqual(72,vessel.CargoMass);
            Assert.AreEqual(1,Memories);
            Assert.AreEqual(0,Searches());
        }

        [Test]
        public void Search_PhysicalFailureRollsBackBothShips()
        {
            Approach();
            Execute("CREATE TRIGGER stop_search BEFORE INSERT ON asset_postings WHEN NEW.kind='trade-patrol-v1' BEGIN SELECT RAISE(ABORT,'refused'); END");
            var original=File.ReadAllBytes(file);
            int before=Captain.Money;
            Assert.IsTrue(patrol.Request(PatrolReply.Pay));
            Assert.AreEqual(HullNotice.Retry,Step(true));
            Assert.IsTrue(hull.NeedsRetry);
            Assert.AreEqual(VesselCommandResult.Unauthorized,vessel.OnDeck(VesselCommand.WeighAnchor));
            Assert.AreEqual(VesselCommandResult.Unauthorized,vessel.Command(HelmSource.Player,VesselCommand.Sail,1));
            vessel.AssignHelm(HelmSource.None);
            Assert.AreEqual(HelmSource.Player,vessel.Helm);
            Assert.AreEqual(18,vessel.CargoMass);
            Assert.AreEqual(before,Captain.Money);
            Assert.AreEqual(0,Memories);
            CollectionAssert.AreEqual(original,File.ReadAllBytes(file));
            Assert.Throws<InvalidOperationException>(()=>SaveSystem.SaveVoyage(Capture()));
            Execute("DROP TRIGGER stop_search");
            Assert.AreEqual(HullNotice.None,hull.Retry());
            Assert.AreEqual(HullNotice.Refused,hull.Retry());
            Reload();
            Assert.AreEqual(1,Searches());
            Assert.AreEqual(1,Memories);
            Assert.AreEqual(before-12,Captain.Money);
        }

        [Test]
        public void Search_ChangedPositionCannotResume()
        {
            Approach();
            SaveSystem.SaveVoyage(Capture());
            Execute("UPDATE ships SET state_json=json_set(state_json,'$.patrolV1.vessel.x',0)");
            var bytes=File.ReadAllBytes(file);
            Assert.AreEqual(SaveStatus.Corrupt,SaveSystem.Preview().Status);
            Assert.IsFalse(SaveSystem.Load());
            CollectionAssert.AreEqual(bytes,File.ReadAllBytes(file));
        }

        [Test]
        public void Search_SwappedPenaltyCannotResume()
        {
            Approach();
            Assert.IsTrue(patrol.Request(PatrolReply.Wait));
            Step();
            Execute("UPDATE asset_postings SET kind='trade-patrol-v1' WHERE kind='trade-custody-v1'");
            Assert.AreEqual(SaveStatus.Corrupt,SaveSystem.Preview().Status);
        }

        [Test]
        public void Search_RejectsWrongShipAndDuplicateHost()
        {
            var other=FishingBoat.AtBerth(Town,Ship.ShipTypeId);
            Assert.Throws<InvalidOperationException>(()=>SaveSystem.OpenPatrolHost(other,clock));
            Assert.Throws<InvalidOperationException>(()=>SaveSystem.OpenPatrolHost(vessel,clock));
            var prior=patrol;
            Approach();
            SaveSystem.SaveVoyage(Capture());
            Reload();
            Assert.IsFalse(prior.Request(PatrolReply.Pay));
            Assert.IsTrue(patrol.MayBoard);
        }

        [Test]
        public void Search_RefusesBeforeApproachAndAfterStandDown()
        {
            Assert.IsFalse(patrol.Request(PatrolReply.Wait));
            Approach();
            int cash=Captain.Money;
            while(clock.Tick<24999) Step();
            Assert.IsTrue(patrol.Active);
            Assert.IsTrue(patrol.Request(PatrolReply.Pay));
            Step();
            Assert.AreEqual(PatrolResult.Recalled,patrol.Result);
            Assert.IsFalse(patrol.Request(PatrolReply.Pay));
            Assert.AreEqual(0,Searches());
            Reload();
            Assert.AreEqual(2,Ship.Cargo["tobacco"]);
            Assert.AreEqual(cash,Captain.Money);
        }

        [Test]
        public void Search_InsolventSkipperCanWait()
        {
            Approach(units:11);
            int cash=Captain.Money;
            Assert.Less(cash,patrol.Fine);
            Assert.IsFalse(patrol.CanPay);
            Assert.IsFalse(patrol.Request(PatrolReply.Pay));
            Assert.IsTrue(patrol.Request(PatrolReply.Wait));
            Step();
            Reload();
            Assert.IsTrue(patrol.Held);
            Assert.AreEqual(cash,Captain.Money);
            Assert.AreEqual(0,Ship.Cargo.Count);
            Assert.AreEqual(11,ledger.Read().Current.SeizedUnits);
            Assert.AreEqual(0,ledger.Read().Current.Fines);
        }

        [Test]
        public void Search_RejectsMissingJournalAndInvalidLeg()
        {
            Approach();
            Assert.IsTrue(patrol.Request(PatrolReply.Pay));
            Step();
            string original;
            using (var db=new SqliteDb(file,true))
                original=(string)db.Query("SELECT state_json FROM ships")[0]["state_json"];
            Execute("UPDATE ships SET state_json=json_set(state_json,'$.patrolV1.cases[0][0]',2)");
            Assert.AreEqual(SaveStatus.Corrupt,SaveSystem.Preview().Status);
            using (var db=new SqliteDb(file))
                db.Execute("UPDATE ships SET state_json=json_remove(?,'$.patrolV1')",original);
            Execute("UPDATE save_revision SET revision=replace(revision,'_patrol1','')");
            Assert.AreEqual(SaveStatus.Corrupt,SaveSystem.Preview().Status);
        }
        [Test]
        public void Search_InitialWriteRetriesWithoutMoving()
        {
            Approach(failHail:true);
            SaveSystem.SaveVoyage(Capture());
            Reload();
            Assert.IsTrue(patrol.MayBoard);
            Assert.AreEqual(1,patrol.Cases);
            Assert.AreEqual(0,Searches());
        }

        [Test]
        public void Search_MoveCancelsPendingConsent()
        {
            Approach();
            int balance=Captain.Money;
            Assert.IsTrue(patrol.Request(PatrolReply.Pay));
            Assert.AreEqual(VesselCommandResult.Applied,vessel.Command(HelmSource.Player,VesselCommand.WeighAnchor));
            Step();
            Assert.IsFalse(patrol.Waiting);
            Assert.IsTrue(patrol.Active);
            Assert.AreEqual(0,Searches());
            Assert.AreEqual(18,vessel.CargoMass);
            Assert.AreEqual(balance,Captain.Money);
            Assert.AreEqual(VesselCommandResult.Applied,vessel.Command(HelmSource.Player,VesselCommand.DropAnchor));
            Step();
            Assert.AreEqual(0,Searches());
        }

        [Test]
        public void Search_CustodySurvivesPatrolChange()
        {
            Approach();
            while(clock.Tick<24998) Step();
            Assert.IsTrue(patrol.Request(PatrolReply.Wait));
            Step();
            long due=patrol.ReleaseAt;
            Assert.AreEqual(26499,due);
            for(int t=0;t<700;t++) Step();
            SaveSystem.SaveVoyage(Capture());
            Reload();
            Assert.IsTrue(patrol.Held);
            Assert.IsTrue(vessel.CustomsHold);
            while (clock.Tick<due) Step();
            Assert.IsFalse(vessel.CustomsHold);
            Assert.AreEqual(PatrolResult.Served,patrol.Result);
            Assert.AreEqual(1,Searches());
        }
    }
}
