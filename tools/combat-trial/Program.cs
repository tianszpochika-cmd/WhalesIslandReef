using System;
using System.Globalization;
using Whalebone.Systems.Combat;

namespace CombatTrial
{
    internal static class Program
    {
        internal static void Check(bool pass, string message)
        {
            if (!pass) throw new InvalidOperationException(message);
        }

        internal static void Refused(BatteryState original, BatteryChange change, Verdict status)
        {
            Check(change.Status == status, $"expected {status}, got {change.Status}");
            Check(ReferenceEquals(original, change.Next) && change.StockDelta == 0 &&
                change.FiredMask == 0 && change.HitMask == 0 && change.Round == Ammunition.Empty,
                $"uncommitted state changed on {status}");
        }

        internal static BatteryState Step(BatteryState state, GunPost[] crew, int ticks = 1, bool boarding = false)
        {
            for (int i = 0; i < ticks; i++)
            {
                var change = state.Advance(state.Tick + 1, crew, boarding);
                Check(change.Status == Verdict.Accepted && change.Next.Tick == state.Tick + 1, "tick");
                state = change.Next;
            }
            return state;
        }

        internal static GameSight View(long tick, double range = 90, double bearing = -90,
            double roll = 0, double rain = 0, double visibility = 500, bool line = true, bool hulls = true)
            => new GameSight(tick, range, bearing, visibility, roll, rain, line, hulls);

        internal static void Note(string example, long tick, int observed, int expected)
        {
            Check(observed == expected, $"{example}: expected {expected}, got {observed}");
            Console.WriteLine($"{example},{tick},{observed},{expected}");
        }

        private static void InvalidStart(Action create)
        {
            try { create(); }
            catch (ArgumentOutOfRangeException) { return; }
            throw new InvalidOperationException("invalid input accepted");
        }

        private static void Bounds()
        {
            InvalidStart(() => BatteryState.Start(-1, 0, 0));
            InvalidStart(() => BatteryState.Start(long.MaxValue, 0, 0));
            InvalidStart(() => BatteryState.Start(0, 0, 1));
            InvalidStart(() => BatteryState.Start(0, -1, 0));
            InvalidStart(() => BatteryState.Start(0, 8, -1));
            InvalidStart(() => BatteryState.Start(0, 8, 9));
            InvalidStart(() => BatteryState.Start(0, int.MaxValue, 0));
            InvalidStart(() => BatteryState.Side(-1));
            InvalidStart(() => BatteryState.Side(24));
            var bare = BatteryState.Start(0, 0, 0);
            Refused(bare, bare.Load(0, 1, 0, Ammunition.Solid, 1), Verdict.BadPosition);
            Refused(bare, bare.Fire(0, 1, Broadside.Port, Ammunition.Solid, View(0)), Verdict.NoMatch);
            var end = Step(BatteryState.Start(long.MaxValue - 2, 0, 0), Array.Empty<GunPost>());
            Refused(end, end.Advance(long.MaxValue, Array.Empty<GunPost>(), false), Verdict.BadTick);
            Refused(end, end.Advance(0, Array.Empty<GunPost>(), false), Verdict.BadTick);
            foreach (int limit in new[] { 0, 8, 12, 16, 24 })
            {
                int left = 0;
                for (int i = 0; i < limit; i++)
                    if (BatteryState.Side(i) == Broadside.Port) left++;
                Note("port-limit-" + limit, 0, left, limit / 2);
            }
        }

