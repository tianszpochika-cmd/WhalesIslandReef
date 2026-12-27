using System;
using System.Collections.Generic;
using NUnit.Framework;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;

namespace Navigation.Tests
{
    public sealed class LiveRefitTests
    {
        private const string Small = "small_fishing", Sloop = "sloop";
        private const TrialRefit None = TrialRefit.None, Pump = TrialRefit.BilgePump,
            Canvas = TrialRefit.Sailcloth, Racks = TrialRefit.CargoRacks;
        private readonly SeaSampler flat = new SeaSampler(false);

        private static YardVisit Visit(int slots = 10, bool allowed = true, bool sailing = false) =>
            new YardVisit(IslandChart.Town.Id, allowed, sailing, slots, 1, 0, 30, 8, 3);

        [TestCase(Small, Pump, "hull")]
        [TestCase(Sloop, Pump, "hull")]
        [TestCase(Sloop, Racks, "cargoRacks")]
        [TestCase(Sloop, Canvas, "sail")]
        public void Upgrade_DecodesOnlyOneAndDoesNotRewriteOldKeys(string type, TrialRefit value, string key)
        {
            var empty = new Dictionary<string, int>();
            Assert.AreEqual(None, RefitRules.Decode(type, empty));
            Assert.IsEmpty(RefitRules.With(type, empty, None));
            var old = new Dictionary<string, int> { ["hull"] = 0, ["sail"] = 0, ["future"] = 0 };
            var next = RefitRules.With(type, old, value);
            Assert.AreEqual(1, next[key]);
            Assert.AreEqual(value, RefitRules.Decode(type, next));
            Assert.AreEqual(None, RefitRules.Decode(type, old));
            CollectionAssert.AreEquivalent(old, RefitRules.With(type, next, None));
            Assert.AreEqual(1, next[key]);
            Assert.AreEqual(0, next["future"]);
        }

        [Test]
        public void Upgrade_InvalidStateCannotBeLaunderedByRemovingAnItem()
        {
            foreach (var bad in new[]
            {
                new Dictionary<string,int> { ["hull"] = 1, ["sail"] = 1 },
                new Dictionary<string,int> { ["cargoRacks"] = -1 },
                new Dictionary<string,int> { ["sail"] = 2 },
                new Dictionary<string,int> { ["hull"] = 1, ["cargoRacks"] = 1 },
                new Dictionary<string,int> { ["future"] = 1 }
            })
            {
                Assert.Throws<InvalidOperationException>(() => RefitRules.Decode(Sloop, bad));
                Assert.Throws<InvalidOperationException>(() => RefitRules.With(Sloop, bad, None));
            }
            Assert.Throws<InvalidOperationException>(() => RefitRules.Slots(Small, Racks));
            Assert.Throws<InvalidOperationException>(() => RefitRules.SailArea(Small, Canvas));
            Assert.Throws<InvalidOperationException>(() => RefitRules.Pump("schooner", Pump));
            Assert.Throws<InvalidOperationException>(() => RefitRules.Pump(Sloop, (TrialRefit)99));
            var boat = FishingBoat.AtBerth(IslandChart.Town, Small);
            boat.ApplyRefit(Pump);
            Assert.Throws<InvalidOperationException>(() => boat.ApplyRefit(Canvas));
            Assert.AreEqual(Pump, boat.Fitted);
        }

