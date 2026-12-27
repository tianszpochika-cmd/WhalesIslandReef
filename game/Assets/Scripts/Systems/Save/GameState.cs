// ============================================================
// GameState —— 当前游戏状态（静态持有，供 P2 与后续阶段使用）
//
// 归属：Core（存档域）
// 注意：与 Whalebone.Core.GameState（枚举，GameManager 状态机）同名不同命名空间；
//       引用处请使用完整名 Whalebone.Systems.Save.GameState 或按 using 区分。
// 单一写者：Save 域（NewGame/Load/Save）是唯一修改入口；各系统读取后自行裁决数值，
//           但"写回存档"必须经由 SaveSystem.Save()。
// ============================================================

using System.Collections.Generic;
using Whalebone.Systems.Crew;

namespace Whalebone.Systems.Save
{
    /// <summary>
    /// 当前游戏内存状态（玩家 / 船 / 船员）。
    /// </summary>
    public static class GameState
    {
        internal static string Revision { get; set; }
        public static PlayerState CurrentPlayer;
        public static ShipState CurrentShip;

        /// <summary>上一次提交或完整读回的航行状态。新游戏及无此字段的旧档为空。</summary>
        public static VoyageSnapshot Voyage { get; internal set; }

        private static readonly List<CrewMember> Members = new List<CrewMember>();

        /// <summary>当前船员只读视图，运行时行为经船员系统裁决。</summary>
        public static IReadOnlyList<CrewMember> CrewAgents { get; } = Members.AsReadOnly();

        internal static void PublishCrew(IEnumerable<CrewMember> crew) => Members.AddRange(crew);

        /// <summary>切换世界时立即停止旧船员的在途会话，不触碰数据库。</summary>
        public static void Reset()
        {
            foreach (var member in Members) member.Retire();
            Members.Clear();
            Revision = null;
            Voyage = null;
            CurrentPlayer = null;
            CurrentShip = null;
        }
    }
}
