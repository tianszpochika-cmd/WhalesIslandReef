using System;
using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UI;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;
using State=Whalebone.Systems.Save.GameState;

// 仅进入独立 Windows 测试副本。新游戏从 500 银币开局，等待实际强风，使用键鼠操作而非移动船体。
public sealed partial class VoyageProbe
{
    private static HullReadings Damage => voyage.TestDamage;
    private static bool Available(string button) => G(button).GetComponent<Button>().interactable;

    private static IEnumerator HullShot(string name)
    {
        yield return new WaitForSecondsRealtime(.21f);
        var check=HullReadability.Inspect(name);
        Debug.Log("[HullPage] "+check);
        yield return Shot(name);
    }

    private static IEnumerator UntilHull(Func<bool> complete,long steps,float speed=6)
    {
        var until=voyage.Tick+steps;
        float deadline=Time.realtimeSinceStartup+85;
        Time.maximumDeltaTime=.48f;
        Time.timeScale=speed;
        while (!complete() && voyage.Tick<until && Time.realtimeSinceStartup<deadline) yield return null;
        Time.timeScale=1;
        Check(complete(),"condition met at "+voyage.Tick+" / "+Damage.Hull+" hp / "+Damage.Water+" kg");
    }

    private static IEnumerator HullSeed()
    {
        yield return Press(Key.H);
        Check(!Available("HullTow") && !Available("HullPatch") && !Available("HullPump") &&
            !Available("HullSalvage"),"no free repair or salvage on intact ship");
        yield return HullShot("intact");
        yield return Esc();
        Check(!GameObject.Find("HullPanel") && Time.timeScale==1,"board dismissed without pause");
        yield return MarketAt(IslandChart.Town);
        yield return Order("sugar",false,10,361);
        yield return Click("MarketClose");
        yield return Board(IslandChart.Town);
        yield return UntilHull(()=>voyage.Tick>=33000,34000,30);
        Check(voyage.Tick<33600 && State.CurrentShip.Hull==60 && Damage.Water==0,
            "waited for gale in port with 180 kg, no damage at anchor");
        yield return Press(Key.F5);
        Check(State.Voyage.Mode=="helm" && State.Voyage.Boat.IsAnchored,"branch checkpoint");
    }

    private static IEnumerator StrikePier()
    {
        Check(walker.Steering && State.CurrentShip.Hull==60 && Damage.CargoKg==180,"registered boat with sugar");
        yield return Press(Key.Space);
        yield return Press(Key.W,1.95f);
        yield return UntilHull(()=>Damage.Hull<60,670,1);
        Check(Damage.SpeedAtImpact>=3500 && Damage.Leak==60 && Damage.Side==1 && Damage.Hull==0,
            "starboard breach on real pier at "+Damage.SpeedAtImpact+" mm/s");
        yield return Press(Key.Space);
        Check(Damage.Anchored,"able to stop against pier");
        yield return Press(Key.S,1.85f);
        yield return Press(Key.H);
        Check(Available("HullPatch") && !Available("HullPump") && !Available("HullTow"),"patch first");
        yield return HullShot("breach");
    }

    private static IEnumerator AvertLoss()
    {
        yield return Click("HullPatch");
        Check(Damage.Job==HullWork.Patch,"patch started");
        yield return HullShot("work");
        yield return Press(Key.H);
        yield return Press(Key.F5);
        Check(Damage.Job==HullWork.Patch && Damage.Water>0,"saved with work in progress");
    }

    private static IEnumerator FinishRepair()
    {
        Check(Damage.Job==HullWork.Patch && Damage.Water>0,"patch resumed from saved step");
        yield return Press(Key.H);
        yield return UntilHull(()=>Damage.Patched,340,2);
        yield return HullShot("sealed");
        Check(Available("HullPump") && !Available("HullPatch"),"sealed hold ready for pump");
        yield return Click("HullPump");
        Check(Damage.Job==HullWork.Pump,"pump started");
        yield return HullShot("pump");
        yield return UntilHull(()=>Damage.Water==0,1200);
        yield return HullShot("dry");
        Check(Damage.Hull==0 && Damage.Patched && Damage.CargoKg==180 && Damage.Leak==0 &&
            State.CurrentPlayer.Money==361,"patch does not credit hull or money, cargo retained");
        yield return Click("HullClose");
        yield return Press(Key.F5);
    }

