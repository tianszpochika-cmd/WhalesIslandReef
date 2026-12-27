using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Whalebone.Systems.Crew;
using Whalebone.Systems.Ecology;
using Whalebone.Systems.Events;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;
using Whalebone.Systems.Survival;

namespace Save.Tests
{
    /// <summary>用真实时钟、船体、岗位、采集或欠薪反应构造前提，不能向裁决器注入掷骰结果。</summary>
    public sealed class VoyageEventTests
    {
        internal sealed class Trial : IEventTransaction
        {
            internal const string World = "world", Ship = "boat";
            internal readonly WeatherClock Clock;
            internal readonly FishingBoat Boat;
            internal readonly CrewMember[] Crew;
            internal readonly EventFrame Frame;
            internal readonly VoyageSnapshot Pose;
            internal EventJournal Journal;
            internal SupplyState Current;
            internal EventPlan Saved;
            internal bool RefuseCommit;
            internal int Calls;

            internal Trial(VoyageEvent kind, int seed, int tick, bool disabled = false)
            {
                bool sailing = !disabled && (kind == VoyageEvent.Squall ||
                    kind == VoyageEvent.FogWatch || kind == VoyageEvent.WreckClue);
                bool reef = !disabled && (kind == VoyageEvent.Embers || kind == VoyageEvent.ParrotGrove);
                var port = reef ? IslandChart.Islet : IslandChart.Town;
                long start = tick - (sailing ? 250 : 1);
                Clock = new WeatherClock(seed, start, WeatherModel.Coastal);
                Boat = sailing ? new FishingBoat(75, 80, Clock.Current.WindBearing)
                    : new FishingBoat(port.BerthX, port.BerthZ, IslandChart.BerthHeading);
                if (sailing)
                {
                    Boat.Command(HelmSource.Player, VesselCommand.Sail, .65);
                    Boat.Command(HelmSource.Player, VesselCommand.WeighAnchor);
                }
                else Boat.AssignHelm(HelmSource.None);
                var sea = new SeaSampler();
                while (Clock.Tick < tick)
                {
                    var result = Boat.Step(Clock.Next, sea, IslandChart.CanOccupy);
                    if (result != (sailing ? VesselStepResult.Advanced : VesselStepResult.Anchored))
                        throw new InvalidOperationException("船只输入未获准");
                    Clock.Advance();
                }
                Pose = new VoyageSnapshot(seed, tick, Boat.ExportSnapshot(), sailing ? "helm" : "shore",
                    sailing ? -1.1 : reef ? ReefPatch.X : port.LandingX,
                    sailing ? .51 : reef ? ReefPatch.Y : port.LandingY,
                    sailing ? 0 : reef ? ReefPatch.Z : port.LandingZ, 90);
                var first = CrewMember.Create("a", "水手甲", "lookout", "eng",
                    new[] { "trait_old_sailor", "trait_good_eyes",
                        kind == VoyageEvent.TavernQuarrel ? "trait_hearty" : "trait_drunkard" });
                var other = CrewMember.Create("b", "水手乙", "deckhand", disabled ? "eng" : "fra");
                Crew = new[] { first, other };
                if (!disabled && kind == VoyageEvent.Agitation)
                    for (int i = 0; i < 3; ++i)
                    {
                        var receipt = new CrewPayment(first.Id, "refusal_" + i, 2, 0, 0, 0, true, i * 2, i * 2 + 1);
                        Assert.IsTrue(CrewPayReaction.Seal(first, receipt).Publish());
                    }
                var manifest = Crew.Select(a => a.Id).ToArray();
                var watch = CrewWatch.Open(Ship, tick, 4, manifest, Crew, new WatchDuty(sailing, null, first.Id));
                int initial = !disabled && kind == VoyageEvent.RationFight ? 0 : 20;
                Current = new SupplyState(0, Crew.Length + 1, initial, initial);
                if (reef && kind == VoyageEvent.Embers)
                {
                    Current.Advance(tick - 200);
                    Current.Apply(seed, Clock.Model, "wood", SupplyAction.Wood);
                    Current.Apply(seed, Clock.Model, "camp", SupplyAction.Light);
                }
                Current.Advance(tick);
                var stores = new SupplyView(Current, tick,
                    reef && ReefPatch.InRange(Pose.X, Pose.Y, Pose.Z), false, Boat.IsAnchored, Clock.Current.Rain > 0);
                Frame = new EventFrame(World, Ship, Clock, Boat, stores, manifest, Crew, watch);
                Journal = new EventJournal(World, Ship, Clock);
            }

