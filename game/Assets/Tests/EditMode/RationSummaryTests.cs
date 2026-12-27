using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;
using Whalebone.Systems.Survival;

namespace Save.Tests
{
    /// <summary>仅用独立临时 SQLite 存档。发餐与采集经过既有世界宿主，摘要只读已提交的事实。</summary>
#if !UNITY_5_3_OR_NEWER
    [NonParallelizable]
#endif
    public sealed class RationSummaryTests
    {
        private const int Day = SupplyRules.FoodInterval;
        private string directory, file;
        private FishingBoat boat;
        private WeatherClock clock;
        private readonly SeaSampler water = new SeaSampler(false);
        private SaveSystem.SavedSupplyHost host;
        private bool deck, switchWorld;

        [SetUp]
        public void Begin()
        {
            directory = Path.Combine(Path.GetTempPath(), "wir-diet-" + Guid.NewGuid().ToString("N"));
            file = Path.Combine(directory, "save.db");
            SaveSystem.DbPath = file;
            SaveSystem.LegacyDbPath = null;
            Assert.AreEqual(file, SaveSystem.ResolveDbPath());
            Assert.IsFalse(File.Exists(file));
            GameState.Reset();
            SaveSystem.NewGame(new NewGameParams { CaptainName = "配给核对" });
            deck = switchWorld = false;
            Bind();
        }

        [TearDown]
        public void End()
        {
            GameState.Reset();
            SaveSystem.DbPath = SaveSystem.LegacyDbPath = null;
            var backups = Path.Combine(directory, "Backups");
            if (Directory.Exists(backups))
            {
                foreach (var item in Directory.GetFiles(backups)) File.Delete(item);
                Directory.Delete(backups);
            }
            if (Directory.Exists(directory))
            {
                foreach (var item in Directory.GetFiles(directory)) File.Delete(item);
                Directory.Delete(directory);
            }
        }

        private void Bind()
        {
            var saved = GameState.Voyage;
            var site = IslandChart.Islet;
            boat = saved == null ? new FishingBoat(site.BerthX, site.BerthZ, 90) : FishingBoat.Restore(saved.Boat);
            clock = new WeatherClock(saved?.Seed ?? 68, saved?.Tick ?? 0, GameState.CurrentShip.Climate);
            host = SaveSystem.OpenSupplyHost(boat, Frame, () =>
            {
                if (switchWorld) GameState.Reset();
                return true;
            });
        }

        private VoyageSnapshot Frame() => new VoyageSnapshot(clock.Seed, clock.Tick, boat.ExportSnapshot(),
            deck ? "deck" : "shore", deck ? 0 : SupplyRules.SpringX, deck ? .51 : SupplyRules.SpringY,
            deck ? 0 : SupplyRules.SpringZ, 0);

        private void Reload()
        {
            GameState.Reset();
            Assert.IsTrue(SaveSystem.Load());
            Bind();
        }

        private void MoveTo(int tick)
        {
            if (boat.LastTick < 0) clock.Advance(checked(tick - 1));
            while (clock.Tick < tick)
            {
                clock.Advance();
                if (boat.Step(clock.Current, water) != VesselStepResult.Anchored) Assert.Fail("船只时钟不同步");
            }
        }

        private void Edit(string sql)
        {
            using var db = new SqliteDb(file);
            db.Execute(sql);
        }

        private RationSummary ReadUnchanged()
        {
            var bytes = File.ReadAllBytes(file);
            var revision = GameState.Revision;
            var ship = GameState.CurrentShip;
            var stores = ship.Supplies.ToArray();
            var before = boat.ExportSnapshot().ToFields();
            long tick = clock.Tick;
            var summary = SaveSystem.ReadRations(host);
            Assert.AreEqual(revision, GameState.Revision);
            Assert.AreEqual(tick, clock.Tick);
            Assert.AreSame(ship, GameState.CurrentShip);
            CollectionAssert.AreEquivalent(stores, ship.Supplies.ToArray());
            CollectionAssert.AreEquivalent(before, boat.ExportSnapshot().ToFields());
            CollectionAssert.AreEqual(bytes, File.ReadAllBytes(file));
            return summary;
        }

        [Test]
        public void Summary_HistoryPendingCommitAndReloadAreDistinct()
        {
            var fresh = ReadUnchanged();
            Assert.AreEqual(RationHistoryStatus.NoHistory, fresh.Status);
            Assert.IsEmpty(fresh.Rounds);
            Assert.IsFalse(Directory.Exists(Path.Combine(directory, "Backups")));
            Assert.AreEqual(SupplyStatus.Applied, host.Execute("picked", SupplyAction.Fruit).Status);
            var waiting = ReadUnchanged();
            Assert.AreEqual(RationHistoryStatus.AwaitingMeal, waiting.Status);
            Assert.AreEqual(0, waiting.FreshServed);
            Assert.IsFalse(waiting.Pending);
            MoveTo(Day);
            var pending = ReadUnchanged();
            Assert.IsTrue(pending.Pending);
            Assert.AreEqual(0, pending.TotalRounds);
            Assert.AreEqual(2, host.Read().Fruit);
            Assert.AreEqual(SupplyStatus.Applied, host.Advance().Status);
            var first = ReadUnchanged();
            Assert.AreEqual(RationHistoryStatus.Ready, first.Status);
            Assert.IsFalse(first.Pending);
            Assert.AreEqual(1, first.TotalRounds);
            Assert.AreEqual(2, first.PortionsDue);
            Assert.AreEqual(2, first.FreshServed);
            Assert.AreEqual(1, first.FullFreshRounds);
            Assert.AreEqual(0, first.Spoiled);
            Assert.AreEqual(Day, first.Rounds[0].Tick);
            Assert.Throws<NotSupportedException>(() => ((IList<RationRound>)first.Rounds).Clear());
            var original = host;
            Reload();
            Assert.IsNull(SaveSystem.ReadRations(original));
            var reopened = ReadUnchanged();
            Assert.AreEqual(first.FreshServed, reopened.FreshServed);
            Assert.AreEqual(first.TotalRounds, reopened.TotalRounds);
            Assert.AreEqual(0, host.Read().Fruit);
        }

