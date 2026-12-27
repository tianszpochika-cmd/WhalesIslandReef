using System;
using UnityEngine;
using UnityEngine.UI;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Factions;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;
using static Whalebone.Gameplay.UI.BookStyle;
using static Whalebone.Gameplay.UI.MarketText;

namespace Whalebone.Gameplay.UI
{
    /// <summary>两港的公开禁运与旗号公告。远程查看不提供库存或价格，柜台确认提交原始凭证。</summary>
    internal sealed class CustomsPanel
    {
        private static readonly Color Cream=MenuTheme.Ivory, Gold=MenuTheme.Brass;
        private static readonly Color Ink=new Color32(25,47,53,255), Rust=new Color32(135,51,34,255);
        private static readonly Color Sea=new Color32(22,84,81,255), Slate=new Color32(67,80,72,255);
        private readonly GameObject canvas;
        private readonly Text day,summary,status,deadline,notice,law,supply,alert,hint,actLabel;
        private readonly Text[] rank=new Text[4],role=new Text[4];
        private readonly Button town,cove,act,confirm,cancel,records,previous,next;
        private readonly Text recordTitle;
        private readonly Action<string> input;
        internal bool Visible=>canvas && canvas.activeSelf;

        private static string Ensign(MaritimePower id)=>id switch
        {
            MaritimePower.Anchor=>T("金锚","Anchor"),
            MaritimePower.Gull=>T("海鸟","Gull"),
            MaritimePower.Sun=>T("日轮","Sun"),
            _=>T("海星","Star")
        };

        private Button ButtonAt(Transform parent,string id,string label,float x,float y,float width,float height)
        {
            var button=Key(parent,"Customs"+id,x,y,width,height,()=>input(id));
            button.navigation=new Navigation{mode=Navigation.Mode.None};
            Print(button.transform,"Legend",label,0,0,width-14,height-2,24,Cream,TextAnchor.MiddleCenter);
            return button;
        }

        internal CustomsPanel(Action<string> command)
        {
            input=command;
            canvas=new GameObject("CustomsWindow",typeof(RectTransform),typeof(Canvas),
                typeof(CanvasScaler),typeof(GraphicRaycaster));
            var layer=canvas.GetComponent<Canvas>();
            layer.renderMode=RenderMode.ScreenSpaceOverlay;
            layer.sortingOrder=75;
            var scale=canvas.GetComponent<CanvasScaler>();
            scale.uiScaleMode=CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scale.referenceResolution=new Vector2(1780,1080);
            scale.screenMatchMode=CanvasScaler.ScreenMatchMode.Expand;
            Paper(canvas.transform,"Shade",0,0,6000,4000,new Color32(5,17,25,131));
            var table=Paper(canvas.transform,"Dispatch",0,0,1416,846,new Color32(12,39,51,255));
            Paper(table,"Top",0,420,1416,6,Gold);
            Print(table,"Name",T("港务告示","Port dispatch"),-369,346,560,85,52,Cream);
            day=Print(table,"Day","",-368,276,562,49,24,Gold);
            Paper(table,"Rule",-370,236,562,2,new Color32(96,120,116,255));
            for (int i=0;i<4;i++)
            {
                int y=164-i*130;
                PortEnsign.Attach(table,"Flag"+(i+1),i+1,-583,y,133,86);
                Print(table,"Power"+i,Ensign((MaritimePower)(i+1)),-360,y+16,226,45,30,Cream);
                role[i]=Print(table,"Role"+i,"",-359,y-21,222,36,21,new Color32(154,192,185,255));
                rank[i]=Print(table,"Standing"+i,"",-197,y,211,55,28,Gold,TextAnchor.MiddleRight);
                Paper(table,"Line"+i,-370,y-62,562,1,new Color32(47,82,89,255));
            }
            records=ButtonAt(table,"History","",-180,345,184,57);
            recordTitle=records.GetComponentInChildren<Text>();
            var sheet=Paper(table,"Circular",304,40,728,716,new Color32(244,231,196,255));
            town=ButtonAt(sheet,"Town",HarborChart.SiteName(IslandChart.Town),-164,295,316,60);
            cove=ButtonAt(sheet,"Village",HarborChart.SiteName(IslandChart.Village),164,295,316,60);
            previous=ButtonAt(sheet,"Previous",T("前一条","Previous"),-164,295,316,60);
            next=ButtonAt(sheet,"Next",T("后一条","Next"),164,295,316,60);
            status=Print(sheet,"Treaty","",0,202,646,72,41,Rust);
            summary=Print(sheet,"Authority","",0,146,646,48,25,Ink);
            Paper(sheet,"Hairline",0,112,646,2,new Color32(162,135,87,255));
            notice=Print(sheet,"Notice","",0,61,646,82,27,Ink);
            supply=Print(sheet,"Requisition","",0,-34,646,106,24,Slate);
            deadline=Print(sheet,"Deadline","",0,-117,646,50,24,Rust);
            Paper(sheet,"LedgerLine",0,-155,646,2,new Color32(162,135,87,255));
            law=Print(sheet,"Terms","",0,-222,646,113,25,Ink);
            alert=Print(sheet,"Consequence","",0,-306,646,61,22,Rust);
            hint=Print(table,"DeskHint","",-410,-361,485,88,22,Gold);
            act=ButtonAt(table,"Review","",178,-365,454,64);
            actLabel=act.GetComponentInChildren<Text>();
            confirm=ButtonAt(table,"Confirm",T("确认交货并保存","Confirm and save"),-51,-365,302,64);
            cancel=ButtonAt(table,"Cancel",T("撤销","Cancel"),243,-365,252,64);
            ButtonAt(table,"Close",T("N  收起","N  Close"),547,-365,225,64);
            Hide();
        }