            public SupplyState SupplyDraft(long tick)
            {
                Assert.AreEqual(Clock.Tick, tick);
                var ship = new ShipState { Id = Ship, CrewCapacity = 4, Climate = Clock.Model,
                    CrewIds = Crew.Select(a => a.Id).ToList(), Supplies = Current.ExportStores() };
                var record = SupplyStore.Encode(Current, Ship, Clock.Seed);
                return SupplyStore.Read(SaveJson.ParseDict(SaveJson.Stringify(record)), ship, Pose);
            }

            public bool TryCommit(EventPlan plan)
            {
                Calls++;
                if (RefuseCommit) return false;
                if (plan.SupplyAfter != null) Current = plan.SupplyAfter;
                Saved = plan;
                return true;
            }

            internal void Restore()
            {
                var snapshot = Journal.Capture();
                var frozen = new EventSnapshot(snapshot.Version, snapshot.World, snapshot.Ship, snapshot.Seed,
                    snapshot.Model, snapshot.Entries.ToArray(), snapshot.Check);
                Journal = EventJournal.Restore(frozen, World, Ship, Clock);
            }
        }

        private static void Exercise(VoyageEvent kind, int tick, int hitSeed, int missSeed, int chance)
        {
            var disabled = new Trial(kind, hitSeed, tick, true);
            Assert.AreEqual(EventStatus.Ineligible, disabled.Journal.Resolve(kind, disabled.Frame, disabled));
            Assert.AreEqual(0, disabled.Calls);
            foreach (int seed in new[] { hitSeed, missSeed })
            {
                bool hit = seed == hitSeed;
                var trial = new Trial(kind, seed, tick);
                var actor = trial.Crew[0];
                var before = actor.Capture();
                var supply = trial.Current;
                var status = trial.Journal.Resolve(kind, trial.Frame, trial);
                Assert.AreEqual(hit ? EventStatus.Hit : EventStatus.Miss, status);
                var record = trial.Saved.Record;
                Assert.AreEqual(chance, record.Chance);
                Assert.AreEqual(hit, record.Roll < record.Chance);
                Assert.AreEqual(hit, !string.IsNullOrEmpty(record.EffectId));
                Assert.AreEqual(1, trial.Calls);
                Assert.AreEqual(1, trial.Journal.Capture().Entries.Count);
                if (!hit)
                {
                    Assert.IsNull(trial.Saved.SupplyAfter);
                    Assert.IsNull(trial.Saved.MemberAfter);
                    Assert.AreSame(supply, trial.Current);
                }
                else if (kind == VoyageEvent.Embers || kind == VoyageEvent.ParrotGrove)
                {
                    Assert.IsTrue(trial.Current.Find(record.EffectId, out var applied));
                    Assert.AreEqual(record.Amount, applied.Amount);
                    Assert.AreEqual(supply.History.Count + 1, trial.Current.History.Count);
                    if (kind == VoyageEvent.Embers)
                    {
                        Assert.Greater(supply.FireUntil, tick);
                        Assert.AreEqual(0, trial.Current.FireUntil);
                    }
                    else
                    {
                        Assert.AreEqual(2, trial.Current.Fruit);
                        Assert.AreEqual(2, supply.Patch.Fruit - trial.Current.Patch.Fruit);
                    }
                    Assert.IsTrue(SupplyStore.Same(trial.Current, trial.SupplyDraft(tick)));
                }
                else
                {
                    var after = trial.Saved.MemberAfter;
                    Assert.AreEqual(actor.Id, after.Id);
                    Assert.AreEqual(before.Memory.Events.Count, after.Memory.Events.Count);
                    switch (kind)
                    {
                        case VoyageEvent.Squall: Assert.AreEqual(5.25f, after.Fatigue - before.Fatigue); break;
                        case VoyageEvent.FogWatch: Assert.AreEqual(3.15f, after.Fatigue - before.Fatigue, .00001f); break;
                        case VoyageEvent.RationFight: Assert.AreEqual(-3, after.Health - before.Health); break;
                        case VoyageEvent.Agitation: Assert.AreEqual(-4, after.Loyalty - before.Loyalty); break;
                        case VoyageEvent.TavernQuarrel: Assert.AreEqual(-3, after.Morale - before.Morale); break;
                        case VoyageEvent.WreckClue: Assert.AreEqual(3, after.Morale - before.Morale); break;
                    }
                    Assert.AreEqual(after.Fatigue, actor.Stats.Fatigue);
                    Assert.AreEqual(after.Loyalty, actor.Stats.Loyalty);
                    Assert.AreEqual(after.Health, actor.Stats.Health);
                    Assert.AreEqual(after.Morale, actor.Stats.Morale);
                }
                int actions = trial.Current.History.Count;
                var final = actor.Capture();
                for (int load = 0; load < 3; ++load)
                {
                    trial.Restore();
                    Assert.AreEqual(EventStatus.Replay, trial.Journal.Resolve(kind, trial.Frame, trial));
                    Assert.AreEqual(actions, trial.Current.History.Count);
                    Assert.AreEqual(final.Health, actor.Stats.Health);
                    Assert.AreEqual(final.Fatigue, actor.Stats.Fatigue);
                    Assert.AreEqual(final.Morale, actor.Stats.Morale);
                    Assert.AreEqual(final.Loyalty, actor.Stats.Loyalty);
                }
                Assert.AreEqual(1, trial.Calls);
                if (hit)
                {
                    var later = new Trial(kind, seed, tick + EventRules.Window, true);
                    var reopened = EventJournal.Restore(trial.Journal.Capture(), Trial.World, Trial.Ship, later.Clock);
                    Assert.AreEqual(EventStatus.CoolingDown, reopened.Resolve(kind, later.Frame, later));
                    Assert.AreEqual(0, later.Calls);
                }
            }
        }