        [Test]
        public void Summary_TruncatesOnlyToLastThreeCompletedMeals()
        {
            Assert.AreEqual(SupplyStatus.Applied, host.Execute("first", SupplyAction.Fruit).Status);
            MoveTo(3 * Day - 5);
            Assert.AreEqual(SupplyStatus.Applied, host.Execute("third", SupplyAction.Fruit).Status);
            MoveTo(5 * Day);
            Assert.AreEqual(SupplyStatus.Applied, host.Advance().Status);
            Reload();
            var last = ReadUnchanged();
            Assert.AreEqual(5, last.TotalRounds);
            CollectionAssert.AreEqual(new long[] { 3 * Day, 4 * Day, 5 * Day }, last.Rounds.Select(x => x.Tick));
            Assert.AreEqual(6, last.PortionsDue);
            Assert.AreEqual(2, last.FreshServed);
            Assert.AreEqual(1, last.FullFreshRounds);
            Assert.AreEqual(0, last.LateFresh);
            MoveTo(6 * Day);
            var due = ReadUnchanged();
            Assert.IsTrue(due.Pending);
            Assert.AreEqual(5, due.TotalRounds);
            Assert.AreEqual(2, due.FreshServed);
        }

        [Test]
        public void Summary_PriorDebtRepaymentIsNotPartOfTheNextMeal()
        {
            MoveTo(11 * Day);
            Assert.AreEqual(SupplyStatus.Applied, host.Advance().Status);
            var missing = ReadUnchanged();
            Assert.AreEqual(2, missing.Rounds.Last().FoodDebt);
            MoveTo(11 * Day + 1);
            Assert.AreEqual(SupplyStatus.Applied, host.Execute("late", SupplyAction.Fruit).Status);
            Assert.AreEqual(0, host.Read().FoodDebt);
            Assert.AreEqual(2, ReadUnchanged().Rounds.Last().FoodDebt);
            MoveTo(12 * Day);
            Assert.AreEqual(SupplyStatus.Applied, host.Advance().Status);
            var next = ReadUnchanged();
            Assert.AreEqual(12, next.TotalRounds);
            Assert.AreEqual(0, next.FreshServed);
            Assert.AreEqual(2, next.LateFresh);
            Assert.AreEqual(2, next.Rounds.Last().LateFresh);
            Assert.AreEqual(2, next.Rounds.Last().FoodDebt);
        }

        [Test]
        public void Summary_RawFishCanSpoilWithoutAnyFreshPortion()
        {
            deck = true;
            Assert.AreEqual(SupplyStatus.Applied, host.Execute("fish", SupplyAction.Fish).Status);
            MoveTo(Day);
            Assert.AreEqual(SupplyStatus.Applied, host.Advance().Status);
            var summary = ReadUnchanged();
            Assert.AreEqual(1, summary.Spoiled);
            Assert.AreEqual(0, summary.FreshServed);
            Assert.AreEqual(0, summary.FullFreshRounds);
        }

        [Test]
        public void Summary_LegacyReadDoesNotMigrateOrStartAHistory()
        {
            Edit("DROP TABLE asset_postings; DROP TABLE trade_receipts; DROP TABLE market_state; PRAGMA user_version=2");
            Reload();
            Assert.AreEqual(RationHistoryStatus.NoHistory, ReadUnchanged().Status);
            Assert.AreEqual(2, SaveSystem.Preview().Version);
            Assert.IsFalse(Directory.Exists(Path.Combine(directory, "Backups")));
        }

        [TestCase("UPDATE save_revision SET revision=revision || '_other'")]
        [TestCase("UPDATE ships SET state_json=json_set(state_json,'$.survival.history[0][3]',9)")]
        [TestCase("UPDATE ships SET supplies_json=json_set(supplies_json,'$.fruit',6)")]
        public void Summary_RefusesExternalRevisionAndAlteredReceipts(string mutation)
        {
            Assert.AreEqual(SupplyStatus.Applied, host.Execute("picked", SupplyAction.Fruit).Status);
            Edit(mutation);
            Assert.IsNull(ReadUnchanged());
        }

        [Test]
        public void Summary_RejectsForeignThreadNullHostAndSwitchDuringCapture()
        {
            Assert.IsNull(SaveSystem.ReadRations(null));
            Assert.IsNull(Task.Run(() => SaveSystem.ReadRations(host)).GetAwaiter().GetResult());
            switchWorld = true;
            Assert.IsNull(SaveSystem.ReadRations(host));
            Assert.IsNull(SaveSystem.ReadRations(host));
        }
    }
}
