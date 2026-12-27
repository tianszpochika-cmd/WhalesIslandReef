using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Whalebone.Systems.Crew
{
    /// <summary>当前技能枚举名同时用于 M0 玩家和船员存档。不得按本地化名称还原。</summary>
    public enum SkillType { Sailing, Navigation, Gunnery, Carpentry, Medicine, Cookery, Trading, Combat }

    /// <summary>预警仅供观察，事件发生与否由事件系统裁决。</summary>
    public enum MutinyRisk { Low, Warning, Critical }

    // 只接收事件所有者的事实类型。具体数值不由表现层、文本或事件发送者传入。
    internal enum CrewIncident { SailStrain, FogFatigue, Fight, Agitation, Quarrel, Discovery, Shipwreck }

    /// <summary>船员数值的唯一写者。读档只恢复基础技能，特质加成在查询时计算一次。</summary>
    public sealed class CrewStats
    {
        private readonly object _gate;
        private readonly Dictionary<SkillType, int> _skills = new Dictionary<SkillType, int>();
        private readonly Dictionary<string, float> _modifiers = new Dictionary<string, float>();
        private readonly Dictionary<string, float> _eventModifiers = new Dictionary<string, float>();
        private readonly float _mutinyBias;

        public string Id { get; }
        public float Morale { get; private set; }
        public float Loyalty { get; private set; }
        public float Health { get; private set; }
        public float Fatigue { get; private set; }
        public float Affinity { get; private set; }
        public IReadOnlyDictionary<SkillType, int> Skills { get; }

        internal CrewStats(CrewSnapshot data, object gate)
        {
            _gate = gate;
            Id = data.Id;
            Morale = RequireRange(data.Morale);
            Loyalty = RequireRange(data.Loyalty);
            Health = RequireRange(data.Health);
            Fatigue = RequireRange(data.Fatigue);
            Affinity = RequireRange(data.Affinity, -100);
            foreach (SkillType skill in Enum.GetValues(typeof(SkillType)))
            {
                int level = data.Skills == null ? 1 : data.Skills[skill];
                if (level < 0) throw new ArgumentOutOfRangeException(nameof(data.Skills));
                _skills.Add(skill, level);
            }
            if (data.Skills != null && data.Skills.Count != _skills.Count)
                throw new ArgumentException("未知技能");
            Skills = new ReadOnlyDictionary<SkillType, int>(_skills);
            foreach (string id in data.TraitIds)
            {
                var trait = TraitSeed.Find(id);
                foreach (var mod in trait.EventMods)
                {
                    _eventModifiers.TryGetValue(mod.Key, out float current);
                    _eventModifiers[mod.Key] = current + mod.Value;
                }
                foreach (var mod in trait.StatMods)
                {
                    // M0 的谨慎特质把两项事件差量存于 StatMods。每一特质以 EventMods 为准，只取一次。
                    if (mod.Key is "mutiny_risk" or "cargo_loss")
                    {
                        string key = mod.Key == "mutiny_risk" ? "mutiny" : mod.Key;
                        if (!trait.EventMods.ContainsKey(key))
                        {
                            _eventModifiers.TryGetValue(key, out float risk);
                            _eventModifiers[key] = risk + mod.Value;
                        }
                        continue;
                    }
                    _modifiers.TryGetValue(mod.Key, out float current);
                    _modifiers[mod.Key] = current + mod.Value;
                }
                // 预警沿用需求 §6。特质表的事件修正另由事件系统结算，避免重复叠加。
                if (id == "trait_greedy") _mutinyBias += .05f;
                if (id == "trait_loyal") _mutinyBias -= .05f;
            }
        }

        private static float RequireRange(float value, float min = 0)
            => value >= min && value <= 100 ? value : throw new ArgumentOutOfRangeException(nameof(value));

        private static float Clamp(float value, float min = 0) => Math.Max(min, Math.Min(100f, value));

        /// <summary>返回含特质加成的有效技能，保留半级等小数修正。</summary>
        public float EffectiveSkill(SkillType skill)
        {
            _modifiers.TryGetValue(skill.ToString().ToLowerInvariant(), out float delta);
            return Math.Max(0, _skills[skill] + delta);
        }

        /// <summary>返回事件系统可用的概率差量，不掷骰或改写事件。叛变预警有独立公式。</summary>
        public float EventModifier(string eventId)
        {
            if (eventId is not ("mutiny" or "storm" or "illness" or "drink" or "leave_ship" or
                "cargo_loss" or "bribe")) throw new ArgumentException("未知事件修正", nameof(eventId));
            return _eventModifiers.TryGetValue(eventId, out float value) ? value : 0;
        }

        private float AdjustPositive(float value, string modifier)
            => value > 0 && _modifiers.TryGetValue(modifier, out float rate)
                ? (float)Math.Min(100d, value * (1d + rate)) : value;

        /// <summary>额外营火恢复不替代正常值更，也不调用含士气副作用的每日结算。</summary>
        internal float RestByFire()
        {
            lock (_gate)
            {
                float before = Fatigue;
                Fatigue = Clamp(before - CampRestRules.Recovery);
                return before - Fatigue;
            }
        }

        /// <summary>整点只结算值更疲劳。特质作用于劳累，正常恢复不打折，不在此重复日结士气。</summary>
        internal void SettleWatch(int present, int worked, WatchConditions conditions)
        {
            if (!conditions.Valid || present < 0 || present > CrewWatch.Hour || worked < 0 || worked > present)
                throw new ArgumentOutOfRangeException(nameof(worked));
            lock (_gate)
            {
                float gain = conditions.Work * worked / (float)CrewWatch.Hour;
                float rest = conditions.Recovery * (present - worked) / (float)CrewWatch.Hour;
                Fatigue = Clamp(Fatigue + AdjustPositive(gain, "fatigue_max") - rest);
            }
        }

        // 试算只在候选角色上执行。无实际分红的成员仅按真实收到的工资计算。
        internal void ApplyPayment(CrewPayment receipt)
        {
            bool bonus = receipt.DividendPaid > 0;
            float morale = receipt.Refused ? -12 : !bonus ? 2 : receipt.Reward ? 8 : 5;
            float loyalty = receipt.Refused ? -10 : !bonus ? 1 : receipt.Reward ? 5 : 3;
            PublishPayment(Morale + AdjustPositive(morale, "morale_boost"), Loyalty + loyalty);
        }

        internal void WoundInBattle()
        {
            lock (_gate) Health=Math.Max(Math.Min(Health,1f),Clamp(Health-6));
        }

        internal void PublishPayment(float morale, float loyalty)
        {
            lock (_gate)
            {
                Morale = Clamp(morale);
                Loyalty = Clamp(loyalty);
            }
        }

        // 单个事件只试算其自身后果，不重复小时值更、日结或工资。
        internal void ApplyIncident(CrewIncident incident)
        {
            lock (_gate)
            {
                switch (incident)
                {
                    case CrewIncident.SailStrain:
                        Fatigue = Clamp(Fatigue + AdjustPositive(5, "fatigue_max"));
                        break;
                    case CrewIncident.FogFatigue:
                        Fatigue = Clamp(Fatigue + AdjustPositive(3, "fatigue_max"));
                        Morale = Clamp(Morale - 1);
                        break;
                    case CrewIncident.Fight:
                        Health = Clamp(Health - 3);
                        Morale = Clamp(Morale - 2);
                        break;
                    case CrewIncident.Agitation:
                        Loyalty = Clamp(Loyalty - 4);
                        Morale = Clamp(Morale - 2);
                        break;
                    case CrewIncident.Quarrel:
                        Morale = Clamp(Morale - 3);
                        Loyalty = Clamp(Loyalty - 1);
                        break;
                    case CrewIncident.Shipwreck:
                        // 被拖救者保留岗位、身份和记忆，伤病只影响游戏内的上岗能力。
                        Health = Math.Max(Math.Min(Health, 1f), Clamp(Health - 6));
                        Morale = Clamp(Morale - 5);
                        Fatigue = Clamp(Fatigue + AdjustPositive(7, "fatigue_max"));
                        break;
                    case CrewIncident.Discovery:
                        Morale = Clamp(Morale + AdjustPositive(3, "morale_boost"));
                        break;
                    default: throw new ArgumentOutOfRangeException(nameof(incident));
                }
            }
        }

        internal float ApplyAffinityChange(int proposal)
        {
            if (proposal < -10 || proposal > 10) throw new ArgumentOutOfRangeException(nameof(proposal));
            lock (_gate)
            {
                float before = Affinity;
                Affinity = Clamp(Affinity + proposal, -100);
                return Affinity - before;
            }
        }

        /// <summary>按既有每日规则结算。非有限输入整组拒绝，避免同时污染多个状态。</summary>
        public void TickDaily(float moraleDelta = 0, float fatigueDelta = 8)
        {
            if (float.IsNaN(moraleDelta) || float.IsInfinity(moraleDelta)
                || float.IsNaN(fatigueDelta) || float.IsInfinity(fatigueDelta))
                throw new ArgumentOutOfRangeException("每日结算输入");
            lock (_gate)
            {
                Morale = Clamp(Morale + AdjustPositive(moraleDelta, "morale_boost") - (Fatigue > 60 ? 3 : 0));
                Fatigue = Clamp(Fatigue + AdjustPositive(fatigueDelta, "fatigue_max"));
                if (Fatigue > 90) Morale = Clamp(Morale - 5);
            }
        }

        /// <summary>确定性的风险指标。禁止把它当作已经发生的叛变。</summary>
        public float GetMutinyRisk()
        {
            float risk = Math.Max(0, 40 - Loyalty) * .012f + Math.Max(0, 40 - Morale) * .006f
                + Math.Max(0, Fatigue - 70) * .004f + (Affinity < -50 ? .10f : 0) + _mutinyBias;
            return Math.Min(1, Math.Max(0, risk));
        }

        /// <summary>统一风险级别，表现层无须重新判断阈值。</summary>
        public MutinyRisk Warning => GetMutinyRisk() >= .35f ? MutinyRisk.Critical :
            GetMutinyRisk() >= .18f ? MutinyRisk.Warning : MutinyRisk.Low;

        /// <summary>求情与威胁分支由实际关系决定。</summary>
        public bool IsBranchLocked(string branch) =>
            (branch == "plead" && Affinity < -50) || (branch == "intimidate" && Loyalty > 70);

        internal void Capture(CrewSnapshot snapshot)
        {
            snapshot.Morale = Morale;
            snapshot.Loyalty = Loyalty;
            snapshot.Health = Health;
            snapshot.Fatigue = Fatigue;
            snapshot.Affinity = Affinity;
            snapshot.Skills = new Dictionary<SkillType, int>(_skills);
        }
    }
}
