using System;
using UnityEngine;
using UnityEngine.UI;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Navigation;
using static Whalebone.Gameplay.UI.BookStyle;
using static Whalebone.Gameplay.UI.MarketText;

namespace Whalebone.Gameplay.UI
{
    /// <summary>船用品报价和验收。柜台确认会立即结算，不能把货舱商品键用于补给。</summary>
    internal sealed partial class PortOffice
    {
        private readonly Button[] stock = new Button[2], arrows = new Button[4];
        private readonly Text[] stockFigures = new Text[2], deficits = new Text[2];
        private static readonly int[] Steps={-5,-1,1,5};
        private Text caption, availability, count, detail, due, pricing, timer, rule;
        private Button quoteButton, payButton, changeButton;
        private bool confirming, sending, settled;
        private TradeQuote offer;
        private ProvisionView view;
        private ProvisionKind kind;
        private int quantity, lastSecond;
        private float confirmAt;
        private string order;

        private static string SupplyName(ProvisionKind value) =>
            value==ProvisionKind.Water ? T("淡水","Water") : T("口粮","Rations");

        private void BuildProvisions()
        {
            Print(stall,"CounterTitle",T("补给清单","Ship's stores"),-398,246,657,72,34,Gold);
            for (int i=0;i<2;i++)
            {
                var option=i==0 ? ProvisionKind.Water : ProvisionKind.Food;
                var b=Key(stall,"Counter"+option,-389,112-175*i,684,152,() => SelectKind(option));
                var symbol=Element(b.transform,"Symbol",-278,0,73,73).gameObject.AddComponent<StoresGlyph>();
                symbol.Symbol=i==0 ? StoresGlyph.Kind.Water : StoresGlyph.Kind.Ration;
                symbol.raycastTarget=false;
                Print(b.transform,"Kind",SupplyName(option),-123,31,200,63,32,Ivory);
                stockFigures[i]=Print(b.transform,"Stock"+option,"",142,31,352,60,24,Gold,TextAnchor.MiddleRight);
                deficits[i]=Print(b.transform,"Hold"+option,"",44,-33,535,64,24,Soft);
                stock[i]=b;
            }
            Paper(stall,"BaseLine",-389,-192,684,2,Line);
            availability=Print(stall,"NextRestock","",-393,-247,675,81,24,Mint);
            rule=Print(stall,"CounterRule","",-395,-352,675,126,24,Soft);
            var card=Paper(stall,"PurchaseOrder",365,-75,727,700,PaperTint);
            caption=Print(card,"CounterKind","",0,286,632,65,33,Pen);
            Paper(card,"Rule",0,241,634,2,new Color32(182,147,101,255));
            int[] x={-256,-134,134,256};
            for (int i=0;i<arrows.Length;++i)
            {
                int step=Steps[i];
                arrows[i]=Button(card,"CounterDelta"+step,(step>0?"+":"−")+Math.Abs(step),x[i],174,108,
                    () => AdjustUnits(step));
            }
            count=Print(card,"CounterQty","",0,174,133,76,35,Pen,TextAnchor.MiddleCenter);
            detail=Print(card,"SupplySubtotal","",0,64,632,99,26,Pen);
            pricing=Print(card,"SupplyTotal","",0,-26,633,62,32,Bronze);
            due=Print(card,"SupplyRoom","",0,-92,631,68,24,Pen);
            timer=Print(card,"SupplyTerms","",0,-183,631,105,23,Bronze);
            quoteButton=Button(card,"ProvisionReview",T("复核费用","Review cost"),0,-283,628,Review);
            changeButton=Button(card,"ProvisionChange",T("修改数量","Edit amount"),-169,-283,288,LoadStores);
            payButton=Button(card,"ProvisionPay",T("确认购买","Confirm purchase"),158,-283,310,Submit);
        }

        private void ClearQuote()
        {
            lastSecond=-1;
            confirming=settled=false;
            order=null;
            offer=null;
            view=null;
            readAgain.interactable=true;
        }

        private void LoadStores()
        {
            ClearQuote();
            view=host.ReadProvisions();
            PaintStores();
        }

        private void SelectKind(ProvisionKind selected)
        {
            if (!Visible || asking || sending || confirming || view==null || !view.Offers(selected)) return;
            kind=selected;
            quantity=1;
            LoadStores();
        }

        private void AdjustUnits(int amount)
        {
            if (!Visible || asking || sending || confirming || settled || view==null) return;
            quantity=Math.Clamp(quantity+amount,1,Goods.StockLimit);
            LoadStores();
        }

        private void Review()
        {
            if (!Visible || asking || sending || confirming) return;
            if (settled) { quantity=1; LoadStores(); return; }
            LoadStores();
            if (offer==null) return;
            confirming=true;
            order=Guid.NewGuid().ToString("N");
            confirmAt=Time.unscaledTime+.30f;
            Controls();
            Focus(changeButton);
            ShowRemaining();
        }

        private void ShowRemaining()
        {
            long remaining=offer.Expires-now();
            int seconds=(int)Math.Ceiling(remaining/(double)WeatherClock.TicksPerSecond);
            if (seconds==lastSecond) return;
            lastSecond=seconds;
            if (seconds<=0)
            {
                EndOrder(null,TradeStatus.Expired);
                return;
            }
            timer.text=T($"报价有效期还剩 {seconds} 秒，确认后扣款并保存。按 Esc 可返回修改。",
                $"Quote valid for {seconds}s. Confirm to pay and save. Esc to edit.");
        }

