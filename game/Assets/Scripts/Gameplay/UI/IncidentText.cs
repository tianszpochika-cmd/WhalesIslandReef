using System.Linq;
using Whalebone.Systems.Events;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;
using static Whalebone.Gameplay.UI.SupplyText;

namespace Whalebone.Gameplay.UI
{
    /// <summary>只显示随当前世界一起提交的见闻，翻页不会再执行事件。</summary>
    internal static class IncidentText
    {
        internal static string Title(VoyageEvent kind) => kind switch
        {
            VoyageEvent.Squall => T("阵风扫帆","Squall"),
            VoyageEvent.FogWatch => T("雾中迷向","Lost in fog"),
            VoyageEvent.Embers => T("飞火溅起","Flying embers"),
            VoyageEvent.RationFight => T("争抢配给","Ration fight"),
            VoyageEvent.Agitation => T("人心浮动","Discontent"),
            VoyageEvent.TavernQuarrel => T("酒后口角","Dockside quarrel"),
            VoyageEvent.WreckClue => T("沉船线索","Wreck sighting"),
            VoyageEvent.ParrotGrove => T("鹦鹉引路","Parrot grove"),
            _ => T("航海见闻","Sea journal")
        };

        private static string Consequence(EventRecord item) => item.Kind switch
        {
            VoyageEvent.Squall => T("阵风卷起帆角。船员奋力稳住缆绳，疲劳增加。",
                "A squall caught the sail. Handling the lines left the crew member more tired."),
            VoyageEvent.FogWatch => T("浓雾遮住航标。船员更疲惫了，士气也有所下降。",
                "Fog swallowed the landmarks. Searching for a bearing cost energy and morale."),
            VoyageEvent.Embers => T("火星飘向灌木，众人扑灭了篝火。",
                "Sparks drifted into the brush. The campfire was put out and needs relighting."),
            VoyageEvent.RationFight => T("配给不足，争执中有人受伤。健康与士气下降。",
                "A scuffle over scarce supplies left a hand hurt and discouraged."),
            VoyageEvent.Agitation => T("有人质疑船长的安排，忠诚和士气下降。船员仍在船上。",
                "A hand questioned the captain's orders. Loyalty and morale fell. Nobody left."),
            VoyageEvent.TavernQuarrel => T("靠港后的夜里，酒桌上的误会酿成口角。士气和忠诚下降。",
                "A misunderstanding over drinks led to an argument in port. Morale and loyalty fell."),
            VoyageEvent.WreckClue => T("瞭望员发现了漂木和碎帆，士气提高。",
                "The lookout spotted broken spars and torn sailcloth in the swell. The find lifted morale."),
            VoyageEvent.ParrotGrove => T($"跟着鹦鹉的叫声找到果树，收下了 {item.Amount} 份野果。",
                $"Parrots led the way to a fruit tree. Gathered {item.Amount} fruit."),
            _ => ""
        };

        internal static string Notice(EventRecord item) => Title(item.Kind) +
            T("    ·    按 L 翻阅见闻","    ·    L   Read journal");

        private static string When(WeatherClock clock, long tick)
        {
            var frame = new WeatherClock(clock.Seed,tick,clock.Model).Current;
            int minutes = (int)(frame.Hour*60);
            return T($"第 {frame.Day+1} 天","Day "+(frame.Day+1))+$"    {minutes/60:00}:{minutes%60:00}";
        }

        internal static void Draw(LogbookPanel panel,string where,WeatherClock clock,SaveSystem.SavedEventHost events,int index)
        {
            var recent = events.Recent;
            panel.Begin(LogbookPanel.Page.Journal,where,T("近日见闻","Recent entries"),index>0,index+1<recent.Count);
            for (int i=0;i<recent.Count;i++)
            {
                var row=recent[i];
                panel.Row(i,(i==index ? "•  " : "   ")+Title(row.Kind),When(clock,row.Tick));
            }
            panel.Footer(T($"共记录 {events.Count} 次","Total entries   "+events.Count),
                T("保留最近八次见闻供翻阅，时间按船上时钟记录。","Showing the latest eight entries in ship's time."));
            if (recent.Count==0)
            {
                panel.Record(T("尚无见闻","No entries yet"),When(clock,clock.Tick),
                    T("航行、停泊和营地中发生的事会记录在这里。","Events at sea, in port and at camp will be recorded here."));
                return;
            }
            var entry=recent[index];
            panel.DrawIncident(entry.Kind);
            string actor=GameState.CrewAgents.FirstOrDefault(c=>c.Id==entry.CrewId)?.DisplayName;
            panel.Record(Title(entry.Kind),When(clock,entry.Tick)+"    ·    "+
                HarborChart.SiteName(IslandChart.Find(entry.IslandId)),Consequence(entry));
            string source=entry.Group==EventGroup.Natural ? T("自然","Nature") :
                entry.Group==EventGroup.Human ? T("船员","Crew") : T("探索","Exploration");
            panel.Prompt(source+"    ·    "+(actor==null ? T("船上日志","Ship's log") : WatchText.Name(actor))+
                T("\n位置以最近的岛屿标示。","\nLocation shows the nearest island."));
        }
    }
}
