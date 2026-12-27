using System;
using System.Collections.Generic;
using Whalebone.Systems.Crew;
using Whalebone.Systems.Navigation;

namespace Whalebone.Systems.Combat
{
    /// <summary>一次双船遭遇的已确认进度。每次 Advance 只生成下一物理步的候选。</summary>
    internal sealed partial class BattleState
    {
        private const int CloseTicks = 50, LostTicks = 250, MaxTicks = 6000, OfferWindow = 250;
        private const int RoundLength = 150;
        private string world;
        private int seed;
        private WeatherModel climate;
        private Line player, enemy;
        private bool retreat, usedBoard, steady;
        private int escaped, close, round, playerWins, enemyWins;
        private long offered, roundStart;
        private BattleState() { }

        internal string Id { get; private set; }
        internal long Tick { get; private set; }
        internal long StartTick { get; private set; }
        internal long LastSequence { get; private set; }
        internal bool EnemyRetreating { get; private set; }
        internal BattleOutcome Outcome { get; private set; }
        internal int PlayerLoaded => player.Guns.LoadedCount;
        internal int EnemyLoaded => enemy.Guns.LoadedCount;
        internal long PlayerSailUntil => player.SailUntil;
        internal long EnemySailUntil => enemy.SailUntil;
        private bool Boarding => round != 0;
        private bool Offer => offered != 0;
        private bool Closed => Outcome != BattleOutcome.None;
        private bool Prompt(long tick) => Boarding && !steady && tick - roundStart >= 26 && tick - roundStart <= 100;

        private static bool ValidFrame(BattleFrame frame, bool watch)
        {
            if (frame?.Player == null || frame.Enemy == null) return false;
            var weather = frame.Weather;
            var a = frame.Player.Contact;
            var b = frame.Enemy.Contact;
            if (weather.Tick < 0 || weather.Tick == long.MaxValue || string.IsNullOrWhiteSpace(a.World) ||
                a.Ship == b.Ship || weather.Model != WeatherModel.Legacy && weather.Model != WeatherModel.Coastal)
                return false;
            return Valid(frame.Player, weather, a.World, true, watch) && Valid(frame.Enemy, weather, a.World, false, watch);
        }

        private bool Matches(BattleFrame frame, bool reading, bool watch) =>
            ValidFrame(frame, watch) && frame.Player.Contact.World == world && frame.Weather.Seed == seed &&
            frame.Weather.Model == climate && player.Matches(frame.Player, reading) && enemy.Matches(frame.Enemy, reading);

        internal static BattleState Start(string id, BattleFrame frame)
        {
            if (string.IsNullOrWhiteSpace(id) || id.Length > 256 || !ValidFrame(frame, true) ||
                frame.Weather.Tick > long.MaxValue - 7000 || frame.Player.Contact.Loaded != 0 ||
                frame.Enemy.Contact.Loaded != 0 || frame.Player.Contact.Sunk || frame.Enemy.Contact.Sunk ||
                ((CrewWatch)frame.Player.Watch).Capture().Records.Count != frame.Player.Crew.Count ||
                ((CrewWatch)frame.Enemy.Watch).Capture().Records.Count != frame.Enemy.Crew.Count ||
                !Observe(frame, out _, out _))
                throw new ArgumentException("遭遇起点与船籍、岗位、时刻或弹药不符");
            long start = frame.Weather.Tick;
            return new BattleState
            {
                Id = id, Tick = start, StartTick = start, seed = frame.Weather.Seed,
                world = frame.Player.Contact.World, climate = frame.Weather.Model,
                player = Line.Create(frame.Player, start), enemy = Line.Create(frame.Enemy, start)
            };
        }

        private static bool Observe(BattleFrame frame, out GameSight ours, out GameSight theirs)
        {
            var a = frame.Player.Contact;
            var b = frame.Enemy.Contact;
            var status = CombatSight.Observe(a, b, frame.Weather, Array.Empty<CombatContact>(), out ours);
            theirs = default;
            if (status != Verdict.Accepted && status != Verdict.Obstructed) return false;
            double back = ours.Bearing + a.Body.Heading + 180 - b.Body.Heading;
            back %= 360;
            if (back < -180) back += 360;
            if (back > 180) back -= 360;
            theirs = new GameSight(ours.Tick, ours.Distance, back, ours.Visibility, b.Body.Roll, ours.Rain,
                ours.ClearLine, ours.ClearHulls);
            return true;
        }

        private static bool Seen(in GameSight sight) =>
            sight.ClearLine && sight.ClearHulls && sight.Distance <= sight.Visibility;

        private static bool CloseEnough(BattleFrame frame, in GameSight sight)
        {
            if (!Seen(sight) || sight.Distance > 20) return false;
            var a = frame.Player.Contact.Body;
            var b = frame.Enemy.Contact.Body;
            return CombatSight.Gap(a, b) <= 3 && CombatSight.RelativeSpeed(a, b) <= 1;
        }

        private BattleState Fork(BattleFrame frame)
        {
            var next = (BattleState)MemberwiseClone();
            next.Tick = frame.Weather.Tick;
            next.player = player.Copy();
            next.enemy = enemy.Copy();
            next.player.Hull = frame.Player.Hull;
            next.enemy.Hull = frame.Enemy.Hull;
            next.player.Place(frame.Player.Contact.Body);
            next.enemy.Place(frame.Enemy.Contact.Body);
            return next;
        }

        private void ClearBoard()
        {
            round = close = playerWins = enemyWins = 0;
            roundStart = 0;
            steady = false;
            player.Party = enemy.Party = Array.Empty<string>();
        }

        private void OfferTerms()
        {
            ClearBoard();
            offered = Tick;
            escaped = 0;
            retreat = EnemyRetreating = false;
        }

        private void Finish(BattleOutcome outcome)
        {
            ClearBoard();
            Outcome = outcome;
            offered = escaped = 0;
            retreat = EnemyRetreating = false;
            // 库存按含已装件数记账，清空占用即全部归还，不能给宿主另发退款或补弹事件。
            player.Clear(Tick);
            enemy.Clear(Tick);
        }

        internal BattleChange Advance(BattleFrame frame, BattleCommand command = default, bool moored = false)
        {
            if (Closed) return new BattleChange(this, Verdict.Invalid);
            if (frame == null || frame.Weather.Tick != Tick + 1) return new BattleChange(this, Verdict.BadTick);
            bool wreck = frame.Player?.Contact.Sunk == true || frame.Enemy?.Contact.Sunk == true;
            if (!Matches(frame, false, !wreck)) return new BattleChange(this, Verdict.Invalid);
            var next = Fork(frame);
            // 同拍先处理本船沉没，再响应宿主已核实的靠泊。两者都不能再发射或接受投降。
            if (wreck || moored)
            {
                next.Finish(frame.Player.Contact.Sunk ? BattleOutcome.Wreck :
                    moored ? BattleOutcome.Escape : BattleOutcome.Release);
                return new BattleChange(next, Verdict.Invalid, true, true);
            }
            if (!Observe(frame, out var ours, out var theirs)) return new BattleChange(this, Verdict.BadObservation);
            return next.Resolve(frame, command, ours, theirs);
        }
    }
}
