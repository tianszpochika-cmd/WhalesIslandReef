using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;
using Whalebone.Systems.Survival;

namespace Save.Tests
{
    /// <summary>实际市场、补给、船舶和存档，测试只在独占的临时世界内发生。</summary>
#if !UNITY_5_3_OR_NEWER
    [NonParallelizable]
#endif
    public sealed class ProvisionCounterTests
    {
        private string _dir, _file;
        private string Backups => Path.Combine(_dir, "Backups");
        private IslandSite site;
        private FishingBoat boat;
        private WeatherClock clock;
        private SaveSystem.SavedSupplyHost stores;
        private SaveSystem.SavedTradeHost host;
        private SaveSystem.SavedPassageLog log;
        private Market market;
        private string authorization;
        private bool deck;
        private readonly SeaSampler sea = new SeaSampler(false);

        [SetUp]
        public void Begin()
        {
            _dir = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "wir-stores-" + Guid.NewGuid().ToString("N")));
            _file = Path.Combine(_dir, "save.db");
            SaveSystem.DbPath = _file;
            SaveSystem.LegacyDbPath = null;
            Assert.AreEqual(_file, Path.GetFullPath(SaveSystem.ResolveDbPath()));
            Assert.IsFalse(File.Exists(_file));
            GameState.Reset();
            SaveSystem.NewGame(new NewGameParams { CaptainName = "食水试验" });
            Bind(IslandChart.Town);
        }

        [TearDown]
        public void End()
        {
            GameState.Reset();
            SaveSystem.DbPath = null;
            SaveSystem.LegacyDbPath = null;
            if (Directory.Exists(Backups))
            {
                foreach (var file in Directory.GetFiles(Backups)) File.Delete(file);
                Directory.Delete(Backups);
            }
            if (Directory.Exists(_dir))
            {
                foreach (var file in Directory.GetFiles(_dir)) File.Delete(file);
                Directory.Delete(_dir);
            }
        }

        private void Bind(IslandSite island)
        {
            site = island;
            deck = false;
            authorization = site.Id;
            var saved = GameState.Voyage;
            boat = saved == null ? new FishingBoat(site.BerthX, site.BerthZ, 90) : FishingBoat.Restore(saved.Boat);
            if (saved == null) boat.AssignHelm(HelmSource.None);
            clock = new WeatherClock(saved?.Seed ?? 68, saved?.Tick ?? 0, GameState.CurrentShip.Climate);
            stores = SaveSystem.OpenSupplyHost(boat, Pose, () => false);
            host = SaveSystem.OpenTradeHost(boat, Pose, () => authorization);
            market = new Market(host);
            log = SaveSystem.OpenPassageLog(boat, Pose);
        }

        private VoyageSnapshot Pose() => new VoyageSnapshot(clock.Seed, clock.Tick, boat.ExportSnapshot(),
            deck ? "deck" : "shore", deck ? 0 : site.BerthX + .6, deck ? .51 : site.LandingY,
            deck ? .6 : site.BerthZ - 8.30, 90);

        private void Reopen()
        {
            GameState.Reset();
            Assert.IsTrue(SaveSystem.Load());
            Bind(site);
        }

        private void Advance(long tick)
        {
            while (clock.Tick < tick)
            {
                if (boat.Step(clock.Next, sea) != VesselStepResult.Anchored) throw new Exception("试验船未停稳");
                clock.Advance();
            }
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

        private void Opening(int water, int food, int balance = 500)
        {
            Sql("DROP TABLE asset_postings; DROP TABLE trade_receipts; DROP TABLE market_state; PRAGMA user_version=2");
            using (var db = new SqliteDb(_file))
            {
                db.Execute("UPDATE ships SET supplies_json=json_object('water',?,'food',?)", water, food);
                db.Execute("UPDATE players SET money=?", balance);
            }
            Assert.IsTrue(SaveSystem.UpgradeAndLoad(SaveSystem.Preview()).Succeeded);
            Bind(site);
        }

        private TradeQuote Price(ProvisionKind kind, int amount)
        {
            var q = host.QuoteProvision(kind, amount);
            Assert.AreEqual(TradeStatus.Ready, q.Status);
            Assert.AreEqual(TradeSide.Provision, q.Quote.Side);
            return q.Quote;
        }

        private TradeQuote Buy(string id, ProvisionKind kind, int amount)
        {
            var q = Price(kind, amount);
            var result = host.BuyProvisions(id, q);
            Assert.AreEqual(TradeStatus.Applied, result.Status);
            Assert.AreEqual(id, result.Receipt.OrderId);
            return q;
        }

        [Test]
        public void Counter_TownUsesExistingTillAndOnlyShipStores()
        {
            var player = GameState.CurrentPlayer;
            var ship = GameState.CurrentShip;
            var before = host.Read(null);
            var view = host.ReadProvisions();
            Assert.AreEqual(40, view.WaterStock);
            Assert.AreEqual(30, view.FoodStock);
            Assert.AreEqual(20, view.Space(ProvisionKind.Food));
            Assert.AreEqual(40000, view.NextRefreshTick);
            Assert.AreEqual(10, Goods.Data.Count);
            var a = Buy("drink", ProvisionKind.Water, 10);
            var b = Buy("meal", ProvisionKind.Food, 6);
            Assert.AreEqual(-11, a.Delta);
            Assert.AreEqual(-19, b.Delta);
            var after = host.Read(null);
            Assert.AreSame(player, GameState.CurrentPlayer);
            Assert.AreSame(ship, GameState.CurrentShip);
            Assert.AreEqual(470, player.Money);
            Assert.AreEqual(6028, after.Port.Cash);
            Assert.AreEqual(2, after.Port.Treasury);
            Assert.AreEqual(6500, player.Money + after.Port.Cash + after.Port.Treasury);
            CollectionAssert.AreEquivalent(before.Port.Stock, after.Port.Stock);
            Assert.AreEqual(30, stores.Read().Water);
            Assert.AreEqual(26, stores.Read().Food);
            Assert.AreEqual(30, host.ReadProvisions().WaterStock);
            Assert.AreEqual(24, host.ReadProvisions().FoodStock);
            Assert.AreEqual(0, ship.Cargo.Count);
            Assert.AreEqual(0, boat.CargoMass);
            Assert.AreEqual(2, Number("SELECT count(*) FROM asset_postings WHERE kind='provision-v1'"));
            Assert.AreEqual(1, Directory.GetFiles(Backups, "*.db").Length);
            SaveSystem.SaveVoyage(Pose());
            Reopen();
            Assert.AreEqual(26, stores.Read().Food);
            Assert.AreEqual(30, host.ReadProvisions().WaterStock);
            Assert.AreEqual(470, GameState.CurrentPlayer.Money);
        }

        [Test]
        public void Counter_VillageOffersOnlyWaterAndRefillsOnceAtMidnight()
        {
            Bind(IslandChart.Village);
            Opening(0, 0);
            var v = host.ReadProvisions();
            Assert.IsFalse(v.Offers(ProvisionKind.Food));
            Assert.AreEqual(0, v.FoodStockLimit);
            Assert.AreEqual(TradeStatus.Unavailable, host.QuoteProvision(ProvisionKind.Food, 1).Status);
            var q = Buy("village", ProvisionKind.Water, 32);
            Assert.AreEqual(72, q.Gross);
            Assert.AreEqual(2, q.Tax);
            Assert.AreEqual(0, host.ReadProvisions().WaterStock);
            Assert.AreEqual(TradeStatus.NoStock, host.QuoteProvision(ProvisionKind.Water, 1).Status);
            Assert.AreEqual(2300, host.Read(null).Port.Cash + host.Read(null).Port.Treasury + GameState.CurrentPlayer.Money);
            Advance(40000);
            Assert.AreEqual(TradeStatus.InvalidClock, host.QuoteProvision(ProvisionKind.Water, 1).Status);
            Assert.AreEqual(TradeCommit.Committed, host.AdvanceMarketDay());
            Assert.AreEqual(12, host.ReadProvisions().WaterStock);
            Assert.AreEqual(30, stores.Read().Water);
            var version = GameState.Revision;
            Assert.AreEqual(TradeCommit.Committed, host.AdvanceMarketDay());
            Assert.AreEqual(version, GameState.Revision);
            Reopen();
            Assert.AreEqual(12, host.ReadProvisions().WaterStock);
            Assert.AreEqual(100000, host.ReadProvisions().NextRefreshTick);
            Assert.AreEqual(TradeStatus.Capacity, host.QuoteProvision(ProvisionKind.Water, 11).Status);
        }

        [Test]
        public void Counter_RepaysCurrentShortageBeforeFillingContainers()
        {
            Opening(1, 1);
            Advance(30000);
            Assert.AreEqual(41, host.ReadProvisions().Space(ProvisionKind.Water));
            Buy("water", ProvisionKind.Water, 4);
            Assert.AreEqual(3, stores.Read().Water);
            Assert.AreEqual(1, stores.Read().WaterMissed);
            Assert.AreEqual(0, stores.Read().WaterDebt);
            Advance(60000);
            Assert.AreEqual(TradeCommit.Committed, host.AdvanceMarketDay());
            Assert.AreEqual(1, stores.Read().FoodDebt);
            Buy("food", ProvisionKind.Food, 3);
            SaveSystem.Save();
            Reopen();
            Assert.AreEqual(2, stores.Read().Food);
            Assert.AreEqual(1, stores.Read().Water);
            Assert.AreEqual(1, stores.Read().FoodMissed);
            Assert.AreEqual(0, stores.Read().FoodDebt);
        }

        [Test]
        public void Counter_DifferentIdsStaleQuotesAndNoResale()
        {
            var q = Price(ProvisionKind.Water, 3);
            var b = Price(ProvisionKind.Food, 2);
            Assert.AreEqual(TradeStatus.Invalid, market.Quote(TradeSide.Sell, q.ItemId, 1).Status);
            Assert.AreEqual(TradeStatus.Invalid, market.Quote(TradeSide.Provision, q.ItemId, 1).Status);
            Assert.AreEqual(TradeStatus.Applied, host.BuyProvisions("order", q).Status);
            Assert.AreEqual(TradeStatus.Conflict, host.BuyProvisions("order", b).Status);
            Assert.AreEqual(TradeStatus.Stale, host.BuyProvisions("other", b).Status);
            var prior = host.FindReceipt("order");
            var expired = Price(ProvisionKind.Water, 2);
            Advance(expired.Expires);
            Assert.AreEqual(TradeStatus.Expired, host.BuyProvisions("late", expired).Status);
            Reopen();
            authorization = null;
            var bytes = File.ReadAllBytes(_file);
            Assert.AreEqual(TradeStatus.Replay, host.BuyProvisions("order", q).Status);
            Assert.AreEqual(prior.Tick, host.FindReceipt("order").Tick);
            CollectionAssert.AreEqual(bytes, File.ReadAllBytes(_file));
        }

        [Test]
        public void Counter_RejectsCapacityMoneyInvalidUnitsAndForgedPrice()
        {
            Assert.AreEqual(TradeStatus.Invalid, host.QuoteProvision((ProvisionKind)99, 1).Status);
            foreach (int n in new[] { -1, 0, int.MaxValue })
                Assert.AreEqual(TradeStatus.Invalid, host.QuoteProvision(ProvisionKind.Water, n).Status);
            Assert.AreEqual(TradeStatus.Capacity, host.QuoteProvision(ProvisionKind.Food, 21).Status);
            var fake = new TradeQuote(host.Read(null), TradeSide.Provision, "ship_water", 4, 0, 0, 0);
            Assert.AreEqual(TradeStatus.Mismatch, host.BuyProvisions("forged", fake).Status);
            var original = market.Quote(TradeSide.Buy, "sugar", 1).Quote;
            Assert.AreEqual(TradeStatus.Invalid, host.BuyProvisions("item", original).Status);
            Opening(0,0,1);
            Assert.AreEqual(TradeStatus.Unaffordable, host.QuoteProvision(ProvisionKind.Water, 1).Status);
            Assert.AreEqual(1, GameState.CurrentPlayer.Money);
            Assert.AreEqual(0, Number("SELECT count(*) FROM trade_receipts"));
        }

        [Test]
        public void Counter_SkiffAwayAndOtherPortCannotTransfer()
        {
            var q = Price(ProvisionKind.Food, 2);
            authorization = Goods.Village;
            Assert.IsNull(host.ReadProvisions());
            authorization = Goods.Town;
            deck = true;
            Assert.IsNull(host.ReadProvisions());
            deck = false;
            var craft = SaveSystem.OpenSkiff(boat, clock, sea, gate => true);
            var feet = new SkiffFoot(GameState.CurrentPlayer.Id, SkiffSurface.MotherDeck, 0, .51, .60, 90);
            Assert.AreEqual(SkiffResult.Launched, craft.Launch(SkiffSide.Port, feet));
            Assert.IsNull(host.ReadProvisions());
            Assert.AreEqual(TradeStatus.Unavailable, host.BuyProvisions("afar", q).Status);
            var pose = new VoyageSnapshot(68, 0, boat.ExportSnapshot(), "skiff", 0, 0, 0, 0, craft.Capture());
            SaveSystem.SaveVoyage(pose);
            Assert.IsNull(host.ReadProvisions());
            Assert.AreEqual(SkiffResult.Recovered, craft.Recover(GameState.CurrentPlayer.Id));
            Assert.IsNull(host.ReadProvisions());
            deck = true;
            SaveSystem.SaveVoyage(Pose());
            deck = false;
            Assert.AreEqual(TradeStatus.Ready, host.QuoteProvision(ProvisionKind.Food, 2).Status);
            Assert.AreEqual(500, GameState.CurrentPlayer.Money);
        }

        [Test]
        public void Counter_RealIsletAndFreeActionsCannotIssuePaidStores()
        {
            Bind(IslandChart.Islet);
            Assert.AreSame(IslandChart.Islet, IslandChart.MooredAt(boat));
            Assert.AreEqual(IslandChart.Islet.Id, Pose().ShoreId);
            Assert.IsNull(host.ReadProvisions());
            Assert.AreEqual(TradeStatus.Unavailable, host.QuoteProvision(ProvisionKind.Water, 1).Status);
            authorization = Goods.Town;
            Assert.IsNull(host.ReadProvisions());
            Assert.AreEqual(SupplyStatus.Invalid, stores.Execute("fake", (SupplyAction)101).Status);
            Assert.AreEqual(SupplyStatus.Invalid, stores.Execute("fake", (SupplyAction)102).Status);
            Assert.AreEqual(20, stores.Read().Water);
            Assert.AreEqual(0, Number("SELECT count(*) FROM asset_postings"));
        }

        [Test]
        public void Counter_ChangingSceneDuringCommitRollsBackBothOwners()
        {
            var quote = Price(ProvisionKind.Water, 4);
            int calls = 0;
            var mutable = SaveSystem.OpenTradeHost(boat, Pose, () => ++calls <= 2 ? Goods.Town : Goods.Village);
            var before = File.ReadAllBytes(_file);
            Assert.AreEqual(TradeStatus.Unavailable, mutable.BuyProvisions("untied", quote).Status);
            Assert.AreEqual(500, GameState.CurrentPlayer.Money);
            Assert.AreEqual(20, stores.Read().Water);
            Assert.AreEqual(40, host.ReadProvisions().WaterStock);
            CollectionAssert.AreEqual(before, File.ReadAllBytes(_file));
            Assert.AreEqual(TradeStatus.Applied, host.BuyProvisions("untied", quote).Status);
        }

        [Test]
        public void Counter_MidnightRejectsStillTimedButOutdatedQuote()
        {
            Advance(39995);
            var quote = Price(ProvisionKind.Water, 4);
            Advance(40000);
            Assert.Less(clock.Tick, quote.Expires);
            Assert.AreEqual(TradeCommit.Committed, host.AdvanceMarketDay());
            Assert.AreEqual(TradeStatus.Stale, host.BuyProvisions("stale_day", quote).Status);
            Assert.AreEqual(500, GameState.CurrentPlayer.Money);
            Assert.AreEqual(18, stores.Read().Water);
            Assert.AreEqual(0, Number("SELECT count(*) FROM asset_postings"));
        }

        [Test]
        public void Counter_PaidOrdersAppearSeparatelyFromFifoAndTax()
        {
            Assert.AreEqual(PassageStatus.Registered, log.Observe());
            var buy = market.Execute("sugar", market.Quote(TradeSide.Buy,"sugar",10).Quote);
            var sell = market.Execute("sold", market.Quote(TradeSide.Sell,"sugar",10).Quote);
            Assert.AreEqual(TradeStatus.Applied, buy.Status);
            Assert.AreEqual(TradeStatus.Applied, sell.Status);
            Buy("food", ProvisionKind.Food, 3);
            Reopen();
            var statement = log.Read().Current;
            Assert.AreEqual(139, statement.Purchases);
            Assert.AreEqual(104, statement.Sales);
            Assert.AreEqual(-35, statement.TradeResult);
            Assert.AreEqual(10, statement.ProvisionSpend);
            Assert.AreEqual(-45, statement.OperatingBeforeWages);
            Assert.AreEqual(14, statement.TaxesIncluded);
            Assert.AreEqual(-45, statement.CashChange);
            Assert.AreEqual(0, statement.Inventory.Count);
            Assert.AreEqual(455, statement.CashAfter);
        }

        [Test]
        public void Counter_BadBackupAndFailedTransactionKeepOldWorld()
        {
            SaveSystem.SaveVoyage(Pose());
            Assert.AreEqual(1, Number("SELECT json_extract(state_json,'$.survival.version') FROM ships"));
            var q = Price(ProvisionKind.Water, 4);
            Directory.Move(Backups, Path.Combine(_dir, "previous"));
            File.WriteAllText(Backups, "occupied");
            var initial = File.ReadAllBytes(_file);
            Assert.AreEqual(TradeStatus.SaveFailed, host.BuyProvisions("one", q).Status);
            CollectionAssert.AreEqual(initial, File.ReadAllBytes(_file));
            File.Delete(Backups);
            Directory.Move(Path.Combine(_dir, "previous"), Backups);
            string revision = GameState.Revision;
            var state = GameState.Voyage;
            foreach (string mutation in new[]
            {
                "SELECT RAISE(ABORT,'stop')",
                "UPDATE players SET money=money+1",
                "UPDATE ships SET supplies_json=json_set(supplies_json,'$.water',29)",
                "UPDATE market_state SET town_json=json_set(town_json,'$.cash',10)",
                "UPDATE trade_receipts SET item_id='ship_food'",
                "UPDATE asset_postings SET kind='trade-v1'"
            })
            {
                Sql("CREATE TRIGGER reject AFTER INSERT ON save_revision BEGIN " + mutation + "; END;");
                var bytes = File.ReadAllBytes(_file);
                Assert.AreEqual(TradeStatus.SaveFailed, host.BuyProvisions("one", q).Status);
                Assert.AreEqual(500, GameState.CurrentPlayer.Money);
                Assert.AreEqual(20, stores.Read().Water);
                Assert.AreEqual(40, host.ReadProvisions().WaterStock);
                Assert.AreEqual(revision, GameState.Revision);
                Assert.AreSame(state, GameState.Voyage);
                CollectionAssert.AreEqual(bytes, File.ReadAllBytes(_file));
                Sql("DROP TRIGGER reject");
            }
            Assert.AreEqual(TradeStatus.Applied, host.BuyProvisions("one", q).Status);
            Assert.AreEqual(2, Number("SELECT json_extract(state_json,'$.survival.version') FROM ships"));
        }

        [Test]
        public void Counter_OfflineMismatchAndStaleSessionAreRejected()
        {
            Buy("accepted", ProvisionKind.Food, 5);
            var next = Price(ProvisionKind.Water, 1);
            byte[] source = File.ReadAllBytes(_file);
            foreach (string sql in new[]
            {
                "UPDATE trade_receipts SET gross=gross-1",
                "UPDATE trade_receipts SET units=units+1",
                "DELETE FROM asset_postings",
                "UPDATE asset_postings SET kind='trade-v1'",
                "UPDATE ships SET state_json=json_set(state_json,'$.survival.version',1)",
                "UPDATE ships SET state_json=json_set(state_json,'$.survival.history[0][1]','other')"
            })
            {
                File.WriteAllBytes(_file, source);
                Sql(sql);
                var changed = File.ReadAllBytes(_file);
                Assert.AreEqual(SaveStatus.Corrupt, SaveSystem.Preview().Status);
                Assert.IsFalse(SaveSystem.Load());
                Assert.Catch<Exception>(SaveSystem.Save);
                CollectionAssert.AreEqual(changed, File.ReadAllBytes(_file));
            }
            File.WriteAllBytes(_file, source);
            Sql("UPDATE save_revision SET revision='new_version'");
            Assert.AreEqual(TradeStatus.Stale, host.BuyProvisions("stale", next).Status);
            Assert.IsTrue(host.RequiresReload);
            Assert.AreEqual(484, GameState.CurrentPlayer.Money);
        }
    }
}
