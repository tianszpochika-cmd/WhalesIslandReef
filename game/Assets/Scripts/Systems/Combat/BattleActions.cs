using System;
using System.Collections.Generic;
using Whalebone.Systems.Crew;
using Whalebone.Systems.Navigation;

namespace Whalebone.Systems.Combat
{
    internal sealed partial class BattleState
    {
        private Verdict Inspect(BattleCommand command)
        {
            if (command.Action == BattleAction.None)
                return command.Sequence == 0 && command.Position == 0 && command.Round == Ammunition.Empty
                    ? Verdict.Accepted : Verdict.Invalid;
            if (command.Tick != Tick) return Verdict.BadTick;
            if (command.Sequence <= LastSequence || command.Sequence == long.MaxValue) return Verdict.OldCommand;
            if (command.Action < BattleAction.Assign || command.Action > BattleAction.Release) return Verdict.Invalid;
            bool slot = command.Action <= BattleAction.Fire;
            if (command.Position < 0 || (slot ? command.Position >= player.Guns.Cannons : command.Position != 0))
                return Verdict.BadPosition;
            if (command.Action == BattleAction.Load || command.Action == BattleAction.Fire)
            {
                if (command.Round < Ammunition.Solid || command.Round > Ammunition.Grape) return Verdict.BadRound;
            }
            else if (command.Round != Ammunition.Empty) return Verdict.BadRound;
            if (command.Action == BattleAction.Surrender) return Verdict.Accepted;
            if (Offer) return command.Action == BattleAction.Accept || command.Action == BattleAction.Release
                ? Verdict.Accepted : Verdict.Busy;
            if (command.Action == BattleAction.Retreat) return retreat ? Verdict.Busy : Verdict.Accepted;
            if (command.Action == BattleAction.Steady) return Prompt(Tick) ? Verdict.Accepted : Verdict.Busy;
            if (Boarding) return Verdict.Boarding;
            if (command.Action == BattleAction.Board)
                return !usedBoard && close >= CloseTicks && !retreat ? Verdict.Accepted : Verdict.Busy;
            return slot ? Verdict.Accepted : Verdict.Invalid;
        }

        private BattleCommand EnemyOrder(BattleSide side, in GameSight sight)
        {
            long elapsed = Tick - StartTick;
            if (elapsed % 50 != 0 || EnemyRetreating || Boarding || Offer) return default;
            bool canSend = Party(enemy, side, Tick).Length > 0;
            if (!retreat && !usedBoard && close >= CloseTicks && canSend)
                return new BattleCommand(BattleAction.Board, Tick, elapsed);
            if (enemy.Solid + enemy.Chain + enemy.Grape == 0 && !canSend)
                return new BattleCommand(BattleAction.Retreat, Tick, elapsed);
            var slot = enemy.Guns[0];
            if (slot.Required > 0 && slot.Progress + 1 >= slot.Required && sight.ClearLine)
                return new BattleCommand(BattleAction.Fire, Tick, elapsed, 0, slot.Round);
            if (slot.Round == Ammunition.Empty)
                for (var round = Ammunition.Solid; round <= Ammunition.Grape; round++)
                    if (enemy.Loose(round) > 0)
                        return new BattleCommand(BattleAction.Load, Tick, elapsed, 0, round);
            return default;
        }

