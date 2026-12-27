using System;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;
using static Whalebone.Gameplay.UI.BookStyle;
using static Whalebone.Gameplay.UI.MarketText;

namespace Whalebone.Gameplay.UI
{
    /// <summary>实体柜台附页。切回商品表会撤销询价并刷新，既有回执不会再提交。</summary>
    internal sealed partial class PortOffice
    {
        private static Color Ivory=>MenuTheme.Ivory;
        private static Color Gold=>MenuTheme.Brass;
        private static readonly Color Teal=new Color32(23,85,83,255);
        private static readonly Color PaperTint=new Color32(243,232,201,255);
        private static readonly Color Pen=new Color32(26,58,54,255);
        private static readonly Color Bronze=new Color32(115,74,32,255);
        private static readonly Color Soft=new Color32(185,207,201,255);
        private static readonly Color Mint=new Color32(133,215,184,255);
        private static readonly Color Line=new Color32(62,94,100,255);
        private readonly SaveSystem.SavedTradeHost host;
        private readonly Func<long> now;
        private readonly Action<string> leave;
        private readonly RectTransform root, bulletin, stall;
        private readonly Text title, location, report, top, source, history, hint, caution;
        private readonly Button back, readAgain, lookup;
        private readonly Image face;
        private readonly Sprite merchant;
        private readonly Func<string, Sprite> crewPortrait;
        private readonly Button[] rows=new Button[Goods.Data.Count];
        private readonly Text[,] cells=new Text[Goods.Data.Count,5];
        private PortNews latest;
        private string item;
        private bool asking;
        internal bool Visible=>root && root.gameObject.activeInHierarchy;

        internal PortOffice(Transform canvas,SaveSystem.SavedTradeHost host,Func<long> now,
            Action<string> leave,Sprite portrait,Func<string, Sprite> crewPortrait)
        {
            this.host=host;
            this.now=now;
            this.leave=leave;
            root=Paper(canvas,"HarborCounter",0,0,1552,928,new Color32(12,35,43,255));
            Paper(root,"Edge",0,462,1552,4,Gold);
            this.crewPortrait=crewPortrait;
            merchant=portrait;
            face=Element(root,"Shopkeeper",-682,384,122,130).gameObject.AddComponent<Image>();
            face.sprite=portrait;
            face.enabled=portrait;
            face.preserveAspect=true;
            face.raycastTarget=false;
            title=Print(root,"ServiceTitle","",-343,403,543,78,41,Ivory);
            location=Print(root,"ServicePlace","",-340,348,550,48,24,Gold);
            report=Print(root,"ServiceWeather","",106,385,463,77,24,Soft,TextAnchor.MiddleRight);
            readAgain=Button(root,"ServiceRefresh",T("重新问询","Refresh"),449,384,176,Refresh);
            back=Button(root,"ServiceBack",T("返回集市","Market"),647,384,175,Back);
            Paper(root,"Rule",0,302,1460,2,Line);
            bulletin=Element(root,"PortNews",0,0,1552,928);
            string[] labels={T("货物","Cargo"),T("库存","Stock"),T("在船","Aboard"),T("买入","Buy"),T("卖出","Sell")};
            float[] offsets={-293,-69,81,209,334};
            for (int j=0;j<5;j++)
                Print(bulletin,"Column"+j,labels[j],-331+offsets[j],251,j==0?186:123,56,24,
                    Gold,j==0?TextAnchor.MiddleLeft:TextAnchor.MiddleCenter);
            for (int i=0;i<rows.Length;i++)
            {
                int number=i;
                var b=Key(bulletin,"NewsOption"+i,-331,191-i*56,801,51,() => Pick(number));
                rows[i]=b;
                for (int j=0;j<5;j++)
                    cells[i,j]=Print(b.transform,"Field"+j,"",offsets[j],0,j==0?186:124,49,24,
                        j==2 ? Mint : Ivory,j==0?TextAnchor.MiddleLeft:TextAnchor.MiddleCenter);
            }
            caution=Print(bulletin,"LocalTerms","",-330,-393,801,86,23,Soft);
            var sheet=Paper(bulletin,"Notice",421,-74,618,684,PaperTint);
            top=Print(sheet,"NewsSummary","",0,288,554,65,32,Pen);
            source=Print(sheet,"LocalMarket","",0,176,552,150,24,Bronze);
            Paper(sheet,"Rule",0,80,555,2,new Color32(175,148,97,255));
            history=Print(sheet,"KnownTrade","",0,-8,552,162,24,Pen);
            hint=Print(sheet,"KnownEvent","",0,-168,552,141,22,Bronze);
            lookup=Button(sheet,"NewsReturn",T("查看货物","View item"),-141,-277,267,() => leave(item));
            askCrew=Button(sheet,"AskCrew",T("听船员说","Ask the crew"),141,-277,267,OpenTales);
            BuildTales();
            stall=Element(root,"ProvisionCounter",0,0,1552,928);
            BuildProvisions();
            root.gameObject.SetActive(false);
        }

        private static Button Button(Transform parent,string id,string caption,float x,float y,float w,Action clicked)
        {
            var b=Key(parent,id,x,y,w,65,clicked);
            Print(b.transform,"Text",caption,0,0,w-10,57,25,Ivory,TextAnchor.MiddleCenter);
            return b;
        }

        internal void Open(bool news,string selected)
        {
            item=selected;
            asking=news;
            root.gameObject.SetActive(true);
            bulletin.gameObject.SetActive(news);
            stall.gameObject.SetActive(!news);
            title.text=news?T("港口消息","Port news"):T("购买补给","Buy provisions");
            kind=ProvisionKind.Water;
            quantity=1;
            Refresh();
            Focus(back);
        }

