using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Whalebone.Systems.Crew;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Events;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Survival;

namespace Survival.Tests
{
    /// <summary>游戏状态重放。只使用独立角色、补给和事件夹具，不访问真实存档或经济账本。</summary>
    public sealed class WatchHealthTests
    {
        private const int Day = SupplyRules.FoodInterval;
        private const WeatherModel Coastal = WeatherModel.Coastal;

        private static CrewMember Sailor(float health = 29) => new CrewMember(new CrewSnapshot
        {
            Id = "sailor", Name = "水手", Culture = "spa", Role = "deckhand",
            Health = health, Morale = 50, Fatigue = 35
        });

        private static CrewMember Helper(string role = "medic", float fatigue = 0, bool trained = false)
            => new CrewMember(new CrewSnapshot
            {
                Id = "helper", Name = "帮手", Culture = "eng", Role = role, Fatigue = fatigue,
                TraitIds = trained ? new List<string> { "trait_medic_apprentice" } : new List<string>()
            });

        private static RationRound Meal(SupplyState stores, int day = 1, int seed = 68)
            => stores.InspectRound("world", "ship", seed, Coastal, day * (long)Day);

        private static CampRestView Camp(int day, CampStatus status = CampStatus.Completed, string id = "sailor")
        {
            long tick = day * (long)Day - 100;
            var record = new CampRecord(tick - CampRestRules.DurationTicks, tick, status,
                status == CampStatus.Completed ? 2 : 0, new[] { id }, new[] { "helper", "sailor" }, new[] { "camp_" + day });
            return new CampRestView(record, status, status, tick, null);
        }

        [Test]
        public void Ration_ExpiryPrecedesMealAndCatchIsNotFreshFoodServed()
        {
            var stores = new SupplyState(0, 1, 20, 20);
            Assert.AreEqual(2, stores.Apply(68, Coastal, "grove", SupplyAction.Fruit));
            stores.Apply(68, Coastal, "catch", SupplyAction.Fish);
            stores.Advance(2 * Day);
            var before = stores.ExportStores();
            var first = Meal(stores);
            Assert.AreEqual(1, first.FreshServed);
            Assert.IsTrue(first.FullFresh);
            Assert.AreEqual(1, first.Spoiled);
            var second = Meal(stores, 2);
            Assert.AreEqual(0, second.FreshServed);
            Assert.AreEqual(1, second.Spoiled);
            Assert.AreEqual(0, second.FoodDebt);
            CollectionAssert.AreEquivalent(before, stores.ExportStores());
            Assert.AreEqual(2, stores.History.Count);
        }

        [Test]
        public void Ration_OnlyDirectDebtSettlementCountsFreshCookedFood()
        {
            int seed = 0;
            while (new WeatherClock(seed, Day, Coastal).Current.Rain > 0) seed++;
            var direct = new SupplyState(0, 2, 20, 0);
            direct.Advance(Day);
            MakeMeal(direct, seed);
            var fresh = Meal(direct, seed: seed);
            Assert.AreEqual(2, fresh.FreshServed);
            Assert.AreEqual(0, fresh.FoodDebt);
            var bulk = new SupplyState(0, 2, 20, 0);
            MakeMeal(bulk, 68);
            bulk.Advance(Day);
            Assert.AreEqual(0, Meal(bulk).FreshServed);
            Assert.AreEqual(0, Meal(bulk).FoodDebt);

            void MakeMeal(SupplyState state, int world)
            {
                state.Apply(world, Coastal, "wood", SupplyAction.Wood);
                state.Apply(world, Coastal, "catch", SupplyAction.Fish);
                state.Apply(world, Coastal, "light", SupplyAction.Light);
                state.Apply(world, Coastal, "cook", SupplyAction.Cook);
            }
        }

