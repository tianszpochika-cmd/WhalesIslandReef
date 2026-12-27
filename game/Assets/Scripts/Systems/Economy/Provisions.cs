using System;
using System.Collections.Generic;

namespace Whalebone.Systems.Economy
{
    /// <summary>船上食水不能作为贸易货物出售。数值标识与原十品分开。</summary>
    public enum ProvisionKind { Water, Food }

    /// <summary>一次已授权的柜台预览。Space 包含先消除当前配给欠额所需的份数。</summary>
    public sealed class ProvisionView
    {
        public string PortId { get; }
        public long Tick { get; }
        public long Day { get; }
        public long Revision { get; }
        public long NextRefreshTick { get; }
        public int Money { get; }
        public int Water { get; }
        public int Food { get; }
        public int WaterDebt { get; }
        public int FoodDebt { get; }
        public int WaterStock { get; }
        public int FoodStock { get; }
        public int WaterLimit { get; }
        public int FoodLimit { get; }
        public int WaterStockLimit => ProvisionRulesV1.Limit(PortId, ProvisionKind.Water);
        public int FoodStockLimit => ProvisionRulesV1.Limit(PortId, ProvisionKind.Food);

        public bool Offers(ProvisionKind kind) => ProvisionRulesV1.Limit(PortId, kind) > 0;
        public int Available(ProvisionKind kind) => kind == ProvisionKind.Water ? WaterStock :
            kind == ProvisionKind.Food ? FoodStock : 0;
        public int Space(ProvisionKind kind) => kind == ProvisionKind.Water ? WaterLimit - Water + WaterDebt :
            kind == ProvisionKind.Food ? FoodLimit - Food + FoodDebt : 0;

        internal ProvisionView(TradeContext context, ProvisionStock counter, int water, int food,
            int waterDebt, int foodDebt, int waterLimit, int foodLimit)
        {
            PortId = context.Port.Id;
            Tick = context.Tick;
            Day = context.Day;
            Revision = context.Revision;
            Money = context.Money;
            Water = water;
            Food = food;
            WaterDebt = waterDebt;
            FoodDebt = foodDebt;
            WaterLimit = waterLimit;
            FoodLimit = foodLimit;
            WaterStock = counter.Available(PortId, ProvisionKind.Water);
            FoodStock = counter.Available(PortId, ProvisionKind.Food);
            long left = 60000 - (Tick % 60000 + 20000) % 60000;
            NextRefreshTick = Tick > long.MaxValue - left ? long.MaxValue : Tick + left;
        }
    }

    /// <summary>仅在当前市场账本内重建的三项柜台余量。商户资金和税款仍在原 TradePort。</summary>
    internal sealed class ProvisionStock
    {
        private int townWater = ProvisionRulesV1.TownWater;
        private int townFood = ProvisionRulesV1.TownFood;
        private int villageWater = ProvisionRulesV1.VillageWater;
        internal int Orders { get; private set; }
        internal bool Same(ProvisionStock other) => other != null && Orders == other.Orders &&
            townWater == other.townWater && townFood == other.townFood && villageWater == other.villageWater;

        internal int Available(string port, ProvisionKind kind)
        {
            if (kind == ProvisionKind.Water)
                return port == Goods.Town ? townWater : port == Goods.Village ? villageWater : 0;
            return port == Goods.Town && kind == ProvisionKind.Food ? townFood : 0;
        }

        internal void Refresh(long days)
        {
            if (days < 0) throw new InvalidOperationException("补给库存日期回退");
            int n = (int)Math.Min(days, 40);
            townWater = Math.Min(ProvisionRulesV1.TownWater, townWater + n * 12);
            townFood = Math.Min(ProvisionRulesV1.TownFood, townFood + n * 6);
            villageWater = Math.Min(ProvisionRulesV1.VillageWater, villageWater + n * 12);
        }

        internal TradePort Deliver(TradePort port, TradeQuote quote)
        {
            if (!ProvisionRulesV1.Identify(quote.ItemId, out var kind) || quote.Units <= 0 ||
                quote.Units > Available(port.Id, kind)) throw new InvalidOperationException("补给库存不符");
            var next = ProvisionRulesV1.Project(port, quote);
            if (kind == ProvisionKind.Food) townFood -= quote.Units;
            else if (port.Id == Goods.Town) townWater -= quote.Units;
            else villageWater -= quote.Units;
            Orders = checked(Orders + 1);
            return next;
        }
    }

    /// <summary>按本地首版规则重新计价。每港最后四分之一库存每份加一，整单税向上取整。</summary>
    internal static class ProvisionRulesV1
    {
        internal const string Source = "provision-v1";
        internal const int TownWater = 40, TownFood = 30, VillageWater = 32;
        internal const string WaterId = "ship_water", FoodId = "ship_food";

