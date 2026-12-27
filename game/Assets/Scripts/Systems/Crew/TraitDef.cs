// ============================================================
// TraitDef —— 特质定义（纯数据，对应 DATA_MODELS §4）
//
// 归属：2 船员系统（Save 域仅负责建表与种子落库）
// 说明：
//   - statMods / eventMods 的 key 为参数名（自由文本约定，见下方"数值约定"）；
//   - M0 首批 20 条：身体 8 + 性格 8 + 经历 4（无疾病类，疾病 M1 引入）。
//
// 数值约定（与 CrewStats 的 stat 名对应）：
//   - 属性类（百分比 ±，如 -0.15 = -15%）：health_max / fatigue_max / morale_max /
//     loyalty_max / affinity_max / morale_boost / affinity_boost / mutiny_risk
//   - 技能类（绝对值，1.0 = +1 级）：sailing / navigation / gunnery / carpentry /
//     medicine / cookery / trading / combat
//   - 事件类（概率修正 ±）：mutiny / storm / illness / drink / leave_ship /
//     cargo_loss / bribe
// ============================================================

using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Whalebone.Systems.Crew
{
    /// <summary>特质大类（M0：身体 / 性格 / 经历；疾病 M1 追加）。</summary>
    public enum TraitCategory
    {
        Physical,     // 身体
        Personality,  // 性格
        Experience    // 经历
    }

    /// <summary>
    /// 特质定义（内存形态 = trait_defs 表一行）。
    /// </summary>
    public sealed class TraitDef
    {
        public string Id { get; }
        public string Name { get; }
        public TraitCategory Category { get; }
        public string Desc { get; }
        public ReadOnlyDictionary<string, float> StatMods { get; }
        public string PersonaNote { get; }
        public ReadOnlyDictionary<string, float> EventMods { get; }

        internal TraitDef(string id, string name, TraitCategory category, string desc,
                        string personaNote, Dictionary<string, float> statMods = null,
                        Dictionary<string, float> eventMods = null)
        {
            Id = id;
            Name = name;
            Category = category;
            Desc = desc;
            PersonaNote = personaNote;
            StatMods = new ReadOnlyDictionary<string, float>(statMods ?? new Dictionary<string, float>());
            EventMods = new ReadOnlyDictionary<string, float>(eventMods ?? new Dictionary<string, float>());
        }
    }
}