        [Test]
        public void Ration_DirectFruitAndPaidStoresRemainDistinctFromStocks()
        {
            var direct = new SupplyState(0, 2, 20, 0);
            direct.Advance(Day);
            direct.Apply(68, Coastal, "picked", SupplyAction.Fruit);
            Assert.AreEqual(2, Meal(direct).FreshServed);
            Assert.AreEqual(0, direct.Fruit);
            var paid = new SupplyState(0, 2, 20, 0);
            paid.Advance(Day);
            paid.Receive("food_order", ProvisionKind.Food, 2);
            paid.Apply(68, Coastal, "picked", SupplyAction.Fruit);
            Assert.AreEqual(0, Meal(paid).FreshServed);
            Assert.AreEqual(0, Meal(paid).FoodDebt);
            Assert.AreEqual(2, paid.Fruit);
            Assert.AreEqual(1, paid.Deliveries);
            paid.Advance(2 * Day);
            Assert.IsTrue(Meal(paid, 2).FullFresh);
            Assert.AreEqual(1, paid.Deliveries);
        }

        [Test]
        public void Ration_LateFreshFoodIsCountedOnceAndCannotReplaceTheNextMeal()
        {
            var stores = new SupplyState(0, 2, 20, 0);
            stores.Advance(Day + 1);
            stores.Apply(68, Coastal, "late", SupplyAction.Fruit);
            stores.Receive("durable", ProvisionKind.Food, 6);
            stores.Advance(3 * Day);
            Assert.AreEqual(0, Meal(stores).FreshServed);
            Assert.AreEqual(0, Meal(stores).LateFresh);
            var meal = Meal(stores, 2);
            Assert.AreEqual(2, meal.LateFresh);
            Assert.AreEqual(0, meal.FreshServed);
            Assert.IsFalse(meal.FullFresh);
            var projection = WatchHealth.Project(null, meal, new[] { Sailor() }, "sailor", new CareTrial(4));
            Assert.AreEqual(3, projection.GrayTide);
            Assert.AreEqual(1, projection.FreshGap);
            Assert.AreEqual(0, Meal(stores, 3).LateFresh);
        }

        [Test]
        public void Ration_StaffJoinedAfterMealAndCorruptReceiptsCannotRewriteEarlierCoverage()
        {
            var stores = new SupplyState(0, 2, 20, 20);
            stores.Apply(68, Coastal, "picked", SupplyAction.Fruit);
            stores.Advance(Day);
            stores.SetPeople(3);
            stores.Advance(2 * Day);
            Assert.AreEqual(2, Meal(stores).People);
            Assert.AreEqual(3, Meal(stores, 2).People);
            Assert.Throws<ArgumentOutOfRangeException>(() => Meal(stores, 3));
            Assert.Throws<ArgumentOutOfRangeException>(() => stores.InspectRound("world", "ship", 68, Coastal, Day - 1));
            stores.History[0] = new SupplyEntry(0, "picked", SupplyAction.Fruit, 3);
            Assert.Throws<InvalidOperationException>(() => Meal(stores, 2));
        }

        [TestCase(29.0f, 4, true)]
        [TestCase(30.0f, 4, false)]
        [TestCase(29.0f, 1, false)]
        [TestCase(100.0f, 4, false)]
        public void Watch_GrayTideNeedsBothTheLowStatAndTheGameExposure(float health, int watches, bool expected)
        {
            var subject = Sailor(health);
            var state = new SupplyState(0, 2, 20, 20);
            state.Advance(Day);
            var step = WatchHealth.Project(null, Meal(state), new[] { subject }, subject.Id, new CareTrial(watches));
            Assert.AreEqual(expected, step.Triggered);
            Assert.AreEqual(expected ? 4 : 0, step.GrayTide);
            Assert.AreEqual(health, subject.Stats.Health);
            Assert.AreEqual(35, subject.Stats.Fatigue);
        }

        [Test]
        public void Watch_OnlyASeparateAvailableMedicCanOfferSupport()
        {
            var stores = new SupplyState(0, 3, 40, 20);
            stores.Advance(Day);
            var meal = Meal(stores);
            var sailor = Sailor();
            WatchHealth Preview(CrewMember helper, string id = "helper", CampRestView camp = null)
                => WatchHealth.Project(null, meal, new[] { sailor, helper }, sailor.Id, new CareTrial(4, id), camp);
            Assert.AreEqual(0, Preview(Helper("cook", trained: true)).MedicSupport);
            Assert.AreEqual(0, Preview(Helper(fatigue: 80)).MedicSupport);
            Assert.AreEqual(0, Preview(Helper(), "other").MedicSupport);
            Assert.AreEqual(0, Preview(Helper(), camp: Camp(1, id: "helper")).MedicSupport);
            Assert.AreEqual(1, Preview(Helper()).MedicSupport);
            Assert.AreEqual(2, Preview(Helper(trained: true)).MedicSupport);
            var own = CrewMember.Create("sailor", "本人", "medic");
            Assert.AreEqual(0, WatchHealth.Project(null, meal, new[] { own, Helper() }, own.Id,
                new CareTrial(4, own.Id)).MedicSupport);
        }

