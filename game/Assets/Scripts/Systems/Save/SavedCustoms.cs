using System;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Factions;
using Whalebone.Systems.Navigation;

namespace Whalebone.Systems.Save
{
    /// <summary>一次只核对一件禁运货。变更标记、地点、政策或库存后必须重新申请。</summary>
    public sealed class CustomsOffer
    {
        internal readonly TradePost Plan;
        internal readonly string Revision;
        public TradeQuote Quote=>Plan.Receipt.Quote;
        internal CustomsOffer(TradePost plan,string revision) { Plan=plan; Revision=revision; }
        public bool Current=>Revision==GameState.Revision;
    }

    public static partial class SaveSystem
    {
        /// <summary>只读旗号与港令。计价和交易仍由绑定现场的市场重新核实。</summary>
        public static PortWarrant Signals(string port,long tick) =>
            (port==Goods.Town || port==Goods.Village) && tick>=0 ?
            GameState.CurrentPlayer?.Office.Policy(port,tick) : null;

        public static int Standing(MaritimePower id) =>
            id>=MaritimePower.Anchor && id<=MaritimePower.Star ?
            GameState.CurrentPlayer?.Office.Score(id)??0 : throw new ArgumentOutOfRangeException(nameof(id));

        public sealed partial class SavedTradeHost
        {
            private CustomsOffer pendingGoods;

            public void CancelContraband()
            {
                if (!committing && Environment.CurrentManagedThreadId==thread) pendingGoods=null;
            }

            public CustomsOffer ReviewContraband()
            {
                CancelContraband();
                if (committing || !Bound || RequiresReload) return null;
                var frame=Read(null);
                var rule=frame?.Warrant;
                if (rule==null || !rule.War || rule.Detained || !frame.Reachable ||
                    !frame.AtCustoms || !Bound || !ship.Cargo.TryGetValue(rule.Embargo,out int n) || n<1)
                    return null;
                var quote=Market.QuoteAt(frame,TradeSide.Sell,rule.Embargo,1,true).Quote;
                if (quote==null || Market.Prepare(frame,NewId("contraband"),quote,out var plan).Status!=TradeStatus.Ready)
                    return null;
                return pendingGoods=new CustomsOffer(plan,GameState.Revision);
            }

            public TradeStatus ConfirmContraband(CustomsOffer offer)
            {
                if (!Bound || committing || offer==null || !ReferenceEquals(offer,pendingGoods))
                    return TradeStatus.Invalid;
                pendingGoods=null;
                if (!offer.Current || RequiresReload) return TradeStatus.Stale;
                if (vessel.LastTick>=offer.Quote.Expires) return TradeStatus.Expired;
                var commit=Commit(offer.Plan.Receipt,true);
                if (commit==TradeCommit.Failed && offer.Current && !RequiresReload) pendingGoods=offer;
                return commit==TradeCommit.Committed?TradeStatus.Applied:
                    commit==TradeCommit.Failed?TradeStatus.SaveFailed:TradeStatus.Stale;
            }
        }
    }
}
