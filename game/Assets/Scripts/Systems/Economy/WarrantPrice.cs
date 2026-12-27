using System;
using Whalebone.Systems.Factions;

namespace Whalebone.Systems.Economy
{
    /// <summary>只把本单的临时税率与需求交给既有计价公式。旧账和港口基准表保持原值。</summary>
    internal static class WarrantPrice
    {
        internal static PortWarrant Policy(this ForeignOffice office,string port,long tick)
        {
            if (port!=Goods.Town && port!=Goods.Village) throw new ArgumentException(nameof(port));
            return new PortWarrant(office,port,port==Goods.Town,MarketRulesV1.DayAt(tick),tick);
        }

        // 只将经济系统已经复算的事实交给阵营模块，阵营模块不操作报价、库存和余额。
        internal static void Record(this ForeignOffice office,TradeReceipt entry)
        {
            var q=entry.Quote;
            var order=q.Warrant;
            if (order==null) return;
            if (q.Side!=TradeSide.Buy && q.Side!=TradeSide.Sell ||
                !order.Same(office.Policy(q.PortId,q.Issued)) || !order.Same(office.Policy(q.PortId,entry.Tick)) ||
                !order.Applies(q.ItemId) || q.Covert!=order.Banned(q.ItemId) ||
                q.Covert && (q.Side!=TradeSide.Sell || q.Search==SearchPenalty.None && q.Units!=1) ||
                q.Search!=SearchPenalty.None && (!q.Seized || q.Issued!=entry.Tick))
                throw new InvalidOperationException("港令与交易时刻、阵营或货物不一致");
            bool supplies=q.ItemId==order.Supply && q.Side==TradeSide.Sell && q.Units>=2;
            office.Apply(order,entry.Tick,supplies,q.Covert,q.Seized,q.Fine,q.Units,q.Search==SearchPenalty.Fine);
        }

        internal static TradePort AfterOrder(TradePort port,TradeQuote quote) =>
            quote.Search==SearchPenalty.None ? MarketRulesV1.ProjectPort(port,quote) :
            new TradePort(port.Id,port.Cash,checked(port.Treasury+quote.Fine),port.TariffBps,port.EventBps,
                port.DayCursor,new System.Collections.Generic.Dictionary<string,int>(port.Stock));

        internal static TradeStatus Price(TradeContext context,TradeSide side,string item,int count,bool covert,SearchPenalty search,
            out long gross,out long tax,out long delta)
        {
            gross=tax=delta=0;
            var rule=context?.Terms(side,item);
            if (search!=SearchPenalty.None)
            {
                // 海上查验与柜台报价分流。海关封存实货，不得作为商户可售库存。
                if (!covert || (search!=SearchPenalty.Fine && search!=SearchPenalty.Custody) ||
                    rule==null || !rule.Inspection || !rule.Banned(item) || rule.Detained ||
                    !context.Reachable || context.AtCustoms || context.Port?.Id!=rule.Port ||
                    rule.Day!=context.Day || context.Day!=context.Port.DayCursor ||
                    side!=TradeSide.Sell || count<=0 || context.Tick>long.MaxValue-18000 ||
                    !context.Hold.Cargo.TryGetValue(item,out int aboard) || aboard!=count)
                    return TradeStatus.Unavailable;
                tax=search==SearchPenalty.Fine ? checked(6L*count) : 0;
                if (tax>context.Money) return TradeStatus.Unaffordable;
                delta=-tax;
                return TradeStatus.Ready;
            }
            if (rule==null)
                return covert?TradeStatus.Unavailable:
                    MarketRulesV1.Price(context,side,item,count,out gross,out tax,out delta);
            if (!context.AtCustoms || !context.Reachable || context.Port==null || rule.Port!=context.Port.Id || rule.Day!=context.Day)
                return TradeStatus.Unavailable;
            if (rule.Detained) return TradeStatus.Detained;
            if (rule.Banned(item)!=covert) return covert?TradeStatus.Unavailable:TradeStatus.Embargo;
            if (covert && (side!=TradeSide.Sell || count!=1 || context.Tick>long.MaxValue-18000))
                return TradeStatus.Invalid;

            int duty=covert?0:Math.Max(0,context.Port.TariffBps-rule.RebateBps);
            int factor=covert?13000:rule.War && item==rule.Supply?rule.PremiumBps:10000;
            int combined=checked(context.Port.EventBps*factor/10000);
            var adjusted=context.WithRates(duty,combined);
            var status=MarketRulesV1.Price(adjusted,side,item,count,out gross,out tax,out delta);
            if (status!=TradeStatus.Ready || !covert || !rule.Inspection) return status;

            // 私货被扣，入港库但无售款。有限额的罚款只入该港公库，不能形成负余额。
            gross=0;
            tax=Math.Min(6,context.Money);
            delta=-tax;
            return status;
        }
    }
}
