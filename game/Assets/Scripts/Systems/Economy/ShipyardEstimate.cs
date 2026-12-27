using System;

namespace Whalebone.Systems.Economy
{
    /// <summary>船坞离线估价。编排层仅在预检通过后提供原船、新船的价目及耐久快照，无账本写入入口。</summary>
    public sealed class ShipyardEstimate
    {
        /// <summary>旧船折价。换船时抵扣，不单独发钱。</summary>
        public int Allowance { get; }
        /// <summary>新船标价或改装费，不含旧船抵扣。</summary>
        public int Charge { get; }
        /// <summary>差额。负值表示船坞需付给玩家。</summary>
        public int Due => Charge - Allowance;
        /// <summary>若按本次差额结算，预计船长结余。</summary>
        public long ProjectedBalance { get; }
        /// <summary>仅检查船长资金与整数范围，不代表船坞有能力支付差价。</summary>
        public bool Affordable => ProjectedBalance >= 0 && ProjectedBalance <= int.MaxValue;

        private ShipyardEstimate(int funds, int charge, int allowance)
        {
            if (funds < 0) throw new ArgumentOutOfRangeException(nameof(funds));
            Charge = charge;
            Allowance = allowance;
            ProjectedBalance = (long)funds - Due;
        }

        /// <summary>试值。初始保留标价的 75%，每满 20 日减一个百分点，最低 40%，再按实际耐久折价。</summary>
        public static ShipyardEstimate Exchange(int funds, int currentPrice, int days, int hull, int maximum, int nextPrice)
        {
            if (currentPrice <= 0) throw new ArgumentOutOfRangeException(nameof(currentPrice));
            if (nextPrice <= 0) throw new ArgumentOutOfRangeException(nameof(nextPrice));
            if (days < 0) throw new ArgumentOutOfRangeException(nameof(days));
            if (maximum <= 0 || hull < 0 || hull > maximum) throw new ArgumentOutOfRangeException(nameof(hull));
            int percent = Math.Max(40, 75 - days / 20);
            // decimal 保证按整笔向下取整，最大 Int32 标价与耐久相乘仍在范围内。
            int allowance = (int)((decimal)currentPrice * hull * percent / (100m * maximum));
            return new ShipyardEstimate(funds, nextPrice, allowance);
        }

        /// <summary>泵、帆布与货架的试装工费统一为当前标价的 12%，向上取整。</summary>
        public static ShipyardEstimate Refit(int funds, int currentPrice)
        {
            if (currentPrice <= 0) throw new ArgumentOutOfRangeException(nameof(currentPrice));
            return new ShipyardEstimate(funds, (int)((currentPrice * 12L + 99) / 100), 0);
        }
    }
}
