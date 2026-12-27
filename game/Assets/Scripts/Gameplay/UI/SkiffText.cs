using System;
using Whalebone.Systems.Navigation;
using static Whalebone.Gameplay.UI.MarketText;

namespace Whalebone.Gameplay.UI
{
    internal static class SkiffText
    {
        internal static string Assist(SkiffAssistStatus status) => status switch
        {
            SkiffAssistStatus.Running => T("沿虚线划行，按 C 或手动划桨可接管。","Following the route. Press C or row to take over."),
            SkiffAssistStatus.Arrived => T("已靠近目标，按 K 上下艇。","Alongside. Press K to transfer."),
            SkiffAssistStatus.Blocked => T("前方受阻，辅助已停。请手动退开。","Obstructed. Take over and back away."),
            SkiffAssistStatus.OffRoute => T("请先手动靠近虚线航道。","Row closer to the dotted course first."),
            SkiffAssistStatus.TimedOut => T("长时间未能靠近，辅助已停。","No progress. Assist stopped."),
            _ => T("已切换到手动划桨。","You have the oars.")
        };

        internal static string Explain(SkiffResult result, bool away) => result switch
        {
            SkiffResult.AnchorFirst => T("先收帆并抛锚，再按 E 离开船舵。","Reef the sail, anchor and leave the helm with E."),
            SkiffResult.ReleaseHelm => T("按 E 离舵，走到船身中段临水的舷边。","Leave the helm with E. Move to the open side amidships."),
            SkiffResult.OutOfArea => T("靠近岛屿北侧栈桥，再找水面放艇。","Move closer to the island's north pier."),
            SkiffResult.TooFast => T("减速到 0.4 米/秒以内，稳住艇身再试。","Slow below 0.4 m/s and steady the boat."),
            SkiffResult.TooFar => away ? T("还没到乘降点。沿标线靠近艇位。","Follow the line closer to the boarding point.") :
                T("走到渔船中段临水一侧，靠近舷边再按 K。","Move to the open side amidships. Press K at the rail."),
            SkiffResult.Align => T("艇身需与舷侧或栈桥边缘平行。","Align alongside the ship or pier."),
            SkiffResult.Unsafe => T("落脚点或水面不安全。稍后再试。","Unsafe crossing. Try again when clear."),
            SkiffResult.NoRoute => T("这侧没有安全水路，请换另一舷或调整母船位置。","Try the other side or reposition the ship."),
            SkiffResult.Limit => T("已到母船周围 36 米的活动边界，请划回。","36 m limit. Row back towards the ship."),
            SkiffResult.Blocked => T("水路受阻，减速转向或倒划。","Obstructed. Turn or back away."),
            SkiffResult.Launched => T("已下艇。W/S 划行，A/D 转向，C 辅助靠岸。","Afloat. W/S row, A/D turn, C assist to pier."),
            SkiffResult.Landed => T("小艇已系在桥边。回到这里按 K 登艇。","Tender secured. Return here and press K to board."),
            SkiffResult.Boarded => T("已登艇，按 C 辅助返回母船。","Aboard. C to assist back to the ship."),
            SkiffResult.Recovered => T("小艇已收回，母船可重新操作。","Tender stowed. Ship controls restored."),
            _ => T("当前无法上下艇。","Cannot transfer here.")
        };

        internal static string RowStatus(HarborSkiff control)
        {
            var skiff=control.Session;
            var target=control.ToPier ? skiff.Route.Pier.Water : skiff.Route.Mother.Water;
            var label=control.ToPier ? T("栈桥","Pier") : T("母船","Ship");
            var distance=target.Distance(skiff.X,skiff.Z);
            var direction=(360+(int)Math.Round(Math.Atan2(target.X-skiff.X,target.Z-skiff.Z)*180/Math.PI))%360;
            var angle=(int)Math.Round(skiff.Heading)%360;
            return T($"艇速 {skiff.Speed:F2} 米/秒   艇首 {angle:000}°     ·     {label} {distance:F1} 米   方位 {direction:000}°",
                     $"Skiff  {skiff.Speed:F2} m/s   Heading {angle:000}°     ·     {label} {distance:F1} m   Bearing {direction:000}°");
        }

        internal static string RowHint(HarborSkiff control)
        {
            if (control.Expanded) return T("近岸图已暂停航行     M / Esc 返回","Nearshore chart paused    M / Esc to resume");
            var session=control.Session;
            var target=control.ToPier ? session.Route.Pier.Water : session.Route.Mother.Water;
            if (target.Distance(session.X,session.Z)<=.32 && session.Speed<=SkiffSession.MaxTransferSpeed)
                return control.ToPier ? T("平行靠稳后按 K 上岸    ·    Tab 更换目标","K   Land when aligned    ·    Tab   Switch target") :
                    T("平行靠稳后按 K 收艇    ·    Tab 更换目标","K   Recover when aligned    ·    Tab   Switch target");
            return T("W/S 划桨   A/D 转向   ", "W/S Row   A/D Turn   ") +
                (control.Assisted ? T("C 接管","C Take over") : T("C 辅助","C Assist")) +
                T("   Tab 换目标   K 乘降   M 近岸图   F5 保存", "   Tab Target   K Transfer   M Chart   F5 Save");
        }
    }
}
