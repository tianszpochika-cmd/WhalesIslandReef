using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using NUnit.Framework;
using Whalebone.Systems.Crew;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;

namespace Save.Tests
{
    /// <summary>用原船物理步完成往返，仅在临时库中模拟旧版允许的名单差异。</summary>
#if !UNITY_5_3_OR_NEWER
    [NonParallelizable]
#endif
    public sealed class LegacyPayrollTests
    {
        private string _dir, _file;
        private FishingBoat boat;
        private WeatherClock clock;
        private SaveSystem.SavedPassageLog log;
        private readonly SeaSampler sea = new SeaSampler(false);
        private bool helm;
        private static IslandSite Port => IslandChart.Town;

        [SetUp]
        public void Begin()
        {
            _dir = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "wir-old-pay-" + Guid.NewGuid().ToString("N")));
            _file = Path.Combine(_dir, "save.db");
            SaveSystem.DbPath = _file;
            SaveSystem.LegacyDbPath = null;
            Assert.AreEqual(_file, Path.GetFullPath(SaveSystem.ResolveDbPath()));
            Assert.IsFalse(File.Exists(_file));
            GameState.Reset();
            SaveSystem.NewGame(new NewGameParams { CaptainName = "过渡试验" });
        }

        [TearDown]
        public void End()
        {
            GameState.Reset();
            SaveSystem.DbPath = null;
            SaveSystem.LegacyDbPath = null;
            string backups = Path.Combine(_dir, "Backups");
            if (Directory.Exists(backups))
            {
                foreach (var f in Directory.GetFiles(backups)) File.Delete(f);
                Directory.Delete(backups);
            }
            if (Directory.Exists(_dir))
            {
                foreach (var f in Directory.GetFiles(_dir)) File.Delete(f);
                Directory.Delete(_dir);
            }
        }

        private VoyageSnapshot Capture() => new VoyageSnapshot(clock.Seed, clock.Tick, boat.ExportSnapshot(),
            helm ? "helm" : "shore", helm ? -1.1 : Port.LandingX, helm ? .51 : Port.LandingY,
            helm ? 0 : Port.LandingZ, helm ? 90 : 0);

        private void Reopen()
        {
            GameState.Reset();
            Assert.IsTrue(SaveSystem.Load());
            var pose = GameState.Voyage;
            clock = new WeatherClock(68, pose?.Tick ?? 0, GameState.CurrentShip.Climate);
            boat = pose == null ? new FishingBoat(Port.BerthX, Port.BerthZ, 90) : FishingBoat.Restore(pose.Boat);
            helm = pose?.Mode == "helm";
            if (!helm) boat.AssignHelm(HelmSource.None);
            log = SaveSystem.OpenPassageLog(boat, Capture);
        }

        private void Row(double drive)
        {
            if (boat.Row(HelmSource.Player, drive, 0) != VesselCommandResult.Applied ||
                boat.Step(clock.Next, sea, IslandChart.CanOccupy) != VesselStepResult.Advanced || clock.Tick > 30000)
                throw new InvalidOperationException("试验航行失败");
            clock.Advance();
        }

        private void Sail()
        {
            helm = true;
            boat.AssignHelm(HelmSource.Player);
            boat.Command(HelmSource.Player, VesselCommand.WeighAnchor);
            while (!log.OutsideHarbor(Port.Id)) Row(1);
            Assert.AreEqual(PassageStatus.Departed, log.Observe());
            while (boat.X > .16 || boat.Speed > .7)
            {
                double target = Math.Min(.85, Math.Sqrt(Math.Max(.001, boat.X * .1)));
                Row(Math.Max(-1, Math.Min(1, (-target - boat.VelocityEast) * 8)));
            }
            Assert.AreEqual(VesselCommandResult.Applied, boat.Command(HelmSource.Player, VesselCommand.DropAnchor));
            boat.AssignHelm(HelmSource.None);
            helm = false;
            SaveSystem.SaveVoyage(Capture());
        }

        // v1 返抵后允许名单与起航时不同。构造能通过旧版摘要校验的开航凭证，保留所有船位和真实订单。
        private void SetOriginalRoster(int version, params string[] crew)
        {
            using var db = new SqliteDb(_file);
            var ship = SaveJson.ParseDict((string)db.Query("SELECT state_json FROM ships")[0]["state_json"]);
            var data = (Dictionary<string, object>)ship["passages"];
            var marks = (List<object>)data["marks"];
            data["version"] = (long)version;
            foreach (var item in marks)
                ((Dictionary<string, object>)item)["crew"] = crew;
            data.Remove("check");
            using var digest = SHA256.Create();
            data.Add("check", Convert.ToBase64String(digest.ComputeHash(Encoding.UTF8.GetBytes(SaveJson.Stringify(data)))));
            db.Execute("UPDATE ships SET state_json=?", SaveJson.Stringify(ship));
        }

        private long ReadNumber(string expression)
        {
            using var db = new SqliteDb(_file, readOnly: true);
            return (long)db.Query("SELECT " + expression + " AS n FROM ships")[0]["n"];
        }

        [Test]
        public void LegacyPayroll_LateMemberStartsPayOnNextVoyageOnly()
        {
            string original = GameState.CrewAgents.Single().Id;
            var late = CrewMember.Create("late", "新水手");
            GameState.CurrentShip.CrewIds.Add(late.Id);
            GameState.PublishCrew(new[] { late });
            SaveSystem.Save();
            Reopen();
            Assert.AreEqual(PassageStatus.Registered, log.Observe());
            Sail();
            SetOriginalRoster(1, original);
            Reopen();
            SaveSystem.SaveVoyage(Capture());
            Assert.AreEqual(PassageStatus.Returned, log.Observe());
            Assert.AreEqual(3, ReadNumber("json_extract(state_json, '$.passages.version')"));
            Reopen();
            var old = log.Read();
            var preview = log.PreviewPayroll(old, PayChoice.Wages);
            Assert.AreEqual(PassageStatus.Ready, preview.Status);
            Assert.AreEqual(original, preview.Members.Single().CrewId);
            Assert.AreEqual(PassageStatus.Confirmed, log.Confirm("first", old, PayChoice.Wages));
            Assert.AreEqual(PassageStatus.Replay, log.Confirm("first", old, PayChoice.Wages));
            Reopen();
            Assert.AreEqual(499, GameState.CurrentPlayer.Money);
            Assert.AreEqual(0, log.Read().PaidTo("late"));
            Assert.IsEmpty(GameState.CrewAgents.Single(c => c.Id == "late").Memory.ExportSnapshot().Events);
            Sail();
            Assert.AreEqual(PassageStatus.Returned, log.Observe());
            var next = log.Read();
            Assert.AreEqual(2, log.PreviewPayroll(next, PayChoice.Wages).Members.Count);
            Assert.AreEqual(PassageStatus.Confirmed, log.Confirm("second", next, PayChoice.Wages));
            Reopen();
            Assert.AreEqual(2, log.Read().PaidTo(original));
            Assert.AreEqual(1, log.Read().PaidTo("late"));
            Assert.AreEqual(497, GameState.CurrentPlayer.Money);
        }

        [Test]
        public void LegacyPayroll_MissingHandBlocksWriteOffButKeepsVoyageUsable()
        {
            Reopen();
            log.Observe();
            Sail();
            SetOriginalRoster(1, "not_aboard");
            Reopen();
            SaveSystem.SaveVoyage(Capture());
            Assert.AreEqual(PassageStatus.Returned, log.Observe());
            var report = log.Read();
            var before = File.ReadAllBytes(_file);
            foreach (PayChoice choice in Enum.GetValues(typeof(PayChoice)))
            {
                var quote = log.PreviewPayroll(report, choice);
                Assert.AreEqual(PassageStatus.MissingCrew, quote.Status);
                Assert.AreEqual(1, quote.MissingCrewCount);
                Assert.AreEqual(1, quote.WagesDue);
                Assert.AreEqual(PassageStatus.MissingCrew, log.Confirm("cannot", report, choice));
            }
            CollectionAssert.AreEqual(before, File.ReadAllBytes(_file));
            // 再度出港，旧工期和名单保留。不能重开一个空账避债。
            helm = true;
            boat.AssignHelm(HelmSource.Player);
            boat.Command(HelmSource.Player, VesselCommand.WeighAnchor);
            Row(1);
            SaveSystem.SaveVoyage(Capture());
            Reopen();
            var active = log.Read();
            Assert.AreEqual(PassagePhase.AtSea, active.Phase);
            Assert.AreEqual(report.Current.PassageId, active.Current.PassageId);
            Assert.AreEqual(report.Current.DepartureTick, active.Current.DepartureTick);
            Assert.AreEqual(0, active.Closed.Count);
            Assert.AreEqual(500, GameState.CurrentPlayer.Money);
        }

        [Test]
        public void LegacyPayroll_EmptyDepartureClosesAtZeroAndUnlocksHiring()
        {
            using (var db = new SqliteDb(_file))
                db.Execute("DELETE FROM crew_agents; UPDATE ships SET crew_json='[]';");
            Reopen();
            log.Observe();
            Sail();
            SetOriginalRoster(1);
            Reopen();
            Assert.AreEqual(PassageStatus.Returned, log.Observe());
            var report = log.Read();
            var quote = log.PreviewPayroll(report, PayChoice.Wages);
            Assert.AreEqual(PassageStatus.Ready, quote.Status);
            Assert.AreEqual(0, quote.Total);
            Assert.AreEqual(0, quote.Members.Count);
            foreach (var choice in new[] { PayChoice.Share, PayChoice.Reward, PayChoice.Refuse })
                Assert.AreEqual(PassageStatus.NoCrew, log.Confirm("zero", report, choice));
            Assert.AreEqual(PassageStatus.Confirmed, log.Confirm("zero", report, PayChoice.Wages));
            Reopen();
            Assert.AreEqual(PassageStatus.Replay, log.Confirm("zero", report, PayChoice.Wages));
            Assert.AreEqual(0, log.FindPayment("zero").Members.Count);
            Assert.AreEqual(500, GameState.CurrentPlayer.Money);
            Assert.AreEqual(HiringStatus.Ready, SaveSystem.OpenHiringDesk(boat, Capture).Check(0, log.Read()));
        }

        [Test]
        public void LegacyPayroll_NativeV2RosterStillRejectsSubstitution()
        {
            Reopen();
            log.Observe();
            Sail();
            SetOriginalRoster(2, "not_aboard");
            var bytes = File.ReadAllBytes(_file);
            Assert.AreEqual(SaveStatus.Corrupt, SaveSystem.Preview().Status);
            Assert.IsFalse(SaveSystem.Load());
            Assert.Catch<Exception>(() => SaveSystem.SaveVoyage(Capture()));
            CollectionAssert.AreEqual(bytes, File.ReadAllBytes(_file));
        }
    }
}
