using System;
using System.Collections;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using Whalebone.Systems.Combat;
using Whalebone.Systems.Navigation;
using State = Whalebone.Systems.Save.GameState;

// 仅注入隔离验收播放器。起点为补弹后已再次离开首镇的 pennant-next 副本。
public sealed partial class VoyageProbe
{
    private static void VictoryCrew(bool won)
    {
        Check(State.CurrentShip.ShipTypeId == "sloop" && State.CurrentShip.Cannons == 2 &&
            State.CurrentShip.LoadedCount == 0 && Encounter.Equipped && Encounter.Solid == 4 &&
            Encounter.Chain == 2 && Encounter.Grape == 2 && UnderTest.MagazineKg == 24,
            "victory armament retained");
        Check(State.CrewAgents.Count == 2 && State.CurrentShip.CrewIds.Count == 2 &&
            State.CrewAgents.Select(c => c.Id).Distinct().Count() == 2 &&
            State.CrewAgents.All(c => State.CurrentShip.CrewIds.Contains(c.Id) && c.Stats.Health == 100) &&
            State.CrewAgents.Count(c => c.DisplayName == "Mateo" && c.Role == "deckhand") == 1 &&
            State.CrewAgents.Count(c => c.Role == "gunner") == 1, "victory signed roster");
        foreach (var person in State.CrewAgents)
        {
            bool old = person.Role == "gunner";
            var records = person.Memory.ExportSnapshot().Events;
            Check(records.Count(e => e.Kind == "sea_encounter") == (old ? 1 : 0) + (won ? 1 : 0) &&
                records.Count(e => e.Kind.StartsWith("payroll:", StringComparison.Ordinal)) == (old ? 2 : 0),
                "victory memories " + person.Role);
        }
        var goods = State.CurrentShip.Cargo;
        Check(State.CurrentPlayer.Money == 1909 && goods.Count == (won ? 2 : 1) && goods["sugar"] == 10 &&
            (!won || goods["rum"] == 3) && Damage.CargoKg == (won ? 252 : 180) &&
            UnderTest.CargoMass == Damage.CargoKg && State.CurrentShip.Hull == (won ? 102 : 150),
            "victory cargo and purse " + State.CurrentPlayer.Money + " / " + Damage.CargoKg + " / " + State.CurrentShip.Hull);
    }

    private static IEnumerator VictorySign()
    {
        var home = IslandChart.Town;
        Check(walker.Steering && !UnderTest.IsAnchored && UnderTest.Heading == 90 &&
            UnderTest.X > 34 && UnderTest.X < 45 && UnderTest.Speed < .75 &&
            Encounter.Equipped && Encounter.Solid == 4 && !Encounter.Active && !Encounter.ResolvedHere &&
            State.CurrentPlayer.Money == 1910 && SeaMemories == 1, "victory outgoing checkpoint");
        // 此档尚在行驶且已补弹。BackToPier 的已获奖、未补弹前提不适用。
        yield return Press(Key.Space);
        Check(UnderTest.IsAnchored, "victory stopped before reversing");
        yield return Press(Key.Space);
        yield return HoldCourse(() => UnderTest.X < 2, 15000, 20, Key.LeftShift, Key.S);
        yield return HoldCourse(() => UnderTest.X <= .55, 750, 3, Key.LeftShift, Key.S);
        yield return Press(Key.Space);
        Check(UnderTest.IsAnchored && voyage.Docked == home && !Encounter.Active,
            "victory returned " + UnderTest.X + " / " + UnderTest.Z);
        yield return LeaveSloop(home);
        yield return MarketAt(home);
        yield return Click("MarketClose");
        yield return Press(Key.J);
        LogLayout();
        yield return Click("LogOption0");
        yield return Click("LogSubmit");
        yield return new WaitForSecondsRealtime(.47f);
        yield return Shot("wages");
        yield return Click("LogSubmit");
        Check(!GameObject.Find("LogSubmit") && State.CurrentPlayer.Money == 1909 &&
            State.CrewAgents.Count == 1, "victory settled one silver before hiring");
        yield return Esc();

        var inn = G("TownIsland").transform.Find("Tavern");
        yield return Walk(.5f, -10.85f);
        yield return Walk(2.86f, -14.18f);
        yield return AtInn(inn, 0, -4.55f);
        yield return AtInn(inn, 0, -1.76f);
        yield return AtInn(inn, 0, .12f);
        yield return Wait(12);
        Check(Mathf.Abs(inn.InverseTransformPoint(walker.transform.position).y) < .06f, "victory reached the bar");
        yield return Press(Key.F);
        LogLayout();
        Check(LabelOf("LogBalance").Contains("Mateo") && Available("LogSubmit"), "victory Mateo offered");
        yield return Shot("applicant");
        yield return Click("LogSubmit");
        yield return new WaitForSecondsRealtime(.47f);
        yield return Click("LogSubmit");
        Check(!GameObject.Find("LogSubmit") && State.CrewAgents.Count == 2 &&
            State.CurrentPlayer.Money == 1909, "victory signed once without advance");
        VictoryCrew(false);
        yield return Shot("hired");
        yield return Esc();
        yield return AtInn(inn, 0, -1.76f);
        yield return AtInn(inn, 0, -4.55f);
        yield return Walk(2.86f, -14.18f);
        yield return Walk(.5f, -10.85f);
        yield return BoardSloop(home);
        yield return Press(Key.F5);
        Check(State.Voyage.Mode == "helm" && State.Voyage.Boat.IsAnchored &&
            State.Voyage.BerthId == home.Id && State.Voyage.Tick < 75000, "victory crew saved at helm");
    }

