using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Whalebone.Systems.Crew;
using Whalebone.Systems.Navigation;

namespace Save.Tests
{
    /// <summary>使用实际岗位和指挥链确认权属。没有测试直接向船只写入舵权或位移。</summary>
    public sealed class CrewWatchTests
    {
        private const int Hour = CrewWatch.Hour;
        private static WatchConditions Calm(long tick) => new WatchConditions(tick, 4, 0, 12000, false, false);
        private static WatchConditions Harsh(long tick) => new WatchConditions(tick, 14, .6, 135, true, true);
        private static CrewMember Member(string id, string role = "deckhand", params string[] traits)
            => CrewMember.Create(id, id, role, "eng", traits);
        private static string[] Ids(params CrewMember[] crew) => crew.Select(c => c.Id).ToArray();
        private static CrewWatch Start(WatchDuty duty, params CrewMember[] crew)
            => CrewWatch.Open("ship", 0, 4, Ids(crew), crew, duty);
        private static WatchDuty AtHelm(string id) => new WatchDuty(false, id);
        private static void Read(CrewWatch host, long tick, Func<long, WatchConditions> facts = null)
            => host.Advance(tick, facts ?? Calm);

        [Test]
        public void Watch_SingleSailorRequiresRealHandover()
        {
            var boat = new FishingBoat(0, 3.45, 90);
            var a = Member("a", "deckhand", "trait_old_sailor");
            var clock = Start(new WatchDuty(true), a);
            var orders = new CrewOrders(boat, a, () => true);
            for (int i = 0; i < 5; i++)
            {
                var read = clock.Recommend(WatchPost.Helm, a.Id);
                Assert.AreEqual(WatchNeed.CaptainSteering, read.Need);
                Assert.AreEqual(a.Id, read.SuggestedId);
                Assert.IsNull(read.CurrentId);
            }
            Assert.AreEqual(HelmSource.Player, boat.Helm);
            Assert.AreEqual("deckhand", a.Role);
            Assert.IsFalse(clock.Observe(0, AtHelm(a.Id), true));
            Read(clock, Hour);
            Assert.AreEqual(0, a.Stats.Fatigue);
            Assert.AreEqual(OrderOutcome.Applied, orders.HandOver(1, true));
            Assert.IsFalse(clock.Observe(0, AtHelm(a.Id), true));
            Assert.IsFalse(clock.Observe(Hour, AtHelm(a.Id), false));
            Assert.IsTrue(clock.Observe(Hour, AtHelm(a.Id), true));
            Read(clock, Hour + CrewWatch.Shift);
            var relief = clock.Recommend(WatchPost.Helm);
            Assert.AreEqual(WatchNeed.ReliefDue, relief.Need);
            Assert.AreEqual(WatchChoice.NoAlternative, relief.Choice);
            Assert.AreEqual(16, a.Stats.Fatigue);
            Assert.AreEqual(HelmSource.Crew, boat.Helm);
            Assert.AreEqual(OrderOutcome.Applied, orders.HandOver(2, false));
            Assert.IsTrue(clock.Observe(clock.Tick, new WatchDuty(true), true));
            Read(clock, clock.Tick + Hour);
            Assert.AreEqual(13, a.Stats.Fatigue);
            Assert.AreEqual(HelmSource.Player, boat.Helm);
        }

        [Test]
        public void Watch_TwoPostPlanDoesNotDoubleBookAnyone()
        {
            var a = Member("a");
            var b = Member("b");
            IWatchReadings alone = Start(new WatchDuty(true), a);
            var normal = alone.Plan();
            Assert.AreEqual(WatchNeed.CaptainSteering, normal.Helm.Need);
            Assert.AreEqual(WatchChoice.NoAlternative, normal.Helm.Choice);
            Assert.AreEqual(a.Id, normal.Lookout.SuggestedId);
            var explicitPair = alone.Plan(a.Id, a.Id);
            Assert.AreEqual(a.Id, explicitPair.Helm.SuggestedId);
            Assert.AreEqual(WatchChoice.Reserved, explicitPair.Lookout.Choice);
            Assert.IsNull(explicitPair.Lookout.SuggestedId);
            Assert.AreEqual("deckhand", a.Role);
            var pair = Start(default, Member("c"), b);
            var choice = pair.Plan(null, b.Id);
            Assert.AreEqual(b.Id, choice.Lookout.SuggestedId);
            Assert.AreEqual("c", choice.Helm.SuggestedId);
            Assert.AreEqual(0, b.Stats.Fatigue);
        }

