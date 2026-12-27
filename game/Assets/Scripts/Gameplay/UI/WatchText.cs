using System.Linq;
using Whalebone.Systems.Crew;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Save;
using static Whalebone.Gameplay.UI.SupplyText;

namespace Whalebone.Gameplay.UI
{
    /// <summary>只读名单展示。岗位与连续工时以船员系统实际回报为准。</summary>
    internal static class WatchText
    {
        internal static string Name(string name)
            => Localization.IsEnglish && name == "老水手" ? Localization.Get("crew_sailor") : name;

        private static string Traits(CrewMember person)
            => string.Join("   ·   ", person.TraitIds.Select(id => !Localization.IsEnglish ?
                TraitSeed.Find(id)?.Name : id.Substring("trait_".Length).Replace('_',' ')));

        private static void Member(LogbookPanel book, CrewMember person)
        {
            var stats = person.Stats;
            string Rating(float n) => n.ToString("0.#");
            book.Row(0,T("健康","Health"),Rating(stats.Health));
            book.Row(1,T("疲劳","Fatigue"),Rating(stats.Fatigue));
            book.Row(2,T("士气","Morale"),Rating(stats.Morale));
            book.Row(3,T("忠诚","Loyalty"),Rating(stats.Loyalty));
            book.Row(4,T("航行 / 导航","Sailing / Navigation"),
                Rating(stats.EffectiveSkill(SkillType.Sailing))+"   /   "+Rating(stats.EffectiveSkill(SkillType.Navigation)));
            book.Row(5,T("炮术 / 战斗","Gunnery / Combat"),
                Rating(stats.EffectiveSkill(SkillType.Gunnery))+"   /   "+Rating(stats.EffectiveSkill(SkillType.Combat)));
            book.Row(6,T("木工 / 医术","Carpentry / Medicine"),
                Rating(stats.EffectiveSkill(SkillType.Carpentry))+"   /   "+Rating(stats.EffectiveSkill(SkillType.Medicine)));
            book.Row(7,T("烹饪 / 贸易","Cooking / Trading"),
                Rating(stats.EffectiveSkill(SkillType.Cookery))+"   /   "+Rating(stats.EffectiveSkill(SkillType.Trading)));
            book.Row(8,T("亲近度","Affinity"),Rating(stats.Affinity));
            string role = Localization.IsEnglish ? person.Role : CrewMember.RoleName(person.Role);
            book.Footer(Name(person.DisplayName)+"     ·     "+role, Traits(person));
        }

        private static string Person(string id) =>
            Name(GameState.CrewAgents.FirstOrDefault(x => x.Id == id)?.DisplayName) ?? "—";

        private static string Station(WatchReading station)
        {
            string who = station.Need == WatchNeed.CaptainSteering ? T("船长","Captain") : Person(station.CurrentId);
            if (station.CurrentId == null) return who;
            long minutes = station.ContinuousTicks*60/2500;
            string status = station.Need == WatchNeed.ReliefDue || station.Need == WatchNeed.Unfit ?
                T("   需换班","   Relief due") : "";
            return who+$"    {minutes/60}:{minutes%60:00}"+status;
        }

        internal static void Draw(LogbookPanel book, string where, SaveSystem.SavedWatchHost watch,
            HarborWalker player, HarborCrewPanel crew, int index, string notice)
        {
            int count = GameState.CrewAgents.Count;
            var actor = GameState.CrewAgents[index];
            book.Begin(LogbookPanel.Page.Watch,where,T("船员","Crew")+$"   {index+1} / {count}",index>0,index<count-1);
            Member(book, actor);
            var duties = watch.Readings.Plan();
            bool lookout = watch.Lookout == actor, helm = crew.ConfirmedHelmsman == actor;
            book.Record(T("甲板值更","Deck watch"),
                Name(actor.DisplayName)+"    ·    "+(lookout ? T("瞭望中","On lookout") : helm ?
                    T("掌舵中","At helm") : T("休息中","Resting")),
                T("舵位     ","Helm      ")+Station(duties.Helm)+"\n"+
                T("瞭望     ","Lookout   ")+Station(duties.Lookout)+"\n\n"+
                T("推荐替班   舵位 ","Relief   Helm ")+Person(duties.Helm.SuggestedId)+
                T("    瞭望 ","    Lookout ")+Person(duties.Lookout.SuggestedId));
            book.Option(0,lookout ? T("解除瞭望","Stand down") : T("指派瞭望","Assign lookout"),
                player.Mode!="shore" && !helm);
            book.Option(1,helm ? T("接回船舵","Take back helm") : T("交给此人掌舵","Give helm"),
                player.Steering && !lookout && (helm || crew.ConfirmedHelmsman == null));
            book.Prompt(!string.IsNullOrEmpty(notice) ? notice :
                player.Mode=="shore" ? T("登船后可安排瞭望，亲自上舵后可交舵。","Board to assign a lookout. Take the helm before handing over.") :
                T("四小时一更。无人替班时，过劳的舵手将交还船舵。","A watch lasts four hours. You take over if the helmsman becomes unfit."));
        }

        internal static string Hiring(HiringStatus state) => state switch
        {
            HiringStatus.AlreadyAboard => T("这位船员已经签约。","Already aboard."),
            HiringStatus.Full => T("船上没有空铺位。","All berths are taken."),
            HiringStatus.Away => T("请在贸易镇停靠并上岸。","Moor at the town and go ashore."),
            HiringStatus.Unpaid => T("请先完成上一航次的结算。","Close the previous voyage first."),
            HiringStatus.Signed => T("签约已保存。船员现在列入食水配给。","Signed and saved. This hand now draws rations."),
            HiringStatus.ReviewAgain => T("名册已变动，请重新核对。","Crew changed. Review again."),
            HiringStatus.Ready => T("每名船员每天需要 2 份淡水和 1 份食物。","Each hand needs 2 water and 1 meal daily."),
            _ => T("未能保存签约，名册没有改变。","Contract not saved. Crew unchanged.")
        };

        internal static void Desk(LogbookPanel book, string where, SaveSystem.SavedHiringDesk desk,
            int index, PassageReport report, bool review,string notice)
        {
            var offer = desk.Offer(index);
            book.Begin(LogbookPanel.Page.Hire,where,T("应募者","Applicants")+$"   {index+1} / {desk.Count}",
                index>0,index<desk.Count-1);
            Member(book,offer);
            var status = desk.Check(index,report);
            var ship = GameState.CurrentShip;
            book.Record(T("贸易镇雇佣契约","Town contract"),
                T("船员铺位   ","Berths   ")+$"{ship.CrewIds.Count} / {ship.CrewCapacity}",
                T("签约时不收预付款。下一航次出港后，每开始一天应付 1 银币，返港结清。签约将立即保存。",
                    "No advance. Pay 1 silver for each started day from departure, due on return. Signing saves immediately."));
            book.Prompt(string.IsNullOrEmpty(notice) ? Hiring(status) : notice,
                status != HiringStatus.Ready ? null : (review ? T("确认签约 ","Sign with ") : T("复核契约 ","Review "))+offer.DisplayName,
                review);
        }
    }
}
