using System;
using System.IO;
using NUnit.Framework;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;

namespace Save.Tests
{
    /// <summary>以独立数据库验证时钟、角色、船体和船员作为同一快照提交。</summary>
    public sealed class VoyageSaveTests
    {
        private string _file;

        [SetUp]
        public void SetUp()
        {
            string temp = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            _file = Path.Combine(temp, "wb_voyage_" + Guid.NewGuid().ToString("N") + ".db");
            SaveSystem.LegacyDbPath = null;
            SaveSystem.DbPath = _file;
            Assert.AreEqual(_file, Path.GetFullPath(SaveSystem.ResolveDbPath()));
            Assert.AreEqual(temp, Path.GetDirectoryName(_file));
            Assert.IsFalse(File.Exists(_file));
            GameState.Reset();
            SaveSystem.NewGame(new NewGameParams { CaptainName = "归帆" });
        }

        [TearDown]
        public void TearDown()
        {
            GameState.Reset();
            SaveSystem.DbPath = null;
            SaveSystem.LegacyDbPath = null;
            foreach (var suffix in new[] { "", "-wal", "-shm", "-journal" }) File.Delete(_file + suffix);
        }

        private static FishingBoat StartSailing()
        {
            var boat = new FishingBoat(23.8123456789, -56.123456789, 93.125);
            boat.Command(HelmSource.Player, VesselCommand.WeighAnchor);
            boat.Command(HelmSource.Player, VesselCommand.Sail, .75);
            boat.Command(HelmSource.Player, VesselCommand.Rudder, -.2);
            return boat;
        }

        [TestCase("shore")]
        [TestCase("deck")]
        [TestCase("helm")]
        public void Voyage_RoundTripKeepsModeClockAndPose(string mode)
        {
            var clock = new WeatherClock(-1675, 9007199254740993L); // 高于 double 能精确保存的连续整数范围
            // 岸上往返使用同港已抛锚船体。分离的历史记录另在 IslandChartTests 只读复验。
            var boat = mode == "shore" ? FishingBoat.AtBerth(IslandChart.Town, "small_fishing") : StartSailing();
            if (mode == "deck") boat.Command(HelmSource.Player, VesselCommand.DropAnchor);
            boat.Step(clock.Current, new SeaSampler());
            var expected = new VoyageSnapshot(clock.Seed, clock.Tick, boat.ExportSnapshot(), mode,
                mode == "shore" ? 9.1 : .15, .5100123456789, -1.05, -5.5);
            GameState.CurrentShip.State["tilt"] = 2.5f;
            GameState.CrewAgents[0].Memory.RecordEvent("promise", "回港分鱼", .95f);
            SaveSystem.SaveVoyage(expected);
            Assert.AreSame(expected, GameState.Voyage);
            SaveSystem.Save();
            GameState.Reset();
            Assert.IsNull(GameState.Voyage);
            Assert.IsTrue(SaveSystem.Load());
            var actual = GameState.Voyage;
            Assert.AreEqual(expected.Seed, actual.Seed);
            Assert.AreEqual(expected.Tick, actual.Tick);
            Assert.AreEqual(mode, actual.Mode);
            if (mode == "shore") Assert.AreEqual(IslandChart.Town.Id, actual.BerthId);
            Assert.AreEqual(expected.X, actual.X, 1e-12);
            Assert.AreEqual(expected.Y, actual.Y, 1e-12);
            Assert.AreEqual(expected.Z, actual.Z, 1e-12);
            Assert.AreEqual(354.5, actual.Yaw);
            Assert.AreEqual(2.5f, GameState.CurrentShip.State["tilt"]);
            Assert.IsFalse(GameState.CurrentShip.State.ContainsKey("voyage"));
            Assert.AreEqual(1, GameState.CrewAgents[0].Memory.ExportSnapshot().Events.Count);
            var location = GameState.CurrentPlayer.Location;
            Assert.AreEqual(mode == "shore" ? "port" : "open_sea", location.Type);
            Assert.AreEqual(mode == "shore" ? PlayerState.StartingPortId : null, SaveSystem.Preview().Location);
            if (mode != "shore")
            {
                Assert.AreEqual((float)boat.X, location.X);
                Assert.AreEqual((float)boat.Z, location.Y);
            }
            var resumed = FishingBoat.Restore(actual.Boat);
            Assert.AreEqual(mode != "helm", resumed.IsAnchored);
            Assert.AreEqual(boat.Sail, resumed.Sail);
            Assert.AreEqual(boat.Rudder, resumed.Rudder);
            Assert.AreEqual(boat.LastTick, resumed.LastTick);
            clock.Advance();
            var sea = new SeaSampler();
            Assert.AreEqual(boat.Step(clock.Current, sea), resumed.Step(clock.Current, sea));
            Assert.AreEqual(boat.X, resumed.X, 1e-10);
            Assert.AreEqual(boat.Z, resumed.Z, 1e-10);
            Assert.AreEqual(boat.Height, resumed.Height, 1e-10);
            Assert.AreEqual(boat.Heading, resumed.Heading, 1e-10);
        }

