using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Save;
using static Whalebone.Systems.Economy.TradeSide;
using static Whalebone.Systems.Economy.TradeStatus;

namespace Economy.Tests
{
    /// <summary>仅测交易规则。宿主没有数据库，只有所有者的实际活动对象和不可变的回执。</summary>
    public sealed class MarketTests
    {
        private sealed class Host : ITradeHost
        {
            internal readonly PlayerState Captain = PlayerState.CreateNew("captain", "试航船长");
            internal readonly ShipState Ship;
            internal readonly Dictionary<string, int> Stock = new Dictionary<string, int>();
            internal string World = "world";
            internal string Port = Goods.Town;
            internal int Tariff = 500, Event = 10000, MaxKg = 1255;
            internal long Revision = 1, Tick, Day, Cursor, Cash = 6000, Treasury;
            internal bool Reachable = true, Fail;
            internal TradePost Last;
            private readonly object gate = new object();
            private readonly Dictionary<string, TradeReceipt> receipts = new Dictionary<string, TradeReceipt>();

            internal Host()
            {
                Ship = ShipState.CreateNew("ship", ShipTypeSeed.Find("small_fishing"), Captain.Id);
                Captain.ShipId = Ship.Id;
                foreach (var pair in Goods.Data) Stock.Add(pair.Key, pair.Value.TownStock);
            }

            public TradeContext Read(string orderId)
            {
                lock (gate)
                {
                    TradeReceipt previous = null;
                    if (orderId != null) receipts.TryGetValue(orderId, out previous);
                    var hold = new TradeHold(Ship.Id, ShipTypeSeed.Find(Ship.ShipTypeId).CargoMax,
                        MaxKg, Ship.Hull, Ship.HullMax, Ship.Cargo);
                    var market = new TradePort(Port, Cash, Treasury, Tariff, Event, Cursor, Stock);
                    return new TradeContext(World, Captain.Id, Revision, Tick, Day,
                        Reachable && Captain.ShipId == Ship.Id, Captain.Money, hold, market, previous);
                }
            }

            public TradeCommit TryCommit(TradePost post)
            {
                lock (gate)
                {
                    var order = post.Receipt;
                    if (Fail) return TradeCommit.Failed;
                    if (receipts.ContainsKey(order.OrderId) || Revision != order.Quote.Revision)
                        return TradeCommit.Conflict;
                    var verified = Market.Prepare(Read(order.OrderId), order.OrderId, order.Quote, out var next);
                    if (verified.Status != Ready || next == null) return TradeCommit.Failed;
                    Captain.Money = next.MoneyAfter;
                    Cash = next.MerchantAfter;
                    Treasury = next.TreasuryAfter;
                    Ship.Hull = next.HullAfter;
                    if (next.CargoAfter.HasValue)
                    {
                        string item = order.Quote.ItemId;
                        Stock[item] = next.StockAfter.Value;
                        if (next.CargoAfter == 0) Ship.Cargo.Remove(item);
                        else Ship.Cargo[item] = next.CargoAfter.Value;
                    }
                    Revision = order.Revision;
                    receipts.Add(order.OrderId, order);
                    Last = next;
                    return TradeCommit.Committed;
                }
            }
        }

        private Host host;
        private Market market;

        [SetUp]
        public void Begin()
        {
            host = new Host();
            market = new Market(host);
        }

        private TradeQuote Ask(TradeSide side, string item, int count)
        {
            var result = market.Quote(side, item, count);
            Assert.AreEqual(Ready, result.Status);
            return result.Quote;
        }

        [Test]
        public void Market_QuotesAndCatalogueAreImmutable()
        {
            Assert.AreEqual(10, Goods.Data.Count);
            Assert.AreEqual(PlayerState.StartingPortId, Goods.Town);
            Assert.Throws<NotSupportedException>(() => ((IDictionary<string, TradeGood>)Goods.Data).Remove("sugar"));
            Assert.IsTrue(typeof(TradeQuote).GetProperties().All(p => !p.CanWrite));
            var context = host.Read(null);
            var quote = Ask(Buy, "sugar", 1);
            host.Stock["sugar"] = 0;
            host.Ship.Cargo["sugar"] = 1;
            Assert.AreEqual(42, context.Port.Stock["sugar"]);
            Assert.IsEmpty(context.Hold.Cargo);
            Assert.AreEqual(12, quote.Gross);
            Assert.IsNull(host.Last);
        }

