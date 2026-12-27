using System;
using Whalebone.Systems.Survival;

namespace Whalebone.Systems.Events
{
    /// <summary>由事件所有者投影已验明的配给冲突，不从台词或玩家输入合成轻伤。</summary>
    internal static class WatchInjurySource
    {
        internal static WatchInjury Latest(EventSnapshot journal, RationRound meal, string member)
        {
            if (meal == null || string.IsNullOrWhiteSpace(member)) throw new ArgumentException("缺少成员或配给事实");
            if (journal == null) return null;
            if (journal.World != meal.World || journal.Ship != meal.Ship ||
                journal.Seed != meal.Seed || journal.Model != meal.Model)
                throw new InvalidOperationException("事件历史与配给来源不符");
            // 同轮只取最近一张有效凭证。现有事件已由角色系统结算，不再扣除任何人物数值。
            for (int i = journal.Entries.Count - 1; i >= 0; i--)
            {
                var row = journal.Entries[i];
                if (row.Tick <= meal.Tick - SupplyRules.FoodInterval) break;
                if (row.Tick <= meal.Tick && row.Kind == VoyageEvent.RationFight && row.Hit && row.CrewId == member)
                    return new WatchInjury(meal, member, row.EffectId);
            }
            return null;
        }
    }
}
