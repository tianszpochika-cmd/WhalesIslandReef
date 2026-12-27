using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using NUnit.Framework;
using Whalebone.Agent;
using Whalebone.Systems.Crew;

namespace Save.Tests
{
    /// <summary>船员模块的独立边界测试，仅使用内存实体。</summary>
    public sealed class CrewTests
    {
        [Test]
        public void Crew_ReadOnlyIdentityAndTraits()
        {
            var ids = new List<string> { "trait_old_sailor" };
            var member = CrewMember.Create("sailor", "水手", traitIds: ids);
            ids.Clear();
            Assert.AreEqual(1, member.TraitIds.Count);
            Assert.Throws<NotSupportedException>(() => ((IList<string>)member.TraitIds).Clear());
            Assert.Throws<NotSupportedException>(() => ((IDictionary<SkillType, int>)member.Stats.Skills).Clear());
            Assert.Throws<NotSupportedException>(() => ((IDictionary<string, int>)member.Relations).Clear());
            Assert.Throws<ArgumentException>(() => CrewMember.Create("a", "水手", traitIds: new[] { "oops" }));
            Assert.Throws<ArgumentException>(() => CrewMember.Create("a", "水手", traitIds: new[] { "trait_loyal", "trait_loyal" }));
        }

        [Test]
        public void Crew_AffinityIsValidatedAgainAndClamped()
        {
            var member = CrewMember.Create("a", "水手");
            var token = member.BeginConversation();
            foreach (int n in new[] { -11, 11, int.MaxValue })
                Assert.Throws<ArgumentOutOfRangeException>(() => member.CommitDialogue(token, "出海", "是", n));
            Assert.AreEqual(0, member.Memory.ExportSnapshot().TurnCount);
            for (int i = 0; i < 10; i++) Assert.AreEqual(10, member.CommitDialogue(token, "出海", "是", 10));
            Assert.AreEqual(0, member.CommitDialogue(token, "回港", "好", 1));
            Assert.AreEqual(100, member.Stats.Affinity);
            for (int i = 0; i < 21; i++) member.CommitDialogue(token, "回港", "好", -10);
            Assert.AreEqual(-100, member.Stats.Affinity);
            Assert.IsTrue(member.Stats.IsBranchLocked("plead"));
            member.EndConversation(token);
        }

        [Test]
        public void Crew_OrdersRequireRoleAndAuthority()
        {
            var member = CrewMember.Create("a", "水手");
            Assert.AreEqual(CrewDecision.WrongRole, member.CheckCommand("steer", true));
            Assert.AreEqual(CrewDecision.Unauthorized, member.TryVolunteer("helmsman", false));
            Assert.AreEqual("deckhand", member.Role);
            Assert.AreEqual(CrewDecision.Allowed, member.TryVolunteer("helmsman", true));
            Assert.AreEqual(CrewDecision.UnknownAction, member.CheckCommand("cheat", true));
            foreach (string command in new[] { "steer", "trim_sail", "drop_anchor", "weigh_anchor", "report" })
            {
                Assert.AreEqual(CrewDecision.Unauthorized, member.CheckCommand(command, false));
                Assert.AreEqual(CrewDecision.Allowed, member.CheckCommand(command, true));
            }
            Assert.AreEqual(CrewDecision.Allowed, member.TryVolunteer("lookout", true));
            member.RelieveHelm();
            Assert.AreEqual("lookout", member.Role);
            Assert.AreEqual(CrewDecision.WrongRole, member.CheckCommand("drop_anchor", true));
            Assert.AreEqual(CrewDecision.Allowed, member.CheckCommand("report", true));
        }

        [Test]
        public void Crew_ExhaustionBlocksDutyButAllowsRelief()
        {
            var member = CrewMember.Create("a", "水手", "helmsman");
            member.Stats.TickDaily(fatigueDelta: 80);
            Assert.AreEqual(CrewDecision.TooTired, member.CheckCommand("steer", true));
            member.RelieveHelm();
            Assert.AreEqual("deckhand", member.Role);
            Assert.AreEqual(CrewDecision.TooTired, member.TryVolunteer("helmsman", true));
            Assert.Throws<ArgumentOutOfRangeException>(() => member.Stats.TickDaily(40, float.NaN));
            Assert.AreEqual(60, member.Stats.Morale);
            member.Stats.TickDaily(fatigueDelta: -25);
            Assert.AreEqual(CrewDecision.Allowed, member.TryVolunteer("helmsman", true));
        }

