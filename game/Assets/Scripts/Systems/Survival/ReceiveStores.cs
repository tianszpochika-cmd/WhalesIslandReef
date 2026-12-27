using System;
using System.Collections.Generic;
using Whalebone.Systems.Economy;

namespace Whalebone.Systems.Survival
{
    internal sealed partial class SupplyState
    {
        // 独立的持久化来源号，不加入可由面板、模型或免费采集调用的动作枚举。
        private const SupplyAction BoughtWater = (SupplyAction)101, BoughtFood = (SupplyAction)102;
        internal int Deliveries { get; private set; }
        internal static bool Paid(SupplyAction action) => action == BoughtWater || action == BoughtFood;
        internal static ProvisionKind Kind(SupplyAction action) => action == BoughtWater ? ProvisionKind.Water :
            action == BoughtFood ? ProvisionKind.Food : throw new InvalidOperationException("未知入仓记录");

        internal int Space(ProvisionKind kind) => kind == ProvisionKind.Water ? SupplyRules.WaterMax - Water + WaterDebt :
            kind == ProvisionKind.Food ? SupplyRules.FoodMax - Food + FoodDebt : 0;

        internal void Receive(string order, ProvisionKind kind, int units)
        {
            if (!Market.ValidId(order) || receipts.ContainsKey(order) || units <= 0 || units > Space(kind))
                throw new InvalidOperationException("补给订单重复或容器容量不足");
            int served;
            if (kind == ProvisionKind.Water)
            {
                served = Math.Min(WaterDebt, units);
                WaterDebt -= served;
                Water += units - served;
            }
            else if (kind == ProvisionKind.Food)
            {
                served = Math.Min(FoodDebt, units);
                FoodDebt -= served;
                Food += units - served;
            }
            else throw new InvalidOperationException("未知补给");
            var row = new SupplyEntry(Tick, order, kind == ProvisionKind.Water ? BoughtWater : BoughtFood, units);
            History.Add(row);
            receipts.Add(order, row);
            Deliveries = checked(Deliveries + 1);
        }

        internal bool MatchDelivery(TradeReceipt receipt, ref int cursor)
        {
            while (cursor < History.Count)
            {
                var row = History[cursor++];
                if (!Paid(row.Action)) continue;
                return row.Id == receipt.OrderId && row.Tick == receipt.Tick &&
                    receipt.Quote.Units == row.Amount && ProvisionRulesV1.Identify(receipt.Quote.ItemId, out var kind) &&
                    kind == Kind(row.Action);
            }
            return false;
        }
    }
}
