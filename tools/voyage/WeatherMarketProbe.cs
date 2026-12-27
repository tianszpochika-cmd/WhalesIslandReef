using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using Whalebone.Gameplay;
using Whalebone.Systems.Navigation;
using State = Whalebone.Systems.Save.GameState;

/// <summary>只注入外部 Windows 回放包。让天气自然跨过报价档位，价差舍入为零时仍需再次确认。</summary>
public sealed partial class VoyageProbe
{
    private static void MarketWeatherLayout()
    {
        Canvas.ForceUpdateCanvases();
        foreach (var label in G("MarketPanel").GetComponentsInChildren<Text>())
        {
            if (string.IsNullOrEmpty(label.text)) continue;
            if (label.cachedTextGenerator.characterCountVisible==0 ||
                label.preferredHeight > label.rectTransform.rect.height+2)
                throw new System.InvalidOperationException("Text clipped: "+label.name+" "+label.preferredHeight);
        }
        var left=G("MarketHold").GetComponent<RectTransform>();
        var center=G("MarketWeather").GetComponent<RectTransform>();
        var right=G("MarketHull").GetComponent<RectTransform>();
        float MinX(RectTransform rect) => rect.anchoredPosition.x+rect.rect.xMin;
        float MaxX(RectTransform rect) => rect.anchoredPosition.x+rect.rect.xMax;
        Check(MaxX(left)<MinX(center) && MaxX(center)<MinX(right),"weather fits between hold and load");
        Check(true,"weather text fits");
    }

    private static IEnumerator WeatherCounter()
    {
        bool resume=mode=="prices-load";
        if (resume) yield return Click("BtnContinue");
        else
        {
            yield return Click("BtnNewGame");
            G("CaptainInput").GetComponent<InputField>().text="信风";
            yield return Click("BtnConfirm");
        }
        yield return Scene("InitialHarbor");
        voyage=UnityEngine.Object.FindFirstObjectByType<HarborVoyage>();
        walker=UnityEngine.Object.FindFirstObjectByType<HarborWalker>();
        if (resume)
        {
            Check(State.CurrentPlayer.Money==487 && State.CurrentShip.Cargo["sugar"]==1,"one saved purchase");
            yield return MarketAt(IslandChart.Town);
            yield return WaitTick(24000);
            yield return Click("MarketReview");
            Check(LabelOf("SlipDetail").Contains("108%") && LabelOf("MarketWeather").Contains("低能见度"),"fog affects current quote");
            MarketWeatherLayout();
            yield return Shot("fog");
            yield return Esc();
            yield return WaitTick(33000);
            var atWind=File.ReadAllBytes(Path.Combine(root,"save.db"));
            yield return Click("MarketNews");
            Check(LabelOf("LocalTerms").Contains("112%"),"news uses wind factor");
            CounterLayout();
            yield return Shot("wind");
            yield return Esc();
            Check(atWind.SequenceEqual(File.ReadAllBytes(Path.Combine(root,"save.db"))),"wind inquiry is read-only");
            Check(LabelOf("MarketWeather").Contains("112%") && State.CurrentPlayer.Money==487,"refreshed board agrees without charge");
            yield break;
        }
        yield return MarketAt(IslandChart.Town);
        var file=Path.Combine(root,"save.db");
        var before=File.ReadAllBytes(file);
        yield return WaitTick(2250);
        yield return Click("MarketReview");
        var offered=voyage.Tick;
        Check(LabelOf("SlipDetail").Contains("天气未影响货价"),"normal band");
        var original=LabelOf("SlipTotal");
        yield return WaitTick(2700);
        Check(voyage.Tick-offered<650,"confirmation within old time window");
        yield return Click("MarketConfirm");
        Check(!GameObject.Find("MarketConfirm") && LabelOf("SlipDetail").Contains("天气") &&
              State.CurrentPlayer.Money==500 && before.SequenceEqual(File.ReadAllBytes(file)),"stale weather, no payment");
        yield return Shot("stale");
        yield return Click("MarketAgain");
        yield return Click("MarketReview");
        Check(LabelOf("MarketWeather").Contains("104%") && LabelOf("SlipDetail").Contains("104%") &&
              LabelOf("SlipTotal")==original,"same amount requires new weather consent");
        MarketWeatherLayout();
        yield return Shot("rain");
        yield return Click("MarketConfirm");
        Check(State.CurrentPlayer.Money==487 && State.CurrentShip.Cargo["sugar"]==1 &&
              LabelOf("SlipDetail").Contains("104%"),"one rain receipt with factor");
        yield return Shot("paid");
    }
}
