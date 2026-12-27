using System;
using System.Linq;
using NUnit.Framework;
using Whalebone.Systems.Crew;

namespace Save.Tests
{
    /// <summary>薪酬反应只消费经济模块已经批准的事实。原对象在提交前不能被预览改动。</summary>
    public sealed class CrewPayTests
    {
        private static CrewPayment Wages(string id = "p") => new CrewPayment("a", id, 4, 4, 0, 0, false, 1, 60001);

        [Test]
        public void Pay_CandidateIsIsolatedAndPublishesOnce()
        {
            var member = CrewMember.Create("a", "船员");
            var memory = member.Memory;
            var stats = member.Stats;
            var session = member.BeginConversation();
            var plan = CrewPayReaction.Seal(member, Wages());
            var prior = plan.Before;
            var proposed = plan.After;
            Assert.AreEqual(60, prior.Morale);
            Assert.AreEqual(62, proposed.Morale);
            Assert.AreEqual(61, proposed.Loyalty);
            Assert.AreEqual(60, member.Stats.Morale);
            Assert.AreEqual(0, member.Memory.ExportSnapshot().Events.Count);
            proposed.Memory.Events.Clear();
            prior.Loyalty = proposed.Morale = 0;
            Assert.IsTrue(plan.Validate(member));
            Assert.IsTrue(plan.Publish());
            Assert.IsFalse(plan.Publish());
            Assert.IsFalse(plan.Validate(member));
            Assert.AreSame(stats, member.Stats);
            Assert.AreSame(memory, member.Memory);
            Assert.AreEqual(62, stats.Morale);
            Assert.AreEqual(61, stats.Loyalty);
            Assert.AreEqual(1, member.CommitDialogue(session, "收到没有", "收到了", 1));
            member.EndConversation(session);
            var saved = member.Memory.ExportSnapshot().Events.Single();
            Assert.AreEqual("payroll:p", saved.Kind);
            Assert.AreEqual(plan.After.Memory.Events.Single().Time, saved.Time);
            Assert.AreEqual(plan.Result.EventText, saved.Text);
        }

        [Test]
        public void Pay_RefusalShareAndRewardUseDifferentFacts()
        {
            var member = CrewMember.Create("a", "水手");
            var denied = CrewPayReaction.Seal(member, new CrewPayment("a", "x", 4, 0, 0, 0, true, 1, 100));
            var share = CrewPayReaction.Seal(member, new CrewPayment("a", "y", 4, 4, 3, 3, false, 1, 100));
            var extra = CrewPayReaction.Seal(member, new CrewPayment("a", "z", 4, 4, 3, 3, false, 1, 100, true));
            Assert.AreEqual(-12, denied.Result.MoraleDelta);
            Assert.AreEqual(-10, denied.Result.LoyaltyDelta);
            Assert.AreEqual(5, share.Result.MoraleDelta);
            Assert.AreEqual(3, share.Result.LoyaltyDelta);
            Assert.AreEqual(8, extra.Result.MoraleDelta);
            Assert.AreEqual(5, extra.Result.LoyaltyDelta);
            Assert.IsTrue(denied.Publish());
            Assert.IsFalse(share.Validate(member));
            Assert.IsFalse(extra.Publish());
            Assert.AreEqual(48, member.Stats.Morale);
            Assert.AreEqual(50, member.Stats.Loyalty);
            Assert.AreEqual(0, member.Stats.Affinity);
            Assert.AreEqual(1, member.Memory.ExportSnapshot().Events.Count);
        }

        [Test]
        public void Pay_RejectsForeignLateOrRetiredResponses()
        {
            var member = CrewMember.Create("a", "水手");
            var proposal = CrewPayReaction.Seal(member, Wages());
            Assert.IsFalse(proposal.Validate(CrewMember.Create("a", "水手")));
            member.Memory.RecordEvent("note", "临时事件", .5f);
            Assert.IsFalse(proposal.Publish());
            var latest = CrewPayReaction.Seal(member, Wages());
            member.Retire();
            Assert.IsFalse(latest.Publish());
            Assert.Throws<InvalidOperationException>(() => CrewPayReaction.Seal(member, Wages()));
            Assert.Throws<ArgumentException>(() => CrewPayReaction.Seal(CrewMember.Create("b", "水手"), Wages()));
        }

        [Test]
        public void Pay_ReloadNeverRepeatsOrRewritesSettlement()
        {
            var member = CrewMember.Create("a", "水手");
            Assert.IsTrue(CrewPayReaction.Seal(member, Wages()).Publish());
            var copy = new CrewMember(member.Capture());
            var repeated = CrewPayReaction.Seal(copy, Wages());
            Assert.IsTrue(repeated.Result.Replayed);
            Assert.AreEqual(0, repeated.Result.MoraleDelta);
            Assert.IsFalse(repeated.Publish());
            Assert.AreEqual(1, copy.Memory.ExportSnapshot().Events.Count);
            var changed = new CrewPayment("a", "p", 4, 0, 0, 0, true, 1, 60001);
            Assert.Throws<InvalidOperationException>(() => CrewPayReaction.Seal(copy, changed));
            Assert.Throws<ArgumentException>(() => copy.Memory.RecordEvent("payroll:forged", "x", .9f));
        }

        [Test]
        public void Pay_DeltasUseTraitsAndActualClippedValues()
        {
            var data = CrewMember.Create("a", "水手", traitIds: new[] { "trait_hearty" }).Capture();
            data.Loyalty = 99.75f;
            var member = new CrewMember(data);
            var initial = CrewPayReaction.Seal(member, Wages());
            Assert.AreEqual(2.1f, initial.Result.MoraleDelta, .0001f);
            Assert.AreEqual(.25f, initial.Result.LoyaltyDelta);
            data.Morale = 99;
            var final = CrewPayReaction.Seal(new CrewMember(data), Wages());
            Assert.AreEqual(1, final.Result.MoraleDelta);
            Assert.AreEqual(100, final.After.Morale);
        }

        [Test]
        public void Pay_BadAmountsAndDatesDoNotCreateClaims()
        {
            Assert.Throws<ArgumentException>(() => new CrewPayment("a", "p", 0, 0, 0, 0, false, 1, 2));
            Assert.Throws<ArgumentException>(() => new CrewPayment("a", "p", 2, 1, 0, 0, false, 1, 2));
            Assert.Throws<ArgumentException>(() => new CrewPayment("a", "p", 2, 0, 1, 1, true, 1, 2));
            Assert.Throws<ArgumentException>(() => new CrewPayment("a", "p", 2, 2, 1, 0, false, 1, 2));
            Assert.Throws<ArgumentException>(() => new CrewPayment("a", "p", 2, 2, 0, 0, false, 2, 2));
            Assert.Throws<ArgumentException>(() => new CrewPayment("a", "p", int.MaxValue, int.MaxValue, 1, 1, false, 1, 2));
            Assert.Throws<ArgumentException>(() => Wages("invalid token"));
        }
    }
}
