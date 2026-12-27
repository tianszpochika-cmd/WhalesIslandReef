using System;
using UnityEngine;
using UnityEngine.UI;
using Whalebone.Systems.Save;
using static Whalebone.Gameplay.UI.BookStyle;
using static Whalebone.Gameplay.UI.MarketText;

namespace Whalebone.Gameplay.UI
{
    /// <summary>登检信号、清单与二次确认。时间继续流逝，面板没有数量或价格输入。</summary>
    internal sealed class BoardingNotice
    {
        private readonly GameObject canvas;
        private readonly Text title,agency,signal,goods,terms,note;
        private readonly Button pay,serve,documents,confirm,cancel;
        private readonly PortEnsign[] colors=new PortEnsign[4];
        private readonly Action<string> receive;
        private readonly Color ink=new Color32(27,51,56,255),red=new Color32(136,50,32,255);
        private readonly RectTransform meter;
        internal bool Visible=>canvas && canvas.activeSelf;

        internal BoardingNotice(Action<string> action)
        {
            receive=action;
            canvas=new GameObject("PatrolNotice",typeof(RectTransform),typeof(Canvas),
                typeof(CanvasScaler),typeof(GraphicRaycaster));
            var layer=canvas.GetComponent<Canvas>();
            layer.renderMode=RenderMode.ScreenSpaceOverlay;
            layer.sortingOrder=76;
            var scale=canvas.GetComponent<CanvasScaler>();
            scale.uiScaleMode=CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scale.referenceResolution=new Vector2(1780,1080);
            scale.screenMatchMode=CanvasScaler.ScreenMatchMode.Expand;
            var page=Paper(canvas.transform,"Orders",0,0,670,856,new Color32(11,39,51,251));
            page.anchorMin=page.anchorMax=new Vector2(1,.5f);
            page.anchoredPosition=new Vector2(-379,0);
            Paper(page,"Binding",0,423,670,10,MenuTheme.Brass);
            for(int i=0;i<4;i++) colors[i]=PortEnsign.Attach(page,"PatrolFlag"+i,i+1,-213,327,158,103);
            agency=Print(page,"PatrolPort","",91,363,383,45,23,MenuTheme.Brass);
            title=Print(page,"PatrolTitle","",91,309,385,61,40,MenuTheme.Ivory);
            var chart=Paper(page,"Declaration",0,48,594,390,new Color32(243,232,201,255));
            signal=Print(chart,"PatrolSignal","",0,137,530,82,26,ink);
            Paper(chart,"Rule",0,82,530,2,new Color32(159,141,100,255));
            goods=Print(chart,"PatrolCargo","",0,35,530,65,28,red);
            terms=Print(chart,"PatrolTerms","",0,-73,530,129,24,ink);
            var line=Paper(chart,"Base",0,-164,530,8,new Color32(199,187,151,255));
            meter=Paper(line,"Progress",0,0,530,8,new Color32(26,104,93,255));
            meter.anchorMin=meter.anchorMax=meter.pivot=new Vector2(0,.5f);
            pay=Option(page,"Pay",-152,290,T("缴罚放行","Pay fine"));
            serve=Option(page,"Wait",152,290,T("接受留置","Serve time"));
            documents=Option(page,"Papers",0,594,T("出示货单","Present manifest"));
            confirm=Option(page,"Confirm",-152,290,T("确认并保存","Confirm and save"));
            cancel=Option(page,"Cancel",152,290,T("返回选择","Back"));
            note=Print(page,"PatrolAdvice","",0,-285,588,78,22,MenuTheme.Brass,TextAnchor.MiddleCenter);
            var exit=Key(page,"PatrolClose",0,-362,594,58,()=>receive("Close"));
            Print(exit.transform,"Caption",T("N   收起   ·   Esc   返回","N   Close   ·   Esc   Return"),0,0,563,45,23,
                MenuTheme.Ivory,TextAnchor.MiddleCenter);
            Hide();
        }

        private Button Option(Transform parent,string id,float x,float w,string text)
        {
            var b=Key(parent,"Patrol"+id,x,-201,w,65,()=>receive(id));
            b.navigation=new Navigation{mode=Navigation.Mode.None};
            Print(b.transform,"Caption",text,0,0,w-12,55,24,MenuTheme.Ivory,TextAnchor.MiddleCenter);
            return b;
        }

