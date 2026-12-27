using System.Linq;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Navigation;
using static Whalebone.Gameplay.UI.SupplyText;

namespace Whalebone.Gameplay.UI
{
    /// <summary>只展示按采购批次核定的已售收益。未知成本不显示为零。</summary>
    internal static class PassageText
    {
        private static string Signed(long? n) => n?.ToString("+0;-0;0") ?? T("成本不全","Unknown cost");

        internal static string Failure(PassageStatus s) => s switch
        {
            PassageStatus.NoProfit => T("扣除应付工资后，利润不足以分配。","Too little profit left after wages."),
            PassageStatus.InsufficientFunds => T("银币不足。可先出售货物，再次核对。","Not enough silver. Sell cargo and review again."),
            PassageStatus.MissingCost => T("部分已售货物没有成本记录，只能核算工资。","Some costs are unknown. Only wages can be calculated."),
            PassageStatus.NoCrew => T("空名册航次只可按工资零额结清。","Choose wages to close an empty roster at zero."),
            PassageStatus.MissingCrew => T("出发人员未到齐。保留欠薪，仍可航行和保存。","A hand is missing. Pay stays due. You can still sail and save."),
            PassageStatus.MissingReturn or PassageStatus.NotReturned or PassageStatus.Unchanged =>
                T("请在本港停妥并上岸。","Moor at your home port and go ashore."),
            PassageStatus.ReviewAgain or PassageStatus.RosterChanged or PassageStatus.Conflict =>
                T("名册或账目已改变。请重新核对。","Records changed. Review again."),
            _ => T("记录未能核实，请重新载入。","Could not verify the record. Reload the save.")
        };

        private static string PayName(PayChoice choice) => choice switch
        {
            PayChoice.Wages => T("只付工资","Wages only"),
            PayChoice.Share => T("分红 20%","Share 20%"),
            PayChoice.Reward => T("犒赏 40%","Reward 40%"),
            _ => T("拒付工资","Withhold pay")
        };

