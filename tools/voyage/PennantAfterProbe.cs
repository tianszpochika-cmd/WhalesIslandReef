using System;
using System.Collections;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Whalebone.Systems.Combat;
using Whalebone.Systems.Navigation;
using State=Whalebone.Systems.Save.GameState;

// 仅在外部测试播放器编译。鼠标、键盘与正式物理步驱动，严禁写入实体状态。
public sealed partial class VoyageProbe
{
    private static FishingBoat UnderTest=>voyage.TestVessel;
    private static int SeaMemories=>State.CrewAgents.Single().Memory.ExportSnapshot()
        .Events.Count(e=>e.Kind=="sea_encounter");

    private static IEnumerator HoldCourse(Func<bool> reached,int budget,float acceleration,params Key[] control)
    {
        InputSystem.QueueStateEvent(keys,new KeyboardState(control));
        yield return Wait(2);
        yield return UntilHull(reached,budget,acceleration);
        InputSystem.QueueStateEvent(keys,new KeyboardState());
        yield return Wait(2);
    }

    private static IEnumerator BackToPier()
    {
        Check(walker.Steering && UnderTest.IsAnchored && !Encounter.Active && Encounter.Result==BattleOutcome.Prize &&
            Damage.CargoKg==252 && Encounter.Solid==0 && SeaMemories==1,"reopened prize without another award");
        yield return Press(Key.Space);
        yield return HoldCourse(()=>UnderTest.X<2,38000,26,Key.LeftShift,Key.S);
        yield return HoldCourse(()=>UnderTest.X<=.55,750,3,Key.LeftShift,Key.S);
        yield return Press(Key.Space);
        Check(UnderTest.IsAnchored && voyage.Docked==IslandChart.Town && Damage.CargoKg==252 &&
            State.CurrentShip.Hull==114,"berthed after battle "+UnderTest.X+" / "+UnderTest.Z);
        yield return Shot("berthed");
        yield return LeaveSloop(IslandChart.Town);
        yield return MarketAt(IslandChart.Town);
        yield return Click("MarketRepair");
        for (int i=0;i<3;i++) yield return Click("MarketDelta10");
        for (int i=0;i<5;i++) yield return Click("MarketDelta1");
        Check(LabelOf("MarketUnits")=="36","36 points selected");
        yield return Click("MarketReview");
        yield return Shot("repairs");
        yield return Click("MarketConfirm");
        Check(G("MarketAgain") && State.CurrentShip.Hull==150 && State.CurrentPlayer.Money==1852,
            "fully repaired for 36 points, balance "+State.CurrentPlayer.Money);
        yield return Click("MarketAgain");
        var sky=voyage.TestWeather;
        int sale=1852+(sky.WindSpeed>=12 ? 67 : sky.Visibility<=500 ? 64 : sky.Rain>=.65 ? 62 : 60);
        yield return Order("rum",true,3,sale);
        Check(Damage.CargoKg==180 && State.CurrentShip.Cargo.Count==1 && State.CurrentShip.Cargo["sugar"]==10,
            "sold the prize, retained only the original sugar");
        yield return Click("MarketClose");
        yield return Press(Key.J);
        LogLayout();
        yield return Click("LogOption0");
        yield return Click("LogSubmit");
        yield return new WaitForSecondsRealtime(.45f);
        yield return Shot("wages");
        yield return Click("LogSubmit");
        Check(!GameObject.Find("LogSubmit") && State.CurrentPlayer.Money==sale-1 &&
            State.CrewAgents.Single().Memory.ExportSnapshot().Events.Count(e=>e.Kind.StartsWith("payroll:"))==1,
            "settled one watch "+State.CurrentPlayer.Money);
        yield return Esc();
        yield return Press(Key.V);
        Check(Available("SeaOrder") && Encounter.Solid==0,"restock available after settlement");
        yield return Click("SeaOrder");
        yield return new WaitForSecondsRealtime(.55f);
        yield return ReadOrders("restock");
        int handle=voyage.gameObject.scene.handle;
        yield return Click("SeaConfirm");
        float until=Time.realtimeSinceStartup+20;
        while ((UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle==handle ||
            Whalebone.Core.GameManager.Instance.IsLoading) && Time.realtimeSinceStartup<until) yield return null;
        yield return Scene("InitialHarbor");
        DeliveryScene();
        Check(voyage.gameObject.scene.handle!=handle && State.CurrentPlayer.Money==sale-9 &&
            Encounter.Solid==4 && Encounter.Chain==2 && Encounter.Grape==2 && UnderTest.MagazineKg==24 &&
            Encounter.Gunner!=null && SeaMemories==1,"paid only for four missing rounds, veteran preserved");
        yield return BoardSloop(IslandChart.Town);
        yield return Press(Key.Space);
        yield return HoldCourse(()=>UnderTest.X>34,8400,18,Key.LeftShift,Key.W);
        yield return Press(Key.F5);
        Check(State.Voyage.Boat.X>34 && !UnderTest.IsAnchored && !Encounter.Active && !Encounter.ResolvedHere,
            "next voyage registered with fresh encounter eligibility");
        yield return Shot("next");
    }

