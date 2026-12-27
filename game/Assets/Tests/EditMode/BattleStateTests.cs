using System;
using System.Collections.Generic;
using NUnit.Framework;
using Whalebone.Systems.Combat;
using Whalebone.Systems.Crew;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;

namespace Combat.Tests
{
    public sealed class BattleStateTests
    {
        private const Ammunition Solid = Ammunition.Solid, Chain = Ammunition.Chain, Grape = Ammunition.Grape;
        private sealed class Vessel
        {
            public string Id, Type;
            public int Installed, Shells = 4, Chains = 2, Grapes = 2, Hull;
            public double Z, X = 200, Heading, Speed;
            public bool Sunk;
            public readonly CrewMember[] Crew;
            public readonly CrewWatch Roster;
            public Vessel(string id, bool small, int people, double z, double heading)
            {
                Type = small ? "small_fishing" : "sloop";
                Id = id;
                Installed = small ? 0 : id == "p" ? 2 : 1;
                Hull = HullDesign.Find(Type).MaxHull;
                Z = z;
                Heading = heading;
                var ids = new string[people];
                Crew = new CrewMember[people];
                for (int i = 0; i < people; i++)
                {
                    ids[i] = id + i;
                    Crew[i] = CrewMember.Create(ids[i], "船员", small || i > 0 ? "deckhand" : "gunner",
                        traitIds: new[] { "trait_former_navy" });
                }
                Roster = CrewWatch.Open(id, 0, 4, ids, Crew, new WatchDuty(false));
            }

            public BattleSide Side(long tick, int loaded, bool offline)
            {
                var fields = FishingBoat.AtBerth(IslandChart.Town, Type).ExportSnapshot().ToFields();
                fields["lastTick"] = tick;
                fields["x"] = X;
                fields["z"] = Z;
                fields["heading"] = Heading;
                fields["anchored"] = Speed == 0;
                fields["east"] = Speed;
                var contact = new CombatContact("trial", Id, Type, 0, WeatherModel.Coastal,
                    VesselSnapshot.FromFields(fields), Installed, loaded, Sunk, HullWork.None);
                return new BattleSide(contact, Hull, offline ? null : Roster, Crew, Shells, Chains, Grapes);
            }

            public void Apply(BattleShot shot, int loss)
            {
                Hull = Math.Max(0, Hull - loss);
                if (shot.Round == Solid) Shells -= shot.Spent;
                if (shot.Round == Chain) Chains -= shot.Spent;
                if (shot.Round == Grape) Grapes -= shot.Spent;
            }
        }

        private sealed class Scene
        {
            public readonly WeatherClock Clock = new WeatherClock(0, 0, WeatherModel.Coastal);
            public Vessel Us, Them;
            public BattleState State;
            public BattleView View => State.Read(Frame());
            public Scene(double distance = 90, bool small = false, int people = 1, int enemy = 1)
            {
                Us = new Vessel("p", small, people, 200, 90);
                Them = new Vessel("e", false, enemy, 200 + distance, 270);
                State = BattleState.Start("encounter", Frame());
            }

            public BattleFrame Frame(bool offline = false) => new BattleFrame(Clock.Current,
                Us.Side(Clock.Tick, State?.PlayerLoaded ?? 0, offline),
                Them.Side(Clock.Tick, State?.EnemyLoaded ?? 0, offline));

            public void Prepare()
            {
                Clock.Advance();
                WatchConditions Sample(long t) => new WatchConditions(t, 4, 0, 12000, false, false);
                Us.Roster.Advance(Clock.Tick, Sample);
                Them.Roster.Advance(Clock.Tick, Sample);
            }

            public void Commit(BattleChange change)
            {
                if (!change.Advanced) Assert.Fail("frame " + Clock.Tick + " " + change.Status);
                Us.Apply(change.PlayerShot, change.PlayerDamage);
                Them.Apply(change.EnemyShot, change.EnemyDamage);
                State = change.Next;
            }

            public BattleChange Run(BattleAction action = BattleAction.None, int slot = 0,
                Ammunition type = Ammunition.Empty, long sequence = 0)
            {
                Prepare();
                var command = action == BattleAction.None ? default : new BattleCommand(action, Clock.Tick,
                    sequence == 0 ? State.LastSequence + 1 : sequence, slot, type);
                var result = State.Advance(Frame(), command);
                Commit(result);
                return result;
            }

