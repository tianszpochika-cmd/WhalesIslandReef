using System;
using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using Whalebone.Gameplay;
using Whalebone.Gameplay.UI;
using Whalebone.Systems.Navigation;
using State=Whalebone.Systems.Save.GameState;

public sealed partial class VoyageProbe
{
    private static void DeliveryScene()
    {
        voyage=UnityEngine.Object.FindFirstObjectByType<HarborVoyage>();
        walker=UnityEngine.Object.FindFirstObjectByType<HarborWalker>();
    }

    private static void CheckSloop()
    {
        Check(State.CurrentShip.ShipTypeId=="sloop" && State.CurrentShip.Hull==150 &&
            State.CurrentShip.CrewCapacity==12 && State.CurrentShip.Cargo["sugar"]==10 &&
            State.CrewAgents.Count==1 && State.CurrentPlayer.Money==2086,
            "sloop retains 180kg cargo, one hand and the exact remainder");
        Check(G("SloopRig") && !GameObject.Find("FishingRig") && !GameObject.Find("WalkableDeck") &&
            UnityEngine.Object.FindObjectsByType<HarborVoyage>(FindObjectsSortMode.None).Length==1,
            "one active ship and one registered deck");
        Check(State.Voyage.Boat.ShipTypeId=="sloop" && State.Voyage.Boat.CargoMass==180,
            "loaded sloop snapshot");
    }

    private static IEnumerator SloopWalk(float x,float z)
    {
        var p=voyage.transform.TransformPoint(x,1.20f,z);
        yield return Walk(p.x,p.z,true);
    }

    private static IEnumerator BoardSloop(IslandSite site)
    {
        yield return Walk((float)site.LandingX,(float)site.LandingZ);
        yield return Walk((float)site.FootX,(float)site.FootZ-.1f);
        yield return Shot("pier");
        var plank=G("Gangplank").transform;
        yield return Walk(plank.position.x,plank.position.z);
        yield return SloopWalk(-1.15f,-1.63f);
        yield return SloopWalk(-1.15f,0);
        Check(walker.Mode=="deck" && walker.transform.parent==voyage.transform,"actual gangplank to new deck");
        yield return Shot("gate");
        yield return SloopWalk(-2.03f,0);
        yield return SloopWalk(-2.03f,-.81f);
        yield return SloopWalk(-3.96f,-.81f);
        yield return SloopWalk(-3.96f,0);
        yield return SloopWalk(-4.80f,0);
        Check(walker.AtHelm,"clear route around hatch to helm");
        yield return Press(Key.E);
        Check(walker.Steering && voyage.Docked==site,"player has sloop helm");
        yield return Shot("helm");
    }


    private static IEnumerator LeaveSloop(IslandSite site)
    {
        yield return Press(Key.E);
        Check(!walker.Steering && voyage.Docked==site,"released at "+site.Id);
        yield return SloopWalk(-3.96f,0);
        yield return SloopWalk(-3.96f,-.81f);
        yield return SloopWalk(-2.03f,-.81f);
        yield return SloopWalk(-2.03f,0);
        yield return SloopWalk(-1.15f,0);
        yield return SloopWalk(-1.15f,-1.63f);
        var p=G("Gangplank").transform.position;
        yield return Walk(p.x,p.z);
        yield return Walk((float)site.FootX,(float)site.FootZ-.1f);
        yield return Walk((float)site.LandingX,(float)site.LandingZ);
        Check(walker.Mode=="shore" && IslandChart.ShoreAt(walker.transform.position.x,
            walker.transform.position.z)==site,"new deck to pier at "+site.Id);
        yield return Shot("ashore");
    }

