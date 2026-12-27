using Whalebone.Systems.Economy;

namespace Whalebone.Gameplay.UI
{
    /// <summary>本地货物与裁决结果的双语显示。仅映射稳定 ID，字符串不参与价格计算。</summary>
    internal static class MarketText
    {
        internal static string T(string zh, string en) => Localization.IsEnglish ? en : zh;
        internal static string Name(string id) => id switch
        {
            "sugar" => T("蔗糖", "Sugar"), "rum" => T("朗姆酒", "Rum"),
            "tobacco" => T("烟叶", "Tobacco"), "timber" => T("木材", "Timber"),
            "dye" => T("染料", "Dye"), "cocoa" => T("可可豆", "Cocoa"),
            "hides" => T("皮革", "Hides"), "herbs" => T("草药", "Herbs"),
            "spice" => T("香料", "Spices"), "silk" => T("丝绸", "Silk"),
            "hull" => T("船体维修", "Hull repair"), _ => "—"
        };

        internal static string Side(TradeSide side) => side switch
        {
            TradeSide.Buy => T("买入", "Buy"),
            TradeSide.Sell => T("卖出", "Sell"),
            _ => T("修船", "Repair")
        };

        internal static string Conditions(MarketWeather weather)
        {
            if (weather == null) return "";
            if (weather.Condition == MarketCondition.Normal)
                return T("天气未影响货价", "No weather adjustment");
            string reason = weather.Condition switch
            {
                MarketCondition.HighWind => T("强风", "High wind"),
                MarketCondition.LowVisibility => T("低能见度", "Low visibility"),
                MarketCondition.Rain => T("降雨", "Rain"),
                _ => "—"
            };
            return reason + T("    货价系数 ", "  Prices ") + (weather.BasisPoints / 100) + "%";
        }

        internal static string Failure(TradeStatus status) => status switch
        {
            TradeStatus.NoStock => T("港口存货不足，请减少件数。", "Not enough goods in port. Reduce quantity."),
            TradeStatus.PortFull => T("仓库已满，试试别的货物。", "The port warehouse is full."),
            TradeStatus.CargoMissing => T("船上没有足够的这种货物。", "Not enough of this cargo on board."),
            TradeStatus.Capacity => T("超出货舱格数或载重。", "Not enough space or weight capacity."),
            TradeStatus.Unaffordable => T("银币不足，请减少件数。", "Not enough silver. Reduce quantity."),
            TradeStatus.NoBuyerFunds => T("商人没有足够的银币。", "The merchant cannot pay this much."),
            TradeStatus.RepairLimit => T("耐久已满或修理点数过多。", "Hull sound or repair exceeds damage."),
            TradeStatus.InvalidClock or TradeStatus.Expired => T("报价已过期，请重新询价。", "Quote expired. Request a new quote."),
            TradeStatus.Stale or TradeStatus.Mismatch => T("报价已变，请重新核对。", "Prices changed. Review again."),
            TradeStatus.Conflict => T("该订单号已使用，请重新核对。", "Order already used. Review again."),
            TradeStatus.Embargo => T("战时禁运。关闭集市按 N 查看港令。","Embargo. Close and press N for orders."),
            TradeStatus.Detained => T("暂扣货物。按 N 查看解除时间。","Goods detained. Press N for release time."),
            TradeStatus.SaveFailed => T("存档未写入。核对后再试。", "Could not save. Check the order and retry."),
            TradeStatus.Unavailable => T("交易不可用，请确认停靠状态。", "Trading unavailable. Check the berth."),
            TradeStatus.Invalid => T("请选择有效的货物与数量。", "Select valid goods and quantity."),
            _ => T("账目异常，本次无法交易。", "Invalid ledger. Trading unavailable.")
        };

        internal static string Reload => T("其他进程已更改此存档。请重新载入。", "Another session changed this save. Reload it.");
    }
}
