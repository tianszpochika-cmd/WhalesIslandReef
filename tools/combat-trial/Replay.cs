using System;
using Whalebone.Systems.Combat;
using static CombatTrial.Program;

namespace CombatTrial
{
    internal static class Replay
    {
        private const Ammunition Solid = Ammunition.Solid;
        private const Broadside Left = Broadside.Port;
        private static readonly GunPost Operator = new GunPost(7, 2, 0);

        internal static void CheckAll()
        {
            CrewChanges();
            ReloadAndReplay();
            Volley();
            AllSeats();
            EveryCrewPattern();
        }

        private static void CrewChanges()
        {
            var state = BatteryState.Start(10, 8, 2);
            var two = new[] { Operator, new GunPost(8, 1, 75) };
            Refused(state, state.Advance(10, two, false), Verdict.BadTick);
            Refused(state, state.Advance(12, two, false), Verdict.BadTick);
            Refused(state, state.Advance(11, new[] { Operator }, false), Verdict.BadCrew);
            Refused(state, state.Advance(11, new[] { Operator, Operator }, false), Verdict.BadCrew);
            foreach (var bad in new[] { new GunPost(0, 2, 0), new GunPost(-1, 0, 0), new GunPost(1, -1, 0),
                new GunPost(2, 1, 101), new GunPost(3, double.NaN, 0), new GunPost(4, 1, double.PositiveInfinity) })
                Refused(state, state.Advance(11, new[] { Operator, bad }, false), Verdict.BadCrew);
            Refused(state, state.Load(10, 1, 0, Solid, 1), Verdict.Vacant);
            state = Step(state, two);
            two[1] = default;
            var load = state.Load(11, 1, 1, Ammunition.Chain, 1);
            Check(load.Status == Verdict.Accepted && load.StockDelta == -1 && load.Round == Ammunition.Chain, "reserve");
            state = load.Next;
            Note("fatigue-at-start", 11, state[1].Required, 400);
            state = Step(state, two, 50);
            Note("vacant-pause", state.Tick, state[1].Progress, 0);
            Refused(state, state.Advance(62, new[] { Operator, Operator }, false), Verdict.BadCrew);
            two[1] = new GunPost(9, 1, 5);
            state = Step(state, two, 15);
            state = Step(state, two, 50, boarding: true);
            Note("boarding-pause", state.Tick, state[1].Progress, 15);
            Refused(state, state.Unload(state.Tick, 2, 1, true), Verdict.Boarding);
            Refused(state, state.Load(state.Tick, 2, 0, Solid, 1), Verdict.Boarding);
            Refused(state, state.Fire(state.Tick, 2, Left, Solid, View(state.Tick)), Verdict.Boarding);
            state = Step(state, two, 384);
            Note("relief-keeps-duration", state.Tick, state[1].Required, 400);
            Check(!state[1].Ready && state[1].Progress == 399, "early");
            state = Step(state, two);
            Check(state[1].Ready, "late");
            Refused(state, state.Unload(state.Tick, 2, 1, false), Verdict.NoRoom);
            var cancel = state.Unload(state.Tick, 2, 1, true);
            Check(cancel.Status == Verdict.Accepted && cancel.StockDelta == 1 &&
                cancel.Round == Ammunition.Chain && cancel.Next.LoadedCount == 0, "refund");
            state = cancel.Next;
            Refused(state, state.Unload(state.Tick, 2, 1, true), Verdict.OldCommand);
            state = Step(state, two);
            Refused(state, state.Unload(state.Tick, 3, 1, true), Verdict.Empty);
            state = state.Load(state.Tick, 3, 1, Ammunition.Grape, 1).Next;
            state = Step(state, two, 32);
            var swap = state.Unload(state.Tick, 4, 1, true);
            Check(swap.StockDelta == 1 && swap.Round == Ammunition.Grape && swap.Next[1].Progress == 0, "cancel");
        }

