using System;
using System.Collections.Generic;

namespace Whalebone.Systems.Combat
{
    internal sealed partial class BattleState
    {
        private BattleChange Resolve(BattleFrame frame, BattleCommand command, GameSight ours, GameSight theirs)
        {
            int before = PlayerLoaded, beforeEnemy = EnemyLoaded;
            bool wasBoarding = Boarding, wasOffer = Offer;
            bool nearby = !Offer && CloseEnough(frame, ours);
            if (Boarding && !nearby) ClearBoard();
            close = !usedBoard && nearby ? Math.Min(CloseTicks, close + 1) : 0;
            bool yielding = !Offer && enemy.Hull * 4 <= Whalebone.Systems.Navigation.HullDesign.Find(enemy.Type).MaxHull;
            if (yielding) OfferTerms();
            var status = Inspect(command);
            var action = status == Verdict.Accepted ? command : default;
            if (action.Action == BattleAction.Surrender || action.Action == BattleAction.Accept ||
                action.Action == BattleAction.Release)
            {
                LastSequence = command.Sequence;
                Finish(action.Action == BattleAction.Accept ? BattleOutcome.Prize :
                    Offer ? BattleOutcome.Release : BattleOutcome.Surrender);
                return new BattleChange(this, Verdict.Accepted, true, true);
            }

            if (action.Action == BattleAction.Board && Party(player, frame.Player, Tick).Length == 0)
            {
                action = default;
                status = Verdict.BadCrew;
            }
            if (action.Action == BattleAction.Retreat)
            {
                retreat = true;
                if (Boarding) ClearBoard();
            }
            if (action.Action == BattleAction.Steady) steady = true;
            var opponent = EnemyOrder(frame.Enemy, theirs);
            if (opponent.Action == BattleAction.Retreat) EnemyRetreating = true;
            bool paused = Offer || Boarding || wasBoarding;
            var playerStatus = Work(player, frame.Player, action, ours, paused, out var us, out var ourPosts);
            var enemyStatus = Work(enemy, frame.Enemy, opponent, theirs, paused, out var them, out var theirPosts);
            if (playerStatus != Verdict.Accepted) status = playerStatus;
            bool accepted = action.Action != BattleAction.None && status == Verdict.Accepted;
            if (accepted) LastSequence = action.Sequence;
            if (us.Spent != 0) retreat = false;

            // 先取双方发射事实，再计算两侧影响。同一步内先被命中的船也保留其合法操作。
            List<string> oursHurt = null, theirsHurt = null;
            int ourLoss = ApplyHits(player, frame.Player, ourPosts, them, ref oursHurt);
            int theirLoss = ApplyHits(enemy, frame.Enemy, theirPosts, us, ref theirsHurt);
            bool endRound = Boarding && Tick - roundStart >= RoundLength;
            if (Offer)
            {
                if (Tick - offered >= OfferWindow) Finish(BattleOutcome.Release);
            }
            else if (enemy.Hull * 4 <= Whalebone.Systems.Navigation.HullDesign.Find(enemy.Type).MaxHull)
                OfferTerms();
            else if (endRound) ResolveRound(frame, ref oursHurt, ref theirsHurt);
            else if (nearby && !usedBoard && (action.Action == BattleAction.Board || opponent.Action == BattleAction.Board))
            {
                usedBoard = true;
                close = 0;
                BeginRound(frame);
            }

            if (!Closed && !Offer)
            {
                escaped = (ours.Distance > 300 || !Seen(ours)) && us.Hits == 0 && them.Hits == 0 ? escaped + 1 : 0;
                if (escaped >= LostTicks || Tick - StartTick >= MaxTicks) Finish(BattleOutcome.Escape);
            }
            bool record = accepted || opponent.Action != BattleAction.None && enemyStatus == Verdict.Accepted ||
                before != PlayerLoaded || beforeEnemy != EnemyLoaded || endRound || wasBoarding != Boarding ||
                wasOffer != Offer || Closed;
            return new BattleChange(this, status, true, record, us, them, ourLoss, theirLoss, oursHurt, theirsHurt);
        }

        private IReadOnlyList<BattleSlot> Slots(Line line, BattleSide side, GameSight sight)
        {
            bool stopped = Offer || Boarding || Closed;
            var posts = Stations(line, side, Tick, line.Selected, stopped, out var names);
            var result = new BattleSlot[posts.Length];
            for (int i = 0; i < posts.Length; i++)
            {
                var slot = line.Guns[i];
                var aim = Gunnery.Evaluate(Tick, BatteryState.Side(i), posts[i], sight);
                result[i] = new BattleSlot
                {
                    Position = i, Round = slot.Round, Progress = slot.Progress, Required = slot.Required,
                    Ready = slot.Ready, Staffed = posts[i].Member != 0, CrewId = names[i] ?? "",
                    Score = aim.Score, CanFire = slot.Ready && aim.Status == Verdict.Accepted,
                    Status = stopped ? Verdict.Busy : aim.Status
                };
            }
            return Array.AsReadOnly(result);
        }

        internal BattleView Read(BattleFrame frame)
        {
            if (frame == null || frame.Weather.Tick != Tick || !Matches(frame, true, !Closed)) return null;
            bool location = Observe(frame, out var a, out var b);
            if (!location && !Closed) return null;
            var source = frame.Player.Contact.Body;
            var target = frame.Enemy.Contact.Body;
            return new BattleView
            {
                Tick = Tick, StartTick = StartTick, LastSequence = LastSequence,
                Distance = a.Distance, Bearing = a.Bearing, Visible = location && Seen(a),
                Gap = CombatSight.Gap(source, target), RelativeSpeed = CombatSight.RelativeSpeed(source, target),
                Retreating = retreat, EnemyRetreating = EnemyRetreating, EscapeTicks = escaped,
                BoardTicks = close, Boarding = Boarding, CanSteady = Prompt(Tick + 1), Round = round,
                RoundTick = Boarding ? (int)(Tick - roundStart) : 0, PlayerWins = playerWins, EnemyWins = enemyWins,
                CanBoard = !Closed && !retreat && !Offer && !usedBoard && close == CloseTicks &&
                    Party(player, frame.Player, Tick).Length != 0,
                EnemySurrendered = Offer, OfferTicks = Offer ? (int)(offered + OfferWindow - Tick) : 0,
                Solid = player.Loose(Ammunition.Solid), Chain = player.Loose(Ammunition.Chain),
                Grape = player.Loose(Ammunition.Grape), Outcome = Outcome,
                Slots = Slots(player, frame.Player, a), EnemySlots = Slots(enemy, frame.Enemy, b)
            };
        }
    }
}
