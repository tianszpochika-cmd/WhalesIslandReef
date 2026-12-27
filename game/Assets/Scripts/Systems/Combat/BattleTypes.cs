using System;
using System.Collections.Generic;
using Whalebone.Systems.Crew;
using Whalebone.Systems.Navigation;

namespace Whalebone.Systems.Combat
{
    public enum BattleAction { None, Assign, Load, Unload, Fire, Retreat, Board, Steady, Surrender, Accept, Release }
    public enum BattleOutcome { None, Surrender, Defeat, Prize, Release, Escape, Wreck }

    /// <summary>意图只针对下一物理步。位置从零起，按左右舷交替排列。默认值表示本步无操作。</summary>
    public readonly struct BattleCommand
    {
        public readonly BattleAction Action;
        public readonly long Tick, Sequence;
        public readonly int Position;
        public readonly Ammunition Round;

        public BattleCommand(BattleAction action, long tick, long sequence, int position = 0,
            Ammunition round = Ammunition.Empty)
        {
            Action = action;
            Tick = tick;
            Sequence = sequence;
            Position = position;
            Round = round;
        }
    }

    /// <summary>一条船的同拍事实。库存总量含炮位内未发射件，装卸只转移占用。</summary>
    internal sealed class BattleSide
    {
        internal readonly CombatContact Contact;
        internal readonly int Hull, Solid, Chain, Grape;
        internal readonly IWatchReadings Watch;
        internal readonly IReadOnlyList<CrewMember> Crew;

        internal BattleSide(CombatContact contact, int hull, IWatchReadings watch, IReadOnlyList<CrewMember> crew,
            int solid, int chain, int grape)
        {
            Contact = contact;
            Hull = hull;
            Watch = watch;
            Crew = crew;
            Solid = solid;
            Chain = chain;
            Grape = grape;
        }

        internal int Total(Ammunition round) => round switch
        {
            Ammunition.Solid => Solid, Ammunition.Chain => Chain, Ammunition.Grape => Grape, _ => 0
        };
    }

    internal sealed class BattleFrame
    {
        internal readonly WeatherFrame Weather;
        internal readonly BattleSide Player, Enemy;
        internal BattleFrame(WeatherFrame weather, BattleSide player, BattleSide enemy)
        {
            Weather = weather;
            Player = player;
            Enemy = enemy;
        }
    }

    internal readonly struct BattleShot
    {
        internal readonly int FiredMask, HitMask, Spent, Hits;
        internal readonly Ammunition Round;

        internal BattleShot(BatteryChange shot)
        {
            FiredMask = shot.FiredMask;
            HitMask = shot.HitMask;
            Spent = shot.Spent;
            Hits = shot.Hits;
            Round = shot.FiredMask == 0 ? Ammunition.Empty : shot.Round;
        }
    }

    /// <summary>两船效果同时裁决。原状态不会被修改，宿主在全体提交成功后方可发布 Next。</summary>
    internal sealed class BattleChange
    {
        internal BattleState Next { get; }
        internal Verdict Status { get; }
        internal bool Advanced { get; }
        internal bool Record { get; }
        internal BattleShot PlayerShot { get; }
        internal BattleShot EnemyShot { get; }
        internal int PlayerDamage { get; }
        internal int EnemyDamage { get; }
        internal IReadOnlyList<string> PlayerInjured { get; }
        internal IReadOnlyList<string> EnemyInjured { get; }
        internal long PlayerSailUntil => Next.PlayerSailUntil;
        internal long EnemySailUntil => Next.EnemySailUntil;
        internal int PlayerLoaded => Next.PlayerLoaded;
        internal int EnemyLoaded => Next.EnemyLoaded;
        internal BattleOutcome Outcome => Next.Outcome;

        internal BattleChange(BattleState next, Verdict status, bool advanced = false, bool record = false,
            BattleShot playerShot = default, BattleShot enemyShot = default, int playerDamage = 0,
            int enemyDamage = 0, List<string> playerInjured = null, List<string> enemyInjured = null)
        {
            Next = next;
            Status = status;
            Advanced = advanced;
            Record = record;
            PlayerShot = playerShot;
            EnemyShot = enemyShot;
            PlayerDamage = playerDamage;
            EnemyDamage = enemyDamage;
            PlayerInjured = playerInjured == null ? Array.Empty<string>() : playerInjured.AsReadOnly();
            EnemyInjured = enemyInjured == null ? Array.Empty<string>() : enemyInjured.AsReadOnly();
        }
    }

    public sealed class BattleSlot
    {
        internal BattleSlot() { }
        public int Position { get; internal set; }
        public int Progress { get; internal set; }
        public int Required { get; internal set; }
        public int Score { get; internal set; }
        public bool Ready { get; internal set; }
        public bool Staffed { get; internal set; }
        public bool CanFire { get; internal set; }
        public string CrewId { get; internal set; }
        public Ammunition Round { get; internal set; }
        public Broadside Side => BatteryState.Side(Position);
        public Verdict Status { get; internal set; }
    }

    public sealed class BattleView
    {
        internal BattleView() { }
        public long Tick { get; internal set; }
        public long StartTick { get; internal set; }
        public long LastSequence { get; internal set; }
        public double Distance { get; internal set; }
        public double Bearing { get; internal set; }
        public double Gap { get; internal set; }
        public double RelativeSpeed { get; internal set; }
        public bool Visible { get; internal set; }
        public bool Retreating { get; internal set; }
        public bool EnemyRetreating { get; internal set; }
        public bool CanBoard { get; internal set; }
        public bool Boarding { get; internal set; }
        public bool CanSteady { get; internal set; }
        public bool EnemySurrendered { get; internal set; }
        public int EscapeTicks { get; internal set; }
        public int BoardTicks { get; internal set; }
        public int Round { get; internal set; }
        public int RoundTick { get; internal set; }
        public int PlayerWins { get; internal set; }
        public int EnemyWins { get; internal set; }
        public int OfferTicks { get; internal set; }
        public int Solid { get; internal set; }
        public int Chain { get; internal set; }
        public int Grape { get; internal set; }
        public BattleOutcome Outcome { get; internal set; }
        public IReadOnlyList<BattleSlot> Slots { get; internal set; }
        public IReadOnlyList<BattleSlot> EnemySlots { get; internal set; }
    }
}