            public void Until(long tick)
            {
                while (Clock.Tick < tick) Run();
            }

            public void Restore()
            {
                string json = SaveJson.Stringify(State.Encode());
                State = BattleState.Decode(SaveJson.ParseDict(json), Frame(true));
                Assert.AreEqual(json, SaveJson.Stringify(State.Encode()));
                Assert.NotNull(View);
            }
        }

        [Test]
        public void SameTickFireUsesBothGunnersAndCanRetryFromTheUnchangedInput()
        {
            var s = new Scene();
            s.Until(49);
            s.Run(BattleAction.Load, 0, Solid);
            Assert.AreEqual(3, s.View.Solid);
            Assert.AreEqual(4, s.Us.Shells);
            s.Until(200);
            s.Restore();
            Assert.AreEqual(150, s.View.Slots[0].Progress);
            Assert.AreEqual(150, s.View.EnemySlots[0].Progress);
            s.Until(349);
            Assert.AreEqual(0, s.State.PlayerLoaded);
            string before = SaveJson.Stringify(s.State.Encode());
            s.Prepare();
            var input = s.Frame();
            var fire = new BattleCommand(BattleAction.Fire, 350, 2, 0, Solid);
            var change = s.State.Advance(input, fire);
            var retry = s.State.Advance(input, fire);
            Assert.AreEqual(before, SaveJson.Stringify(s.State.Encode()));
            Assert.AreEqual(SaveJson.Stringify(change.Next.Encode()), SaveJson.Stringify(retry.Next.Encode()));
            Assert.IsTrue(change.Advanced && change.Record);
            Assert.AreEqual(Verdict.Accepted, change.Status);
            Assert.AreEqual(1, change.PlayerShot.FiredMask);
            Assert.AreEqual(1, change.EnemyShot.HitMask);
            Assert.AreEqual(12, change.EnemyDamage);
            Assert.AreEqual(12, change.PlayerDamage);
            s.Commit(change);
            s.Restore();
            Assert.AreEqual(138, s.Us.Hull);
            Assert.AreEqual(3, s.Us.Shells);
            Assert.AreEqual(3, s.Them.Shells);
            Assert.AreEqual(3, s.View.Solid);
            Assert.IsFalse(s.State.Advance(input, fire).Advanced);
            Assert.AreEqual(Verdict.OldCommand, s.Run(BattleAction.Load, 0, Solid, 2).Status);
        }

        [Test]
        public void MovingOneGunnerPausesLeftAndCannotFireFromVacantSide()
        {
            var s = new Scene();
            s.Run(BattleAction.Load, 0, Solid);
            s.Until(51);
            Assert.AreEqual(50, s.View.Slots[0].Progress);
            s.Run(BattleAction.Load, 1, Chain);
            Assert.AreEqual(50, s.View.Slots[0].Progress);
            Assert.AreEqual(1, s.View.Chain);
            s.Until(352);
            s.Restore();
            Assert.IsFalse(s.View.Slots[0].Staffed);
            Assert.AreEqual("p0", s.View.Slots[1].CrewId);
            Assert.AreEqual(50, s.View.Slots[0].Progress);
            Assert.AreEqual(1, s.State.PlayerLoaded);
            Assert.AreEqual(Verdict.Vacant, s.Run(BattleAction.Fire, 0, Solid).Status);
            Assert.AreEqual(Verdict.OutOfArc, s.Run(BattleAction.Fire, 1, Chain).Status);
            s.Run(BattleAction.Assign, 0);
            s.Until(604);
            Assert.AreEqual(2, s.State.PlayerLoaded);
            Assert.AreEqual(Verdict.Vacant, s.Run(BattleAction.Fire, 1, Chain).Status);
            s.Run(BattleAction.Unload, 0);
            Assert.AreEqual(4, s.View.Solid);
            s.Restore();
            Assert.AreEqual(BattleOutcome.Surrender, s.Run(BattleAction.Surrender).Outcome);
            Assert.AreEqual(0, s.State.PlayerLoaded);
            Assert.AreEqual(2, s.View.Chain);
            Assert.AreEqual(2, s.Us.Chains);
            s.Restore();
        }