        private static void Focus(Button button)
        {
            if (EventSystem.current) EventSystem.current.SetSelectedGameObject(button.gameObject);
        }

        internal void Hide()
        {
            CloseTales(false);
            root.gameObject.SetActive(false);
            latest=null;
            ClearQuote();
        }

        internal void Back()
        {
            if (!Visible || sending) return;
            if (telling) { CloseTales(true); return; }
            if (!asking && confirming)
            {
                LoadStores();
                Focus(back);
            }
            else leave(null);
        }

        internal void Tick()
        {
            if (telling) { CheckLanguage(); return; }
            if (asking || view==null) return;
            long tick=now();
            if (confirming) ShowRemaining();
            if (view!=null)
                availability.text=tick>=view.NextRefreshTick ?
                    T("已跨日，返回集市更新库存。","New day. Return to market for updated stock.") :
                    T("下次补货    ","Restock in    ")+SupplyText.Countdown(view.NextRefreshTick,tick);
        }

        private void Refresh()
        {
            if (!Visible || sending) return;
            if (telling) { ChooseTopic(topic); return; }
            if (asking)
            {
                latest=SaveSystem.ReadPortNews(host);
                DisplayNews();
            }
            else LoadStores();
        }

        private void Pick(int index)
        {
            if (latest==null || !Visible || !asking) return;
            item=latest.Items[index].ItemId;
            DisplayNews();
        }

        private static string Age(long day,NewsAge age) => age == NewsAge.EarlierToday ?
            T("今日早些时候","Earlier today") : T($"第 {day} 天旧闻",$"Day {day} • Old news");

        private void DisplayNews()
        {
            var n=latest;
            bool valid=n!=null && !n.NeedsMarketRefresh;
            location.text=n==null ? "—" : HarborChart.SiteName(IslandChart.Find(n.PortId))+
                T($"   ·   第 {n.DayNumber} 天",$"   ·   Day {n.DayNumber}");
            report.text=n==null?"":Localization.Get(n.Weather.ToString())+
                T($"   吹向 {n.WindToward:000}°    {n.WindSpeed:F1} 米/秒",
                  $"   Wind to {n.WindToward:000}°    {n.WindSpeed:F1} m/s");
            for (int i=0;i<rows.Length;i++)
            {
                var row=n?.Items[i];
                rows[i].interactable=valid;
                var colors=rows[i].colors;
                colors.normalColor=row!=null && item==row.ItemId ? Teal : (i%2==0 ?
                    new Color32(25,59,68,255) : new Color32(17,47,56,255));
                rows[i].colors=colors;
                cells[i,0].text=row==null?"—":Name(row.ItemId);
                cells[i,1].text=row?.Stock?.ToString()??"—";
                cells[i,2].text=row?.Held.ToString()??"—";
                cells[i,3].text=row?.BuyCost?.ToString()??"—";
                cells[i,4].text=row?.SellProceeds?.ToString()??"—";
            }
            lookup.interactable=valid;
            askCrew.interactable=valid && Whalebone.Systems.Save.GameState.CrewAgents.Count>0;
            if (!valid)
            {
                top.text=T("消息不可用","No current report");
                source.text=history.text=hint.text="";
                caution.text=host.RequiresReload ? Reload : n?.NeedsMarketRefresh==true ?
                    T("已跨日，请返回集市更新库存。","A new day has begun. Return to market to refresh stocks.") :
                    Failure(TradeStatus.Unavailable);
                return;
            }
            var rowInfo=n.Items.First(r=>r.ItemId==item);
            var buy=n.SuggestedPurchase;
            var sell=n.SuggestedSale;
            caution.text=Conditions(n.MarketWeather)+"\n"+
                T("问询时的单件含税收付。横线表示当时无法成交。",
                  "One unit, duty included at inquiry. A dash means no trade.");
            top.text=T("今日柜台","At this counter");
            string accessible=buy==null?"—":Name(buy.ItemId)+"   "+buy.BuyCost;
            string proceeds=sell==null?"—":Name(sell.ItemId)+"   "+sell.SellProceeds;
            source.text=T("单件买入花费最低     ","Cheapest to buy     ")+accessible+"\n"+
                T("现货单件卖出实收最高     ","Best sale from hold     ")+proceeds+"\n"+
                T("仅比较单件收付，不能保证获利。","These figures do not predict profit.");
            var prior=rowInfo.OtherTrade;
            string away=HarborChart.SiteName(IslandChart.Find(n.OtherPortId));
            history.text=away+"   ·   "+Name(item)+"\n"+(prior==null ?
                T("暂无你的成交记录。别处现价未知。","No previous trade on record. Current prices unknown.") :
                Age(prior.DayNumber,prior.Age)+"    "+Side(prior.Side)+" × "+prior.Units+"\n"+
                T($"整单 {prior.NetDelta:+0;-0;0} 银币，含税 {prior.Tax}。现价未知。",
                    $"Total {prior.NetDelta:+0;-0;0} silver incl. {prior.Tax} duty. No live price."));
            var seen=n.OtherEvent;
            hint.text=seen==null?T("尚未在该港附近记录公开见闻。","No public sighting recorded near that port.") :
                Age(seen.DayNumber,seen.Age)+"   ·   "+IncidentText.Title(seen.Kind)+"\n"+
                T("这是附近的亲历见闻，未核实对市场的影响。","Personal observation nearby. Effect on prices unknown.");
        }
    }
}
