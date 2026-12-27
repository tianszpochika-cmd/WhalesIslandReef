using System;
using NUnit.Framework;
using Whalebone.Systems.Navigation;

namespace Navigation.Tests
{
    public sealed class ShipyardPlanTests
    {
        private static readonly HullDesign Small = HullDesign.Find("small_fishing");
        private static readonly HullDesign Sloop = HullDesign.Find("sloop");

        private static YardVisit Visit(int slots = 10, int crew = 2, int guns = 0, double width = 9,
            double depth = 5, bool allowed = true, bool underway = false, string site = "santa_margarita")
            => new YardVisit(site, allowed, underway, slots, crew, guns, 40, width, depth);

        [Test]
        public void Yard_AssessesFreshHullWithoutApplyingATransfer()
        {
            var old = new HullSurvey(Small, 42, 180);
            var site = Visit();
            Assert.AreEqual(YardStatus.Ready, ShipyardPlan.Replace(site, old, "sloop", out var plan));
            Assert.IsTrue(plan.Exchange);
            Assert.AreSame(old, plan.Before);
            Assert.AreSame(Sloop, plan.After.Design);
            Assert.AreEqual(150, plan.After.Hull);
            Assert.AreEqual(180, plan.After.CargoKg);
            Assert.AreEqual(10, site.Slots);
            Assert.AreEqual(2, site.Crew);
            Assert.AreEqual(42, old.Hull);
            Assert.AreEqual(40, old.Slots);
            Assert.AreEqual(4, old.Design.CrewLimit);
        }

        [Test]
        public void Yard_RejectsMissingAuthorityOrInsufficientClearance()
        {
            var old = new HullSurvey(Small, 60, 180);
            Reject(Visit(allowed: false), YardStatus.NoAccess);
            Reject(Visit(site: "cove_village"), YardStatus.NoAccess);
            Reject(Visit(underway: true), YardStatus.PassageOpen);
            Reject(Visit(slots: 41), YardStatus.InvalidManifest);
            Reject(Visit(crew: 5), YardStatus.InvalidManifest);
            Reject(Visit(guns: 1), YardStatus.InvalidManifest);
            Reject(Visit(width: 4.19), YardStatus.BerthSize);
            Reject(Visit(depth: 1.6), YardStatus.Shallow);
            Reject(Visit(depth: double.NaN), YardStatus.Invalid);
            Reject(Visit(width: double.PositiveInfinity), YardStatus.Invalid);
            Assert.AreEqual(YardStatus.Invalid, ShipyardPlan.Replace(Visit(), old, "unknown", out _));
            Assert.AreEqual(YardStatus.SameDesign, ShipyardPlan.Replace(Visit(), old, Small.Id, out _));

            void Reject(YardVisit site, YardStatus expected)
            {
                Assert.AreEqual(expected, ShipyardPlan.Replace(site, old, "sloop", out var plan));
                Assert.IsNull(plan);
            }
        }

        [Test]
        public void Yard_DowngradeCannotDismissCrewOrDiscardCargoAndGuns()
        {
            var current = new HullSurvey(Sloop, 140, 180);
            Assert.AreEqual(YardStatus.Crew, ShipyardPlan.Replace(Visit(crew: 5), current, Small.Id, out _));
            Assert.AreEqual(YardStatus.Guns, ShipyardPlan.Replace(Visit(guns: 1), current, Small.Id, out _));
            Assert.AreEqual(YardStatus.CargoSlots, ShipyardPlan.Replace(Visit(slots: 41), current, Small.Id, out _));
            Assert.AreEqual(YardStatus.CargoWeight, ShipyardPlan.Replace(Visit(slots: 40),
                new HullSurvey(Sloop, 140, 1256), Small.Id, out _));
            var wet = new HullSurvey(Sloop, 30, 180, 50, 1);
            Assert.AreEqual(YardStatus.Flooded, ShipyardPlan.Replace(Visit(), wet, Small.Id, out _));
            Assert.AreEqual(YardStatus.Sunk, ShipyardPlan.Replace(Visit(), wet.AdvanceFlood(900), Small.Id, out _));
            Assert.AreEqual(YardStatus.Ready, ShipyardPlan.Replace(Visit(crew: 4), current, Small.Id, out _));
        }

        [Test]
        public void Yard_OneRefitCannotIncreaseSmallBoatCargoOrRepairHull()
        {
            var old = new HullSurvey(Small, 50, 180);
            Assert.AreEqual(YardStatus.RefitUnavailable, ShipyardPlan.Refit(Visit(), old, TrialRefit.CargoRacks, out _));
            Assert.AreEqual(YardStatus.RefitUnavailable, ShipyardPlan.Refit(Visit(), old, (TrialRefit)99, out _));
            Assert.AreEqual(YardStatus.Ready, ShipyardPlan.Refit(Visit(), old, TrialRefit.BilgePump, out var pump));
            Assert.AreEqual(old.Slots, pump.After.Slots);
            Assert.AreEqual(old.Hull, pump.After.Hull);
            Assert.AreEqual(YardStatus.RefitUnavailable, ShipyardPlan.Refit(Visit(), pump.After, TrialRefit.BilgePump, out _));
            var bigger = new HullSurvey(Sloop, 105, 180);
            Assert.AreEqual(YardStatus.Ready, ShipyardPlan.Refit(Visit(), bigger, TrialRefit.CargoRacks, out var racks));
            Assert.IsFalse(racks.Exchange);
            Assert.AreEqual(132, racks.After.Slots);
            Assert.AreEqual(120, bigger.Slots);
            Assert.AreEqual(105, racks.After.Hull);
            Assert.AreEqual(9000, racks.After.Design.CargoLimitKg);
            Assert.AreEqual(YardStatus.Ready, ShipyardPlan.Refit(Visit(), bigger, TrialRefit.Sailcloth, out var canvas));
            Assert.AreEqual(108, canvas.After.SailArea, 1e-12);
        }
    }
}