        [Test]
        public void Market_AllStockLevelsMatchIndependentRounding()
        {
            int tested = 0;
            foreach (string port in new[] { Goods.Town, Goods.Village })
            {
                host.Port = port;
                host.Tariff = port == Goods.Town ? 500 : 250;
                foreach (var entry in Goods.Data)
                {
                    int initial = port == Goods.Town ? entry.Value.TownStock : entry.Value.VillageStock;
                    decimal ask = 0, bid = 0;
                    for (int n = 1; n <= initial; ++n)
                    {
                        var factor = Math.Max(.65m, Math.Min(1.55m, 1m + (24 - initial + n - 1) * .018m));
                        ask += decimal.Ceiling(entry.Value.Price * factor * 1.05m);
                        bid += decimal.Floor(entry.Value.Price * factor * .95m);
                        host.Stock[entry.Key] = initial;
                        var buy = Ask(Buy, entry.Key, n);
                        host.Stock[entry.Key] -= n;
                        var sell = Ask(Sell, entry.Key, n);
                        Assert.AreEqual((long)ask, buy.Gross);
                        Assert.AreEqual((long)bid, sell.Gross);
                        Assert.AreEqual((long)decimal.Ceiling(ask * host.Tariff / 10000), buy.Tax);
                        Assert.AreEqual((long)decimal.Ceiling(bid * host.Tariff / 10000), sell.Tax);
                        Assert.LessOrEqual(buy.Delta + sell.Delta, 0);
                        ++tested;
                    }
                }
            }
            Assert.AreEqual(488, tested);
        }

        [Test]
        public void Market_BothSidesConserveMoneyAndPackages()
        {
            var q = Ask(Buy, "sugar", 10);
            Assert.AreEqual(132, q.Gross);
            Assert.AreEqual(7, q.Tax);
            Assert.AreEqual(Applied, market.Execute("out", q).Status);
            Assert.AreEqual(361, host.Captain.Money);
            Assert.AreEqual(180, host.Last.KilogramsAfter);
            Assert.AreEqual(10, host.Last.SlotsAfter);
            Assert.AreEqual(42, host.Stock["sugar"] + host.Ship.Cargo["sugar"]);
            Assert.AreEqual(6500, host.Captain.Money + host.Cash + host.Treasury);
            Assert.AreEqual(Applied, market.Execute("back", Ask(Sell, "sugar", 10)).Status);
            Assert.AreEqual(6500, host.Captain.Money + host.Cash + host.Treasury);
            Assert.Less(host.Captain.Money, 500);
            Assert.AreEqual(42, host.Stock["sugar"]);
            Assert.IsEmpty(host.Ship.Cargo);
        }

        [Test]
        public void Market_RejectsInvalidAndUnreachableRequests()
        {
            foreach (int count in new[] { int.MinValue, -1, 0, 97, int.MaxValue })
                Assert.AreEqual(Invalid, market.Quote(Buy, "rum", count).Status);
            Assert.AreEqual(Invalid, market.Quote((TradeSide)5, "rum", 1).Status);
            Assert.AreEqual(Invalid, market.Quote(Buy, "unknown", 1).Status);
            var q = Ask(Buy, "sugar", 1);
            foreach (string id in new[] { null, "", "a b", "a\0b", new string('X', 65) })
                Assert.AreEqual(Invalid, market.Execute(id, q).Status);
            host.Port = "reef_islet";
            Assert.AreEqual(Unavailable, market.Quote(Buy, "sugar", 1).Status);
            host.Port = Goods.Village;
            Assert.AreEqual(Unavailable, market.Execute("1", q).Status);
            host.Port = Goods.Town;
            host.Reachable = false;
            Assert.AreEqual(Unavailable, market.Execute("1", q).Status);
            host.Reachable = true;
            host.World = "other";
            Assert.AreEqual(Unavailable, market.Execute("1", q).Status);
            Assert.IsNull(host.Last);
        }

        [Test]
        public void Market_RejectsInvalidPolicyStockAndCargo()
        {
            host.Tariff = -1;
            Assert.AreEqual(InvalidContext, market.Quote(Buy, "sugar", 1).Status);
            host.Tariff = 0;
            host.Event = 15001;
            Assert.AreEqual(InvalidContext, market.Quote(Buy, "sugar", 1).Status);
            host.Event = 10000;
            host.Stock["sugar"] = -1;
            Assert.AreEqual(InvalidContext, market.Quote(Buy, "sugar", 1).Status);
            host.Stock["sugar"] = 1;
            host.Ship.Cargo["rum"] = -3;
            Assert.AreEqual(InvalidContext, market.Execute("bad", Ask(Buy, "sugar", 1)).Status);
            Assert.IsNull(host.Last);
        }

