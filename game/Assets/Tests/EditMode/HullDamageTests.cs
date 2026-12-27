using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;
using Whalebone.Systems.Economy;

namespace Save.Tests
{
#if !UNITY_5_3_OR_NEWER
    [NonParallelizable]
#endif
    public sealed class HullDamageTests
    {
        private string folder,file;
        private FishingBoat boat;
        private WeatherClock clock;
        private SaveSystem.SavedHullHost host;
        private readonly SeaSampler sea=new SeaSampler();
        private string mode;
        private static IslandSite Town=>IslandChart.Town;
        private static ShipState Ship=>GameState.CurrentShip;
        private int funds;

        [SetUp]
        public void Begin()
        {
            folder=Path.GetFullPath(Path.Combine(Path.GetTempPath(),"wir-leak-"+Guid.NewGuid().ToString("N")));
            file=Path.Combine(folder,"save.db");
            SaveSystem.DbPath = file;
            SaveSystem.LegacyDbPath = null;
            Assert.AreEqual(file, SaveSystem.ResolveDbPath());
            Assert.IsFalse(File.Exists(file));
            GameState.Reset();
            SaveSystem.NewGame(new NewGameParams{CaptainName="船匠"});
            mode="shore";
            boat=FishingBoat.AtBerth(Town,"small_fishing");
            clock=new WeatherClock(68,33000,Ship.Climate);
            Assert.AreEqual(VesselStepResult.Anchored,boat.Step(clock.Current,sea));
            host=SaveSystem.OpenHullHost(boat,clock,Capture);
            var log=SaveSystem.OpenPassageLog(boat,Capture);
            Assert.AreEqual(PassageStatus.Registered,log.Observe());
            var market=new Market(SaveSystem.OpenTradeHost(boat,Capture,()=>Goods.Town));
            var quote=market.Quote(TradeSide.Buy,"sugar",10);
            Assert.AreEqual(TradeStatus.Applied,market.Execute("sugar_10",quote.Quote).Status);
            funds=GameState.CurrentPlayer.Money;
        }

        [TearDown]
        public void End()
        {
            GameState.Reset();
            SaveSystem.DbPath=SaveSystem.LegacyDbPath=null;
            if (Directory.Exists(folder)) Directory.Delete(folder,true);
        }

        private VoyageSnapshot Capture() => mode=="shore"
            ? new VoyageSnapshot(68,clock.Tick,boat.ExportSnapshot(),"shore",Town.LandingX,Town.LandingY,Town.LandingZ,0)
            : new VoyageSnapshot(68,clock.Tick,boat.ExportSnapshot(),"helm",-1.1,.51,0,90);

        private void Bind()
        {
            var view=GameState.Voyage;
            mode=view.Mode;
            boat=FishingBoat.Restore(view.Boat);
            clock=new WeatherClock(68,view.Tick,Ship.Climate);
            host=SaveSystem.OpenHullHost(boat,clock,Capture);
        }

        private void Reload()
        {
            GameState.Reset();
            Assert.AreEqual(SaveStatus.Ready,SaveSystem.Preview().Status);
            Assert.IsTrue(SaveSystem.LoadCurrent(SaveSystem.Preview()));
            Assert.AreEqual(funds,GameState.CurrentPlayer.Money);
            Bind();
        }

        private void Sql(string text)
        {
            using var db=new SqliteDb(file);
            db.Execute(text);
        }

        private int Rows()
        {
            using var db=new SqliteDb(file,readOnly:true);
            return db.Query("SELECT sequence FROM asset_postings WHERE kind='hull-v1'").Count;
        }

        private HullNotice Step()
        {
            boat.Step(clock.Next,sea,IslandChart.CanOccupy);
            clock.Advance();
            return host.Step();
        }

