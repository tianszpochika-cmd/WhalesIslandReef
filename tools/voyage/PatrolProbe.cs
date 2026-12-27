using System;
using System.Collections;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Whalebone.Systems.Factions;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;
using State=Whalebone.Systems.Save.GameState;

public sealed partial class VoyageProbe
{
    private static SaveSystem.PatrolHost Patrol=>voyage.TestPatrol;

    private static IEnumerator InspectSignal(string step)
    {
        yield return new WaitForSecondsRealtime(.16f);
        Canvas.ForceUpdateCanvases();
        var window=G("PatrolNotice");
        int count=0;
        foreach(var label in window.GetComponentsInChildren<Text>())
        {
            if (string.IsNullOrWhiteSpace(label.text)) continue;
            var r=label.rectTransform.rect;
            if (label.cachedTextGenerator.characterCountVisible==0 || label.preferredHeight>r.height+2 ||
                label.text.Any(ch=>!char.IsWhiteSpace(ch) && !label.font.HasCharacter(ch)))
                Check(false,"cut off "+label.name+" "+label.text+" "+label.preferredHeight+" in "+r);
            var corners=new Vector3[4];
            label.rectTransform.GetWorldCorners(corners);
            foreach (var corner in corners)
            {
                var p=RectTransformUtility.WorldToScreenPoint(null,corner);
                if (p.x< -2 || p.x>Screen.width+2 || p.y< -2 || p.y>Screen.height+2)
                    Check(false,"outside viewport "+label.name);
            }
            ++count;
        }
        Check(count>=7,"patrol labels fit "+step+" "+count);
        var cutter=G("HarborPatrol").transform;
        Check(cutter.Find("PatrolMaster") && cutter.Find("PatrolOfficer") && cutter.Find("PatrolLookout") &&
            cutter.Find("InspectionSignal") && cutter.Find("AuthorityFlag") &&
            !cutter.GetComponentInChildren<Collider>(true) && !cutter.GetComponentInChildren<Rigidbody>(true),
            "distinct patrol detail without a second deck "+step);
        var pos=cutter.position;
        Check(Math.Abs(Patrol.Vessel.X-pos.x)<.001 && Math.Abs(Patrol.Vessel.Z-pos.z)<.001,
            "rendered cutter matches saved physics "+step);
        foreach(var root in new[]{voyage.transform,cutter})
        {
            var p=Camera.main.WorldToViewportPoint(root.position+Vector3.up*2);
            Check(p.z>0 && p.x>.03f && p.x<.60f && p.y>.09f && p.y<.91f,"visible ship "+root.name+" "+p);
        }
        yield return Shot(step);
    }

    private static IEnumerator ToRoadstead()
    {
        Check(State.CurrentPlayer.Money==415 && Damage.CargoKg==18 && State.CurrentShip.Cargo["tobacco"]==2 &&
            LocalOrders.Reputation==4 && walker.Mode=="shore","two embargoed packages at the pier");
        yield return Board(IslandChart.Town);
        yield return UntilHull(()=>voyage.Tick>=17600,8000,12);
        yield return Press(Key.Space);
        yield return HoldCourse(()=>UnderTest.X>=40.10,3100,8,Key.LeftShift,Key.W);
        yield return HoldCourse(()=>UnderTest.Speed<=.66,180,2,Key.LeftShift,Key.S);
        yield return Press(Key.Space);
        Check(UnderTest.IsAnchored && Patrol.Active && !Patrol.Held && !Encounter.Active &&
            Patrol.Flag==MaritimePower.Anchor && Patrol.Range>19,"first hail under anchor colours");
        yield return Press(Key.E);
        Check(walker.Steering,"inspection retains the helm");
        yield return Press(Key.K);
        Check(!voyage.Away,"no tender launched during hail");
        yield return Press(Key.N);
        yield return InspectSignal("approach");
        yield return UntilHull(()=>Patrol.MayBoard,2700,8);
        yield return InspectSignal("ready");
        Check(Available("PatrolPay") && Available("PatrolWait") && Patrol.Vessel.IsAnchored &&
            Patrol.Range<=19 && Patrol.Fine==12 && Patrol.Pieces==2,"patrol-hail ready");
        yield return Esc();
        yield return Press(Key.F5);
        Check(UnderTest.IsAnchored && Patrol.MayBoard && State.Voyage.Tick>=20000,"cold branch point");
    }