        [Test]
        public void Market_AvailabilityAndBothWalletsAreRequired()
        {
            Assert.AreEqual(NoStock, market.Quote(Buy, "rum", 39).Status);
            Assert.AreEqual(PortFull, market.Quote(Sell, "sugar", 55).Status);
            Assert.AreEqual(Unaffordable, market.Execute("1", Ask(Buy, "silk", 10)).Status);
            Assert.AreEqual(CargoMissing, market.Execute("2", Ask(Sell, "rum", 1)).Status);
            host.Cash = 0;
            host.Ship.Cargo["rum"] = 1;
            Assert.AreEqual(NoBuyerFunds, market.Execute("3", Ask(Sell, "rum", 1)).Status);
            Assert.AreEqual(500, host.Captain.Money);
            Assert.AreEqual(1, host.Ship.Cargo["rum"]);
            Assert.IsNull(host.Last);
        }

        [Test]
        public void Market_CapacityAndWeightUseTheWholeHold()
        {
            host.Stock["timber"] = 44;
            host.MaxKg = 719;
            var q = Ask(Buy, "timber", 20);
            Assert.AreEqual(Capacity, market.Execute("max", q).Status);
            host.MaxKg = 720;
            Assert.AreEqual(Applied, market.Execute("max", q).Status);
            Assert.AreEqual(40, host.Last.SlotsAfter);
            Assert.AreEqual(720, host.Last.KilogramsAfter);
            host.MaxKg = 800;
            Assert.AreEqual(Capacity, market.Execute("extra", Ask(Buy, "herbs", 1)).Status);
            Assert.AreEqual(Applied, market.Execute("unload", Ask(Sell, "timber", 1)).Status);
            Assert.AreEqual(Applied, market.Execute("fill", Ask(Buy, "herbs", 2)).Status);
            Assert.AreEqual(40, host.Last.SlotsAfter);
            Assert.AreEqual(696, host.Last.KilogramsAfter);
        }

        [Test]
        public void Market_ExpiryClockAndDayCursor()
        {
            var q = Ask(Buy, "sugar", 1);
            host.Tick = 749;
            Assert.AreEqual(Applied, market.Execute("ok", q).Status);
            q = Ask(Buy, "sugar", 1);
            host.Tick = 748;
            Assert.AreEqual(InvalidClock, market.Execute("past", q).Status);
            host.Tick = 1499;
            Assert.AreEqual(Expired, market.Execute("expired", q).Status);
            host.Day = 1;
            Assert.AreEqual(InvalidClock, market.Quote(Buy, "sugar", 1).Status);
            host.Cursor = 1;
            Assert.AreEqual(Ready, market.Quote(Buy, "sugar", 1).Status);
            Assert.AreEqual(2, Goods.SupplyDelta(Goods.Town, "sugar", 34, 0, 1));
            Assert.AreEqual(0, Goods.SupplyDelta(Goods.Town, "sugar", 36, 1, 1));
            Assert.AreEqual(4, Goods.SupplyDelta(Goods.Town, "sugar", 36, 1, 3));
            Assert.AreEqual(-10, Goods.SupplyDelta(Goods.Village, "sugar", 20, 0, long.MaxValue));
            Assert.Throws<ArgumentOutOfRangeException>(() => Goods.SupplyDelta(Goods.Town, "sugar", 36, 2, 1));
        }

        [Test]
        public void Market_ChangedTermsRequireFreshOffer()
        {
            var q = Ask(Buy, "sugar", 1);
            host.Event = 15000;
            Assert.AreEqual(Mismatch, market.Execute("changed", q).Status);
            ++host.Revision;
            Assert.AreEqual(Stale, market.Execute("stale", q).Status);
            Assert.AreEqual(18, Ask(Buy, "sugar", 1).Gross);
            host.Event = 10000;
            foreach (var altered in new[] { (13L, 1L, -13L), (12L, 0L, -13L), (12L, 1L, -10L) })
            {
                var forged = new TradeQuote(host.Read(null), Buy, "sugar", 1,
                    altered.Item1, altered.Item2, altered.Item3);
                Assert.AreEqual(Mismatch, market.Execute("altered", forged).Status);
            }
            Assert.IsNull(host.Last);
        }

