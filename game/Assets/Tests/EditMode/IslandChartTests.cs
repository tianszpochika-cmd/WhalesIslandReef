using System;
using System.IO;
using NUnit.Framework;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;

namespace Save.Tests
{
    /// <summary>只验证连续海域中的船位、地点与临时存档，现场落脚另由行走系统确认。</summary>
#if !UNITY_5_3_OR_NEWER
    [NonParallelizable]
#endif
    public sealed class IslandChartTests
    {
        private string _file;

        [SetUp]
        public void Begin()
        {
            _file = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "wir-island-" + Guid.NewGuid().ToString("N") + ".db"));
            SaveSystem.DbPath = _file;
            SaveSystem.LegacyDbPath = null;
            Assert.AreEqual(_file, Path.GetFullPath(SaveSystem.ResolveDbPath()));
            Assert.IsFalse(File.Exists(_file));
            GameState.Reset();
        }

        [TearDown]
        public void End()
        {
            GameState.Reset();
            SaveSystem.DbPath = null;
            SaveSystem.LegacyDbPath = null;
            foreach (string suffix in new[] { "", "-journal", "-wal", "-shm" }) File.Delete(_file + suffix);
        }

        private static FishingBoat At(IslandSite site) =>
            new FishingBoat(site.BerthX, site.BerthZ, IslandChart.BerthHeading);

        private static VoyageSnapshot Land(IslandSite site, FishingBoat boat) =>
            new VoyageSnapshot(68, 0, boat.ExportSnapshot(), "shore", site.LandingX, site.LandingY, site.LandingZ, 0);

        [Test]
        public void Island_ShoreWithDistantShipCannotEnterPlay()
        {
            SaveSystem.NewGame(new NewGameParams { CaptainName = "岸上" });
            var saved = Land(IslandChart.Town, new FishingBoat(1000, 0, 90));
            var revision = GameState.Revision;
            var initial = File.ReadAllBytes(_file);
            Assert.Throws<InvalidOperationException>(() => SaveSystem.SaveVoyage(saved));
            Assert.AreEqual(revision, GameState.Revision);
            CollectionAssert.AreEqual(initial, File.ReadAllBytes(_file));

            // 保留原夹具对已存在历史档的预览检查，仅在测试库中模拟旧版曾写入的船位。
            SaveSystem.SaveVoyage(Land(IslandChart.Town, At(IslandChart.Town)));
            GameState.Reset();
            Sql("UPDATE ships SET state_json=json_set(state_json,'$.voyage.boat.x',1000,'$.voyage.boat.z',0)");
            var original = File.ReadAllBytes(_file);
            var p = SaveSystem.Preview();
            Assert.AreEqual(SaveStatus.LegacyReadOnly, p.Status);
            Assert.AreEqual(SaveMigrationIssue.SeparatedFromShip, p.MigrationIssue);
            Assert.IsFalse(SaveSystem.LoadCurrent(p));
            Assert.IsFalse(p.RequiresUpgrade);
            Assert.IsNull(GameState.CurrentPlayer);
            Assert.Throws<InvalidOperationException>(() => SaveSystem.NewGame(new NewGameParams
            {
                CaptainName = "不覆盖", ConfirmedRevision = p.Revision, ConfirmedLegacy = p
            }));
            CollectionAssert.AreEqual(original, File.ReadAllBytes(_file));
        }

        [Test]
        public void Island_OnlyNewerPlayableSaveOffersReturn()
        {
            Assert.IsFalse(SaveSystem.ChangedOnDisk());
            SaveSystem.NewGame(new NewGameParams { CaptainName = "船长" });
            Assert.IsFalse(SaveSystem.ChangedOnDisk());
            Sql("UPDATE save_revision SET revision='other_committed_snapshot'");
            var other = File.ReadAllBytes(_file);
            Assert.IsTrue(SaveSystem.ChangedOnDisk());
            Assert.Throws<InvalidOperationException>(() => SaveSystem.Save());
            CollectionAssert.AreEqual(other, File.ReadAllBytes(_file));
            var preview = SaveSystem.Preview();
            Assert.IsTrue(SaveSystem.LoadCurrent(preview));
            Assert.IsFalse(SaveSystem.ChangedOnDisk());
            Sql("PRAGMA user_version=1000");
            Assert.IsFalse(SaveSystem.ChangedOnDisk());
        }

        private void Sql(string sql)
        {
            using var db = new SqliteDb(_file);
            db.Execute(sql);
        }

        private void AssertProtected()
        {
            var old = GameState.Voyage;
            var bytes = File.ReadAllBytes(_file);
            Assert.AreEqual(SaveStatus.Corrupt, SaveSystem.Preview().Status);
            Assert.IsFalse(SaveSystem.Load());
            Assert.Catch<Exception>(SaveSystem.Save);
            Assert.AreSame(old, GameState.Voyage);
            CollectionAssert.AreEqual(bytes, File.ReadAllBytes(_file));
        }

        [Test]
        public void Island_ThreeSitesUseDistinctLandAndBerths()
        {
            Assert.AreEqual(3, IslandChart.All.Count);
            Assert.AreEqual(PlayerState.StartingPortId, IslandChart.Town.Id);
            Assert.AreEqual(Goods.Village, IslandChart.Village.Id);
            Assert.IsFalse(IslandChart.Islet.HasMarket);
            Assert.IsNull(IslandChart.Find("unknown"));
            Assert.IsNull(IslandChart.ShoreAt(250, 180));
            Assert.IsNull(IslandChart.Nearest(double.NaN, 0));
            Assert.IsFalse(IslandChart.CanOccupy(100, 150, double.NaN));
            Assert.IsTrue(IslandChart.CanOccupy(250, 180, 180));
            foreach (var site in IslandChart.All)
            {
                Assert.AreSame(site, IslandChart.Find(site.Id));
                Assert.AreSame(site, IslandChart.ShoreAt(site.LandingX, site.LandingZ));
                Assert.AreSame(site, IslandChart.ShoreAt(site.FootX, site.FootZ));
                Assert.AreSame(site, IslandChart.ShoreAt(site.CenterX, site.RampZ));
                Assert.AreSame(site, IslandChart.Nearest(site.BerthX, site.BerthZ));
                Assert.AreSame(site, IslandChart.MooredAt(At(site)));
                Assert.IsFalse(IslandChart.CanOccupy(site.CenterX, site.CenterZ, 90));
                Assert.IsTrue(IslandChart.CanOccupy(site.BerthX, site.BerthZ, 90));
                Assert.IsFalse(IslandChart.CanOccupy(site.BerthX, site.BerthZ, 0));
                Assert.IsFalse(IslandChart.CanOccupy(site.BerthX, site.PierNorth + 1.13, 90));
                Assert.IsTrue(IslandChart.CanOccupy(site.BerthX, site.PierNorth + 1.131, 90));
            }
        }

        [Test]
        public void Island_MooringRequiresAnchorClearanceAndStrictRadius()
        {
            foreach (var site in IslandChart.All)
            {
                var boat = At(site);
                boat.Command(HelmSource.Player, VesselCommand.WeighAnchor);
                Assert.IsNull(IslandChart.MooredAt(boat));
                Assert.IsNull(IslandChart.MooredAt(new FishingBoat(site.BerthX + .65, site.BerthZ, 90)));
                Assert.IsNull(IslandChart.MooredAt(new FishingBoat(site.BerthX - .65, site.BerthZ, 90)));
                Assert.AreSame(site, IslandChart.MooredAt(new FishingBoat(site.BerthX + .649, site.BerthZ, 90)));
                Assert.IsNull(IslandChart.MooredAt(new FishingBoat(site.BerthX, site.BerthZ, 102)));
                // 距离和方向分别合格，但旋转后的船角已经伸入桥面。
                Assert.IsTrue(PortAccess.Moored(true, 0, -.64, 101.9));
                Assert.IsNull(IslandChart.MooredAt(new FishingBoat(site.BerthX, site.BerthZ - .64, 101.9)));
            }
        }

        [Test]
        public void Island_RealStepsStopBeforeEachPierAndBeach()
        {
            var sea = new SeaSampler();
            foreach (var site in IslandChart.All)
            {
                TestApproach(site.BerthX, site.BerthZ + 5, 180);
                TestApproach(site.CenterX, site.CenterZ - site.RadiusZ - 6, 0);
            }

            void TestApproach(double x, double z, double heading)
            {
                var boat = new FishingBoat(x, z, heading);
                var clock = new WeatherClock(68);
                boat.Command(HelmSource.Player, VesselCommand.WeighAnchor);
                for (int step = 0; step < 1100; step++)
                {
                    double east = boat.X, north = boat.Z;
                    boat.Row(HelmSource.Player, 1, 0);
                    var result = boat.Step(clock.Next, sea, IslandChart.CanOccupy);
                    clock.Advance();
                    if (result == VesselStepResult.Advanced) continue;
                    Assert.AreEqual(VesselStepResult.Blocked, result);
                    Assert.IsTrue(IslandChart.CanOccupy(boat.X, boat.Z, boat.Heading));
                    Assert.AreEqual(east, boat.X);
                    Assert.AreEqual(north, boat.Z);
                    Assert.AreEqual(0, boat.Speed);
                    return;
                }
                Assert.Fail("船未在陆地或桥面前停住");
            }
        }

        [Test]
        public void Island_OriginalShoreKeepsBeachRampDockAndGangplank()
        {
            SaveSystem.NewGame(new NewGameParams());
            var town = IslandChart.Town;
            var boat = At(town);
            foreach (var pos in new[] { (-.86, -4.5), (2.18, -2.4), (13.0, 1.4), (-13.0, -2.0), (-.86, 2.52), (9.1, -1.05) })
            {
                var old = new VoyageSnapshot(68, 0, boat.ExportSnapshot(), "shore", pos.Item1, .48, pos.Item2, 0);
                SaveSystem.SaveVoyage(old);
                using (var db = new SqliteDb(_file, readOnly: true))
                {
                    var row = db.Query("SELECT json_extract(state_json,'$.voyage.version') v FROM ships")[0];
                    Assert.AreEqual(1, row["v"]);
                }
                GameState.Reset();
                Assert.IsTrue(SaveSystem.Load());
                Assert.AreEqual(town.Id, GameState.Voyage.ShoreId);
                Assert.AreEqual(town.Id, GameState.CurrentPlayer.Location.PortId);
                Assert.AreEqual(pos.Item1, GameState.Voyage.X);
                Assert.AreEqual(pos.Item2, GameState.Voyage.Z);
            }
        }

        [Test]
        public void Island_OriginalShoreCannotClaimVillageCoordinates()
        {
            SaveSystem.NewGame(new NewGameParams());
            var village = IslandChart.Village;
            SaveSystem.SaveVoyage(Land(village, At(village)));
            Sql(@"UPDATE ships SET state_json=json_remove(
                json_set(state_json,'$.voyage.version',1),'$.voyage.shoreId','$.voyage.berthId')");
            AssertProtected();
        }

        [Test]
        public void Island_ForeignShoreCannotMismatchShipOrSaveHeader()
        {
            var v = IslandChart.Village;
            var r = IslandChart.Islet;
            Assert.Throws<ArgumentException>(() => Land(v, At(r)));
            Assert.Throws<ArgumentException>(() => Land(r, At(IslandChart.Town)));
            SaveSystem.NewGame(new NewGameParams());
            SaveSystem.SaveVoyage(Land(v, At(v)));
            var valid = File.ReadAllBytes(_file);
            foreach (var sql in new[] {
                "UPDATE ships SET state_json=json_set(state_json,'$.voyage.berthId','reef_islet')",
                "UPDATE ships SET state_json=json_set(state_json,'$.voyage.shoreId','santa_margarita')",
                "UPDATE ships SET state_json=json_set(state_json,'$.voyage.x',0)",
                "UPDATE ships SET state_json=json_remove(state_json,'$.voyage.berthId')",
                "UPDATE ships SET state_json=json_remove(state_json,'$.voyage')",
                "UPDATE players SET location_json=json_set(location_json,'$.portId','santa_margarita')"
            })
            {
                Sql(sql);
                AssertProtected();
                File.WriteAllBytes(_file, valid);
            }
        }

        [Test]
        public void Island_OldSeaOverlapStaysReadOnlyWithoutRelocation()
        {
            SaveSystem.NewGame(new NewGameParams { CaptainName = "旧海图" });
            var water = new FishingBoat(0, 200, 90);
            var valid = new VoyageSnapshot(68, 0, water.ExportSnapshot(), "deck", 0, .51, 0, 0);
            SaveSystem.SaveVoyage(valid);
            var bytes = File.ReadAllBytes(_file);
            foreach (var site in new[] { IslandChart.Village, IslandChart.Islet })
            foreach (var sample in new[] { (site.CenterX, site.CenterZ), (site.BerthX, site.PierNorth + 1.12) })
            foreach (int version in new[] { 3, 2, 1 })
            {
                File.WriteAllBytes(_file, bytes);
                using (var db = new SqliteDb(_file))
                {
                    db.Execute("UPDATE ships SET state_json=json_set(state_json,'$.voyage.boat.x',?,'$.voyage.boat.z',?)",
                        sample.Item1, sample.Item2);
                    db.Execute("UPDATE players SET location_json=json_set(location_json,'$.x',?,'$.y',?)",
                        sample.Item1, sample.Item2);
                    if (version <= 2)
                        db.Execute("DROP TABLE asset_postings; DROP TABLE trade_receipts; DROP TABLE market_state; PRAGMA user_version=2");
                    if (version == 1) db.Execute("DROP TABLE save_revision; PRAGMA user_version=1");
                }
                var before = File.ReadAllBytes(_file);
                var preview = SaveSystem.Preview();
                Assert.AreEqual(SaveStatus.LegacyReadOnly, preview.Status);
                Assert.AreEqual(SaveMigrationIssue.NewShoreline, preview.MigrationIssue);
                Assert.AreEqual(version, preview.Version);
                Assert.AreEqual("旧海图", preview.Captain);
                Assert.IsNull(preview.Location);
                Assert.AreEqual(site.Id, preview.ConflictingIslandId);
                Assert.AreEqual(sample.Item1, preview.ConflictingBoatX.Value, 1e-9);
                Assert.AreEqual(sample.Item2, preview.ConflictingBoatZ.Value, 1e-9);
                Assert.IsFalse(SaveSystem.Load());
                Assert.IsFalse(SaveSystem.LoadCurrent(preview));
                Assert.IsFalse(SaveSystem.UpgradeAndLoad(preview).Succeeded);
                Assert.Throws<InvalidOperationException>(SaveSystem.Save);
                Assert.Throws<InvalidOperationException>(SaveSystem.EnsureSchemaAndSeed);
                Assert.Throws<InvalidOperationException>(() => SaveSystem.NewGame(new NewGameParams
                    { ConfirmedRevision = preview.Revision, ConfirmedLegacy = preview }));
                Assert.Throws<InvalidOperationException>(() => SaveSystem.NewGame(new NewGameParams
                    { ConfirmedRevision = preview.Revision }));
                Assert.AreSame(valid, GameState.Voyage);
                CollectionAssert.AreEqual(before, File.ReadAllBytes(_file));
            }
        }

        [Test]
        public void Island_OldClearSeaBesideNewPiersRemainsNavigable()
        {
            SaveSystem.NewGame(new NewGameParams());
            Assert.IsNull(IslandChart.ExpansionConflict(IslandChart.Town.CenterX, IslandChart.Town.CenterZ, 90));
            foreach (var site in new[] { IslandChart.Village, IslandChart.Islet })
            foreach (var sample in new[] { (site.BerthX, site.PierNorth + 1.131),
                (site.CenterX + site.RadiusX + 2.341, site.CenterZ), (site.CenterX, site.CenterZ - site.RadiusZ - 1.131) })
            {
                var boat = new FishingBoat(sample.Item1, sample.Item2, 90);
                boat.Command(HelmSource.Player, VesselCommand.WeighAnchor);
                Assert.IsTrue(IslandChart.CanOccupy(boat.X, boat.Z, boat.Heading));
                Assert.IsNull(IslandChart.ExpansionConflict(boat.X, boat.Z, boat.Heading));
                var expected = new VoyageSnapshot(1675, 0, boat.ExportSnapshot(), "helm", -.7, .51, 0, 90);
                SaveSystem.SaveVoyage(expected);
                GameState.Reset();
                var preview = SaveSystem.Preview();
                Assert.AreEqual(SaveStatus.Ready, preview.Status);
                Assert.IsNull(preview.ConflictingIslandId);
                Assert.IsNull(preview.Location);
                Assert.IsTrue(SaveSystem.LoadCurrent(preview));
                Assert.AreEqual(expected.Boat.X, GameState.Voyage.Boat.X, 1e-9);
                Assert.AreEqual(expected.Boat.Z, GameState.Voyage.Boat.Z, 1e-9);
                Assert.IsNull(GameState.Voyage.ShoreId);
                Assert.IsNull(GameState.Voyage.BerthId);
                Assert.AreEqual("open_sea", GameState.CurrentPlayer.Location.Type);
            }
        }

        [Test]
        public void Island_RotatedHullClearsBridgeCornerAndCurvedCoast()
        {
            foreach (var site in new[] { IslandChart.Village, IslandChart.Islet })
            {
                double x = site.BerthX + site.PierHalfWidth + 1.5, z = site.PierNorth + 1.5;
                Assert.IsNull(IslandChart.ExpansionConflict(x, z, 135));
                Assert.IsTrue(IslandChart.CanOccupy(x, z, 135));
                Assert.AreSame(site, IslandChart.ExpansionConflict(x, z, 45));
                Assert.IsFalse(IslandChart.CanOccupy(x, z, 45));

                // 在椭圆西南象限沿法线放置同一艘船，转向前后只改变投影。
                double norm = Math.Sqrt(site.RadiusX * site.RadiusX + site.RadiusZ * site.RadiusZ);
                x = site.CenterX - site.RadiusX * site.RadiusX / norm - 1;
                z = site.CenterZ - site.RadiusZ * site.RadiusZ / norm - 1;
                Assert.IsNull(IslandChart.ExpansionConflict(x, z, 135));
                Assert.IsTrue(IslandChart.CanOccupy(x, z, 135));
                Assert.AreSame(site, IslandChart.ExpansionConflict(x, z, 45));
                Assert.IsFalse(IslandChart.CanOccupy(x, z, 45));
            }
        }

        [Test]
        public void Island_NoMarketOnReefOrThroughWrongPortCallback()
        {
            SaveSystem.NewGame(new NewGameParams());
            foreach (var site in IslandChart.All)
            {
                var boat = At(site);
                string port = site.Id;
                var host = SaveSystem.OpenTradeHost(boat, () => Land(site, boat), () => port);
                var market = new Market(host);
                var offer = market.Quote(TradeSide.Buy, "sugar", 1);
                Assert.AreEqual(site.HasMarket, offer.Status == TradeStatus.Ready);
                port = site == IslandChart.Town ? Goods.Village : Goods.Town;
                Assert.AreNotEqual(TradeStatus.Ready, market.Quote(TradeSide.Buy, "sugar", 1).Status);
                if (offer.Quote != null)
                    Assert.AreNotEqual(TradeStatus.Applied, market.Execute("wrong_port", offer.Quote).Status);
                Assert.AreEqual(PlayerState.StartingMoney, GameState.CurrentPlayer.Money);
                Assert.IsEmpty(GameState.CurrentShip.Cargo);
            }
        }
    }
}
