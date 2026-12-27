namespace Whalebone.Systems.Economy
{
    /// <summary>报价、结算及重复提交时可供本地化的实际结果。</summary>
    public enum TradeStatus
    {
        Invalid, Ready, Applied, Replay, Unavailable, InvalidContext, InvalidClock, Expired,
        Stale, Conflict, Mismatch, NoStock, PortFull, CargoMissing, Capacity, Unaffordable,
        NoBuyerFunds, RepairLimit, Overflow, SaveFailed, Embargo, Detained
    }

    /// <summary>报价或结算结果。仅 Applied、Replay 携带已提交回执。</summary>
    public readonly struct TradeResult
    {
        /// <summary>裁决状态。</summary>
        public TradeStatus Status { get; }
        /// <summary>成功报价或成交使用的报价，拒绝时为空。</summary>
        public TradeQuote Quote { get; }
        /// <summary>首笔成交与同号回放都返回原回执。</summary>
        public TradeReceipt Receipt { get; }

        internal TradeResult(TradeStatus status, TradeQuote quote = null, TradeReceipt receipt = null)
        {
            Status = status;
            Quote = quote;
            Receipt = receipt;
        }
    }
}