        [Test]
        public void Watch_ProposalDoesNotRelievePreviousOfficer()
        {
            var a = Member("a", "helmsman");
            var b = Member("b");
            var c = Member("c", "lookout");
            var clock = Start(new WatchDuty(false, a.Id, c.Id), a, b, c);
            Read(clock, CrewWatch.Shift);
            Assert.AreEqual(b.Id, clock.Recommend(WatchPost.Helm).SuggestedId);
            Assert.IsFalse(clock.Observe(clock.Tick, new WatchDuty(false, b.Id, c.Id), true));
            Read(clock, clock.Tick + Hour);
            Assert.AreEqual(20, a.Stats.Fatigue);
            Assert.AreEqual(0, b.Stats.Fatigue);
            Assert.AreEqual(20, c.Stats.Fatigue);
            a.RelieveHelm();
            Assert.AreEqual(CrewDecision.Allowed, b.TryVolunteer("helmsman", true));
            Assert.IsTrue(clock.Observe(clock.Tick, new WatchDuty(false, b.Id, c.Id), true));
            Read(clock, clock.Tick + Hour);
            Assert.AreEqual(17, a.Stats.Fatigue);
            Assert.AreEqual(4, b.Stats.Fatigue);
            Assert.AreEqual(24, c.Stats.Fatigue);
            Assert.AreEqual(Hour, clock.Recommend(WatchPost.Helm).ContinuousTicks);
            Assert.AreEqual(6 * Hour, clock.Recommend(WatchPost.Lookout).ContinuousTicks);
        }

        [Test]
        public void Watch_SkillPreferenceAndStableTies()
        {
            var skilled = Member("d", "deckhand", "trait_old_sailor");
            var lookout = Member("b", "deckhand", "trait_good_eyes");
            var a = Member("a");
            var clock = Start(default, lookout, a, skilled);
            Assert.AreEqual(skilled.Id, clock.Recommend(WatchPost.Helm).SuggestedId);
            Assert.AreEqual(lookout.Id, clock.Recommend(WatchPost.Lookout).SuggestedId);
            Assert.AreEqual(a.Id, clock.Recommend(WatchPost.Helm, a.Id).SuggestedId);
            Assert.AreEqual(WatchChoice.UnknownMember, clock.Recommend(WatchPost.Helm, "offship").Choice);
            Assert.AreEqual("a", Start(default, Member("z"), Member("a")).Recommend(WatchPost.Lookout).SuggestedId);
            Assert.AreEqual("a", Start(default, Member("a"), Member("z")).Recommend(WatchPost.Lookout).SuggestedId);
            Assert.Throws<ArgumentOutOfRangeException>(() => clock.Recommend((WatchPost)8));
        }

        [Test]
        public void Watch_NoSuitableReliefReportsSpecificReason()
        {
            var tired = Member("a", "lookout");
            var specialist = Member("b", "cook");
            var injuredData = Member("c").Capture();
            injuredData.Health = 29;
            var injured = new CrewMember(injuredData);
            var lowData = Member("d").Capture();
            lowData.Loyalty = 19;
            var refuses = new CrewMember(lowData);
            var clock = Start(new WatchDuty(true, null, tired.Id), specialist, injured, tired, refuses);
            Read(clock, 20 * Hour);
            Assert.AreEqual(80, tired.Stats.Fatigue);
            Assert.AreEqual(WatchNeed.Unfit, clock.Recommend(WatchPost.Lookout).Need);
            Assert.AreEqual(CrewDecision.TooTired, clock.Recommend(WatchPost.Lookout).Incumbent);
            Assert.AreEqual(WatchChoice.NoAlternative, clock.Recommend(WatchPost.Lookout).Choice);
            Assert.AreEqual(WatchChoice.AlreadyOnDuty, clock.Recommend(WatchPost.Helm, tired.Id).Choice);
            Assert.AreEqual(CrewDecision.WrongRole, clock.Recommend(WatchPost.Helm, specialist.Id).Rejection);
            Assert.AreEqual(CrewDecision.Unfit, clock.Recommend(WatchPost.Lookout, injured.Id).Rejection);
            Assert.AreEqual(CrewDecision.Refused, clock.Recommend(WatchPost.Helm, refuses.Id).Rejection);
            Assert.AreEqual(CrewDecision.Allowed, tired.TryVolunteer("deckhand", true));
            Assert.IsTrue(clock.Observe(clock.Tick, new WatchDuty(true), true));
            Assert.AreEqual(CrewDecision.TooTired, clock.Recommend(WatchPost.Helm, tired.Id).Rejection);
            Read(clock, clock.Tick + Hour);
            Assert.AreEqual(tired.Id, clock.Recommend(WatchPost.Helm).SuggestedId);
            Assert.AreEqual(WatchChoice.NoAlternative, Start(default).Recommend(WatchPost.Lookout).Choice);
        }

