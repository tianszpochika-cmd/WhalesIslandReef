using System;
using System.Collections;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UI;
using Whalebone.Systems.Combat;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;
using State=Whalebone.Systems.Save.GameState;

public sealed partial class VoyageProbe
{
    private static SaveSystem.SavedSeaHost Encounter=>voyage.TestSea;
    private static IEnumerator ReadOrders(string name)
    {
        yield return new WaitForSecondsRealtime(.15f);
        Canvas.ForceUpdateCanvases();
        int labels=0;
        foreach (var label in G("Engagement").GetComponentsInChildren<Text>())
        {
            if (string.IsNullOrWhiteSpace(label.text)) continue;
            var r=label.rectTransform.rect;
            if (label.cachedTextGenerator.characterCountVisible==0 || label.preferredHeight>r.height+2 ||
                label.text.Any(c=>!char.IsWhiteSpace(c) && !label.font.HasCharacter(c)))
                Check(false,"unreadable "+label.name+" "+label.text+" height="+label.preferredHeight+" rect="+r);
            var corners=new Vector3[4];
            label.rectTransform.GetWorldCorners(corners);
            foreach (var corner in corners)
            {
                var p=RectTransformUtility.WorldToScreenPoint(null,corner);
                if (p.x< -2 || p.x>Screen.width+2 || p.y< -2 || p.y>Screen.height+2)
                    Check(false,"label outside screen "+label.name);
            }
            labels++;
        }
        if (Encounter.Active && Encounter.Read().Visible)
        {
            var cam=Camera.main;
            var other=G("HarborRival").transform;
            foreach(var ship in new[]{voyage.transform,other})
            {
                var p=cam.WorldToViewportPoint(ship.position+Vector3.up*4);
                Check(p.z>0 && p.x>.08f && p.x<.595f && p.y>.18f && p.y<.84f,"ships in frame "+ship.name+" "+p);
                foreach (float end in new[]{-6.34f,6.34f})
                {
                    var tip=cam.WorldToViewportPoint(ship.TransformPoint(end,1,0));
                    Check(tip.z>0 && tip.x>.015f && tip.x<.615f && tip.y>.025f && tip.y<.975f,
                        "clear hull extremity "+ship.name+" "+end+" "+tip);
                }
            }
        }
        Check(labels>=6,"orders "+name+" labels "+labels);
        yield return Shot(name);
    }

    private static IEnumerator PennantEquip()
    {
        CheckSloop();
        yield return LeaveSloop(IslandChart.Town);
        yield return MarketAt(IslandChart.Town);
        yield return Click("MarketClose");
        yield return Press(Key.V);
        yield return ReadOrders("armory");
        yield return Click("SeaOrder");
        yield return Esc();
        Check(State.CurrentPlayer.Money==2086 && !Encounter.Equipped && Time.timeScale==1,"cancel before pay");
        yield return Press(Key.V);
        yield return Click("SeaOrder");
        yield return new WaitForSecondsRealtime(.58f);
        yield return ReadOrders("bill");
        Check(Available("SeaConfirm"),"gun review shows payment");
        int scene=voyage.gameObject.scene.handle;
        yield return Click("SeaConfirm");
        float limit=Time.realtimeSinceStartup+25;
        while ((UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle==scene ||
               Whalebone.Core.GameManager.Instance.IsLoading) && Time.realtimeSinceStartup<limit) yield return null;
        yield return Scene("InitialHarbor");
        DeliveryScene();
        Check(voyage.gameObject.scene.handle!=scene && State.CurrentPlayer.Money==1966 &&
            Encounter.Equipped && Encounter.Solid==4 && Encounter.Chain==2 && Encounter.Grape==2,
            "one pair delivered with stock, original purse debited once");
        yield return Press(Key.V);
        Check(Available("SeaPost"),"able to change duty at anchor");
        yield return Click("SeaPost");
        Check(Encounter.Gunner!=null && State.CrewAgents.Single().Role=="gunner","veteran accepted gun duty");
        yield return ReadOrders("duty");
        yield return Esc();
        yield return BoardSloop(IslandChart.Town);
        if (voyage.Tick<3000) yield return UntilHull(()=>voyage.Tick>=3000,3000,16);
        yield return Press(Key.Space);
        InputSystem.QueueStateEvent(keys,new KeyboardState(Key.LeftShift,Key.W));
        yield return Wait(3);
        yield return UntilHull(()=>Encounter.Active,24000,26);
        InputSystem.QueueStateEvent(keys,new KeyboardState());
        yield return Wait(2);
        yield return Press(Key.Space);
        Check(Encounter.Active && Encounter.Opponent!=null && Encounter.Read().Visible &&
            Encounter.Read().Bearing<0 && Encounter.Read().Distance<35,"visible on port side "+Encounter.Read().Bearing);
        yield return Shot("contact");
        yield return Press(Key.V);
        yield return ReadOrders("sight");
        yield return Click("SeaSolid");
        yield return UntilHull(()=>Encounter.Read().Slots[0].Progress>=75,1500,4);
        yield return ReadOrders("loading");
        yield return Press(Key.F5);
        var slot=Encounter.Read().Slots[0];
        Check(slot.Progress>60 && slot.Progress<slot.Required && slot.Round==Ammunition.Solid,"live partial load "+slot.Progress);
    }