        [TestCase((int)Chain)]
        [TestCase((int)Grape)]
        public void SpecialShotRebindsCooldownAndDoesNotDirectlyChangeActors(int code)
        {
            var kind = (Ammunition)code;
            var s = new Scene();
            s.Run(BattleAction.Load, 0, kind);
            s.Until(300);
            var effect = s.Run(BattleAction.Fire, 0, kind);
            Assert.AreEqual(1, effect.PlayerShot.Hits);
            Assert.AreEqual(0, effect.EnemyDamage);
            Assert.AreEqual(150, s.Them.Hull);
            s.Restore();
            if (kind == Chain)
            {
                Assert.AreEqual(801, effect.EnemySailUntil);
                Assert.AreEqual(801, s.State.EnemySailUntil);
            }
            else
            {
                CollectionAssert.AreEqual(new[] { "e0" }, effect.EnemyInjured);
                Assert.AreEqual(100, s.Them.Crew[0].Stats.Health);
                Assert.IsFalse(s.View.EnemySlots[0].Staffed);
                s.Until(550);
                Assert.IsFalse(s.View.EnemySlots[0].Staffed);
                s.Run();
                Assert.IsTrue(s.View.EnemySlots[0].Staffed);
            }
        }

        [Test]
        public void BoardingRequiresContinuousClearanceSpeedAndAnEligibleParty()
        {
            var s = new Scene(5.3);
            s.Until(49);
            Assert.AreEqual(49, s.View.BoardTicks);
            Assert.IsFalse(s.View.CanBoard);
            s.Them.Speed = 1.01;
            Assert.AreEqual(Verdict.Busy, s.Run(BattleAction.Board).Status);
            Assert.AreEqual(0, s.View.BoardTicks);
            s.Them.Speed = 1;
            s.Until(99);
            Assert.AreEqual(49, s.View.BoardTicks);
            Assert.AreEqual(Verdict.Accepted, s.Run(BattleAction.Board).Status);
            Assert.IsTrue(s.View.Boarding);
            Assert.IsFalse(s.View.Slots[0].Staffed);
            s.Restore();
            s.Them.Z = 220;
            s.Run();
            Assert.IsFalse(s.View.Boarding);
            s.Them.Z = 205.3;
            s.Until(160);
            Assert.AreEqual(Verdict.Busy, s.Run(BattleAction.Board).Status);
            Assert.IsFalse(s.View.Boarding);
        }

        [TestCase(BattleAction.Accept, BattleOutcome.Prize)]
        [TestCase(BattleAction.Release, BattleOutcome.Release)]
        [TestCase(BattleAction.Surrender, BattleOutcome.Release)]
        public void PromptCanBeUsedOnceWithAnUnambiguousSettlement(BattleAction choice, BattleOutcome expected)
        {
            var s = new Scene(5.3);
            s.Until(50);
            Assert.IsTrue(s.View.Boarding);
            s.Until(74);
            Assert.AreEqual(Verdict.Busy, s.Run(BattleAction.Steady).Status);
            Assert.IsTrue(s.View.CanSteady);
            Assert.AreEqual(Verdict.Accepted, s.Run(BattleAction.Steady).Status);
            s.Restore();
            Assert.AreEqual(Verdict.Busy, s.Run(BattleAction.Steady).Status);
            s.Until(199);
            var last = s.Run();
            CollectionAssert.AreEqual(new[] { "e0" }, last.EnemyInjured);
            Assert.IsTrue(s.View.EnemySurrendered);
            Assert.AreEqual(250, s.View.OfferTicks);
            s.Restore();
            Assert.AreEqual(expected, s.Run(choice).Outcome);
            s.Restore();
            var final = s.State;
            s.Prepare();
            var repeat = final.Advance(s.Frame(), new BattleCommand(choice, s.Clock.Tick, 3));
            Assert.AreSame(final, repeat.Next);
            Assert.IsFalse(repeat.Advanced || repeat.Record);
            Assert.AreEqual(expected, repeat.Outcome);
            Assert.IsEmpty(repeat.EnemyInjured);
            Assert.AreEqual(0, repeat.PlayerShot.Spent);
        }

        [Test]
        public void LatePromptDrawsThreeRoundsNoExtraOpportunities()
        {
            var s = new Scene(5.3);
            s.Until(150);
            Assert.AreEqual(Verdict.Busy, s.Run(BattleAction.Steady).Status);
            s.Until(200);
            s.Restore();
            Assert.AreEqual(2, s.View.Round);
            s.Until(350);
            Assert.AreEqual(3, s.View.Round);
            s.Until(500);
            Assert.IsFalse(s.View.Boarding);
            Assert.AreEqual(BattleOutcome.None,s.State.Outcome);
            Assert.AreEqual(Verdict.Busy, s.Run(BattleAction.Board).Status);
        }

