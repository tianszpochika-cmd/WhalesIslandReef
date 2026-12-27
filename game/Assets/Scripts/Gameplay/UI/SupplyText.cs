using System;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Survival;

namespace Whalebone.Gameplay.UI
{
    /// <summary>显示补给与行动结果。动作 ID 和校验条件均来自生存系统。</summary>
    internal static class SupplyText
    {
        internal static string T(string zh, string en) => Localization.IsEnglish ? en : zh;

        internal static string Name(SupplyAction a) => a switch
        {
            SupplyAction.Water => T("汲取淡水", "Draw water"),
            SupplyAction.Fruit => T("采摘野果", "Pick fruit"),
            SupplyAction.Wood => T("拾取枯枝", "Gather wood"),
            SupplyAction.Fish => T("下钩捕鱼", "Cast a line"),
            SupplyAction.Craft => T("制作工具", "Make tools"),
            SupplyAction.Light => T("点燃篝火", "Light a fire"),
            SupplyAction.Cook => T("烤鱼备餐", "Cook fish"),
            SupplyAction.Torch => T("点燃火把", "Light torch"),
            SupplyAction.Extinguish => T("熄灭篝火", "Put fire out"),
            _ => "—"
        };

        internal static string Countdown(long until, long now)
        {
            if (until <= now) return "0:00";
            long span = until - now;
            long seconds = span / WeatherClock.TicksPerSecond + (span % WeatherClock.TicksPerSecond == 0 ? 0 : 1);
            return $"{seconds / 60}:{seconds % 60:00}";
        }

        internal static string Ready(SupplyAction action, SupplyView v) => action switch
        {
            SupplyAction.Water => T($"最多取 {v.WaterYield} 份", $"Up to {v.WaterYield} portions"),
            SupplyAction.Fruit => T($"最多采 {v.FruitYield} 份", $"Up to {v.FruitYield} portions"),
            SupplyAction.Wood => T($"最多拾 {v.WoodYield} 捆", $"Up to {v.WoodYield} bundles"),
            SupplyAction.Fish => T("鲜鱼 +1", "+1 fresh fish"),
            SupplyAction.Craft => T("消耗 2 捆柴", "Uses 2 wood"),
            SupplyAction.Light => T("火石及 1 捆柴", "Flint + 1 wood"),
            SupplyAction.Cook => T("1 鱼换 2 份粮", "1 fish for 2 meals"),
            SupplyAction.Torch => T("消耗 1 捆柴", "Uses 1 wood"),
            SupplyAction.Extinguish => T("保留火把", "Torch stays lit"),
            _ => ""
        };

        internal static string Reason(SupplyStatus status, SupplyAction action, SupplyView v, long now)
        {
            switch (status)
            {
                case SupplyStatus.Ready: return Ready(action, v);
                case SupplyStatus.WrongPlace:
                    return action == SupplyAction.Fish ? T("到甲板上", "Go on deck") :
                        T("到礁岛营地", "At reef camp");
                case SupplyStatus.AnchorFirst: return T("先抛锚", "Anchor first");
                case SupplyStatus.Rain: return T("雨中无法点火", "Too wet");
                case SupplyStatus.Empty: return T("采集点已空", "Depleted");
                case SupplyStatus.Full: return T("储位已满", "Full");
                case SupplyStatus.Cooldown:
                    var tick = action == SupplyAction.Fish ? v.NextFishTick : v.NextGatherTick;
                    return T("等待 ", "Wait ") + Countdown(tick, now);
                case SupplyStatus.NeedWood: return T("缺少柴火", "Need wood");
                case SupplyStatus.NeedFish: return T("缺少鲜鱼", "Need fish");
                case SupplyStatus.NeedFire: return T("需先生火", "Need a fire");
                case SupplyStatus.AlreadyLit: return T("已经点燃", "Already lit");
                case SupplyStatus.AlreadyCrafted: return T("工具已备好", "Equipped");
                case SupplyStatus.Conflict: return T("存档已改变", "Save changed");
                case SupplyStatus.SaveFailed: return T("保存失败", "Save failed");
                case SupplyStatus.BackupFailed: return T("备份失败", "Backup failed");
                default: return T("暂不可用", "Unavailable");
            }
        }

        internal static string Shortage(SupplyView view)
        {
            if (view.Thirsty && view.Hungry) return T("缺水缺粮", "No water or food");
            if (view.Thirsty) return T("缺少淡水", "Water shortage");
            if (view.Hungry) return T("口粮短缺", "Food shortage");
            return "";
        }

        internal static string Receipt(SupplyAction action, SupplyResult result, long now)
        {
            switch (result.Status)
            {
                case SupplyStatus.Applied:
                    string amount = action is SupplyAction.Light or SupplyAction.Torch or SupplyAction.Extinguish
                        or SupplyAction.Craft ? "" : $"  +{result.Amount}";
                    return Name(action) + amount + T("    ·    已保存", "    ·    Saved");
                case SupplyStatus.Replay:
                    return T("已处理过该行动，未重复结算。", "Already recorded. No second change.");
                case SupplyStatus.SaveFailed:
                    return T("保存失败，未执行行动。修复后重试。", "Save failed. No change. Retry after checking storage.");
                case SupplyStatus.BackupFailed:
                    return T("无法备份原档。请检查存档目录。", "Backup failed. Check the save folder.");
                case SupplyStatus.Conflict: return MarketText.Reload;
                default:
                    return result.View == null ? T("当前无法执行。", "Not available.") :
                        Reason(result.Status, action, result.View, now);
            }
        }
    }
}
