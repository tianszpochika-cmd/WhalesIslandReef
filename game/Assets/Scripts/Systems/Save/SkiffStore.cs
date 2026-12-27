using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Whalebone.Systems.Navigation;

namespace Whalebone.Systems.Save
{
    /// <summary>持久化只核验航海系统的状态。用独立的母船副本校验归属和几何，不占用现场的唯一艇位。</summary>
    internal static class SkiffStore
    {
        internal const string Active = "skiff1_";
        internal const string Stowed = "stowed1_";

        internal static bool Same(SkiffSnapshot a, SkiffSnapshot b)
        {
            if (a == null || b == null) return a == b;
            var values = a.ToFields();
            var other = b.ToFields();
            if (values.Count != other.Count) return false;
            foreach (var item in values)
                if (!other.TryGetValue(item.Key, out var actual) || !Equals(item.Value, actual)) return false;
            return true;
        }

        // 检测局部字段损坏。不能用校验码授予地点、交易或收艇权限。
        internal static string Stamp(Dictionary<string, object> fields)
        {
            using var hash = SHA256.Create();
            var input = SaveJson.Stringify(Normalize(fields));
            return Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(input)));

            // 避免字典枚举顺序、浮点文本格式和负零在不同播放器上影响校验。
            object Normalize(object value)
            {
                if (value is double number) return number == 0 ? 0L : BitConverter.DoubleToInt64Bits(number);
                if (!(value is Dictionary<string, object> map)) return value;
                var keys = new List<string>(map.Keys);
                keys.Sort(StringComparer.Ordinal);
                var pairs = new List<object>(keys.Count * 2);
                foreach (string key in keys)
                {
                    pairs.Add(key);
                    pairs.Add(Normalize(map[key]));
                }
                return pairs;
            }
        }

        internal static void Validate(VoyageSnapshot frame, PlayerState captain, ShipState ship, string revision, int version)
        {
            bool active = revision.IndexOf(Active, StringComparison.Ordinal) >= 0;
            bool stowed = revision.IndexOf(Stowed, StringComparison.Ordinal) >= 0;
            var boat = frame?.Skiff;
            if (active != (boat != null) || active && stowed || (active || stowed) && version != 3)
                throw new InvalidDataException("小艇记录与存档版本标记不符");
            if (boat == null) return;
            if (ship.ShipTypeId != "small_fishing" || frame.ConflictingIslandId != null)
                throw new InvalidDataException("小艇的母船或所在航区无效");
            var mother = FishingBoat.Restore(frame.Boat);
            var clock = new WeatherClock(frame.Seed, frame.Tick, ship.Climate);
            // 动态净空只能在场景恢复时再次核验。这里只核验物理、岛岸、系缆点和同一步状态。
            SkiffSession.Restore(boat, captain.Id, ship.Id, mother, clock, new SeaSampler(), _ => true);
        }

        internal static bool Away(ShipState ship) =>
            ship?.Tender?.Away == true || GameState.Voyage?.Skiff != null;
    }

    public static partial class SaveSystem
    {
        /// <summary>每个活动世界绑定一次，与母船共用时钟。恢复失败保留原档，不在甲板重建角色。</summary>
        public static SkiffSession OpenSkiff(FishingBoat mother, WeatherClock clock, SeaSampler sea,
            Func<SkiffGate, bool> canCross, Func<double, double, double?> depthAt = null)
        {
            var ship = GameState.CurrentShip;
            var player = GameState.CurrentPlayer;
            var frame = GameState.Voyage;
            if (ship == null || player == null || player.ShipId != ship.Id || ship.Tender != null ||
                ship.ShipTypeId != "small_fishing" || mother == null || clock == null || clock.Model != ship.Climate ||
                ship.WatchHost != null && !ship.WatchHost.MatchesCamp(mother, clock) ||
                clock.Tick != mother.LastTick && !(clock.Tick == 0 && mother.LastTick == -1) ||
                frame != null && (frame.Seed != clock.Seed || frame.Tick != clock.Tick ||
                    !MarketStore.SameVessel(frame.Boat, mother.ExportSnapshot())))
                throw new InvalidOperationException("小艇已绑定或母船与时钟不符");
            var session = frame?.Skiff == null
                ? new SkiffSession(player.Id, ship.Id, mother, clock, sea, canCross, depthAt)
                : SkiffSession.Restore(frame.Skiff, player.Id, ship.Id, mother, clock, sea, canCross, depthAt);
            if (ship != GameState.CurrentShip || player != GameState.CurrentPlayer || ship.Tender != null ||
                frame != GameState.Voyage)
                throw new InvalidOperationException("小艇恢复中世界已切换");
            ship.Tender = new SkiffBinding(session, mother, clock);
            return session;
        }

        // 尚未落库的离艇也要阻止伪装甲板、跨岸交易。绑定跟随当前 ShipState，切档后即失效。
        internal sealed class SkiffBinding
        {
            internal readonly SkiffSession Session;
            private readonly FishingBoat mother;
            private readonly WeatherClock clock;
            private long stowedAt = -1;

            internal bool Away => Session.HoldsMother || Session.Tick != stowedAt;
            internal bool Matches(FishingBoat vessel, WeatherClock time) => mother == vessel && clock == time;
            internal void Published()
            {
                if (!Session.HoldsMother) stowedAt = Session.Tick;
            }

            internal SkiffBinding(SkiffSession session, FishingBoat boat, WeatherClock time)
            {
                Session = session;
                mother = boat;
                clock = time;
            }

            internal void Check(VoyageSnapshot frame, SkiffSnapshot prior)
            {
                var next = frame?.Skiff;
                if (!Away && prior == null && next == null) return;
                if (frame == null || Session.Tick != frame.Tick || clock.Tick != frame.Tick ||
                    clock.Seed != frame.Seed || !MarketStore.SameVessel(frame.Boat, mother.ExportSnapshot()) ||
                    Session.HoldsMother != (next != null))
                    throw new InvalidOperationException("小艇、母船和现场时钟不一致");
                if (next != null)
                {
                    if (!SkiffStore.Same(Session.Capture(next.ShoreFoot), next))
                        throw new InvalidOperationException("小艇记录不是当前会话");
                    return;
                }
                // 只有同一已激活会话通过 Recover 后才会 Stowed 且保留本步 Tick。
                if (frame.Mode != "deck" || !mother.IsAnchored || mother.IsGrounded ||
                    mother.Helm != HelmSource.None || !AtDeck(frame, prior))
                    throw new InvalidOperationException("收艇后需在原舷侧同一步提交");
            }

            private bool AtDeck(VoyageSnapshot frame, SkiffSnapshot prior)
            {
                // 可能从放艇到回船之间没有存过档。用完成收艇时的实际相对舷侧核对交接点。
                double angle = mother.Heading * Math.PI / 180;
                double across = (Session.Z - mother.Z) * Math.Sin(angle) - (Session.X - mother.X) * Math.Cos(angle);
                int side = Math.Sign(across);
                return side != 0 && (prior == null || side == (int)prior.Side) && Math.Abs(frame.X) <= .0001 &&
                    Math.Abs(frame.Y - .51) <= .0001 && Math.Abs(frame.Z - side * .60) <= .0001;
            }
        }

        private static string PrepareSkiff(SqliteDb db, Snapshot old, Snapshot state)
        {
            var prior = old.Voyage?.Skiff;
            var frame = state.Voyage;
            var next = frame?.Skiff;
            bool recorded = prior != null || old.Revision.IndexOf(SkiffStore.Stowed, StringComparison.Ordinal) >= 0;
            var binding = state.Ship.Tender;
            if (binding != null) binding.Check(frame, prior);
            else if (next != null || prior != null)
                throw new InvalidOperationException("未绑定当前世界的小艇");
            if (prior == null && next == null) return recorded ? SkiffStore.Stowed : "";
            if (state.Payroll != null || state.Approved != null || state.LoadPlan != null ||
                state.ApprovedRoster != null || old.Voyage != null &&
                    (frame.Tick < old.Voyage.Tick || frame.Seed != old.Voyage.Seed))
                throw new InvalidOperationException("离艇期间不得改变母船资产或回退时间");
            if (prior != null && (frame.Boat.X != prior.Mother.X || frame.Boat.Z != prior.Mother.Z ||
                frame.Boat.Heading != prior.Mother.Heading || next != null && (prior.Side != next.Side ||
                    prior.SiteId != next.SiteId || prior.East != next.East || prior.TowardBow != next.TowardBow)))
                throw new InvalidOperationException("未收艇前不能移动母船、改变舷侧或码头");
            if (!recorded) ProtectPassage(db, old, state);
            return next == null ? SkiffStore.Stowed : SkiffStore.Active;
        }
    }
}

