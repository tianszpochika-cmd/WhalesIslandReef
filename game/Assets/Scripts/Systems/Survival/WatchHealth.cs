using System;
using System.Collections.Generic;
using Whalebone.Systems.Crew;

namespace Whalebone.Systems.Survival
{
    /// <summary>纯游戏标记。灰潮是虚构的航海负面状态，最高一档只提示未能恢复。</summary>
    public enum WatchCondition { Clear, Watch, GrayTide, Bruised, Recovering, Stalled }

    /// <summary>独立试验情境。没有现行事务能据这些选项收费、发药、造舱或调动船员。</summary>
    public readonly struct CareTrial
    {
        internal readonly int PestWatches;
        internal readonly string Medic;
        internal readonly bool Ward;
        internal readonly bool HerbRequest;

        /// <summary>每个配给周期试填零到四班虫扰。船医必须另外通过当前名册与技能核对。</summary>
        public CareTrial(int pestWatches, string medic = null, bool ward = false, bool herbRequest = false)
        {
            if (pestWatches < 0 || pestWatches > 4) throw new ArgumentOutOfRangeException(nameof(pestWatches));
            PestWatches = pestWatches;
            Medic = medic;
            Ward = ward;
            HerbRequest = herbRequest;
        }
    }

    /// <summary>由已确认事件投影的一次轻伤提示，不重复执行事件所有者的扣值。</summary>
    public sealed class WatchInjury
    {
        internal readonly RationRound Round;
        internal readonly string Actor;
        /// <summary>对应已有事件的效果号，不是可以再次领取的物品凭证。</summary>
        public string Source { get; }

        internal WatchInjury(RationRound round, string actor, string source)
        {
            Round = round;
            Actor = actor;
            Source = source;
        }
    }

    /// <summary>每个角色每轮生成一份不可变试算。只读入经过确认的事实和另列的模拟开关。</summary>
    public sealed class WatchHealth
    {
        private const int Limit = 12;
        /// <summary>这份观察所对应的成员身份。</summary>
        public string Member { get; }
        /// <summary>重建本轮时使用的船上配给事实。</summary>
        public RationRound Rations { get; }
        /// <summary>连续未达到整船鲜食覆盖的周期数，显示上限十二。</summary>
        public int FreshGap { get; }
        /// <summary>试验虫扰压力，范围零到十二。</summary>
        public int Pests { get; }
        /// <summary>灰潮标记，范围零到十二，不写角色的 Health。</summary>
        public int GrayTide { get; }
        /// <summary>轻伤观察标记，零到三；无再次扣血效果。</summary>
        public int Bruise { get; }
        /// <summary>实际参与一次已完成的营火休息。</summary>
        public bool Rested { get; }
        /// <summary>经角色岗位、技能与试验可用性检查后的帮助点数。</summary>
        public int MedicSupport { get; }
        /// <summary>仅在有效休息期间才有医务舱试验加成。</summary>
        public bool WardApplied { get; }
        /// <summary>当前没有药材消耗事务。请求时提示缺失凭证，不获得额外效果。</summary>
        public bool HerbBlocked { get; }
        /// <summary>是否越过虚构状态的门槛，便于分辨触发后被抵消和根本没有触发。</summary>
        public bool Triggered { get; }
        /// <summary>本轮只读结果，不具备持久化或岗位裁决权限。</summary>
        public WatchCondition Condition { get; }