        [Test]
        public void Voyage_MissingKeyAndNewGameClearPose()
        {
            Assert.IsTrue(SaveSystem.Load());
            Assert.IsNull(GameState.Voyage);
            var idle = new FishingBoat(0, 3.45, 90);
            SaveSystem.SaveVoyage(new VoyageSnapshot(1675, 0, idle.ExportSnapshot(), "shore", 1, .5, 0, 0));
            Assert.IsTrue(SaveSystem.Load());
            Assert.AreEqual(-1, GameState.Voyage.Boat.LastTick);
            SaveSystem.NewGame(new NewGameParams { ConfirmedRevision = SaveSystem.Preview().Revision });
            Assert.IsNull(GameState.Voyage);
            Assert.IsTrue(SaveSystem.Load());
            Assert.IsNull(GameState.Voyage);
        }

        [Test]
        public void Voyage_FailedCommitDoesNotPublishCandidate()
        {
            var idle = new FishingBoat(0, 3.45, 90);
            var old = new VoyageSnapshot(1675, 0, idle.ExportSnapshot(), "shore", 1, .5, 0, 0);
            SaveSystem.SaveVoyage(old);
            var before = SaveSystem.Preview();
            using (var db = new SqliteDb(_file))
                db.Execute("CREATE TRIGGER fault BEFORE INSERT ON crew_agents BEGIN SELECT RAISE(ABORT, 'fault'); END;");
            var candidate = new VoyageSnapshot(1675, 0, StartSailing().ExportSnapshot(), "helm", 0, .5, -1, 90);
            Assert.Throws<InvalidOperationException>(() => SaveSystem.SaveVoyage(candidate));
            Assert.AreSame(old, GameState.Voyage);
            Assert.AreEqual("port", GameState.CurrentPlayer.Location.Type);
            Assert.AreEqual(before.Revision, SaveSystem.Preview().Revision);
            GameState.Reset();
            Assert.IsTrue(SaveSystem.Load());
            Assert.AreEqual("shore", GameState.Voyage.Mode);
        }

        [TestCase("version", "999")]
        [TestCase("tick", "1.5")]
        [TestCase("tick", "17")]
        [TestCase("mode", "'bad'")]
        [TestCase("boat", "null")]
        public void Voyage_InvalidPayloadPreservesCommittedState(string key, string value)
        {
            var old = new VoyageSnapshot(1675, 0, StartSailing().ExportSnapshot(), "helm", 0, .5, -1, 90);
            SaveSystem.SaveVoyage(old);
            using (var db = new SqliteDb(_file))
                db.Execute("UPDATE ships SET state_json=json_set(state_json,'$.voyage." + key + "'," + value + ")");
            var bytes = File.ReadAllBytes(_file);
            Assert.AreEqual(SaveStatus.Corrupt, SaveSystem.Preview().Status);
            Assert.IsFalse(SaveSystem.Load());
            Assert.Catch<Exception>(SaveSystem.Save);
            Assert.AreSame(old, GameState.Voyage);
            CollectionAssert.AreEqual(bytes, File.ReadAllBytes(_file));
        }

        [Test]
        public void Voyage_RejectsInconsistentOrNonFinitePose()
        {
            var vessel = StartSailing().ExportSnapshot();
            Assert.Throws<ArgumentNullException>(() => SaveSystem.SaveVoyage(null));
            Assert.Throws<ArgumentOutOfRangeException>(() => new VoyageSnapshot(1, 1, vessel, "helm", 0, 0, 0, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => new VoyageSnapshot(1, 0, vessel, "deck", 0, double.NaN, 0, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => new VoyageSnapshot(1, 0, vessel, "shore", 0, 0, 0, double.PositiveInfinity));
            Assert.Throws<ArgumentException>(() => new VoyageSnapshot(1, 0, vessel, "sea", 0, 0, 0, 0));
        }
    }
}