        [Test]
        public void Plan_RejectsASecondFittingAndKeepsPortAndDamageChecksOnRemoval()
        {
            var design = HullDesign.Find(Sloop);
            var current = new HullSurvey(design, 120, 2160);
            Assert.AreEqual(YardStatus.Ready, RefitRules.Plan(Visit(120), current, Racks, out var fitted));
            Assert.AreEqual(132, fitted.Slots);
            Assert.AreEqual(120, current.Slots);
            Assert.AreEqual(YardStatus.RefitUnavailable, RefitRules.Plan(Visit(), fitted, Canvas, out _));
            Assert.AreEqual(YardStatus.NoAccess, RefitRules.Plan(Visit(120, false), fitted, None, out _));
            Assert.AreEqual(YardStatus.PassageOpen, RefitRules.Plan(Visit(120, true, true), fitted, None, out _));
            var extra = new HullSurvey(design, 120, 2178, refit: Racks);
            Assert.AreEqual(YardStatus.CargoSlots, RefitRules.Plan(Visit(121), extra, None, out var rejected));
            Assert.IsNull(rejected);
            Assert.AreEqual(YardStatus.Ready, RefitRules.Plan(Visit(120), fitted, None, out var removed));
            Assert.AreEqual(None, removed.Refit);
            Assert.AreEqual(120, removed.Slots);
            Assert.AreEqual(fitted.Hull, removed.Hull);
            Assert.AreEqual(fitted.Draft, removed.Draft);
            Assert.AreEqual(YardStatus.RefitUnavailable, RefitRules.Plan(Visit(), removed, None, out _));
            Assert.AreEqual(YardStatus.RefitUnavailable, RefitRules.Plan(Visit(), fitted.Damage(46, 1), None, out _));
            var wet = new HullSurvey(design, 120, 2160, 10, 1, Racks);
            Assert.AreEqual(YardStatus.Flooded, RefitRules.Plan(Visit(120), wet, None, out _));
        }

        [Test]
        public void Racks_AuthorizeExtraSlotsOnlyOnFittedShipIncludingSalvage()
        {
            var boat = FishingBoat.AtBerth(IslandChart.Town, Sloop, 2160);
            boat.ApplyRefit(Racks);
            var items = new Dictionary<string, int> { ["sugar"] = 120 };
            var hold = VesselLoading.Describe("boat", 132, 150, 150, items, Sloop, Racks);
            Assert.AreEqual(9000, hold.MaxKilograms);
            Assert.IsFalse(boat.SetCargoMass(9001));
            var context = new TradeContext("world", "captain", 1, 0, 0, true, 500, hold, MarketRulesV1.StartingPort(true));
            var quote = Market.PriceAt(context, TradeSide.Buy, "sugar", 12);
            Assert.AreEqual(TradeStatus.Ready, Market.Prepare(context, "purchase", quote.Quote, out var post).Status);
            var candidate = new VesselLoading(boat, post, items, 150, 150);
            Assert.AreEqual(132, candidate.Cargo["sugar"]);
            Assert.AreEqual(2376, candidate.Snapshot.CargoMass);
            Assert.AreEqual(2160, boat.CargoMass);
            Assert.AreEqual(120, items["sugar"]);
            VesselLoading.CheckMass(candidate.Cargo, 132, candidate.Snapshot, refit: Racks);
            Assert.Throws<InvalidOperationException>(() => VesselLoading.CheckMass(candidate.Cargo, 132, candidate.Snapshot));
            Assert.Throws<InvalidOperationException>(() => VesselLoading.Describe("boat", 120, 150, 150, items, Sloop, Racks));
            var lot = new DriftLot("lot", 0, 290, 5520, new Dictionary<string, int> { ["sugar"] = 12 });
            Assert.IsTrue(HullRules.Fits(Sloop, 150, items, lot, Racks));
            Assert.IsFalse(HullRules.Fits(Sloop, 150, items, lot));
            Assert.IsFalse(HullRules.Fits(Sloop, 150, candidate.Cargo, lot, Racks));
            Assert.AreEqual(2376, new VesselLoading(boat, 150, candidate.Cargo).Snapshot.CargoMass);
            boat.ApplyRefit(None);
            Assert.Throws<InvalidOperationException>(() => new VesselLoading(boat, 150, candidate.Cargo));
            Assert.Throws<InvalidOperationException>(() => new VesselLoading(boat, post, items, 150, 150));
        }