        private void Submit()
        {
            if (!Visible || asking || sending || !confirming || offer==null || Time.unscaledTime<confirmAt) return;
            sending=true;
            try
            {
                var result=host.BuyProvisions(order,offer);
                EndOrder(result.Receipt,result.Status);
            }
            finally { sending=false; }
        }

        private void EndOrder(TradeReceipt receipt,TradeStatus state)
        {
            confirming=false;
            settled=true;
            view=host.ReadProvisions();
            PaintStores();
            if (receipt!=null && (state==TradeStatus.Applied || state==TradeStatus.Replay))
            {
                var q=receipt.Quote;
                caption.text=state==TradeStatus.Replay ? T("已查到原回执","Previous receipt") :
                    T("补给已入账","Supplies purchased");
                detail.text=SupplyName(kind)+" × "+q.Units+T($"     含税 {q.Tax} 银币",$"     Duty included  {q.Tax}");
                pricing.text=T($"实际支付  {-q.Delta} 银币",$"Paid  {-q.Delta} silver");
                timer.text=host.RequiresReload ? Reload : T("存档已更新。费用列入当期航次补给支出。",
                    "Saved. Cost posted to this voyage's supply expenses.");
            }
            else
            {
                caption.text=T("未能成交","Purchase not completed");
                pricing.text=detail.text="";
                timer.text=Reason(state);
            }
            Focus(quoteButton.interactable ? quoteButton : back);
        }

        private string Reason(TradeStatus status) => host.RequiresReload ? Reload :
            status==TradeStatus.Capacity ?
                T("超出船上储藏空间。请减少数量。","Not enough room for these supplies. Reduce quantity.") :
                status==TradeStatus.NoStock ? T("港口余量不足。","Insufficient port stock.") :
                status==TradeStatus.InvalidClock ? T("请返回集市更新库存。","Return to market to refresh stock.") :
                Failure(status);

        private void Controls()
        {
            bool active=view!=null && !host.RequiresReload;
            readAgain.interactable=!confirming && !host.RequiresReload;
            stock[0].interactable=active && !confirming && view.Offers(ProvisionKind.Water);
            stock[1].interactable=active && !confirming && view.Offers(ProvisionKind.Food);
            for (int i=0;i<arrows.Length;i++)
            {
                arrows[i].gameObject.SetActive(!settled);
                arrows[i].interactable=active && !confirming && (Steps[i]>0?quantity<Goods.StockLimit:quantity>1);
            }
            count.gameObject.SetActive(!settled);
            quoteButton.gameObject.SetActive(!confirming);
            quoteButton.interactable=active && (settled || offer!=null);
            quoteButton.GetComponentInChildren<Text>().text=settled ? T("继续选购","Continue shopping") :
                T("复核费用","Review cost");
            changeButton.gameObject.SetActive(confirming);
            payButton.gameObject.SetActive(confirming);
        }

        private void PaintStores()
        {
            offer=null;
            location.text=view==null ? "—" : HarborChart.SiteName(IslandChart.Find(view.PortId));
            report.text=view==null ? "" : T($"持有 {view.Money} 银币",$"Purse   {view.Money} silver");
            for (int i=0;i<2;i++)
            {
                var type=i==0? ProvisionKind.Water : ProvisionKind.Food;
                var colors=stock[i].colors;
                colors.normalColor=type==kind ? Teal : new Color32(25,59,68,255);
                colors.disabledColor=view?.Offers(type)==true ? colors.normalColor : new Color32(43,55,60,255);
                stock[i].colors=colors;
                stockFigures[i].text=view==null ? "—" : !view.Offers(type) ?
                    T("本港不供应","Not sold here") :
                    T($"港口存量   {view.Available(type)}",$"Port stock   {view.Available(type)}");
                deficits[i].text="";
                if (view==null) continue;
                int held=i==0 ? view.Water : view.Food;
                int capacity=i==0 ? view.WaterLimit : view.FoodLimit;
                int debt=i==0 ? view.WaterDebt : view.FoodDebt;
                deficits[i].text=T($"船上 {held} / {capacity}       待补 {debt} 份",
                    $"On board {held} / {capacity}       Shortfall {debt}");
            }
            caption.text=SupplyName(kind);
            count.text=quantity.ToString();
            availability.text=detail.text=pricing.text=due.text=timer.text="";
            rule.text=T("优先补齐欠缺的配给，其余存入船舱。补给不占货格，支出会减少可分红的盈余。",
                "Purchases cover missing rations first. Stores use no cargo slots. Their cost reduces the profit available for sharing.");
            if (view!=null)
            {
                availability.text=T("下次补货    ","Restock in    ")+SupplyText.Countdown(view.NextRefreshTick,view.Tick);
                due.text=T($"本船还可收下 {view.Space(kind)} 份",$"Room for {view.Space(kind)} more units");
                if (!settled)
                {
                    var price=host.QuoteProvision(kind,quantity);
                    if (price.Status==TradeStatus.Ready)
                    {
                        offer=price.Quote;
                        detail.text=T($"税前费用     {offer.Gross}\n港口税         {offer.Tax}",
                            $"Subtotal    {offer.Gross}\nDuty          {offer.Tax}");
                        pricing.text=T($"含税应付    {-offer.Delta} 银币",$"Total incl. duty    {-offer.Delta} silver");
                        timer.text=T("余量少时单价可能上调。复核后再确认购买。","Scarcity may raise unit prices. Review before buying.");
                    }
                    else timer.text=Reason(price.Status);
                }
            }
            else timer.text=Reason(TradeStatus.Unavailable);
            Controls();
        }
    }
}
