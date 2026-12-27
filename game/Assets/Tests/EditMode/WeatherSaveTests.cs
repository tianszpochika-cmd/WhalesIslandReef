using System;
using System.IO;
using NUnit.Framework;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;

namespace Save.Tests
{
    /// <summary>仅对独立建档的试验库测试气象版本与读回，空的 v3 旧世界不能从种子猜版本。</summary>
    public sealed class WeatherSaveTests
    {
        private string _file;

        [SetUp]
        public void Start()
        {
            _file = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "wir-climate-" + Guid.NewGuid().ToString("N") + ".db"));
            SaveSystem.DbPath = _file;
            SaveSystem.LegacyDbPath = null;
            Assert.AreEqual(_file, Path.GetFullPath(SaveSystem.ResolveDbPath()));
            Assert.IsFalse(File.Exists(_file));
            GameState.Reset();
            SaveSystem.NewGame(new NewGameParams { CaptainName = "雾港" });
        }

        [TearDown]
        public void End()
        {
            GameState.Reset();
            SaveSystem.DbPath = SaveSystem.LegacyDbPath = null;
            foreach (var suffix in new[] { "", "-wal", "-shm", "-journal" }) File.Delete(_file + suffix);
        }

        private void Edit(string sql)
        {
            using var db = new SqliteDb(_file);
            db.Execute(sql);
        }

        [Test]
        public void WeatherSave_DiagonalRowingCannotBypassLowStores()
        {
            var boat = new FishingBoat(0, 3.45, 90);
            boat.AssignHelm(HelmSource.Player);
            boat.Command(HelmSource.Player, VesselCommand.WeighAnchor);
            var reference = FishingBoat.Restore(boat.ExportSnapshot());
            var fresh = FishingBoat.Restore(boat.ExportSnapshot());
            Assert.AreEqual(VesselCommandResult.InvalidArgument, boat.Row(HelmSource.Player, 1, 1, double.NaN));
            Assert.AreEqual(VesselCommandResult.InvalidArgument, boat.Row(HelmSource.Player, 1, 1, 1.001));
            var clock = new WeatherClock(68);
            var sea = new SeaSampler(waves:false);
            for (int i = 0; i < 15; ++i)
            {
                clock.Advance();
                Assert.AreEqual(VesselCommandResult.Applied, boat.Row(HelmSource.Player, 1, 1, .55));
                Assert.AreEqual(VesselCommandResult.Applied, reference.Row(HelmSource.Player, .275, .275));
                Assert.AreEqual(VesselCommandResult.Applied, fresh.Row(HelmSource.Player, 1, 1));
                boat.Step(clock.Current, sea);
                reference.Step(clock.Current, sea);
                fresh.Step(clock.Current, sea);
            }
            Assert.AreEqual(reference.Speed, boat.Speed, 1e-8);
            Assert.AreEqual(reference.YawRate, boat.YawRate, 1e-8);
            Assert.Less(boat.Speed, fresh.Speed);
            Assert.Less(Math.Abs(boat.YawRate), Math.Abs(fresh.YawRate));
        }

        [Test]
        public void WeatherSave_KeepCoastalClockAndMarineState()
        {
            Assert.AreEqual(WeatherModel.Coastal, GameState.CurrentShip.Climate);
            var clock = new WeatherClock(68, 23999, GameState.CurrentShip.Climate);
            var boat = new FishingBoat(0, 3.45, 90);
            var sample = clock.Next;
            boat.Step(sample, new SeaSampler());
            SaveSystem.SaveVoyage(new VoyageSnapshot(clock.Seed, sample.Tick, boat.ExportSnapshot(),
                "shore", -.86, .28, -4.5, 0));
            GameState.Reset();
            Assert.IsTrue(SaveSystem.Load());
            var resumed = new WeatherClock(GameState.Voyage.Seed, GameState.Voyage.Tick, GameState.CurrentShip.Climate);
            Assert.AreEqual(WeatherKind.Fog, resumed.Current.Kind);
            Assert.AreEqual(sample.Visibility, resumed.Current.Visibility);
            Assert.AreEqual(sample.Tide, resumed.Current.Tide);
            Assert.AreEqual(sample.TideRate, resumed.Current.TideRate);
        }

        [Test]
        public void WeatherSave_OldWorldWithoutVoyageKeepsLegacy()
        {
            GameState.Reset();
            Edit("UPDATE ships SET state_json=json_remove(state_json, '$.weather_model')");
            Assert.IsTrue(SaveSystem.LoadCurrent(SaveSystem.Preview()));
            Assert.AreEqual(WeatherModel.Legacy, GameState.CurrentShip.Climate);
            SaveSystem.Save();
            GameState.Reset();
            Assert.IsTrue(SaveSystem.Load());
            Assert.AreEqual(WeatherModel.Legacy, GameState.CurrentShip.Climate);
            Assert.AreEqual(WeatherKind.Clear, new WeatherClock(68, 24000, GameState.CurrentShip.Climate).Current.Kind);
        }

        [Test]
        public void WeatherSave_RejectUnsupportedOnReadAndChangeOnWrite()
        {
            var ship = GameState.CurrentShip;
            ship.Climate = WeatherModel.Legacy;
            Assert.Throws<InvalidOperationException>(() => SaveSystem.Save());
            GameState.Reset();
            Assert.IsTrue(SaveSystem.Load());
            Assert.AreEqual(WeatherModel.Coastal, GameState.CurrentShip.Climate);
            foreach (string value in new[] { "2", "1.0000000001", "'1'", "0", "NULL" })
            {
                Edit("UPDATE ships SET state_json=json_set(state_json, '$.weather_model', " + value + ")");
                Assert.AreEqual(SaveStatus.Corrupt, SaveSystem.Preview().Status);
                Assert.IsFalse(SaveSystem.Load());
            }
        }
    }
}
