using Whalebone.Systems.Crew;

namespace Whalebone.Agent
{
    /// <summary>只呈现角色能够表达的感受。分支锁和叛变预警均由 CrewStats 裁定。</summary>
    internal static class MutinyMonitor
    {
        internal static string Describe(CrewStats stats)
        {
            string mood = stats.Warning switch
            {
                MutinyRisk.Critical => "你对近来的处境十分不满。",
                MutinyRisk.Warning => "你近来有些心事。",
                _ => "你暂时没有特别的怨言。"
            };
            if (stats.Fatigue >= 70) mood += "你已十分疲倦。";
            if (stats.Affinity < -50) mood += "对船长仍有积怨。";
            if (stats.Health < 30) mood += "你身体不适，难以干活。";
            return mood;
        }
    }
}