    private static IEnumerator Sink()
    {
        yield return Esc();
        yield return UntilHull(()=>Damage.Exposure==DeckExposure.Sliding,1600);
        Check(!GameObject.Find("HullPanel") && Damage.CargoKg==180,"more than 25 degrees, before loss");
        yield return UntilHull(()=>Damage.Heel>36,700,3);
        yield return Wait(6);
        Check(G("DeckCargo").transform.localPosition.z<-.08f && Damage.CargoKg==180,
            "deck parcel slides to starboard above 25 degrees");
        yield return Shot("heel");
        yield return UntilHull(()=>Damage.CargoKg<180,1500,3);
        Check(Damage.CargoKg==162 && Damage.Units==1,"one unit lost before wreck");
        yield return Press(Key.H);
        yield return HullShot("adrift");
        yield return UntilHull(()=>Damage.Sunk,1700,3);
        yield return HullShot("sunk");
        long tick=voyage.Tick;
        Check(!GameObject.Find("DeckCargo") && Damage.CargoKg==0 && State.CurrentPlayer.Money==361 && Available("HullTow"),"wreck held, no cash reset");
        yield return Esc();
        yield return Press(Key.W);
        Check(!GameObject.Find("HullPanel"),"wreck notice can close");
        Check(tick==voyage.Tick && Damage.Sunk,"no hidden movement after sinking");
        yield return new WaitForSecondsRealtime(4.15f);
        Check(G("HarborFlotsam").activeInHierarchy && G("RescueFocus") && voyage.transform.position.y < -3,
            "ship settles below the surface and the camera stays with drifting cargo");
        yield return Shot("foundered");
    }

    private static IEnumerator Tow()
    {
        yield return Wait(12);
        if (!GameObject.Find("HullPanel")) yield return Press(Key.H);
        Check(Damage.Sunk && Available("HullTow"),"wreck survived restart");
        int prior=voyage.gameObject.scene.handle;
        yield return Click("HullTow");
        float limit=Time.realtimeSinceStartup+28;
        while ((UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle==prior ||
               Whalebone.Core.GameManager.Instance.IsLoading) && Time.realtimeSinceStartup<limit) yield return null;
        yield return Scene("InitialHarbor");
        DeliveryScene();
        Check(voyage.gameObject.scene.handle!=prior && voyage.Docked==IslandChart.Town &&
            Damage.Patched && !Damage.Sunk && Damage.Hull==0 && Damage.CargoKg==0 &&
            State.CurrentPlayer.Money==361,"towed to port, no free repair or cargo");
        Check(State.CrewAgents[0].Memory.ExportSnapshot().Events.Count(e=>e.Kind=="wreck_rescue")==1,
            "one rescue memory for the surviving sailor");
        yield return Press(Key.H);
        yield return HullShot("returned");
        yield return Esc();
        yield return Press(Key.J);
        LogLayout();
        Check(LabelOf("Value7")=="-139" && LabelOf("Value8")=="361","all purchase costs charged once");
        yield return Shot("loss-book");
        yield return Esc();
        yield return Press(Key.F5);
    }

