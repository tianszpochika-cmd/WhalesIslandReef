using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Whalebone.Systems.Navigation;

namespace Whalebone.Systems.Economy
{
    internal enum SeaTrade { Outfit, Restock, Fire, Surrender, Prize, Release, Escape, Defeat }

    /// <summary>单场交锋的资产一侧。只消耗已命令发射的弹药，命中与否由战斗系统裁决。</summary>
    internal sealed class SeaReceipt
    {
        internal const string Source = "sea-v1";
        internal const int OutfitFee = 120;
        internal const int SolidLimit = 4, ChainLimit = 2, GrapeLimit = 2;
        internal const int BatterySize = 2;
        private const int RefillPerUnit = 2;
        private const int OpponentRum = 12;

        internal string Id { get; }
        internal string Owner { get; }
        internal string ShipId { get; }
        internal string ShipTypeId { get; }
        internal string PassageId { get; }
        internal int PassageNumber { get; }
        internal int ThroughSequence { get; }
        internal long PostingSequence { get; }
        internal long Revision { get; }
        internal long Tick { get; }
        internal string BattleId { get; }
        internal SeaTrade Kind { get; }
        internal bool AtPort => Kind == SeaTrade.Outfit || Kind == SeaTrade.Restock;
        internal int Charge { get; }
        internal int MoneyBefore { get; }
        internal int MoneyAfter { get; }
        internal int GunsBefore { get; }
        internal int GunsAfter { get; }
        internal int SolidAfter { get; }
        internal int ChainAfter { get; }
        internal int GrapeAfter { get; }
        internal int SolidSpent { get; }
        internal int ChainSpent { get; }
        internal int GrapeSpent { get; }
        internal IReadOnlyDictionary<string,int> CargoBefore { get; }
        internal IReadOnlyDictionary<string,int> CargoAfter { get; }
        internal IReadOnlyDictionary<string,int> Transferred { get; }

        internal static int RestockFee(int solid, int chain, int grape)
        {
            if (solid < 0 || solid > SolidLimit || chain < 0 || chain > ChainLimit || grape < 0 || grape > GrapeLimit)
                throw new ArgumentOutOfRangeException(nameof(solid), "专用舱余量越界");
            return RefillPerUnit * (SolidLimit + ChainLimit + GrapeLimit - solid - chain - grape);
        }

        /// <summary>只按一般货物件数分配，不动补给、专用舱或船员。按序先选出四分之一，再检查每一件。</summary>
        internal static Dictionary<string,int> Transfer(SeaTrade kind, string type, TrialRefit fitted,
            IDictionary<string,int> cargo)
        {
            if (cargo == null || (int)kind < 0 || kind > SeaTrade.Defeat)
                throw new ArgumentException("战果或清单无效");
            int slots = RefitRules.Slots(type, fitted);
            VesselLoading.CheckMass(cargo, slots, null, type, fitted);
            var result = new Dictionary<string,int>(cargo, StringComparer.Ordinal);
            bool incoming = kind == SeaTrade.Prize;
            if (!incoming && kind != SeaTrade.Surrender && kind != SeaTrade.Defeat) return result;

            // A07-14 第一版对手只带十二件朗姆酒。无货或对手已满仍可出具零件收据。
            var opponent = new Dictionary<string,int>(StringComparer.Ordinal) { ["rum"] = OpponentRum };
            var source = incoming ? opponent : result;
            var receiver = incoming ? result : opponent;
            string receiveType = incoming ? type : YardReceipt.Replacement;
            var option = incoming ? fitted : TrialRefit.None;
            var receiverDesign = HullDesign.Find(receiveType);
            var room = VesselLoading.Describe("prize_hold", RefitRules.Slots(receiveType, option),
                receiverDesign.MaxHull, receiverDesign.MaxHull, receiver, receiveType, option);
            if (!room.TryGetUsage(out int used, out int kg))
                throw new InvalidOperationException("无法核验交货容量");
            int count = 0;
            foreach (int n in source.Values) count = checked(count + n);
            int left = (count + 3) / 4;
            var keys = new List<string>(source.Keys);
            keys.Sort(StringComparer.Ordinal);
            foreach (string key in keys)
            {
                if (left == 0) break;
                var item = MarketRulesV1.Data[key];
                int chosen = Math.Min(left, source[key]);
                left -= chosen;
                int take = Math.Min(chosen, Math.Min((room.MaxSlots-used) / item.Slots,
                    (room.MaxKilograms-kg) / item.Kilograms));
                if (take <= 0) continue;
                receiver.TryGetValue(key, out int previous);
                receiver[key] = checked(previous + take);
                used += item.Slots * take;
                kg += item.Kilograms * take;
                if (source[key] == take) source.Remove(key);
                else source[key] -= take;
            }
            VesselLoading.CheckMass(result, slots, null, type, fitted);
            VesselLoading.CheckMass(opponent, RefitRules.Slots(YardReceipt.Replacement, TrialRefit.None),
                null, YardReceipt.Replacement);
            return result;
        }