    private static IEnumerator PatrolChoice(bool pay)
    {
        Check(Patrol.MayBoard && Patrol.Cases==1 && UnderTest.IsAnchored,"two vessels recovered");
        yield return Press(Key.N);
        string key=pay?"PatrolPay":"PatrolWait";
        yield return Click(key);
        yield return Click("PatrolCancel");
        Check(Patrol.MayBoard && Damage.CargoKg==18 && State.CurrentPlayer.Money==415,
            "cancel prior to seizure");
        yield return Click(key);
        yield return new WaitForSecondsRealtime(.56f);
        yield return InspectSignal("confirm");
        Check(Available("PatrolConfirm"),"ready to confirm");
        yield return Click("PatrolConfirm");
        yield return Wait(5);
        Check(Damage.CargoKg==0 && State.CurrentShip.Cargo.Count==0 && SaveSystem.Standing(MaritimePower.Anchor)==-2,
            "whole lot transferred once");
        if (pay)
        {
            Check(!Patrol.Active && Patrol.Result==PatrolResult.Paid && !LocalOrders.Detained &&
                LocalOrders.Wanted && State.CurrentPlayer.Money==403,"patrol-pay settled and free");
            yield return Shot("release");
            yield return Press(Key.N);
            yield return Click("CustomsHistory");
            yield return InspectDispatch("hearing");
            Check(LabelOf("Deadline").Contains("12") && !Available("CustomsNext") &&
                !Available("CustomsPrevious") && Patrol.Entry(0).Outcome==PatrolResult.Paid,
                "fine and confiscation recorded once");
            yield return Esc();
            yield return Press(Key.J);
            LogLayout();
            Check(LabelOf("LogFoot").Contains("12"),"fine on voyage statement");
            yield return Shot("statement");
            yield return Esc();
        }
        else
        {
            yield return InspectSignal("held");
            yield return Esc();
            yield return Press(Key.Space);
            yield return Press(Key.G);
            yield return Press(Key.E);
            yield return Press(Key.K);
            Check(Patrol.Held && walker.Steering && UnderTest.Helm==HelmSource.Player &&
                UnderTest.IsAnchored && !voyage.Away && State.CurrentPlayer.Money==415,
                "patrol-hold helm locked");
        }
        yield return Press(Key.F5);
    }

    private static IEnumerator Completion()
    {
        long end=Patrol.ReleaseAt;
        yield return Press(Key.Space);
        Check(Patrol.Held && end>voyage.Tick && UnderTest.IsAnchored && LocalOrders.Detained &&
            !Patrol.MayBoard && Damage.CargoKg==0,"patrol-free still held");
        yield return Press(Key.N);
        yield return InspectSignal("restored");
        yield return UntilHull(()=>voyage.Tick>=end,1600,6);
        yield return Wait(10);
        Check(!Patrol.Active && Patrol.Result==PatrolResult.Served && State.CurrentPlayer.Money==415 &&
            !LocalOrders.Detained && !GameObject.Find("PatrolNotice"),"patrol-free released");
        yield return Press(Key.N);
        yield return Click("CustomsHistory");
        yield return InspectDispatch("served");
        var entry=Patrol.Entry(0);
        Check(entry!=null && entry.End-entry.Decision==1500 && entry.Outcome==PatrolResult.Served &&
            entry.Fine==0 && entry.Pieces==2,"custody interval recorded once");
        yield return Esc();
        yield return Press(Key.Space);
        Check(!UnderTest.IsAnchored,"weighed anchor after custody");
        yield return Shot("released");
        yield return Press(Key.F5);
    }

    private static IEnumerator LeaveRoads()
    {
        Check(Patrol.MayBoard,"depart before answering");
        yield return Press(Key.Space);
        yield return HoldCourse(()=>UnderTest.X<4 || !Patrol.Active,3500,9,Key.LeftShift,Key.S);
        if (Patrol.Active)
        {
            yield return HoldCourse(()=>UnderTest.Speed<.67,250,2,Key.LeftShift,Key.W);
            yield return Press(Key.Space);
            yield return UntilHull(()=>!Patrol.Active,4600,14);
        }
        Check(!Patrol.Active && (Patrol.Result==PatrolResult.Passed || Patrol.Result==PatrolResult.Recalled) &&
            State.CurrentPlayer.Money==415 && Damage.CargoKg==18 && State.CurrentShip.Cargo["tobacco"]==2 &&
            LocalOrders.Reputation==4,"patrol-flee no transfer");
        yield return Shot("withdraw");
        yield return Press(Key.F5);
    }

    private static IEnumerator PatrolStage()
    {
        yield return SelectTrialLocale(mode=="patrol-pay" || mode=="patrol-free");
        yield return Click("BtnContinue");
        yield return Scene("InitialHarbor");
        DeliveryScene();
        switch(mode)
        {
            case "patrol-hail": yield return ToRoadstead();break;
            case "patrol-pay": yield return PatrolChoice(true);break;
            case "patrol-hold": yield return PatrolChoice(false);break;
            case "patrol-free": yield return Completion();break;
            case "patrol-flee": yield return LeaveRoads();break;
            default:throw new InvalidOperationException(mode);
        }
        int expected=mode=="patrol-flee" || mode=="patrol-hail"?0:1;
        Check(State.CrewAgents.Single().Memory.ExportSnapshot().Events.Count(e=>e.Kind=="customs_inspection")==expected,
            "patrol memory count "+expected);
    }
}