    private static IEnumerator VictoryBoard()
    {
        VictoryCrew(false);
        Check(walker.Steering && UnderTest.IsAnchored && voyage.Docked == IslandChart.Town &&
            !Encounter.Active && voyage.Tick < 75000, "victory restored signed ship");
        // 等待已复核的无雨时段。保留真实时间、事件与配给的逐步推进。
        yield return UntilHull(() => voyage.Tick >= 75000, 30000, 26);
        yield return Press(Key.Space);
        yield return HoldCourse(() => Encounter.Active, 23000, 24, Key.LeftShift, Key.W);
        yield return Press(Key.Space);
        Check(UnderTest.IsAnchored && Encounter.Active && Encounter.Read().Visible &&
            Encounter.EnemyHull == 85 && Encounter.Read().Bearing < 0, "victory second encounter " + voyage.Tick);
        yield return Press(Key.Space);
        yield return HoldCourse(() => UnderTest.Heading > 300 && UnderTest.Heading <= 353, 2300, 5, Key.W, Key.A);
        Check(UnderTest.Heading > 345 && UnderTest.Sail > .98, "victory turn " + UnderTest.Heading);
        yield return UntilHull(() => !Encounter.Active || UnderTest.Speed >= .58, 1900, 5);
        Check(Encounter.Active && Encounter.Read().Gap > 3, "victory room to lower sail");
        yield return HoldCourse(() => UnderTest.Sail == 0, 180, 2, Key.S);
        yield return UntilHull(() => !Encounter.Active || Encounter.Read().Gap <= 2.18, 1200, 3);
        Check(Encounter.Active && UnderTest.Speed < .74 && Encounter.Read().Gap > 0,
            "victory clear to anchor " + UnderTest.Speed);
        yield return Press(Key.Space);
        Check(UnderTest.IsAnchored && Encounter.Active && Encounter.Read().Gap > 0 &&
            Encounter.Read().Gap < 2.35, "victory boarding gap " + Encounter.Read().Gap);
        yield return Press(Key.V);
        yield return UntilHull(() => !Encounter.Active || Encounter.Read().Boarding, 135, 1);
        Check(Encounter.Active && Encounter.Read().Boarding, "victory in boarding range");
        for (int round = 1; round <= 2; round++)
        {
            yield return UntilHull(() => !Encounter.Active || Encounter.Read().EnemySurrendered ||
                (Encounter.Read().Round == round && Encounter.Read().CanSteady &&
                 GameObject.Find("SeaSteady") && Available("SeaSteady")), 200, 1);
            var before = Encounter.Read();
            Check(before != null && before.Boarding && before.Round == round && before.CanSteady &&
                before.PlayerWins == round - 1, "victory prompt " + round);
            yield return Click("SeaSteady");
            var after = Encounter.Read();
            Check(after != null && after.Boarding && after.Round == round && !after.CanSteady &&
                after.LastSequence == before.LastSequence + 1 && Encounter.LastVerdict == Verdict.Accepted,
                "victory steady " + round);
            yield return ReadOrders("round-" + round);
        }
        yield return UntilHull(() => !Encounter.Active || Encounter.Read().EnemySurrendered, 180, 1);
        Check(Encounter.Active && Encounter.Read().EnemySurrendered && Encounter.EnemyHull == 85 &&
            Encounter.PrizeRoom == 3 && Encounter.Solid == 4 && Encounter.PlayerShotTick < 0,
            "victory two rounds without a shot");
        yield return ReadOrders("terms");
        Check(Available("SeaTake"), "victory prize available");
        yield return Click("SeaTake");
        yield return Wait(6);
        Check(!Encounter.Active && Encounter.Result == BattleOutcome.Prize && Encounter.PrizeUnits == 3 &&
            Encounter.LastVerdict == Verdict.Accepted && !GameObject.Find("Engagement"), "victory accepted once");
        VictoryCrew(true);
        yield return Shot("prize");
        yield return Press(Key.F5);
        Check(State.Voyage.Boat.IsAnchored && State.Voyage.Boat.CargoMass == 252, "victory award saved");
    }

    private static IEnumerator VictoryStage()
    {
        yield return SelectTrialLocale(mode == "victory-read");
        yield return Click("BtnContinue");
        yield return Scene("InitialHarbor");
        DeliveryScene();
        if (mode == "victory-sign") yield return VictorySign();
        else if (mode == "victory-board") yield return VictoryBoard();
        else if (mode == "victory-read")
        {
            Check(walker.Steering && UnderTest.IsAnchored && !Encounter.Active && Encounter.ResolvedHere &&
                Encounter.Result == BattleOutcome.Prize && Encounter.PrizeUnits == 3, "victory settled on cold start");
            VictoryCrew(true);
            yield return Press(Key.J);
            LogLayout();
            yield return Shot("ledger");
            yield return Esc();
            yield return Press(Key.F5);
            VictoryCrew(true);
        }
        else throw new InvalidOperationException(mode);
        Check(mode != "victory-sign" || State.CrewAgents.Count == 2, mode + " complete");
    }
}