        [TestCase(true, HullNotice.Recovered)]
        [TestCase(false, HullNotice.Interrupted)]
        public void Racks_SalvageRechecksCapacityWhenTheWorkCompletes(bool retain, HullNotice expected)
        {
            var boat = FishingBoat.AtBerth(IslandChart.Town, Sloop, 2160);
            var items = new Dictionary<string, int> { ["sugar"] = 120 };
            var state = new HullCondition();
            var lot = new DriftLot("sugar-lost", 1, 290, 5520, new Dictionary<string, int> { ["sugar"] = 12 });
            state.Debris.Add(lot);
            boat.Step(Wind(1), flat);
            Assert.IsNull(HullRules.Order(state, boat, 150, items, HullWork.Salvage));
            boat.ApplyRefit(Racks);
            var job = HullRules.Order(state, boat, 150, items, HullWork.Salvage);
            Assert.AreEqual(201, job.Condition.Finish);
            var pending = job.Condition;
            for (int i = 2; i <= 200; i++)
            {
                boat.Step(Wind(i), flat);
                pending = HullRules.Step(pending, boat, 150, items)?.Condition ?? pending;
            }
            // 只模拟完成时发现上游装载许可已变，不表示允许工作中拆除改装。
            if (!retain) boat.ApplyRefit(None);
            boat.Step(Wind(201), flat);
            var result = HullRules.Step(pending, boat, 150, items);
            Assert.AreEqual(expected, result.Notice);
            Assert.AreEqual(retain ? 0 : 1, result.Condition.Debris.Count);
            if (retain) Assert.AreEqual(132, result.Cargo["sugar"]);
            else Assert.IsNull(result.Cargo);
            Assert.AreEqual(120, items["sugar"]);
            Assert.AreEqual(1, state.Debris.Count);
        }

        private static WeatherFrame Wind(int tick) => new WeatherFrame(0, tick, WeatherKind.Clear, 90, 8, 0, 12000, 0);

        private HullChange Advance(FishingBoat boat, HullCondition state, int tick, int hull)
        {
            if (boat.Step(Wind(tick), flat) != VesselStepResult.Anchored) Assert.Fail("unexpected motion");
            return HullRules.Step(state, boat, hull, new Dictionary<string, int>());
        }

        [TestCase(Small, 60, 7)]
        [TestCase(Sloop, 150, 18)]
        public void Pump_NetRateAndDryingOnTheOriginalClock(string type, int max, int rate)
        {
            var boat = FishingBoat.AtBerth(IslandChart.Town, type);
            boat.ApplyRefit(Pump);
            var state = new HullCondition { Side = 1 };
            Assert.AreEqual(rate, RefitRules.Pump(type, Pump));
            Assert.AreEqual(max - rate, state.Inflow(max, 0, Pump));
            Assert.IsNull(Advance(boat, state, 49, 0));
            state = Advance(boat, state, 50, 0).Condition;
            Assert.AreEqual(max - rate, state.Flood);
            var job = HullRules.Order(state, boat, 0, null, HullWork.Patch);
            Assert.AreEqual(350, job.Condition.Finish);
            state = job.Condition;
            for (int i = 51; i < 350; i++) state = Advance(boat, state, i, 0)?.Condition ?? state;
            Assert.AreEqual(6 * (max - rate), state.Flood);
            var finish = Advance(boat, state, 350, 0);
            Assert.AreEqual(HullNotice.Patched, finish.Notice);
            Assert.AreEqual(state.Flood - rate, finish.Condition.Flood);
            Assert.IsTrue(finish.Condition.Patched);
            state = finish.Condition;
            for (int i = 351; i <= 400; i++) state = Advance(boat, state, i, 0)?.Condition ?? state;
            Assert.AreEqual(6 * (max - rate) - 2 * rate, state.Flood);
        }

