using System;
using System.Collections.Generic;
using Whalebone.Systems.Crew;
using Whalebone.Systems.Navigation;

namespace Whalebone.Systems.Combat
{
    /// <summary>只读一次候选排班。没有正式炮位分配、任命、扣货、武器命令或战果结算入口。</summary>
    internal sealed class BatteryObservation
    {
        private readonly CombatContact origin;
        private readonly GunPost[] posts;
        private readonly CrewDecision[] decisions;
        internal GameSight Sight { get; }
        internal bool Boarding { get; }
        internal int Installed => origin.Installed;
        internal ReadOnlySpan<GunPost> Posts => posts;

        private BatteryObservation(in CombatContact source, in GameSight sight, bool boarding,
            GunPost[] assignments, CrewDecision[] readings)
        {
            origin = source;
            Sight = sight;
            Boarding = boarding;
            posts = assignments;
            decisions = readings;
        }

        internal CrewDecision Eligibility(int position) => decisions[position];

        internal HitEstimate Estimate(int position)
        {
            if (position < 0 || position >= Installed) return new HitEstimate(Verdict.BadPosition);
            if (Boarding) return new HitEstimate(Verdict.Boarding);
            if (origin.Work != HullWork.None) return new HitEstimate(Verdict.Busy);
            return Gunnery.Evaluate(Sight.Tick, BatteryState.Side(position), posts[position], Sight);
        }

        // 没有逐位弹种凭证时，不得依据旧版总数装入任意一类弹药。
        internal bool TryEmptyTrial(out BatteryState state)
        {
            state = null;
            if (origin.Loaded != 0) return false;
            state = BatteryState.Start(Sight.Tick, HullDesign.Find(origin.Type).CannonLimit, Installed);
            return true;
        }

        internal static Verdict Read(in CombatContact source, in CombatContact target, in WeatherFrame weather,
            IReadOnlyList<CombatContact> others, IWatchReadings readings, IReadOnlyList<CrewMember> requested,
            bool boarding, out BatteryObservation sample)
        {
            sample = null;
            var status = CombatSight.Observe(source, target, weather, others, out var sight);
            if (status != Verdict.Accepted) return status;
            if (!(readings is CrewWatch watch) || !watch.CanReadPosts(source.Ship, weather.Tick) ||
                requested == null || requested.Count != source.Installed) return Verdict.BadCrew;

            var posts = new GunPost[source.Installed];
            var decisions = new CrewDecision[source.Installed];
            for (int i = 0; i < posts.Length; i++)
            {
                var actor = requested[i];
                if (actor == null)
                {
                    decisions[i] = CrewDecision.Unauthorized;
                    continue;
                }
                for (int j = 0; j < i; j++)
                    if (requested[j]?.Id == actor.Id) return Verdict.BadCrew;
                var decision = watch.AssessGunner(source.Ship, weather.Tick, actor, out int member);
                if (decision == CrewDecision.Unauthorized) return Verdict.BadCrew;
                // 抢险与接舷尚无逐人占用凭证，作业期间保守地将炮位全留空。
                if (boarding || source.Work != HullWork.None) decision = CrewDecision.Unauthorized;
                decisions[i] = decision;
                if (decision != CrewDecision.Allowed) continue;
                posts[i] = new GunPost(member, actor.Stats.EffectiveSkill(SkillType.Gunnery), actor.Stats.Fatigue);
            }
            sample = new BatteryObservation(source, sight, boarding, posts, decisions);
            return Verdict.Accepted;
        }
    }
}
