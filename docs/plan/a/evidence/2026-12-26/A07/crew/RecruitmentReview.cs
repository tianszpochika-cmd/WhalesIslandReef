using System;
using System.Collections.Generic;
using System.Linq;
using Whalebone.Systems.Crew;
using Whalebone.Systems.Save;

// 与游戏原始文件一起编译，检验实际 internal 入口，不依赖反射、游戏运行时或测试替身。
public static class RecruitmentReview
{
    const int Seeds = 1024;
    static readonly HashSet<string> Body = new HashSet<string> {
        "trait_strong", "trait_weak", "trait_lung_disease", "trait_good_eyes", "trait_good_stomach"
    };
    static readonly HashSet<string> Experience = new HashSet<string> {
        "trait_medic_apprentice", "trait_fallen_noble", "trait_former_navy",
        "trait_old_sailor", "trait_ex_privateer", "trait_fugitive", "trait_missionary"
    };
    static readonly Dictionary<string, SkillType> Jobs = new Dictionary<string, SkillType> {
        ["deckhand"] = SkillType.Sailing, ["helmsman"] = SkillType.Sailing, ["lookout"] = SkillType.Navigation,
        ["medic"] = SkillType.Medicine, ["gunner"] = SkillType.Gunnery, ["carpenter"] = SkillType.Carpentry,
        ["cook"] = SkillType.Cookery
    };

    // 按首轮审查时实际读取的旧 RollTraits 抽签顺序复现。沿用旧表分类，其他规则不变。
    static List<string> Earlier(Random random, bool veteran)
    {
        int count = random.Next(3, 5);
        int physical = count == 4 ? 2 : random.Next(1, 3);
        var body = new List<string>();
        var other = new List<string>();
        foreach (var t in TraitSeed.All)
        {
            if (t.Category == TraitCategory.Physical) body.Add(t.Id);
            else if (t.Category == TraitCategory.Personality ||
                     (!veteran && t.Category == TraitCategory.Experience)) other.Add(t.Id);
        }
        var result = new List<string>(count);
        if (veteran) result.Add("trait_old_sailor");
        for (int i = 0; i < physical; ++i)
        {
            string id = Take(body);
            result.Add(id);
            if (id == "trait_strong") body.Remove("trait_weak");
            if (id == "trait_weak") body.Remove("trait_strong");
        }
        while (result.Count < count) result.Add(Take(other));
        return result;

        string Take(List<string> pool)
        {
            int index = random.Next(pool.Count);
            string id = pool[index];
            pool.RemoveAt(index);
            return id;
        }
    }

    static void Check(bool valid, string detail)
    {
        if (!valid) throw new InvalidOperationException(detail);
    }

    static bool Quota(List<string> traits)
    {
        int body = traits.Count(Body.Contains);
        return body >= 1 && body <= 2 && traits.Count - body >= 1 && traits.Count - body <= 2;
    }

    static CrewMember RoundTrip(CrewMember original)
    {
        var written = CrewAgentCodec.ToRow(original.Capture());
        var restored = CrewAgentCodec.FromRow(written);
        Check(original.Id == restored.Id && original.Role == restored.Role &&
              original.DisplayName == restored.DisplayName && original.Culture == restored.Culture &&
              original.TraitIds.SequenceEqual(restored.TraitIds), "identity, role, or trait changed");
        Check(original.Stats.Morale == restored.Stats.Morale &&
              original.Stats.Fatigue == restored.Stats.Fatigue, "morale or fatigue changed");
        foreach (var skill in original.Stats.Skills.Keys)
            Check(original.Stats.Skills[skill] == restored.Stats.Skills[skill] &&
                original.Stats.EffectiveSkill(skill) == restored.Stats.EffectiveSkill(skill), "skill changed");
        return restored;
    }

