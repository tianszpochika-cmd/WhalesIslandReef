using System;
using NUnit.Framework;
using Whalebone.Systems.Economy;

namespace Economy.Tests
{
    public sealed class ShipyardEstimateTests
    {
        [TestCase(0, 60, 225)]
        [TestCase(19, 60, 225)]
        [TestCase(20, 60, 222)]
        [TestCase(20, 30, 111)]
        [TestCase(20, 29, 107)]
        [TestCase(700, 60, 120)]
        [TestCase(int.MaxValue, 60, 120)]
        [TestCase(0, 0, 0)]
        public void Estimate_AllowanceUsesAgeAndCondition(int days, int hull, int allowance)
        {
            var offer = ShipyardEstimate.Exchange(500, 300, days, hull, 60, 3000);
            Assert.AreEqual(allowance, offer.Allowance);
            Assert.AreEqual(3000 - allowance, offer.Due);
            Assert.AreEqual(500 - offer.Due, offer.ProjectedBalance);
            Assert.IsFalse(offer.Affordable);
        }

        [Test]
        public void Estimate_ShortfallChangeAndNoProfitableReturn()
        {
            var exact = ShipyardEstimate.Exchange(2775, 300, 0, 60, 60, 3000);
            Assert.IsTrue(exact.Affordable);
            Assert.AreEqual(0, exact.ProjectedBalance);
            Assert.IsFalse(ShipyardEstimate.Exchange(2774, 300, 0, 60, 60, 3000).Affordable);
            var reverse = ShipyardEstimate.Exchange(0, 3000, 0, 150, 150, 300);
            Assert.AreEqual(-1950, reverse.Due);
            Assert.IsTrue(reverse.Affordable);
            Assert.Less(reverse.ProjectedBalance, 2775);
            Assert.IsFalse(ShipyardEstimate.Exchange(int.MaxValue, 3000, 0, 150, 150, 300).Affordable);
        }

        [Test]
        public void Estimate_RefitRoundsUpAndCannotCreateChange()
        {
            Assert.AreEqual(36, ShipyardEstimate.Refit(500, 300).Due);
            Assert.AreEqual(361, ShipyardEstimate.Refit(500, 3001).Due);
            Assert.AreEqual(0, ShipyardEstimate.Refit(500, 3000).Allowance);
            Assert.IsFalse(ShipyardEstimate.Refit(0, 3000).Affordable);
            Assert.AreEqual(257698038, ShipyardEstimate.Refit(int.MaxValue, int.MaxValue).Charge);
            Assert.AreEqual(1610612735, ShipyardEstimate.Exchange(1, int.MaxValue, 0, int.MaxValue,
                int.MaxValue, 1).Allowance);
        }

        [Test]
        public void Estimate_InvalidInputsAreRefused()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => ShipyardEstimate.Refit(0, -1));
            Assert.Throws<ArgumentOutOfRangeException>(() => ShipyardEstimate.Exchange(-1, 300, 0, 5, 60, 100));
            Assert.Throws<ArgumentOutOfRangeException>(() => ShipyardEstimate.Exchange(100, 300, -1, 5, 60, 100));
            Assert.Throws<ArgumentOutOfRangeException>(() => ShipyardEstimate.Exchange(100, 300, 0, 61, 60, 100));
            Assert.Throws<ArgumentOutOfRangeException>(() => ShipyardEstimate.Exchange(100, 300, 0, 0, 0, 100));
        }
    }
}