    // 再次登船后完全用键盘划出防波区。只加快测试时间，锚、舵权和转向仍经过玩家输入。
    private static IEnumerator TurnUnderOars()
    {
        yield return BoardSloop(IslandChart.Town);
        yield return Press(Key.Space);
        var start=voyage.Tick;
        Time.maximumDeltaTime=.65f;
        Time.timeScale=12;
        InputSystem.QueueStateEvent(keys,new KeyboardState(Key.LeftShift,Key.W));
        while(voyage.transform.position.x<34 && voyage.Tick-start<9000) yield return null;
        InputSystem.QueueStateEvent(keys,new KeyboardState());
        Time.timeScale=1;
        yield return Wait(5);
        Check(voyage.transform.position.x>=34,"cleared pier under oars");
        yield return Press(Key.Space);
        yield return Press(Key.F5);
        var rest=State.Voyage.Boat;
        Check(rest.IsAnchored && State.Voyage.BerthId==null,"stopped clear of pier");
        yield return Press(Key.Space);
        start=voyage.Tick;
        InputSystem.QueueStateEvent(keys,new KeyboardState(Key.LeftShift,Key.A));
        Time.timeScale=6;
        while(voyage.Tick-start<1200) yield return null;
        InputSystem.QueueStateEvent(keys,new KeyboardState());
        Time.timeScale=1;
        yield return Wait(4);
        yield return Press(Key.F5);
        var left=State.Voyage.Boat;
        double turn=rest.Heading-left.Heading;
        Check(turn>9 && turn<31 && Math.Abs(left.X-rest.X)<1 && Math.Abs(left.Z-rest.Z)<1,
            FormattableString.Invariant($"pivot under Shift+A: ticks={voyage.Tick-start} yaw={turn:F3} degrees"));
        yield return Shot("pivot");
    }

    // 每段都从上一进程存档继续。验证船舵、货物、岸上位置和跳板，无传送或跨港改档。
    private static IEnumerator SloopLeg()
    {
        var town=IslandChart.Town;
        var reef=IslandChart.Islet;
        var village=IslandChart.Village;
        bool first=mode=="delivery-reef";
        bool second=mode=="delivery-village";
        var from=first ? town : second ? reef : village;
        var to=first ? reef : second ? village : town;
        if (!first)
        {
            Check(walker.Mode=="shore" && State.Voyage.ShoreId==from.Id,"cold shore at "+from.Id);
            yield return BoardSloop(from);
        }
        yield return Choose(to,first ? "ChartMapIslet" : second ? "ChartVillage" : "ChartMapTown");
        yield return Navigate(from,to);
        yield return LeaveSloop(to);
        if (to!=reef)
        {
            yield return MarketAt(to);
            Check(LabelOf("MarketHold").Contains("120"),"sloop capacity at "+to.Id);
            yield return Click("MarketClose");
        }
        yield return Press(Key.F5);
        CheckSloop();
        Check(State.Voyage.ShoreId==to.Id && State.Voyage.BerthId==to.Id,"shore saved at "+to.Id);
    }

