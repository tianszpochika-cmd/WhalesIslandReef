using System.Globalization;
using System.IO;
using System;
using System.Collections.Generic;
using Whalebone.Systems.Crew;

namespace Whalebone.Systems.Save
{
    /// <summary>
    /// 船员快照存档编解码（纯逻辑，无 Unity 依赖）。
    /// </summary>
    internal static class CrewAgentCodec
    {
        /// <summary>角色 id（DATA_MODELS §6 RoleId）。</summary>
        public const string RoleDeckhand = "deckhand";

        /// <summary>文化 id（DATA_MODELS §6 CultureId）。</summary>
        public const string CultureEng = "eng";

        /// <summary>老水手（初始船员）固定名与岗位。</summary>
        public const string OldSailorName = "老水手";

        /// <summary>只序列化同一时刻导出的船员快照。</summary>
        internal static Dictionary<string, object> ToRow(CrewSnapshot member)
        {
            var skills = new Dictionary<string, object>();
            foreach (var pair in member.Skills) skills.Add(pair.Key.ToString(), pair.Value);
            var stats = new Dictionary<string, object>
            {
                ["morale"] = member.Morale, ["loyalty"] = member.Loyalty, ["health"] = member.Health,
                ["fatigue"] = member.Fatigue, ["affinity"] = member.Affinity, ["skills"] = skills
            };
            return new Dictionary<string, object>
            {
                ["id"] = member.Id,
                ["name"] = member.Name,
                ["role"] = member.Role,
                ["culture"] = member.Culture,
                ["traits_json"] = SaveJson.Stringify(member.TraitIds),
                ["stats_json"] = SaveJson.Stringify(stats),
                ["persona_json"] = CrewDetails.Serialize(member),
                ["memory_json"] = EncodeMemory(member.Memory),
                ["relations_json"] = SaveJson.Stringify(member.Relations)
            };
        }

        /// <summary>存档域只解码字段，交给船员模型验证和恢复。</summary>
        internal static CrewMember FromRow(Dictionary<string, object> row, bool allowLegacyMemory = false)
        {
            var record = new CrewSnapshot
            {
                Id = SaveJson.RequiredString(row, "id"),
                Name = SaveJson.RequiredString(row, "name"),
                Role = SaveJson.RequiredString(row, "role"),
                Culture = SaveJson.RequiredString(row, "culture"),
                TraitIds = ReadTraitIds(row),
                Memory = ReadMemory(SaveJson.RequiredString(row, "memory_json"), allowLegacyMemory)
            };
            CrewDetails.Read(record, SaveJson.RequiredString(row, "persona_json"));
            ReadStats(record, SaveJson.ParseDict(SaveJson.RequiredString(row, "stats_json")));
            foreach (var pair in SaveJson.ParseDict(SaveJson.RequiredString(row, "relations_json")))
                record.Relations.Add(pair.Key, SaveJson.ReadInt(pair.Value));
            return new CrewMember(record);
        }

        /// <summary>玩家与船员使用同一特质种子表，不能把未知引用当作空列表。</summary>
        public static List<string> ReadTraitIds(Dictionary<string, object> row)
        {
            var ids = SaveJson.RequiredStrings(SaveJson.ParseArray(SaveJson.RequiredString(row, "traits_json")));
            var seen = new HashSet<string>();
            foreach (var id in ids)
                if (!seen.Add(id) || TraitSeed.Find(id) == null) throw new InvalidDataException("未知或重复特质");
            return ids;
        }

        internal static Dictionary<SkillType, int> ReadSkills(Dictionary<string, object> data)
        {
            var skills = new Dictionary<SkillType, int>();
            string[] names = Enum.GetNames(typeof(SkillType));
            SaveJson.RequireFields(data, names);
            foreach (var key in names)
                skills.Add((SkillType)Enum.Parse(typeof(SkillType), key), SaveJson.GetInt(data, key));
            return skills;
        }

        private static void ReadStats(CrewSnapshot stats, Dictionary<string, object> json)
        {
            SaveJson.RequireFields(json, "morale", "loyalty", "health", "fatigue", "affinity", "skills");
            stats.Morale = SaveJson.GetFloat(json, "morale", 0, 100);
            stats.Loyalty = SaveJson.GetFloat(json, "loyalty", 0, 100);
            stats.Health = SaveJson.GetFloat(json, "health", 0, 100);
            stats.Fatigue = SaveJson.GetFloat(json, "fatigue", 0, 100);
            stats.Affinity = SaveJson.GetFloat(json, "affinity", -100, 100);
            stats.Skills = ReadSkills(json["skills"] as Dictionary<string, object>
                ?? throw new InvalidDataException("需要技能表"));
        }

        internal static string EncodeMemory(MemorySnapshot m)
        {
            var events = new List<object>();
            foreach (var e in m.Events)
                events.Add(new Dictionary<string, object>
                {
                    ["utc"] = e.Time.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
                    ["kind"] = e.Kind, ["text"] = e.Text, ["importance"] = e.Importance
                });
            return SaveJson.Stringify(new Dictionary<string, object>
            {
                ["version"] = m.Version, ["crew_id"] = m.CrewId, ["turn_count"] = m.TurnCount,
                ["summary"] = m.Summary, ["recent"] = m.Recent, ["pending"] = m.Pending,
                ["events"] = events
            });
        }

        private static MemorySnapshot ReadMemory(string json, bool allowLegacy)
        {
            var data = SaveJson.ParseDict(json);
            // v1 旧档只有空摘要和空事件。未知格式必须保留原档，不降级为空记忆。
            if (allowLegacy && (data.Count == 0 || (data.Count == 2 && SaveJson.GetStr(data, "summary") == "" &&
                data.TryGetValue("events", out var old) && old is List<object> list && list.Count == 0)))
                return null;
            SaveJson.RequireFields(data, "version", "crew_id", "turn_count", "summary", "recent", "pending", "events");
            if (!(data["version"] is long version) || version != MemorySnapshot.CurrentVersion ||
                !(data["turn_count"] is long turns) || !(data["events"] is List<object> items))
                throw new InvalidDataException("未知记忆格式");
            var snapshot = new MemorySnapshot
            {
                CrewId = (string)data["crew_id"], TurnCount = checked((int)turns),
                Summary = (string)data["summary"],
                Recent = SaveJson.RequiredStrings(data["recent"]), Pending = SaveJson.RequiredStrings(data["pending"])
            };
            foreach (var item in items)
            {
                if (!(item is Dictionary<string, object> e) || e.Count != 4 ||
                    !DateTime.TryParseExact((string)e["utc"], "O", CultureInfo.InvariantCulture,
                        DateTimeStyles.RoundtripKind, out var utc) || utc.Kind != DateTimeKind.Utc ||
                    !(e["importance"] is double || e["importance"] is long))
                    throw new InvalidDataException("记忆事件格式错误");
                snapshot.Events.Add(new MemoryEvent((string)e["kind"], (string)e["text"],
                    SaveJson.GetFloat(e, "importance", 0, 1)) { Time = utc });
            }
            return snapshot;
        }
    }
}