        internal static bool Identify(string item, out ProvisionKind kind)
        {
            kind = item == WaterId ? ProvisionKind.Water : ProvisionKind.Food;
            return item == WaterId || item == FoodId;
        }

        internal static int Limit(string port, ProvisionKind kind)
        {
            if (kind == ProvisionKind.Water)
                return port == Goods.Town ? TownWater : port == Goods.Village ? VillageWater : 0;
            return port == Goods.Town && kind == ProvisionKind.Food ? TownFood : 0;
        }

        private static TradeStatus Price(TradeContext context, ProvisionStock source, ProvisionKind kind, int units,
            out long gross, out long tax)
        {
            gross = tax = 0;
            if (kind != ProvisionKind.Water && kind != ProvisionKind.Food || units <= 0 || units > MarketRulesV1.StockLimit)
                return TradeStatus.Invalid;
            if (context?.Port == null || context.Hold == null || !context.Reachable ||
                Limit(context.Port.Id, kind) == 0) return TradeStatus.Unavailable;
            if (context.Tick < 0 || context.Day != MarketRulesV1.DayAt(context.Tick) ||
                context.Day != context.Port.DayCursor) return TradeStatus.InvalidClock;
            if (context.Port.TariffBps < 0 || context.Port.TariffBps > 2500 || context.Money < 0)
                return TradeStatus.InvalidContext;
            int stock = source.Available(context.Port.Id, kind);
            if (units > stock) return TradeStatus.NoStock;
            int basis = kind == ProvisionKind.Food ? 3 : context.Port.Id == Goods.Town ? 1 : 2;
            int threshold = Limit(context.Port.Id, kind) / 4;
            checked
            {
                for (int i = 0; i < units; ++i) gross += basis + (stock - i <= threshold ? 1 : 0);
                tax = (gross * context.Port.TariffBps + 9999) / 10000;
            }
            return context.Money >= gross + tax ? TradeStatus.Ready : TradeStatus.Unaffordable;
        }

        internal static TradeResult Quote(TradeContext context, ProvisionStock counter, ProvisionKind kind, int units)
        {
            var status = Price(context, counter, kind, units, out long gross, out long tax);
            if (status != TradeStatus.Ready) return new TradeResult(status);
            if (context.Tick > long.MaxValue - TradeQuote.LifetimeTicks) return new TradeResult(TradeStatus.Overflow);
            return new TradeResult(TradeStatus.Ready, new TradeQuote(context, TradeSide.Provision,
                kind == ProvisionKind.Water ? WaterId : FoodId, units, gross, tax, checked(-gross - tax)));
        }

        internal static TradeStatus Prepare(TradeContext c, ProvisionStock counter, string id, TradeQuote q,
            out TradePost post)
        {
            post = null;
            if (!Market.ValidId(id) || q == null || q.Side != TradeSide.Provision || !Identify(q.ItemId, out var kind))
                return TradeStatus.Invalid;
            if (c == null || c.WorldId != q.WorldId || c.PlayerId != q.PlayerId ||
                c.Port?.Id != q.PortId || c.Hold?.ShipId != q.ShipId || !c.Reachable) return TradeStatus.Unavailable;
            if (c.Previous != null) return TradeStatus.Conflict;
            if (c.Tick < q.Issued || q.Issued < 0) return TradeStatus.InvalidClock;
            if (c.Tick >= q.Expires) return TradeStatus.Expired;
            if (c.Revision != q.Revision || MarketRulesV1.DayAt(q.Issued) != c.Day) return TradeStatus.Stale;
            var status = Price(c, counter, kind, q.Units, out long gross, out long tax);
            if (status != TradeStatus.Ready) return status;
            if (q.Gross != gross || q.Tax != tax || q.Delta != -gross - tax) return TradeStatus.Mismatch;
            if (!c.Hold.TryGetUsage(out int slots, out int kg)) return TradeStatus.InvalidContext;
            var next = Project(c.Port, q);
            post = new TradePost(new TradeReceipt(id, q, c.Tick), checked((int)(c.Money + q.Delta)), next.Cash,
                next.Treasury, counter.Available(c.Port.Id, kind) - q.Units, null, slots, kg, c.Hold.Hull);
            return TradeStatus.Ready;
        }

        internal static TradePort Project(TradePort port, TradeQuote q)
        {
            var unchanged = new Dictionary<string, int>();
            foreach (var pair in port.Stock) unchanged.Add(pair.Key, pair.Value);
            return new TradePort(port.Id, checked(port.Cash + q.Gross), checked(port.Treasury + q.Tax),
                port.TariffBps, port.EventBps, port.DayCursor, unchanged);
        }
    }
}
