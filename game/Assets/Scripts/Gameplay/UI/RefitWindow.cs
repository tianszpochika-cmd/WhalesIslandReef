using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;
using static Whalebone.Gameplay.UI.BookStyle;
using static Whalebone.Gameplay.UI.MarketText;

namespace Whalebone.Gameplay.UI
{
    /// <summary>单船单工位。预览与核对分开询价，成交后只由新场景显示实装结果。</summary>
    internal sealed class RefitWindow
    {
        private static readonly Color Ink=new Color32(11,35,43,255);
        private static readonly Color Sea=new Color32(19,56,64,255);
        private static readonly Color Muted=new Color32(179,207,203,255);
        private static readonly Color Pen=new Color32(31,54,52,255);
        private static readonly Color Brass=new Color32(145,83,35,255);
        private static readonly Color Mint=new Color32(137,223,186,255);
        private static readonly Color Red=new Color32(255,170,126,255);
        private static readonly Color Green=new Color32(17,96,79,255);
        private static readonly Color Rule=new Color32(62,94,100,255);
        private static readonly Color Gold=MenuTheme.Brass;
        private static readonly Color Ivory=MenuTheme.Ivory;
        private static readonly TrialRefit[] Items={TrialRefit.BilgePump,TrialRefit.Sailcloth,TrialRefit.CargoRacks};
        private readonly SaveSystem.SavedTradeHost host;
        private readonly Func<long> now;
        private readonly Action exit,installed;
        private readonly RectTransform board;
        private readonly Button[] tabs=new Button[3];
        private readonly Text[] left=new Text[3],right=new Text[3];
        private readonly Text title,ship,part,summary,charge,purse,restriction,step,slot,stock,caption;
        private readonly Button back,review,cancel,pay;
        private readonly WorkshopDrawing diagram;
        private TrialRefit selected;
        private RefitOffer quote;
        private bool checking,submitting;
        private float earliest;
        private long seconds,day;
        internal bool Visible=>board && board.gameObject.activeInHierarchy;

        internal static string Label(TrialRefit item) => item switch
        {
            TrialRefit.BilgePump=>T("舱底泵","Bilge pump"),
            TrialRefit.Sailcloth=>T("加强帆布","Reinforced sail"),
            TrialRefit.CargoRacks=>T("货架","Cargo racks"),
            _=>T("未安装","Empty")
        };

        private static Text TextAt(Transform parent,string id,string label,float x,float y,float width,float height,
            int size,Color ink,TextAnchor anchor=TextAnchor.MiddleLeft)
        {
            var text=Print(parent,id,label,x,y,width,height,size,ink,anchor);
            text.resizeTextForBestFit=true;
            text.resizeTextMaxSize=size;
            text.resizeTextMinSize=22;
            return text;
        }

        private static Button ButtonAt(Transform r,string key,string name,float x,float y,float width,Action action)
        {
            var button=Key(r,key,x,y,width,68,action);
            TextAt(button.transform,key+"Label",name,0,0,width-13,60,26,Ivory,TextAnchor.MiddleCenter);
            return button;
        }

