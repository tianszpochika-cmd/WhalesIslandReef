using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Whalebone.Systems.Navigation;

namespace Whalebone.Systems.Economy
{
    /// <summary>物理系统已裁定的非现金船货变化。入账与读档重放共用同一套数量和生命周期校验。</summary>
    internal sealed class HullPosting
    {
        internal const string Source = "hull-v1";
        internal string Id { get; }
        internal string Kind { get; }
        internal string Owner { get; }
        internal string ShipId { get; }
        internal string ShipTypeId { get; }
        internal string PassageId { get; }
        internal int PassageNumber { get; }
        internal long PostingSequence { get; }
        internal int ThroughSequence { get; }
        internal long Revision { get; }
        internal long Tick { get; }
        internal int HullBefore { get; }
        internal int HullAfter { get; }
        internal string RecoveredFrom { get; }
        internal IReadOnlyDictionary<string, int> CargoBefore { get; }
        internal IReadOnlyDictionary<string, int> CargoAfter { get; }
        internal IReadOnlyDictionary<string, int> LostCargo { get; }

        internal HullPosting(MarketBook book, string owner, string ship, string type,
            string passageId, int passageNumber, long tick, string id, string kind, string recoveredFrom,
            int before, IDictionary<string, int> manifest, int after, IDictionary<string, int> goods)
        {
            if (book == null || !Market.ValidId(id) || book.FindHull(id) != null || book.Find(id) != null || book.HasRefit(id) ||
                book.Yard?.ConfirmationId == id || string.IsNullOrWhiteSpace(owner) || string.IsNullOrWhiteSpace(ship) ||
                passageNumber < 1 || !Market.ValidId(passageId) || tick < 0 || tick == long.MaxValue ||
                type != (book.Yard?.ToType ?? YardReceipt.Original) || manifest == null || goods == null)
                throw new InvalidOperationException("船损归属、确认编号或时刻无效");
            var design = HullDesign.Find(type) ?? throw new InvalidOperationException("未登记的船型");
            long day = MarketRulesV1.DayAt(tick);
            if (day < book.Day || before < 0 || before > design.MaxHull || after < 0 || after > before ||
                book.AwaitingTow != (kind == "tow") || (kind == "salvage") != (recoveredFrom != null))
                throw new InvalidOperationException("船损次序、耐久或打捞来源不允许");
            var old = new Dictionary<string, int>(manifest, StringComparer.Ordinal);
            var next = new Dictionary<string, int>(goods, StringComparer.Ordinal);
            int slots = RefitRules.Slots(type, book.Fitted);
            VesselLoading.CheckMass(old, slots, null, type, book.Fitted);
            VesselLoading.CheckMass(next, slots, null, type, book.Fitted);
            var lost = new Dictionary<string, int>(StringComparer.Ordinal);
            var expected = new Dictionary<string, int>(old, StringComparer.Ordinal);
            switch (kind)
            {
                case "impact":
                case "broadside":
                    if (after >= before) throw new InvalidOperationException("撞击必须有实际耐久损失");
                    break;
                case "overboard":
                    foreach (var pair in old)
                    {
                        next.TryGetValue(pair.Key, out int now);
                        if (pair.Value == now) continue;
                        if (pair.Value - now != 1 || lost.Count != 0)
                            throw new InvalidOperationException("只允许一种货物落海一件");
                        lost.Add(pair.Key, 1);
                        if (now == 0) expected.Remove(pair.Key);
                        else expected[pair.Key] = now;
                    }
                    if (lost.Count != 1 || after != before)
                        throw new InvalidOperationException("落货数量或耐久不符");
                    break;
                case "wreck":
                    if (after != 0) throw new InvalidOperationException("沉船须失去全部耐久");
                    expected.Clear();
                    foreach (var pair in old) lost.Add(pair.Key, pair.Value);
                    break;
                case "tow":
                    if (before != 0 || old.Count != 0)
                        throw new InvalidOperationException("拖救不应有残留耐久或货物");
                    break;
                case "salvage":
                    var source = book.FindHull(recoveredFrom);
                    if (after != before || source == null || source.LostCargo.Count == 0 ||
                        source.Owner != owner || source.ShipId != ship || source.ShipTypeId != type ||
                        source.Tick > tick || book.Recovered(recoveredFrom))
                        throw new InvalidOperationException("没有同船可回收的原货");
                    foreach (var pair in source.LostCargo)
                    {
                        expected.TryGetValue(pair.Key, out int n);
                        expected[pair.Key] = checked(n + pair.Value);
                    }
                    break;
                default: throw new InvalidOperationException("未知船货事件");
            }
            if (!Equal(expected, next)) throw new InvalidOperationException("船货变更与裁决不符");
            Id = id;
            Kind = kind;
            Owner = owner;
            ShipId = ship;
            ShipTypeId = type;
            PassageId = passageId;
            PassageNumber = passageNumber;
            PostingSequence = checked(book.PostingCount + 1);
            ThroughSequence = book.Count;
            Revision = checked(PostingSequence + day);
            Tick = tick;
            HullBefore = before;
            HullAfter = after;
            RecoveredFrom = recoveredFrom;
            CargoBefore = new ReadOnlyDictionary<string, int>(old);
            CargoAfter = new ReadOnlyDictionary<string, int>(next);
            LostCargo = new ReadOnlyDictionary<string, int>(lost);
        }

        private static bool Equal(IReadOnlyDictionary<string,int> left, IReadOnlyDictionary<string,int> right)
        {
            if (left.Count != right.Count) return false;
            foreach (var pair in left)
                if (!right.TryGetValue(pair.Key, out int value) || pair.Value != value) return false;
            return true;
        }

        internal bool Same(HullPosting other) => other != null && Id == other.Id && Kind == other.Kind &&
            Owner == other.Owner && ShipId == other.ShipId && ShipTypeId == other.ShipTypeId &&
            PassageId == other.PassageId && PassageNumber == other.PassageNumber && Tick == other.Tick &&
            PostingSequence == other.PostingSequence && ThroughSequence == other.ThroughSequence &&
            Revision == other.Revision && HullBefore == other.HullBefore && HullAfter == other.HullAfter &&
            RecoveredFrom == other.RecoveredFrom && Equal(CargoBefore, other.CargoBefore) &&
            Equal(CargoAfter, other.CargoAfter);
    }
}
