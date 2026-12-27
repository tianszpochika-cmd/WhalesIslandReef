using System;
using System.IO;
using NUnit.Framework;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;
using Whalebone.Systems.Survival;

namespace Save.Tests
{
    /// <summary>用原交易、交船与补给宿主创建临时世界，记录下钩、冷却和恢复；不打开玩家目录。</summary>
#if !UNITY_5_3_OR_NEWER
    [NonParallelizable]
#endif
    public sealed class SloopFishingTests
    {
        private string folder, file;
        private FishingBoat boat;
        private WeatherClock clock;
        private SaveSystem.SavedSupplyHost stores;
        private string mode;
        private double x, y, z;

        [SetUp]
        public void Start()
        {
            folder = Path.Combine(Path.GetTempPath(), "wir-line-" + Guid.NewGuid().ToString("N"));
            file = Path.Combine(folder, "save.db");
            SaveSystem.DbPath = file;
            SaveSystem.LegacyDbPath = null;
            Assert.AreEqual(file, SaveSystem.ResolveDbPath());
            Assert.IsFalse(File.Exists(file));
            GameState.Reset();
            SaveSystem.NewGame(new NewGameParams { CaptainName = "下钩" });
            // 仅构造既有 v2 临时夹具的期初金额。后续换船必须经过选择、支付与真实升级流程。
            using (var db = new SqliteDb(file)) db.Execute("DROP TABLE asset_postings; DROP TABLE trade_receipts; " +
                "DROP TABLE market_state; PRAGMA user_version=2; UPDATE players SET money=5000;");
            GameState.Reset();
            Assert.IsTrue(SaveSystem.UpgradeAndLoad(SaveSystem.Preview()).Succeeded);
            var town = IslandChart.Town;
            boat = FishingBoat.AtBerth(town,"small_fishing");
            clock = new WeatherClock(68,1,GameState.CurrentShip.Climate);
            Assert.AreEqual(VesselStepResult.Anchored,boat.Step(clock.Current,new SeaSampler()));
            mode = "shore";
            x = town.LandingX;
            y = town.LandingY;
            z = town.LandingZ;
            var host = SaveSystem.OpenTradeHost(boat,Capture,() => Goods.Town);
            var log = SaveSystem.OpenPassageLog(boat,Capture);
            Assert.AreEqual(PassageStatus.Registered,log.Observe());
            var offer = host.ReviewSloop();
            Assert.IsTrue(offer.CanPay);
            Assert.AreEqual(DeliveryResult.Applied,host.AcceptSloop(offer));
            Reload();
            mode = "deck";
            x = -4.8;
            y = 1.2;
            z = 0;
        }

        [TearDown]
        public void End()
        {
            GameState.Reset();
            SaveSystem.DbPath = SaveSystem.LegacyDbPath = null;
            var backup = Path.Combine(folder,"Backups");
            if (Directory.Exists(backup))
            {
                foreach (var item in Directory.GetFiles(backup)) File.Delete(item);
                Directory.Delete(backup);
            }
            if (Directory.Exists(folder))
            {
                foreach (var item in Directory.GetFiles(folder)) File.Delete(item);
                Directory.Delete(folder);
            }
        }

        private VoyageSnapshot Capture() => new VoyageSnapshot(clock.Seed,clock.Tick,boat.ExportSnapshot(),mode,x,y,z,90);

        private void Reload()
        {
            GameState.Reset();
            Assert.IsTrue(SaveSystem.Load());
            var p = GameState.Voyage;
            boat = FishingBoat.Restore(p.Boat);
            Assert.AreEqual("sloop", boat.ShipTypeId);
            clock = new WeatherClock(p.Seed,p.Tick,GameState.CurrentShip.Climate);
            stores = SaveSystem.OpenSupplyHost(boat,Capture,() => false);
        }

        [Test]
        public void SloopFishing_ReleasedHelmCanCastOnceAndReload()
        {
            int money = GameState.CurrentPlayer.Money;
            var data = File.ReadAllBytes(file);
            var before = stores.Read();
            Assert.IsTrue(before.OnDeck);
            Assert.AreEqual(SupplyStatus.Ready,before.Check(SupplyAction.Fish));
            CollectionAssert.AreEqual(data,File.ReadAllBytes(file));
            Assert.AreEqual(SupplyStatus.Applied,stores.Execute("line_1",SupplyAction.Fish).Status);
            Assert.AreEqual(1,stores.Read().Fish);
            Assert.AreEqual(SupplyStatus.Replay,stores.Execute("line_1",SupplyAction.Fish).Status);
            Assert.AreEqual(SupplyStatus.Cooldown,stores.Execute("line_2",SupplyAction.Fish).Status);
            Reload();
            Assert.AreEqual("deck",GameState.Voyage.Mode);
            Assert.AreEqual(1,stores.Read().Fish);
            Assert.AreEqual(SupplyStatus.Replay,stores.Execute("line_1",SupplyAction.Fish).Status);
            Assert.AreEqual(SupplyStatus.Cooldown,stores.Execute("line_2",SupplyAction.Fish).Status);
            Assert.AreEqual(money,GameState.CurrentPlayer.Money);
            Assert.IsEmpty(GameState.CurrentShip.Cargo);
        }

        [Test]
        public void SloopFishing_RealDeckAndTaperedEndsUseLocalCoordinates()
        {
            var bytes = File.ReadAllBytes(file);
            Check(-4.8,1.20,0,true);
            Check(-1.15,1.20,-1.4,true);
            Check(-1.15,1.20,1.4,true);
            Check(0,1.20,0,true);
            Check(3.95,1.20,.75,true);
            Check(-6.5,1.20,1.65,false);
            Check(6.25,1.20,1.1,false);
            Check(6.7,1.20,0,false);
            Check(-6.85,1.20,0,false);
            Check(0,.91,0,false);
            Check(0,1.62,0,false);
            Check(-1.15,1.20,-2.01,false);
            Assert.AreEqual(SupplyStatus.WrongPlace, stores.Execute("beyond", SupplyAction.Fish).Status);
            CollectionAssert.AreEqual(bytes,File.ReadAllBytes(file));

            void Check(double east, double height, double north, bool expected)
            {
                x=east; y=height; z=north;
                Assert.AreEqual(expected, stores.Read().OnDeck, east + "/" + height + "/" + north);
            }
        }

        [Test]
        public void SloopFishing_HelmShoreAndUnanchoredStayBlocked()
        {
            var bytes = File.ReadAllBytes(file);
            mode = "shore";
            x=IslandChart.Town.LandingX; y=IslandChart.Town.LandingY; z=IslandChart.Town.LandingZ;
            Assert.AreEqual(SupplyStatus.WrongPlace,stores.Read().Check(SupplyAction.Fish));
            mode = "helm";
            x=-4.8; y=1.2; z=0;
            boat.AssignHelm(HelmSource.Player);
            Assert.AreEqual(SupplyStatus.WrongPlace,stores.Read().Check(SupplyAction.Fish));
            Assert.AreEqual(VesselCommandResult.Applied,boat.Command(HelmSource.Player,VesselCommand.WeighAnchor));
            mode = "deck";
            boat.AssignHelm(HelmSource.None);
            Assert.AreEqual(SupplyStatus.AnchorFirst, stores.Execute("loose",SupplyAction.Fish).Status);
            CollectionAssert.AreEqual(bytes, File.ReadAllBytes(file));
        }
    }
}