        internal RefitWindow(Transform root,SaveSystem.SavedTradeHost counter,Func<long> tick,Action leave,Action delivered)
        {
            host=counter;
            now=tick;
            exit=leave;
            installed=delivered;
            board=Paper(root,"RefitWorkshop",0,0,1540,930,Ink);
            Paper(board,"Trim",0,463,1540,4,Gold);
            Element(board,"Compass",-682,388,79,79).gameObject.AddComponent<CompassRose>().raycastTarget=false;
            title=TextAt(board,"RefitTitle","",-333,388,584,78,42,Ivory);
            ship=TextAt(board,"RefitShip","",236,388,568,68,26,Gold,TextAnchor.MiddleRight);
            back=ButtonAt(board,"RefitBack",T("返回集市","Market"),634,389,182,exit);
            Paper(board,"Line",0,327,1450,2,Rule);

            var blue=Paper(board,"DrawingPaper",-450,74,550,441,new Color32(237,217,171,255));
            diagram=Element(blue,"RefitDrawing",0,0,492,420).gameObject.AddComponent<WorkshopDrawing>();
            caption=TextAt(board,"RefitCaption","",-450,-187,540,55,25,Gold,TextAnchor.MiddleCenter);
            for(int i=0;i<Items.Length;i++)
            {
                int index=i;
                tabs[i]=ButtonAt(board,"Refit"+Items[i],i==1 ? T("加强帆布","Sailcloth") : Label(Items[i]),-637+187*i,-267,174,()=>Choose(Items[index]));
            }
            slot=TextAt(board,"RefitSlot","",-450,-371,544,108,25,Muted,TextAnchor.MiddleCenter);

            var card=Paper(board,"Joinery",294,74,864,441,new Color32(245,232,198,255));
            part=TextAt(card,"RefitItem","",0,157,785,67,37,Pen);
            summary=TextAt(card,"RefitSummary","",0,88,785,84,25,Brass);
            Paper(card,"Line",0,32,790,2,new Color32(179,143,91,255));
            TextAt(card,"Measures",T("船体参数","Specifications"),-250,-6,280,44,22,Brass);
            TextAt(card,"Before",T("当前","Current"),50,-6,204,44,22,Brass,TextAnchor.MiddleRight);
            TextAt(card,"After",T("完工后","After work"),283,-6,218,44,22,Brass,TextAnchor.MiddleRight);
            var names=new[]{T("自动排水","Auto bailing"),T("有效帆面积","Effective sail area"),T("可用舱格","Cargo slots")};
            for (int i=0;i<3;++i)
            {
                int y=-61-53*i;
                TextAt(card,"Spec"+i,names[i],-250,y,280,50,25,Pen);
                left[i]=TextAt(card,"Before"+i,"",50,y,204,50,26,Pen,TextAnchor.MiddleRight);
                right[i]=TextAt(card,"After"+i,"",283,y,218,50,26,Green,TextAnchor.MiddleRight);
            }
            stock=TextAt(board,"RefitLoad","",294,-185,858,50,24,Muted);
            charge=TextAt(board,"RefitCharge","",41,-245,355,66,34,Gold);
            purse=TextAt(board,"RefitPurse","",451,-245,543,54,25,Ivory,TextAnchor.MiddleRight);
            restriction=TextAt(board,"RefitAdvice","",294,-311,856,72,25,Muted);
            step=TextAt(board,"RefitTime","",29,-392,327,66,24,Mint);
            review=ButtonAt(board,"RefitReview",T("核对工单","Review order"),597,-392,254,Review);
            cancel=ButtonAt(board,"RefitCancel",T("取消","Cancel"),597,-392,254,Cancel);
            pay=ButtonAt(board,"RefitConfirm","",335,-392,239,Accept);
            board.gameObject.SetActive(false);
        }

        internal void Open()
        {
            board.gameObject.SetActive(true);
            board.SetAsLastSibling();
            var equipped=GameState.CurrentShip.Installed;
            Choose(equipped!=TrialRefit.None ? equipped : TrialRefit.BilgePump);
            Focus(back);
        }

        private static void Focus(Button button)
        {
            if (EventSystem.current) EventSystem.current.SetSelectedGameObject(button.gameObject);
        }

