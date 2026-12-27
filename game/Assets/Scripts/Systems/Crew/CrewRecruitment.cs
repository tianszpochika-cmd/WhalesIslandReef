using System;
using System.Collections.Generic;

namespace Whalebone.Systems.Crew
{
    /// <summary>只创建人员候选，加入船队、费用和存档须经招募流程确认。</summary>
    public static class CrewRecruitment
    {
        /// <summary>按身体与性格/经历两组抽取，旧档不经过此入口。固定老水手经历占用一个非身体名额。</summary>
        internal static List<string> RollTraits(Random random, bool veteran = false)
        {
            if (random == null) throw new ArgumentNullException(nameof(random));
            int count = random.Next(3, 5);
            int physical = count == 4 ? 2 : random.Next(1, 3);
            var body = new List<string>();
            var other = new List<string>();
            foreach (var t in TraitSeed.All)
            {
                // 老种子库按 8/8/4 存储。新角色按需求 §3.2 将三段职业背景计入经历。
                var group = t.Id is "trait_medic_apprentice" or "trait_former_navy" or "trait_fallen_noble"
                    ? TraitCategory.Experience : t.Category;
                if (group == TraitCategory.Physical) body.Add(t.Id);
                else if (group == TraitCategory.Personality || (!veteran && group == TraitCategory.Experience))
                    other.Add(t.Id);
            }
            var result = new List<string>(count);
            if (veteran) result.Add("trait_old_sailor");
            for (int i = 0; i < physical; ++i)
            {
                string id = Take(random, body);
                result.Add(id);
                if (id == "trait_strong") body.Remove("trait_weak");
                if (id == "trait_weak") body.Remove("trait_strong");
            }
            while (result.Count < count) result.Add(Take(random, other));
            return result;
        }

        private static string Take(Random random, List<string> pool)
        {
            if (pool.Count == 0) throw new InvalidOperationException("可抽取的特质不足");
            int index = random.Next(pool.Count);
            string id = pool[index];
            pool.RemoveAt(index);
            return id;
        }

        /// <summary>同一候选号与种子可重建同一背景。主岗技能只在候选生成时设置，换岗不重复加成。</summary>
        public static CrewMember Candidate(string id, string name, string role, string culture, int seed)
        {
            var primary = role switch
            {
                "helmsman" => SkillType.Sailing,
                "lookout" => SkillType.Navigation,
                "gunner" => SkillType.Gunnery,
                "carpenter" => SkillType.Carpentry,
                "medic" => SkillType.Medicine,
                "cook" => SkillType.Cookery,
                "deckhand" => SkillType.Sailing,
                _ => throw new ArgumentException("未知招募岗位", nameof(role))
            };
            var skills = new Dictionary<SkillType, int>();
            foreach (SkillType skill in Enum.GetValues(typeof(SkillType))) skills.Add(skill, skill == primary ? 2 : 1);
            return new CrewMember(new CrewSnapshot
            {
                Id = id, Name = name, Role = role, Culture = culture,
                TraitIds = RollTraits(new Random(seed)), Skills = skills
            });
        }
    }
}
