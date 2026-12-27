using System;

namespace Whalebone.Systems.Navigation
{
    /// <summary>仅表示资格预检，无可写资产或消费权限。</summary>
    public enum YardStatus
    {
        Invalid, Ready, NoAccess, PassageOpen, Flooded, Sunk, SameDesign, RefitUnavailable,
        InvalidManifest, CargoSlots, CargoWeight, Crew, Guns, BerthSize, Shallow
    }

    /// <summary>由泊位所有者、航次与船员系统在同一时刻提供的只读试算条件。</summary>
    public sealed class YardVisit
    {
        /// <summary>试算泊位所属港口。</summary>
        public string Site { get; }
        /// <summary>上层已经核实到港、船长资格与操作距离。</summary>
        public bool Authorized { get; }
        /// <summary>出航未结算时不得更换船员或船体。</summary>
        public bool PassageOpen { get; }
        /// <summary>现有货物占用格数。</summary>
        public int Slots { get; }
        /// <summary>需随船转移的在册船员数。</summary>
        public int Crew { get; }
        /// <summary>需保留的已装火炮数。</summary>
        public int Cannons { get; }
        /// <summary>可用泊位全长，米。</summary>
        public double Length { get; }
        /// <summary>可用泊位宽，米。</summary>
        public double Width { get; }
        /// <summary>已扣安全余量的可用水深，米。</summary>
        public double Depth { get; }

        /// <summary>长度含伸出舵与斜桅。水深为已扣除安全余量的实际可用值，船员不含船长。</summary>
        public YardVisit(string site, bool authorized, bool passageOpen, int occupiedSlots, int crew,
            int cannons, double length, double width, double depth)
        {
            Site = site;
            Authorized = authorized;
            PassageOpen = passageOpen;
            Slots = occupiedSlots;
            Crew = crew;
            Cannons = cannons;
            Length = length;
            Width = width;
            Depth = depth;
        }
    }

    /// <summary>预检查后交给编排层和经济系统试算。不会更换实船、重新登记人员或转移物品。</summary>
    public sealed class ShipyardPlan
    {
        /// <summary>本次检查时所见原船。</summary>
        public HullSurvey Before { get; }
        /// <summary>通过资格检查的候选，不代表已成交。</summary>
        public HullSurvey After { get; }
        /// <summary>换型时为真，同船试装时为假。</summary>
        public bool Exchange => Before.Design != After.Design;

        private ShipyardPlan(HullSurvey before, HullSurvey after)
        {
            Before = before;
            After = after;
        }

        /// <summary>新船按满耐久、无改装试算。旧改装随旧船收回，不重复赋予新船。</summary>
        public static YardStatus Replace(YardVisit visit, HullSurvey current, string targetId, out ShipyardPlan plan)
        {
            plan = null;
            var target = HullDesign.Find(targetId);
            if (target == null) return YardStatus.Invalid;
            var status = CheckVisit(visit, current);
            if (status != YardStatus.Ready) return status;
            if (target == current.Design) return YardStatus.SameDesign;
            if (visit.Slots > target.CargoSlots) return YardStatus.CargoSlots;
            if (current.CargoKg > target.CargoLimitKg) return YardStatus.CargoWeight;
            if (visit.Crew > target.CrewLimit) return YardStatus.Crew;
            if (visit.Cannons > target.CannonLimit) return YardStatus.Guns;
            return Finish(visit, current, new HullSurvey(target, target.MaxHull, current.CargoKg), out plan);
        }

        /// <summary>试验改装只允许一个空位，不出售旧件、不暗中修复船况。</summary>
        public static YardStatus Refit(YardVisit visit, HullSurvey current, TrialRefit option, out ShipyardPlan plan)
        {
            plan = null;
            var status = CheckVisit(visit, current);
            if (status != YardStatus.Ready) return status;
            if (current.Breached || current.Refit != TrialRefit.None ||
                option == TrialRefit.None || !HullSurvey.Allows(current.Design, option)) return YardStatus.RefitUnavailable;
            var next = new HullSurvey(current.Design, current.Hull, current.CargoKg, 0, current.Side, option);
            return Finish(visit, current, next, out plan);
        }

        internal static YardStatus CheckVisit(YardVisit visit, HullSurvey current)
        {
            if (visit == null || current == null ||
                !(visit.Length > 0 && visit.Length < double.PositiveInfinity &&
                  visit.Width > 0 && visit.Width < double.PositiveInfinity &&
                  visit.Depth > 0 && visit.Depth < double.PositiveInfinity)) return YardStatus.Invalid;
            if (!visit.Authorized || visit.Site != IslandChart.Town.Id) return YardStatus.NoAccess;
            if (visit.PassageOpen) return YardStatus.PassageOpen;
            if (current.Sunk) return YardStatus.Sunk;
            if (current.FloodKg != 0) return YardStatus.Flooded;
            if (visit.Slots < 0 || visit.Slots > current.Slots || (visit.Slots == 0) != (current.CargoKg == 0) ||
                visit.Crew < 0 || visit.Crew > current.Design.CrewLimit ||
                visit.Cannons < 0 || visit.Cannons > current.Design.CannonLimit) return YardStatus.InvalidManifest;
            return Fit(visit, current);
        }

        private static YardStatus Fit(YardVisit visit, HullSurvey ship)
        {
            if (visit.Length < ship.Design.OverallLength || visit.Width < ship.Design.Beam) return YardStatus.BerthSize;
            return visit.Depth <= ship.Draft ? YardStatus.Shallow : YardStatus.Ready;
        }

        private static YardStatus Finish(YardVisit visit, HullSurvey before, HullSurvey after, out ShipyardPlan plan)
        {
            var status = Fit(visit, after);
            plan = status == YardStatus.Ready ? new ShipyardPlan(before, after) : null;
            return status;
        }
    }
}
