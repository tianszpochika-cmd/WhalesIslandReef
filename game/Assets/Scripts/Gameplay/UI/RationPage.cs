using UnityEngine;
using UnityEngine.UI;
using Whalebone.Systems.Survival;
using static Whalebone.Gameplay.UI.BookStyle;
using static Whalebone.Gameplay.UI.SupplyText;

namespace Whalebone.Gameplay.UI
{
    /// <summary>展示已结算的最近三餐。未记账的食材、个人餐食与疾病不作推断。</summary>
    internal sealed class RationPage
    {
        private static readonly Color PaperColor=new Color32(243,232,201,255);
        private static readonly Color Ink=new Color32(27,52,51,255);
        private static readonly Color Faint=new Color32(115,74,32,255);
        private static readonly Color Teal=new Color32(21,83,83,255);
        private static readonly Color Rule=new Color32(179,154,109,255);
        private readonly RectTransform sheet;
        private readonly Text latest, summary, note;
        private readonly Text[,] rows=new Text[3,5];

        private static readonly int[] X={-294,-150,-10,134,291};

        internal RationPage(Transform parent,System.Action reload)
        {
            sheet=Paper(parent,"MealLog",345,-66,790,702,PaperColor);
            Print(sheet,"Title",T("配给记录","Ration log"),-177,293,372,76,34,Ink);
            var refresh=Key(sheet,"UpdateMeals",263,296,200,58,reload);
            Print(refresh.transform,"Label",T("核对记录","Refresh"),0,0,190,54,23,MenuTheme.Ivory,TextAnchor.MiddleCenter);
            latest=Print(sheet,"MealWindow","",0,220,720,69,25,Teal);
            Paper(sheet,"Above",0,174,720,2,Rule);
            string[] headings={T("餐次","Meal"),T("人数","People"),T("鲜食","Fresh"),T("欠粮","Short"),T("报损","Spoiled")};
            for(int j=0;j<5;j++)
            {
                Print(sheet,"MealHeading"+j,headings[j],X[j],137,133,48,22,Faint,TextAnchor.MiddleCenter);
                for(int i=0;i<3;i++)
                    rows[i,j]=Print(sheet,"Meal"+i+"Field"+j,"",X[j],70-i*70,136,60,26,Ink,TextAnchor.MiddleCenter);
            }
            Paper(sheet,"Below",0,-118,720,2,Rule);
            summary=Print(sheet,"MealSummary","",0,-176,718,92,24,Ink);
            note=Print(sheet,"MealNote","",0,-278,718,109,22,Faint);
            sheet.gameObject.SetActive(false);
        }

        internal bool Visible => sheet.gameObject.activeSelf;
        internal void Close() => sheet.gameObject.SetActive(false);

        internal void Show(RationSummary data)
        {
            sheet.gameObject.SetActive(true);
            foreach(var label in rows) label.text="—";
            summary.text="";
            if (data==null)
            {
                latest.text=T("暂时无法核对配给。","Ration history unavailable.");
                note.text=T("请重新打开补给页。若其他窗口已经存档，请先重新载入。",
                    "Reopen stores. If another window saved, reload that voyage first.");
                return;
            }
            if (data.Status!=RationHistoryStatus.Ready)
            {
                latest.text=data.Status==RationHistoryStatus.NoHistory ?
                    T("尚未记载配给。","No ration history on file.") :
                    T("尚未到第一餐。","The first meal has not been served.");
                note.text=data.Pending ? T("下一餐正在结算。","Next meal pending.") :
                    T("完成配给后，这里会列出最近三餐。不推断个人用餐情况。",
                      "Up to three completed meals appear here. Records cover the whole crew.");
                return;
            }
            int count=data.Rounds.Count;
            latest.text=T($"最近 {count} 餐    ·    鲜食 {data.FreshServed} 份    ·    应配 {data.PortionsDue} 份",
                $"Last {count} meals    ·    {data.FreshServed} fresh servings / {data.PortionsDue} due");
            for(int i=0;i<count;i++)
            {
                var round=data.Rounds[count-1-i];
                rows[i,0].text=(data.TotalRounds-i).ToString();
                rows[i,1].text=round.People.ToString();
                rows[i,2].text=round.FreshServed.ToString();
                rows[i,3].text=round.FoodDebt.ToString();
                rows[i,4].text=round.Spoiled.ToString();
            }
            foreach(var label in rows)
            {
                label.resizeTextForBestFit=true;
                label.resizeTextMinSize=16;
                label.resizeTextMaxSize=26;
            }
            summary.text=T($"鲜食够全船分的餐次    {data.FullFreshRounds} / {count}\n另补鲜食 {data.LateFresh} 份    ·    生鲜报损 {data.Spoiled} 份",
                $"Meals with enough fresh servings for all    {data.FullFreshRounds} / {count}\nLate fresh servings   {data.LateFresh}    ·    Spoiled   {data.Spoiled}");
            note.text=data.Pending ?
                T("下一餐正在结算。上表仅列已入账餐次。","Next meal pending. Only settled meals are shown.") :
                T("人数包括船长。欠粮为当时尚欠的份数。鲜食只统计已发放的份数，没有个人记录。",
                  "Counts include the captain. Short is the food debt at that meal. The log tracks the crew as a whole.");
        }
    }
}
