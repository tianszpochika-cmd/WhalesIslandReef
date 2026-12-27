using System;
using System.Collections.Generic;
using System.Linq;
using Whalebone.Systems.Crew;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Survival;

namespace Whalebone.Systems.Events
{
    /// <summary>固定规则编号。已有事件不可重排，改规则时需要另建版本。</summary>
    public enum VoyageEvent
    {
        Squall = 1, FogWatch = 2, Embers = 3, RationFight = 4, Agitation = 5,
        TavernQuarrel = 6, WreckClue = 7, ParrotGrove = 8
    }

    /// <summary>三类独立的触发来源。</summary>
    public enum EventGroup { Natural, Human, Exploration }

    /// <summary>只有 Hit 和 Miss 代表本次判定已经提交。Replay 不再次交付效果。</summary>
    public enum EventStatus { Ineligible, CoolingDown, Hit, Miss, Replay, Stale, Rejected }

    /// <summary>由世界宿主在同一已确认的物理步读取。不接受来自文本或界面的概率、掷骰或奖励数量。</summary>
    internal sealed class EventFrame
    {
        internal readonly string World, Ship;
        internal readonly WeatherFrame Weather;
        internal readonly SupplyView Stores;
        internal readonly IslandSite Berth, Nearest;
        internal readonly bool Underway;
        internal readonly double Sail, Range;
        internal readonly CrewMember[] Crew;
        internal readonly CrewMember Lookout;
        private readonly WeatherClock clock;
        private readonly FishingBoat boat;
        private readonly IReadOnlyList<CrewMember> active;
        private readonly IReadOnlyList<string> manifest;
        private readonly (string role, float morale, float loyalty, float fatigue, float health)[] initial;

        internal bool Current()
        {
            if (clock.Tick != Weather.Tick || active.Count != Crew.Length || manifest.Count != Crew.Length ||
                boat.Sail != Sail || (boat.LastTick != Weather.Tick && !(boat.LastTick == -1 && Weather.Tick == 0)) ||
                IslandChart.MooredAt(boat) != Berth || (boat.IsAnchored && !boat.IsGrounded) != Stores.Anchored)
                return false;
            for (int i = 0; i < Crew.Length; ++i)
            {
                var member = Crew[i];
                var stats = member.Stats;
                if (!active.Contains(member) || !manifest.Contains(member.Id) ||
                    member.CheckCommand("report", true) == CrewDecision.Unauthorized ||
                    initial[i] != (member.Role, stats.Morale, stats.Loyalty, stats.Fatigue, stats.Health))
                    return false;
            }
            return true;
        }

        internal EventFrame(string world, string ship, WeatherClock clock, FishingBoat boat,
            SupplyView stores, IReadOnlyList<string> manifest, IReadOnlyList<CrewMember> crew,
            IWatchReadings watch)
        {
            if (string.IsNullOrWhiteSpace(world) || string.IsNullOrWhiteSpace(ship) || clock == null || boat == null ||
                stores == null || manifest == null || crew == null || watch == null ||
                watch.Tick != clock.Tick || stores.Tick != clock.Tick ||
                (boat.LastTick != clock.Tick && !(clock.Tick == 0 && boat.LastTick == -1)) ||
                crew.Count != manifest.Count || stores.People != crew.Count + 1 ||
                stores.Anchored != (boat.IsAnchored && !boat.IsGrounded))
                throw new ArgumentException("事件需要同一物理步的船只、值更和补给事实");
            var ids = new HashSet<string>(manifest, StringComparer.Ordinal);
            foreach (var actor in crew)
                if (actor == null || !ids.Remove(actor.Id) || actor.CheckCommand("report", true) == CrewDecision.Unauthorized)
                    throw new ArgumentException("事件在船身份不一致");
            this.clock = clock;
            this.boat = boat;
            this.active = crew;
            this.manifest = manifest;
            World = world;
            Ship = ship;
            Weather = clock.Current;
            Stores = stores;
            Berth = IslandChart.MooredAt(boat);
            Nearest = IslandChart.Nearest(boat.X, boat.Z);
            double dx = Nearest.BerthX - boat.X, dz = Nearest.BerthZ - boat.Z;
            Range = Math.Sqrt(dx * dx + dz * dz);
            Underway = !boat.IsAnchored && !boat.IsGrounded && boat.Speed > .1;
            Sail = boat.Sail;
            Crew = crew.OrderBy(member => member.Id, StringComparer.Ordinal).ToArray();
            initial = Crew.Select(m => (m.Role, m.Stats.Morale, m.Stats.Loyalty, m.Stats.Fatigue, m.Stats.Health)).ToArray();
            var lookout = watch.Recommend(WatchPost.Lookout);
            if (lookout.CurrentId != null)
            {
                var member = Crew.SingleOrDefault(a => a.Id == lookout.CurrentId);
                if (member == null || member.Role != "lookout")
                    throw new ArgumentException("瞭望岗位与名册不符");
                if (lookout.Incumbent == CrewDecision.Allowed) Lookout = member;
            }
            if (stores.AtSpring && Berth != IslandChart.Islet || stores.Raining != (Weather.Rain > 0))
                throw new ArgumentException("补给现场与泊位或天气不符");
        }
    }

    /// <summary>时间和地点是触发前提。尚无船舱火药库，飞火事件只发生在已点燃的礁心岛营火。</summary>
    internal static class EventRules
    {
        internal const int Window = 2500;

