using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Whalebone.Systems.Crew;

namespace Save.Tests
{
    /// <summary>开局配额、入队候选、日结及技能效果。旧档不重新分配。</summary>
    public sealed class CrewRecruitmentTests
    {
        private static readonly string[] EventIds =
            { "mutiny", "storm", "illness", "drink", "leave_ship", "cargo_loss", "bribe" };

        [Test]
        public void Recruitment_QuotasAndExclusionsAcrossSeeds()
        {
            var all = new HashSet<string>();
            var sizes = new HashSet<int>();
            var physical = new HashSet<string>
                { "trait_strong", "trait_weak", "trait_lung_disease", "trait_good_eyes", "trait_good_stomach" };
            for (int seed = 0; seed < 1024; ++seed)
            {
                var rng = new Random(seed);
                foreach (bool veteran in new[] { false, true })
                {
                    var ids = CrewRecruitment.RollTraits(rng, veteran);
                    int body = ids.Count(physical.Contains);
                    Assert.IsTrue(ids.Count >= 3 && ids.Count <= 4 && ids.Distinct().Count() == ids.Count &&
                        body >= 1 && body <= 2 && ids.Count - body >= 1 && ids.Count - body <= 2,
                        "seed " + seed);
                    Assert.IsFalse(ids.Contains("trait_strong") && ids.Contains("trait_weak"));
                    if (veteran)
                        CollectionAssert.AreEqual(new[] { "trait_old_sailor" },
                            ids.Where(id => !physical.Contains(id) && TraitSeed.Find(id).Category != TraitCategory.Personality));
                    all.UnionWith(ids);
                    sizes.Add(ids.Count);
                }
            }
            CollectionAssert.AreEquivalent(TraitSeed.All.Select(t => t.Id), all);
            CollectionAssert.AreEquivalent(new[] { 3, 4 }, sizes);
        }

        [Test]
        public void Recruitment_PrimarySkillsPersistWhenRolesChange()
        {
            var jobs = new Dictionary<string, SkillType>
            {
                ["deckhand"] = SkillType.Sailing, ["helmsman"] = SkillType.Sailing, ["lookout"] = SkillType.Navigation,
                ["medic"] = SkillType.Medicine, ["gunner"] = SkillType.Gunnery, ["carpenter"] = SkillType.Carpentry,
                ["cook"] = SkillType.Cookery
            };
            foreach (var job in jobs)
            {
                var a = CrewRecruitment.Candidate("a", "候选", job.Key, "fra", 1675);
                var b = CrewRecruitment.Candidate("a", "候选", job.Key, "fra", 1675);
                CollectionAssert.AreEqual(a.TraitIds, b.TraitIds);
                Assert.AreEqual(8, a.Stats.Skills.Count);
                Assert.AreEqual(2, a.Stats.Skills[job.Value]);
                Assert.AreEqual(9, a.Stats.Skills.Values.Sum());
                Assert.AreEqual(CrewDecision.Allowed, a.TryVolunteer("lookout", true));
                var restored = new CrewMember(a.Capture());
                Assert.AreEqual("lookout", restored.Role);
                foreach (var pair in b.Stats.Skills)
                {
                    Assert.AreEqual(pair.Value, restored.Stats.Skills[pair.Key]);
                    Assert.AreEqual(b.Stats.EffectiveSkill(pair.Key), restored.Stats.EffectiveSkill(pair.Key));
                }
            }
            Assert.Throws<ArgumentException>(() => CrewRecruitment.Candidate("a", "候选", "trader", "eng", 1));
        }

        [Test]
        public void Recruitment_EveryTraitHasAnObservableEffect()
        {
            Assert.AreEqual(20, TraitSeed.All.Count);
            foreach (var t in TraitSeed.All)
            {
                var stats = CrewMember.Create("a", "候选", traitIds: new[] { t.Id }).Stats;
                stats.TickDaily(10, 10);
                bool different = stats.Morale != 70 || stats.Fatigue != 10 ||
                    stats.Skills.Keys.Any(s => stats.EffectiveSkill(s) != 1) ||
                    EventIds.Any(id => stats.EventModifier(id) != 0);
                Assert.IsTrue(different, t.Id);
            }
        }

        [Test]
        public void Recruitment_WorkAndRestAreDirectional()
        {
            var strong = CrewMember.Create("a", "水手", traitIds: new[] { "trait_strong", "trait_hearty" });
            var weak = CrewMember.Create("b", "水手", traitIds: new[] { "trait_weak" });
            strong.Stats.TickDaily(10, 70);
            weak.Stats.TickDaily(10, 70);
            Assert.AreEqual(63, strong.Stats.Fatigue, .001);
            Assert.AreEqual(70.5, strong.Stats.Morale, .001);
            Assert.AreEqual(80.5, weak.Stats.Fatigue, .001);
            Assert.AreEqual(CrewDecision.Allowed, strong.CheckCommand("trim_sail", true));
            Assert.AreEqual(CrewDecision.TooTired, weak.CheckCommand("trim_sail", true));
            strong.Stats.TickDaily(-2, -15);
            weak.Stats.TickDaily(-2, -15);
            Assert.AreEqual(48, strong.Stats.Fatigue, .001);
            Assert.AreEqual(65.5, strong.Stats.Morale, .001);
            Assert.AreEqual(65.5, weak.Stats.Fatigue, .001);
            Assert.AreEqual(CrewDecision.Allowed, weak.CheckCommand("trim_sail", true));
        }

        [Test]
        public void Recruitment_EventInputsRemainSeparateFromWarning()
        {
            var sailor = CrewMember.Create("a", "水手", traitIds:
                new[] { "trait_cautious", "trait_old_sailor", "trait_fugitive", "trait_greedy" });
            var stats = new CrewMember(new CrewMember(sailor.Capture()).Capture()).Stats;
            Assert.AreEqual(-.05f, stats.EventModifier("cargo_loss"), .00001);
            Assert.AreEqual(-.10f, stats.EventModifier("storm"), .00001);
            Assert.AreEqual(.02f, stats.EventModifier("mutiny"), .00001);
            Assert.AreEqual(.05f, stats.EventModifier("leave_ship"), .00001);
            Assert.AreEqual(.05f, stats.GetMutinyRisk(), .00001);
            Assert.Throws<ArgumentException>(() => stats.EventModifier("unknown"));
        }

        [Test]
        public void Recruitment_LegacyTraitsAreNeverRerolled()
        {
            var legacy = CrewMember.Create("a", "水手", traitIds: new[] { "trait_strong", "trait_weak" });
            var restored = new CrewMember(legacy.Capture());
            CollectionAssert.AreEqual(legacy.TraitIds, restored.TraitIds);
            restored.Stats.TickDaily(0, 20);
            Assert.AreEqual(21, restored.Stats.Fatigue, .0001);
        }
    }
}