        private static void Sight()
        {
            var post = new GunPost(42, 2, 0);
            HitEstimate Left(GameSight view) => Gunnery.Evaluate(68, Broadside.Port, post, view);
            Note("score-centre", 68, Left(View(68)).Score, 8);
            Note("score-edge", 68, Left(View(68, bearing: -120)).Score, 5);
            Note("score-miss", 68, Left(View(68, 180, -80)).Score, 4);
            Note("score-rain-roll", 68, Left(View(68, roll: 5, rain: 1)).Score, 4);
            Note("score-fatigue", 68, Gunnery.Evaluate(68, Broadside.Port, new GunPost(1, 2, 75), View(68)).Score, 5);
            Note("score-half", 68, Gunnery.Evaluate(68, Broadside.Port, new GunPost(1, 1.5, 0), View(68)).Score, 7);
            Check(Left(View(68, bearing: -60)).Hit && Left(View(68, bearing: -120)).Hit, "inclusive arc");
            Check(Left(View(68, bearing: -59.9995)).Status == Verdict.OutOfArc, "half angle near");
            Check(Left(View(68, bearing: -120.0005)).Status == Verdict.OutOfArc, "half angle far");
            Check(Left(View(68, 180.0005)).Status == Verdict.TooFar, "half distance");
            Check(Left(View(68, 180.0004)).Status == Verdict.Accepted, "rounded distance");
            Check(Left(View(68, 90, visibility: 90)).Hit, "visibility equality");
            Check(Left(View(68, 90, visibility: 89.999)).Status == Verdict.TooFar, "fog");
            Check(Left(View(68, line: false)).Status == Verdict.Obstructed, "sight line");
            Check(Left(View(68, hulls: false)).Status == Verdict.Obstructed, "overlap");
            Check(Left(View(67)).Status == Verdict.BadTick, "stale observation");
            foreach (var bad in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity })
            {
                Check(Left(View(68, bad)).Status == Verdict.BadObservation, "nonfinite distance");
                Check(Left(View(68, bearing: bad)).Status == Verdict.BadObservation, "nonfinite bearing");
                Check(Left(View(68, roll: bad)).Status == Verdict.BadObservation, "nonfinite roll");
                Check(Left(View(68, rain: bad)).Status == Verdict.BadObservation, "nonfinite rain");
                Check(Left(View(68, visibility: bad)).Status == Verdict.BadObservation, "nonfinite sight");
            }
            Check(Left(View(68, double.MaxValue)).Status == Verdict.TooFar, "overflow");
            Check(Left(View(68, 0)).Status == Verdict.BadObservation, "zero distance");
            Check(Left(View(68, roll: 30.1)).Status == Verdict.BadObservation, "physical roll");
            Check(Left(View(68, rain: -1)).Status == Verdict.BadObservation, "negative rain");
            Check(Left(View(68, bearing: 181)).Status == Verdict.BadObservation, "invalid bearing");
        }

        private static void Grid()
        {
            int accepted = 0, hit = 0;
            var member = new GunPost(1, 2, 0);
            for (int range = 1; range <= 181; range++)
                for (int offset = -31; offset <= 31; offset++)
                {
                    var port = Gunnery.Evaluate(68, Broadside.Port, member, View(68, range, -90 + offset));
                    var other = Gunnery.Evaluate(68, Broadside.Starboard, member, View(68, range, 90 - offset));
                    bool legal = range <= 180 && Math.Abs(offset) <= 30;
                    Check((port.Status == Verdict.Accepted) == legal, "grid legality");
                    Check(port.Status == other.Status && port.Score == other.Score, "mirror mismatch");
                    if (!legal) continue;
                    accepted++;
                    int score = 11 - (int)Math.Ceiling(range / 30.0) - (int)Math.Ceiling(Math.Abs(offset) / 10.0);
                    Check(port.Score == score && port.Hit == (score >= 5), "grid result");
                    if (port.Hit) hit++;
                }
            Note("grid-legal", 68, accepted, 180 * 61);
            Note("grid-hits", 68, hit, 180 + 20 * (150 + 120 + 90));
        }

        public static void Main()
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            Console.WriteLine("Example,Tick,Actual,Expected");
            Bounds();
            Sight();
            Grid();
            Replay.CheckAll();
            Console.Error.WriteLine("PASS sight, commands, replay, ammunition and all eight-post rosters");
        }
    }
}