    private static IEnumerator Reopened()
    {
        Check(walker.Steering && !UnderTest.IsAnchored && UnderTest.X>34 && State.CurrentShip.Hull==150 &&
            Damage.CargoKg==180 && Encounter.Gunner!=null && Encounter.Solid==4 && UnderTest.MagazineKg==24 &&
            new[]{1903,1905,1907,1910}.Contains(State.CurrentPlayer.Money) && SeaMemories==1 && !Encounter.Active && !Encounter.ResolvedHere,
            "resumed voyage after payoff, no duplicate arms or prize");
        yield return Press(Key.J);
        LogLayout();
        Check(LabelOf("LogFoot").Contains("8"),"new voyage charged only for replacement rounds");
        yield return Shot("ledger");
        yield return Esc();
        yield return Press(Key.F5);
    }
    private static IEnumerator BoardAndLose()
    {
        Check(UnderTest.IsAnchored && Encounter.Active && Encounter.Solid==4 &&
            Encounter.Read().Slots[0].Round==Ammunition.Solid && SeaMemories==0,"continued the same half-loaded battle");
        yield return Press(Key.Space);
        yield return HoldCourse(()=>UnderTest.Heading>300 && UnderTest.Heading<=353,2100,5,Key.W,Key.A);
        Check(UnderTest.Sail>.98 && UnderTest.Heading>349,"turned through north with full sail "+UnderTest.Heading);
        yield return UntilHull(()=>!Encounter.Active || Encounter.Read().Gap<=2.60,2900,6);
        Check(Encounter.Active && UnderTest.Speed<=.75,"in boarding reach "+UnderTest.Speed);
        yield return Press(Key.Space);
        Check(UnderTest.IsAnchored && Encounter.Read().Gap<=3 && Encounter.Read().Gap>0,"stopped clear of hull");
        yield return Press(Key.V);
        yield return UntilHull(()=>Encounter.Read().Boarding || Available("SeaBoard"),120,1);
        if (!Encounter.Read().Boarding && Available("SeaBoard")) yield return Click("SeaBoard");
        yield return UntilHull(()=>Encounter.Read().Boarding,95,1);
        yield return ReadOrders("board");
        yield return UntilHull(()=>Available("SeaSteady"),75,1);
        yield return Click("SeaSteady");
        Check(Encounter.Read().Boarding && !Encounter.Read().CanSteady &&
            Encounter.LastVerdict==Verdict.Accepted,"accepted steady in this round");
        yield return UntilHull(()=>!Encounter.Active,600,3);
        yield return Wait(6);
        Check(Encounter.Result==BattleOutcome.Defeat && State.CrewAgents.Single().Stats.Health==94 &&
            State.CurrentPlayer.Money==1966 && Damage.CargoKg==126 && State.CurrentShip.Hull==102 &&
            Encounter.Solid==4 && SeaMemories==1,"outnumbered: one wound, three sugar lost, rounds retained");
        yield return Shot("lost");
        yield return Press(Key.F5);
    }

    private static IEnumerator ReadDefeat()
    {
        Check(!Encounter.Active && Encounter.Result==BattleOutcome.Defeat && State.CrewAgents.Single().Stats.Health==94 &&
            UnderTest.IsAnchored && State.CurrentShip.Cargo["sugar"]==7 && State.CurrentShip.Hull==102 &&
            State.CurrentPlayer.Money==1966 && Encounter.Solid==4 && SeaMemories==1,"wound and loss applied exactly once");
        yield return Press(Key.J);
        LogLayout();
        yield return Shot("loss");
        yield return Esc();
        yield return Press(Key.F5);
    }
    private static IEnumerator PennantRoute()
    {
        if (mode is "pennant-ready" or "pennant-prize" or "pennant-give") yield return PennantStage();
        else yield return AfterAction();
    }
    private static IEnumerator AfterAction()
    {
        yield return SelectTrialLocale(mode=="pennant-next");
        yield return Click("BtnContinue");
        yield return Scene("InitialHarbor");
        DeliveryScene();
        if (mode=="pennant-home") yield return BackToPier();
        else if (mode=="pennant-next") yield return Reopened();
        else if (mode=="pennant-board") yield return BoardAndLose();
        else if (mode=="pennant-loss") yield return ReadDefeat();
        else throw new InvalidOperationException(mode);
    }
}