        private static void ReloadAndReplay()
        {
            var crew = new[] { Operator };
            var empty = Step(BatteryState.Start(0, 8, 1), crew);
            Refused(empty, empty.Load(0, 1, 0, Solid, 1), Verdict.BadTick);
            Refused(empty, empty.Load(1, long.MaxValue, 0, Solid, 1), Verdict.OldCommand);
            Refused(empty, empty.Load(1, -1, 0, Solid, 1), Verdict.OldCommand);
            Refused(empty, empty.Load(1, 1, 1, Solid, 1), Verdict.BadPosition);
            Refused(empty, empty.Load(1, 1, -1, Solid, 1), Verdict.BadPosition);
            Refused(empty, empty.Load(1, 1, 0, (Ammunition)4, 1), Verdict.BadRound);
            Refused(empty, empty.Load(1, 1, 0, Solid, 0), Verdict.NoStock);
            var start = empty.Load(1, 1, 0, Solid, 1).Next;
            Refused(start, start.Load(1, 1, 0, Solid, 1), Verdict.OldCommand);
            Refused(start, start.Load(1, 2, 0, Solid, 1), Verdict.Busy);
            Note("opening-progress", start.Tick, start[0].Progress, 0);
            var checkpoint = Step(start, crew, 150);
            Note("remaining", checkpoint.Tick, checkpoint[0].Required - checkpoint[0].Progress, 150);
            Refused(checkpoint, checkpoint.Load(151, 2, 0, Solid, 1), Verdict.Occupied);
            var almost = Step(checkpoint, crew, 149);
            Note("not-ready", 300, almost.LoadedCount, 0);
            Refused(almost, almost.Fire(300, 2, Left, Solid, View(300)), Verdict.NoMatch);
            var ready = Step(almost, crew);
            Note("ready", 301, ready.LoadedCount, 1);
            Refused(ready, ready.Fire(301, 2, Left, Solid, View(300)), Verdict.BadTick);
            Refused(ready, ready.Fire(301, 2, Left, Solid, View(301, bearing: -120.001)), Verdict.OutOfArc);
            Refused(ready, ready.Fire(301, 2, Left, Solid, View(301, line: false)), Verdict.Obstructed);
            Refused(ready, ready.Fire(301, 2, Left, Solid, View(301, 181)), Verdict.TooFar);
            Refused(ready, ready.Fire(301, 2, (Broadside)0, Solid, View(301)), Verdict.BadPosition);
            Refused(ready, ready.Fire(301, 2, Left, Ammunition.Empty, View(301)), Verdict.BadRound);
            Refused(ready, ready.Fire(301, 2, Left, Ammunition.Chain, View(301)), Verdict.NoMatch);
            var away = Step(ready, new GunPost[1]);
            Refused(away, away.Fire(302, 2, Left, Solid, View(302)), Verdict.Vacant);
            var miss = ready.Fire(301, 2, Left, Solid, View(301, 180, -80));
            Check(miss.Spent == 1 && miss.Hits == 0 && miss.Next.LoadedCount == 0, "miss");
            var hit = ready.Fire(301, 2, Left, Solid, View(301));
            Check(hit.Spent == 1 && hit.Hits == 1 && hit.Next.LoadedCount == 0, "hit");
            Note("hit-cost", 301, hit.Spent, 1);
            Note("miss-cost", 301, miss.Spent, 1);
            var result = hit.Next;
            for (int i = 0; i < 10; i++)
                Refused(result, result.Fire(301, 2, Left, Solid, View(301)), Verdict.OldCommand);
            var later = Step(result, crew, 5);
            Refused(later, later.Load(306, 2, 0, Solid, 1), Verdict.OldCommand);
            var replay = Step(checkpoint, crew, 150).Fire(301, 2, Left, Solid, View(301));
            Check(replay.Next.Tick == result.Tick && replay.HitMask == hit.HitMask &&
                replay.FiredMask == hit.FiredMask && checkpoint[0].Progress == 150, "replay changed the checkpoint");
            Note("accepted-sequence", 301, (int)result.LastSequence, 2);
        }

