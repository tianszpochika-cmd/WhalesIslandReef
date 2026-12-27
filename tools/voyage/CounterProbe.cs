using System;
using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Whalebone.Gameplay;
using Whalebone.Gameplay.UI;
using Whalebone.Systems.Navigation;
using State=Whalebone.Systems.Save.GameState;

/// <summary>固定货单与实际柜台，通过输入设备验证历史、时限、入账和跨进程领取。</summary>
public sealed partial class VoyageProbe
{
    private static void CounterLayout()
    {
        Canvas.ForceUpdateCanvases();
        foreach (var t in G("HarborCounter").GetComponentsInChildren<Text>())
        {
            if (string.IsNullOrEmpty(t.text)) continue;
            if (t.cachedTextGenerator.characterCountVisible==0 || t.preferredHeight>t.rectTransform.rect.height+2)
                throw new InvalidOperationException("counter text clipped "+t.name+" "+t.text+" height="+t.preferredHeight);
        }
        Check(true,"counter text fits");
    }

    private static IEnumerator SupplyUnits(int units)
    {
        if (units>1)
        {
            for (int i=0;i<units/5;i++) yield return Click("CounterDelta5");
            if (units%5==0) yield return Click("CounterDelta-1");
        }
        Check(LabelOf("CounterQty")==units.ToString(),"quantity set "+units);
    }

    private static IEnumerator BuyStores(int units,int cost,int purse)
    {
        yield return SupplyUnits(units);
        Check(LabelOf("SupplyTotal").Contains(cost.ToString()),"tax included in preview");
        yield return Click("ProvisionReview");
        Check(EventSystem.current.currentSelectedGameObject.name=="ProvisionChange" &&
            G("ProvisionPay").GetComponent<Button>().interactable,"safe initial focus");
        yield return Click("ProvisionPay");
        Check(GameObject.Find("ProvisionPay") && State.CurrentPlayer.Money==purse+cost,
            "rapid click does not buy");
        yield return new WaitForSecondsRealtime(.36f);
        CounterLayout();
        yield return Shot("quote-"+purse);
        yield return Click("ProvisionPay");
        Check(!GameObject.Find("ProvisionPay") && State.CurrentPlayer.Money==purse &&
            LabelOf("SupplyTotal").Contains(cost.ToString()),"exactly one payment "+purse);
        CounterLayout();
        yield return Shot("receipt-"+purse);
    }

    private static IEnumerator TaleStage()
    {
        yield return Click("BtnContinue");
        yield return Scene("InitialHarbor");
        voyage=UnityEngine.Object.FindFirstObjectByType<HarborVoyage>();
        walker=UnityEngine.Object.FindFirstObjectByType<HarborWalker>();
        var person=State.CrewAgents.Single();
        var before=person.Memory.ExportSnapshot();
        var silver=State.CurrentPlayer.Money;
        var stats=person.Stats.Affinity;
        string file=Path.Combine(root,"save.db");
        yield return MarketAt(IslandChart.Town);
        var copy=File.ReadAllBytes(file);
        yield return Click("MarketNews");
        var seller=G("Shopkeeper").GetComponent<Image>().sprite;
        yield return Click("AskCrew");
        CounterLayout();
        var badge=G("Shopkeeper").GetComponent<Image>();
        Check(badge.enabled && badge.sprite && badge.sprite!=seller, "speaker portrait replaces merchant");
        Check(LabelOf("TaleFact").Contains("圣玛格丽特港") && LabelOf("TaleSpeech")=="",
            "explicit review before local narration");
        yield return Shot("before");
        yield return Click("TaleTopic1");
        Check(LabelOf("TaleFact").Contains("草药") && !LabelOf("TaleFact").Contains(IslandTerms.HerbsCost.ToString()),
            "share one known trade with no amounts");
        yield return Click("TaleTopic0");
        if (mode=="counter-story")
        {
            Check(G("TaleSend").GetComponent<Button>().interactable,"model session ready");
            string topic=LabelOf("TaleFact");
            yield return new WaitForSecondsRealtime(.37f);
            yield return Click("TaleSend");
            float deadline=Time.realtimeSinceStartup+35;
            while(LabelOf("TaleResponse").Contains("正在") && Time.realtimeSinceStartup<deadline) yield return null;
            yield return Shot("received");
            Debug.Log("[Tale] outcome "+LabelOf("TaleResponse"));
            Check(LabelOf("TaleSpeech").StartsWith(topic,StringComparison.Ordinal) &&
                LabelOf("TaleSpeech").Length>topic.Length && !G("TaleSend").GetComponent<Button>().interactable,
                "model repeated exact verified fact then gave an impression");
        }
        else
        {
            Check(!G("TaleSend").GetComponent<Button>().interactable && LabelOf("TaleSpeech")=="",
                "offline offers no invented testimony");
        }
        CounterLayout();
        yield return Esc();
        Check(G("PortNews") && !GameObject.Find("CrewTales"),"back to original facts");
        Check(badge.enabled && badge.sprite==seller,"restored merchant portrait");
        Check(State.CurrentPlayer.Money==silver && stats==person.Stats.Affinity &&
              before.TurnCount==person.Memory.ExportSnapshot().TurnCount &&
              before.Events.Count==person.Memory.ExportSnapshot().Events.Count &&
              copy.SequenceEqual(File.ReadAllBytes(file)), "narration cannot change money, crew or save");
    }

