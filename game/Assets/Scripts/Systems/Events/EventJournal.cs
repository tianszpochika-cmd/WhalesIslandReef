using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Whalebone.Systems.Crew;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Survival;

namespace Whalebone.Systems.Events
{
    /// <summary>每次满足前提的裁决都留下可审计记录，包括未命中。概率和掷骰均以万分之一为单位。</summary>
    public readonly struct EventRecord
    {
        /// <summary>已登记的模板编号。</summary>
        public VoyageEvent Kind { get; }
        /// <summary>事件分类。</summary>
        public EventGroup Group => EventRules.Group(Kind);
        /// <summary>提交前的权威物理步。</summary>
        public long Tick { get; }
        /// <summary>模板的基础万分比。</summary>
        public int BaseChance => EventRules.BaseChance(Kind);
        /// <summary>本次角色和环境对万分比的有符号修改。</summary>
        public int Modifier { get; }
        /// <summary>最终万分比，裁剪到 0 至 10000。</summary>
        public int Chance => Math.Min(10000, Math.Max(0, BaseChance + Modifier));
        /// <summary>本次时窗内的固定抽取，范围 0 至 9999。</summary>
        public int Roll { get; }
        /// <summary>严格低于门槛时触发。</summary>
        public bool Hit => Roll < Chance;
        /// <summary>当事成员标识。纯物资事件为空。</summary>
        public string CrewId { get; }
        /// <summary>真实最近泊位的岛名标识，只用于记录方位。</summary>
        public string IslandId { get; }
        /// <summary>补给系统确认的采得数量或灭火动作数，其他情况为零。</summary>
        public int Amount { get; }
        /// <summary>最早解除本次冷却的物理步。</summary>
        public long ReadyAt => Hit ? Tick + EventRules.Cooldown(Kind) : Tick;
        /// <summary>当前世界内的稳定效果编号，未命中时为空。</summary>
        public string EffectId => Hit ? Token(Kind, Tick) : null;

        internal static string Token(VoyageEvent kind, long tick) =>
            "evt1_" + ((int)kind).ToString(CultureInfo.InvariantCulture) + "_" +
            (tick / EventRules.Window).ToString(CultureInfo.InvariantCulture);

        internal EventRecord(VoyageEvent kind, long tick, int modifier, int roll, string crew, string island, int amount)
        {
            Kind = kind;
            Tick = tick;
            Modifier = modifier;
            Roll = roll;
            CrewId = crew;
            IslandId = island;
            Amount = amount;
        }
    }

    /// <summary>冻结的重开输入。无模型文本、游戏对象、船员实体或余额。版本决定全部判定常数。</summary>
    internal sealed class EventSnapshot
    {
        internal const int CurrentVersion = 1;
        internal readonly int Version, Seed;
        internal readonly string World, Ship, Check;
        internal readonly WeatherModel Model;
        internal readonly IReadOnlyList<EventRecord> Entries;

        internal EventSnapshot(int version, string world, string ship, int seed, WeatherModel model,
            IEnumerable<EventRecord> entries, string check)
        {
            Version = version;
            Seed = seed;
            World = world;
            Ship = ship;
            Model = model;
            Entries = new List<EventRecord>(entries).AsReadOnly();
            Check = check;
        }

        internal string Stamp()
        {
            // 校验丢行、错序、错世界。不能代替现场资格和保存前的版本核验。
            using var buffer = new MemoryStream();
            using var output = new BinaryWriter(buffer, Encoding.UTF8, true);
            output.Write(Version); output.Write(World); output.Write(Ship);
            output.Write(Seed); output.Write((int)Model); output.Write(Entries.Count);
            foreach (var item in Entries)
            {
                output.Write((int)item.Kind); output.Write(item.Tick);
                output.Write(item.Modifier); output.Write(item.Roll);
                output.Write(item.CrewId ?? ""); output.Write(item.IslandId ?? ""); output.Write(item.Amount);
            }
            output.Flush();
            using var hash = SHA256.Create();
            return Convert.ToBase64String(hash.ComputeHash(buffer.ToArray()));
        }
    }