        // 先完成本步值岗，再处理本步唯一命令。调动失败时按原岗推进，绝不额外推进一次。
        private Verdict Work(Line line, BattleSide side, BattleCommand command, in GameSight sight, bool pause,
            out BattleShot shot, out string[] names)
        {
            shot = default;
            bool move = command.Action == BattleAction.Assign || command.Action == BattleAction.Load;
            int first = move ? command.Position : line.Selected;
            var posts = Stations(line, side, Tick, first, pause, out names);
            var advanced = line.Guns.Advance(Tick, posts, pause);
            if (advanced.Status != Verdict.Accepted) throw new InvalidOperationException("战局与装填步不同步");
            var guns = advanced.Next;
            int slot = command.Position;
            BatteryChange op = default;
            switch (command.Action)
            {
                case BattleAction.Assign:
                    op = new BatteryChange(guns, posts[slot].Member == 0 ? Verdict.Vacant :
                        slot == line.Selected ? Verdict.Busy : Verdict.Accepted);
                    break;
                case BattleAction.Load:
                    op = guns.Load(Tick, command.Sequence, slot, command.Round, line.Loose(command.Round));
                    break;
                case BattleAction.Unload:
                    op = guns.Unload(Tick, command.Sequence, slot, true);
                    break;
                case BattleAction.Fire:
                    if (posts[slot].Member == 0) op = new BatteryChange(guns, Verdict.Vacant);
                    else if (!guns[slot].Ready || guns[slot].Round != command.Round) op = new BatteryChange(guns, Verdict.NoMatch);
                    else op = guns.Fire(Tick, command.Sequence, BatteryState.Side(slot), command.Round, sight);
                    break;
                default:
                    line.Guns = guns;
                    return Verdict.Accepted;
            }
            if (op.Status != Verdict.Accepted)
            {
                if (first != line.Selected)
                {
                    posts = Stations(line, side, Tick, line.Selected, pause, out names);
                    guns = line.Guns.Advance(Tick, posts, pause).Next;
                }
                line.Guns = guns;
                return op.Status;
            }
            if (move) line.Selected = first;
            line.Guns = op.Next;
            shot = new BattleShot(op);
            line.Spend(shot);
            return Verdict.Accepted;
        }

        private int ApplyHits(Line victim, BattleSide side, string[] names, BattleShot incoming,
            ref List<string> injured)
        {
            if (incoming.Hits == 0) return 0;
            if (incoming.Round == Ammunition.Solid)
            {
                // 向船况所有者交付原始请求。耐久已为零的临时封堵仍可能被打破。
                int requested = incoming.Hits * 12;
                victim.Hull = Math.Max(0, victim.Hull - requested);
                return requested;
            }
            if (incoming.Round == Ammunition.Chain) victim.SailUntil = Tick + 500;
            if (incoming.Round == Ammunition.Grape)
            {
                int left = incoming.Hits;
                for (int group = 0; group < 2 && left > 0; group++)
                    foreach (var id in victim.Roster)
                    {
                        if ((Array.IndexOf(names, id) >= 0) != (group == 0) ||
                            !Available(victim, side, Person(side, id), Tick)) continue;
                        victim.Wound(id, Tick);
                        (injured ??= new List<string>()).Add(id);
                        if (--left == 0) break;
                    }
            }
            return 0;
        }

        private void BeginRound(BattleFrame frame)
        {
            player.Party = Party(player, frame.Player, Tick);
            enemy.Party = Party(enemy, frame.Enemy, Tick);
            if (player.Party.Length == 0 && enemy.Party.Length == 0) { ClearBoard(); return; }
            if (player.Party.Length == 0) { Finish(BattleOutcome.Defeat); return; }
            if (enemy.Party.Length == 0) { OfferTerms(); return; }
            round++;
            roundStart = Tick;
            steady = false;
        }

        private int Strength(Line line, BattleSide side, out string first)
        {
            first = null;
            int total = 0;
            foreach (var id in line.Party)
            {
                var actor = Person(side, id);
                if (!Available(line, side, actor, Tick)) continue;
                first ??= id;
                total += 2 + (int)(2 * Math.Min(4, actor.Stats.EffectiveSkill(SkillType.Combat)));
            }
            return total;
        }

        private void ResolveRound(BattleFrame frame, ref List<string> ourInjuries, ref List<string> theirInjuries)
        {
            int a = Strength(player, frame.Player, out var us);
            int b = Strength(enemy, frame.Enemy, out var them);
            if (a == 0 && b == 0) { ClearBoard(); return; }
            if (a == 0) { Finish(BattleOutcome.Defeat); return; }
            if (b == 0) { OfferTerms(); return; }
            if (steady) a += 2;
            if (a > b)
            {
                playerWins++;
                enemy.Wound(them, Tick);
                (theirInjuries ??= new List<string>()).Add(them);
            }
            if (a < b)
            {
                enemyWins++;
                player.Wound(us, Tick);
                (ourInjuries ??= new List<string>()).Add(us);
            }
            if (playerWins == 2) OfferTerms();
            else if (enemyWins == 2) Finish(BattleOutcome.Defeat);
            else if (round == 3) ClearBoard();
            else BeginRound(frame);
        }
    }
}
