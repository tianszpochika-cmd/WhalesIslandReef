using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Whalebone.Systems.Crew;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;
using Whalebone.Systems.Survival;

namespace Save.Tests
{
    /// <summary>只使用独占临时库。由原船和天气逐步离开泊区、返抵，再检查工资与成员反应。</summary>
#if !UNITY_5_3_OR_NEWER
    [NonParallelizable]
#endif
    public sealed class PayrollTests
    {
        private string _dir, _file;
        private SaveSystem.SavedPassageLog log;
        private SaveSystem.SavedSupplyHost stores;
        private Market market;
        private FishingBoat boat;
        private WeatherClock clock;
        private bool helm;
        private readonly SeaSampler sea = new SeaSampler(false);
        private static IslandSite Town => IslandChart.Town;

        [SetUp]
        public void Begin()
        {
            _dir = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "wir-pay-" + Guid.NewGuid().ToString("N")));
            _file = Path.Combine(_dir, "save.db");
            SaveSystem.DbPath = _file;
            SaveSystem.LegacyDbPath = null;
            Assert.AreEqual(_file, Path.GetFullPath(SaveSystem.ResolveDbPath()));
            Assert.IsFalse(File.Exists(_file));
            GameState.Reset();
            SaveSystem.NewGame(new NewGameParams { CaptainName = "薪酬试验" });
            Bind();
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
            helm ? "helm" : "shore", helm ? -1.1 : Town.LandingX, helm ? .51 : Town.LandingY,
            helm ? 0 : Town.LandingZ, helm ? 90 : 0);

        private void Bind()
        {
            var saved = GameState.Voyage;
            helm = saved?.Mode == "helm";
            clock = new WeatherClock(68, saved?.Tick ?? 0, GameState.CurrentShip.Climate);
            boat = saved == null ? new FishingBoat(Town.BerthX, Town.BerthZ, 90) : FishingBoat.Restore(saved.Boat);
            if (saved == null)
            {
                boat.AssignHelm(HelmSource.None);
                Assert.IsTrue(boat.SetCargoMass(SaveSystem.GetCargoMassKg(GameState.CurrentShip)));
            }
            stores = SaveSystem.OpenSupplyHost(boat, Capture, () => false);
            market = new Market(SaveSystem.OpenTradeHost(boat, Capture, () =>
                !helm && IslandChart.MooredAt(boat) == Town ? Town.Id : null));
            log = SaveSystem.OpenPassageLog(boat, Capture);
        }

        private void Reopen()
        {
            GameState.Reset();
            Assert.IsTrue(SaveSystem.Load());
            Bind();
        }

        private void Sql(string sql)
        {
            using var db = new SqliteDb(_file);
            db.Execute(sql);
        }

        private long Number(string sql)
        {
            using var db = new SqliteDb(_file, readOnly: true);
            return (long)db.Query(sql).Single().Values.Single();
        }

        private void Step(double drive)
        {
            if (boat.Row(HelmSource.Player, drive, 0) != VesselCommandResult.Applied ||
                boat.Step(clock.Next, sea, IslandChart.CanOccupy) != VesselStepResult.Advanced)
                throw new InvalidOperationException("试航越界");
            clock.Advance();
        }

        private void Depart(bool second = false)
        {
            helm = true;
            boat.AssignHelm(HelmSource.Player);
            boat.Command(HelmSource.Player, VesselCommand.WeighAnchor);
            if (second) Assert.AreEqual(PassageStatus.Departed, log.Observe());
            long limit = clock.Tick + 5000;
            while (!log.OutsideHarbor(Town.Id) && clock.Tick < limit) Step(1);
            Assert.IsTrue(log.OutsideHarbor(Town.Id));
            Assert.AreEqual(second ? PassageStatus.Unchanged : PassageStatus.Departed, log.Observe());
            Assert.AreEqual(PassagePhase.AtSea, log.Read().Phase);
        }

        private PassageReport Return()
        {
            long limit = clock.Tick + 5000;
            while ((boat.X - Town.BerthX > .16 || boat.Speed > .7) && clock.Tick < limit)
            {
                double target = Math.Min(.85, Math.Sqrt(Math.Max(.001, (boat.X - Town.BerthX) * .1)));
                Step(Math.Max(-1, Math.Min(1, (-target - boat.VelocityEast) * 8)));
            }
            Assert.AreEqual(VesselCommandResult.Applied, boat.Command(HelmSource.Player, VesselCommand.DropAnchor));
            Assert.AreSame(Town, IslandChart.MooredAt(boat));
            Assert.AreEqual(PassageStatus.Returned, log.Observe());
            Assert.AreEqual(PassageStatus.Unchanged, log.Observe());
            Assert.IsFalse(log.Read().CanConfirm);
            boat.AssignHelm(HelmSource.None);
            helm = false;
            var report = log.Read();
            Assert.AreEqual(PassagePhase.Returned, report.Phase);
            Assert.AreEqual(clock.Tick, report.Current.ReturnTick);
            return report;
        }

        private void Trade(string id, TradeSide side, int count)
        {
            var offer = market.Quote(side, "sugar", count);
            Assert.AreEqual(TradeStatus.Ready, offer.Status);
            Assert.AreEqual(TradeStatus.Applied, market.Execute(id, offer.Quote).Status);
        }

        private void Legacy(string text)
        {
            Sql("DROP TABLE asset_postings; DROP TABLE trade_receipts; DROP TABLE market_state; PRAGMA user_version=2;" + text);
            Assert.IsTrue(SaveSystem.UpgradeAndLoad(SaveSystem.Preview()).Succeeded);
            Bind();
        }

        [Test]
        public void Payroll_WagesPersistAcrossMarketAndOrdinarySave()
        {
            Assert.AreEqual(PassageStatus.Registered, log.Observe());
            Trade("before", TradeSide.Buy, 2);
            var member = GameState.CrewAgents.Single();
            var person = GameState.CurrentPlayer;
            var ship = GameState.CurrentShip;
            int balance = person.Money;
            Depart();
            var approval = Return();
            var quote = log.PreviewPayroll(approval, PayChoice.Wages);
            Assert.AreEqual(PassageStatus.Ready, quote.Status);
            Assert.AreEqual(1, quote.Days);
            Assert.AreEqual(balance - 1, quote.MoneyAfter);
            Assert.AreEqual(1, quote.WagesDue);
            Assert.Greater(quote.Members.Single().MoraleDelta, 0);
            Assert.AreEqual(balance, person.Money);
            var prior = market.Quote(TradeSide.Sell, "sugar", 1);
            Assert.AreEqual(PassageStatus.Confirmed, log.Confirm("wages", approval, PayChoice.Wages));
            Assert.AreSame(person, GameState.CurrentPlayer);
            Assert.AreSame(ship, GameState.CurrentShip);
            Assert.AreSame(member, GameState.CrewAgents.Single());
            Assert.AreEqual(TradeStatus.Stale, market.Execute("stale", prior.Quote).Status);
            var receipt = log.FindPayment("wages");
            Assert.AreEqual(balance - 1, GameState.CurrentPlayer.Money);
            Assert.AreEqual(1, receipt.Total);
            Assert.AreEqual(1, member.Capture().Memory.Events.Count(e => e.Kind == "payroll:wages"));
            Trade("after", TradeSide.Sell, 1);
            SaveSystem.SaveVoyage(Capture());
            Reopen();
            var report = log.Read();
            Assert.AreEqual(1, report.PaidTo(member.Id));
            Assert.AreEqual(receipt.MoneyAfter, report.Closed.Single().CashAfter);
            Assert.AreEqual(receipt.MoneyAfter, report.Current.CashBefore);
            Assert.AreEqual(GameState.CurrentPlayer.Money, report.Current.CashAfter);
            Assert.AreEqual(1, Number("SELECT count(*) FROM asset_postings WHERE kind='payroll-v1' AND sequence=2"));
            Assert.AreEqual(2, Number("SELECT count(*) FROM trade_receipts"));
            Assert.AreEqual(3, Number("SELECT max(sequence) FROM asset_postings"));
            Assert.AreEqual(2, stores.Read().People);
        }

        [Test]
        public void Payroll_RefusalAndSameIdNeverDuplicateReaction()
        {
            log.Observe();
            Depart();
            var report = Return();
            Assert.AreEqual(PassageStatus.NoProfit, log.PreviewPayroll(report, PayChoice.Share).Status);
            Assert.AreEqual(PassageStatus.NoProfit, log.Confirm("deny", report, PayChoice.Reward));
            var member = GameState.CrewAgents.Single();
            float before = member.Stats.Morale;
            Assert.AreEqual(PassageStatus.Confirmed, log.Confirm("deny", report, PayChoice.Refuse));
            var pay = log.FindPayment("deny");
            Assert.IsTrue(pay.Refused);
            Assert.AreEqual(0, pay.Total);
            Assert.AreEqual(500, pay.MoneyAfter);
            Assert.AreEqual(1, pay.WagesDue);
            Assert.Less(pay.Members.Single().MoraleDelta, 0);
            Assert.AreEqual(before + pay.Members.Single().MoraleDelta, member.Stats.Morale, .001);
            var bytes = File.ReadAllBytes(_file);
            Assert.AreEqual(PassageStatus.Replay, log.Confirm("deny", report, PayChoice.Refuse));
            Assert.AreEqual(PassageStatus.Conflict, log.Confirm("deny", report, PayChoice.Wages));
            Reopen();
            Assert.AreEqual(PassageStatus.Replay, log.Confirm("deny", report, PayChoice.Refuse));
            Assert.AreEqual(1, GameState.CrewAgents.Single().Capture().Memory.Events.Count(e => e.Kind == "payroll:deny"));
            Assert.AreEqual(0, log.Read().PaidTo(member.Id));
            CollectionAssert.AreEqual(bytes, File.ReadAllBytes(_file));
        }

        [Test]
        public void Payroll_DayBoundaryBonusRemainderAndNoOverdraft()
        {
            string[] ids = { "a", "b", "c" };
            PayrollPreview Quote(PayChoice choice, long delta, long? profit = 59, int cash = 553) =>
                PayrollRulesV1.Quote(choice, "trip", 10, 10 + delta, cash, profit, ids, ids);
            Assert.AreEqual(1, Quote(PayChoice.Wages, 1).Days);
            Assert.AreEqual(1, Quote(PayChoice.Wages, 60000).Days);
            Assert.AreEqual(2, Quote(PayChoice.Wages, 60001).Days);
            var normal = Quote(PayChoice.Share, 120001);
            var reward = Quote(PayChoice.Reward, 120001);
            Assert.AreEqual(9, normal.WagesDue);
            Assert.AreEqual(10, normal.Bonus);
            CollectionAssert.AreEqual(new[] { 4, 3, 3 }, normal.Members.Select(m => m.Bonus).ToArray());
            Assert.AreEqual(20, reward.Bonus);
            CollectionAssert.AreEqual(new[] { 7, 7, 6 }, reward.Members.Select(m => m.Bonus).ToArray());
            Assert.AreEqual(reward.Total, reward.Members.Sum(m => m.Total));
            Assert.AreEqual(PassageStatus.InsufficientFunds, Quote(PayChoice.Reward, 1, 53, 10).Status);
            Assert.AreEqual(PassageStatus.NoProfit, Quote(PayChoice.Share, 1, -35).Status);
            Assert.AreEqual(PassageStatus.MissingCost, Quote(PayChoice.Share, 1, null).Status);
            Assert.AreEqual(PassageStatus.Invalid, Quote(PayChoice.Wages, long.MaxValue - 20).Status);
        }

        [Test]
        public void Payroll_MissingCostCannotDistributeProceeds()
        {
            Legacy(@"UPDATE ships SET cargo_json='{""sugar"":2}'");
            log.Observe();
            Trade("old", TradeSide.Sell, 2);
            Depart();
            var report = Return();
            int cash = GameState.CurrentPlayer.Money;
            Assert.IsNull(report.Current.TradeResult);
            Assert.AreEqual(PassageStatus.MissingCost, log.Confirm("unpriced", report, PayChoice.Share));
            Assert.AreEqual(PassageStatus.MissingCost, log.Confirm("unpriced", report, PayChoice.Reward));
            Assert.AreEqual(PassageStatus.Confirmed, log.Confirm("unpriced", report, PayChoice.Wages));
            Assert.AreEqual(cash - 1, GameState.CurrentPlayer.Money);
            Reopen();
            Assert.IsNull(log.Read().Closed.Single().TradeResult);
        }

        [Test]
        public void Payroll_InsufficientFundsDoNotCreateDebtOrPayTwice()
        {
            Legacy("UPDATE players SET money=0");
            log.Observe();
            Depart();
            var report = Return();
            string revision = GameState.Revision;
            Assert.AreEqual(PassageStatus.InsufficientFunds, log.Confirm("short", report, PayChoice.Wages));
            Assert.AreEqual(0, GameState.CurrentPlayer.Money);
            Assert.AreEqual(revision, GameState.Revision);
            Assert.AreEqual(0, Number("SELECT count(*) FROM asset_postings"));
            Assert.AreEqual(PassageStatus.Confirmed, log.Confirm("short", report, PayChoice.Refuse));
            Reopen();
            Assert.AreEqual(0, GameState.CurrentPlayer.Money);
            Assert.AreEqual(0, log.FindPayment("short").Total);
        }

        [Test]
        public void Payroll_SecondDepartureInvalidatesFirstReturnAndOldQuote()
        {
            log.Observe();
            Depart();
            var first = Return();
            long start = first.Current.DepartureTick.Value;
            Assert.AreEqual(1, log.PreviewPayroll(first, PayChoice.Wages).Days);
            while (clock.Tick <= start + 60000)
            {
                Assert.AreEqual(VesselStepResult.Anchored, boat.Step(clock.Next, sea));
                clock.Advance();
            }
            Assert.AreEqual(1, log.PreviewPayroll(first, PayChoice.Wages).Days);
            Depart(true);
            Assert.IsNull(log.Read().Current.ReturnTick);
            Assert.AreEqual(PassageStatus.ReviewAgain, log.Confirm("early", first, PayChoice.Wages));
            var second = Return();
            Assert.AreEqual(start, second.Current.DepartureTick);
            Assert.AreEqual(2, log.PreviewPayroll(second, PayChoice.Wages).Days);
            Assert.AreEqual(PassageStatus.Confirmed, log.Confirm("late", second, PayChoice.Wages));
            Reopen();
            Assert.AreEqual(498, GameState.CurrentPlayer.Money);
            Assert.AreEqual(2, log.FindPayment("late").WagesDue);
        }

        [Test]
        public void Payroll_FaultCannotPublishMoneyRosterOrMemory()
        {
            log.Observe();
            Depart();
            var report = Return();
            var crew = GameState.CrewAgents.Single();
            var pose = GameState.Voyage;
            var before = crew.Capture();
            foreach (var mutation in new[]
            {
                "SELECT RAISE(ABORT,'abort')",
                "UPDATE players SET money=money+1",
                "UPDATE crew_agents SET stats_json=json_set(stats_json,'$.morale',20)",
                "UPDATE asset_postings SET source_id='renamed' WHERE kind='payroll-v1'",
                "UPDATE ships SET state_json=json_set(state_json,'$.passages.marks[2].payment.paid',0)"
            })
            {
                Sql("CREATE TRIGGER fail AFTER INSERT ON save_revision BEGIN " + mutation + "; END");
                var original = File.ReadAllBytes(_file);
                Assert.AreEqual(PassageStatus.SaveFailed, log.Confirm("trial", report, PayChoice.Wages));
                Assert.AreEqual(500, GameState.CurrentPlayer.Money);
                Assert.AreSame(pose, GameState.Voyage);
                Assert.AreSame(crew, GameState.CrewAgents.Single());
                Assert.AreEqual(before.Morale, crew.Stats.Morale);
                Assert.AreEqual(before.Memory.Events.Count, crew.Capture().Memory.Events.Count);
                CollectionAssert.AreEqual(original, File.ReadAllBytes(_file));
                Sql("DROP TRIGGER fail");
            }
            Assert.AreEqual(PassageStatus.Confirmed, log.Confirm("trial", report, PayChoice.Wages));
            Assert.AreEqual(499, GameState.CurrentPlayer.Money);
        }

        [Test]
        public void Payroll_OfflineReceiptPostingAndBalanceMismatchRejectLoad()
        {
            log.Observe();
            Depart();
            var report = Return();
            Assert.AreEqual(PassageStatus.Confirmed, log.Confirm("paid", report, PayChoice.Wages));
            byte[] valid = File.ReadAllBytes(_file);
            foreach (var sql in new[]
            {
                "UPDATE players SET money=money+1",
                "DELETE FROM asset_postings WHERE kind='payroll-v1'",
                "UPDATE asset_postings SET sequence=sequence+2",
                "UPDATE asset_postings SET tick=tick+1",
                "UPDATE asset_postings SET kind='unapproved-v1'",
                "UPDATE crew_agents SET memory_json=json_remove(memory_json,'$.events[0]')",
                "UPDATE crew_agents SET memory_json=json_set(memory_json,'$.events[0].text','mismatch')",
                "UPDATE ships SET state_json=json_remove(state_json,'$.passages.marks[2].payment')",
                "UPDATE ships SET state_json=json_set(state_json,'$.passages.marks[2].payment.members[0].bonus',99)"
            })
            {
                File.WriteAllBytes(_file, valid);
                Sql(sql);
                var damaged = File.ReadAllBytes(_file);
                Assert.AreEqual(SaveStatus.Corrupt, SaveSystem.Preview().Status);
                Assert.IsFalse(SaveSystem.Load());
                Assert.Catch<Exception>(SaveSystem.Save);
                CollectionAssert.AreEqual(damaged, File.ReadAllBytes(_file));
            }
        }
    }
}