        private static void Mark(Button button,bool chosen)
        {
            var colors=button.colors;
            colors.normalColor=chosen?Sea:new Color32(82,79,68,255);
            button.colors=colors;
        }

        internal void Paint(PortWarrant rule,long now,bool atCounter,int quantity,CustomsOffer offer,
            bool ready,string message)
        {
            bool home=rule.Port==Goods.Town;
            Mark(town,home);
            Mark(cove,!home);
            day.text=T($"第 {rule.Day+1} 天    /    旗号与声望",$"DAY {rule.Day+1}    /    COLOURS & STANDING");
            for (int i=0;i<4;i++)
            {
                var flag=(MaritimePower)(i+1);
                int standing=SaveSystem.Standing(flag);
                role[i].text=flag==rule.Authority?T("本港执旗","In command"):
                    flag==rule.Other?(rule.War?T("交战方","At war"):T("邻港执旗","Other port")):
                    T("未轮值","Off duty");
                rank[i].text=T("声望  ","Standing  ")+standing.ToString("+0;-0;0");
            }
            status.text=rule.Detained?T("货物扣查","Goods detained"):
                rule.Wanted?T("加严巡查","Under watch"):
                rule.War?T("战时禁运","War embargo"):T("停战通商","Open trade");
            status.color=rule.War || rule.Wanted?Rust:Sea;
            string banner=Ensign(rule.Authority);
            summary.text=T($"{banner}执旗     ·     关税减免 {rule.RebateBps/100f:0.##} 个百分点",
                $"{banner} on duty    ·    Duty relief {rule.RebateBps/100f:0.##} pp");
            string goods=Name(rule.Embargo);
            string needed=Name(rule.Supply);
            notice.text=rule.War?
                T($"{goods}暂停买卖    ·    {needed}货价上调 10%\n"+(rule.Inspection?"海关正在查验入港货物。":"海关暂未查验。"),
                    $"{goods} blocked    ·    {needed} prices +10%\n"+(rule.Inspection?"Customs is inspecting cargo.":"No cargo inspections now.")):
                T("各项货物照常通行。天气仍影响报价。","All goods may pass. Weather affects prices.");
            supply.text=rule.Recognized?T("本日补给已记功。声望达到 4 或 8 点时，\n本方港口将降低货物关税。",
                "Supplies credited today. Earn duty relief at\n4 and 8 standing with this flag."):
                T($"战时一次售出至少 2 件{needed}，本旗声望 +4，\n{Ensign(rule.Other)}声望 −1。每日只记一次。",
                    $"In war, sell 2+ {needed.ToLowerInvariant()} at once for +4 here\nand −1 with {Ensign(rule.Other)}. Once per day.");
            long seconds=(rule.ChangeAt-now+49)/WeatherClock.TicksPerSecond;
            deadline.text=rule.Detained?T($"货物通行将在 {(rule.ReleaseAt-now+49)/50} 秒后恢复。",$"Goods held for {(rule.ReleaseAt-now+49)/50} s more."):
                rule.Wanted?T($"加严巡查还剩 {(rule.ClearAt-now+49)/50} 秒。",$"Extra checks for {(rule.ClearAt-now+49)/50} s."):
                T($"下次港令变化    {seconds} 秒",$"Next change    {seconds} s");
            hint.text=T("N / Esc  收起     ·     时间照常推进","N / Esc  Close    ·    Time continues");
            bool reviewing=offer!=null;
            confirm.gameObject.SetActive(reviewing);
            cancel.gameObject.SetActive(reviewing);
            confirm.interactable=reviewing && ready;
            act.gameObject.SetActive(!reviewing && atCounter && rule.War && !rule.Detained);
            act.interactable=quantity>0;
            actLabel.text=T($"查看私下交货    ·    {goods} {quantity} 件",$"Review illicit sale    ·    {quantity} {goods.ToLowerInvariant()}");
            if (reviewing)
            {
                var q=offer.Quote;
                law.text=q.Seized?T($"将扣下 1 件{goods}并收取 {q.Fine} 银币罚金。\n货物扣查 30 秒，本旗声望 −6。",
                    $"Forfeit 1 {goods.ToLowerInvariant()} and pay {q.Fine} silver.\nGoods held 30 s. Standing −6."):
                    T($"私下交 1 件{goods}，可收 {q.Delta} 银币。\n本旗声望 −2。确认后无法撤回。",
                    $"Pass 1 {goods.ToLowerInvariant()} for {q.Delta} silver.\nStanding −2. Final once confirmed.");
            }
            else if (rule.Detained)
                law.text=T("扣查期间不能买卖普通货物。仍可修船、\n买补给和支付船员工资。",
                    "Trade is suspended. Repairs, supplies and\ncrew wages remain available.");
            else if (rule.War)
                law.text=T($"私下交货会降低声望。查获会没收{goods}、\n扣罚最多 6 银币并持续巡查。",
                    $"Illicit sales cost standing. A search takes the\ncargo and up to 6 silver, then adds patrols.");
            else law.text=T("战时两港各有禁运品。靠岸后到条纹棚前\n按 F 查看本港价格。","Wartime restrictions differ by port. Use F at\nthe striped stall for local prices.");
            alert.text=!string.IsNullOrEmpty(message)?message:
                reviewing?T($"工单剩余 {Remaining(offer,now)} 秒。",$"Offer expires in {Remaining(offer,now)} s."):
                !atCounter?T("仅供查阅。须到本港条纹棚前办理。","Read only. Visit the local stall to trade."):
                T("离开本页后，按 F 返回集市。","Close and press F for the market.");
            canvas.SetActive(true);
        }