        [Test]
        public void DefeatAndRetreatRequireActualShipConditions()
        {
            var s = new Scene(5.3,true,1,2);
            Assert.AreEqual(Verdict.BadPosition, s.Run(BattleAction.Load, 0, Solid).Status);
            s.Until(50);
            Assert.IsTrue(s.View.Boarding);
            s.Until(199);
            var result = s.Run();
            Assert.AreEqual(BattleOutcome.Defeat, result.Outcome);
            CollectionAssert.AreEqual(new[] { "p0" }, result.PlayerInjured);
            s.Restore();

            s = new Scene(5.3,true,1,2);
            s.Until(50);
            s.Run(BattleAction.Retreat);
            Assert.IsFalse(s.View.Boarding);
            Assert.IsTrue(s.View.Retreating);
            Assert.AreEqual(BattleOutcome.None, s.State.Outcome);
            s.Them.Z = 501;
            s.Until(300);
            Assert.AreEqual(249, s.View.EscapeTicks);
            s.Them.Z = 500;
            s.Run();
            Assert.AreEqual(0, s.View.EscapeTicks);
            s.Them.Z = 501;
            s.Until(550);
            s.Restore();
            Assert.AreEqual(BattleOutcome.Escape, s.Run().Outcome);
            s.Restore();
        }

        [Test]
        public void SurrenderThresholdAndTimeoutAndWreckPrecedence()
        {
            var s = new Scene();
            s.Them.Hull = 49;
            s.Run(BattleAction.Load, 0, Solid);
            s.Until(300);
            Assert.AreEqual(12, s.Run(BattleAction.Fire, 0, Solid).EnemyDamage);
            Assert.AreEqual(37, s.Them.Hull);
            Assert.IsTrue(s.View.EnemySurrendered);
            s.Until(550);
            Assert.AreEqual(1, s.View.OfferTicks);
            Assert.AreEqual(BattleOutcome.Release, s.Run().Outcome);
            s.Restore();

            s = new Scene();
            s.Them.Hull = 37;
            s.Run();
            Assert.IsTrue(s.View.EnemySurrendered);
            s.Us.Sunk = true;
            s.Us.Hull = 0;
            Assert.AreEqual(BattleOutcome.Wreck, s.Run(BattleAction.Accept).Outcome);
            s.Restore();
            Assert.AreEqual(0, s.State.PlayerLoaded);
        }

        [Test]
        public void InvalidFrameAndDuplicateIntentCannotSkipThePhysicsClock()
        {
            var s = new Scene();
            var initial = s.State;
            Assert.AreEqual(Verdict.BadTick, initial.Advance(s.Frame()).Status);
            s.Prepare();
            s.Us.Shells--;
            var rejected = initial.Advance(s.Frame());
            Assert.AreSame(initial, rejected.Next);
            Assert.IsFalse(rejected.Advanced);
            s.Us.Shells++;
            Assert.IsFalse(initial.Advance(s.Frame(true)).Advanced);
            var deferred = initial.Advance(s.Frame(), new BattleCommand(BattleAction.Surrender, 2, 1));
            Assert.AreEqual(Verdict.BadTick, deferred.Status);
            Assert.AreEqual(0, deferred.Next.LastSequence);
            s.Commit(deferred);
            Assert.AreEqual(Verdict.Accepted, s.Run(BattleAction.Load, 0, Solid).Status);
            Assert.AreEqual(Verdict.OldCommand, s.Run(BattleAction.Surrender, sequence: 1).Status);
            Assert.AreEqual(BattleOutcome.None, s.State.Outcome);
        }

