namespace Whalebone.Systems.Economy
{
    /// <summary>存档适配器的事务结果。版本争用后必须重新读取回执。</summary>
    public enum TradeCommit { Failed, Committed, Conflict }

    /// <summary>宿主负责世界级串行化、权限复核与原子持久化，不得预写任何活动对象。</summary>
    public interface ITradeHost
    {
        /// <summary>按当前世界、角色、订单号读取一份一致快照。报价时 orderId 为 null。</summary>
        TradeContext Read(string orderId);

        /// <summary>
        /// 在同一事务中再验报价身份、有效期、修订号和订单唯一性。提交后方可发布。
        /// 版本变化或同号已存在返回 Conflict，其他未提交失败返回 Failed。
        /// </summary>
        TradeCommit TryCommit(TradePost post);
    }
}
