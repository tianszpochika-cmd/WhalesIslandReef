using System;
using System.Collections.Generic;
using Whalebone.Systems.Navigation;

namespace Whalebone.Systems.Combat
{
    internal sealed partial class BattleState
    {
        private const int Version = 1;

        // 只交付本地基本类型。物理现场、库存凭证与整体校验由同一存档事务持有。
        internal Dictionary<string, object> Encode() => new Dictionary<string, object>
        {
            ["version"] = (long)Version, ["id"] = Id, ["world"] = world, ["seed"] = (long)seed,
            ["climate"] = (long)climate, ["start"] = StartTick, ["tick"] = Tick, ["sequence"] = LastSequence,
            ["outcome"] = (long)Outcome, ["retreat"] = retreat, ["away"] = EnemyRetreating,
            ["escape"] = (long)escaped, ["close"] = (long)close, ["used"] = usedBoard,
            ["round"] = (long)round, ["roundStart"] = roundStart, ["steady"] = steady,
            ["ours"] = (long)playerWins, ["theirs"] = (long)enemyWins, ["offered"] = offered,
            ["player"] = EncodeLine(player), ["enemy"] = EncodeLine(enemy)
        };

        private Dictionary<string, object> EncodeLine(Line line)
        {
            var slots = new List<object>();
            for (int i = 0; i < line.Guns.Cannons; i++)
            {
                var row = line.Guns[i];
                slots.Add(new List<object> { (long)row.Round, (long)row.Progress, (long)row.Required });
            }
            var roster = new List<object>();
            foreach (var id in line.Roster)
                roster.Add(new List<object> { id, line.Resting(id, Tick) ? line.Rest[id] : 0L });
            return new Dictionary<string, object>
            {
                ["ship"] = line.Ship, ["type"] = line.Type, ["hull"] = (long)line.Hull,
                ["east"] = line.East, ["north"] = line.North, ["heading"] = line.Heading,
                ["solid"] = (long)line.Solid, ["chain"] = (long)line.Chain, ["grape"] = (long)line.Grape,
                ["slots"] = slots, ["selected"] = (long)line.Selected, ["last"] = line.Guns.LastSequence,
                ["sail"] = line.SailUntil, ["roster"] = roster, ["party"] = new List<object>(line.Party)
            };
        }

        private static void Require(bool condition)
        {
            if (!condition) throw new FormatException("战局与同一步船籍、时钟或行动记录不符");
        }

        private static T Value<T>(Dictionary<string, object> source, string name)
        {
            if (source != null && source.TryGetValue(name, out var value) && value is T result) return result;
            throw new FormatException("战局字段缺失或类型错误 " + name);
        }

        private static int Number(object value, int low, int high)
        {
            if (value is long n && low <= n && n <= high) return (int)n;
            throw new FormatException("战局计数越界");
        }

        // 恢复时使用已结算的双方实体。禁止借读取执行交班、伤害、过账或重演上步命令。
        internal static BattleState Decode(Dictionary<string, object> data, BattleFrame frame)
        {
            Require(data != null && data.Count == 22 && ValidFrame(frame, false));
            long N(string key) => Value<long>(data, key);
            int I(string key, int max) => Number(N(key), 0, max);
            Require(N("version") == Version);
            var next = new BattleState
            {
                Id = Value<string>(data, "id"), world = Value<string>(data, "world"),
                seed = Number(N("seed"), int.MinValue, int.MaxValue), climate = (WeatherModel)I("climate", 1),
                StartTick = N("start"), Tick = N("tick"), LastSequence = N("sequence"),
                Outcome = (BattleOutcome)I("outcome", (int)BattleOutcome.Wreck),
                retreat = Value<bool>(data, "retreat"), EnemyRetreating = Value<bool>(data, "away"),
                escaped = I("escape", LostTicks - 1), close = I("close", CloseTicks),
                usedBoard = Value<bool>(data, "used"), round = I("round", 3), roundStart = N("roundStart"),
                steady = Value<bool>(data, "steady"), playerWins = I("ours", 1), enemyWins = I("theirs", 1),
                offered = N("offered")
            };
            next.ValidateTiming(frame);
            next.player = next.DecodeLine(Value<Dictionary<string, object>>(data, "player"), frame.Player, false);
            next.enemy = next.DecodeLine(Value<Dictionary<string, object>>(data, "enemy"), frame.Enemy, true);
            Require(next.Matches(frame, true, false));
            return next;
        }