        [Test]
        public void Watch_HourBoundaryPauseAndDuplicateTicks()
        {
            var a = Member("a", "helmsman");
            var clock = Start(AtHelm(a.Id), a);
            int calls = 0;
            WatchConditions ReadAt(long t) { calls++; return Calm(t); }
            clock.Advance(Hour - 1, ReadAt);
            clock.Advance(Hour - 1, ReadAt);
            clock.Advance(Hour, ReadAt, true);
            Assert.AreEqual(0, calls);
            Assert.AreEqual(0, a.Stats.Fatigue);
            Assert.AreEqual(Hour - 1, clock.Tick);
            clock.Advance(Hour, ReadAt);
            clock.Advance(Hour, ReadAt);
            Assert.AreEqual(1, calls);
            Assert.AreEqual(4, a.Stats.Fatigue);
            Assert.Throws<ArgumentOutOfRangeException>(() => Read(clock, Hour - 1));
            Assert.AreEqual(4, a.Stats.Fatigue);
            Assert.AreEqual(60, a.Stats.Morale);
        }

        [Test]
        public void Watch_PartialHoursTrackOnlyActualDuty()
        {
            var a = Member("a", "helmsman");
            var b = Member("b");
            var clock = Start(AtHelm(a.Id), a, b);
            Read(clock, Hour / 2);
            a.RelieveHelm();
            b.TryVolunteer("helmsman", true);
            Assert.IsTrue(clock.Observe(clock.Tick, AtHelm(b.Id), true));
            var last = clock.Tick;
            Read(clock, Hour - 1);
            Assert.AreEqual(0, a.Stats.Fatigue);
            Assert.AreEqual(0, b.Stats.Fatigue);
            Assert.IsTrue(clock.Observe(clock.Tick, AtHelm(b.Id), true));
            Read(clock, Hour);
            Assert.AreEqual(.5f, a.Stats.Fatigue);
            Assert.AreEqual(.5f, b.Stats.Fatigue);
            Assert.AreEqual(Hour - last, clock.Recommend(WatchPost.Helm).ContinuousTicks);
        }

        [Test]
        public void Watch_WeatherFoodAndWaterAffectWorkAndRest()
        {
            var a = Member("a", "helmsman", "trait_strong");
            var b = Member("b", "lookout", "trait_weak");
            var clock = Start(new WatchDuty(false, a.Id, b.Id), a, b);
            Read(clock, Hour, Harsh);
            Assert.AreEqual(6.3f, a.Stats.Fatigue, .0001);
            Assert.AreEqual(8.05f, b.Stats.Fatigue, .0001);
            a.RelieveHelm();
            b.TryVolunteer("deckhand", true);
            Assert.IsTrue(clock.Observe(clock.Tick, new WatchDuty(true), true));
            Read(clock, 2 * Hour, Harsh);
            Assert.AreEqual(5.3f, a.Stats.Fatigue, .0001);
            Assert.AreEqual(7.05f, b.Stats.Fatigue, .0001);
            Read(clock, 3 * Hour);
            Assert.AreEqual(2.3f, a.Stats.Fatigue, .0001);
            Assert.AreEqual(4.05f, b.Stats.Fatigue, .0001);
            Assert.AreEqual(60, a.Stats.Morale);
            Assert.AreEqual(60, b.Stats.Loyalty);
            Assert.AreEqual(0, b.Stats.Affinity);
        }

