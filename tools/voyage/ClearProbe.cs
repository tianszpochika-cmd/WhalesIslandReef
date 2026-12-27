using System;
using System.Collections;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Factions;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;
using State = Whalebone.Systems.Save.GameState;

// 由独立验收播放器注入。先卖清原货，再以真实舵权交接和惯性滑行接受登检。
public sealed partial class VoyageProbe
{
    private static void ClearanceCargo()
    {
        Check(State.CurrentShip.Cargo.Count == 1 && State.CurrentShip.Cargo["timber"] == 1 &&
            Damage.CargoKg == 36 && UnderTest.CargoMass == 36 && State.CurrentPlayer.Money == 470 &&
            State.CurrentShip.Hull == 60 && LocalOrders.Reputation == 0 &&
            SaveSystem.Standing(MaritimePower.Gull) == -1 && !LocalOrders.Detained && !LocalOrders.Wanted,
            "clearance lawful timber and unchanged purse");
    }

    private static IEnumerator ClearanceDelegate()
    {
        Check(walker.Mode == "shore" && voyage.Docked == IslandChart.Town &&
            State.CurrentPlayer.Money == 415 && State.CurrentShip.Cargo["tobacco"] == 2 &&
            Damage.CargoKg == 18 && LocalOrders.Reputation == 4, "clearance original three orders");
        yield return UntilHull(() => voyage.Tick >= 15100, 5500, 12);
        Check(LocalOrders.War && !LocalOrders.Inspection && voyage.TestWeather.Rain >= .65,
            "clearance open watch in rain");
        yield return Press(Key.N);
        yield return InspectDispatch("open");
        for (int n = 1; n <= 2; n++)
        {
            Check(Available("CustomsReview") && !LocalOrders.Inspection, "clearance current order " + n);
            yield return Click("CustomsReview");
            yield return new WaitForSecondsRealtime(.55f);
            Check(Available("CustomsConfirm"), "clearance confirmed terms " + n);
            yield return Click("CustomsConfirm");
            int balance = n == 1 ? 459 : 502;
            Check(State.CurrentPlayer.Money == balance && Damage.CargoKg == (2 - n) * 9 &&
                State.CurrentShip.Cargo.Count == 2 - n && LocalOrders.Reputation == 4 - 2 * n &&
                !LocalOrders.Wanted && !LocalOrders.Detained, "clearance sold " + n + " balance " + balance);
            yield return InspectDispatch("sold-" + n);
        }
        yield return Esc();
        yield return Press(Key.F);
        yield return Order("timber", false, 1, 470);
        yield return Click("MarketClose");
        ClearanceCargo();
        yield return Board(IslandChart.Town);
        Check(walker.Steering && UnderTest.IsAnchored && voyage.Tick < 17600,
            "clearance boarded during the quiet watch");
        yield return UntilHull(() => voyage.Tick >= 17600, 3000, 10);
        yield return Press(Key.Space);
        yield return HoldCourse(() => UnderTest.X >= 37, 2900, 8, Key.LeftShift, Key.W);
        yield return HoldCourse(() => UnderTest.X >= 39.15, 240, 2, Key.LeftShift, Key.W);
        Check(UnderTest.X < 40 && !Patrol.Active && !UnderTest.IsAnchored &&
            UnderTest.Helm == HelmSource.Player && UnderTest.Sail == 0, "clearance coast before hail");
        yield return Press(Key.G);
        Check(UnderTest.Helm == HelmSource.Crew && State.CrewAgents.Single().Role == "helmsman",
            "clearance entrusted helm");
        yield return UntilHull(() => Patrol.Active, 150, 1);
        Check(Patrol.Delegated && Patrol.Result == PatrolResult.Hailed && Patrol.Cases == 1 &&
            Patrol.Pieces == 0 && Patrol.Fine == 0 && !Patrol.MayBoard && !Patrol.Held &&
            Patrol.Flag == MaritimePower.Anchor && Patrol.Port == Goods.Town && LocalOrders.Inspection &&
            UnderTest.X >= 40 && !UnderTest.IsAnchored && !Encounter.Active, "clearance patrol delegated");
        yield return Press(Key.N);
        Check(LabelOf("PatrolTerms").Contains("G") && !GameObject.Find("PatrolPapers"),
            "clearance handover notice");
        yield return InspectSignal("delegated");
        yield return Esc();
        yield return Press(Key.F5);
        Check(Patrol.Active && Patrol.Delegated && Patrol.Range > 19 && !Patrol.MayBoard &&
            State.Voyage.Mode == "helm" && !State.Voyage.Boat.IsAnchored && State.Voyage.Boat.X >= 40 &&
            State.Voyage.Boat.CargoMass == 36, "clearance delegated checkpoint");
    }