        internal void Draw(SaveSystem.PatrolHost duty,long tick,PatrolReply choice,bool armed,string feedback)
        {
            for(int i=0;i<4;i++) colors[i].gameObject.SetActive(i+1==(int)duty.Flag);
            agency.text=HarborChart.SiteName(Whalebone.Systems.Navigation.IslandChart.Find(duty.Port))+
                T("    /    港防","    /    WATCH");
            bool hold=duty.Held;
            bool checkedIn=duty.MayBoard;
            bool review=choice!=PatrolReply.None;
            bool clean=duty.Pieces==0;
            title.text=hold?T("船上留置","Under guard"):review?T("核对处置","Review"):
                checkedIn?T("登船查验","Inspection"):T("巡船示警","Patrol signal");
            int money=GameState.CurrentPlayer.Money;
            signal.text=T($"巡船距离   {duty.Range:F1} 米\n船长现有   {money} 银币",
                $"Patrol distance    {duty.Range:F1} m\nPurse    {money} silver");
            string item=Name(duty.Restricted);
            goods.text=hold?T($"已扣下 {item}  ×  {duty.Pieces}",$"Seized    {item}  ×  {duty.Pieces}"):
                clean?T("未发现禁运货物","No embargoed cargo"):
                T($"禁运品    {item}  ×  {duty.Pieces}",$"Prohibited    {item}  ×  {duty.Pieces}");
            long remaining=Math.Max(0,duty.ReleaseAt-tick);
            meter.localScale=new Vector3(hold?Mathf.Clamp01(1-remaining/1500f):
                checkedIn?1:Mathf.Clamp01((25-(float)duty.Range)/7.2f),1,1);
            if (hold)
                terms.text=T($"还有 {remaining/50f:F1} 秒解除留置。\n船只保持锚泊，暂不能操船或放艇。\n可用 F5 保存，重开后继续计时。",
                    $"{remaining/50f:F1} s until release.\nHelm and tender are locked at anchor.\nF5 saves the remaining time.");
            else if (duty.Delegated)
                terms.text=T("收起本页，按 G 收回舵权。\n减速并抛锚，等巡船靠近。","Close this page and press G to retake\nthe helm. Slow down and drop anchor.");
            else if (!checkedIn)
                terms.text=duty.Stopped?
                    T("本船已停稳。等巡船靠近并下锚后，\n再出示货单。","You are anchored. Wait until the\npatrol draws near and anchors."):
                    T("收起本页并减速。速度不超过每秒\n0.75 米时按空格抛锚，再按 N。","Close this page and slow to 0.75 m/s.\nPress Space to anchor, then N.");
            else if (clean)
                terms.text=T("双方已停稳。出示货单后放行，\n不扣银币或货物。","Both vessels are anchored.\nShow the manifest for free passage.");
            else if (review)
                terms.text=choice==PatrolReply.Pay?
                    T($"交出全部{item}，缴罚 {duty.Fine} 银币。\n余款 {money-duty.Fine} 银币，即时放行。\n本旗声望 −6。决定立即保存。",
                        $"Surrender all {item.ToLowerInvariant()} and pay {duty.Fine}.\nKeep {money-duty.Fine} silver. Leave at once.\nStanding −6. Saves immediately."):
                    T($"交出全部{item}，留置 30 秒。\n不扣银币，留置时不能离船。\n本旗声望 −6。决定立即保存。",
                        $"Surrender all {item.ToLowerInvariant()}. Stay aboard\nfor 30 s, with no fine.\nStanding −6. Saves immediately.");
            else terms.text=T($"须交出全部{item}。可缴 {duty.Fine} 银币\n立即放行，或在船上留置 30 秒。\n两种处置均降低本旗声望 6 点。",
                $"Give up all {item.ToLowerInvariant()}. Pay {duty.Fine} silver to\nleave now or stay under guard for 30 s.\nEither choice costs 6 standing.");
            bool offer=checkedIn && !review && !clean;
            pay.gameObject.SetActive(offer);
            pay.interactable=duty.CanPay;
            serve.gameObject.SetActive(offer);
            documents.gameObject.SetActive(checkedIn && clean);
            confirm.gameObject.SetActive(checkedIn && review);
            cancel.gameObject.SetActive(checkedIn && review);
            confirm.interactable=armed;
            note.text=!string.IsNullOrEmpty(feedback)?feedback:
                hold?T("等候期间仍可暂停，关闭本页不解除留置。","Closing this page does not end custody."):
                offer && !duty.CanPay?T("银币不足，可选择留置。","Insufficient silver. Serve time instead."):
                T("时间继续推进    ·    确认前可以返回","Time continues    ·    Back out before confirming");
            canvas.SetActive(true);
        }

        internal void Dispose() { if (canvas) UnityEngine.Object.Destroy(canvas); }
        internal void Hide()=>canvas.SetActive(false);
    }
}