        [Test]
        public void DecodeRejectsCounterPartyClockProgressAndInventorySubstitution()
        {
            var s = new Scene();
            s.Run(BattleAction.Load, 0, Solid);
            s.Until(151);
            s.Restore();
            void Reject(Action<Dictionary<string, object>> change)
            {
                var encoded = s.State.Encode();
                change(encoded);
                Assert.Throws<FormatException>(() => BattleState.Decode(encoded, s.Frame(true)));
            }
            Dictionary<string, object> Us(Dictionary<string, object> data) => (Dictionary<string, object>)data["player"];
            List<object> Slot(Dictionary<string, object> data) => (List<object>)((List<object>)Us(data)["slots"])[0];
            Reject(d => d["extra"] = 1L);
            Reject(d => d["version"] = 2L);
            Reject(d => d["world"] = "other");
            Reject(d => d["tick"] = 152L);
            Reject(d => d["start"] = 152L);
            Reject(d => d["sequence"] = 0L);
            Reject(d => d["round"] = 1L);
            Reject(d => d["steady"] = true);
            Reject(d => d["used"] = 1L);
            Reject(d => d["offered"] = 152L);
            Reject(d => d["escape"] = 250L);
            Reject(d => d["player"] = d["enemy"]);
            Reject(d => Us(d)["east"] = 0L);
            Reject(d => Us(d)["hull"] = 1L);
            Reject(d => Us(d)["solid"] = 5L);
            Reject(d => Us(d)["roster"] = new List<object>());
            Reject(d => Us(d)["selected"] = 2L);
            Reject(d => Slot(d)[0] = 7L);
            Reject(d => Slot(d)[1] = 151L);
            Reject(d => Slot(d)[1] = 1.5);
            Reject(d => Slot(d)[2] = 350L);
            s.Restore();
        }

        [TestCase(150, 138)]
        [TestCase(5, 0)]
        [TestCase(0, 0)]
        public void IncomingSolidProvidesFullRequestEvenForPatchedZeroHull(int current, int remaining)
        {
            var s = new Scene();
            s.Us.Hull = current;
            s.Until(349);
            var result = s.Run();
            Assert.AreEqual(1, result.EnemyShot.Hits);
            Assert.AreEqual(12, result.PlayerDamage);
            Assert.AreEqual(remaining, s.Us.Hull);
            s.Restore();
        }

        [Test]
        public void EnemyRetreatPersistsButNeverAutomaticallyAwardsGoods()
        {
            var s = new Scene(enemy: 0);
            s.Them.Shells = s.Them.Chains = s.Them.Grapes = 0;
            s.State = BattleState.Start("empty", s.Frame());
            s.Until(50);
            Assert.IsTrue(s.State.EnemyRetreating);
            s.Restore();
            Assert.IsTrue(s.View.EnemyRetreating);
            s.Until(5999);
            Assert.AreEqual(BattleOutcome.None, s.State.Outcome);
            Assert.AreEqual(BattleOutcome.Escape, s.Run().Outcome);
            s.Restore();
        }

        [Test]
        public void LegalButMissedBroadsideStillConsumesAnItem()
        {
            var s = new Scene(170);
            s.Us.Heading = 115;
            s.Run(BattleAction.Load, 0, Solid);
            s.Until(300);
            var result = s.Run(BattleAction.Fire, 0, Solid);
            Assert.AreEqual(Verdict.Accepted, result.Status);
            Assert.AreEqual(1, result.PlayerShot.Spent);
            Assert.AreEqual(0, result.PlayerShot.Hits);
            Assert.AreEqual(0, result.EnemyDamage);
            Assert.AreEqual(3, s.Us.Shells);
            s.Restore();
        }

        [Test]
        public void ThirdRoundAndSurrenderCanBeRestoredWithTwoFighters()
        {
            var s = new Scene(5.3, people: 2, enemy: 2);
            s.Until(175);
            Assert.AreEqual(Verdict.Busy, s.Run(BattleAction.Steady).Status);
            s.Until(225);
            Assert.AreEqual(Verdict.Accepted, s.Run(BattleAction.Steady).Status);
            s.Until(350);
            s.Restore();
            Assert.AreEqual(3,s.View.Round);
            Assert.AreEqual(1,s.View.PlayerWins);
            s.Until(500);
            Assert.IsTrue(s.View.EnemySurrendered);
            s.Restore();
            Assert.AreEqual(BattleOutcome.Prize, s.Run(BattleAction.Accept).Outcome);
            s.Restore();
        }
        [TestCase(49)]
        [TestCase(50)]
        public void RetreatCannotStartAnAutomaticBoardingRoundOnTheDecisionTick(int issued)
        {
            var s = new Scene(5.3);
            s.Until(issued - 1);
            var change = s.Run(BattleAction.Retreat);
            Assert.AreEqual(Verdict.Accepted, change.Status);
            s.Until(50);
            Assert.IsTrue(s.View.Retreating);
            Assert.IsFalse(s.View.Boarding);
            s.Restore();
            s.Until(100);
            s.Restore();
            Assert.IsFalse(s.View.Boarding || s.View.CanBoard);
            Assert.AreEqual(BattleOutcome.None, s.View.Outcome);
            s.Them.Z = 520;
            s.Until(350);
            Assert.AreEqual(BattleOutcome.Escape, s.View.Outcome);
            s.Restore();
        }