        private static string DateOf(long tick)
        {
            const int dayTicks=WeatherClock.TicksPerSecond*1200;
            long local=tick%dayTicks+dayTicks/3;
            long day=tick/dayTicks+local/dayTicks+1;
            int minute=(int)((local%dayTicks)*1440/dayTicks);
            return T($"第 {day} 天    {minute/60:00}:{minute%60:00}",$"Day {day}    {minute/60:00}:{minute%60:00}");
        }

        internal void History(int count,int index,PatrolEntry entry,bool reviewing)
        {
            bool show=entry!=null;
            records.gameObject.SetActive(count>0 && !reviewing);
            recordTitle.text=show?T("查看港令","Notices"):T("查验记录","Search log");
            previous.gameObject.SetActive(show);
            next.gameObject.SetActive(show);
            town.gameObject.SetActive(!show);
            cove.gameObject.SetActive(!show);
            if (!show) return;
            act.gameObject.SetActive(false);
            confirm.gameObject.SetActive(false);
            cancel.gameObject.SetActive(false);
            previous.interactable=index>0;
            next.interactable=index+1<count;
            status.text=T($"海上查验   {index+1} / {count}",$"Sea inspection   {index+1} / {count}");
            status.color=Sea;
            summary.text=HarborChart.SiteName(IslandChart.Find(entry.Port))+"    /    "+Ensign(entry.Power);
            notice.text=T($"第 {entry.Passage} 航次   ·   巡船示警\n",$"Voyage {entry.Passage}   ·   Signal received\n")+DateOf(entry.Contact);
            string action=entry.Outcome switch
            {
                PatrolResult.Paid=>T("缴罚放行","Fine paid"),
                PatrolResult.Cleared=>T("货单核准","Papers accepted"),
                PatrolResult.Served=>T("留置期满","Custody served"),
                PatrolResult.Passed=>T("驶离查验区","Left the inspection area"),
                _=>T("巡船收回信号","Signal withdrawn")
            };
            supply.text=action+"\n"+(entry.Decision==0?T("未登检","No search"):DateOf(entry.Decision));
            deadline.text=entry.Pieces==0?T("未扣货，未缴罚金。","No goods seized or fine paid."):
                T($"查扣 {Name(entry.Cargo)} × {entry.Pieces}     ·     罚金 {entry.Fine} 银币",
                    $"Seized {Name(entry.Cargo)} × {entry.Pieces}     ·     Fine {entry.Fine} silver");
            law.text=T("结束时间\n","Closed\n")+DateOf(entry.End);
            alert.text=T("此页只显示本船已结束的巡查。","Only completed inspections are shown.");
            for(int i=0;i<4;i++)
                role[i].text=(int)entry.Power==i+1?T("当时执旗","At inspection"):T("当前声望","Standing now");
        }

        private static long Remaining(CustomsOffer offer,long tick)=>Math.Max(0,(offer.Quote.Expires-tick+49)/50);
        internal void Hide()=>canvas.SetActive(false);
        internal void Dispose()=>UnityEngine.Object.Destroy(canvas);
    }
}
