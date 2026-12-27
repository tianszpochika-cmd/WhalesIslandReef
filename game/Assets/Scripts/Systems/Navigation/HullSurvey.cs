using System;

namespace Whalebone.Systems.Navigation
{
    /// <summary>同型试验暂设一处改装位。泵、帆、货架的效果互不叠加。</summary>
    public enum TrialRefit { None, BilgePump, Sailcloth, CargoRacks }

    /// <summary>仅给后续槽位系统的观察结果，不自动丢弃货物或改变船员。</summary>
    public enum DeckExposure { Secure, Sliding, OverboardRisk, Submerged }

    /// <summary>试航船况。单位为千克与游戏秒，调用不会修改旧实例或当前存档。</summary>
    public sealed class HullSurvey
    {
        /// <summary>这次检查所依据的船体规格。</summary>
        public HullDesign Design { get; }
        /// <summary>本次检查剩余耐久。</summary>
        public int Hull { get; }
        /// <summary>已装载的货物总重，不含积水。</summary>
        public int CargoKg { get; }
        /// <summary>尚未排出的积水质量。</summary>
        public int FloodKg { get; }
        /// <summary>进水偏侧，−1 左舷、0 中线、+1 右舷。</summary>
        public int Side { get; }
        /// <summary>本次检查的一处改装。实船另由宿主在加载后绑定。</summary>
        public TrialRefit Refit { get; }
        /// <summary>安装货架后可用的总货位，载重上限不变。</summary>
        public int Slots => SlotCount(Design, Refit);
        /// <summary>考虑帆布试装后的有效受风面积。</summary>
        public double SailArea => EffectiveSailArea(Design, Refit);
        /// <summary>按载货和进水量估计的静态吃水，米。</summary>
        public double Draft => Design.EmptyDraft + (CargoKg + FloodKg) / Design.WaterMassPerMetre;
        /// <summary>剩余干舷耗尽对应的积水总质量，向上取整至千克。</summary>
        public int FloodLimitKg => checked((int)Math.Ceiling(Design.Freeboard * Design.WaterMassPerMetre) - CargoKg);
        /// <summary>按试算载重耗尽干舷即判沉没。仅停止本次试航，原世界无任何后果。</summary>
        public bool Sunk => FloodKg >= FloodLimitKg;
        /// <summary>耐久严格低于一半才按破漏试算。</summary>
        public bool Breached => Hull * 2 < Design.MaxHull;

        /// <summary>仅接受清单内船型，拒绝越界耐久、载重和积水。</summary>
        public HullSurvey(HullDesign design, int hull, int cargoKg = 0, int floodKg = 0,
            int side = 0, TrialRefit refit = TrialRefit.None)
        {
            Design = design ?? throw new ArgumentNullException(nameof(design));
            if (hull < 0 || hull > design.MaxHull) throw new ArgumentOutOfRangeException(nameof(hull));
            if (cargoKg < 0 || cargoKg > design.CargoLimitKg) throw new ArgumentOutOfRangeException(nameof(cargoKg));
            if (side < -1 || side > 1) throw new ArgumentOutOfRangeException(nameof(side));
            if (!Allows(design, refit)) throw new ArgumentOutOfRangeException(nameof(refit));
            Hull = hull;
            CargoKg = cargoKg;
            if (floodKg < 0 || floodKg > FloodLimitKg) throw new ArgumentOutOfRangeException(nameof(floodKg));
            FloodKg = floodKg;
            Side = side;
            Refit = refit;
        }

        internal static int SlotCount(HullDesign design, TrialRefit refit) =>
            design.CargoSlots + (refit == TrialRefit.CargoRacks ? design.CargoSlots / 10 : 0);

        internal static double EffectiveSailArea(HullDesign design, TrialRefit refit) =>
            design.SailArea * (refit == TrialRefit.Sailcloth ? 1.08 : 1);

        internal static int PumpCapacity(int maximum, TrialRefit refit) =>
            refit == TrialRefit.BilgePump ? Math.Max(1, maximum / 8) : 0;

        internal static bool Allows(HullDesign design, TrialRefit refit) =>
            refit == TrialRefit.None || refit == TrialRefit.BilgePump ||
            design.Id != "small_fishing" && (refit == TrialRefit.Sailcloth || refit == TrialRefit.CargoRacks);

        /// <summary>沿指定舷侧模拟一次正数损伤，不减少真实耐久。</summary>
        public HullSurvey Damage(int points, int side)
        {
            if (points <= 0) throw new ArgumentOutOfRangeException(nameof(points));
            if (side < -1 || side > 1) throw new ArgumentOutOfRangeException(nameof(side));
            if (Sunk) return this;
            return new HullSurvey(Design, Math.Max(0, Hull - points), CargoKg, FloodKg, side, Refit);
        }

        /// <summary>低于一半耐久才持续进水。固定破损下任意分段推进都得到同一结果。</summary>
        public HullSurvey AdvanceFlood(int seconds) => AdvanceFlood(seconds, false);

        // 临时补漏会阻断入水，已装自动泵仍在原来的整秒节拍上排水。
        internal HullSurvey AdvanceFlood(int seconds, bool patched)
        {
            if (seconds < 0) throw new ArgumentOutOfRangeException(nameof(seconds));
            if (Sunk || seconds == 0) return this;
            int leak = patched ? 0 : Math.Max(0, Design.MaxHull - Hull * 2);
            int pump = PumpCapacity(Design.MaxHull, Refit);
            long next = FloodKg + (long)(leak - pump) * seconds;
            int water = (int)Math.Max(0L, Math.Min(FloodLimitKg, next));
            return new HullSurvey(Design, Hull, CargoKg, water, Side, Refit);
        }

        /// <summary>在原物理横摇之外独立计算偏舷积水的附加倾角，不突破原渔船快照的 ±30° 范围。</summary>
        public double Heel(double roll)
        {
            if (!(Math.Abs(roll) <= 30)) throw new ArgumentOutOfRangeException(nameof(roll));
            return roll + 60.0 * Side * FloodKg / FloodLimitKg;
        }

        /// <summary>按绝对倾角给出滑动与落海风险提示，正好到阈值仍按较低风险计算。</summary>
        public DeckExposure Exposure(double roll)
        {
            double angle = Math.Abs(Heel(roll));
            if (Sunk) return DeckExposure.Submerged;
            if (angle > 45) return DeckExposure.OverboardRisk;
            return angle > 25 ? DeckExposure.Sliding : DeckExposure.Secure;
        }
    }
}
