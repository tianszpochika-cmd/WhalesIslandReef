using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Whalebone.Systems.Crew;
using Whalebone.Systems.Navigation;

namespace Whalebone.Systems.Save
{
    /// <summary>只保存本船工时和已确认岗位。技能、疲劳和船舶舵权仍由各自所有者单独存储。</summary>
    internal static class WatchStore
    {
        internal const string Key = "watch";
        internal const string Marker = "watch1_";

        internal static WatchSnapshot Extend(WatchSnapshot original, VoyageSnapshot frame, ShipState ship)
        {
            if (frame == null || original.Tick != frame.Tick || original.ShipId != ship.Id)
                throw new InvalidOperationException("值更游标或船只不一致");
            var remaining = new HashSet<string>(ship.CrewIds, StringComparer.Ordinal);
            var rows = new List<WatchRecord>(original.Records);
            foreach (var row in rows)
                if (!remaining.Remove(row.Id)) throw new InvalidOperationException("不能丢失值更成员");
            if (remaining.Count == 0) return original;
            // 招募交易尚未发布新的活对象。候选按当前时刻入册，不追溯前面的工时。
            foreach (string id in remaining)
                rows.Add(new WatchRecord(id, 0, 0, frame.Tick, false));
            rows.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
            return new WatchSnapshot(WatchSnapshot.CurrentVersion, ship.Id, frame.Tick, original.Duty, rows);
        }