    private static IEnumerator Earnings()
    {
        bool current=mode=="delivery-warrant" || mode=="delivery-warrant-reload";
        bool payNow=mode=="delivery-earned" || mode=="delivery-warrant";
        int starting=current?2795:2862;
        int remainder=current?17:84;
        yield return SelectTrialLocale(payNow);
        yield return Click("BtnContinue");
        yield return Scene("InitialHarbor");
        DeliveryScene();
        Check(voyage.Docked==IslandChart.Town && State.CurrentPlayer.Name=="试航" &&
            State.CurrentShip.Cargo.Count==0 && State.CrewAgents.Count==1,"normal trading run returned");
        if (payNow)
        {
            Check(State.CurrentPlayer.Money==starting && State.CurrentShip.Hull==60 &&
                State.CurrentShip.ShipTypeId=="small_fishing","fully repaired old ship, earned funds");
            yield return MarketAt(IslandChart.Town);
            yield return Click("MarketYard");
            yield return TrialReady();
            Check(LabelOf("YardCredit").Contains("222") && LabelOf("YardDifference").Contains("2778"),
                "age adjustment after 20 days with full hull");
            var registration=State.CurrentShip.Id;
            var sceneId=voyage.gameObject.scene.handle;
            yield return Click("YardReview");
            yield return new WaitForSecondsRealtime(.62f);
            InspectDelivery("2778",remainder.ToString(),"0 kg");
            Check(G("DeliveryConfirm").GetComponent<Button>().interactable,"deliberate second press allowed");
            yield return Shot("review-en");
            yield return Click("DeliveryConfirm");
            float deadline=Time.realtimeSinceStartup+28;
            while((UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle==sceneId ||
                   Whalebone.Core.GameManager.Instance.IsLoading) && Time.realtimeSinceStartup<deadline) yield return null;
            yield return Scene("InitialHarbor");
            DeliveryScene();
            Check(voyage.gameObject.scene.handle!=sceneId && State.CurrentShip.Id==registration,"new hull, same registration");
        }
        Check(State.CurrentPlayer.Money==remainder && State.CurrentShip.ShipTypeId=="sloop" &&
            State.CurrentShip.Hull==150 && voyage.Connected && G("SloopRig"),"earned exchange retained");
        yield return Press(Key.J);
        LogLayout();
        Check(LabelOf("Value8")==remainder.ToString(),"all paid voyages preserved");
        yield return Shot("book");
        yield return Esc();
        if (payNow)
        {
            yield return BoardSloop(IslandChart.Town);
            yield return Press(Key.F5);
            Check(State.Voyage.Mode=="helm","helm retained after normal trade");
        }
        else Check(walker.Steering,"real earnings helm after restart");
    }