        private void ValidateTiming(BattleFrame frame)
        {
            Require(!string.IsNullOrWhiteSpace(Id) && Id.Length <= 256 &&
                StartTick >= 0 && StartTick <= long.MaxValue - 7000 && Tick >= StartTick &&
                Tick == frame.Weather.Tick && Tick <= StartTick + MaxTicks + OfferWindow &&
                LastSequence >= 0 && LastSequence < long.MaxValue);
            long age = Tick - StartTick;
            Require((age > 0 || LastSequence == 0 && !Closed && !retreat && !EnemyRetreating) &&
                (age < MaxTicks || Closed || Offer) && (Outcome != BattleOutcome.Wreck || frame.Player.Contact.Sunk) &&
                (Closed || !frame.Player.Contact.Sunk && !frame.Enemy.Contact.Sunk));
            Require(escaped <= age && close <= age && (escaped == 0 || close == 0) &&
                (!usedBoard || age >= CloseTicks && close == 0));
            if (Offer)
                Require(offered > StartTick && offered <= Tick && offered <= StartTick + MaxTicks &&
                    Tick - offered < OfferWindow && !Closed);
            if (Offer || Closed)
                Require(!Boarding && !retreat && !EnemyRetreating && escaped == 0 && close == 0);
            if (Boarding)
                Require(usedBoard && roundStart >= StartTick + CloseTicks + (round - 1) * RoundLength &&
                    roundStart <= Tick && Tick - roundStart < RoundLength &&
                    (!steady || Tick - roundStart >= 26 && LastSequence > 0) &&
                    playerWins + enemyWins < round && !retreat && escaped == 0);
            else Require(!steady && roundStart == 0 && playerWins == 0 && enemyWins == 0);
        }

        private Line DecodeLine(Dictionary<string, object> row, BattleSide side, bool isEnemy)
        {
            Require(row.Count == 15);
            long N(string key) => Value<long>(row, key);
            var contact = side.Contact;
            var slots = Value<List<object>>(row, "slots");
            var names = Value<List<object>>(row, "roster");
            var party = Value<List<object>>(row, "party");
            long last = N("last");
            long age = Tick - StartTick;
            Require(slots.Count == contact.Installed && names.Count == side.Crew.Count &&
                (Boarding ? party.Count >= 1 && party.Count <= 2 : party.Count == 0) &&
                (isEnemy ? last <= age && last % 50 == 0 : last <= LastSequence) && last >= 0);
            var positions = new LoadingSlot[slots.Count];
            for (int i = 0; i < slots.Count; i++)
            {
                var slot = slots[i] as List<object>;
                Require(slot != null && slot.Count == 3);
                var roundType = (Ammunition)Number(slot[0], 0, 3);
                int progress = Number(slot[1], 0, 400);
                int required = Number(slot[2], 0, 400);
                Require(roundType == Ammunition.Empty || !Closed && last > 0 && progress <= age - (isEnemy ? 50 : 1));
                positions[i] = new LoadingSlot(roundType, progress, required);
            }

            var line = Line.Create(side, Tick);
            Require(Value<string>(row, "ship") == line.Ship && Value<string>(row, "type") == line.Type &&
                N("hull") == line.Hull && N("solid") == line.Solid && N("chain") == line.Chain &&
                N("grape") == line.Grape && N("east") == line.East && N("north") == line.North && N("heading") == line.Heading);
            line.Guns = BatteryState.Resume(Tick, HullDesign.Find(line.Type).CannonLimit, positions, last);
            line.Selected = Number(N("selected"), 0, Math.Max(0, positions.Length - 1));
            line.SailUntil = N("sail");
            Require(line.Loose(Ammunition.Solid) >= 0 && line.Loose(Ammunition.Chain) >= 0 &&
                line.Loose(Ammunition.Grape) >= 0 &&
                (line.SailUntil == 0 || line.SailUntil > StartTick + 500 && line.SailUntil <= Tick + 500) &&
                (!Closed || line.Selected == 0 && last == 0));
            for (int i = 0; i < names.Count; i++)
            {
                var actor = names[i] as List<object>;
                Require(actor != null && actor.Count == 2 && actor[0] as string == line.Roster[i] && actor[1] is long);
                long until = (long)actor[1];
                Require(until == 0 || until > Tick && until <= Tick + 250);
                if (until > Tick) line.Rest.Add(line.Roster[i], until);
            }
            line.Party = new string[party.Count];
            for (int i = 0; i < party.Count; i++)
            {
                var id = party[i] as string;
                Require(id != null && Array.BinarySearch(line.Roster, id, StringComparer.Ordinal) >= 0 &&
                    !line.Rest.ContainsKey(id) && (i == 0 || string.CompareOrdinal(line.Party[i - 1], id) < 0));
                line.Party[i] = id;
            }
            return line;
        }
    }
}
