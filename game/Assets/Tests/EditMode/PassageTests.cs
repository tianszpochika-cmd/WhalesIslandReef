using System;
using System.Collections.Generic;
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
    /// <summary>临时独占世界。每次成交走原市场；离港、返港以实船固定步判断。</summary>
#if !UNITY_5_3_OR_NEWER
    [NonParallelizable]
#endif
    public sealed class PassageTests
    {
        private string _dir, _file;
        private readonly SeaSampler sea = new SeaSampler(waves: false);
        private FishingBoat boat;
        private WeatherClock clock;
        private SaveSystem.SavedPassageLog log;
        private SaveSystem.SavedSupplyHost supplies;
        private Market market;
        private bool steering;
        private static IslandSite Town => IslandChart.Town;

        [SetUp]
        public void Begin()
        {
            _dir = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "wir-passage-" + Guid.NewGuid().ToString("N")));
            _file = Path.Combine(_dir, "save.db");
            SaveSystem.DbPath = _file;
            SaveSystem.LegacyDbPath = null;
            Assert.AreEqual(_file, Path.GetFullPath(SaveSystem.ResolveDbPath()));
            Assert.IsFalse(File.Exists(_file));
            GameState.Reset();
            SaveSystem.NewGame(new NewGameParams { CaptainName = "航次试验" });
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
                foreach (string file in Directory.GetFiles(backups)) File.Delete(file);
                Directory.Delete(backups);
            }
            if (Directory.Exists(_dir))
            {
                foreach (string file in Directory.GetFiles(_dir)) File.Delete(file);
                Directory.Delete(_dir);
            }
        }

        private VoyageSnapshot Capture() => new VoyageSnapshot(clock.Seed, clock.Tick, boat.ExportSnapshot(),
            steering ? "helm" : "shore", steering ? -1.12 : Town.LandingX, steering ? .51 : Town.LandingY,
            steering ? 0 : Town.LandingZ, steering ? 90 : 0);

        private void Bind()
        {
            var saved = GameState.Voyage;
            steering = saved?.Mode == "helm";
            boat = saved == null ? new FishingBoat(Town.BerthX, Town.BerthZ, 90) : FishingBoat.Restore(saved.Boat);
            if (saved == null)
            {
                boat.AssignHelm(HelmSource.None);
                Assert.IsTrue(boat.SetCargoMass(SaveSystem.GetCargoMassKg(GameState.CurrentShip)));
            }
            clock = new WeatherClock(saved?.Seed ?? 68, saved?.Tick ?? 0, GameState.CurrentShip.Climate);
            supplies = SaveSystem.OpenSupplyHost(boat, Capture, () => false);
            market = new Market(SaveSystem.OpenTradeHost(boat, Capture, () =>
                !steering && IslandChart.MooredAt(boat) == Town ? Town.Id : null));
            log = SaveSystem.OpenPassageLog(boat, Capture);
        }

        private void Restore()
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

        private void Legacy(int sugar, int hull)
        {
            Sql("DROP TABLE asset_postings; DROP TABLE trade_receipts; DROP TABLE market_state; PRAGMA user_version=2;");
            using (var db = new SqliteDb(_file))
                db.Execute("UPDATE ships SET cargo_json=?,hull=?", "{\"sugar\":" + sugar + "}", hull);
            Assert.IsTrue(SaveSystem.UpgradeAndLoad(SaveSystem.Preview()).Succeeded);
            Bind();
        }

        private TradeReceipt Trade(string id, TradeSide side, string item, int count)
        {
            var offer = market.Quote(side, item, count);
            Assert.AreEqual(TradeStatus.Ready, offer.Status);
            var done = market.Execute(id, offer.Quote);
            Assert.AreEqual(TradeStatus.Applied, done.Status);
            return done.Receipt;
        }

        private void Step(double power)
        {
            if (boat.Row(HelmSource.Player, power, 0) != VesselCommandResult.Applied ||
                boat.Step(clock.Next, sea, IslandChart.CanOccupy) != VesselStepResult.Advanced)
                throw new InvalidOperationException("划桨或航线受阻");
            clock.Advance();
            if (clock.Tick > 25000) Assert.Fail("试航超时");
        }

        private void RoundTrip(bool reload = false)
        {
            steering = true;
            boat.AssignHelm(HelmSource.Player);
            boat.Command(HelmSource.Player, VesselCommand.WeighAnchor);
            Assert.IsFalse(log.OutsideHarbor(Town.Id));
            Assert.AreEqual(PassageStatus.Unchanged, log.Observe()); // 原地起锚不能充当出航
            while (boat.X < Town.BerthX + Town.PierHalfWidth + 4) Step(1);
            Assert.IsTrue(log.OutsideHarbor(Town.Id));
            Assert.AreEqual(PassageStatus.Departed, log.Observe());
            Assert.AreEqual(PassagePhase.AtSea, log.Read().Phase);
            if (reload)
            {
                long at = clock.Tick;
                Restore();
                Assert.AreEqual(at, clock.Tick);
                Assert.AreEqual(PassagePhase.AtSea, log.Read().Phase);
                Assert.AreEqual(PassageStatus.Unchanged, log.Observe());
            }
            while (boat.X > Town.BerthX + .16 || boat.Speed > .7)
            {
                double target = Math.Min(.85, Math.Sqrt(Math.Max(.001, (boat.X - Town.BerthX) * .1)));
                Step(Math.Max(-1, Math.Min(1, (-target - boat.VelocityEast) * 8)));
            }
            Assert.AreEqual(VesselCommandResult.Applied, boat.Command(HelmSource.Player, VesselCommand.DropAnchor));
            Assert.AreSame(Town, IslandChart.MooredAt(boat));
            Assert.AreEqual(PassagePhase.AtSea, log.Read().Phase); // 仍在掌舵
            boat.AssignHelm(HelmSource.None);
            steering = false;
            Assert.AreEqual(PassagePhase.Returned, log.Read().Phase);
        }

        [Test]
        public void Passage_SamePierLossIsNotAReturn()
        {
            Assert.AreEqual(PassageStatus.Registered, log.Observe());
            var receipt = Trade("buy", TradeSide.Buy, "sugar", 10);
            Trade("sell", TradeSide.Sell, "sugar", 10);
            Assert.AreEqual(TradeStatus.Replay, market.Execute("buy", receipt.Quote).Status);
            var report = log.Read();
            Assert.AreEqual(PassagePhase.Preparing, report.Phase);
            Assert.AreEqual(2, report.Current.Receipts.Count);
            Assert.AreEqual(139, report.Current.Purchases);
            Assert.AreEqual(104, report.Current.Sales);
            Assert.AreEqual(-35, report.Current.TradeResult);
            Assert.AreEqual(465, report.Current.CashAfter);
            var before = File.ReadAllBytes(_file);
            Assert.AreEqual(PassageStatus.NotReturned, log.Confirm("stationary", report));
            Assert.AreEqual(PassageStatus.Unchanged, log.Observe());
            CollectionAssert.AreEqual(before, File.ReadAllBytes(_file));
        }

        [Test]
        public void Passage_PartialSalesConsumeMixedLotsExactlyOnce()
        {
            log.Observe();
            var first = Trade("lot_a", TradeSide.Buy, "sugar", 7);
            var second = Trade("lot_b", TradeSide.Buy, "sugar", 4);
            Trade("first", TradeSide.Sell, "sugar", 2);
            var a = log.Read().Current;
            long costA = -first.Quote.Delta, costB = -second.Quote.Delta;
            Assert.AreEqual(costA * 2 / 7, a.CostOfKnownSales);
            Assert.AreEqual(costA + costB - a.CostOfKnownSales, a.RemainingCost);
            var mix = Trade("mixed", TradeSide.Sell, "sugar", 6);
            Restore();
            var b = log.Read().Current;
            Assert.AreEqual(costA + costB / 4, b.CostOfKnownSales);
            Assert.AreEqual(costB - costB / 4, b.RemainingCost);
            Assert.AreEqual("lot_b", b.Inventory.Single().BuyOrderId);
            Assert.AreEqual(3, b.Inventory.Single().Units);
            Assert.AreEqual(5, b.SalesByLot[1].Units);
            Assert.AreEqual(1, b.SalesByLot[2].Units);
            Assert.AreEqual(mix.Quote.Delta, b.SalesByLot.Skip(1).Sum(l => l.Proceeds));
            Trade("last", TradeSide.Sell, "sugar", 3);
            var c = log.Read().Current;
            Assert.AreEqual(costA + costB, c.CostOfKnownSales);
            Assert.AreEqual(0, c.Inventory.Count);
            Assert.AreEqual(c.CashChange, c.TradeResult);
        }

        [Test]
        public void Passage_UnknownOpeningDoesNotBecomeProfitAndRepairsCountOnce()
        {
            Legacy(3, 52);
            Assert.AreEqual(PassageStatus.Registered, log.Observe());
            var repair = Trade("repair", TradeSide.Repair, "hull", 5);
            var lot = Trade("known", TradeSide.Buy, "sugar", 5);
            var sale = Trade("mix", TradeSide.Sell, "sugar", 4);
            var report = log.Read().Current;
            Assert.AreEqual(3, report.UnitsWithoutCost);
            Assert.IsNull(report.TradeResult);
            Assert.IsNull(report.SalesByLot[0].Cost);
            Assert.AreEqual(sale.Quote.Delta * 3 / 4, report.ProceedsWithoutCost);
            Assert.AreEqual(-lot.Quote.Delta / 5, report.CostOfKnownSales);
            Assert.AreEqual(-repair.Quote.Delta, report.Repairs);
            Assert.AreEqual(repair.Quote.Gross + repair.Quote.Tax, report.Repairs);
            Assert.AreEqual(report.SalesByLot[1].Proceeds - report.CostOfKnownSales - report.Repairs,
                report.KnownTradeResult);
            Assert.AreEqual(repair.Quote.Tax + sale.Quote.Tax + lot.Quote.Tax, report.TaxesIncluded);
            Assert.AreEqual(GameState.CurrentPlayer.Money, report.CashAfter);
            Assert.IsFalse(report.PayrollApplied);
            Restore();
            Assert.IsNull(log.Read().Current.TradeResult);
        }

        [Test]
        public void Passage_CarrySurvivesRealReturnAndReopen()
        {
            log.Observe();
            var lot = Trade("cargo", TradeSide.Buy, "sugar", 7);
            Trade("partial", TradeSide.Sell, "sugar", 2);
            RoundTrip(true);
            var first = log.Read();
            long keep = -lot.Quote.Delta - first.Current.CostOfKnownSales;
            int cash = GameState.CurrentPlayer.Money;
            Assert.AreEqual(PassageStatus.Confirmed, log.Confirm("first", first));
            Assert.AreEqual(cash, GameState.CurrentPlayer.Money);
            var before = File.ReadAllBytes(_file);
            Assert.AreEqual(PassageStatus.Replay, log.Confirm("first", first));
            Assert.AreEqual(PassageStatus.ReviewAgain, log.Confirm("new_id", first));
            CollectionAssert.AreEqual(before, File.ReadAllBytes(_file));
            Restore();
            Assert.AreEqual(PassageStatus.Replay, log.Confirm("first", first));
            var next = log.Read();
            Assert.AreEqual(keep, next.Closed.Single().RemainingCost);
            Assert.AreEqual(keep, next.Current.OpeningCost);
            Assert.AreEqual(2, next.Current.AfterSequence);
            Trade("left", TradeSide.Sell, "sugar", 5);
            RoundTrip();
            var second = log.Read();
            Assert.AreEqual(keep, second.Current.CostOfKnownSales);
            Assert.AreEqual(0, second.Current.RemainingCost);
            Assert.AreEqual(PassageStatus.Conflict, log.Confirm("first", second));
            Assert.AreEqual(PassageStatus.Confirmed, log.Confirm("second", second));
            Restore();
            var closed = log.Read().Closed;
            Assert.AreEqual(2, closed.Count);
            Assert.AreEqual(-lot.Quote.Delta, closed.Sum(s => s.CostOfKnownSales));
            Assert.AreEqual(GameState.CurrentPlayer.Money - 500, closed.Sum(s => s.KnownTradeResult));
        }

        [Test]
        public void Passage_PreexistingHistoryIsUnassignedButCarriesItsBasis()
        {
            var purchase = Trade("before", TradeSide.Buy, "sugar", 3);
            Assert.AreEqual(PassagePhase.Unregistered, log.Read().Phase);
            log.Observe();
            Restore();
            var after = log.Read();
            Assert.AreEqual(1, after.BeforeRegistration.Receipts.Count);
            Assert.AreEqual(-purchase.Quote.Delta, after.Current.OpeningCost);
            Assert.AreEqual(0, after.Current.Purchases);
            Trade("sale", TradeSide.Sell, "sugar", 3);
            Assert.AreEqual(-purchase.Quote.Delta, log.Read().Current.CostOfKnownSales);
            Assert.IsFalse(log.Read().CanConfirm);
        }

        [Test]
        public void Passage_StaleRevisionChangedCrewAndNewWorldNeedReview()
        {
            log.Observe();
            Trade("buy", TradeSide.Buy, "sugar", 4);
            RoundTrip();
            var approval = log.Read();
            SaveSystem.SaveVoyage(Capture());
            Assert.AreEqual(PassageStatus.ReviewAgain, log.Confirm("same", approval));
            approval = log.Read();
            var second = CrewMember.Create("second", "水手");
            GameState.CurrentShip.CrewIds.Add(second.Id);
            GameState.PublishCrew(new[] { second });
            Assert.AreEqual(PassageStatus.ReviewAgain, log.Confirm("same", approval));
            Assert.Throws<InvalidOperationException>(() => SaveSystem.SaveVoyage(Capture()));
            // 保留历史无薪确认覆盖。未结航次不能改出港名册，先用原名册封旧账，再在下次出港前增员。
            Restore();
            Assert.AreEqual(PassageStatus.Confirmed, log.Confirm("old", log.Read()));
            second = CrewMember.Create("second", "水手");
            GameState.CurrentShip.CrewIds.Add(second.Id);
            GameState.PublishCrew(new[] { second });
            SaveSystem.SaveVoyage(Capture());
            Assert.AreEqual(PassageStatus.ReviewAgain, log.Confirm("same", approval));
            RoundTrip();
            approval = log.Read();
            Assert.AreEqual(2, approval.Current.CrewIds.Count);
            Trade("changed", TradeSide.Sell, "sugar", 1);
            Assert.AreEqual(PassageStatus.ReviewAgain, log.Confirm("same", approval));
            var reviewed = log.Read();
            Assert.AreEqual(PassageStatus.Confirmed, log.Confirm("same", reviewed));
            var stale = log;
            SaveSystem.NewGame(new NewGameParams { ConfirmedRevision = GameState.Revision });
            Assert.IsNull(stale.Read());
            Bind();
            Assert.AreEqual(PassageStatus.Conflict, log.Confirm("same", reviewed));
            Assert.AreEqual(0, log.Read().Closed.Count);
        }

        [Test]
        public void Passage_TriggerCannotRewriteConfirmationOrPublishOnFailure()
        {
            log.Observe();
            Trade("buy", TradeSide.Buy, "sugar", 2);
            RoundTrip();
            var approved = log.Read();
            var previous = GameState.Voyage;
            string revision = GameState.Revision;
            int cash = GameState.CurrentPlayer.Money;
            Sql(@"CREATE TRIGGER rewrite AFTER INSERT ON ships BEGIN
                UPDATE ships SET state_json=json_set(state_json,'$.passages.marks[2].id','other'); END;");
            var before = File.ReadAllBytes(_file);
            Assert.AreEqual(PassageStatus.SaveFailed, log.Confirm("close", approved));
            CollectionAssert.AreEqual(before, File.ReadAllBytes(_file));
            Assert.AreSame(previous, GameState.Voyage);
            Assert.AreEqual(revision, GameState.Revision);
            Assert.AreEqual(cash, GameState.CurrentPlayer.Money);
            Sql("DROP TRIGGER rewrite");
            Assert.AreEqual(PassageStatus.Confirmed, log.Confirm("close", approved));
            Sql("UPDATE ships SET state_json=json_remove(state_json,'$.passages')");
            Assert.AreEqual(SaveStatus.Corrupt, SaveSystem.Preview().Status);
            Assert.IsFalse(SaveSystem.Load());
        }

        [Test]
        public void Passage_RenamedSourceRequiresFreshApprovalEvenAtSameRevision()
        {
            log.Observe();
            Trade("source", TradeSide.Buy, "sugar", 2);
            RoundTrip();
            Trade("final_sale", TradeSide.Sell, "sugar", 2);
            var report = log.Read();
            Sql(@"UPDATE trade_receipts SET order_id='external_sale' WHERE order_id='final_sale';
                UPDATE asset_postings SET source_id='external_sale' WHERE source_id='final_sale'");
            Assert.AreEqual(report.SaveRevision, SaveSystem.Preview().Revision);
            var before = File.ReadAllBytes(_file);
            Assert.AreEqual(PassageStatus.ReviewAgain, log.Confirm("close", report));
            CollectionAssert.AreEqual(before, File.ReadAllBytes(_file));
            var reviewed = log.Read();
            Assert.AreEqual("external_sale", reviewed.Current.Receipts.Last().OrderId);
            Assert.AreEqual(PassageStatus.Confirmed, log.Confirm("close", reviewed));
        }

        [Test]
        public void Passage_CostProrationConservesExtremeAndSmallTotals()
        {
            foreach (int units in new[] { 1, 3, 7, 31, 96 })
            foreach (long total in new[] { 0L, 1, units - 1, 139, int.MaxValue, long.MaxValue })
            {
                long split = 0;
                for (int i = 0; i < units; i++)
                    split = checked(split + TradeCosts.Portion(total, units, i, 1));
                Assert.AreEqual(total, split);
            }
            Assert.Throws<ArgumentOutOfRangeException>(() => TradeCosts.Portion(1, 5, 5, 1));
        }
    }
}
