using Whalebone.Systems.Crew;
using static Whalebone.Gameplay.UI.SupplyText;

namespace Whalebone.Gameplay.UI
{
    internal static class CampText
    {
        internal static string Message(CampStatus status,CampRestView state)
        {
            switch (status)
            {
                case CampStatus.Ready: return T("连续休息半小时，每人最多额外恢复 2 点疲劳。",
                    "Rest half an hour to ease up to 2 more fatigue per hand.");
                case CampStatus.Started:
                case CampStatus.Active: return T("保持在泉边。离开、缺粮缺水或熄火会中止休息。",
                    "Stay by the spring. Leaving, running short or losing the fire ends the rest.");
                case CampStatus.Completed:
                    float change=state?.Recovered ?? 0;
                    return T($"休息结束。船员额外减轻疲劳 {change:0.#} 点。",
                        $"Rest complete. Extra fatigue relieved across the crew   {change:0.#}.");
                case CampStatus.Cancelled: return T("已中止休息。","Rest cancelled.");
                case CampStatus.TooFar: return T("在林中泉边休息。","Stay by the spring.");
                case CampStatus.NeedFire: return T("先点燃篝火。","Light the campfire first.");
                case CampStatus.Rain: return T("等待雨停。","Wait for dry weather.");
                case CampStatus.NeedStores: return T("备好淡水和口粮。","Gather water and food first.");
                case CampStatus.NoEligibleCrew: return T("没有需要休息的离岗船员。","No tired hands off duty.");
                case CampStatus.DutyChanged:
                case CampStatus.Interrupted: return T("值班或营地情况有变，休息中断。","Conditions changed. Rest interrupted.");
                case CampStatus.Replay: return T("已处理此次休息。","This rest was recorded.");
                case CampStatus.Conflict: return MarketText.Reload;
                default: return T("未能保存休息进度。","Could not save rest progress.");
            }
        }
    }
}