    private static IEnumerator ClearancePass()
    {
        ClearanceCargo();
        Check(Patrol.Active && Patrol.Result == PatrolResult.Hailed && Patrol.Cases == 1 && Patrol.Delegated &&
            !Patrol.Held && !Patrol.MayBoard && walker.Steering && !UnderTest.IsAnchored &&
            UnderTest.Helm == HelmSource.Crew && State.CrewAgents.Single().Role == "helmsman",
            "clearance restored delegated");
        yield return Press(Key.N);
        Check(LabelOf("PatrolTerms").Contains("press G") && !GameObject.Find("PatrolPapers"),
            "clearance supervisor must retake");
        yield return InspectSignal("resumed");
        yield return Esc();
        yield return Press(Key.G);
        Check(UnderTest.Helm == HelmSource.Player && !Patrol.Delegated &&
            State.CrewAgents.Single().Role == "deckhand" && Patrol.Active, "clearance retaken");
        yield return UntilHull(() => UnderTest.Speed <= .70, 300, 2);
        yield return Press(Key.Space);
        Check(UnderTest.IsAnchored && Patrol.Active && !Patrol.Held, "clearance stopped under supervision");
        yield return UntilHull(() => Patrol.MayBoard || !Patrol.Active, 2700, 8);
        Check(Patrol.MayBoard && Patrol.Vessel.IsAnchored && Patrol.Range <= 19 && Patrol.Pieces == 0 &&
            Patrol.Fine == 0 && !Patrol.CanPay, "clearance both vessels at rest");
        yield return Press(Key.N);
        Check(Available("PatrolPapers") && !GameObject.Find("PatrolPay") && !GameObject.Find("PatrolWait") &&
            LabelOf("PatrolCargo").Contains("No embargoed cargo"), "clearance only manifest available");
        yield return InspectSignal("papers");
        yield return Click("PatrolPapers");
        yield return Wait(6);
        Check(!Patrol.Active && !Patrol.Held && Patrol.Cases == 1 && Patrol.Result == PatrolResult.Cleared &&
            Patrol.Fine == 0 && Patrol.Pieces == 0 && !GameObject.Find("PatrolNotice"),
            "clearance papers cleared");
        ClearanceCargo();
        yield return Shot("cleared");
        yield return Press(Key.J);
        LogLayout();
        Check(LabelOf("LogAmount").Contains("6 orders") && LabelOf("Value8") == "470" &&
            !LabelOf("LogFoot").Contains("Seized"), "clearance original and new orders retained");
        yield return Shot("journal");
        yield return Esc();
        yield return Press(Key.F5);
        Check(State.Voyage.Mode == "helm" && State.Voyage.Boat.IsAnchored && UnderTest.Helm == HelmSource.Player &&
            Patrol.Result == PatrolResult.Cleared, "clearance saved without penalty");
    }

    private static IEnumerator ClearanceStage()
    {
        yield return SelectTrialLocale(mode == "clearance-pass");
        yield return Click("BtnContinue");
        yield return Scene("InitialHarbor");
        DeliveryScene();
        if (mode == "clearance-delegate") yield return ClearanceDelegate();
        else if (mode == "clearance-pass") yield return ClearancePass();
        else throw new InvalidOperationException(mode);
        ClearanceCargo();
        Check(State.Voyage.Boat.CargoMass == 36 && !Encounter.Active, mode + " complete");
    }
}
