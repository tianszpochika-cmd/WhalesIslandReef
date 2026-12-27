using System;
using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using Whalebone.Systems.Combat;
using State=Whalebone.Systems.Save.GameState;

// 只编入外部测试播放器。结案时间由 Python 从实际资产流水复核，不能用当前渲染帧代替。
public sealed partial class VoyageProbe
{
    private static IEnumerator PeaceRun()
    {
        long start=Encounter.Read().StartTick;
        double x=UnderTest.X;
        yield return Click("SeaRetreat");
        var first=Encounter.Read();
        Check(first.Retreating && Encounter.LastVerdict==Verdict.Accepted && !first.EnemySurrendered,
            "retreat acknowledged, pursuit still active");
        yield return ReadOrders("retreat");
        yield return Press(Key.V);
        Check(!GameObject.Find("Engagement") && Encounter.Active && walker.Steering,"orders closed at helm");
        yield return Press(Key.Space);
        Check(!UnderTest.IsAnchored,"weighed anchor");

        long sampled=first.Tick;
        int clear=0, distance=0, visibility=0;
        bool seen=true;
        bool Finished()
        {
            if (!Encounter.Active) return true;
            var view=Encounter.Read();
            if (!view.Retreating || view.EnemySurrendered || view.Boarding || voyage.Docked!=null)
                throw new InvalidOperationException("Pursuit interrupted before sailing clear");
            sampled=view.Tick;
            clear=view.EscapeTicks;
            distance=(int)Math.Round(view.Distance*1000);
            visibility=(int)Math.Round(voyage.TestWeather.Visibility*1000);
            seen=view.Visible;
            return false;
        }
        yield return HoldCourse(Finished,6200,12,Key.W);
        Check(Encounter.Result==BattleOutcome.Escape && UnderTest.X>x+30 && UnderTest.Sail>.98 &&
            !UnderTest.IsAnchored && !UnderTest.IsGrounded && Encounter.PlayerShotTick<0 && voyage.Docked==null,
            "sailed east without firing or mooring");
        Debug.Log($"[Peace] run {start} {first.Tick} {sampled} {clear} {distance} {visibility} {(seen?1:0)} {voyage.Tick}");
    }

    private static IEnumerator PeaceTerms(bool automatic)
    {
        yield return PennantTerms();
        var v=Encounter.Read();
        long struck=Encounter.PlayerShotTick;
        Check(v.EnemySurrendered && v.OfferTicks>0 && v.Tick+v.OfferTicks==struck+250 &&
            Available("SeaRelease") && Available("SeaTake") && Encounter.PrizeRoom==3,"both responses available");
        long commands=Encounter.ChangeNumber;
        if (automatic) yield return UntilHull(()=>!Encounter.Active,300,3);
        else yield return Click("SeaRelease");
        Check(Encounter.Result==BattleOutcome.Release && Encounter.ChangeNumber==commands+(automatic?0:1)
            && (automatic || Encounter.LastVerdict==Verdict.Accepted) && UnderTest.IsAnchored,
            automatic?"no answer, passage granted":"granted passage by button");
        Debug.Log($"[Peace] terms {struck} {v.Tick} {v.OfferTicks} {Encounter.ChangeNumber-commands} {voyage.Tick}");
    }

    private static IEnumerator PeaceStage()
    {
        yield return SelectTrialLocale(mode=="peace-release");
        yield return Click("BtnContinue");
        yield return Scene("InitialHarbor");
        DeliveryScene();
        var slot=Encounter.Read().Slots[0];
        Check(Encounter.Active && Encounter.Gunner!=null && SeaMemories==0 && UnderTest.IsAnchored &&
            slot.Round==Ammunition.Solid && slot.Progress>=60 && slot.Progress<slot.Required &&
            Encounter.Solid==4 && State.CurrentShip.Hull==150,"restored same partial port load");
        yield return Press(Key.V);
        bool escape=mode=="peace-escape";
        if (escape) yield return PeaceRun();
        else if (mode=="peace-release" || mode=="peace-wait") yield return PeaceTerms(mode=="peace-wait");
        else throw new InvalidOperationException(mode);
        yield return Wait(6);
        Check(!Encounter.Active && Encounter.ResolvedHere && !GameObject.Find("Engagement") && Time.timeScale==1 &&
            Encounter.PrizeUnits==0 && Encounter.GivenUnits==0 && State.CurrentPlayer.Money==1966 &&
            State.CurrentShip.Cargo.Count==1 && State.CurrentShip.Cargo["sugar"]==10 && Damage.CargoKg==180 &&
            SeaMemories==1 && Encounter.Solid==(escape?4:0) && Encounter.Chain==2 && Encounter.Grape==2 &&
            State.CurrentShip.LoadedCount==0 && UnderTest.MagazineKg==(escape?24:12),
            "one outcome, no cargo transfer, charge or reserved rounds");
        yield return Shot("clear");
        yield return Press(Key.F5);
    }
}