        private void Hit(bool fail=false)
        {
            mode="helm";
            boat.AssignHelm(HelmSource.Player);
            boat.Command(HelmSource.Player,VesselCommand.WeighAnchor);
            for (int i=0;i<650;i++)
            {
                boat.Command(HelmSource.Player,VesselCommand.Sail,Math.Min(1,boat.Sail+.013));
                var result=Step();
                if (result==HullNotice.None) continue;
                Assert.Greater(boat.ImpactMillimetresPerSecond,3500);
                Assert.AreEqual(fail?HullNotice.Retry:HullNotice.Breach,result);
                return;
            }
            Assert.Fail("原港强风直航未触发栈桥碰撞");
        }

        private void Anchor()
        {
            boat.Command(HelmSource.Player,VesselCommand.Sail,0);
            Assert.AreEqual(VesselCommandResult.Applied,boat.Command(HelmSource.Player,VesselCommand.DropAnchor));
        }

        private void Run(int ticks)
        {
            for (int i=0;i<ticks;i++)
            {
                var notice=Step();
                if (notice==HullNotice.Refused || notice==HullNotice.Retry || notice==HullNotice.Reload)
                    Assert.Fail(notice+" at "+clock.Tick);
                if (notice==HullNotice.Sunk) return;
            }
        }

        [Test]
        public void Damage_CollisionRepairAndBailSurviveReload()
        {
            Hit();
            Assert.AreEqual(0,Ship.Hull);
            Assert.AreEqual(1,Rows());
            Assert.IsTrue(Directory.GetFiles(Path.Combine(folder,"Backups"),"*.db").Length>0);
            Assert.AreEqual(HullNotice.Refused,host.StartWork(HullWork.Patch));
            Anchor();
            Run(300);
            Assert.Greater(host.FloodKg,0);
            Assert.AreEqual(HullNotice.Refused,host.StartWork(HullWork.Pump));
            Assert.AreEqual(HullNotice.Working,host.StartWork(HullWork.Patch));
            Run(117);
            SaveSystem.SaveVoyage(Capture());
            int water=host.FloodKg;
            double draft=boat.Draft;
            Reload();
            Assert.AreEqual(water,host.FloodKg);
            Assert.AreEqual(draft,boat.Draft);
            Assert.IsTrue(host.Busy);
            Run(183);
            Assert.IsTrue(host.Read().Patched);
            Assert.IsTrue(host.Read().CanPump);
            Assert.AreEqual(HullNotice.Working,host.StartWork(HullWork.Pump));
            Run(1000);
            Assert.AreEqual(0,host.FloodKg);
            Assert.IsFalse(host.Unsafe);
            Assert.AreEqual(10,Ship.Cargo["sugar"]);
            Assert.AreEqual(0,Ship.Hull);
            Reload();
            Assert.IsTrue(host.Read().Patched);
            Assert.AreEqual(0,host.FloodKg);
            Assert.AreEqual(1,Rows());
        }

