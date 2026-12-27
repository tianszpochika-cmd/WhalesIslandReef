using System;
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
    /// <summary>船坞比船页。比较阶段只读，交船在单独的复核页确认。</summary>
    internal sealed partial class ShipyardWindow
    {
        private static readonly Color Ink=new Color32(12,35,43,255);
        private static readonly Color Sea=new Color32(20,56,63,255);
        private static readonly Color Soft=new Color32(195,218,211,255);
        private static readonly Color Card=new Color32(243,232,201,255);
        private static readonly Color Pen=new Color32(26,58,54,255);
        private static readonly Color Ochre=new Color32(112,64,31,255);
        private static readonly Color Active=new Color32(21,96,88,255);
        private static Color Gold => MenuTheme.Brass;
        private static Color Light => MenuTheme.Ivory;
        private readonly RectTransform root;
        private readonly YardModelView model;
        private readonly GameObject exhibit;
        private readonly Button back;
        private readonly Button[] angles=new Button[3], loads=new Button[3], winds=new Button[2];
        private readonly Text current, candidate, currentSpeed, offeredSpeed, allowance, price, funds, readout, hold;
        private readonly RectTransform progress;
        private readonly HullDesign fishing=HullDesign.Find("small_fishing");
        private readonly HullDesign sloop=HullDesign.Find("sloop");
        private SailComparison race;
        private int load, wind, carried, hull;
        internal bool Visible => root && (root.gameObject.activeInHierarchy || Reviewing);

        internal ShipyardWindow(Transform parent, GameObject prefab, Action leave, SaveSystem.SavedTradeHost counter,
            Func<long> now, Action onDelivered)
        {
            exhibit=prefab;
            host=counter;
            tick=now;
            delivered=onDelivered;
            root=Paper(parent,"Shipyard",0,0,1552,928,Ink);
            Paper(root,"BrassTrim",0,462,1552,4,Gold);
            Print(root,"YardTitle",T("圣玛格丽特船坞","Sainte-Marguerite shipyard"),-412,402,646,83,39,Light);
            Print(root,"YardMode",T("查看与试航免费    ·    换船需确认","Free trials    ·    Confirm before payment"),
                206,399,608,58,24,Gold,TextAnchor.MiddleRight);
            back=KeyAt(root,"YardReturn",T("返回集市","Market"),640,398,184,62,leave);
            var surface=Element(root,"YardViewport",-292,68,884,546);
            surface.gameObject.AddComponent<RawImage>();
            model=surface.gameObject.AddComponent<YardModelView>();
            var legend=Paper(root,"Legend",-292,-229,884,48,Sea);
            Print(legend,"SloopLabel",T("单桅纵帆船","Sloop"),-320,0,208,46,26,Light);
            Print(legend,"ViewGuide",T("拖动旋转    ·    滚轮缩放","Drag to rotate    ·    Scroll to zoom"),
                176,0,488,42,22,Soft,TextAnchor.MiddleRight);
            string[] captions={T("整船","Side view"),T("甲板","Deck"),T("舵位","Helm")};
            for (int i=0;i<angles.Length;i++)
            {
                int n=i;
                angles[i]=KeyAt(root,"YardView"+i,captions[i],-592+300*i,-310,282,62,
                    () => { model.Select(n); Select(angles,n); });
            }
            Print(root,"SloopDimensions",
                T($"总长 {sloop.OverallLength:0.#} 米    ·    船宽 {sloop.Beam:0.0} 米    ·    {sloop.CannonLimit} 炮位    ·    可载 {sloop.CrewLimit} 名船员",
                  $"{sloop.OverallLength:0.#} m overall    ·    {sloop.Beam:0.0} m beam    ·    {sloop.CannonLimit} gun ports    ·    {sloop.CrewLimit} crew"),
                -292,-395,880,67,24,Soft,TextAnchor.MiddleCenter);

            var sheet=Paper(root,"ShipyardTerms",463,-44,544,770,Card);
            Print(sheet,"TrialTitle",T("同风试航","Sea trial"),-99,330,281,67,34,Pen);
            Print(sheet,"TrialWind",T("平水    ·    8 米/秒","Flat water    ·    8 m/s"),97,327,285,60,22,Ochre,TextAnchor.MiddleRight);
            for (int i=0;i<2;i++)
            {
                int n=i;
                winds[i]=KeyAt(sheet,"TrialWind"+i,i==0?T("顺风","Following"):T("横风","Beam"),
                    -124+248*i,258,236,56,() => { wind=n; Reset(); });
            }
            string[] cargo={T("空舱","Empty"),T("当前装载","On board"),T("满载","Full")};
            for (int i=0;i<3;i++)
            {
                int n=i;
                loads[i]=KeyAt(sheet,"TrialLoad"+i,cargo[i],-164+164*i,189,154,55,
                    () => { load=n; Reset(); });
            }
            hold=Print(sheet,"TrialLoadText","",0,128,480,52,22,Ochre);
            Print(sheet,"ShipKind",T("船型","Ship"),-176,77,130,42,22,Ochre);
            Print(sheet,"DraftColumn",T("吃水","Draft"),-22,77,145,42,22,Ochre,TextAnchor.MiddleRight);
            Print(sheet,"SpeedColumn",T("航速","Speed"),166,77,150,42,22,Ochre,TextAnchor.MiddleRight);
            Print(sheet,"FishingLabel",T("小渔船","Fishing"),-176,30,130,50,25,Pen);
            Print(sheet,"SloopRowLabel",T("纵帆船","Sloop"),-176,-19,130,50,25,Pen);
            current=Print(sheet,"TrialFishing","",-22,30,145,50,25,Pen,TextAnchor.MiddleRight);
            candidate=Print(sheet,"TrialSloop","",-22,-19,145,50,25,Pen,TextAnchor.MiddleRight);
            currentSpeed=Print(sheet,"FishingSpeed","",166,30,150,50,25,Pen,TextAnchor.MiddleRight);
            offeredSpeed=Print(sheet,"SloopSpeed","",166,-19,150,50,25,Pen,TextAnchor.MiddleRight);
            var track=Paper(sheet,"TrialTrack",0,-59,480,5,new Color32(202,181,146,255));
            progress=Paper(track,"TrialProgress",0,0,480,5,Active);
            progress.anchorMin=progress.anchorMax=progress.pivot=new Vector2(0,.5f);
            readout=Print(sheet,"TrialNote","",0,-99,480,62,22,Pen);
            Paper(sheet,"Divider",0,-139,480,2,Ochre);
            allowance=Print(sheet,"YardCredit","",0,-183,482,55,24,Pen);
            price=Print(sheet,"YardDifference","",0,-238,482,62,29,Ochre);
            funds=Print(sheet,"YardWallet","",0,-292,482,51,23,Pen);
            BuildExchange(sheet);
            root.gameObject.SetActive(false);
        }

        private static Button KeyAt(Transform panel,string name,string caption,float x,float y,float width,float height,Action action)
        {
            var button=Key(panel,name,x,y,width,height,action);
            Print(button.transform,"Label",caption,0,0,width-10,height-4,24,Light,TextAnchor.MiddleCenter);
            return button;
        }

        private static void Select(Button[] group,int choice)
        {
            for(int i=0;i<group.Length;i++)
            {
                var colors=group[i].colors;
                colors.normalColor=i==choice ? Active : Sea;
                group[i].colors=colors;
            }
        }

        internal bool Open(TradeContext context)
        {
            var ship=GameState.CurrentShip;
            if (!exhibit || ship==null || ship.ShipTypeId!=fishing.Id || context?.Port?.Id!=Goods.Town ||
                !context.Reachable || context.Hold?.ShipId!=ship.Id || context.Hold.MaxHull!=fishing.MaxHull ||
                !context.Hold.TryGetUsage(out _,out carried) || carried>fishing.CargoLimitKg || context.Day<0 ||
                context.Day>int.MaxValue) return false;
            hull=context.Hold.Hull;
            wallet=context.Money;
            EnableExchange();
            load=1;
            wind=0;
            root.gameObject.SetActive(true);
            model.Open(exhibit);
            Select(angles,0);
            Reset();
            if (EventSystem.current) EventSystem.current.SetSelectedGameObject(back.gameObject);
            return true;
        }

        private int wallet;
        private long estimateDay;

        private void RefreshPrice(DeliveryOffer offer)
        {
            estimateDay=DeliveryOffer.DayAt(tick());
            if (offer!=null) wallet=offer.MoneyBefore;
            var quote=offer?.Price ?? ShipyardEstimate.Exchange(wallet,fishing.ListPrice,(int)estimateDay,
                hull,fishing.MaxHull,sloop.ListPrice);
            allowance.text=T($"标价 {quote.Charge}    ·    旧船折抵 {quote.Allowance}",
                $"Price {quote.Charge}    ·    Trade-in {quote.Allowance}");
            price.text=T($"预计补差   {quote.Due} 银币",$"Difference    {quote.Due} silver");
            funds.text=T($"持有 {wallet} 银币",$"Purse   {wallet} silver")+
                (quote.Affordable ? T("    ·    足够","    ·    Within budget") : T("    ·    余额不足","    ·    Short of funds"));
        }

        private void Reset()
        {
            Select(loads,load);
            Select(winds,wind);
            int Kg(HullDesign vessel) => load==0 ? 0 : load==1 ? carried : (int)vessel.CargoLimitKg;
            var first=new HullSurvey(fishing,hull,Kg(fishing));
            var second=new HullSurvey(sloop,sloop.MaxHull,Kg(sloop));
            hold.text=T($"货重   渔船 {first.CargoKg} kg   ·   纵帆船 {second.CargoKg} kg",
                $"Load    Fishing {first.CargoKg} kg    ·    Sloop {second.CargoKg} kg");
            current.text=$"{first.Draft:0.000} m";
            candidate.text=$"{second.Draft:0.000} m";
            race=new SailComparison(first,second,wind==1);
            SetResults(0);
        }

        private void SetResults(float ratio)
        {
            currentSpeed.text=$"{race.CurrentSpeed:0.00} m/s";
            offeredSpeed.text=$"{race.OfferedSpeed:0.00} m/s";
            progress.localScale=new Vector3(ratio,1,1);
            readout.text=race.Complete ?
                T($"5 分钟航程    {race.CurrentMetres:F0} 米  /  {race.OfferedMetres:F0} 米",
                  $"5 min distance    {race.CurrentMetres:F0} m  /  {race.OfferedMetres:F0} m") :
                T($"试航中    {ratio:P0}",$"Running trial    {ratio:P0}");
        }

        internal void Tick()
        {
            if (Reviewing) { TickExchange(); return; }
            if (race!=null && estimateDay!=DeliveryOffer.DayAt(tick())) EnableExchange();
            if (race==null || race.Complete) return;
            race.Advance(256);
            if (race.Complete || Time.frameCount%4==0)
                SetResults(Mathf.Clamp01(race.ElapsedTicks/(float)(300*WeatherClock.TicksPerSecond)));
        }

        internal void Hide()
        {
            host.CancelDelivery();
            approval=null;
            deed.gameObject.SetActive(false);
            root.gameObject.SetActive(false);
            race=null;
        }
    }
}
