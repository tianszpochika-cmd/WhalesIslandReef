using System;
using System.IO;
using System.Linq;
using System.Collections;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Whalebone.Gameplay;
using State = Whalebone.Systems.Save.GameState;

/// <summary>只用游戏输入通过门、楼梯与吧台。夜间加速仅调整测试时钟倍率。</summary>
public sealed partial class VoyageProbe
{
    private static IEnumerator AtInn(Transform inn,float x,float z)
    {
        var point=inn.TransformPoint(x,0,z);
        yield return Walk(point.x,point.z);
    }

    private static IEnumerator LookAlong(float yaw)
    {
        var at=new Vector2(Screen.width*.45f,Screen.height*.42f);
        InputSystem.QueueStateEvent(pointer,new MouseState {position=at}.WithButton(MouseButton.Right));
        yield return Wait(2);
        for (int i=0;i<3;i++)
        {
            float error=Mathf.DeltaAngle(Camera.main.transform.eulerAngles.y,yaw);
            if (Mathf.Abs(error)<1) break;
            InputSystem.QueueStateEvent(pointer,new MouseState {position=at,delta=new Vector2(
                error/.15f,0)}.WithButton(MouseButton.Right));
            yield return new WaitForSecondsRealtime(.70f);
        }
        InputSystem.QueueStateEvent(pointer,new MouseState {position=at});
        yield return new WaitForSecondsRealtime(.52f);
    }

    private static IEnumerator InnStage()
    {
        bool first=mode=="inn-enter";
        if (first)
        {
            yield return Click("BtnNewGame");
            G("CaptainInput").GetComponent<InputField>().text="远岬";
            yield return Click("BtnConfirm");
        }
        else yield return Click("BtnContinue");
        yield return Scene("InitialHarbor");
        voyage=UnityEngine.Object.FindFirstObjectByType<HarborVoyage>();
        walker=UnityEngine.Object.FindFirstObjectByType<HarborWalker>();
        var inn=G("TownIsland").transform.Find("Tavern");
        var lamp=inn.Find("Lights/SignLamp").GetComponent<Light>();
        Check(inn && inn.Find("Walkable").GetComponentsInChildren<BoxCollider>().Length==5,
            "five walkable supports and unique building");
        Check(G("InnkeeperDisplay").GetComponent<SkinnedMeshRenderer>().enabled &&
            G("DoorKeeper") && State.CrewAgents.Count==(first ? 1 : 2),"local staff outside ship roster");
        if (first)
        {
            yield return MarketAt(Whalebone.Systems.Navigation.IslandChart.Town);
            yield return Click("MarketClose");
            yield return Walk(.5f,-10.85f);
            yield return LookAlong(142);
            yield return Shot("uphill");
            yield return Walk(2.86f,-14.18f);
            yield return AtInn(inn,0,-4.55f);
            yield return Press(Key.F);
            Check(!GameObject.Find("CaptainsLog") && !GameObject.Find("MarketPanel"),"no remote hire from stairs");
            yield return LookAlong(142);
            yield return Shot("porch");
            yield return AtInn(inn,0,-1.76f);
            Check(Mathf.Abs(inn.InverseTransformPoint(walker.transform.position).y)<.06f,"ascended real stair surfaces");
            yield return AtInn(inn,0,.12f);
            yield return Wait(12);
            Check(!lamp.enabled && inn.Find("Lights/BarLamp").GetComponent<Light>().enabled,"daylight lamp state");
            yield return Shot("bar");
            var file=Path.Combine(root,"save.db");
            var prior=File.ReadAllBytes(file);
            yield return Press(Key.F);
            LogLayout();
            Check(LabelOf("LogSubject").Contains("契约") && G("LogSubmit"),"bar opens hiring desk");
            yield return Click("LogSubmit");
            yield return Esc();
            Check(State.CrewAgents.Count==1 && prior.SequenceEqual(File.ReadAllBytes(file)),"no sign or charge on cancel");
            yield return Click("LogSubmit");
            yield return new WaitForSecondsRealtime(.47f);
            yield return Click("LogSubmit");
            Check(State.CrewAgents.Count==2 && State.CurrentPlayer.Money==500 && !GameObject.Find("LogSubmit"),
                "contract registered once");
            yield return Shot("hired");
            yield return Esc();
            yield return Press(Key.F5);
            Check(State.Voyage.Mode=="shore" && State.Voyage.ShoreId=="santa_margarita","saved inside the tavern");
            yield break;
        }
        var p=inn.InverseTransformPoint(walker.transform.position);
        Check(Mathf.Abs(p.x)<.16f && Mathf.Abs(p.z-.12f)<.16f && Mathf.Abs(p.y)<.04f,
            "restored at bar, no relocation to market");
        Check(State.CrewAgents.Count(h=>h.DisplayName=="Mateo")==1,"no duplicate after reload");
        yield return Press(Key.F);
        Check(!GameObject.Find("LogSubmit") && LabelOf("LogNote").Contains("已经签约"),"no duplicate hire at bar");
        yield return Esc();
        yield return WaitTick(31000);
        Check(lamp.enabled && voyage.Tick>30000,"tavern lamps at night and ration clock advanced");
        var shower=GameObject.Find("Harbor rain");
        if (shower)
        {
            var drops=shower.GetComponent<MeshRenderer>().sharedMaterial;
            var inside=drops.GetMatrix("_TavernSpace").MultiplyPoint3x4(walker.transform.position);
            var outside=drops.GetMatrix("_TavernSpace").MultiplyPoint3x4(inn.TransformPoint(0,0,-4.55f));
            Check(drops.GetVector("_Shower").w>.5f && Mathf.Abs(inside.z)<.3f && outside.z<-4.5f,
                "active rain shelter follows rotated tavern and leaves front steps exposed");
        }
        yield return Shot("evening");
        yield return AtInn(inn,0,-1.76f);
        yield return AtInn(inn,0,-4.55f);
        Check(walker.transform.position.y<2.85f,"returned to sand on foot");
        yield return LookAlong(142);
        yield return Shot("night");
        yield return Walk(2.86f,-14.18f);
        yield return Walk(.5f,-10.85f);
        yield return MarketAt(Whalebone.Systems.Navigation.IslandChart.Town);
        yield return Click("MarketClose");
        yield return Press(Key.F5);
        Check(State.CurrentPlayer.Money==500 && State.CrewAgents.Count==2,"roster and cash stable at market");
    }
}