        [Test]
        public void Damage_SinkingTowAndRecoverOnce()
        {
            Hit();
            Anchor();
            bool lost=false,slid=false;
            for (int i=0;i<4000 && !host.Sunk;i++)
            {
                var n=Step();
                if (n==HullNotice.Retry) Assert.Fail("failed at "+clock.Tick);
                if (n==HullNotice.Lost) lost=true;
                if (host.Read().Exposure==DeckExposure.Sliding) slid=true;
            }
            Assert.IsTrue(lost && slid && host.Sunk);
            Assert.AreEqual(0,Ship.Cargo.Count);
            Assert.AreEqual(0,boat.CargoMass);
            Assert.GreaterOrEqual(Rows(),3);
            Reload();
            Assert.IsTrue(host.Sunk && host.Read().CanTow);
            Assert.AreEqual(HullNotice.Refused,host.StartWork(HullWork.Pump));
            var previous=host;
            var veteran=GameState.CrewAgents.Single();
            float health=veteran.Stats.Health;
            Sql("CREATE TRIGGER rescue_stop BEFORE INSERT ON ships BEGIN SELECT RAISE(ABORT,'stop'); END");
            var original=File.ReadAllBytes(file);
            Assert.AreEqual(HullNotice.Retry,host.RequestTow());
            Assert.AreEqual(health,veteran.Stats.Health);
            CollectionAssert.AreEqual(original,File.ReadAllBytes(file));
            Sql("DROP TRIGGER rescue_stop");
            Assert.AreEqual(HullNotice.Towed,host.Retry());
            Assert.AreEqual(HullNotice.Refused,previous.RequestTow());
            Reload();
            Assert.IsTrue(host.Read().Patched);
            var recovered=GameState.CrewAgents.Single();
            Assert.AreEqual(veteran.Id,recovered.Id);
            Assert.AreEqual(health-6,recovered.Stats.Health);
            Assert.AreEqual(1,recovered.Memory.ExportSnapshot().Events.Count(v=>v.Kind=="wreck_rescue"));
            Assert.AreEqual(Town,IslandChart.MooredAt(boat));
            Assert.AreEqual(0,Ship.Hull);
            Assert.IsFalse(host.Sunk);
            // 划到可见落水点附近，锚泊，逐批捞回。不能重复入舱。
            boat.Command(HelmSource.Player,VesselCommand.WeighAnchor);
            for (int i=0;i<1500 && boat.X<4.5;i++)
            {
                boat.Row(HelmSource.Player,1,0);
                Run(1);
            }
            for (int i=0;i<200 && boat.Speed>.65;i++)
            {
                boat.Row(HelmSource.Player,-1,0);
                Run(1);
            }
            Anchor();
            for (int i=0;i<10 && host.Read().Units>0;i++)
            {
                Assert.IsTrue(host.Read().CanSalvage,host.Read().Distance.ToString());
                Assert.AreEqual(HullNotice.Working,host.StartWork(HullWork.Salvage));
                Run(200);
                Reload();
            }
            Assert.AreEqual(10,Ship.Cargo["sugar"]);
            Assert.AreEqual(180,boat.CargoMass);
            Assert.AreEqual(0,host.Read().Units);
            Assert.AreEqual(HullNotice.Refused,host.StartWork(HullWork.Salvage));
        }

        [Test]
        public void Damage_SameTickOldHelmCannotReplaceLiveAnchorage()
        {
            Hit();
            var stale=GameState.Voyage;
            Assert.IsFalse(stale.Boat.IsAnchored);
            Anchor();
            var original=File.ReadAllBytes(file);
            Assert.Throws<InvalidOperationException>(()=>SaveSystem.SaveVoyage(stale));
            CollectionAssert.AreEqual(original,File.ReadAllBytes(file));
            SaveSystem.Save();
            Reload();
            Assert.IsTrue(boat.IsAnchored);
            Assert.AreEqual(1,Rows());
        }

        [Test]
        public void Damage_FailedImpactCannotBeSkippedOrPostedTwice()
        {
            Sql("CREATE TRIGGER impact_stop BEFORE INSERT ON asset_postings WHEN NEW.kind='hull-v1' BEGIN SELECT RAISE(ABORT,'stop'); END");
            byte[] original=File.ReadAllBytes(file);
            Hit(true);
            Assert.AreEqual(60,Ship.Hull);
            Assert.AreEqual(0,Rows());
            Assert.IsTrue(host.NeedsRetry);
            Assert.Throws<InvalidOperationException>(()=>SaveSystem.SaveVoyage(Capture()));
            CollectionAssert.AreEqual(original,File.ReadAllBytes(file));
            Sql("DROP TRIGGER impact_stop");
            Assert.AreEqual(HullNotice.Breach,host.Retry());
            Assert.AreEqual(1,Rows());
            Assert.AreEqual(HullNotice.Refused,host.Retry());
            Reload();
            Assert.AreEqual(0,Ship.Hull);
        }

