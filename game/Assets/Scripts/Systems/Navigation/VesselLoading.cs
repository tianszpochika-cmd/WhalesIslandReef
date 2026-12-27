using System;
using System.Collections.Generic;
using Whalebone.Systems.Economy;

namespace Whalebone.Systems.Navigation
{
    /// <summary>船舶所有者给出的候选快照。只在事务成功后发布到原有活动船体。</summary>
    internal sealed class VesselLoading
    {
        private readonly FishingBoat vessel;
        private readonly int kilograms;
        internal readonly int Hull;
        internal readonly Dictionary<string, int> Cargo;
        internal readonly VesselSnapshot Snapshot;

        internal VesselLoading(FishingBoat live, TradePost post, IDictionary<string, int> cargo,
            int currentHull, int maximumHull)
        {
            vessel = live;
            var type = RefitRules.Design(live.ShipTypeId, live.Fitted);
            if (live.IsTrial || maximumHull != type.MaxHull)
                throw new InvalidOperationException("当前船体与交易船型不符");
            var trade = post.Receipt.Quote;
            Hull = trade.Side == TradeSide.Repair ? checked(currentHull + trade.Units) : currentHull;
            if (Hull != post.HullAfter || Hull < 0 || Hull > maximumHull)
                throw new InvalidOperationException("修理量与船况不符");
            Cargo = new Dictionary<string, int>(cargo);
            if (post.CargoAfter.HasValue)
            {
                if (post.CargoAfter.Value == 0) Cargo.Remove(trade.ItemId);
                else Cargo[trade.ItemId] = post.CargoAfter.Value;
            }
            kilograms = post.KilogramsAfter;
            var clone = FishingBoat.Restore(live.ExportSnapshot());
            if (!clone.SetCargoMass(kilograms)) throw new InvalidOperationException("舱重超出船型范围");
            Snapshot = clone.ExportSnapshot();
            CheckMass(Cargo, HullSurvey.SlotCount(type, live.Fitted), Snapshot, type.Id, live.Fitted);
        }

        // 破损、落货或打捞后只生成候选装载。仍由同一个发布入口更新实船。
        internal VesselLoading(FishingBoat live,int hull,IDictionary<string,int> cargo)
        {
            var type=RefitRules.Design(live.ShipTypeId, live.Fitted);
            if (live.IsTrial || hull<0 || hull>type.MaxHull) throw new InvalidOperationException("受损船体不符");
            vessel=live;
            Hull=hull;
            Cargo=new Dictionary<string,int>(cargo);
            CheckMass(Cargo, HullSurvey.SlotCount(type, live.Fitted), null, type.Id, live.Fitted);
            foreach (var pair in Cargo)
                kilograms=checked(kilograms+MarketRulesV1.Data[pair.Key].Kilograms*pair.Value);
            var draft=FishingBoat.Restore(live.ExportSnapshot());
            if (!draft.SetCargoMass(kilograms)) throw new InvalidOperationException("船损后重量超限");
            Snapshot=draft.ExportSnapshot();
        }

        internal static TradeHold Describe(string shipId, int slots, int hull, int maxHull,
            IDictionary<string, int> cargo, string shipTypeId = FishingBoat.FishingType,
            TrialRefit refit = TrialRefit.None)
        {
            var type = RefitRules.Design(shipTypeId, refit);
            if (slots != HullSurvey.SlotCount(type, refit) || maxHull != type.MaxHull)
                throw new InvalidOperationException("货舱或耐久与船型不符");
            return new TradeHold(shipId, slots, (int)type.CargoLimitKg, hull, maxHull, cargo);
        }

        internal static void CheckMass(IDictionary<string, int> cargo, int capacity, VesselSnapshot snapshot,
            string shipTypeId = null, TrialRefit refit = TrialRefit.None)
        {
            var type = RefitRules.Design(shipTypeId ?? snapshot?.ShipTypeId ?? FishingBoat.FishingType, refit);
            if (capacity != HullSurvey.SlotCount(type, refit) || snapshot != null && snapshot.ShipTypeId != type.Id)
                throw new InvalidOperationException("货舱、快照与船型不符");
            int total = 0, slots = 0;
            foreach (var pair in cargo)
            {
                if (!MarketRulesV1.Data.TryGetValue(pair.Key, out var good) || pair.Value <= 0)
                    throw new InvalidOperationException("存在不可计重的货物");
                total = checked(total + good.Kilograms * pair.Value);
                slots = checked(slots + good.Slots * pair.Value);
            }
            if (slots > capacity || total > type.CargoLimitKg)
                throw new InvalidOperationException("货物超出船舶装载范围");
            if (snapshot != null && snapshot.CargoMass != total)
                throw new InvalidOperationException("货舱与航行快照的重量不符");
        }

        internal void Publish(ref int hull, ref Dictionary<string, int> cargo)
        {
            // 与候选复用相同的船型及有效域，提交后没有异步等待或回调。
            vessel.PublishCargoMass(kilograms);
            cargo = Cargo;
            hull = Hull;
        }
    }
}