        internal static EventGroup Group(VoyageEvent kind) => kind switch
        {
            VoyageEvent.Squall or VoyageEvent.FogWatch or VoyageEvent.Embers => EventGroup.Natural,
            VoyageEvent.RationFight or VoyageEvent.Agitation or VoyageEvent.TavernQuarrel => EventGroup.Human,
            VoyageEvent.WreckClue or VoyageEvent.ParrotGrove => EventGroup.Exploration,
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };

        internal static int Cooldown(VoyageEvent kind) => kind switch
        {
            VoyageEvent.Squall => 15000,
            VoyageEvent.FogWatch => 10000,
            VoyageEvent.Embers => 5000,
            VoyageEvent.RationFight => 30000,
            VoyageEvent.Agitation => 60000,
            VoyageEvent.TavernQuarrel => 30000,
            VoyageEvent.WreckClue => 60000,
            VoyageEvent.ParrotGrove => 30000,
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };

        internal static int BaseChance(VoyageEvent kind) => kind switch
        {
            VoyageEvent.Squall => 1800,
            VoyageEvent.FogWatch => 1400,
            VoyageEvent.Embers => 2200,
            VoyageEvent.RationFight => 1500,
            VoyageEvent.Agitation => 1800,
            VoyageEvent.TavernQuarrel => 1200,
            VoyageEvent.WreckClue => 1200,
            VoyageEvent.ParrotGrove => 1600,
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };

        internal static SupplyAction? StoreAction(VoyageEvent kind) => kind switch
        {
            VoyageEvent.Embers => SupplyAction.Extinguish,
            VoyageEvent.ParrotGrove => SupplyAction.Fruit,
            _ => null
        };

        internal static bool Eligible(VoyageEvent kind, EventFrame frame, out CrewMember member, out int modifier)
        {
            var crew = frame.Crew;
            var weather = frame.Weather;
            var supply = frame.Stores;
            member = null;
            modifier = 0;
            if (crew.Length == 0 && !StoreAction(kind).HasValue) return false;
            // 名册已按稳定 ID 排序，同分时不依赖 Unity 查找顺序。
            switch (kind)
            {
                case VoyageEvent.Squall:
                    if (!frame.Underway || frame.Sail < .45 || weather.WindSpeed < 12) return false;
                    member = crew.OrderByDescending(m => m.Stats.Fatigue).First();
                    modifier = Bonus(member, "storm");
                    return true;
                case VoyageEvent.FogWatch:
                    if (!frame.Underway || weather.Visibility >= 500) return false;
                    member = frame.Lookout ?? crew[0];
                    modifier = frame.Lookout == null ? 450 : -Skill(member, 200);
                    return true;
                case VoyageEvent.Embers:
                    return supply.AtSpring && supply.Fire && weather.Rain == 0 && weather.WindSpeed >= 4 &&
                        supply.CanExecute(SupplyAction.Extinguish);
                case VoyageEvent.RationFight:
                    if (crew.Length < 2 || !(supply.Hungry || supply.Thirsty)) return false;
                    member = crew.OrderBy(m => m.Stats.Morale).First();
                    modifier = supply.Hungry && supply.Thirsty ? 600 : 0;
                    return true;
                case VoyageEvent.Agitation:
                    member = crew.Where(m => m.Stats.Loyalty < 40 || m.Stats.Morale < 35)
                        .OrderBy(m => m.Stats.Loyalty).ThenBy(m => m.Stats.Morale).FirstOrDefault();
                    if (member == null) return false;
                    // 预警算法本身也包含贪婪和忠诚。只用事件表修正，不能把预警概率再叠加。
                    modifier = Bonus(member, "mutiny");
                    return true;
                case VoyageEvent.TavernQuarrel:
                    if (frame.Berth?.HasMarket != true || (weather.Hour >= 5 && weather.Hour < 18) ||
                        !crew.Any(m => m.Culture != crew[0].Culture)) return false;
                    member = crew.OrderByDescending(m => m.Stats.EventModifier("drink")).First();
                    modifier = Bonus(member, "drink");
                    return true;
                case VoyageEvent.WreckClue:
                    if (!frame.Underway || frame.Lookout == null || weather.Daylight < .15 ||
                        weather.Visibility < 1000 || frame.Range < 35 || frame.Range > 350) return false;
                    member = frame.Lookout;
                    modifier = Skill(member, 300);
                    return true;
                case VoyageEvent.ParrotGrove:
                    if (!supply.AtSpring || weather.Daylight < .15 || weather.Rain > 0 ||
                        !supply.CanExecute(SupplyAction.Fruit)) return false;
                    modifier = supply.Tool ? 250 : 0;
                    return true;
                default: throw new ArgumentOutOfRangeException(nameof(kind));
            }
        }

        private static int Bonus(CrewMember member, string kind)
            => (int)Math.Round(member.Stats.EventModifier(kind) * 10000d);
        private static int Skill(CrewMember member, int factor)
            => (int)Math.Round(Math.Min(4, member.Stats.EffectiveSkill(SkillType.Navigation)) * factor);

        // 同一世界种子、类型和时间窗只有一次抽取，其他类型是否检查不会推进本次的随机序列。
        internal static int Roll(int seed, VoyageEvent kind, long tick)
        {
            long slot = tick / Window;
            unchecked
            {
                uint n = (uint)seed ^ ((uint)kind * 0x9e3779b9u) ^ (uint)slot * 0x85ebca6bu ^ (uint)(slot >> 32);
                n = (n ^ n >> 16) * 0x7feb352du;
                n = (n ^ n >> 15) * 0x846ca68bu;
                return (int)((n ^ n >> 16) % 10000u);
            }
        }
    }
}