        [Test]
        public void Watch_GrowingRosterPreservesHoursAndRejectsDuplicates()
        {
            var a = Member("a", "helmsman");
            var b = Member("b", "lookout");
            var clock = Start(AtHelm(a.Id), a);
            Read(clock, Hour / 2);
            Assert.Throws<ArgumentException>(() => clock.Rebind(clock.Tick, 2, Ids(a, a), new[] { a, b }));
            Assert.Throws<ArgumentException>(() => clock.Rebind(clock.Tick, 1, Ids(a, b), new[] { a, b }));
            Assert.Throws<ArgumentException>(() => clock.Rebind(clock.Tick, 2, Ids(a), new[] { Member("a", "helmsman") }));
            clock.Rebind(clock.Tick, 2, Ids(a, b), new[] { b, a });
            Assert.IsTrue(clock.Observe(clock.Tick, new WatchDuty(false, a.Id, b.Id), true));
            Read(clock, Hour);
            Assert.AreEqual(4, a.Stats.Fatigue);
            Assert.AreEqual(2, b.Stats.Fatigue);
            Assert.Throws<ArgumentException>(() => clock.Rebind(clock.Tick, 1, Ids(a), new[] { a }));
            b.TryVolunteer("deckhand", true);
            Assert.IsTrue(clock.Observe(clock.Tick, AtHelm(a.Id), true));
            clock.Rebind(clock.Tick, 1, Ids(a), new[] { a });
            Read(clock, 2 * Hour);
            Assert.AreEqual(2, b.Stats.Fatigue);
            Assert.AreEqual(8, a.Stats.Fatigue);
        }

        [Test]
        public void Watch_JumpMatchesSteppingAndRetryIsIdempotent()
        {
            var a = Member("a", "helmsman");
            var b = Member("b", "helmsman");
            var fast = Start(AtHelm(a.Id), a);
            var slow = Start(AtHelm(b.Id), b);
            var sampled = new List<long>();
            WatchConditions Source(long tick)
            {
                sampled.Add(tick);
                return tick / Hour % 2 == 0 ? Harsh(tick) : Calm(tick);
            }
            Assert.Throws<InvalidOperationException>(() => fast.Advance(6 * Hour, t =>
                t == 3 * Hour - 1 ? default : Source(t)));
            Assert.AreEqual(2 * Hour, fast.Tick);
            Assert.AreEqual(11, a.Stats.Fatigue);
            fast.Advance(6 * Hour, Source);
            CollectionAssert.AreEqual(Enumerable.Range(1, 6).Select(i => (long)i * Hour - 1), sampled);
            for (int tick = 1; tick <= 6 * Hour; ++tick) slow.Advance(tick, Source);
            Assert.AreEqual(b.Stats.Fatigue, a.Stats.Fatigue);
            Assert.AreEqual(33, a.Stats.Fatigue);
            Assert.Throws<InvalidOperationException>(() => fast.Advance(7 * Hour, t => Calm(t - 1)));
            Assert.AreEqual(6 * Hour, fast.Tick);
        }

        [Test]
        public void Watch_RestoreRetainsPendingTicksAndUsesFreshMembers()
        {
            var a = Member("a", "helmsman");
            var clock = Start(AtHelm(a.Id), a);
            Read(clock, Hour + Hour / 2);
            var partial = clock.Capture();
            Assert.AreEqual(Hour / 2, partial.Records[0].Worked);
            Assert.Throws<InvalidOperationException>(() => Start(AtHelm(a.Id), a));
            for (int cycle = 0; cycle < 3; cycle++)
            {
                a = new CrewMember(a.Capture());
                clock = CrewWatch.Restore(partial, "ship", partial.Tick, 1, Ids(a), new[] { a }, AtHelm(a.Id));
                Read(clock, clock.Tick);
                Assert.AreEqual(4, a.Stats.Fatigue);
                partial = clock.Capture();
            }
            Read(clock, 2 * Hour);
            Read(clock, 2 * Hour);
            Assert.AreEqual(8, a.Stats.Fatigue);
            a.Retire();
            Assert.Throws<InvalidOperationException>(() => Read(clock, 3 * Hour));
            Assert.AreEqual(8, a.Stats.Fatigue);
        }