        private WatchHealth(WatchHealth previous, RationRound meal, CrewMember subject,
            int support, bool rested, bool hurt, CareTrial trial)
        {
            Member = subject.Id;
            Rations = meal;
            Rested = rested;
            MedicSupport = support;
            WardApplied = rested && trial.Ward;
            HerbBlocked = trial.HerbRequest;

            FreshGap = meal.FullFresh ? 0 : Math.Min(Limit, (previous?.FreshGap ?? 0) + 1);
            int change = trial.PestWatches == 0 ? -2 : trial.PestWatches;
            Pests = Bounded((previous?.Pests ?? 0) + change + (meal.Spoiled > 0 ? 1 : 0));
            Triggered = subject.Stats.Health < 30 && trial.PestWatches >= 2 && Pests >= 4;

            int oldTide = previous?.GrayTide ?? 0;
            int oldBruise = previous?.Bruise ?? 0;
            int pressure = Triggered ? 4 : 0;
            bool supplied = meal.WaterDebt == 0 && meal.FoodDebt == 0;
            if (oldTide > 0 || Triggered)
            {
                if (FreshGap >= 2) pressure++;
                if (!supplied) pressure++;
            }
            int care = support + (rested ? 2 : 0) + (WardApplied ? 1 : 0);
            // 补上整轮旧欠额能缓解一次压力，不与本轮鲜食叠加，也不清除本轮缺鲜计数。
            bool freshRelief = meal.FullFresh || meal.LateFresh >= meal.People;
            GrayTide = Bounded(oldTide + pressure - care - (supplied && freshRelief ? 1 : 0));
            // 本轮发生冲突时保留提示。不能把同轮较早的休息追溯到事发以后。
            Bruise = hurt ? 3 : Math.Max(0, oldBruise - care);
            Condition = GrayTide == Limit ? WatchCondition.Stalled :
                !Triggered && !hurt && GrayTide + Bruise < oldTide + oldBruise ? WatchCondition.Recovering :
                GrayTide > 0 ? WatchCondition.GrayTide : Bruise > 0 ? WatchCondition.Bruised :
                Pests > 0 || FreshGap >= 2 || !supplied ? WatchCondition.Watch : WatchCondition.Clear;
        }

        private static int Bounded(int score) => Math.Max(0, Math.Min(Limit, score));

        private static bool RestedDuring(CampRestView camp, string id, RationRound meal)
        {
            if (camp == null || camp.Status != CampStatus.Completed || string.IsNullOrEmpty(camp.Id) ||
                camp.EndTick <= meal.Tick - SupplyRules.FoodInterval || camp.EndTick > meal.Tick ||
                camp.EndTick - camp.StartTick != CampRestRules.DurationTicks) return false;
            foreach (var participant in camp.CrewIds) if (participant == id) return true;
            return false;
        }

        /// <summary>使用配给时的名册。首轮传空前值，之后只接受同一船、世界与成员的下一轮。</summary>
        public static WatchHealth Project(WatchHealth previous, RationRound meal, IReadOnlyList<CrewMember> roster,
            string memberId, CareTrial trial, CampRestView camp = null, WatchInjury injury = null)
        {
            if (meal == null || roster == null || roster.Count != meal.People - 1)
                throw new ArgumentException("配给与名册人数不同");
            if (previous != null)
            {
                var earlier = previous.Rations;
                if (previous.Member != memberId || earlier.World != meal.World || earlier.Ship != meal.Ship ||
                    earlier.Origin != meal.Origin || earlier.Seed != meal.Seed || earlier.Model != meal.Model ||
                    meal.Tick - earlier.Tick != SupplyRules.FoodInterval)
                    throw new InvalidOperationException("身份、气象来源或配给周期不连续");
            }
            if (injury != null && (injury.Round != meal || injury.Actor != memberId))
                throw new InvalidOperationException("冲突提示不属于当前成员或配给轮次");

            var ids = new HashSet<string>(StringComparer.Ordinal);
            CrewMember subject = null, medic = null;
            foreach (var member in roster)
            {
                if (member == null || !ids.Add(member.Id) ||
                    member.CheckCommand("report", true) == CrewDecision.Unauthorized)
                    throw new ArgumentException("名册存在无效、重复或退役成员");
                if (member.Id == memberId) subject = member;
                if (member.Id == trial.Medic) medic = member;
            }
            if (subject == null) throw new ArgumentException("没有对应的在册成员");
            int support = 0;
            // 仅筛选试验中的帮手，不任命岗位。当前没有可执行的船医命令。
            if (medic != null && medic != subject && medic.Role == "medic" &&
                medic.Stats.Health >= 30 && medic.Stats.Fatigue < 80 &&
                medic.Stats.Loyalty >= 20 && medic.Stats.Morale >= 15 && !RestedDuring(camp, medic.Id, meal))
            {
                float skill = medic.Stats.EffectiveSkill(SkillType.Medicine);
                support = skill >= 2 ? 2 : skill >= 1 ? 1 : 0;
            }
            return new WatchHealth(previous, meal, subject, support, RestedDuring(camp, memberId, meal),
                injury != null, trial);
        }
    }
}