        internal static void Draw(LogbookPanel book, string where, PassageReport report, int index,
            PayrollPreview quote, bool review, string message)
        {
            bool history = index < report.Closed.Count;
            var line = history ? report.Closed[index] : report.Current ?? report.BeforeRegistration;
            var home = IslandChart.Find(line.HomePort);
            string title = home == null ? T("登记前的收支","Earlier trade") :
                T($"第 {index+1} 航次", $"Voyage {index+1}") + "    ·    " +
                (history ? T("已封账","Closed") : report.Phase == PassagePhase.Preparing ?
                T("整备","In port") : line.ReturnTick.HasValue ? T("返港","Returned") : T("在航","At sea"));
            book.Begin(LogbookPanel.Page.Trade, where, title, index > 0, history);
            book.Row(0,T("期初银币","Opening silver"),line.CashBefore);
            book.Row(1,T("含税采购","Purchases incl. tax"),line.Purchases);
            book.Row(2,T("税后销售","Sales after tax"),line.Sales);
            book.Row(3,T("已售已知成本","Known cost sold"),line.CostOfKnownSales);
            book.Row(4,T("维修费 / 补给费","Repairs / Supplies"),line.Repairs+"    /    "+line.ProvisionSpend);
            book.Row(5,T("已含税款","Tax included"),line.TaxesIncluded);
            book.Row(6,T("余货已知成本","Known cost in hold"),line.RemainingCost);
            book.Row(7,T("贸易盈亏","Trading result"), Signed(line.TradeResult));
            book.Row(8,T("账面银币","Silver on hand"),line.CashAfter);
            var pay = line.Payment ?? quote;
            book.Footer(T("银币净变动   ","Cash movement   ")+Signed(line.CashChange),
                line.SeizedUnits>0 ? T(
                    $"查扣 {line.SeizedUnits} 件，罚金 {line.Fines} 银币，未计入税款。\n军械 {line.SeaSpend} · 收降 {line.PrizeUnits} · 交出 {line.SurrenderedUnits} 件。",
                    $"Seized {line.SeizedUnits} · Fine {line.Fines} silver outside duty\nGuns {line.SeaSpend} · Prize {line.PrizeUnits} · Given {line.SurrenderedUnits}") :
                line.SeaSpend>0 || line.PrizeUnits>0 || line.SurrenderedUnits>0 ? T(
                    $"军械 {line.SeaSpend} · 改装 {line.RefitSpend} · 换船 {line.YardSpend} 银币。\n收降 {line.PrizeUnits} · 交出 {line.SurrenderedUnits} · 落海 {line.LostUnits} · 打捞 {line.SalvagedUnits} 件。",
                    $"Guns {line.SeaSpend} · Refits {line.RefitSpend} · Trade-in {line.YardSpend}\nPrize {line.PrizeUnits} · Given {line.SurrenderedUnits} · Lost {line.LostUnits} · Recovered {line.SalvagedUnits}") :
                line.RefitSpend>0 ? T(
                    $"改装 {line.RefitSpend} 银币，换船 {line.YardSpend} 银币。\n落海 {line.LostUnits} 件，已知成本 {line.LostCargoCost}。打捞 {line.SalvagedUnits} 件。",
                    $"Refits {line.RefitSpend} · Exchange {line.YardSpend} silver\nLost {line.LostUnits} (cost {line.LostCargoCost}). Recovered {line.SalvagedUnits}.") :
                line.LostUnits>0 ? T(
                    $"落海 {line.LostUnits} 件，已知成本 {line.LostCargoCost}。打捞 {line.SalvagedUnits} 件。换船 {line.YardSpend} 银币。",
                    $"Lost {line.LostUnits} (cost {line.LostCargoCost}). Recovered {line.SalvagedUnits}. Ship exchange {line.YardSpend}.") :
                line.YardSpend > 0 ? T($"换船支出 {line.YardSpend} 银币，计入现金变动，不扣减贸易利润。",
                    $"Ship exchange {line.YardSpend} silver. Cash outflow excluded from trade profit.") :
                T("盈亏按已售批次核算。税已含在收付中，未售货物的成本结转至下一航次。",
                  "Tax is included. Profit uses sold lots only. Unsold costs carry forward."));
            if (pay == null)
            {
                string port = HarborChart.SiteName(home);
                book.Record(home == null ? T("登记本港","Set home port") : T("本港   ","Home   ")+port,
                    T($"成交 {line.Receipts.Count} 笔    ·    在册 {line.CrewIds.Count} 人",
                      $"{line.Receipts.Count} orders    ·    {line.CrewIds.Count} hands"),
                    home == null ?
                    T("在镇村上岸登记，首次登船、签约或查看集市也会登记。之前的成交单独保留。",
                      "Board, hire or visit a market to register the port. Earlier trades stay separate.") :
                    history ? T("旧航次没有工资回执。","No payroll receipt on this older voyage.") :
                    line.ReturnTick.HasValue ? T("上岸后先出售货物，再开账簿结算。","Go ashore. Sell the cargo before closing the voyage.") :
                    T("离开泊区开始计薪。回到本港抛锚并上岸，出售返程货物后再结算。","Pay starts outside the berth. Moor here, go ashore and sell your return cargo before settling."));
                if (home == null)
                    book.Prompt(T("登记会备份原档并保存本次进度。","Registration backs up the save and records progress."),T("登记本港","Register here"));
                else book.Prompt(T("每名船员每开始一天应付 1 银币。未结又出航，停港时间也计入工期。",
                    "1 silver per hand per started day. If you leave unpaid, the stop counts as work."));
                return;
            }

            string Heading() => history ? T("结算回执","Receipt") : review ? T("最后核对","Final review") : T("薪酬试算","Crew pay");
            string delta(float value) => value.ToString("+0.##;-0.##;0");
            string detail = string.Join("\n",pay.Members.Select(x =>
                WatchText.Name(x.Name)+T($"    实得 {x.Total}    士气 {delta(x.MoraleDelta)}    忠诚 {delta(x.LoyaltyDelta)}",
                    $"   {x.Total} paid    Morale {delta(x.MoraleDelta)}    Loyalty {delta(x.LoyaltyDelta)}")));
            if (pay.Status == PassageStatus.MissingCrew)
                detail = T($"离港时的 {pay.MissingCrewCount} 名船员暂未到齐。", $"{pay.MissingCrewCount} original hands are missing.");
            else if (pay.Members.Count == 0 && (history || pay.CanConfirm))
                detail = T("此航次没有受雇船员，以零额封账。","No hired crew this voyage. Closing at zero.");
            string outcome = T("分配后盈亏  ","After crew pay  ")+Signed(line.OperatingBeforeWages-pay.Total);
            book.Record(Heading()+"    ·    "+PayName(pay.Choice),
                T($"{pay.Days} 天    应付 {pay.WagesDue}    工资 {pay.WagesPaid}    奖金 {pay.Bonus}",
                  $"{pay.Days} d    Due {pay.WagesDue}    Wages {pay.WagesPaid}    Bonus {pay.Bonus}"),detail);
            if (!history && !review)
                for (int i=0;i<4;i++) book.Option(i,PayName((PayChoice)i),true,i==(int)pay.Choice);
            string balance = T($"银币 {pay.MoneyBefore} → {pay.MoneyAfter}",$"Silver {pay.MoneyBefore} → {pay.MoneyAfter}");
            if (history)
            {
                book.Record(Heading()+"    ·    "+PayName(pay.Choice),
                    T($"{pay.Days} 天    工资 {pay.WagesPaid}    奖金 {pay.Bonus}    共付 {pay.Total}",
                      $"{pay.Days} d    Wages {pay.WagesPaid}    Bonus {pay.Bonus}    Paid {pay.Total}"),detail);
                book.Prompt(balance+"    ·    "+outcome+"\n"+message);
                return;
            }
            if (!pay.CanConfirm) { book.Prompt(Failure(pay.Status)); return; }
            string warning = pay.Refused ? T("拒付会损害士气和忠诚，船员会记住这次决定。","Withholding pay harms morale and loyalty. The crew will remember.") :
                T("奖金按扣除补给与工资后的正利润计算。","Bonuses use profit after supplies and wages.");
            book.Prompt(balance+"    ·    "+outcome+"\n"+(string.IsNullOrEmpty(message) ? warning : message),
                !review ? T("复核方案","Review") : pay.Refused ? T("确认拒付","Confirm withholding") :
                    T($"确认支付 {pay.Total} 银币",$"Pay {pay.Total} silver"), review);
        }
    }
}
