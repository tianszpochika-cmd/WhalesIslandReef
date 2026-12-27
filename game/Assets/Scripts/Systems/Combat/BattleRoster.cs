using System;
using System.Collections.Generic;
using Whalebone.Systems.Crew;
using Whalebone.Systems.Navigation;

namespace Whalebone.Systems.Combat
{
    internal sealed partial class BattleState
    {
        // 战斗只记已核准的库存总量以校验下次输入。散存是总量减去各炮位已占用的件数。
        private sealed class Line
        {
            internal string Ship, Type;
            internal int Solid, Chain, Grape, Hull, Selected;
            internal long SailUntil, East, North, Heading;
            internal BatteryState Guns;
            internal string[] Roster, Party = Array.Empty<string>();
            internal Dictionary<string, long> Rest = new Dictionary<string, long>(StringComparer.Ordinal);

            internal void Place(VesselSnapshot body)
            {
                East = Millis(body.X);
                North = Millis(body.Z);
                Heading = Millis(body.Heading);
            }

            internal Line Copy() => (Line)MemberwiseClone();

            internal static Line Create(BattleSide side, long tick)
            {
                var contact = side.Contact;
                var names = new string[side.Crew.Count];
                for (int i = 0; i < names.Length; i++) names[i] = side.Crew[i].Id;
                Array.Sort(names, StringComparer.Ordinal);
                var line = new Line
                {
                    Ship = contact.Ship, Type = contact.Type, Solid = side.Solid, Chain = side.Chain,
                    Grape = side.Grape, Hull = side.Hull, Roster = names,
                    Guns = BatteryState.Start(tick, HullDesign.Find(contact.Type).CannonLimit, contact.Installed)
                };
                line.Place(contact.Body);
                return line;
            }

            private static long Millis(double n) => (long)Math.Round(n * 1000, MidpointRounding.AwayFromZero);

            internal bool Matches(BattleSide side, bool reading)
            {
                var contact = side.Contact;
                if (Ship != contact.Ship || Type != contact.Type || Guns.Cannons != contact.Installed ||
                    reading && (East != Millis(contact.Body.X) || North != Millis(contact.Body.Z) ||
                        Heading != Millis(contact.Body.Heading)) ||
                    Guns.LoadedCount != contact.Loaded || Solid != side.Solid || Chain != side.Chain ||
                    Grape != side.Grape || Roster.Length != side.Crew.Count || (reading && Hull != side.Hull)) return false;
                foreach (var actor in side.Crew)
                    if (Array.BinarySearch(Roster, actor.Id, StringComparer.Ordinal) < 0) return false;
                return true;
            }

            internal int Loose(Ammunition round)
            {
                int count = round switch
                {
                    Ammunition.Solid => Solid, Ammunition.Chain => Chain, Ammunition.Grape => Grape, _ => 0
                };
                for (int i = 0; i < Guns.Cannons; i++)
                    if (Guns[i].Round == round) count--;
                return count;
            }

            internal bool Resting(string id, long tick) => Rest.TryGetValue(id, out var until) && tick < until;

            internal void Wound(string id, long tick)
            {
                Rest = new Dictionary<string, long>(Rest, StringComparer.Ordinal) { [id] = tick + 250 };
            }

            internal void Spend(BattleShot shot)
            {
                if (shot.Round == Ammunition.Solid) Solid -= shot.Spent;
                if (shot.Round == Ammunition.Chain) Chain -= shot.Spent;
                if (shot.Round == Ammunition.Grape) Grape -= shot.Spent;
            }

            internal void Clear(long tick)
            {
                Guns = BatteryState.Start(tick, HullDesign.Find(Type).CannonLimit, Guns.Cannons);
                Party = Array.Empty<string>();
                Selected = 0;
            }
        }

