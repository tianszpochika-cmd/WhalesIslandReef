namespace Whalebone.Systems.Economy
{
    /// <summary>完整的候选结算。只供所有者复核并提交，未提交时不能发布到世界。</summary>
    public sealed class TradePost
    {
        /// <summary>候选回执，提交后与新状态同存。</summary>
        public TradeReceipt Receipt { get; }
        /// <summary>玩家结余。</summary>
        public int MoneyAfter { get; }
        /// <summary>商户可支用现金。</summary>
        public long MerchantAfter { get; }
        /// <summary>港口累计税额。</summary>
        public long TreasuryAfter { get; }
        /// <summary>本品的商户剩余件数，维修服务为空。</summary>
        public int? StockAfter { get; }
        /// <summary>本品的船上剩余件数，维修服务为空。</summary>
        public int? CargoAfter { get; }
        /// <summary>整船交易货物所占格数。</summary>
        public int SlotsAfter { get; }
        /// <summary>整船交易货物质量，千克。</summary>
        public int KilogramsAfter { get; }
        /// <summary>结算后的耐久，不能超过船型上限。</summary>
        public int HullAfter { get; }

        // 只有事务宿主在持久化成功后发布。传入原余额的字段引用，避免引入存档类型。
        internal void PublishBalance(ref int balance) => balance = MoneyAfter;

        internal TradePost(TradeReceipt receipt, int money, long merchant, long treasury,
            int? stock, int? cargo, int slots, int kilograms, int hull)
        {
            Receipt = receipt;
            MoneyAfter = money;
            MerchantAfter = merchant;
            TreasuryAfter = treasury;
            StockAfter = stock;
            CargoAfter = cargo;
            SlotsAfter = slots;
            KilogramsAfter = kilograms;
            HullAfter = hull;
        }
    }
}