        [Test]
        public void Damage_FailedSafetyBackupLeavesOldWorldAndRetries()
        {
            string backups=Path.Combine(folder,"Backups");
            if (Directory.Exists(backups)) Directory.Move(backups,Path.Combine(folder,"initial"));
            File.WriteAllText(backups,"temporary test obstruction");
            var initial=File.ReadAllBytes(file);
            Hit(true);
            CollectionAssert.AreEqual(initial,File.ReadAllBytes(file));
            Assert.AreEqual(60,Ship.Hull);
            Assert.AreEqual(0,Rows());
            File.Delete(backups);
            Assert.AreEqual(HullNotice.Breach,host.Retry());
            Assert.IsTrue(Directory.GetFiles(backups,"*.db").Length>0);
            Assert.AreEqual(1,Rows());
        }

        [Test]
        public void Damage_LeavingAnchorInterruptsUnfinishedPatch()
        {
            Hit();
            Anchor();
            Run(75);
            Assert.AreEqual(HullNotice.Working,host.StartWork(HullWork.Patch));
            Assert.AreEqual(HullNotice.Refused,host.StartWork(HullWork.Patch));
            Run(80);
            boat.Command(HelmSource.Player,VesselCommand.WeighAnchor);
            Assert.AreEqual(HullNotice.Interrupted,Step());
            Reload();
            Assert.IsFalse(host.Read().Patched);
            Assert.IsFalse(host.Busy);
            Assert.IsFalse(boat.IsAnchored);
            Assert.AreEqual(60,host.Read().Leak);
        }

        [Test]
        public void Damage_StaleWorldCannotRetryOrClaimRepair()
        {
            Hit();
            Anchor();
            var previous=host;
            SaveSystem.SaveVoyage(Capture());
            Reload();
            var bytes=File.ReadAllBytes(file);
            Assert.IsNull(previous.Read());
            Assert.AreEqual(HullNotice.Refused,previous.StartWork(HullWork.Patch));
            Assert.AreEqual(HullNotice.Refused,previous.Retry());
            Assert.AreEqual(HullNotice.Refused,previous.RequestTow());
            CollectionAssert.AreEqual(bytes,File.ReadAllBytes(file));
        }

        [Test]
        public void Damage_AdriftCargoExpiresAtThreeDaysAndCannotBeTakenFromShore()
        {
            Hit();
            Anchor();
            Run(3000);
            Assert.IsTrue(host.Sunk);
            Assert.AreEqual(HullNotice.Towed,host.RequestTow());
            Reload();
            var lot=Ship.Damage.Debris.First();
            Assert.IsTrue(lot.Active(lot.Tick+179999));
            Assert.IsFalse(lot.Active(lot.Tick+180000));
            Assert.IsNull(Ship.Damage.Nearest(boat.X,boat.Z,lot.Tick-1));
            boat.AssignHelm(HelmSource.None);
            mode="shore";
            Run(6200);
            Assert.Less(host.Read().Distance,12);
            Assert.IsFalse(host.Read().OnBoard);
            Assert.IsFalse(host.Read().CanSalvage);
            Assert.AreEqual(HullNotice.Refused,host.StartWork(HullWork.Salvage));
            Run(180000);
            Assert.AreEqual(-1,host.Read().Distance);
            SaveSystem.SaveVoyage(Capture());
            Reload();
            Assert.AreEqual(0,Ship.Damage.Debris.Count);
            Assert.AreEqual(0,Ship.Cargo.Count);
        }

        [TestCase("UPDATE ships SET state_json=json_set(state_json,'$.hullConditionV1.water',1)")]
        [TestCase("UPDATE ships SET state_json=json_remove(state_json,'$.hullConditionV1')")]
        [TestCase("UPDATE ships SET state_json=json_set(state_json,'$.tilt',5)")]
        [TestCase("DELETE FROM asset_postings WHERE kind='hull-v1'")]
        public void Damage_ModifiedStateNotAccepted(string command)
        {
            Hit();
            Sql(command);
            var copy=File.ReadAllBytes(file);
            Assert.AreEqual(SaveStatus.Corrupt,SaveSystem.Preview().Status);
            Assert.IsFalse(SaveSystem.Load());
            CollectionAssert.AreEqual(copy,File.ReadAllBytes(file));
        }
    }
}