    /// <summary>只由同世界的事务宿主实现。提供脱离现场的补给草稿，原子保存后果和记录。</summary>
    internal interface IEventTransaction
    {
        SupplyState SupplyDraft(long tick);
        bool TryCommit(EventPlan candidate);
    }

    /// <summary>临时试算结果。与航次无共同货币来源，禁止在已提交日志外再次调用补给动作。</summary>
    internal sealed class EventPlan
    {
        internal readonly EventSnapshot Next;
        internal readonly EventRecord Record;
        internal readonly CrewSnapshot MemberAfter;
        internal readonly SupplyState SupplyAfter;

        internal EventPlan(EventSnapshot next, EventRecord record, CrewSnapshot member, SupplyState stores)
        {
            Next = next;
            Record = record;
            MemberAfter = member;
            SupplyAfter = stores;
        }
    }

    /// <summary>单世界事件日记。每个类型每个小时只裁决一次，不重放已经交付的副作用。</summary>
    internal sealed class EventJournal
    {
        private EventSnapshot state;
        private readonly Dictionary<VoyageEvent, EventRecord> last = new Dictionary<VoyageEvent, EventRecord>();
        private bool resolving;
        private readonly int thread = Environment.CurrentManagedThreadId;

        internal EventJournal(string world, string ship, WeatherClock clock)
        {
            if (string.IsNullOrWhiteSpace(world) || string.IsNullOrWhiteSpace(ship) || clock == null)
                throw new ArgumentException("事件缺少世界标识或时钟");
            state = Seal(world, ship, clock.Seed, clock.Model, Array.Empty<EventRecord>());
        }

        internal EventSnapshot Capture() => state;

        internal static EventJournal Restore(EventSnapshot snapshot, string world, string ship, WeatherClock clock)
        {
            var result = new EventJournal(world, ship, clock);
            if (snapshot == null || snapshot.Version != EventSnapshot.CurrentVersion ||
                snapshot.World != world || snapshot.Ship != ship || snapshot.Seed != clock.Seed ||
                snapshot.Model != clock.Model || snapshot.Check != snapshot.Stamp())
                throw new InvalidDataException("事件快照的版本、归属或内容不匹配");
            long cursor = -1;
            foreach (var entry in snapshot.Entries)
            {
                var kind = entry.Kind;
                if (kind < VoyageEvent.Squall || kind > VoyageEvent.ParrotGrove || entry.Tick < 0 ||
                    entry.Tick > clock.Tick || entry.Tick < cursor || entry.Tick > long.MaxValue - EventRules.Cooldown(kind) ||
                    entry.Modifier < -10000 || entry.Modifier > 10000 ||
                    entry.Roll != EventRules.Roll(clock.Seed, kind, entry.Tick) ||
                    result.Blocked(kind, entry.Tick) != null || IslandChart.Find(entry.IslandId) == null)
                    throw new InvalidDataException("事件裁决不符合时序或抽取规则");
                bool grant = EventRules.StoreAction(kind).HasValue;
                if (grant != (entry.CrewId == null) || !grant && string.IsNullOrWhiteSpace(entry.CrewId) ||
                    grant && entry.IslandId != IslandChart.Islet.Id ||
                    entry.Amount < 0 || entry.Amount > (kind == VoyageEvent.ParrotGrove ? 3 : 1) ||
                    (entry.Amount > 0) != (grant && entry.Hit))
                    throw new InvalidDataException("事件后果与实际裁决不匹配");
                result.last[kind] = entry;
                cursor = entry.Tick;
            }
            result.state = snapshot;
            return result;
        }

        private static EventSnapshot Seal(string world, string ship, int seed, WeatherModel model,
            IEnumerable<EventRecord> rows)
        {
            var raw = new EventSnapshot(EventSnapshot.CurrentVersion, world, ship, seed, model, rows, null);
            return new EventSnapshot(raw.Version, world, ship, seed, model, raw.Entries, raw.Stamp());
        }

