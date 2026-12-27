using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Whalebone.Systems.Combat;
using Whalebone.Systems.Save;
using static Whalebone.Gameplay.UI.BookStyle;
using static Whalebone.Gameplay.UI.MarketText;

namespace Whalebone.Gameplay.UI
{
    /// <summary>仅投影当前已提交的交锋与柜台状态。命令由次一物理步复核。</summary>
    internal sealed class EngagementPanel
    {
        private readonly GameObject canvas;
        private readonly RectTransform page;
        private readonly Dictionary<string,Button> buttons=new();
        private readonly Dictionary<string,Text> words=new();
        private readonly Text title, header, reading, body, notes, alert;
        private readonly RectTransform bar;
        private readonly Color cream=MenuTheme.Ivory, gold=MenuTheme.Brass;
        private readonly Color sea=new Color32(132,215,195,255);
        private readonly Action<string> choose;
        internal bool Visible=>canvas && canvas.activeSelf;
        internal EngagementPanel(Action<string> input)
        {
            choose=input;
            canvas=new GameObject("Engagement",typeof(RectTransform),typeof(Canvas),
                typeof(CanvasScaler),typeof(GraphicRaycaster));
            var layer=canvas.GetComponent<Canvas>();
            layer.renderMode=RenderMode.ScreenSpaceOverlay;
            layer.sortingOrder=76;
            var scaler=canvas.GetComponent<CanvasScaler>();
            scaler.uiScaleMode=CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution=new Vector2(1780,1080);
            scaler.screenMatchMode=CanvasScaler.ScreenMatchMode.Expand;
            page=Paper(canvas.transform,"Watch",0,0,674,912,new Color32(12,32,42,247));
            page.anchorMin=page.anchorMax=new Vector2(1,.5f);
            page.anchoredPosition=new Vector2(-377,0);
            Paper(page,"Flag",0,451,674,10,new Color32(166,61,39,255));
            Paper(page,"Rule",0,286,592,2,gold);
            header=Print(page,"Signal","",0,393,590,40,23,gold);
            title=Print(page,"Name","",0,336,590,68,44,cream);
            reading=Print(page,"Range","",0,229,590,91,28,sea);
            body=Print(page,"Station","",0,124,590,106,25,cream);
            notes=Print(page,"Choices","",0,-223,590,100,23,cream);
            alert=Print(page,"Return","",0,-339,590,64,22,gold);
            var track=Paper(page,"Rail",0,48,590,6,new Color32(60,86,87,255));
            bar=Paper(track,"Level",0,0,590,6,sea);
            bar.anchorMin=bar.anchorMax=bar.pivot=new Vector2(0,.5f);
            Add("Close",0,-403,590);
            Add("Post",0,2,590);
            Add("Order",0,-69,590);
            Add("Confirm",0,-140,590);
            Add("Port",-151,2,288); Add("Starboard",151,2,288);
            Add("Solid",-201,-67,188); Add("Chain",0,-67,188); Add("Grape",201,-67,188);
            Add("Fire",-151,-136,288); Add("Unload",151,-136,288);
            Add("Board",-201,-289,188); Add("Retreat",0,-289,188); Add("Yield",201,-289,188);
            Add("Take",-151,-67,288); Add("Release",151,-67,288);
            Add("Back",-151,-136,288); Add("Give",151,-136,288);
            Add("Steady",0,-67,590);
            canvas.SetActive(false);
        }

        private void Add(string id,int x,int y,int w)
        {
            var b=Key(page,"Sea"+id,x,y,w,55,()=>choose(id));
            buttons.Add(id,b);
            words.Add(id,Print(b.transform,"Label","",0,0,w-14,50,24,cream,TextAnchor.MiddleCenter));
            b.navigation=new Navigation{mode=Navigation.Mode.None};
        }

        private readonly HashSet<string> showing=new();
        private void Show(string id,string label,bool enabled=true,bool emphasis=false)
        {
            showing.Add(id);
            var b=buttons[id];
            b.interactable=enabled;
            words[id].text=label;
            words[id].color=!enabled ? new Color32(157,173,171,255) : emphasis?gold:cream;
            var colors=b.colors;
            colors.normalColor=emphasis ? new Color32(125,58,36,255) : new Color32(24,74,82,255);
            b.colors=colors;
        }

        internal void Hide()=>canvas.SetActive(false);
        internal void Dispose()=>UnityEngine.Object.Destroy(canvas);
        internal void Display(SaveSystem.SavedSeaHost host,int side,OutfitOffer offer,bool purchase,
            bool give,bool canConfirm,bool canPost,string message)
        {
            showing.Clear();
            Show("Close",T("V   收起    ·    Esc   返回","V    Close    ·    Esc    Return"));
            bar.localScale=new Vector3(0,1,1);
            alert.text=message;
            var sight=host.Read();
            if (sight!=null) Engage(host,sight,side,give,canConfirm);
            else Prepare(host,offer,purchase,canConfirm,canPost);
            foreach(var pair in buttons)
                if (pair.Value.gameObject.activeSelf!=showing.Contains(pair.Key))
                    pair.Value.gameObject.SetActive(!pair.Value.gameObject.activeSelf);
            canvas.SetActive(true);
        }