    private static IEnumerator CounterStage()
    {
        // 同一回放包派生的多个外部副本共用该包独有的测试语言键。
        bool village=mode=="counter-village";
        yield return SelectTrialLocale(village);
        if (mode=="counter-story" || mode=="counter-silent")
        {
            yield return TaleStage();
            yield break;
        }
        bool fresh=mode=="counter-buy", cold=mode=="counter-reload", paid=mode=="counter-paid";
        if (fresh)
        {
            yield return Click("BtnNewGame");
            G("CaptainInput").GetComponent<InputField>().text="补给官";
            yield return Click("BtnConfirm");
        }
        else yield return Click("BtnContinue");
        yield return Scene("InitialHarbor");
        voyage=UnityEngine.Object.FindFirstObjectByType<HarborVoyage>();
        walker=UnityEngine.Object.FindFirstObjectByType<HarborWalker>();
        Check(walker.Mode=="shore" && voyage.Docked==(village ? IslandChart.Village : IslandChart.Town),
            "captain restored at correct port");
        string file=Path.Combine(root,"save.db");
        if (paid || cold)
        {
            int money=paid ? IslandTerms.WaterAfterPay : 470;
            var committed=File.ReadAllBytes(file);
            Check(State.CurrentPlayer.Money==money,"cold wallet "+money);
            yield return Press(Key.J);
            if (paid) yield return Click("LogPrev");
            Check(LabelOf("Value4")== (paid ? "0    /    11" : "0    /    30") &&
                LabelOf("Value8")==money.ToString() && LabelOf("Value7")== (paid ? IslandTerms.ProfitText:"0"),
                "trade and supplies stay distinct after restart");
            LogLayout();
            if (paid) Check(!GameObject.Find("LogSubmit"),"receipt cannot be charged twice");
            yield return Shot("closed");
            yield return Esc();
            if (cold)
            {
                yield return Press(Key.B);
                CheckLabel("Water",30,40);
                CheckLabel("Food",26,40);
                yield return Esc();
                yield return Press(Key.F);
                yield return Click("MarketStores");
                CounterLayout();
                Check(LabelOf("StockWater").Contains("30") && LabelOf("StockFood").Contains("24"),
                    "port inventories survived reload");
                yield return Esc();
                yield return Esc();
            }
            Check(committed.SequenceEqual(File.ReadAllBytes(file)),"cold inspection did not alter database");
            yield break;
        }

        yield return MarketAt(village ? IslandChart.Village : IslandChart.Town);
        var before=File.ReadAllBytes(file);
        yield return Click("MarketNews");
        CounterLayout();
        Check(G("PortNews").activeInHierarchy && !GameObject.Find("MarketConfirm"),"local news opened");
        if (fresh)
            Check(LabelOf("KnownTrade").Contains("暂无") && LabelOf("KnownEvent").Contains("尚未"),
                "new world has no remote market knowledge");
        else
        {
            if (!village)
            {
                var choice=G("PortNews").GetComponentsInChildren<Button>().First(b=>
                    b.GetComponentsInChildren<Text>().Any(t=>t.text=="草药"));
                yield return Click(choice.name);
            }
            Check(LabelOf("KnownTrade").Contains(village ? "139" : IslandTerms.HerbsCost.ToString()) &&
                LabelOf("KnownTrade").Contains(village ? "Old news":"旧闻"),
                "actual dated trade only, no remote current price");
        }
        yield return Click("ServiceRefresh");
        yield return Shot("news");
        yield return Click("NewsReturn");
        Check(G("MarketGood").GetComponent<Text>().text==(fresh?"蔗糖":village?"Sugar":"草药"),
            "inquiry returns to corresponding good");
        yield return Click("MarketStores");
        CounterLayout();
        Check(G("CounterWater").GetComponent<Button>().interactable &&
            G("CounterFood").GetComponent<Button>().interactable!=village,"correct local offer set");
        yield return Shot("stores");
        if (fresh)
        {
            for (int i=0;i<4;i++) yield return Click("CounterDelta5");
            Check(!G("ProvisionReview").GetComponent<Button>().interactable &&
                LabelOf("SupplyTerms").Contains("储藏空间"),"capacity rejects excess");
            yield return Click("CounterWater");
            yield return Click("ProvisionReview");
            yield return Esc();
            Check(!GameObject.Find("ProvisionPay") && G("ProvisionReview"),"escape only cancels order");
            yield return Click("ProvisionReview");
            long expired=voyage.Tick+760;
            Time.timeScale=8;
            while(voyage.Tick<expired) yield return null;
            Time.timeScale=1;
            yield return Wait(6);
            Check(!GameObject.Find("ProvisionPay") && LabelOf("SupplyTerms").Contains("过期"),
                "old quote disabled at deadline");
            yield return Shot("expired");
            yield return Click("ProvisionReview");
        }
        Check(before.SequenceEqual(File.ReadAllBytes(file)),"asking, editing and canceling are read-only");
        if (village)
        {
            yield return BuyStores(5,11,IslandTerms.AtVillage - 11);
            yield return Esc();
            yield return Click("MarketNews");
            yield return Click("AskCrew");
            CounterLayout();
            Check(!G("TaleSend").GetComponent<Button>().interactable && LabelOf("TaleSpeech")=="",
                "English release keeps offline reports separate");
            yield return Shot("speaker");
            yield break;
        }
        if (fresh)
        {
            yield return BuyStores(10,11,489);
            yield return Click("ProvisionReview");
            yield return Click("CounterFood");
            yield return BuyStores(6,19,470);
            Check(State.CurrentShip.Cargo.Count==0 && Stock("water")==30 && Stock("food")==26,
                "paid stores went into containers");
            yield break;
        }
        yield return BuyStores(10,11,IslandTerms.AtReturn - 11);
        yield return Esc();
        yield return Esc();
        yield return Press(Key.J);
        yield return Click("LogOption1");
        Check(LabelOf("Value7")==IslandTerms.ProfitText && LabelOf("Value4")=="0    /    11" &&
            LabelOf("LogAmount").Contains("奖金 " + IslandTerms.WaterBonus) &&
            LabelOf("LogNote").Contains(IslandTerms.WaterAfterPay.ToString()),
            "supply costs reduce bonus, not historical trading result");
        yield return Click("LogSubmit");
        yield return new WaitForSecondsRealtime(.43f);
        yield return Click("LogSubmit");
        Check(State.CurrentPlayer.Money==IslandTerms.WaterAfterPay,"net after water wages and dividend");
        yield return Shot("receipt");
    }
}