        private static bool Valid(BattleSide side, in WeatherFrame weather, string world, bool playerSide, bool watch)
        {
            if (side == null || side.Crew == null) return false;
            var c = side.Contact;
            if (c.Sunk)
            {
                if (c.Body == null || string.IsNullOrWhiteSpace(c.Ship) || c.World != world ||
                    c.Type != c.Body.ShipTypeId || c.Body.LastTick != weather.Tick ||
                    c.Seed != weather.Seed || c.Climate != weather.Model) return false;
            }
            else if (c.Check(world, weather) != Verdict.Accepted) return false;
            var design = HullDesign.Find(c.Type);
            if (design == null || side.Hull < 0 || side.Hull > design.MaxHull ||
                side.Crew.Count > design.CrewLimit || side.Solid < 0 || side.Solid > 4 ||
                side.Chain < 0 || side.Chain > 2 || side.Grape < 0 || side.Grape > 2 ||
                c.Loaded < 0 || c.Loaded > c.Installed ||
                (playerSide ? c.Installed != 0 && c.Installed != 2 : c.Installed != 1)) return false;

            var duties = side.Watch as CrewWatch;
            if (watch && (duties == null || !duties.CanReadPosts(c.Ship, weather.Tick))) return false;
            for (int i = 0; i < side.Crew.Count; i++)
            {
                var actor = side.Crew[i];
                if (actor == null || string.IsNullOrWhiteSpace(actor.Id) ||
                    watch && duties.AssessBoarder(c.Ship, weather.Tick, actor) == CrewDecision.Unauthorized)
                    return false;
                for (int j = 0; j < i; j++) if (side.Crew[j].Id == actor.Id) return false;
            }
            return true;
        }

        private static CrewMember Person(BattleSide side, string id)
        {
            foreach (var actor in side.Crew) if (actor.Id == id) return actor;
            return null;
        }

        private static bool Available(Line line, BattleSide side, CrewMember actor, long tick) =>
            actor != null && side.Contact.Work == HullWork.None && !line.Resting(actor.Id, tick) &&
            side.Watch is CrewWatch watch && watch.AssessBoarder(line.Ship, tick, actor) == CrewDecision.Allowed;

        // 舷侧调动只改变战局内的提名顺序，不能把同一名炮手分给两处。优先位之外按船上编号。
        private static GunPost[] Stations(Line line, BattleSide side, long tick, int first, bool blocked,
            out string[] names)
        {
            names = new string[line.Guns.Cannons];
            var posts = new GunPost[names.Length];
            if (blocked || side.Contact.Work != HullWork.None || !(side.Watch is CrewWatch watch)) return posts;
            int assigned = 0;
            foreach (var id in line.Roster)
            {
                if (assigned == posts.Length) break;
                var actor = Person(side, id);
                if (line.Resting(id, tick) || watch.AssessGunner(line.Ship, tick, actor, out int ordinal) != CrewDecision.Allowed)
                    continue;
                int index = assigned == 0 ? first : assigned <= first ? assigned - 1 : assigned;
                posts[index] = new GunPost(ordinal, actor.Stats.EffectiveSkill(SkillType.Gunnery), actor.Stats.Fatigue);
                names[index] = actor.Id;
                assigned++;
            }
            return posts;
        }

        // 接舷时解除炮位占用，取至多两名有资格的在册成员。按技能优先，同级保留稳定名册顺序。
        private static string[] Party(Line line, BattleSide side, long tick)
        {
            string one = null, two = null;
            float first = -1, second = -1;
            foreach (var id in line.Roster)
            {
                var actor = Person(side, id);
                if (!Available(line, side, actor, tick)) continue;
                float skill = actor.Stats.EffectiveSkill(SkillType.Combat);
                if (skill > first)
                {
                    two = one;
                    second = first;
                    one = id;
                    first = skill;
                }
                else if (skill > second)
                {
                    two = id;
                    second = skill;
                }
            }
            if (one == null) return Array.Empty<string>();
            if (two == null) return new[] { one };
            return string.CompareOrdinal(one, two) <= 0 ? new[] { one, two } : new[] { two, one };
        }
    }
}