        private void Choose(TrialRefit item)
        {
            if (!Visible || checking || submitting) return;
            selected=item;
            var current=GameState.CurrentShip;
            bool large=current.ShipTypeId=="sloop";
            bool removing=selected==current.Installed;
            quote=host.ReviewRefit(removing ? TrialRefit.None : selected,false);
            day=DeliveryOffer.DayAt(now());
            title.text=T("船坞工坊","Shipwright");
            ship.text=(large ? T("单桅纵帆船","Sloop") : T("小渔船","Fishing boat"))+
                T($"    ·    耐久 {current.Hull} / {current.HullMax}",$"    ·    Hull {current.Hull} / {current.HullMax}");
            diagram.Draw(selected);
            caption.text=T("装配图    /    ","Fitting plan    /    ")+Label(item);
            slot.text=T("当前改装    ","Installed    ")+Label(current.Installed)+"\n"+
                (large ? T("一个改装位。换件须先拆除。","One fitting at a time. Remove first to replace.") :
                         T("渔船只能装泵。帆布和货架适配单桅船。","Only the pump fits this boat. The sloop takes all three."));
            Checking(false);
            part.text=(removing ? T("拆除  ","Remove  ") : T("安装  ","Install  "))+Label(item);
            summary.text=removing ? T("拆除免费，不退原工费。拆下的部件由船厂回收。","Removal is free. The yard keeps the fitting. No refund.") : item switch
            {
                TrialRefit.BilgePump=>T("自动排出舱底积水。大破口仍要在抛锚后手动封堵。",
                    "Drains the bilge automatically. Anchor and patch any breach."),
                TrialRefit.Sailcloth=>T("增加有效受风面积。航速还受风向、货重和船体阻力影响。",
                    "Adds sail area. Speed still depends on wind, load and drag."),
                _=>T("分层存放货物，增加舱格。船体载重上限不变。",
                    "Adds cargo slots without changing the weight limit.")
            };
            for(int i=0;i<3;i++)
            {
                var colors=tabs[i].colors;
                colors.normalColor=Items[i]==selected ? Green : Sea;
                tabs[i].colors=colors;
            }
            Paint();
        }

        private void Checking(bool on)
        {
            checking=on;
            for(int i=0;i<3;i++) tabs[i].interactable=!on && (i==0 || GameState.CurrentShip.ShipTypeId=="sloop");
            review.gameObject.SetActive(!on);
            back.gameObject.SetActive(!on);
            cancel.gameObject.SetActive(on);
            pay.gameObject.SetActive(on);
        }

        private string Restriction(RefitOffer offer)
        {
            if (host.RequiresReload) return Reload;
            if (offer==null) return T("无法核对船况或存档。请重新进入集市。","Reopen the market to check the ship and save.");
            if (offer.Status==YardStatus.PassageOpen) return T("请先在 J 航次账簿结清工资。","Settle the voyage in the logbook first (J).");
            if (offer.Status==YardStatus.CargoSlots)
                return T($"先卸出 {offer.UsedSlots-offer.SlotsAfter} 格货物，再拆除货架。",
                    $"Free {offer.UsedSlots-offer.SlotsAfter} more slots before removing the racks.");
            if (offer.Hull*2<offer.Maximum) return T("船体破损。先到集市修理至至少一半耐久。","Repair the hull to at least half integrity first.");
            if (offer.Before!=TrialRefit.None && offer.After!=TrialRefit.None)
                return T("当前改装位已占用。请选中原部件，先拆除。","Select and remove the installed fitting first.");
            if (offer.Status!=YardStatus.Ready) return T("船况或泊位不适合施工。","Ship or berth unavailable for work.");
            if (offer.Remaining<0) return T($"还差 {-offer.Remaining} 银币。",$"You need {-offer.Remaining} more silver.");
            return "";
        }

        private void Paint()
        {
            review.interactable=quote?.Available==true;
            if (quote==null)
            {
                foreach(var value in left) value.text="—";
                foreach(var value in right) value.text="—";
                charge.text=purse.text=stock.text=step.text="";
            }
            else
            {
                left[0].text=quote.PumpBefore+" kg/s";
                right[0].text=quote.PumpAfter+" kg/s";
                left[1].text=quote.SailBefore.ToString("0.##")+" m²";
                right[1].text=quote.SailAfter.ToString("0.##")+" m²";
                left[2].text=quote.SlotsBefore.ToString();
                right[2].text=quote.SlotsAfter.ToString();
                for (int i=0;i<3;i++) right[i].color=left[i].text==right[i].text ? Pen : Green;
                stock.text=T($"现占 {quote.UsedSlots} 格    ·    载货 {quote.CargoKg} / {quote.Kilograms} kg",
                    $"Using {quote.UsedSlots} slots    ·    Cargo {quote.CargoKg} / {quote.Kilograms} kg");
                charge.text=T($"工费   {quote.Charge} 银币",$"Fee   {quote.Charge} silver");
                purse.text=quote.Remaining<0 ? T($"持有 {quote.Money} 银币",$"Purse   {quote.Money} silver") :
                    T($"余额   {quote.Money}   →   {quote.Remaining}",$"Purse   {quote.Money}   →   {quote.Remaining}");
                step.text=quote.Available ? T("可在本港施工","Work available") : "";
            }
            restriction.color=review.interactable ? Muted : Red;
            restriction.text=review.interactable
                ? T("部件随船交回。工费计入现金变动，不扣减贸易利润。","Fittings stay with the ship. Fees do not reduce trading profit.")
                : Restriction(quote);
        }

