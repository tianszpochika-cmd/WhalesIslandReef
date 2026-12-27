using System;
using System.Collections.Generic;

namespace Whalebone.Systems.Navigation
{
    /// <summary>实船单个改装位。只解析船型、已登记的升级字典和船坞准入，不结算价格或修改资产。</summary>
    public static class RefitRules
    {
        private const string HullKey = "hull", CanvasKey = "sail", RacksKey = "cargoRacks";

        private static bool Live(string type) => type == FishingBoat.FishingType || type == FishingBoat.SloopType;

        internal static HullDesign Design(string type, TrialRefit option)
        {
            if (!Live(type)) throw new InvalidOperationException("该船型未开放实船改装或装载");
            var design = HullDesign.Find(type) ?? throw new InvalidOperationException("缺少实船参数");
            if (!HullSurvey.Allows(design, option)) throw new InvalidOperationException("实船改装与船型不符");
            return design;
        }

        /// <summary>改装后的可用格数。质量限额不随货架变化。</summary>
        public static int Slots(string type, TrialRefit option) => HullSurvey.SlotCount(Design(type, option), option);

        /// <summary>自动泵每物理秒最多移除的积水，单位千克。</summary>
        public static int Pump(string type, TrialRefit option) =>
            HullSurvey.PumpCapacity(Design(type, option).MaxHull, option);

        /// <summary>含改装增益的有效受风面积，单位平方米。</summary>
        public static double SailArea(string type, TrialRefit option) =>
            HullSurvey.EffectiveSailArea(Design(type, option), option);

        /// <summary>安装或拆除一件。替换需要先拆除，资格复核不代表资产已变更。</summary>
        public static YardStatus Plan(YardVisit visit, HullSurvey current, TrialRefit target, out HullSurvey after)
        {
            after = null;
            if (current == null || !Live(current.Design.Id)) return YardStatus.Invalid;
            if (target != TrialRefit.None)
            {
                var status = ShipyardPlan.Refit(visit, current, target, out var plan);
                after = plan?.After;
                return status;
            }

            var check = ShipyardPlan.CheckVisit(visit, current);
            if (check != YardStatus.Ready) return check;
            if (current.Breached || current.Refit == TrialRefit.None) return YardStatus.RefitUnavailable;
            if (visit.Slots > current.Design.CargoSlots) return YardStatus.CargoSlots;
            // 同一船体、吃水与泊位，拆除不改变货物、耐久和船员。
            after = new HullSurvey(current.Design, current.Hull, current.CargoKg, 0, current.Side);
            return YardStatus.Ready;
        }

        // 旧档允许没有某键，也允许保留未启用的零值键。非零值必须能唯一解释。
        internal static TrialRefit Decode(string type, IDictionary<string, int> upgrades)
        {
            if (upgrades == null) throw new InvalidOperationException("缺少改装清单");
            var result = TrialRefit.None;
            foreach (var pair in upgrades)
            {
                if (pair.Value == 0) continue;
                if (pair.Value != 1 || result != TrialRefit.None)
                    throw new InvalidOperationException("改装级别超界或同时安装多件");
                result = pair.Key switch
                {
                    HullKey => TrialRefit.BilgePump,
                    CanvasKey => TrialRefit.Sailcloth,
                    RacksKey => TrialRefit.CargoRacks,
                    _ => throw new InvalidOperationException("未知改装")
                };
            }
            Design(type, result);
            return result;
        }

        // 仅构造候选字典。调用者另行核验 Plan、报价、凭证及新旧船型。
        internal static Dictionary<string, int> With(string type, IDictionary<string, int> upgrades, TrialRefit option)
        {
            Decode(type, upgrades);
            Design(type, option);
            var result = new Dictionary<string, int>(upgrades, StringComparer.Ordinal);
            if (option == TrialRefit.BilgePump || result.ContainsKey(HullKey))
                result[HullKey] = option == TrialRefit.BilgePump ? 1 : 0;
            if (option == TrialRefit.Sailcloth || result.ContainsKey(CanvasKey))
                result[CanvasKey] = option == TrialRefit.Sailcloth ? 1 : 0;
            if (option == TrialRefit.CargoRacks) result[RacksKey] = 1;
            else result.Remove(RacksKey);
            return result;
        }
    }
}