        internal static Dictionary<string, object> Encode(WatchSnapshot snapshot, VoyageSnapshot voyage, List<CrewMember> crew)
        {
            if (snapshot == null) return null;
            if (voyage == null || voyage.Tick != snapshot.Tick) throw new InvalidDataException("值更缺少航行依据");
            var duty = snapshot.Duty;
            var list = new List<object>();
            var facts = new List<object>();
            foreach (var row in snapshot.Records)
            {
                var actor = crew.Find(c => c.Id == row.Id) ?? throw new InvalidDataException("值更船员缺失");
                list.Add(new object[] { row.Id, row.Present, row.Worked, row.Since, row.WasWorking });
                facts.Add(new object[] { row.Id, actor.Role, BitConverter.SingleToInt32Bits(actor.Stats.Fatigue) });
            }
            var data = new Dictionary<string, object>
            {
                ["version"] = snapshot.Version, ["ship"] = snapshot.ShipId, ["seed"] = voyage.Seed,
                ["tick"] = snapshot.Tick, ["captain"] = duty.CaptainAtHelm, ["helm"] = duty.HelmId ?? "",
                ["lookout"] = duty.LookoutId ?? "", ["members"] = list
            };
            if (snapshot.Camp != null) data.Add("camp", CampStore.Encode(snapshot.Camp));
            // 核对岗位与角色在同一事务提交。标记用于检测局部损坏，不作为玩家的操作权限。
            using var hash = SHA256.Create();
            var input = SaveJson.Stringify(new object[] { data, facts });
            data.Add("check", Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(input))));
            return data;
        }

        internal static WatchSnapshot Decode(object raw, ShipState ship, VoyageSnapshot voyage, List<CrewMember> crew)
        {
            if (!(raw is Dictionary<string, object> data) || voyage == null)
                throw new InvalidDataException("缺少值更或航行字段");
            if (data.ContainsKey("camp"))
                SaveJson.RequireFields(data, "version", "ship", "seed", "tick", "captain", "helm", "lookout", "members", "check", "camp");
            else SaveJson.RequireFields(data, "version", "ship", "seed", "tick", "captain", "helm", "lookout", "members", "check");
            if (SaveJson.GetInt(data, "version") != WatchSnapshot.CurrentVersion || SaveJson.GetInt(data, "seed") != voyage.Seed ||
                SaveJson.RequiredString(data, "ship") != ship.Id || !(data["tick"] is long tick) || tick != voyage.Tick ||
                !(data["captain"] is bool captain) || !(data["members"] is List<object> entries) || entries.Count != crew.Count)
                throw new InvalidDataException("值更版本、归属、时间或人数不匹配");
            string helm = SaveJson.RequiredString(data, "helm");
            string lookout = SaveJson.RequiredString(data, "lookout");
            var duty = new WatchDuty(captain, helm == "" ? null : helm, lookout == "" ? null : lookout);
            var actual = (HelmSource)(long)voyage.Boat.ToFields()["helm"];
            if ((actual == HelmSource.Crew) != (duty.HelmId != null) ||
                (actual == HelmSource.Player) != captain || (actual != HelmSource.None) != (voyage.Mode == "helm") ||
                actual == HelmSource.Crew && crew.FindAll(c => c.Role == "helmsman").Count != 1)
                throw new InvalidDataException("值更与实际舵权不符");
            var rows = new List<WatchRecord>(entries.Count);
            foreach (var value in entries)
            {
                if (!(value is List<object> cells) || cells.Count != 5 || !(cells[0] is string id) ||
                    !(cells[3] is long since) || !(cells[4] is bool working) ||
                    rows.Count > 0 && string.CompareOrdinal(rows[rows.Count - 1].Id, id) >= 0)
                    throw new InvalidDataException("未知或重复的工时记录");
                rows.Add(new WatchRecord(id, SaveJson.ReadInt(cells[1]), SaveJson.ReadInt(cells[2]), since, working));
            }
            var camp = data.TryGetValue("camp", out object record) ? CampStore.Decode(record, voyage, ship, duty) : null;
            var restore = new WatchSnapshot(WatchSnapshot.CurrentVersion, ship.Id, tick, duty, rows, camp);
            if (SaveJson.RequiredString(data, "check") != (string)Encode(restore, voyage, crew)["check"])
                throw new InvalidDataException("船员状态或未结工时不一致");
            // 预览只能验证，不得把尚未发布的成员提前绑定到临时计时器。
            var candidates = crew.ConvertAll(member => new CrewMember(member.Capture()));
            CrewWatch.Restore(restore, ship.Id, voyage.Tick, ship.CrewCapacity, ship.CrewIds, candidates, duty);
            return restore;
        }
    }

    public static partial class SaveSystem
    {
        private static Dictionary<string, object> PrepareWatch(Snapshot state, Snapshot old)
        {
            var ship = state.Ship;
            var host = ship.WatchHost;
            var stored = ship.WatchState;
            // 未启用的旧档不补开值更，不改变现有种子和初始菜单夹具。
            if (old.Ship.WatchState == null && stored == null && (host == null || state.Voyage == null))
                return null;
            if (stored == null != (old.Ship.WatchState == null) || state.Voyage == null ||
                old.Voyage != null && old.Voyage.Seed != state.Voyage.Seed)
                throw new InvalidOperationException("值更记录已变化或缺失");
            if (stored == null && !(old.Ship.Provisions == null && ship.SupplyBound) &&
                !state.PassageBackup)
            {
                // 首次纳入值更时保留一份原始 v3。补给和航次在同事务已备份时不再重复。
                string source = Path.GetFullPath(ResolveDbPath());
                string backup = CreateRecoveryCopy(source, Path.Combine(Path.GetDirectoryName(source), "Backups"));
                if (!DescribeForWatch(old, backup)) throw new IOException("值更首次写入前备份无法核验");
            }
            var next = host == null ? stored : host.Freeze(ship, state.Voyage);
            state.WatchPlan = WatchStore.Extend(next, state.Voyage, ship);
            if (state.RelieveLookout)
            {
                var current = state.WatchPlan;
                var duty = new WatchDuty(current.Duty.CaptainAtHelm, current.Duty.HelmId);
                state.WatchPlan = new WatchSnapshot(current.Version, current.ShipId, current.Tick, duty, current.Records);
            }
            var camp = CheckCamp(state, old, state.WatchPlan);
            if (camp != null) state.WatchPlan = state.WatchPlan.WithCamp(camp);
            return WatchStore.Encode(state.WatchPlan, state.Voyage, state.Crew);
        }

        private static bool DescribeForWatch(Snapshot old, string path)
        {
            var copy = Inspect(path);
            return copy.Status == SaveStatus.Ready && copy.Revision == old.Revision && PathStatus() == SaveStatus.Ready;
        }

        private static bool WatchMatches(Snapshot loaded, Dictionary<string, object> fields)
        {
            if (fields == null) return loaded.Ship.WatchState == null;
            var read = WatchStore.Encode(loaded.Ship.WatchState, loaded.Voyage, loaded.Crew);
            return read != null && (string)read["check"] == (string)fields["check"];
        }
    }
}
