using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Events;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;

namespace Save.Tests
{
    /// <summary>独占合成钱包和临时库。另以纯输入验证旧闻筛选，不往世界插入测试回执。</summary>
#if !UNITY_5_3_OR_NEWER
    [NonParallelizable]
#endif
    public sealed class PortNewsTests
    {
        private string _file, _dir;
        private FishingBoat boat;
        private WeatherClock clock;
        private IslandSite site;
        private SaveSystem.SavedTradeHost host;
        private Func<string> access;
        private string mode;
        private readonly SeaSampler sea = new SeaSampler();

        [SetUp]
        public void Begin()
        {
            _dir = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "wir-news-" + Guid.NewGuid().ToString("N")));
            _file = Path.Combine(_dir, "save.db");
            SaveSystem.DbPath = _file;
            SaveSystem.LegacyDbPath = null;
            Assert.AreEqual(_file, Path.GetFullPath(SaveSystem.ResolveDbPath()));
            Assert.IsFalse(File.Exists(_file));
            GameState.Reset();
            SaveSystem.NewGame(new NewGameParams { CaptainName = "柜台" });
            Bind(IslandChart.Town);
        }

        [TearDown]
        public void End()
        {
            GameState.Reset();
            SaveSystem.DbPath = null;
            SaveSystem.LegacyDbPath = null;
            var copies = Path.Combine(_dir, "Backups");
            if (Directory.Exists(copies))
            {
                foreach (var path in Directory.GetFiles(copies)) File.Delete(path);
                Directory.Delete(copies);
            }
            if (Directory.Exists(_dir))
            {
                foreach (var path in Directory.GetFiles(_dir)) File.Delete(path);
                Directory.Delete(_dir);
            }
        }

        private void Bind(IslandSite port)
        {
            var saved = GameState.Voyage;
            site = port;
            mode = "shore";
            boat = saved == null ? new FishingBoat(site.BerthX, site.BerthZ, 90) : FishingBoat.Restore(saved.Boat);
            if (saved == null) boat.AssignHelm(HelmSource.None);
            clock = new WeatherClock(saved?.Seed ?? 68, saved?.Tick ?? 0, GameState.CurrentShip.Climate);
            access = () => site.Id;
            host = SaveSystem.OpenTradeHost(boat, Frame, () => access());
        }

        private VoyageSnapshot Frame() => new VoyageSnapshot(clock.Seed, clock.Tick, boat.ExportSnapshot(), mode,
            mode == "shore" ? site.LandingX : 0, mode == "shore" ? site.LandingY : .51,
            mode == "shore" ? site.LandingZ : 0, 0);

        private void Sql(string sql)
        {
            using var db = new SqliteDb(_file);
            db.Execute(sql);
        }

        private PortNews Read() => SaveSystem.ReadPortNews(host);

        private static TradeContext Context(long tick, int money = 500, long cash = 500,
            int cargo = 0, int capacity = 40, int sugar = 42)
        {
            var inventory = new Dictionary<string, int>();
            if (cargo > 0) inventory.Add("sugar", cargo);
            var stock = MarketBook.Empty().Town.Stock.ToDictionary(p => p.Key, p => p.Value);
            stock["sugar"] = sugar;
            long day = MarketRulesV1.DayAt(tick);
            var port = new TradePort(Goods.Town, cash, 0, 500, 10000, day, stock);
            var hold = new TradeHold("boat", capacity, 1000, 100, 100, inventory);
            return new TradeContext("world", "person", 30, tick, day, true, money, hold, port);
        }

        // 报价和预检均由正式市场计算，仅用于构造纯筛选用例的输入，明确不提交。
        private static TradeReceipt Sample(string item, long tick, int units, long revision = 1,
            string world = "world", string captain = "person", string ship = "boat")
        {
            var book = MarketBook.Empty();
            book.Advance(MarketRulesV1.DayAt(tick));
            var c = new TradeContext(world, captain, revision, tick, book.Day, true, 500,
                new TradeHold(ship, 40, 1000, 100, 100, new Dictionary<string, int>()), book.Village);
            var quote = Market.PriceAt(c, TradeSide.Buy, item, units);
            Assert.AreEqual(TradeStatus.Ready, quote.Status);
            return new TradeReceipt("example" + revision, quote.Quote, tick);
        }

        private static PortNews Report(TradeContext context, TradeReceipt[] orders = null, EventRecord[] log = null)
            => new PortNews(context, new WeatherClock(68, context.Tick).Current,
                orders ?? Array.Empty<TradeReceipt>(), log);

        [Test]
        public void News_FirstVisitRevealsOnlyThisCounter()
        {
            var data = File.ReadAllBytes(_file);
            var revision = GameState.Revision;
            var news = Read();
            Assert.AreEqual(Goods.Town, news.PortId);
            Assert.AreEqual(Goods.Village, news.OtherPortId);
            Assert.AreEqual(NewsAge.Unknown, news.OtherTradeAge);
            Assert.AreEqual(NewsAge.Unknown, news.OtherEventAge);
            Assert.IsTrue(news.Items.All(row => row.OtherTrade == null));
            Assert.AreEqual(Goods.Data.Count, news.Items.Count);
            Assert.AreEqual(42, news.Items.Single(row => row.ItemId == "sugar").Stock);
            Assert.AreEqual(1, news.DayNumber);
            Assert.AreEqual(clock.Current.WindBearing, news.WindToward);
            Assert.AreEqual(clock.Current.WindSpeed, news.WindSpeed);
            Assert.IsNull(news.SuggestedSale);
            Assert.IsNotNull(news.SuggestedPurchase);
            Assert.AreEqual(revision, GameState.Revision);
            Assert.IsNull(GameState.Voyage);
            Assert.IsFalse(Directory.Exists(Path.Combine(_dir, "Backups")));
            CollectionAssert.AreEqual(data, File.ReadAllBytes(_file));
        }

        [Test]
        public void News_RealBuyAndReloadUseCurrentStockAndOfficialForecast()
        {
            var market = new Market(host);
            var earlier = Read();
            var buy = market.Quote(TradeSide.Buy, "sugar", 3);
            Assert.AreEqual(TradeStatus.Applied, market.Execute("news_preview", buy.Quote).Status);
            var original = File.ReadAllBytes(_file);
            GameState.Reset();
            Assert.IsTrue(SaveSystem.Load());
            Bind(IslandChart.Town);
            var now = Read();
            Assert.AreEqual(42, earlier.Items.Single(r => r.ItemId == "sugar").Stock);
            Assert.AreEqual("sugar", now.SuggestedSale.ItemId);
            Assert.AreEqual(39, now.SuggestedSale.Stock);
            Assert.AreEqual(3, now.SuggestedSale.Held);
            Assert.IsNull(now.OtherTrade);
            var context = host.Read(null);
            foreach (var item in now.Items)
            {
                var buyOne = Market.PriceAt(context, TradeSide.Buy, item.ItemId, 1).Quote;
                var sellOne = Market.PriceAt(context, TradeSide.Sell, item.ItemId, 1).Quote;
                Assert.AreEqual(Market.Prepare(context, "buy", buyOne, out _).Status, item.BuyStatus);
                Assert.AreEqual(Market.Prepare(context, "sell", sellOne, out _).Status, item.SellStatus);
                if (item.BuyStatus == TradeStatus.Ready) Assert.AreEqual(-buyOne.Delta, item.BuyCost);
                if (item.SellStatus == TradeStatus.Ready) Assert.AreEqual(sellOne.Delta, item.SellProceeds);
            }
            Assert.AreEqual(now.Items.Min(item => item.BuyCost), now.SuggestedPurchase.BuyCost);
            CollectionAssert.AreEqual(original, File.ReadAllBytes(_file));
        }

        [Test]
        public void News_DoesNotAdvanceMarketAtMidnight()
        {
            clock.Advance(39999);
            Assert.AreEqual(VesselStepResult.Anchored, boat.Step(clock.Current, sea, IslandChart.CanOccupy));
            Assert.AreEqual(1, Read().DayNumber);
            clock.Advance();
            Assert.AreEqual(VesselStepResult.Anchored, boat.Step(clock.Current, sea, IslandChart.CanOccupy));
            var before = File.ReadAllBytes(_file);
            var news = Read();
            Assert.AreEqual(2, news.DayNumber);
            Assert.IsTrue(news.NeedsMarketRefresh);
            Assert.IsNull(news.SuggestedPurchase);
            Assert.IsTrue(news.Items.All(row => row.Stock == null && row.BuyStatus == TradeStatus.InvalidClock));
            CollectionAssert.AreEqual(before, File.ReadAllBytes(_file));
            Assert.AreEqual(TradeCommit.Committed, host.AdvanceMarketDay());
            Assert.IsFalse(Read().NeedsMarketRefresh);
        }

        [Test]
        public void News_NoRemoteDeskHelmDeckOrLostAccess()
        {
            Assert.IsNull(SaveSystem.ReadPortNews(null));
            access = () => Goods.Village;
            Assert.IsNull(Read());
            access = () => null;
            Assert.IsNull(Read());
            access = () => Goods.Town;
            mode = "deck";
            Assert.IsNull(Read());
            mode = "helm";
            boat.AssignHelm(HelmSource.Player);
            Assert.IsNull(Read());
            mode = "shore";
            Assert.IsNull(Read());
            boat.AssignHelm(HelmSource.None);
            int calls = 0;
            access = () => ++calls == 1 ? Goods.Town : null;
            Assert.IsNull(Read());
            Bind(IslandChart.Islet);
            Assert.IsNull(Read());
        }

        [Test]
        public void News_ReleasedSkiffBlocksSpoofedShore()
        {
            var craft = SaveSystem.OpenSkiff(boat, clock, sea, gate => true);
            Assert.IsNotNull(Read());
            Assert.AreEqual(SkiffResult.Ready, craft.Plan(SkiffSide.Port, out var route));
            Assert.AreEqual(SkiffResult.Launched, craft.Launch(SkiffSide.Port, route.Mother.Foot));
            Assert.IsNull(Read());
            Assert.AreEqual(SkiffResult.Recovered, craft.Recover(GameState.CurrentPlayer.Id));
            Assert.IsNull(Read());
        }

        [Test]
        public void News_StaleOrReplacedWorldHasNoFacts()
        {
            var old = host;
            Sql("UPDATE save_revision SET revision='new_version'");
            var before = File.ReadAllBytes(_file);
            Assert.IsNull(Read());
            Assert.IsFalse(host.RequiresReload);
            CollectionAssert.AreEqual(before, File.ReadAllBytes(_file));
            GameState.Reset();
            Assert.IsTrue(SaveSystem.Load());
            Bind(IslandChart.Town);
            Assert.IsNull(SaveSystem.ReadPortNews(old));
            Assert.IsNotNull(Read());
            Sql("UPDATE market_state SET receipt_count=7");
            before = File.ReadAllBytes(_file);
            Assert.IsNull(Read());
            CollectionAssert.AreEqual(before, File.ReadAllBytes(_file));
        }

        [Test]
        public void News_RightBeforeMidnightIsOldAtNextTick()
        {
            var trade = Sample("sugar", 39999, 3);
            var today = Report(Context(39999), new[] { trade });
            var old = Report(Context(40000), new[] { trade });
            Assert.AreEqual(NewsAge.EarlierToday, today.OtherTradeAge);
            Assert.AreEqual(NewsAge.Outdated, old.OtherTradeAge);
            Assert.AreEqual(1, old.OtherTrade.DayNumber);
            Assert.AreEqual(2, old.DayNumber);
            Assert.AreEqual(3, old.OtherTrade.Units);
            Assert.AreEqual(trade.Quote.Tax, old.OtherTrade.Tax);
            Assert.AreEqual(trade.Quote.Delta, old.OtherTrade.NetDelta);
            Assert.AreEqual(TradeSide.Buy, old.OtherTrade.Side);
            Assert.IsTrue(old.Items.Where(item => item.ItemId != "sugar").All(row => row.OtherTrade == null));
        }

        [Test]
        public void News_PreservesLastItemAndActualPostingOrder()
        {
            var orders = new[] { Sample("sugar", 250, 2, 1), Sample("rum", 251, 1, 2),
                Sample("sugar", 251, 3, 3), Sample("cocoa", 251, 1, 4) };
            var news = Report(Context(251), orders);
            Assert.AreEqual("cocoa", news.OtherTrade.ItemId);
            var sugar = news.Items.Single(row => row.ItemId == "sugar");
            Assert.AreEqual(3, sugar.OtherTrade.Units);
            Assert.AreEqual(orders[2].Quote.Delta, sugar.OtherTrade.NetDelta);
            Assert.AreEqual(NewsAge.Unknown, news.Items.Single(row => row.ItemId == "silk").OtherTradeAge);
        }

        [Test]
        public void News_ForeignOrdersAndFutureDataRemainUnknown()
        {
            var orders = new[] { Sample("sugar", 1, 2, world: "wrong"), Sample("rum", 2, 1, captain: "wrong"),
                Sample("cocoa", 3, 1, ship: "wrong"), Sample("sugar", 5, 1, revision: 90), Sample("sugar", 21, 1) };
            var news = Report(Context(20), orders);
            Assert.AreEqual(NewsAge.Unknown, news.OtherTradeAge);
            Assert.IsTrue(news.Items.All(item => item.OtherTradeAge == NewsAge.Unknown));
        }

        [Test]
        public void News_OnlyPublicHitsAreNearAnIsland()
        {
            var entries = new[]
            {
                new EventRecord(VoyageEvent.WreckClue, 1250, 0, 10, "watcher", Goods.Village, 0),
                new EventRecord(VoyageEvent.RationFight, 3750, 0, 10, "private", Goods.Village, 0),
                new EventRecord(VoyageEvent.Agitation, 6250, 0, 10, "private", Goods.Village, 0),
                new EventRecord(VoyageEvent.Squall, 8750, 0, 9999, null, Goods.Village, 0),
                new EventRecord(VoyageEvent.FogWatch, 11250, 0, 10, null, Goods.Town, 0),
                new EventRecord(VoyageEvent.TavernQuarrel, 61250, 0, 10, null, Goods.Village, 0)
            };
            var news = Report(Context(40000), log: entries);
            Assert.AreEqual(NewsAge.Outdated, news.OtherEventAge);
            Assert.AreEqual(1, news.OtherEvent.DayNumber);
            Assert.AreEqual(Goods.Village, news.OtherEvent.NearIslandId);
            Assert.AreEqual(VoyageEvent.WreckClue, news.OtherEvent.Kind);
            Assert.AreEqual(NewsAge.Unknown, news.OtherTradeAge);
        }

        [Test]
        public void News_RejectsUnfundedAndImpossibleSuggestions()
        {
            var none = Report(Context(0, money: 0, cash: 0, cargo: 1));
            Assert.IsNull(none.SuggestedPurchase);
            Assert.IsNull(none.SuggestedSale);
            var sugar = none.Items.Single(row => row.ItemId == "sugar");
            Assert.AreEqual(TradeStatus.NoBuyerFunds, sugar.SellStatus);
            Assert.AreEqual(TradeStatus.Unaffordable, sugar.BuyStatus);
            Assert.IsNull(sugar.BuyCost);
            Assert.IsNull(sugar.SellProceeds);
            var noSpace = Report(Context(0, capacity: 1, cargo: 1, sugar: 0));
            Assert.AreEqual(TradeStatus.NoStock, noSpace.Items.Single(row => row.ItemId == "sugar").BuyStatus);
            Assert.IsNull(noSpace.SuggestedPurchase);
            Assert.AreEqual(TradeStatus.PortFull, Report(Context(0, cargo: 1, sugar: Goods.StockLimit))
                .Items.Single(row => row.ItemId == "sugar").SellStatus);
        }

        [Test]
        public void News_DoesNotExposeQuotesWalletOrEventActor()
        {
            var output = new[] { typeof(PortNews), typeof(PortItemNews), typeof(PortTradeNews), typeof(PortEventNews) };
            foreach (var type in output)
            {
                Assert.AreEqual(0, type.GetFields().Length);
                foreach (var property in type.GetProperties())
                {
                    Assert.IsFalse(property.CanWrite);
                    Assert.IsFalse(new[] { typeof(TradePort), typeof(TradeContext), typeof(TradePost),
                        typeof(TradeReceipt), typeof(TradeQuote), typeof(EventRecord) }.Contains(property.PropertyType));
                }
            }
            CollectionAssert.AreEquivalent(new[] { "DayNumber", "Age", "NearIslandId", "Kind" },
                typeof(PortEventNews).GetProperties().Select(property => property.Name).ToArray());
            CollectionAssert.AreEquivalent(new[] { "DayNumber", "Age", "ItemId", "Units", "Side", "Tax", "NetDelta" },
                typeof(PortTradeNews).GetProperties().Select(property => property.Name).ToArray());
            Assert.Throws<NotSupportedException>(() => ((IList<PortItemNews>)Read().Items).Clear());
        }
    }
}