        internal SeaReceipt(MarketBook book, string owner, string ship, string type, string passage,
            int number, long tick, string id, SeaTrade kind, string battle, int solid, int chain, int grape,
            int money, IDictionary<string,int> cargo, IDictionary<string,int> proposed)
        {
            if (book == null || book.AwaitingTow || !Market.ValidId(id) || book.HasSea(id) ||
                book.Find(id) != null || book.FindHull(id) != null || book.HasRefit(id) ||
                book.Yard?.ConfirmationId == id || string.IsNullOrWhiteSpace(owner) || string.IsNullOrWhiteSpace(ship) ||
                type != (book.Yard?.ToType ?? YardReceipt.Original) || !Market.ValidId(passage) ||
                number < 1 || tick < 0 || tick == long.MaxValue || money < 0 || proposed == null)
                throw new InvalidOperationException("海上流水的归属、时间或编号无效");
            long day = MarketRulesV1.DayAt(tick);
            Kind = kind;
            if (day < book.Day || (AtPort ? battle != null :
                battle != passage + "_sea" || !Market.ValidId(battle) || book.SeaClosed(battle)))
                throw new InvalidOperationException("战局已结束或不属于本航次");
            if (kind != SeaTrade.Fire && (solid != 0 || chain != 0 || grape != 0))
                throw new InvalidOperationException("非发射动作不能耗弹");

            GunsBefore = GunsAfter = book.Guns;
            SolidAfter = book.Solid;
            ChainAfter = book.Chain;
            GrapeAfter = book.Grape;
            switch (kind)
            {
                case SeaTrade.Outfit:
                case SeaTrade.Restock:
                    bool outfit = kind == SeaTrade.Outfit;
                    if (type != YardReceipt.Replacement || book.Guns != (outfit ? 0 : BatterySize))
                        throw new InvalidOperationException("须由已授权的单桅船安装或补充");
                    Charge = outfit ? OutfitFee : RestockFee(book.Solid, book.Chain, book.Grape);
                    if (Charge <= 0 || money < Charge)
                        throw new InvalidOperationException("弹药已满或银币不足");
                    GunsAfter = BatterySize;
                    SolidAfter = SolidLimit;
                    ChainAfter = ChainLimit;
                    GrapeAfter = GrapeLimit;
                    break;
                case SeaTrade.Fire:
                    if (type != YardReceipt.Replacement || book.Guns != BatterySize ||
                        solid < 0 || solid > book.Solid || chain < 0 || chain > book.Chain ||
                        grape < 0 || grape > book.Grape || solid + chain + grape != 1)
                        throw new InvalidOperationException("弹种或发射数量不符");
                    SolidAfter -= solid;
                    ChainAfter -= chain;
                    GrapeAfter -= grape;
                    break;
                case SeaTrade.Surrender:
                case SeaTrade.Defeat:
                case SeaTrade.Prize:
                case SeaTrade.Release:
                case SeaTrade.Escape:
                    break;
                default:
                    throw new InvalidOperationException("未知战斗过账");
            }
            var result = Transfer(kind, type, book.Fitted, cargo);
            if (!SameItems(result, proposed))
                throw new InvalidOperationException("战果与双方货舱不符");
            var moved = new Dictionary<string,int>(StringComparer.Ordinal);
            bool incoming = kind == SeaTrade.Prize;
            foreach (var item in incoming ? result : cargo)
            {
                (incoming ? cargo : result).TryGetValue(item.Key, out int prior);
                if (item.Value > prior) moved.Add(item.Key, item.Value - prior);
            }
            CargoBefore = new ReadOnlyDictionary<string,int>(new Dictionary<string,int>(cargo, StringComparer.Ordinal));
            CargoAfter = new ReadOnlyDictionary<string,int>(result);
            Transferred = new ReadOnlyDictionary<string,int>(moved);
            Id = id;
            Owner = owner;
            ShipId = ship;
            ShipTypeId = type;
            PassageId = passage;
            PassageNumber = number;
            Tick = tick;
            BattleId = battle;
            PostingSequence = checked(book.PostingCount + 1);
            ThroughSequence = book.Count;
            Revision = checked(PostingSequence + day);
            MoneyBefore = money;
            MoneyAfter = money - Charge;
            SolidSpent = solid;
            ChainSpent = chain;
            GrapeSpent = grape;
        }

        internal static bool SameItems(IReadOnlyDictionary<string,int> expected, IDictionary<string,int> actual)
        {
            if (actual == null || actual.Count != expected.Count) return false;
            foreach (var pair in expected)
                if (!actual.TryGetValue(pair.Key, out int n) || n != pair.Value) return false;
            return true;
        }

        private static bool SameManifest(IReadOnlyDictionary<string,int> a, IReadOnlyDictionary<string,int> b)
        {
            if (a.Count != b.Count) return false;
            foreach (var pair in a)
                if (!b.TryGetValue(pair.Key, out int n) || n != pair.Value) return false;
            return true;
        }

        internal bool Same(SeaReceipt other) => other != null && Id == other.Id && Owner == other.Owner &&
            ShipId == other.ShipId && ShipTypeId == other.ShipTypeId && PassageId == other.PassageId &&
            PassageNumber == other.PassageNumber && ThroughSequence == other.ThroughSequence &&
            PostingSequence == other.PostingSequence && Revision == other.Revision && Tick == other.Tick &&
            Kind == other.Kind && BattleId == other.BattleId && MoneyBefore == other.MoneyBefore &&
            MoneyAfter == other.MoneyAfter && GunsAfter == other.GunsAfter &&
            SolidSpent == other.SolidSpent && ChainSpent == other.ChainSpent && GrapeSpent == other.GrapeSpent &&
            SolidAfter == other.SolidAfter && ChainAfter == other.ChainAfter && GrapeAfter == other.GrapeAfter &&
            SameManifest(CargoBefore, other.CargoBefore) &&
            SameManifest(CargoAfter, other.CargoAfter);
    }
}