        private EventStatus? Blocked(VoyageEvent kind, long tick)
        {
            if (!last.TryGetValue(kind, out var prior)) return null;
            if (tick / EventRules.Window == prior.Tick / EventRules.Window) return EventStatus.Replay;
            if (tick < prior.ReadyAt) return EventStatus.CoolingDown;
            return null;
        }

        /// <summary>事务返回 false 时不记录命中、未命中或冷却，下次仍以相同种子和窗口裁决。</summary>
        internal EventStatus Resolve(VoyageEvent kind, EventFrame frame, IEventTransaction transaction)
        {
            if (frame == null || transaction == null) throw new ArgumentNullException();
            int cooldown = EventRules.Cooldown(kind);
            var weather = frame.Weather;
            long tick = weather.Tick;
            if (thread != Environment.CurrentManagedThreadId || resolving || frame.World != state.World ||
                frame.Ship != state.Ship || weather.Seed != state.Seed || weather.Model != state.Model ||
                tick > long.MaxValue - cooldown || state.Entries.Count > 0 && tick < state.Entries[state.Entries.Count - 1].Tick)
                return EventStatus.Stale;
            var blocked = Blocked(kind, tick);
            if (blocked.HasValue) return blocked.Value;
            if (!frame.Current()) return EventStatus.Stale;
            if (!EventRules.Eligible(kind, frame, out var member, out int modifier)) return EventStatus.Ineligible;
            resolving = true;
            bool held = false;
            try
            {
                // 角色和经济事务共用同一角色锁。这里只涉及一名当事人，不在回调中进入发薪流程。
                if (member != null) System.Threading.Monitor.Enter(member.PaymentGate, ref held);
                if (!frame.Current()) return EventStatus.Stale;
                int roll = EventRules.Roll(weather.Seed, kind, tick);
                int chance = Math.Min(10000, Math.Max(0, EventRules.BaseChance(kind) + modifier));
                int amount = 0;
                CrewSnapshot crewAfter = null;
                SupplyState stores = null;
                if (roll < chance)
                {
                    if (EventRules.StoreAction(kind) is SupplyAction action)
                    {
                        stores = transaction.SupplyDraft(tick);
                        if (stores == null || stores.Tick != tick || stores.People != frame.Stores.People ||
                            stores.Fruit != frame.Stores.Fruit || stores.FoodDebt != frame.Stores.FoodDebt ||
                            stores.Patch.Fruit != frame.Stores.FruitLeft || stores.Tool != frame.Stores.Tool ||
                            stores.FireUntil != frame.Stores.FireUntil || stores.Patch.NextGather > tick && action == SupplyAction.Fruit)
                            return EventStatus.Stale;
                        string id = EventRecord.Token(kind, tick);
                        if (stores.Find(id, out _)) return EventStatus.Stale;
                        amount = stores.Apply(weather.Seed, weather.Model, id, action);
                    }
                    else
                    {
                        var draft = new CrewMember(member.Capture());
                        draft.Stats.ApplyIncident(Incident(kind));
                        crewAfter = draft.Capture();
                    }
                }
                var record = new EventRecord(kind, tick, modifier, roll, member?.Id, frame.Nearest.Id, amount);
                var next = Seal(state.World, state.Ship, state.Seed, state.Model, state.Entries.Append(record));
                if (!transaction.TryCommit(new EventPlan(next, record, crewAfter, stores))) return EventStatus.Rejected;
                if (crewAfter != null) member.Stats.ApplyIncident(Incident(kind));
                state = next;
                last[kind] = record;
                return record.Hit ? EventStatus.Hit : EventStatus.Miss;
            }
            finally
            {
                if (held) System.Threading.Monitor.Exit(member.PaymentGate);
                resolving = false;
            }
        }

        private static CrewIncident Incident(VoyageEvent kind) => kind switch
        {
            VoyageEvent.Squall => CrewIncident.SailStrain,
            VoyageEvent.FogWatch => CrewIncident.FogFatigue,
            VoyageEvent.RationFight => CrewIncident.Fight,
            VoyageEvent.Agitation => CrewIncident.Agitation,
            VoyageEvent.TavernQuarrel => CrewIncident.Quarrel,
            VoyageEvent.WreckClue => CrewIncident.Discovery,
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
    }
}