    private static IEnumerator PennantTerms()
    {
        for(int i=0;i<4;i++)
        {
            if (i>0) yield return Click("SeaSolid");
            yield return UntilHull(()=>Encounter.Read().Slots[0].Ready && Encounter.Read().Slots[0].Score>=5 &&
                voyage.TestWeather.Rain<=.25,2300,4);
            yield return new WaitForSecondsRealtime(.11f);
            if (i==0) yield return ReadOrders("ready");
            Check(Available("SeaFire") && Encounter.Read().Slots[0].CanFire,"ready "+i);
            long requested=voyage.Tick;
            yield return Click("SeaFire");
            Check(Encounter.PlayerShotTick>requested && Encounter.PlayerHit==1 && Encounter.Solid==3-i && Encounter.EnemyHull==73-i*12,
                "shot "+(i+1)+" tick "+voyage.Tick+" hull "+Encounter.EnemyHull+" shot tick "+Encounter.PlayerShotTick);
            if (i==0) yield return Shot("hit");
        }
        Check(Encounter.Read().EnemySurrendered,"colours struck");
        yield return ReadOrders("terms");
    }

    private static IEnumerator PennantFight()
    {
        yield return PennantTerms();
        yield return Click("SeaTake");
        Check(Encounter.Result==BattleOutcome.Prize && State.CurrentShip.Cargo["rum"]==3 &&
            Damage.CargoKg==252 && !Encounter.Active,"prize acquired once");
    }

    private static IEnumerator PennantStage()
    {
        yield return SelectTrialLocale(mode=="pennant-prize");
        yield return Click("BtnContinue");
        yield return Scene("InitialHarbor");
        DeliveryScene();
        if (mode=="pennant-ready") { yield return PennantEquip(); yield break; }
        Check(Encounter.Active && Encounter.Solid==4 && Encounter.Read().Slots[0].Progress>=60 &&
            Encounter.Read().Slots[0].Round==Ammunition.Solid && Encounter.Gunner!=null,"partial load and station persisted");
        yield return Press(Key.K);
        Check(!voyage.Away && Encounter.Active,"tender blocked during engagement");
        yield return Press(Key.V);
        yield return ReadOrders("continue");
        if (mode=="pennant-prize") yield return PennantFight();
        else
        {
            yield return Click("SeaYield");
            yield return Click("SeaBack");
            Check(Encounter.Active && Encounter.Ransom==3,"back before surrender");
            yield return Click("SeaYield");
            yield return new WaitForSecondsRealtime(.53f);
            yield return ReadOrders("surrender");
            yield return Click("SeaGive");
            Check(!Encounter.Active && Encounter.Result==BattleOutcome.Surrender && State.CurrentShip.Cargo["sugar"]==7 &&
                Damage.CargoKg==126 && Encounter.Solid==4,"gave three sugar, returned loaded shot");
        }
        yield return Wait(5);
        Check(!GameObject.Find("Engagement") && Time.timeScale==1 && State.CurrentPlayer.Money==1966,"returned to helm");
        yield return Press(Key.J);
        LogLayout();
        Check(LabelOf("LogFoot").Contains("120"),"armament appears in voyage log");
        yield return Shot("log");
        yield return Esc();
        yield return Press(Key.F5);
    }
}