        private void Prepare(SaveSystem.SavedSeaHost h,OutfitOffer offer,bool purchase,bool canConfirm,bool canPost)
        {
            header.text=T("原港    /    船上整备","HOME PORT    /    OUTFIT");
            title.text=h.Equipped?T("火炮与值岗","Guns & duty"):T("海上戒备","Sea watch");
            reading.text=h.Equipped?T($"实心弹  {h.Solid}      链弹  {h.Chain}      霰弹  {h.Grape}",
                $"Round  {h.Solid}       Chain  {h.Chain}       Grape  {h.Grape}"):
                h.UnknownLoad?T("旧炮位记录待核对","Old armament record"):
                T("本船未配备火炮","No battery fitted");
            body.text=h.Equipped?
                T($"炮手    {h.Gunner??"空岗"}\n停船下锚后可从甲板调派。换岗立即保存。",
                  $"Gunner    {h.Gunner??"None"}\nChange duty at anchor. Saves immediately."):
                T("单桅船可在原港条纹棚前安装一对舷炮。\n随炮配发 4 枚实心弹、2 枚链弹和 2 枚霰弹。",
                  "Fit a pair of guns at the striped stall in town.\nIncludes 4 round, 2 chain and 2 grape shot.");
            if (h.Equipped&&!purchase)
                Show("Post",h.Gunner==null?T("调甲板水手任炮手","Post a deckhand"):T("炮手返回甲板岗位","Stand down gunner"),canPost);
            if (offer!=null)
            {
                string label=offer.Installed?T("补足弹药","Restock"):T("安装两门舷炮","Fit two guns");
                Show("Order",purchase?T("撤销工单","Cancel order"):offer.Fee==0?T("弹舱已满","Magazine full"):
                    label+T($"    ·    {offer.Fee} 银币",$"    ·    {offer.Fee} silver"),purchase||offer.Available);
                if (purchase) Show("Confirm",T($"支付 {offer.Fee} 银币并保存",$"Pay {offer.Fee} silver and save"),canConfirm,true);
                notes.text=purchase?T($"现有 {offer.Funds} 银币，支付后余 {offer.Funds-offer.Fee} 银币。\n成交即保存。可按 Esc 放弃。",
                    $"Purse  {offer.Funds}   ·   After payment  {offer.Funds-offer.Fee}\nSaves on payment. Esc to cancel."):
                    T($"现有 {offer.Funds} 银币。成交后重新登船。\n弹药另计重量，专舱补弹每枚 2 银币。",
                    $"Purse  {offer.Funds} silver. Reboard after fitting.\nShot adds weight. Resupply costs 2 per round.");
            }
            else notes.text=T("原港正东约 110 米有红旗船出没。转舵绕行，\n或在遭遇时按 V 应对。渔船可撤退或交货。",
                "A red pennant patrols 110 m east of town.\nSail around, break off or give up cargo.");
        }

        private static string Shot(Ammunition kind)=>kind switch
        {
            Ammunition.Solid=>T("实心弹","Round"),
            Ammunition.Chain=>T("链弹","Chain"),
            Ammunition.Grape=>T("霰弹","Grape"),
            _=>T("空膛","Empty")
        };

