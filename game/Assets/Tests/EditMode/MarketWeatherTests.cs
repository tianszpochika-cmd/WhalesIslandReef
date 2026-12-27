using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;

namespace Save.Tests
{
    /// <summary>只在独占的临时存档测试天气、交易及原有资产流水。停靠资格由夹具提供。</summary>
#if !UNITY_5_3_OR_NEWER
    [NonParallelizable]
#endif
    public sealed class MarketWeatherTests
    {
        private string directory, file, port;
        private WeatherClock clock;
        private FishingBoat boat;
        private SaveSystem.SavedTradeHost host;
        private Market market;
        private readonly SeaSampler sea = new SeaSampler();
        private string Backups => Path.Combine(directory, "Backups");

        [SetUp]
        public void Start()
        {
            directory = Path.Combine(Path.GetTempPath(), "wir-weather-price-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            file = Path.Combine(directory, "save.db");
            SaveSystem.DbPath = file;
            SaveSystem.LegacyDbPath = null;
            Assert.AreEqual(file, SaveSystem.ResolveDbPath());
            Assert.IsFalse(File.Exists(file));
            GameState.Reset();
            SaveSystem.NewGame(new NewGameParams { CaptainName = "潮市" });
            Bind();
        }

        [TearDown]
        public void End()
        {
            GameState.Reset();
            SaveSystem.DbPath = SaveSystem.LegacyDbPath = null;
            Directory.Delete(directory, true);
        }

        private void Bind()
        {
            var frame = GameState.Voyage;
            boat = frame == null ? new FishingBoat(0, 3.45, 90) : FishingBoat.Restore(frame.Boat);
            clock = new WeatherClock(frame?.Seed ?? 68, frame?.Tick ?? 0, GameState.CurrentShip.Climate);
            port = Goods.Town;
            host = SaveSystem.OpenTradeHost(boat, () =>
                new VoyageSnapshot(clock.Seed, clock.Tick, boat.ExportSnapshot(), "helm", -1.12, .51, 0, 90), () => port);
            market = new Market(host);
        }

        private void Reopen()
        {
            GameState.Reset();
            Assert.IsTrue(SaveSystem.Load());
            Bind();
        }

        private void At(int tick)
        {
            Assert.Greater(tick, clock.Tick);
            // 锚泊不等于暂停。首个快照可直接定位，后续物理步必须逐步推进。
            if (boat.LastTick < 0) clock.Advance(checked(tick - (int)clock.Tick - 1));
            while (clock.Tick < tick)
            {
                clock.Advance();
                if (boat.Step(clock.Current, sea) != VesselStepResult.Anchored)
                    Assert.Fail("锚泊船体与气象时钟不同步");
            }
            Assert.AreEqual(tick, boat.LastTick);
        }

        private TradeQuote Offer(int count = 1) => market.Quote(TradeSide.Buy, "sugar", count).Quote;

        private void Edit(string sql)
        {
            using var db = new SqliteDb(file);
            db.Execute(sql);
        }

        private long Count(string table, string source = null)
        {
            using var db = new SqliteDb(source ?? file, true);
            return (long)db.Query("SELECT COUNT(*) AS n FROM " + table).Single()["n"];
        }

        [TestCase(180, MarketCondition.Normal, 10000)]
        [TestCase(3000, MarketCondition.Rain, 10400)]
        [TestCase(6000, MarketCondition.Normal, 10000)]
        [TestCase(24000, MarketCondition.LowVisibility, 10800)]
        [TestCase(33000, MarketCondition.HighWind, 11200)]
        public void Weather_SameObservationRepricesBothSidesWithoutChangingLedger(int tick, MarketCondition band, int bps)
        {
            At(tick);
            var start = host.Read(null);
            var quote = Offer(3);
            Assert.AreEqual(band, quote.Weather.Condition);
            Assert.AreEqual(bps, start.Port.EventBps);
            Assert.AreEqual(bps, quote.Weather.BasisPoints);
            Assert.IsTrue(quote.Weather.SameBand(start.Weather));
            Assert.AreEqual(0, Count("trade_receipts"));
            Assert.AreEqual(42, start.Port.Stock["sugar"]);
            Assert.AreEqual(Offer(3).Gross, quote.Gross);
            Assert.AreEqual(TradeStatus.Applied, market.Execute("buy", quote).Status);
            var loaded = host.Read(null);
            Assert.AreEqual(39, loaded.Port.Stock["sugar"]);
            Assert.AreEqual(3, loaded.Hold.Cargo["sugar"]);
            Assert.AreEqual(6500, loaded.Money + loaded.Port.Cash + loaded.Port.Treasury);
            var sale = market.Quote(TradeSide.Sell, "sugar", 3).Quote;
            Assert.AreEqual(band, sale.Weather.Condition);
            Assert.AreEqual(TradeStatus.Applied, market.Execute("sell", sale).Status);
            Assert.Less(GameState.CurrentPlayer.Money, 500);
            Reopen();
            var sold = host.Read(null);
            Assert.AreEqual(42, sold.Port.Stock["sugar"]);
            Assert.AreEqual(0, sold.Hold.Cargo.Count);
            Assert.AreEqual(6500, sold.Money + sold.Port.Cash + sold.Port.Treasury);
            Assert.IsTrue(quote.Weather.SameBand(host.FindReceipt("buy").Quote.Weather));
            Assert.AreEqual(TradeStatus.Replay, market.Execute("sell", sale).Status);
            Assert.AreEqual(TradeStatus.Conflict, market.Execute("sell", quote).Status);
            Assert.AreEqual(2, Count("trade_receipts"));
            Assert.AreEqual(1, Directory.GetFiles(Backups, "*.db").Length);
        }

        [Test]
        public void Weather_CounterAndPortNewsAgreeForEveryItemAtHighWind()
        {
            var town = IslandChart.Town;
            boat = new FishingBoat(town.BerthX, town.BerthZ, 90);
            boat.AssignHelm(HelmSource.None);
            host = SaveSystem.OpenTradeHost(boat, () => new VoyageSnapshot(clock.Seed, clock.Tick,
                boat.ExportSnapshot(), "shore", town.LandingX, town.LandingY, town.LandingZ, 0), () => town.Id);
            market = new Market(host);
            At(33000);
            Assert.AreEqual(TradeStatus.Applied, market.Execute("order", Offer()).Status);
            var before = File.ReadAllBytes(file);
            var news = SaveSystem.ReadPortNews(host);
            Assert.IsNotNull(news);
            Assert.AreEqual(MarketCondition.HighWind, news.MarketWeather.Condition);
            Assert.AreEqual(10, news.Items.Count);
            foreach (var item in news.Items)
            {
                var offered = market.Quote(TradeSide.Buy, item.ItemId, 1);
                // 此时正值首镇战时禁运。柜台和消息页都必须拒绝烟叶，并隐藏双向报价。
                if (item.ItemId=="tobacco")
                {
                    Assert.AreEqual(TradeStatus.Embargo,offered.Status);
                    Assert.AreEqual(TradeStatus.Embargo,market.Quote(TradeSide.Sell,item.ItemId,1).Status);
                    Assert.AreEqual(TradeStatus.Embargo,item.BuyStatus);
                    Assert.AreEqual(TradeStatus.Embargo,item.SellStatus);
                    Assert.IsNull(offered.Quote);
                    Assert.IsNull(item.BuyCost);
                    Assert.IsNull(item.SellProceeds);
                    continue;
                }
                Assert.AreEqual(TradeStatus.Ready,offered.Status);
                var buy = offered.Quote;
                Assert.IsTrue(buy.Weather.SameBand(news.MarketWeather));
                Assert.AreEqual(-buy.Delta, item.BuyCost);
                if (item.ItemId == "sugar")
                    Assert.AreEqual(market.Quote(TradeSide.Sell, "sugar", 1).Quote.Delta, item.SellProceeds);
            }
            CollectionAssert.AreEqual(before, File.ReadAllBytes(file));
        }

        [Test]
        public void Weather_OldThreeWeatherWorldDoesNotGainCoastalFog()
        {
            Edit("UPDATE ships SET state_json=json_remove(state_json,'$.weather_model')");
            Reopen();
            At(24000);
            Assert.AreEqual(WeatherModel.Legacy, clock.Model);
            Assert.AreEqual(MarketCondition.Normal, Offer().Weather.Condition);
            Assert.IsNull(market.Quote(TradeSide.Repair, "hull", 1).Quote.Weather);
            Assert.AreEqual(TradeStatus.Applied, market.Execute("old_weather", Offer()).Status);
            Reopen();
            Assert.AreEqual(WeatherModel.Legacy, clock.Model);
            Assert.AreEqual(10000, host.FindReceipt("old_weather").Quote.Weather.BasisPoints);
        }

        [Test]
        public void Weather_ChangeRequiresConfirmationEvenWhenRoundedAmountAndIconAreUnchanged()
        {
            At(2590);
            Assert.AreEqual(WeatherKind.Rain, clock.Current.Kind);
            var first = Offer();
            Assert.AreEqual(MarketCondition.Normal, first.Weather.Condition);
            At(2700);
            Assert.AreEqual(WeatherKind.Rain, clock.Current.Kind);
            var second = Offer();
            Assert.AreEqual(MarketCondition.Rain, second.Weather.Condition);
            Assert.AreEqual(first.Gross, second.Gross);
            Assert.AreEqual(first.Revision, second.Revision);
            Assert.AreEqual(TradeStatus.Stale, market.Execute("changed", first).Status);
            Assert.AreEqual(500, GameState.CurrentPlayer.Money);
            Assert.AreEqual(0, Count("asset_postings"));
            At(2740);
            Assert.AreEqual(TradeStatus.Applied, market.Execute("changed", second).Status);
            var expiring = Offer();
            At(2740 + TradeQuote.LifetimeTicks);
            Assert.AreEqual(TradeStatus.Expired, market.Execute("late", expiring).Status);
            At(6000);
            Assert.AreEqual(TradeStatus.Replay, market.Execute("changed", second).Status);
            Assert.AreEqual(1, Count("asset_postings"));
            Assert.AreEqual(1, GameState.CurrentShip.Cargo["sugar"]);
        }

        [Test]
        public void Weather_LegacyJournalUsesActualOldAmountsThenAcceptsNewOrders()
        {
            At(3000);
            var current = Offer(10);
            Assert.AreNotEqual(132, current.Gross);
            Assert.AreEqual(TradeStatus.Applied, market.Execute("prior", current).Status);
            // 构造相同雨天的原版 v3 货单，原字段精确对应 132 毛额、7 税、361 余额。
            Edit(@"UPDATE asset_postings SET kind='trade-v1';
                UPDATE trade_receipts SET gross=132,tax=7,delta=-139;
                UPDATE players SET money=361;
                UPDATE market_state SET town_json=json_set(json_remove(town_json,'$.weatherV1'),'$.cash',6132,'$.tax',7);");
            var original = File.ReadAllBytes(file);
            Reopen();
            var prior = host.FindReceipt("prior").Quote;
            Assert.IsNull(prior.Weather);
            Assert.AreEqual(132, prior.Gross);
            Assert.AreEqual(361, GameState.CurrentPlayer.Money);
            Assert.AreEqual(TradeStatus.Replay, market.Execute("prior", prior).Status);
            CollectionAssert.AreEqual(original, File.ReadAllBytes(file));
            var before = Directory.GetFiles(Backups, "*.db");
            var offer = market.Quote(TradeSide.Sell, "sugar", 2).Quote;
            Assert.AreEqual(MarketCondition.Rain, offer.Weather.Condition);
            Assert.AreEqual(TradeStatus.Applied, market.Execute("fresh", offer).Status);
            var backup = Directory.GetFiles(Backups, "*.db").Except(before).Single();
            Assert.AreEqual(1, Count("trade_receipts", backup));
            Reopen();
            Assert.AreEqual(361 + offer.Delta, GameState.CurrentPlayer.Money);
            Assert.AreEqual(8, GameState.CurrentShip.Cargo["sugar"]);
            Assert.AreEqual(TradeStatus.Replay, market.Execute("prior", prior).Status);
            Assert.AreEqual(TradeStatus.Replay, market.Execute("fresh", offer).Status);
            Assert.AreEqual(TradeStatus.Conflict, market.Execute("prior", current).Status);
        }

        [Test]
        public void Weather_FirstBackupFailureCannotPublishAssets()
        {
            At(3000);
            var quote = Offer();
            File.WriteAllText(Backups, "test");
            var revision = GameState.Revision;
            Assert.AreEqual(TradeStatus.SaveFailed, market.Execute("blocked", quote).Status);
            Assert.AreEqual(revision, GameState.Revision);
            Assert.AreEqual(500, GameState.CurrentPlayer.Money);
            Assert.AreEqual(0, boat.CargoMass);
            Assert.AreEqual(0, Count("trade_receipts"));
            File.Delete(Backups);
            Assert.AreEqual(TradeStatus.Applied, market.Execute("blocked", quote).Status);
            Reopen();
            Assert.AreEqual(1, Count("trade_receipts"));
        }

        [TestCase("UPDATE market_state SET town_json=json_remove(town_json,'$.weatherV1')")]
        [TestCase("UPDATE market_state SET town_json=json_set(town_json,'$.weatherV1[0][6]',11000)")]
        [TestCase("UPDATE market_state SET town_json=json_set(town_json,'$.weatherV1[0][5]',0)")]
        [TestCase("UPDATE market_state SET town_json=json_set(town_json,'$.weatherV1[0][3]',99)")]
        [TestCase("UPDATE market_state SET town_json=json_set(town_json,'$.weatherV1[0][4]',0)")]
        [TestCase("UPDATE asset_postings SET kind='trade-v1'")]
        [TestCase("UPDATE asset_postings SET kind='trade-weather-v2'")]
        [TestCase("UPDATE trade_receipts SET issued=issued-1")]
        [TestCase("UPDATE trade_receipts SET gross=gross+1")]
        public void Weather_MissingOrChangedProofCannotLoadOrWrite(string sql)
        {
            At(3000);
            Assert.AreEqual(TradeStatus.Applied, market.Execute("original", Offer()).Status);
            Edit(sql);
            var before = File.ReadAllBytes(file);
            Assert.AreEqual(SaveStatus.Corrupt, SaveSystem.Preview().Status);
            Assert.IsFalse(SaveSystem.Load());
            Assert.IsNull(host.Read(null));
            CollectionAssert.AreEqual(before, File.ReadAllBytes(file));
        }

        [Test]
        public void Weather_ArchivedIslandTimingsReplayBothPortsAndPreserveMoney()
        {
            // 加速航线的确定性输入。测试独立开新档，省略非交易结算，不需要读取录像或玩家库。
            Order(172, 180, Goods.Town, TradeSide.Buy, "sugar", 10, 132, 7, 361);
            Order(73454, 73463, Goods.Village, TradeSide.Sell, "sugar", 10, 192, 5, 548);
            Order(73551, 73559, Goods.Village, TradeSide.Buy, "herbs", 6, 92, 3, 453);
            Order(132702, 132710, Goods.Town, TradeSide.Sell, "herbs", 6, 123, 7, 569);
            Reopen();
            var town = host.Read(null).Port;
            port = Goods.Village;
            var village = host.Read(null).Port;
            Assert.AreEqual(8300, town.Cash + town.Treasury + village.Cash + village.Treasury +
                GameState.CurrentPlayer.Money);
            Assert.AreEqual(0, GameState.CurrentShip.Cargo.Count);
            Assert.AreEqual(4, Count("trade_receipts"));
            Assert.AreEqual(22, town.Treasury + village.Treasury);
            var preview = PayrollRulesV1.Quote(PayChoice.Share, "weather_route", 1788, 132218,
                GameState.CurrentPlayer.Money, GameState.CurrentPlayer.Money - 500, new[] { "one" }, new[] { "水手" });
            Assert.AreEqual(PassageStatus.Ready, preview.Status);
            Assert.AreEqual(3, preview.WagesDue);
            Assert.AreEqual(13, preview.Bonus);
            Assert.AreEqual(553, preview.MoneyAfter);
            Assert.AreEqual(1, Directory.GetFiles(Backups, "*.db").Length);
        }

        private void Order(int issued, int tick, string site, TradeSide side, string item, int units,
            long gross, long tax, int expectedMoney)
        {
            port = site;
            At(issued);
            Assert.AreEqual(TradeCommit.Committed, host.AdvanceMarketDay());
            var quote = market.Quote(side, item, units).Quote;
            Assert.AreEqual(gross, quote.Gross);
            Assert.AreEqual(tax, quote.Tax);
            At(tick);
            string id = "order_" + tick;
            Assert.AreEqual(TradeStatus.Applied, market.Execute(id, quote).Status);
            Assert.AreEqual(expectedMoney, GameState.CurrentPlayer.Money);
            Reopen();
            var receipt = host.FindReceipt(id);
            Assert.AreEqual(issued, receipt.Quote.Issued);
            Assert.AreEqual(tick, receipt.Tick);
            Assert.AreEqual(expectedMoney, GameState.CurrentPlayer.Money);
            Assert.AreEqual(TradeStatus.Replay, market.Execute(id, quote).Status);
        }
    }
}