        [TestCase(Small, 60, 27)]
        [TestCase(Sloop, 150, 66)]
        public void Pump_BalancedOrSmallerLeakStillNeedsPatch(string type, int maximum, int hull)
        {
            var boat = FishingBoat.AtBerth(IslandChart.Town, type);
            boat.ApplyRefit(Pump);
            var state = new HullCondition { Side = 1 };
            Assert.AreEqual(0, state.Inflow(maximum, hull, Pump));
            Assert.IsTrue(state.Unsafe(maximum, hull));
            Assert.IsTrue(state.HasBreach(maximum, hull));
            Assert.IsNull(Advance(boat, state, 50, hull));
            Assert.IsNotNull(HullRules.Order(state, boat, hull, null, HullWork.Patch));
            state.Flood = 1;
            Assert.IsNull(HullRules.Order(state, boat, hull, null, HullWork.Pump));
        }

        [Test]
        public void Pump_EarlyDryClearsManualWorkBeforeItsNextPulse()
        {
            var boat = FishingBoat.AtBerth(IslandChart.Town, Small);
            boat.ApplyRefit(Pump);
            var state = new HullCondition { Side = 1, Flood = 7, Patched = true };
            Assert.IsNull(Advance(boat, state, 49, 0));
            var job = HullRules.Order(state, boat, 0, null, HullWork.Pump);
            Assert.AreEqual(99, job.Condition.Finish);
            var change = Advance(boat, job.Condition, 50, 0);
            Assert.AreEqual(HullNotice.Dry, change.Notice);
            Assert.IsTrue(change.Record);
            Assert.AreEqual(0, change.Condition.Flood);
            Assert.AreEqual(HullWork.None, change.Condition.Job);
            Assert.AreEqual(0, change.Condition.Finish);
            Assert.IsFalse(change.Condition.Unsafe(60, 0));
        }

        [Test]
        public void Canvas_RebindMatchesTrialAndNeverExtendsThePhysicalSnapshot()
        {
            var live = FishingBoat.AtBerth(IslandChart.Town, Sloop, 180);
            var plain = FishingBoat.Restore(live.ExportSnapshot());
            var survey = new HullSurvey(HullDesign.Find(Sloop), 150, 180, refit: Canvas);
            var expected = new VesselTrial(survey, live.X, live.Z, live.Heading);
            var trial = new FishingBoat(0, 0, 90, survey);
            Assert.Throws<InvalidOperationException>(() => trial.ApplyRefit(None));
            Assert.AreEqual(108, RefitRules.SailArea(Sloop, Canvas), 1e-10);
            live.ApplyRefit(Canvas);
            foreach (var boat in new[] { live, plain })
            {
                boat.AssignHelm(HelmSource.Player);
                boat.Command(HelmSource.Player, VesselCommand.WeighAnchor);
                boat.Command(HelmSource.Player, VesselCommand.Sail, 1);
            }
            expected.Command(VesselCommand.WeighAnchor);
            expected.Command(VesselCommand.Sail, 1);
            for (int i = 0; i < 3000; i++)
            {
                var frame = Wind(i);
                plain.Step(frame, flat);
                if (expected.Step(frame, flat) != live.Step(frame, flat) || live.Speed != expected.Speed ||
                    live.X != expected.X || live.Z != expected.Z || live.Heading != expected.Heading)
                    Assert.Fail("different at " + i);
                if (i != 1500) continue;
                var fields = live.ExportSnapshot().ToFields();
                Assert.AreEqual(22, fields.Count);
                live = FishingBoat.Restore(VesselSnapshot.FromFields(SaveJson.ParseDict(SaveJson.Stringify(fields))));
                Assert.AreEqual(None, live.Fitted);
                live.ApplyRefit(Canvas);
                CollectionAssert.AreEquivalent(fields, live.ExportSnapshot().ToFields());
            }
            Assert.Greater(live.Speed, plain.Speed);
            Assert.AreEqual(live.Draft, plain.Draft);
        }
    }
}