        [Test]
        public void Watch_RestAndCabinRequireCompletedParticipationAndHerbRequestGivesNoFreePoints()
        {
            var stores = new SupplyState(0, 3, 40, 20);
            stores.Advance(2 * Day);
            var crew = new[] { Sailor(), Helper() };
            var meal = Meal(stores);
            WatchHealth Step(bool room, CampRestView rest, bool request = false)
                => WatchHealth.Project(null, meal, crew, "sailor", new CareTrial(4, ward: room, herbRequest: request), rest);
            var care = Step(true, Camp(1));
            Assert.AreEqual(1, care.GrayTide);
            Assert.IsTrue(care.Rested && care.WardApplied);
            Assert.AreEqual(2, Step(false, Camp(1)).GrayTide);
            Assert.AreEqual(4, Step(true, Camp(1, CampStatus.Interrupted)).GrayTide);
            Assert.AreEqual(4, Step(true, Camp(1, id: "helper")).GrayTide);
            Assert.AreEqual(4, Step(true, Camp(2)).GrayTide);
            var withheld = Step(true, null, true);
            Assert.IsTrue(withheld.HerbBlocked);
            Assert.AreEqual(Step(true, null).GrayTide, withheld.GrayTide);
            var next = WatchHealth.Project(care, Meal(stores, 2), crew, "sailor", new CareTrial(0), Camp(1));
            Assert.IsFalse(next.Rested);
            Assert.AreEqual(35, crew[0].Stats.Fatigue);
        }

        [Test]
        public void Watch_DryStoresCanStallButRecoveryAndReplayAreNonDestructive()
        {
            var stores = new SupplyState(0, 3, 40, 30);
            stores.Advance(4 * Day);
            for (int d = 5; d <= 6; ++d)
            {
                stores.Advance(d * Day - 500);
                stores.Apply(68, Coastal, "fruit_a_" + d, SupplyAction.Fruit);
                stores.Advance(d * Day - 300);
                stores.Apply(68, Coastal, "fruit_b_" + d, SupplyAction.Fruit);
                stores.Advance(d * Day);
            }
            var supplies = stores.ExportStores();
            var crew = new[] { Sailor(), Helper(trained: true) };
            string Run()
            {
                WatchHealth step = null;
                var trace = new List<string>();
                for (int day = 1; day <= 6; day++)
                {
                    var care = day <= 4 ? new CareTrial(2) : new CareTrial(0, "helper", true);
                    step = WatchHealth.Project(step, Meal(stores, day), crew, "sailor", care, day > 4 ? Camp(day) : null);
                    trace.Add(step.GrayTide + "/" + step.Condition);
                    if (day == 4) Assert.AreEqual(WatchCondition.Stalled, step.Condition);
                    if (day == 5) Assert.AreEqual(WatchCondition.Recovering, step.Condition);
                }
                Assert.AreEqual(0, step.GrayTide);
                Assert.AreEqual(0, step.FreshGap);
                return string.Join(",", trace);
            }
            Assert.AreEqual(Run(), Run());
            CollectionAssert.AreEquivalent(supplies, stores.ExportStores());
            Assert.AreEqual(29, crew[0].Stats.Health);
            Assert.AreEqual(35, crew[0].Stats.Fatigue);
        }

