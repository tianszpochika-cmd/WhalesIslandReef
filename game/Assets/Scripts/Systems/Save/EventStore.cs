using System;
using System.Collections.Generic;
using System.IO;
using Whalebone.Systems.Events;
using Whalebone.Systems.Navigation;

namespace Whalebone.Systems.Save
{
    /// <summary>事件回执和生存动作在同一快照中互相核对。没有事件的既有档案保持原样。</summary>
    internal static class EventStore
    {
        internal const string Key = "events";
        internal const string Marker = "event1_";

        internal static Dictionary<string, object> Encode(EventSnapshot state)
        {
            var log = new List<object>(state.Entries.Count);
            foreach (var r in state.Entries)
                log.Add(new object[] { (int)r.Kind, r.Tick, r.Modifier, r.Roll, r.CrewId ?? "", r.IslandId, r.Amount });
            return new Dictionary<string, object>
            {
                ["version"] = state.Version, ["world"] = state.World, ["ship"] = state.Ship,
                ["seed"] = state.Seed, ["climate"] = (int)state.Model, ["log"] = log, ["check"] = state.Check
            };
        }

        // 单笔事件应只改变核准成员的候选数值，拦截触发器或旧写者对其他字段的静默替换。
        internal static bool SameActors(List<Crew.CrewMember> expected, List<Crew.CrewMember> actual)
        {
            if (expected.Count != actual.Count) return false;
            foreach (var actor in expected)
            {
                var saved = actual.Find(m => m.Id == actor.Id);
                if (saved == null || SaveJson.Stringify(CrewAgentCodec.ToRow(actor.Capture())) !=
                    SaveJson.Stringify(CrewAgentCodec.ToRow(saved.Capture()))) return false;
            }
            return true;
        }

        internal static void Read(object raw, string world, ShipState ship, VoyageSnapshot voyage,
            string revision, int version)
        {
            bool marked = revision.IndexOf(Marker, StringComparison.Ordinal) >= 0;
            if (raw == null && !marked) return;
            if (!marked || version != 3 || voyage == null || !(raw is Dictionary<string, object> fields))
                throw new InvalidDataException("缺少事件回执或版本标记");
            SaveJson.RequireFields(fields, "version", "world", "ship", "seed", "climate", "log", "check");
            if (!(fields["log"] is List<object> log) || log.Count == 0)
                throw new InvalidDataException("事件列表为空");
            var rows = new List<EventRecord>(log.Count);
            long prior = -1;
            foreach (var entry in log)
            {
                if (!(entry is List<object> cells) || cells.Count != 7 || !(cells[1] is long tick) ||
                    !(cells[4] is string actor) || !(cells[5] is string island) || tick < 0 ||
                    tick % EventRules.Window != EventRules.Window / 2 || tick <= prior)
                    throw new InvalidDataException("事件时刻或字段无效");
                prior = tick;
                var kind = (VoyageEvent)SaveJson.ReadInt(cells[0]);
                var row = new EventRecord(kind, tick, SaveJson.ReadInt(cells[2]), SaveJson.ReadInt(cells[3]),
                    actor.Length == 0 ? null : actor, island, SaveJson.ReadInt(cells[6]));
                if (!row.Hit) throw new InvalidDataException("未触发的事件不能发放后果");
                var action = EventRules.StoreAction(kind);
                if (action.HasValue && (ship.Provisions == null || !ship.Provisions.Find(row.EffectId, out var fact) ||
                    fact.Tick != row.Tick || fact.Amount != row.Amount || fact.Action != action.Value))
                    throw new InvalidDataException("事件与对应补给动作不符");
                rows.Add(row);
            }
            var state = new EventSnapshot(SaveJson.GetInt(fields, "version"), SaveJson.RequiredString(fields, "world"),
                SaveJson.RequiredString(fields, "ship"), SaveJson.GetInt(fields, "seed"),
                (WeatherModel)SaveJson.GetInt(fields, "climate"), rows, SaveJson.RequiredString(fields, "check"));
            ship.EventHistory = EventJournal.Restore(state, world, ship.Id,
                new WeatherClock(voyage.Seed, voyage.Tick, ship.Climate)).Capture();
        }
    }

    public static partial class SaveSystem
    {
        private static EventSnapshot PrepareEvents(Snapshot state, Snapshot old)
        {
            var prior = old.Ship.EventHistory;
            if (state.Ship.EventHistory?.Check != prior?.Check)
                throw new InvalidOperationException("现有事件日志与存档不符");
            var next = state.NextEvents;
            if (next == null) return prior;
            if (state.Payroll != null || state.Approved != null || state.LoadPlan != null ||
                state.Voyage == null || next.Entries.Count != (prior?.Entries.Count ?? 0) + 1 ||
                next.Entries[next.Entries.Count - 1].Tick != state.Voyage.Tick)
                throw new InvalidOperationException("事件事务不能夹带收支或错过现场时间");
            // 首次写入保留原版。补给或值更在同一次提交内已留备份时，无须重复。
            if (prior == null && old.Ship.WatchState != null && !state.PassageBackup)
            {
                string source = Path.GetFullPath(ResolveDbPath());
                var backup = CreateRecoveryCopy(source, Path.Combine(Path.GetDirectoryName(source), "Backups"));
                var preview = Inspect(backup);
                if (preview.Status != SaveStatus.Ready || preview.Revision != old.Revision || PathStatus() != SaveStatus.Ready)
                    throw new IOException("首次写入事件前的备份无法核验");
            }
            return next;
        }
    }
}