        [Test]
        public void Crew_TraitsModifyChecksWithoutStackingOnLoad()
        {
            var member = CrewMember.Create("a", "水手", traitIds: new[] { "trait_old_sailor", "trait_greedy" });
            member = new CrewMember(new CrewMember(member.Capture()).Capture());
            Assert.AreEqual(1, member.Stats.Skills[SkillType.Sailing]);
            Assert.AreEqual(2, member.Stats.EffectiveSkill(SkillType.Sailing));
            Assert.AreEqual(1.5f, member.Stats.EffectiveSkill(SkillType.Navigation));
            Assert.AreEqual(.05f, member.Stats.GetMutinyRisk(), .00001f);
        }

        [Test]
        public void Crew_DangerAndInjuryAreDistinct()
        {
            var data = CrewMember.Create("a", "水手").Capture();
            data.Loyalty = 10;
            data.Morale = 10;
            var tired = new CrewMember(data);
            Assert.AreEqual(MutinyRisk.Critical, tired.Stats.Warning);
            Assert.AreEqual(CrewDecision.Refused, tired.CheckCommand("trim_sail", true));
            data.Health = 20;
            Assert.AreEqual(CrewDecision.Unfit, new CrewMember(data).CheckCommand("trim_sail", true));
            data.Health = float.NaN;
            Assert.Throws<ArgumentOutOfRangeException>(() => new CrewMember(data));
        }

        private sealed class Immediate : ILLMClient
        {
            public string Name => "reply";
            public bool Available => true;
            public Task<string> CompleteAsync(string system, string user) => Task.FromResult(
                "{\"speech\":\"听到了。\",\"emotion\":\"happy\",\"action\":\"none\",\"affinity_change\":5}");
        }

        [Test]
        public void Crew_RetiredOrReplacedConversationCannotCommit()
        {
            var member = CrewMember.Create("a", "水手");
            using (var session = new DialogueSession(member, new Immediate(), canCommit: () => false))
                Assert.Catch<OperationCanceledException>(() => session.SpeakAsync("暂离").GetAwaiter().GetResult());
            Assert.AreEqual(0, member.Stats.Affinity);
            Assert.AreEqual(0, member.Memory.ExportSnapshot().TurnCount);
            var old = member.BeginConversation();
            var next = member.BeginConversation();
            Assert.IsTrue(old.IsCancellationRequested);
            member.EndConversation(old);
            Assert.IsFalse(next.IsCancellationRequested);
            Assert.Throws<OperationCanceledException>(() => member.CommitDialogue(old, "出海", "是", 1));
            member.Retire();
            Assert.IsTrue(next.IsCancellationRequested);
            Assert.Throws<OperationCanceledException>(() => member.CommitDialogue(next, "出海", "是", 1));
            Assert.AreEqual(0, member.Memory.ExportSnapshot().TurnCount);
            Assert.AreEqual(0, member.Stats.Affinity);
        }

        [Test]
        public void Crew_ContextKeepsRecentPledgesPrivatePerMember()
        {
            var first = CrewMember.Create("hidden-id", "米格尔", "lookout", "spa", new[] { "trait_old_sailor" });
            var second = CrewMember.Create("b", "凯恩");
            first.Memory.RecordEvent("private", "秘密账目", 1);
            for (int i = 0; i < 6; i++) first.Memory.RecordEvent("captain_pledge", "承诺" + i, .95f);
            for (int i = 0; i < 20; i++) first.Memory.RecordDialogue("对话" + i + new string('帆', 512), "收到");
            string context = CrewAgent.BuildContext(first);
            Assert.LessOrEqual(context.Length, 4000);
            foreach (string required in new[] { "1675", "米格尔", "瞭望员", "西班牙", "老水手", "承诺3", "承诺4", "承诺5", "对话19" })
                StringAssert.Contains(required, context);
            foreach (string forbidden in new[] { "hidden-id", "秘密账目", "承诺2", "affinity_change", "忠诚60" })
                StringAssert.DoesNotContain(forbidden, context);
            StringAssert.DoesNotContain("承诺", CrewAgent.BuildContext(second));
        }
    }
}