        private static void Volley()
        {
            var crew = new GunPost[8];
            for (int i = 0; i < crew.Length; i++) crew[i] = new GunPost(i + 1, i == 2 ? 0 : 2, 0);
            var state = BatteryState.Start(0, 8, 8);
            for (int i = 0; i < 8; i++)
            {
                state = Step(state, crew);
                var round = i == 4 ? Ammunition.Grape : Solid;
                var load = state.Load(state.Tick, i + 1, i, round, 1);
                Check(load.Status == Verdict.Accepted, "fixture load");
                state = load.Next;
            }
            state = Step(state, crew, 300);
            crew[6] = default;
            state = Step(state, crew);
            var volley = state.Fire(state.Tick, 9, Left, Solid, View(state.Tick));
            Note("port-fired-mask", state.Tick, volley.FiredMask, 5);
            Note("port-hit-mask", state.Tick, volley.HitMask, 1);
            Note("retained", state.Tick, volley.Next.LoadedCount, 6);
            Check(volley.Next[4].Ready && volley.Next[6].Ready, "wrong round or vacant consumed");
            state = Step(volley.Next, crew);
            var right = state.Fire(state.Tick, 10, Broadside.Starboard, Solid, View(state.Tick, bearing: 90));
            Note("starboard-fired-mask", state.Tick, right.FiredMask, 170);
            Note("starboard-hits", state.Tick, right.Hits, 4);
            state = Step(right.Next, crew);
            var last = state.Fire(state.Tick, 11, Left, Ammunition.Grape, View(state.Tick));
            Check(last.Spent == 1 && last.Round == Ammunition.Grape, "wrong type");
            Note("rounds-preserved", state.Tick, last.Next.LoadedCount + last.Spent + right.Spent + volley.Spent, 8);
        }

        // 同一满载状态在每种值岗组合下独立试算。旧状态持续可用，结果不串位。
        private static void EveryCrewPattern()
        {
            var posts = new GunPost[8];
            for (int i = 0; i < posts.Length; i++) posts[i] = new GunPost(i + 1, 2, 0);
            var full = BatteryState.Start(0, 8, 8);
            for (int i = 0; i < posts.Length; i++)
            {
                full = Step(full, posts);
                full = full.Load(full.Tick, i + 1, i, Solid, 1).Next;
            }
            full = Step(full, posts, 300);
            int branches = 0, spent = 0;
            for (int mask = 0; mask < 256; mask++)
            {
                for (int i = 0; i < posts.Length; i++)
                    posts[i] = (mask & 1 << i) == 0 ? default : new GunPost(i + 1, 2, 0);
                var branch = Step(full, posts);
                foreach (var side in new[] { Left, Broadside.Starboard })
                {
                    int expected = mask & (side == Left ? 0x55 : 0xaa);
                    var view = View(branch.Tick, bearing: side == Left ? -90 : 90);
                    var fire = branch.Fire(branch.Tick, 9, side, Solid, view);
                    if (expected == 0) Refused(branch, fire, Verdict.Vacant);
                    else Check(fire.Status == Verdict.Accepted, "staffed broadside refused");
                    Check(fire.FiredMask == expected && fire.HitMask == expected, "crew mask");
                    Check(fire.Next.LoadedCount + fire.Spent == 8 && fire.StockDelta == 0,
                        "whole-round inventory");
                    for (int i = 0; i < 8; i++)
                        Check(fire.Next[i].Ready == ((expected & 1 << i) == 0), "other seat changed");
                    spent += fire.Spent;
                    branches++;
                }
            }
            Note("crew-pattern-branches", full.Tick, branches, 512);
            Note("crew-pattern-spent", full.Tick, spent, 8 * 128);
            Note("checkpoint-unchanged", full.Tick, full.LoadedCount, 8);
        }

        private static void AllSeats()
        {
            var crew = new GunPost[24];
            for (int i = 0; i < crew.Length; i++) crew[i] = new GunPost(i + 1, 2, 0);
            var state = Step(BatteryState.Start(0, 24, 24), crew);
            state = state.Load(1, 1, 23, Ammunition.Chain, 1).Next;
            state = Step(state, crew, 300);
            var last = state.Fire(state.Tick, 2, Broadside.Starboard, Ammunition.Chain, View(state.Tick, bearing: 90));
            Note("last-bit", state.Tick, last.HitMask, 1 << 23);
        }
    }
}
