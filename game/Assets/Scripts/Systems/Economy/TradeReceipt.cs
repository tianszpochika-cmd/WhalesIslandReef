namespace Whalebone.Systems.Economy
{
    /// <summary>成功订单的持久化内容，只有宿主提交后才能作为成交凭证。</summary>
    public sealed class TradeReceipt
    {
        /// <summary>由确认操作生成，重试沿用同一 ID。</summary>
        public string OrderId { get; }
        /// <summary>最初的数量、价格、税与对象身份。</summary>
        public TradeQuote Quote { get; }
        /// <summary>实际成交步序。</summary>
        public long Tick { get; }
        /// <summary>成交后的修订号。</summary>
        public long Revision { get; }

        internal TradeReceipt(string orderId, TradeQuote quote, long tick)
        {
            OrderId = orderId;
            Quote = quote;
            Tick = tick;
            Revision = checked(quote.Revision + 1);
        }
    }
}