        [TestCase(false, false, BattleOutcome.Escape)]
        [TestCase(false, true, BattleOutcome.Escape)]
        [TestCase(true, false, BattleOutcome.Wreck)]
        [TestCase(true, true, BattleOutcome.Wreck)]
        public void MooringPrecedesSimultaneousFireButNotOwnWreck(bool wreck, bool enemySunk, BattleOutcome result)
        {
            var s = new Scene();
            s.Until(49);
            s.Run(BattleAction.Load, 0, Solid);
            s.Until(349);
            s.Restore();
            var initial = s.State;
            var saved = SaveJson.Stringify(initial.Encode());
            s.Us.Sunk = wreck;
            s.Them.Sunk = enemySunk;
            if (wreck) s.Us.Hull = 0;
            if (enemySunk) s.Them.Hull = 0;
            s.Prepare();
            var frame = s.Frame();
            var fire = new BattleCommand(BattleAction.Fire, 350, 2, 0, Solid);
            var change = initial.Advance(frame, fire, moored: true);
            Assert.AreEqual(saved, SaveJson.Stringify(initial.Encode()));
            Assert.AreEqual(SaveJson.Stringify(change.Next.Encode()),
                SaveJson.Stringify(initial.Advance(frame, fire, true).Next.Encode()));
            Assert.IsTrue(change.Advanced && change.Record);
            Assert.AreEqual(Verdict.Invalid, change.Status);
            Assert.AreEqual(result, change.Outcome);
            Assert.AreEqual(1, change.Next.LastSequence);
            Assert.AreEqual(0, change.PlayerShot.Spent + change.EnemyShot.Spent);
            Assert.AreEqual(0, change.PlayerDamage + change.EnemyDamage);
            Assert.IsEmpty(change.PlayerInjured);
            Assert.IsEmpty(change.EnemyInjured);
            s.Commit(change);
            s.Restore();
            Assert.AreEqual(4, s.View.Solid);
            Assert.AreEqual(0, s.State.PlayerLoaded + s.State.EnemyLoaded);
            Assert.IsFalse(s.View.Boarding || s.View.EnemySurrendered || s.View.Retreating);
            Assert.IsFalse(s.State.Advance(frame, fire, true).Advanced);
        }

        [Test]
        public void MooringClearsPendingSurrenderAndReturnsLoadedRounds()
        {
            var s = new Scene();
            s.Run(BattleAction.Load, 0, Solid);
            s.Until(301);
            Assert.AreEqual(1, s.State.PlayerLoaded);
            s.Them.Hull = 37;
            s.Run();
            Assert.IsTrue(s.View.EnemySurrendered);
            s.Prepare();
            var proposed = new BattleCommand(BattleAction.Accept, s.Clock.Tick, 2);
            var change = s.State.Advance(s.Frame(), proposed, moored: true);
            Assert.AreEqual(Verdict.Invalid, change.Status);
            Assert.AreEqual(BattleOutcome.Escape, change.Outcome);
            s.Commit(change);
            s.Restore();
            Assert.IsFalse(s.View.EnemySurrendered);
            Assert.AreEqual(0, s.State.PlayerLoaded);
            Assert.AreEqual(4, s.View.Solid);
        }

        [Test]
        public void MooringDuringBoardingEndsWithoutFinishingOrWoundingAnyone()
        {
            var s = new Scene(5.3);
            s.Until(199);
            Assert.IsTrue(s.View.Boarding);
            s.Prepare();
            var change = s.State.Advance(s.Frame(), moored: true);
            Assert.AreEqual(BattleOutcome.Escape, change.Outcome);
            Assert.IsEmpty(change.PlayerInjured);
            Assert.IsEmpty(change.EnemyInjured);
            s.Commit(change);
            s.Restore();
            Assert.AreEqual(0, s.View.Round);
            Assert.IsFalse(s.View.Boarding);
        }
    }
}