    private static IEnumerator Salvage()
    {
        Check(walker.Steering && voyage.Docked==IslandChart.Town && Damage.Units>0,"debris survived tow");
        yield return Press(Key.Space);
        InputSystem.QueueStateEvent(keys,new KeyboardState(Key.LeftShift,Key.W));
        yield return UntilHull(()=>voyage.transform.position.x>=5.4f,1700,2);
        InputSystem.QueueStateEvent(keys,new KeyboardState(Key.LeftShift,Key.S));
        yield return new WaitForSecondsRealtime(.9f);
        InputSystem.QueueStateEvent(keys,new KeyboardState());
        yield return Wait(9);
        yield return Press(Key.Space);
        Check(Damage.Anchored && Damage.CanSalvage,"rowed back to within 12 m of debris");
        Check(G("HarborFlotsam").activeInHierarchy,"marked lot visible within recovery range");
        yield return Shot("floating");
        yield return Press(Key.H);
        yield return HullShot("recovery");
        for (int n=0;n<10 && Damage.Units>0;n++)
        {
            yield return Click("HullSalvage");
            Check(Damage.Job==HullWork.Salvage,"salvage in progress");
            yield return UntilHull(()=>Damage.Job==HullWork.None,260,4);
            yield return new WaitForSecondsRealtime(.21f);
        }
        yield return HullShot("stowed");
        Check(G("DeckCargo") && !GameObject.Find("HarborFlotsam"),"no cargo display after recovery");
        Check(!Available("HullSalvage") && Damage.Units==0 && Damage.CargoKg==180 &&
            State.CurrentShip.Cargo["sugar"]==10 && State.CurrentPlayer.Money==361,"all cargo recovered once");
        yield return Esc();
        yield return Press(Key.F5);
    }

    private static IEnumerator LargeHull()
    {
        Check(walker.Steering && State.CurrentShip.ShipTypeId=="sloop" &&
            State.CurrentPlayer.Money==2086 && Damage.CargoKg==180,"registered older sloop save");
        if (mode=="damage-large-reload")
        {
            Check(Damage.Hull<150 && Damage.Hull>0 && Damage.SpeedAtImpact>=1500,
                "sloop retained impact and remaining hull");
            yield return Press(Key.H);
            yield return HullShot("reloaded");
            yield return Esc();
            yield break;
        }
        Check(Damage.Hull==150 && Damage.Anchored && voyage.Docked==IslandChart.Town,"new deck before contact");
        yield return Press(Key.H);
        Check(LabelOf("HullType").Contains("单桅"),"sloop plan identified");
        yield return HullShot("plan");
        yield return Esc();
        yield return UntilHull(()=>voyage.Tick>=33000,34000,30);
        yield return Press(Key.Space);
        InputSystem.QueueStateEvent(keys,new KeyboardState(Key.W));
        var leave=voyage.Tick;
        while (voyage.Tick<leave+306) yield return null;
        InputSystem.QueueStateEvent(keys,new KeyboardState(Key.D));
        while (State.CurrentShip.Hull==150 && voyage.Tick<leave+700) yield return null;
        InputSystem.QueueStateEvent(keys,new KeyboardState());
        yield return Wait(3);
        Check(Damage.Hull<150 && Damage.Hull>0 && Damage.SpeedAtImpact>=1500,
            "sloop pier contact at "+Damage.SpeedAtImpact+" mm/s, "+Damage.Hull+" hp");
        yield return Press(Key.Space);
        yield return Press(Key.H);
        yield return HullShot("pier");
        yield return Esc();
        yield return Press(Key.F5);
    }

    private static IEnumerator HullStage()
    {
        bool seed=mode=="damage-seed";
        bool english=mode=="damage-large-reload" || mode=="damage-seal" || mode=="damage-tow";
        yield return SelectTrialLocale(english);
        if (seed)
        {
            yield return Click("BtnNewGame");
            G("CaptainInput").GetComponent<InputField>().text="舱底";
            yield return Click("BtnConfirm");
        }
        else yield return Click("BtnContinue");
        yield return Scene("InitialHarbor");
        DeliveryScene();
        switch(mode)
        {
            case "damage-large": case "damage-large-reload": yield return LargeHull(); break;
            case "damage-seed": yield return HullSeed(); break;
            case "damage-patch": yield return StrikePier(); yield return AvertLoss(); break;
            case "damage-seal": yield return FinishRepair(); break;
            case "damage-sink": yield return StrikePier(); yield return Sink(); break;
            case "damage-tow": yield return Tow(); break;
            case "damage-salvage": yield return Salvage(); break;
            case "damage-finish":
                Check(Damage.Units==0 && Damage.CargoKg==180 && Damage.Patched &&
                    State.CurrentShip.Cargo["sugar"]==10 && State.CurrentPlayer.Money==361,"recovered cargo persists");
                yield return Press(Key.J);
                LogLayout();
                yield return Shot("book");
                yield return Esc();
                break;
            default: throw new InvalidDataException(mode);
        }
    }
}
