using System.Collections.Generic;
using NUnit.Framework;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Economy;

namespace Save.Tests
{
    public sealed class PortAccessTests
    {
        [Test]
        public void Port_ExactMooringLimits()
        {
            Assert.IsTrue(PortAccess.Moored(true, .649, 0, 78.01));
            Assert.IsTrue(PortAccess.Moored(true, 0, -.649, 101.99));
            Assert.IsFalse(PortAccess.Moored(true, 0, .65, 90));
            Assert.IsFalse(PortAccess.Moored(true, .46, .46, 90));
            Assert.IsFalse(PortAccess.Moored(true, 0, 0, 78));
            Assert.IsFalse(PortAccess.Moored(true, 0, 0, 102));
            Assert.IsFalse(PortAccess.Moored(false, 0, 0, 90));
        }

        [Test]
        public void Port_RequiresShoreCounterAndClearView()
        {
            Assert.IsTrue(PortAccess.AtCounter(true, true, true, -1.42, .1, -2.4));
            Assert.IsFalse(PortAccess.AtCounter(false, true, true, 0, 0, -1.5));
            Assert.IsFalse(PortAccess.AtCounter(true, false, true, 0, 0, -1.5));
            Assert.IsFalse(PortAccess.AtCounter(true, true, false, 0, 0, -1.5));
            Assert.IsFalse(PortAccess.AtCounter(true, true, true, 1.43, 0, -1.5));
            Assert.IsFalse(PortAccess.AtCounter(true, true, true, 0, .39, -1.5));
            Assert.IsFalse(PortAccess.AtCounter(true, true, true, 0, 0, -2.41));
            Assert.IsFalse(PortAccess.AtCounter(true, true, true, 0, 0, 1.5));
        }

        [Test]
        public void Port_RejectsNonFiniteCoordinates()
        {
            foreach (double bad in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity })
            {
                Assert.IsFalse(PortAccess.Moored(true, bad, 0, 90));
                Assert.IsFalse(PortAccess.Moored(true, 0, 0, bad));
                Assert.IsFalse(PortAccess.AtCounter(true, true, true, bad, 0, -1.5));
                Assert.IsFalse(PortAccess.AtCounter(true, true, true, 0, bad, -1.5));
                Assert.IsFalse(PortAccess.AtCounter(true, true, true, 0, 0, bad));
            }
        }

        private sealed class Host : ITradeHost
        {
            internal bool Anchored = true;
            internal double Forward = -1.5;
            internal int Commits;
            public TradeContext Read(string orderId)
            {
                var port = MarketBook.Empty().Town;
                var hold = new TradeHold("s", 40, 500, 58, 60, new Dictionary<string, int>());
                bool access = PortAccess.AtCounter(PortAccess.Moored(Anchored, 0, 0, 90), true, true, 0, 0, Forward);
                return new TradeContext("p", "p", 1, 20, 0, access, 500, hold, access ? port : null);
            }
            public TradeCommit TryCommit(TradePost post) { Commits++; return TradeCommit.Committed; }
        }

        [Test]
        public void Port_OnlyAuthorizedOrderCanSettle()
        {
            var host = new Host();
            var trade = new Market(host);
            var q = trade.Quote(TradeSide.Buy, "sugar", 10).Quote;
            Assert.IsNotNull(q);
            host.Forward = 1.5;
            Assert.AreEqual(TradeStatus.Unavailable, trade.Execute("behind", q).Status);
            host.Forward = -1.5;
            host.Anchored = false;
            Assert.AreEqual(TradeStatus.Unavailable, trade.Execute("at-sea", q).Status);
            Assert.AreEqual(0, host.Commits);
            host.Anchored = true;
            Assert.AreEqual(TradeStatus.Applied, trade.Execute("present", q).Status);
            Assert.AreEqual(1, host.Commits);
        }

        [Test]
        public void Port_StockAndLoadProjection()
        {
            var context = new Host().Read(null);
            var quote = Market.PriceAt(context, TradeSide.Buy, "sugar", 10).Quote;
            Assert.AreEqual(TradeStatus.Ready, Market.Prepare(context, "order", quote, out var change).Status);
            Assert.AreEqual(361, change.MoneyAfter);
            Assert.AreEqual(180, change.KilogramsAfter);
            Assert.AreEqual(10, change.SlotsAfter);
            Assert.AreEqual(32, change.StockAfter);
            Assert.AreEqual(42, context.Port.Stock["sugar"]);
            Assert.AreEqual(500, context.Money);
            var hold = new TradeHold("s", 40, 500, 58, 60,
                new Dictionary<string, int> { ["rum"] = 2, ["sugar"] = 10 });
            Assert.IsTrue(hold.TryGetUsage(out int slots, out int kg));
            Assert.AreEqual(14, slots);
            Assert.AreEqual(228, kg);
            var unknown = new TradeHold("s", 40, 500, 58, 60, new Dictionary<string, int> { ["salt"] = 1 });
            Assert.IsFalse(unknown.TryGetUsage(out _, out _));
        }
    }
}