        private void Engage(SaveSystem.SavedSeaHost h,BattleView v,int side,bool give,bool canConfirm)
        {
            bool open=!h.Waiting;
            header.text=T("海上交锋    /    时间仍在推进","ACTION STATIONS    /    LIVE");
            title.text=v.EnemySurrendered?T("对方已降旗","Colours struck"):
                v.Boarding?T("短兵相接","Boarding"):T("红旗单桅船","Red pennant");
            reading.text=v.Visible?
                T($"相距 {v.Distance:F1} 米    相对方位 {v.Bearing:+0;-0;0}°\n我方船体 {GameState.CurrentShip.Hull}    敌船 {h.EnemyHull}",
                  $"{v.Distance:F1} m    Relative bearing {v.Bearing:+0;-0;0}°\nHull   ours {GameState.CurrentShip.Hull}     theirs {h.EnemyHull}"):
                T("已失去视线","Contact lost");
            if (v.EnemySurrendered)
            {
                bar.localScale=new Vector3(v.OfferTicks/250f,1,1);
                body.text=T($"还有 {v.OfferTicks/50f:F1} 秒答复。逾时自动放行。\n货舱可接收 {h.PrizeRoom} 件朗姆酒。",
                    $"{v.OfferTicks/50f:F1} s to answer. Silence grants passage.\nRoom for {h.PrizeRoom} rum.");
                Show("Take",T("收降并接货","Take prize"),open&&h.SafePrize,true);
                Show("Release",T("放行","Let pass"),open);
                notes.text=h.SafePrize?T("战利品单独记账，不计为现金收入。","Prize cargo has no recorded cost."):
                    T("船舱进水，无法安全接货。","Too much water to carry a prize.");
                return;
            }
            if (give)
            {
                body.text=T($"交出货物 {h.Ransom} 件，结束本次遭遇。\n决定即刻写入航次，无法撤回。",
                    $"Forfeit {h.Ransom} items to end this encounter.\nThe decision saves immediately.");
                Show("Back",T("继续应战","Keep fighting"));
                Show("Give",T($"交出 {h.Ransom} 件货物",$"Give {h.Ransom} items"),open&&canConfirm,true);
                notes.text=T("取消可回到炮位。此时对方仍可能开火。","The other ship may still fire.");
                return;
            }
            if (v.Boarding)
            {
                body.text=T($"第 {v.Round} 轮    我方 {v.PlayerWins}    对方 {v.EnemyWins}\n等候时机，听令稳住队形。",
                    $"Round {v.Round}    Us {v.PlayerWins}    Them {v.EnemyWins}\nHold the line when signalled.");
                bar.localScale=new Vector3(v.RoundTick/150f,1,1);
                Show("Steady",v.CanSteady?T("稳住队形！","Hold the line!"):T("等待时机","Stand by"),open&&v.CanSteady,true);
            }
            else if (v.Slots.Count>=2)
            {
                var a=v.Slots[side];
                bool empty=a.Round==Ammunition.Empty;
                string condition=a.Status switch
                {
                    Verdict.OutOfArc=>T("舷角不合","Out of arc"),
                    Verdict.Obstructed=>T("射界受阻","Obstructed"),
                    Verdict.TooFar=>T("超出射程","Too far"),
                    Verdict.Vacant=>T("炮位无人","Unstaffed"),
                    Verdict.Accepted=>T($"瞄准 {a.Score}  ·  5 起命中",$"Aim {a.Score}  ·  hit at 5"),
                    _=>T("暂不可射击","Hold fire")
                };
                string progress=empty?"":a.Ready?T("已就绪","Ready"):$"{100*a.Progress/Math.Max(1,a.Required)}%";
                body.text=(h.Gunner??T("无炮手","No gunner"))+"    /    "+condition+"\n"+
                    Shot(a.Round)+"   "+progress+T("     ·     装弹时切换值岗","     ·     Loading assigns crew");
                bar.localScale=new Vector3((float)a.Progress/Math.Max(1,a.Required),1,1);
                Show("Port",T("左舷","Port"),open,side==0);
                Show("Starboard",T("右舷","Starboard"),open,side==1);
                bool load=empty&&open&&h.Gunner!=null;
                Show("Solid",T("实心弹 ","Round ")+v.Solid,load&&v.Solid>0);
                Show("Chain",T("链弹 ","Chain ")+v.Chain,load&&v.Chain>0);
                Show("Grape",T("霰弹 ","Grape ")+v.Grape,load&&v.Grape>0);
                Show("Fire",T("开火","Fire"),open&&a.CanFire,true);
                Show("Unload",T("卸弹","Unload"),open&&!empty);
            }
            else
            {
                body.text=T("本船没有可用的炮位。\n拉开距离，或贴近后尝试接舷。",
                    "No working guns.\nOpen the distance or close to board.");
            }
            notes.text=v.Retreating || !v.Visible?
                T($"撤离时收起本页，起锚驶离。保持脱离视线\n或距离超过 300 米共 5 秒。已坚持 {v.EscapeTicks/50f:F1} 秒。",
                  $"Close this panel and sail clear for 5 s.\nOut of sight or over 300 m    {v.EscapeTicks/50f:F1} s"):
                v.Boarding?T("接舷时停止装填。先赢两轮或对方无人应战即胜。","Loading pauses. Win two rounds or leave the other side with no fighters."):
                T($"舷距 {v.Gap:F1} 米    相对速度 {v.RelativeSpeed:F1} 米/秒\n接舷需间隙 ≤ 3 米且相对速度 ≤ 1，维持 1 秒。",
                  $"Gap {v.Gap:F1} m    Closing speed {v.RelativeSpeed:F1} m/s\nBoard within 3 m at ≤ 1 m/s for 1 s.");
            Show("Board",T("接舷","Board"),open&&v.CanBoard);
            Show("Retreat",T("撤退","Break off"),open&&!v.Retreating);
            Show("Yield",T("交货求和","Yield"),open);
        }
    }
}