    private static IEnumerator DeliveryStage()
    {
        if (mode=="delivery-earned" || mode=="delivery-earned-reload" ||
            mode=="delivery-warrant" || mode=="delivery-warrant-reload")
        {
            yield return Earnings();
            yield break;
        }
        yield return SelectTrialLocale(false);
        bool seed=mode=="delivery-seed";
        bool starter=mode=="delivery-starter";
        if (seed || starter)
        {
            yield return Click("BtnNewGame");
            G("CaptainInput").GetComponent<InputField>().text="蓝湾";
            yield return Click("BtnConfirm");
        }
        else
        {
            yield return Click("BtnContinue");
            if (mode=="delivery-pay")
            {
                Check(G("MigrationPanel") && EventSystem.current.currentSelectedGameObject.name=="MigrationCancel",
                    "explicit legacy lab upgrade");
                yield return new WaitForSecondsRealtime(.5f);
                yield return Click("MigrationConfirm");
            }
        }
        yield return Scene("InitialHarbor");
        DeliveryScene();
        string file=Path.Combine(root,"save.db");
        if (seed)
        {
            Check(State.CurrentPlayer.Money==500 && State.CurrentShip.ShipTypeId=="small_fishing" &&
                State.CrewAgents.Count==1,"unmodified base save");
            yield break;
        }
        var town=IslandChart.Town;
        if (mode=="delivery-pay" || starter)
        {
            yield return MarketAt(town);
            if(!starter) yield return Order("sugar",false,10,4861);
            yield return Click("MarketYard");
            yield return TrialReady();
            var prior=File.ReadAllBytes(file);
            if (starter)
            {
                Check(!G("YardReview").GetComponent<Button>().interactable,"insufficient funds disable review");
                yield return Click("YardReview");
                Check(!GameObject.Find("Delivery") && prior.SequenceEqual(File.ReadAllBytes(file)) &&
                    State.CurrentPlayer.Money==500,"ineligible purchase cannot charge");
                yield return Shot("unfunded");
                yield break;
            }
            var oldId=State.CurrentShip.Id;
            var hand=State.CrewAgents.Single().Id;
            var oldScene=voyage.gameObject.scene.handle;
            yield return Click("YardReview");
            InspectDelivery();
            yield return Shot("review");
            yield return Esc();
            Check(GameObject.Find("Shipyard") && !GameObject.Find("Delivery") &&
                prior.SequenceEqual(File.ReadAllBytes(file)) && State.CurrentPlayer.Money==4861,"cancel is read-only");
            yield return Click("YardReview");
            yield return Click("DeliveryConfirm");
            Check(GameObject.Find("Delivery") && State.CurrentPlayer.Money==4861,"rapid repeat cannot purchase");
            yield return new WaitForSecondsRealtime(.62f);
            yield return Click("DeliveryConfirm");
            float deadline=Time.realtimeSinceStartup+28;
            while((UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle==oldScene ||
                   Whalebone.Core.GameManager.Instance.IsLoading) && Time.realtimeSinceStartup<deadline) yield return null;
            yield return Scene("InitialHarbor");
            DeliveryScene();
            Check(voyage.gameObject.scene.handle!=oldScene && oldId==State.CurrentShip.Id && State.CrewAgents.Single().Id==hand,
                "remounted world retained registration and crew identity");
            CheckSloop();
            Check(walker.Mode=="shore" && voyage.Connected,"still ashore with new gangplank");
            yield return Press(Key.F);
            Check(G("MarketPanel") && !GameObject.Find("MarketYard") && LabelOf("MarketHold").Contains("120") &&
                LabelOf("MarketHull").Contains("9000"),"new holds and no second exchange");
            yield return Shot("capacity");
            yield return Click("MarketClose");
            yield return Press(Key.J);
            LogLayout();
            Check(G("CaptainsLog").GetComponentsInChildren<Text>().Any(t=>t.text.Contains("2775")) &&
                LabelOf("Value8")=="2086","shipyard outflow in voyage books");
            yield return Shot("book");
            yield return Esc();
            yield return BoardSloop(town);
            yield return Press(Key.E);
            yield return CheckFishing();
            yield return Press(Key.E);
            Check(walker.Steering,"helm after fishing");
            yield return Press(Key.F5);
            Check(State.Voyage.Mode=="helm" && State.Voyage.BerthId==town.Id,"saved on new helm");
            yield break;
        }
        CheckSloop();
        if (mode=="delivery-turn")
        {
            yield return TurnUnderOars();
            yield break;
        }
        if (mode=="delivery-reef" || mode=="delivery-village" || mode=="delivery-home")
        {
            yield return SloopLeg();
            yield break;
        }
        Check(Stock("fish")==1,"catch survived restart");
        Check(walker.Steering,"cold restore of helm");
        if (mode=="delivery-launch")
        {
            Check(voyage.Docked==town && G("Gangplank"),"launch at proper berth");
            yield return Press(Key.Space);
            yield return Press(Key.W,1.9f);
            Time.timeScale=8;
            var deadline=voyage.Tick+9000;
            while (voyage.transform.position.x<32 && voyage.Tick<deadline) yield return null;
            Time.timeScale=1;
            Check(voyage.transform.position.x>=32 && !GameObject.Find("Gangplank"),"sloop at sea");
            yield return Press(Key.F5);
            yield return Shot("away");
            Check(State.Voyage.Boat.CargoMass==180 && State.Voyage.BerthId==null,"saved at sea");
        }
        else
        {
            Check(State.Voyage.BerthId==null && voyage.transform.position.x>=32,"cold reload at sea");
            yield return Press(Key.M);
            Check(Time.timeScale==0 && G("HarborChartPanel"),"chart shows sloop");
            yield return Shot("chart");
            yield return Esc();
            yield return Press(Key.S,2f);
            yield return Press(Key.F5);
            Check(State.Voyage.Boat.ShipTypeId=="sloop" && State.CurrentPlayer.Money==2086,"second save no double pay");
        }
    }

    private static void InspectDelivery(string due="2775",string after="2086",string cargo="180")
    {
        Check(EventSystem.current.currentSelectedGameObject.name=="DeliveryCancel" &&
            LabelOf("TransferAmount").Contains(due) && LabelOf("TransferBalance").Contains(after) &&
            LabelOf("TransferManifest").Contains(cargo),"safe focus, amount and cargo");
        Canvas.ForceUpdateCanvases();
        foreach(var field in G("Delivery").GetComponentsInChildren<Text>())
            if(field.preferredHeight>field.rectTransform.rect.height+2)
                throw new InvalidDataException("Delivery text clipped: "+field.name);
    }
}
