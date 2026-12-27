using System;
using System.Collections;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Factions;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;
using State=Whalebone.Systems.Save.GameState;

// 仅在独立播放器中装配。等候真实港令变化，用柜台、键鼠和航次账簿核对结算。
public sealed partial class VoyageProbe
{
    private static PortWarrant LocalOrders=>SaveSystem.Signals(Goods.Town,voyage.Tick);

    private static IEnumerator InspectDispatch(string name)
    {
        yield return new WaitForSecondsRealtime(.18f);
        Canvas.ForceUpdateCanvases();
        var board=G("CustomsWindow");
        int count=0;
        foreach(var label in board.GetComponentsInChildren<Text>())
        {
            if (string.IsNullOrWhiteSpace(label.text)) continue;
            var rect=label.rectTransform.rect;
            if (label.cachedTextGenerator.characterCountVisible==0 || label.preferredHeight>rect.height+2 ||
                label.text.Any(c=>!char.IsWhiteSpace(c) && !label.font.HasCharacter(c)))
                Check(false,"dispatch unreadable "+label.name+" "+label.text+" need "+label.preferredHeight+" in "+rect);
            var ends=new Vector3[4];
            label.rectTransform.GetWorldCorners(ends);
            foreach (var pt in ends)
            {
                var pixel=RectTransformUtility.WorldToScreenPoint(null,pt);
                if (pixel.x< -1 || pixel.x>Screen.width+1 || pixel.y< -1 || pixel.y>Screen.height+1)
                    Check(false,"text outside screen "+label.name);
            }
            count++;
        }
        for (int i=1;i<=4;i++)
        {
            var flag=G("Flag"+i).GetComponent<MaskableGraphic>();
            if (!flag || flag.raycastTarget || flag.canvasRenderer.GetMesh().vertexCount<90)
                Check(false,"flag missing "+i);
        }
        Check(count>=20,"dispatch labels and four ensigns "+name+" "+count);
        yield return Shot(name);
    }

    private static IEnumerator BuyAndSupply()
    {
        yield return Press(Key.N);
        Check(!LocalOrders.War && !GameObject.Find("CustomsReview"),"morning notice without remote trade");
        yield return InspectDispatch("morning");
        yield return Click("CustomsVillage");
        Check(LabelOf("Authority").Contains("海鸟"),"independent village colours");
        yield return Esc();
        Check(Time.timeScale==1 && !GameObject.Find("CustomsWindow"),"desk closes before pause");
        yield return MarketAt(IslandChart.Town);
        yield return Order("tobacco",false,2,423);
        yield return Order("timber",false,2,368);
        yield return Click("MarketClose");
        yield return UntilHull(()=>voyage.Tick>=10500,12000,21);
        Check(LocalOrders.War && LocalOrders.Inspection,"wartime patrol at noon");
        yield return Press(Key.F);
        yield return Click("MarketRow_tobacco");
        Check(!Available("MarketReview") && LabelOf("MarketResult").Contains("禁运"),"embargo blocks legal purchase");
        yield return Shot("embargo");
        yield return Order("timber",true,2,415);
        yield return Click("MarketClose");
        Check(SaveSystem.Standing(MaritimePower.Anchor)==4 && SaveSystem.Standing(MaritimePower.Gull)==-1 &&
            LocalOrders.RebateBps==100 && Damage.CargoKg==18,"timber award and duty relief");
        yield return Press(Key.N);
        yield return InspectDispatch("credited");
        yield return Esc();
        yield return Press(Key.F5);
    }

    private static IEnumerator PrivateDelivery(bool caught)
    {
        Check(LocalOrders.Inspection && LocalOrders.Reputation==4 && State.CurrentPlayer.Money==415 &&
            Damage.CargoKg==18,"same patrol checkpoint");
        if (!caught) yield return UntilHull(()=>voyage.Tick>=15100,5200,12);
        Check(LocalOrders.Inspection==caught,"actual patrol state");
        yield return Press(Key.N);
        Check(Available("CustomsReview"),"counter action available");
        yield return Click("CustomsReview");
        yield return Click("CustomsCancel");
        Check(Available("CustomsReview") && Damage.CargoKg==18 && State.CurrentPlayer.Money==415,
            "cancel leaves cargo and cash alone");
        yield return Click("CustomsReview");
        yield return new WaitForSecondsRealtime(.55f);
        yield return InspectDispatch("confirm");
        Check(Available("CustomsConfirm"),"explicit confirmation enabled");
        yield return Click("CustomsConfirm");
        yield return InspectDispatch("receipt");
        Check(State.CurrentShip.Cargo["tobacco"]==1 && Damage.CargoKg==9 &&
            LocalOrders.Reputation==(caught?-2:2),"one consignment and correct reputation");
        if (caught)
        {
            Check(LocalOrders.Detained && LocalOrders.Wanted && State.CurrentPlayer.Money==409,"customs-caught detained");
            long due=LocalOrders.ReleaseAt;
            yield return Esc();
            yield return Press(Key.F);
            Check(!Available("MarketReview") && LabelOf("MarketResult").Contains("暂扣"),"market refuses held goods");
            yield return Click("MarketClose");
            yield return UntilHull(()=>voyage.Tick>=due,1600,6);
            Check(!LocalOrders.Detained && LocalOrders.Wanted,"customs-caught released");
            yield return Press(Key.F);
            Check(Available("MarketReview"),"ordinary trade resumed after detention");
            yield return Click("MarketClose");
        }
        else
        {
            Check(!LocalOrders.Detained && !LocalOrders.Wanted && State.CurrentPlayer.Money>415,
                "covert sale proceeds "+State.CurrentPlayer.Money);
            yield return Esc();
        }
        yield return Press(Key.J);
        LogLayout();
        if (caught) Check(LabelOf("LogFoot").Contains("罚金 6"),"fine separate from tariff");
        yield return Shot("journal");
        yield return Esc();
        yield return Press(Key.F5);
    }

    private static IEnumerator CustomsStage()
    {
        bool first=mode=="customs-duty";
        yield return SelectTrialLocale(mode=="customs-pass");
        if (first)
        {
            yield return Click("BtnNewGame");
            G("CaptainInput").GetComponent<InputField>().text="信旗";
            yield return Click("BtnConfirm");
        }
        else yield return Click("BtnContinue");
        yield return Scene("InitialHarbor");
        DeliveryScene();
        if (first) yield return BuyAndSupply();
        else yield return PrivateDelivery(mode=="customs-caught");
    }
}