    static void Run(bool before)
    {
        int failed = 0, fixed88 = 0, incorrect = 0, capQuota = 0, veteranQuota = 0, extraExp = 0, candidates = 0;
        var all = new HashSet<string>();
        var samples = new List<string>();
        for (int seed = 0; seed < Seeds; ++seed)
        {
            var rng = new Random(seed);
            var captain = before ? Earlier(rng, false) : CrewRecruitment.RollTraits(rng);
            var traits = before ? Earlier(rng, true) : CrewRecruitment.RollTraits(rng, veteran: true);
            foreach (var ids in new[] { captain, traits })
            {
                all.UnionWith(ids);
                Check(ids.Count >= 3 && ids.Count <= 4 && ids.Count == ids.Distinct().Count() &&
                      !(ids.Contains("trait_strong") && ids.Contains("trait_weak")), "count, unique or conflict seed " + seed);
            }
            if (!Quota(captain)) capQuota++;
            if (!Quota(traits)) veteranQuota++;
            if (!traits.Where(Experience.Contains).SequenceEqual(new[] { "trait_old_sailor" })) extraExp++;
            var sailor = CrewMember.Create("a", "水手", "deckhand", "eng", traits);
            sailor.Stats.TickDaily(28, 0);
            var restored = RoundTrip(sailor);
            float expected = traits.Contains("trait_hearty") ? 89.4f : 88f;
            float morale = restored.Stats.Morale;
            if (Math.Abs(morale - 88f) > .01f) fixed88++;
            if (Math.Abs(morale - expected) > .001f) incorrect++;
            if (before ? Math.Abs(morale - 88f) > .01f : Math.Abs(morale - expected) > .001f) failed++;
            if (seed == 5 || seed == 13)
                samples.Add(FormattableString.Invariant($"seed={seed} captain={string.Join(",",captain)} veteran={string.Join(",",traits)} morale={morale:F1}"));
            if (before) continue;
            foreach (var job in Jobs)
            {
                var member = CrewRecruitment.Candidate("c", "候选", job.Key, "fra", seed);
                Check(member.TraitIds.SequenceEqual(captain), "same seed identity mismatch");
                Check(member.Stats.Skills.Count == 8 && member.Stats.Skills.All(kv =>
                    kv.Value == (kv.Key == job.Value ? 2 : 1)), "job level " + job.Key);
                member.Stats.TickDaily(28, 11);
                Check(member.TryVolunteer("lookout", true) == CrewDecision.Allowed, "job change rejected");
                var candidate = RoundTrip(member);
                Check(candidate.Role == "lookout" && candidate.Stats.Skills.All(kv =>
                    kv.Value == (kv.Key == job.Value ? 2 : 1)), "role reallocated skills");
                candidates++;
            }
        }
        Console.WriteLine(before ? "[before: replay]" : "[after: actual CrewRecruitment]");
        Console.WriteLine($"pairs={Seeds} distinctTraits={all.Count} conflictOrDuplicateFailures=0");
        Console.WriteLine($"testMoraleFailures={failed} fixed88WouldFail={fixed88} effectMismatches={incorrect} veteranCodecRoundTrips={Seeds}");
        Console.WriteLine($"captainQuotaFailures={capQuota} veteranQuotaFailures={veteranQuota} veteranExperienceFailures={extraExp}");
        foreach (string sample in samples) Console.WriteLine(sample);
        Check(all.SetEquals(TraitSeed.All.Select(t => t.Id)) && all.Count == 20 && incorrect == 0, "coverage");
        if (before)
            Check(failed == 99 && capQuota > 0 && veteranQuota > 0 && extraExp > 0, "earlier findings not reproduced");
        else
        {
            Console.WriteLine($"candidateRoleAndCodecRoundTrips={candidates}");
            Check(failed == 0 && fixed88 > 0 && capQuota == 0 && veteranQuota == 0 &&
                  extraExp == 0 && candidates == Seeds * 7, "post-fix regression");
        }
    }

    public static void Verify()
    {
        Run(true);
        Run(false);
        var legacy = CrewMember.Create("legacy", "水手", traitIds: new[] { "trait_strong", "trait_weak" });
        legacy.Stats.TickDaily(0, 20);
        Check(Math.Abs(RoundTrip(legacy).Stats.Fatigue - 21f) < .001f, "legacy compatibility");
        Console.WriteLine("PASS old conflict preserved, all post-fix checks passed.");
    }
}