        [Test]
        public void Watch_SameTickHandoverCannotFakeRest()
        {
            var a = Member("a", "helmsman");
            var clock = Start(AtHelm(a.Id), a);
            Read(clock, CrewWatch.Shift);
            a.RelieveHelm();
            Assert.IsTrue(clock.Observe(clock.Tick, new WatchDuty(true), true));
            var saved = clock.Capture();
            a = new CrewMember(a.Capture());
            clock = CrewWatch.Restore(saved, "ship", saved.Tick, 1, Ids(a), new[] { a }, new WatchDuty(true));
            Assert.AreEqual(CrewDecision.Allowed, a.TryVolunteer("helmsman", true));
            Assert.IsTrue(clock.Observe(clock.Tick, AtHelm(a.Id), true));
            IWatchReadings view = clock;
            Assert.AreEqual(CrewWatch.Shift, view.Recommend(WatchPost.Helm).ContinuousTicks);
            Assert.AreEqual(WatchNeed.ReliefDue, view.Recommend(WatchPost.Helm).Need);
            Read(clock, CrewWatch.Shift + Hour);
            Assert.AreEqual(20, a.Stats.Fatigue);
        }

        [Test]
        public void Watch_FailedBindingAndReentryAreSideEffectFree()
        {
            var a = Member("a");
            var b = Member("b");
            var first = Start(default, b);
            Assert.Throws<InvalidOperationException>(() => Start(default, a, b));
            var second = Start(default, a);
            Assert.Throws<InvalidOperationException>(() => second.Advance(Hour, t =>
            {
                second.Advance(Hour, Calm);
                return Calm(t);
            }));
            Assert.AreEqual(0, second.Tick);
            Assert.AreEqual(0, first.Tick);
            Assert.AreEqual(0, a.Stats.Fatigue);
            Assert.Throws<ArgumentOutOfRangeException>(() => new WatchConditions(1, 5, 0, double.NaN, false, false));
        }

        [Test]
        public void Watch_MidHourStartDoesNotChargeEarlierService()
        {
            var a = Member("a", "lookout");
            var clock = CrewWatch.Open("ship", 8 * Hour + Hour / 2, 1, Ids(a), new[] { a },
                new WatchDuty(true, null, a.Id));
            Read(clock, 9 * Hour - 1);
            Assert.AreEqual(0, a.Stats.Fatigue);
            Read(clock, 9 * Hour);
            Assert.AreEqual(2, a.Stats.Fatigue);
            Read(clock, 9 * Hour + 1);
            a.TryVolunteer("deckhand", true);
            Assert.IsTrue(clock.Observe(clock.Tick, new WatchDuty(true), true));
            Assert.Throws<InvalidOperationException>(() => clock.Rebind(clock.Tick, 1,
                Array.Empty<string>(), Array.Empty<CrewMember>()));
            Assert.AreEqual(1, clock.Capture().Records[0].Worked);
        }

        [Test]
        public void Watch_RejectsInvalidSnapshotsAndStaleAssignments()
        {
            var a = Member("a", "helmsman");
            var duty = AtHelm(a.Id);
            var record = new WatchRecord(a.Id, 10, 10, 0, true);
            WatchSnapshot Make(params WatchRecord[] records) => new WatchSnapshot(1, "s", 10, duty, records);
            CrewWatch Load(WatchSnapshot snapshot) => CrewWatch.Restore(snapshot, "s", 10, 1, Ids(a), new[] { a }, duty);
            Assert.Throws<ArgumentException>(() => Load(new WatchSnapshot(2, "s", 10, duty, new[] { record })));
            Assert.Throws<ArgumentException>(() => Load(new WatchSnapshot(1, "other", 10, duty, new[] { record })));
            Assert.Throws<ArgumentException>(() => Load(new WatchSnapshot(1, "s", 11, duty, new[] { record })));
            Assert.Throws<ArgumentException>(() => Load(new WatchSnapshot(1, "s", 10, default, new[] { record })));
            Assert.Throws<ArgumentException>(() => Load(Make()));
            Assert.Throws<ArgumentException>(() => Load(Make(record, record)));
            Assert.Throws<ArgumentException>(() => Load(Make(new WatchRecord("x", 10, 10, 0, true))));
            Assert.Throws<ArgumentException>(() => Load(Make(new WatchRecord("a", 10, 11, 0, true))));
            Assert.Throws<ArgumentException>(() => Load(Make(new WatchRecord("a", 10, 0, 0, true))));
            Assert.Throws<ArgumentException>(() => new WatchDuty(true, a.Id));
            Assert.Throws<ArgumentException>(() => new WatchDuty(false, a.Id, a.Id));
            var clock = Load(Make(record));
            Assert.IsFalse(clock.Observe(10, AtHelm("other"), true));
            Assert.AreEqual(10, clock.Capture().Records[0].Worked);
        }
    }
}