        [Test] public void Events_Squall() => Exercise(VoyageEvent.Squall, 1250, 60, 6, 800);
        [Test] public void Events_FogWatch() => Exercise(VoyageEvent.FogWatch, 24500, 48, 13, 900);
        [Test] public void Events_Embers() => Exercise(VoyageEvent.Embers, 1250, 0, 4, 2200);
        [Test] public void Events_RationFight() => Exercise(VoyageEvent.RationFight, 61250, 2, 0, 2100);
        [Test] public void Events_Agitation() => Exercise(VoyageEvent.Agitation, 1250, 2, 0, 2100);
        [Test] public void Events_TavernQuarrel() => Exercise(VoyageEvent.TavernQuarrel, 30200, 4, 0, 2200);
        [Test] public void Events_WreckClue() => Exercise(VoyageEvent.WreckClue, 1250, 71, 0, 1950);
        [Test] public void Events_ParrotGrove() => Exercise(VoyageEvent.ParrotGrove, 1250, 10, 0, 1600);

        [Test]
        public void Events_CommitFailureRollsBackCrewAndSupplies()
        {
            foreach (var kind in new[] { VoyageEvent.ParrotGrove, VoyageEvent.Agitation })
            {
                var trial = new Trial(kind, kind == VoyageEvent.ParrotGrove ? 10 : 2, 1250);
                var actor = trial.Crew[0];
                float before = actor.Stats.Loyalty;
                var initial = trial.Current;
                trial.RefuseCommit = true;
                Assert.AreEqual(EventStatus.Rejected, trial.Journal.Resolve(kind, trial.Frame, trial));
                Assert.AreEqual(before, actor.Stats.Loyalty);
                Assert.AreEqual(0, trial.Journal.Capture().Entries.Count);
                Assert.AreSame(initial, trial.Current);
                Assert.AreEqual(0, trial.Current.Fruit);
                trial.RefuseCommit = false;
                Assert.AreEqual(EventStatus.Hit, trial.Journal.Resolve(kind, trial.Frame, trial));
                Assert.AreEqual(1, trial.Journal.Capture().Entries.Count);
                Assert.AreEqual(2, trial.Calls);
            }
        }

