using System;
using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UI;
using Whalebone.Gameplay;
using Whalebone.Gameplay.UI;
using Whalebone.Systems.Navigation;
using State = Whalebone.Systems.Save.GameState;

public sealed partial class VoyageProbe
{
    private static void InspectYardLabels()
    {
        Canvas.ForceUpdateCanvases();
        foreach (var t in G("Shipyard").GetComponentsInChildren<Text>())
        {
            if (!string.IsNullOrEmpty(t.text) &&
                (t.cachedTextGenerator.characterCountVisible==0 || t.preferredHeight>t.rectTransform.rect.height+2))
                throw new InvalidDataException($"Clipped yard text {t.name} {t.preferredHeight} {t.text}");
        }
        Check(true,"shipyard text fits");
    }

    private static IEnumerator TrialReady()
    {
        float deadline=Time.realtimeSinceStartup+12;
        while (!LabelOf("TrialNote").Contains("5 ") && Time.realtimeSinceStartup<deadline)
            yield return null;
        Check(LabelOf("TrialNote").Contains("5 "),"comparison arrived at 300 seconds");
        InspectYardLabels();
    }

    private static IEnumerator YardStage()
    {
        bool fresh=mode=="yard-first";
        yield return SelectTrialLocale(!fresh);
        if (fresh)
        {
            yield return Click("BtnNewGame");
            G("CaptainInput").GetComponent<InputField>().text="小鹭";
            yield return Click("BtnConfirm");
        }
        else yield return Click("BtnContinue");
        yield return Scene("InitialHarbor");
        voyage=UnityEngine.Object.FindFirstObjectByType<HarborVoyage>();
        walker=UnityEngine.Object.FindFirstObjectByType<HarborWalker>();
        yield return MarketAt(IslandChart.Town);
        Check(Localization.IsEnglish!=fresh,"target language");
        var db=Path.Combine(root,"save.db");
        var first=File.ReadAllBytes(db);
        string id=State.CurrentShip.Id;
        var start=walker.transform.position;
        var ship=voyage.transform.position;
        yield return Click("MarketYard");
        yield return TrialReady();
        Check(LabelOf("YardCredit").Contains("3000") && LabelOf("YardCredit").Contains("225") &&
            LabelOf("YardDifference").Contains("2775"),"age and durability estimate");
        Check(!G("StudyCamera").GetComponent<Camera>().enabled && G("YardSloop").GetComponentsInChildren<Renderer>().Length==9 &&
            G("YardSloop").GetComponentsInChildren<Collider>().All(c=>!c.enabled) &&
            G("YardViewport").GetComponent<RawImage>().texture,"isolated sloop inspection");
        var expected=fresh ? new[]{"757","1069"} : new[]{"754","1068"};
        Check(expected.All(x=>LabelOf("TrialNote").Contains(x)) &&
            LabelOf("TrialFishing").Contains(fresh?"0.265":"0.301") &&
            LabelOf("TrialSloop").Contains(fresh?"1.600":"1.604"),"same cargo draft and distance");
        Check(LabelOf("FishingSpeed").Contains("2.56") && LabelOf("SloopSpeed").Contains("4.02"),
            "table shows final downwind speed");
        yield return Shot("sloop");
        yield return Click("YardView1");
        yield return Shot("deck");
        yield return Click("YardView2");
        yield return Shot("helm");
        var camera=G("StudyCamera").GetComponent<Camera>();
        var angle=camera.transform.rotation;
        var screen=RectTransformUtility.WorldToScreenPoint(null,G("YardViewport").transform.position);
        for (int i=0;i<=6;i++)
        {
            InputSystem.QueueStateEvent(pointer,new MouseState { position=screen+new Vector2(i*18,i*5),
                delta=new Vector2(18,5) }.WithButton(MouseButton.Left));
            yield return Wait(2);
        }
        InputSystem.QueueStateEvent(pointer,new MouseState {position=screen});
        yield return Wait(3);
        Check(Quaternion.Angle(camera.transform.rotation,angle)>5,"pointer rotates view");
        yield return Click("YardView0");
        yield return Click("TrialLoad2");
        yield return TrialReady();
        Check(LabelOf("TrialSloop").Contains("1.819") && LabelOf("TrialLoadText").Contains("9000"),"loaded draft");
        yield return Shot("laden");
        yield return Click("TrialWind1");
        yield return Click("TrialLoad0");
        yield return TrialReady();
        Check(LabelOf("TrialNote").Contains("507") && LabelOf("TrialNote").Contains("763"),"cancelled run never replaces beam trial");
        yield return Shot("beam");
        yield return Esc();
        yield return Wait(4);
        Check(!GameObject.Find("Shipyard") && !GameObject.Find("ShipyardStudy") &&
            G("MarketReview") && !GameObject.Find("PausePanel"),"escape closes view only");
        yield return Click("MarketYard");
        yield return Click("YardReturn");
        yield return Wait(3);
        Check(!GameObject.Find("StudyCamera") && State.CurrentShip.Id==id && State.CurrentShip.ShipTypeId=="small_fishing" &&
            State.CurrentPlayer.Money==(fresh?500:361) && State.CrewAgents.Count==1 &&
            Vector3.Distance(start,walker.transform.position)<.001 && Mathf.Abs(ship.x-voyage.transform.position.x)<.001 &&
            first.SequenceEqual(File.ReadAllBytes(db)),"no transfer or payment, preview disposed");
        if (fresh)
        {
            yield return Order("sugar",false,10,361);
            yield return Click("MarketClose");
            yield return Press(Key.F5);
        }
    }
}
