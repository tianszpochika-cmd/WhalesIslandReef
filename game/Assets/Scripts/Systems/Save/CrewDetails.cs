using System.Collections.Generic;
using Whalebone.Systems.Crew;

namespace Whalebone.Systems.Save
{
    /// <summary>只负责历史人格 JSON 的字段投影。岗位和特质由稳定 ID 决定。</summary>
    internal static class CrewDetails
    {
        internal static string Serialize(CrewSnapshot member)
        {
            var traits = new List<string>();
            foreach (var id in member.TraitIds) traits.Add(TraitSeed.Find(id).Name);
            return SaveJson.Stringify(new Dictionary<string, object>
            {
                ["name"] = member.Name,
                ["role"] = CrewMember.RoleName(member.Role),
                ["traits"] = traits,
                ["constraints"] = member.Constraints,
                ["backstory"] = member.Backstory,
                ["speech_style"] = member.SpeechStyle
            });
        }

        internal static void Read(CrewSnapshot member, string json)
        {
            var info = SaveJson.ParseDict(json);
            SaveJson.RequireFields(info, "name", "role", "traits", "constraints", "backstory", "speech_style");
            if (member.Name != SaveJson.RequiredString(info, "name"))
                throw new System.IO.InvalidDataException("船员姓名不符");
            // 兼容旧档中与实际岗位不一致的展示名，不能据此更改权限。
            SaveJson.RequiredString(info, "role");
            SaveJson.RequiredStrings(info["traits"]);
            member.Constraints = SaveJson.RequiredStrings(info["constraints"]);
            member.Backstory = SaveJson.RequiredString(info, "backstory");
            member.SpeechStyle = SaveJson.RequiredString(info, "speech_style");
        }
    }
}