        private void Review()
        {
            if (!Visible || checking || submitting || quote?.Available!=true) return;
            quote=host.ReviewRefit(quote.After,true);
            Paint();
            if (quote?.Available!=true) return;
            Checking(true);
            title.text=T("核对改装工单","Review work order");
            pay.GetComponentInChildren<Text>().text=quote.After==TrialRefit.None ?
                T("确认拆除","Remove fitting") : T("付款安装","Pay and install");
            restriction.text=quote.After==TrialRefit.None
                ? T("确认后拆除并保存。不会退还原工费。","Removal saves immediately. No refund for the old fitting.")
                : T("确认后备份存档，扣款并安装。完工后仍在本柜台。","Back up, pay and fit. Resume at this counter after the work.");
            pay.interactable=false;
            earliest=Time.unscaledTime+.45f;
            seconds=-1;
            Tick();
            Focus(cancel);
        }

        internal void Tick()
        {
            if (!Visible || submitting) return;
            if (!checking)
            {
                if (day!=DeliveryOffer.DayAt(now()) || quote?.Current==false) Choose(selected);
                return;
            }
            if (quote==null) return;
            if (!quote.Current)
            {
                Fail(T("航程已更新。未扣款，请取消后重新核对。","Voyage updated. No charge. Cancel to review again."));
                return;
            }
            long remaining=quote.Expires-now();
            if (remaining<=0)
            {
                Fail(T("报价已失效。未扣款，请取消后重新核对。","Order expired. No charge. Cancel to review again."));
                return;
            }
            pay.interactable=Time.unscaledTime>=earliest;
            long next=(remaining+WeatherClock.TicksPerSecond-1)/WeatherClock.TicksPerSecond;
            if (next==seconds) return;
            seconds=next;
            step.text=T($"确认期限剩 {next} 秒",$"{next}s to confirm");
        }

        private void Fail(string message)
        {
            host.CancelRefit();
            quote=null;
            pay.interactable=false;
            restriction.text=message;
            restriction.color=Red;
            step.text="";
            Focus(cancel);
        }

        private void Accept()
        {
            if (!checking || !Visible || submitting || !Application.isFocused || !pay.interactable ||
                quote==null || Time.unscaledTime<earliest) return;
            var service=Whalebone.Core.GameManager.Instance;
            if (!service || !service.CanEnterHarbor)
            {
                Fail(T("无法重载港口。未扣款。","Port unavailable. No charge."));
                return;
            }
            submitting=true;
            try
            {
                var status=host.AcceptRefit(quote);
                if (status==DeliveryResult.Applied)
                {
                    installed();
                    return;
                }
                Fail(host.RequiresReload ? Reload : status==DeliveryResult.SaveFailed ?
                    T("备份或写入失败。改装与银币未改变。","Backup or save failed. Fitting and purse unchanged.") :
                    T("船况、报价或存档有变化，未扣款。","Ship, quote or save changed. No charge."));
            }
            finally { submitting=false; }
        }

        internal void Back()
        {
            if (checking) Cancel();
            else exit();
        }

        private void Cancel()
        {
            if (!checking || submitting) return;
            host.CancelRefit();
            Checking(false);
            Choose(selected);
            Focus(back);
        }

        internal void Hide()
        {
            host.CancelRefit();
            quote=null;
            checking=false;
            board.gameObject.SetActive(false);
        }
    }
}