        [Test]
        public void Watch_RejectsRepeatedOutOfOrderCrossWorldAndWrongMemberInputs()
        {
            var stores = new SupplyState(0, 3, 40, 20);
            stores.Advance(3 * Day);
            var crew = new[] { Sailor(), Helper() };
            WatchHealth Step(WatchHealth previous, RationRound meal, string id = "sailor")
                => WatchHealth.Project(previous, meal, crew, id, new CareTrial(2));
            var one = Step(null, Meal(stores));
            Assert.Throws<InvalidOperationException>(() => Step(one, Meal(stores)));
            Assert.Throws<InvalidOperationException>(() => Step(one, Meal(stores, 3)));
            Assert.Throws<InvalidOperationException>(() => Step(one, Meal(stores, 2), "helper"));
            Assert.Throws<InvalidOperationException>(() => Step(one, stores.InspectRound("other", "ship", 68, Coastal, 2 * Day)));
            Assert.Throws<InvalidOperationException>(() => Step(one, stores.InspectRound("world", "other", 68, Coastal, 2 * Day)));
            Assert.Throws<InvalidOperationException>(() => Step(one, Meal(stores, 2, 7)));
            var restarted = new SupplyState(Day, 3, 20, 20);
            restarted.Advance(2 * Day);
            Assert.Throws<InvalidOperationException>(() => Step(one, Meal(restarted, 2)));
            Assert.Throws<ArgumentException>(() => WatchHealth.Project(null, Meal(stores), new[] { crew[0], crew[0] }, "sailor", default));
            Assert.Throws<ArgumentOutOfRangeException>(() => new CareTrial(5));
        }

        private sealed class TrialEvents : IEventTransaction
        {
            public SupplyState SupplyDraft(long tick) => throw new InvalidOperationException("只测试既有冲突事件");
            public bool TryCommit(EventPlan candidate) => candidate.Record.Kind == VoyageEvent.RationFight;
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Watch_ReadsRealRationFightOutcomeWithoutApplyingTheExistingCostAgain(bool hit)
        {
            int seed = 0;
            int chance = EventRules.BaseChance(VoyageEvent.RationFight) + 600;
            while ((EventRules.Roll(seed, VoyageEvent.RationFight, Day) < chance) != hit) seed++;
            var clock = new WeatherClock(seed, Day, Coastal);
            var boat = new FishingBoat(0, 3.45, 90);
            boat.Step(clock.Current, new SeaSampler());
            var stores = new SupplyState(0, 3, 0, 0);
            stores.Advance(Day);
            var crew = new[] { Sailor(70), Helper() };
            var ids = crew.Select(m => m.Id).ToArray();
            var watch = CrewWatch.Open("ship", Day, 4, ids, crew, new WatchDuty(true));
            var current = new SupplyView(stores, Day, false, true, true, clock.Current.Rain > 0);
            var frame = new EventFrame("world", "ship", clock, boat, current, ids, crew, watch);
            var journal = new EventJournal("world", "ship", clock);
            var transaction = new TrialEvents();
            Assert.AreEqual(hit ? EventStatus.Hit : EventStatus.Miss,
                journal.Resolve(VoyageEvent.RationFight, frame, transaction));
            float health = crew[0].Stats.Health;
            Assert.AreEqual(hit ? 67 : 70, health);
            var meal = Meal(stores, seed: seed);
            var injury = WatchInjurySource.Latest(journal.Capture(), meal, crew[0].Id);
            Assert.AreEqual(hit, injury != null);
            Assert.IsNull(WatchInjurySource.Latest(journal.Capture(), meal, crew[1].Id));
            var observed = WatchHealth.Project(null, meal, crew, "sailor", default, injury: injury);
            Assert.AreEqual(hit ? 3 : 0, observed.Bruise);
            Assert.AreEqual(health, crew[0].Stats.Health);
            Assert.AreEqual(EventStatus.Replay, journal.Resolve(VoyageEvent.RationFight, frame, transaction));
            stores.Advance(2 * Day);
            var next = Meal(stores, 2, seed);
            Assert.IsNull(WatchInjurySource.Latest(journal.Capture(), next, "sailor"));
            var rested = WatchHealth.Project(observed, next, crew, "sailor", new CareTrial(0, "helper"), Camp(2));
            Assert.AreEqual(0, rested.Bruise);
            Assert.AreEqual(health, crew[0].Stats.Health);
            if (hit)
            {
                Assert.Throws<InvalidOperationException>(() => WatchHealth.Project(observed, next, crew,
                    "sailor", default, injury: injury));
                Assert.Throws<InvalidOperationException>(() => WatchHealth.Project(null, meal, crew,
                    "helper", default, injury: injury));
            }
        }
    }
}
