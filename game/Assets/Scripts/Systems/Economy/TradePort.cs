using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Whalebone.Systems.Economy
{
    /// <summary>提交边界内的只读港口账簿。资金与税额以最小货币单位计，系数以万分之一计。</summary>
    public sealed class TradePort
    {
        /// <summary>本次实际停靠点。</summary>
        public string Id { get; }
        /// <summary>可支付给玩家的商户现金。</summary>
        public long Cash { get; }
        /// <summary>累计税款，不能作为商户现金再次支出。</summary>
        public long Treasury { get; }
        /// <summary>关税基点。</summary>
        public int TariffBps { get; }
        /// <summary>事件影响基点，10000 表示常态。</summary>
        public int EventBps { get; }
        /// <summary>最后一次成功应用产销的游戏日序。</summary>
        public long DayCursor { get; }
        /// <summary>可售完整包装数。</summary>
        public IReadOnlyDictionary<string, int> Stock { get; }

        private TradePort(TradePort port, MarketWeather weather)
        {
            Id = port.Id;
            Cash = port.Cash;
            Treasury = port.Treasury;
            TariffBps = port.TariffBps;
            EventBps = weather.BasisPoints;
            DayCursor = port.DayCursor;
            Stock = port.Stock;
        }

        internal TradePort ForOrder(int tariff,int factor) =>
            new TradePort(Id,Cash,Treasury,tariff,factor,DayCursor,new Dictionary<string,int>(Stock));

        internal TradePort ForWeather(MarketWeather weather)
            => EventBps == 10000 ? new TradePort(this, weather)
                : throw new InvalidOperationException("已有其他价格扰动，不能覆盖");

        /// <summary>复制当前版本的库存，隔离报价期间的外部变化。</summary>
        public TradePort(string id, long cash, long treasury, int tariffBps, int eventBps,
            long dayCursor, IDictionary<string, int> stock)
        {
            Id = id;
            Cash = cash;
            Treasury = treasury;
            TariffBps = tariffBps;
            EventBps = eventBps;
            DayCursor = dayCursor;
            Stock = new ReadOnlyDictionary<string, int>(new Dictionary<string, int>(stock, StringComparer.Ordinal));
        }
    }
}