        [Test]
        public void Events_AtCooldownBoundaryOneNewAttemptIsAllowed()
        {
            const VoyageEvent kind = VoyageEvent.RationFight;
            var first = new Trial(kind, 2, 61250);
            Assert.AreEqual(EventStatus.Hit, first.Journal.Resolve(kind, first.Frame, first));
            long until = first.Saved.Record.ReadyAt;
            var early = new Trial(kind, 2, (int)until - 1);
            Assert.AreEqual(EventStatus.CoolingDown, first.Journal.Resolve(kind, early.Frame, early));
            var ready = new Trial(kind, 2, (int)until);
            var result = first.Journal.Resolve(kind, ready.Frame, ready);
            Assert.IsTrue(result == EventStatus.Hit || result == EventStatus.Miss);
            Assert.AreEqual(2, first.Journal.Capture().Entries.Count);
            Assert.AreEqual(EventStatus.Replay, first.Journal.Resolve(kind, ready.Frame, ready));
            Assert.AreEqual(EventStatus.Stale, first.Journal.Resolve(kind, first.Frame, first));
        }

        [Test]
        public void Events_RefusalHistoryStaysPrivateAndUnpaid()
        {
            var first = new Trial(VoyageEvent.Agitation, 2, 1250);
            var actor = first.Crew[0];
            var before = actor.Memory.ExportSnapshot().Events.Select(e => e.Kind + e.Text).ToArray();
            Assert.AreEqual(3, before.Length);
            Assert.AreEqual(EventStatus.Hit, first.Journal.Resolve(VoyageEvent.Agitation, first.Frame, first));
            var payment = new CrewPayment(actor.Id, "refusal_0", 2, 0, 0, 0, true, 0, 1);
            Assert.IsTrue(CrewPayReaction.Seal(actor, payment).Result.Replayed);
            CollectionAssert.AreEqual(before, actor.Memory.ExportSnapshot().Events.Select(e => e.Kind + e.Text));
            Assert.AreEqual(HelmSource.None, first.Boat.Helm);
            Assert.AreEqual(0, actor.Stats.Affinity);
        }

        [Test]
        public void Events_StaleFrameAndRetiredCrewCannotCommit()
        {
            var stale = new Trial(VoyageEvent.Squall, 60, 1250);
            stale.Clock.Advance();
            Assert.AreEqual(EventStatus.Stale, stale.Journal.Resolve(VoyageEvent.Squall, stale.Frame, stale));
            Assert.AreEqual(0, stale.Calls);
            var gone = new Trial(VoyageEvent.Agitation, 2, 1250);
            gone.Crew[0].Retire();
            Assert.AreEqual(EventStatus.Stale, gone.Journal.Resolve(VoyageEvent.Agitation, gone.Frame, gone));
            Assert.AreEqual(0, gone.Calls);
            var paid = new Trial(VoyageEvent.Agitation, 2, 1250);
            Assert.IsTrue(CrewPayReaction.Seal(paid.Crew[0], new CrewPayment("a", "p", 2, 2, 0, 0, false, 8, 9)).Publish());
            Assert.AreEqual(EventStatus.Stale, paid.Journal.Resolve(VoyageEvent.Agitation, paid.Frame, paid));
            Assert.AreEqual(0, paid.Calls);
        }

        [Test]
        public void Events_RejectMismatchedHistory()
        {
            var trial = new Trial(VoyageEvent.ParrotGrove, 10, 1250);
            var journal = trial.Journal;
            Assert.AreEqual(EventStatus.Hit, journal.Resolve(VoyageEvent.ParrotGrove, trial.Frame, trial));
            var saved = journal.Capture();
            Assert.Throws<InvalidDataException>(() => EventJournal.Restore(saved, "other", Trial.Ship, trial.Clock));
            Assert.Throws<InvalidDataException>(() => EventJournal.Restore(saved, Trial.World, "other", trial.Clock));
            Assert.Throws<InvalidDataException>(() => EventJournal.Restore(saved, Trial.World, Trial.Ship, new WeatherClock(10, 1250)));
            Assert.Throws<InvalidDataException>(() => EventJournal.Restore(saved, Trial.World, Trial.Ship,
                new WeatherClock(10, 1000, WeatherModel.Coastal)));
            var removed = new EventSnapshot(1, saved.World, saved.Ship, saved.Seed, saved.Model,
                Array.Empty<EventRecord>(), saved.Check);
            Assert.Throws<InvalidDataException>(() => EventJournal.Restore(removed, Trial.World, Trial.Ship, trial.Clock));
        }
    }
}