        [Test]
        public void Market_RepairsRespectPortCostAndDamage()
        {
            host.Ship.Hull -= 8;
            host.Port = Goods.Village;
            Assert.AreEqual(Unavailable, market.Quote(Repair, "hull", 8).Status);
            host.Port = Goods.Town;
            Assert.AreEqual(RepairLimit, market.Execute("too", Ask(Repair, "hull", 9)).Status);
            Assert.AreEqual(Applied, market.Execute("ok", Ask(Repair, "hull", 8)).Status);
            Assert.AreEqual(474, host.Captain.Money);
            Assert.AreEqual(host.Ship.HullMax, host.Ship.Hull);
            Assert.AreEqual(2, host.Treasury);
            Assert.IsNull(host.Last.StockAfter);
            Assert.IsNull(host.Last.CargoAfter);
        }

        [Test]
        public void Market_OrderIdentityIsStructuralAndSurvivesExpiry()
        {
            var q = Ask(Buy, "rum", 2);
            var copy = Ask(Buy, "rum", 2);
            var changed = Ask(Buy, "rum", 1);
            var first = market.Execute("order", q);
            Assert.AreEqual(Applied, first.Status);
            host.Tick = 3000;
            var repeated = market.Execute("order", copy);
            Assert.AreEqual(Replay, repeated.Status);
            Assert.AreSame(first.Receipt, repeated.Receipt);
            Assert.AreEqual(Conflict, market.Execute("order", changed).Status);
            Assert.AreEqual(2, host.Ship.Cargo["rum"]);
            Assert.AreEqual(2, host.Revision);
            Assert.AreEqual(Expired, market.Execute("new", q).Status);
        }

        [Test]
        public void Market_TwoCallersCannotOversellOrDoubleCharge()
        {
            host.Stock["sugar"] = 1;
            var q = Ask(Buy, "sugar", 1);
            var pending = Enumerable.Range(0, 16).Select(i => Task.Run(() =>
                new Market(host).Execute("duplicate", q))).ToArray();
            Assert.IsTrue(Task.WaitAll(pending, 10000));
            Assert.AreEqual(1, pending.Count(t => t.Result.Status == Applied));
            Assert.AreEqual(15, pending.Count(t => t.Result.Status == Replay));
            Assert.AreEqual(Stale, market.Execute("other", q).Status);
            Assert.AreEqual(1, host.Ship.Cargo["sugar"]);
            Assert.AreEqual(0, host.Stock["sugar"]);
            Assert.AreEqual(6500, host.Captain.Money + host.Cash + host.Treasury);
        }

        [Test]
        public void Market_OverflowDoesNotPublish()
        {
            host.Tick = long.MaxValue;
            Assert.AreEqual(Overflow, market.Quote(Buy, "sugar", 1).Status);
            host.Tick = 0;
            host.Cash = long.MaxValue;
            Assert.AreEqual(Overflow, market.Execute("cash", Ask(Buy, "sugar", 1)).Status);
            host.Cash = 6000;
            host.Treasury = long.MaxValue;
            Assert.AreEqual(Overflow, market.Execute("tax", Ask(Buy, "sugar", 1)).Status);
            host.Treasury = 0;
            host.Ship.Cargo["sugar"] = 1;
            host.Captain.Money = int.MaxValue;
            Assert.AreEqual(Overflow, market.Execute("credit", Ask(Sell, "sugar", 1)).Status);
            host.Revision = long.MaxValue;
            Assert.AreEqual(Overflow, market.Execute("revision", Ask(Buy, "sugar", 1)).Status);
            Assert.IsNull(host.Last);
        }

        [Test]
        public void Market_CandidateAndStorageFailureAreSideEffectFree()
        {
            var q = Ask(Buy, "sugar", 1);
            Assert.AreEqual(Ready, Market.Prepare(host.Read(null), "store", q, out var post).Status);
            Assert.AreEqual(487, post.MoneyAfter);
            Assert.AreEqual(41, post.StockAfter);
            Assert.IsNull(host.Last);
            host.Fail = true;
            var denied = market.Execute("store", q);
            Assert.AreEqual(SaveFailed, denied.Status);
            Assert.IsNull(denied.Receipt);
            Assert.AreEqual(500, host.Captain.Money);
            Assert.AreEqual(42, host.Stock["sugar"]);
            Assert.IsEmpty(host.Ship.Cargo);
            Assert.AreEqual(1, host.Revision);
            host.Fail = false;
            Assert.AreEqual(Applied, market.Execute("store", q).Status);
        }
    }
}
