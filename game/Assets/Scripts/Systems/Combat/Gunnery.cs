using System;

namespace Whalebone.Systems.Combat
{
    public enum Ammunition { Empty, Solid, Chain, Grape }
    public enum Broadside { Port = -1, Starboard = 1 }
    public enum Verdict
    {
        Invalid, Accepted, BadTick, OldCommand, Busy, Boarding, BadPosition, BadRound, BadCrew,
        Vacant, Occupied, Empty, NoStock, NoRoom, NoMatch, BadObservation, Obstructed, OutOfArc, TooFar
    }

    // 仅接收岗位系统已准许的当步人员投影。0 表示空岗。
    internal readonly struct GunPost
    {
        public readonly int Member;
        public readonly double Skill, Fatigue;

        public GunPost(int member, double skill, double fatigue)
        {
            Member = member;
            Skill = skill;
            Fatigue = fatigue;
        }

        internal bool Valid => Member == 0 ? Skill == 0 && Fatigue == 0 :
            Member > 0 && Skill >= 0 && !double.IsInfinity(Skill) && Fatigue >= 0 && Fatigue <= 100;
    }

    // 游戏内目标相对船首方位，向右为正。这里只读外部的视线和船体净空结论。
    internal readonly struct GameSight
    {
        public readonly long Tick;
        public readonly double Distance, Bearing, Visibility, Roll, Rain;
        public readonly bool ClearLine, ClearHulls;

        public GameSight(long tick, double distance, double bearing, double visibility, double roll,
            double rain, bool clearLine, bool clearHulls)
        {
            Tick = tick;
            Distance = distance;
            Bearing = bearing;
            Visibility = visibility;
            Roll = roll;
            Rain = rain;
            ClearLine = clearLine;
            ClearHulls = clearHulls;
        }
    }

    public readonly struct HitEstimate
    {
        public readonly Verdict Status;
        public readonly int SkillBonus, DistanceCost, AngleCost, RollCost, RainCost, FatigueCost;
        public int Score => Status == Verdict.Accepted
            ? 7 + SkillBonus - DistanceCost - AngleCost - RollCost - RainCost - FatigueCost : 0;
        public bool Hit => Status == Verdict.Accepted && Score >= 5;

        internal HitEstimate(Verdict status, int skill = 0, int range = 0, int arc = 0,
            int roll = 0, int rain = 0, int fatigue = 0)
        {
            Status = status;
            SkillBonus = skill;
            DistanceCost = range;
            AngleCost = arc;
            RollCost = roll;
            RainCost = rain;
            FatigueCost = fatigue;
        }
    }

    internal static class Gunnery
    {
        // 先量化再判边界，避免将已经舍入的角度再次变回浮点。
        private static int Milli(double value) => (int)Math.Round(value * 1000, MidpointRounding.AwayFromZero);

        public static HitEstimate Evaluate(long tick, Broadside side, in GunPost post, in GameSight sight)
        {
            if (tick < 0 || tick == long.MaxValue || tick != sight.Tick) return new HitEstimate(Verdict.BadTick);
            if (side != Broadside.Port && side != Broadside.Starboard) return new HitEstimate(Verdict.BadPosition);
            if (!post.Valid) return new HitEstimate(Verdict.BadCrew);
            if (post.Member == 0) return new HitEstimate(Verdict.Vacant);
            if (!(sight.Distance > 0 && sight.Visibility >= 0 && Math.Abs(sight.Bearing) <= 180 &&
                  Math.Abs(sight.Roll) <= 30 && sight.Rain >= 0 && sight.Rain <= 1) ||
                double.IsInfinity(sight.Distance) || double.IsInfinity(sight.Visibility))
                return new HitEstimate(Verdict.BadObservation);
            if (!sight.ClearHulls || !sight.ClearLine) return new HitEstimate(Verdict.Obstructed);

            // 先剔除远距离，确保整数换算不会因异常大的观测值溢出。
            if (sight.Distance > 181) return new HitEstimate(Verdict.TooFar);
            int distance = Milli(sight.Distance);
            if (distance == 0) return new HitEstimate(Verdict.BadObservation);
            if (distance > Milli(Math.Min(180, sight.Visibility))) return new HitEstimate(Verdict.TooFar);
            int angle = (int)Math.Round(Math.Abs(sight.Bearing * 1000 - (int)side * 90000),
                MidpointRounding.AwayFromZero);
            if (angle > 30000) return new HitEstimate(Verdict.OutOfArc);

            return new HitEstimate(Verdict.Accepted, (int)(2 * Math.Min(4, post.Skill)),
                (distance + 29999) / 30000, (angle + 9999) / 10000,
                (Math.Abs(Milli(sight.Roll)) + 4999) / 5000, (int)Math.Ceiling(3 * sight.Rain),
                (int)(post.Fatigue / 25));
        }
    }
}
