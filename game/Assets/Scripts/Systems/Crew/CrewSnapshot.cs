using System.Collections.Generic;

namespace Whalebone.Systems.Crew
{
    /// <summary>存档边界的独立副本。只承载可还原的数据，不携带任何运行时会话。</summary>
    internal sealed class CrewSnapshot
    {
        internal string Id;
        internal string Name;
        internal string Role;
        internal string Culture;
        internal List<string> TraitIds = new List<string>();
        internal Dictionary<string, int> Relations = new Dictionary<string, int>();
        internal string Backstory = "";
        internal string SpeechStyle = "";
        internal List<string> Constraints = new List<string>();
        internal float Morale = 60, Loyalty = 60, Health = 100, Fatigue, Affinity;
        internal Dictionary<SkillType, int> Skills;
        internal MemorySnapshot Memory;
    }
}
