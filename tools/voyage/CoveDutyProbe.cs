using System;
using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Factions;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;
using State = Whalebone.Systems.Save.GameState;

// 隔离测试播放器专用。只读海湾渔村实档的测试副本，订单、公告和等待均使用玩家入口。
public sealed partial class VoyageProbe
{
    private static PortWarrant CoveNotice => SaveSystem.Signals(Goods.Village, voyage.Tick);

    private static void VerifyCoveHold(int dye, int silk, int cash)
    {
        var goods = State.CurrentShip.Cargo;
        int Quantity(string id) => goods.TryGetValue(id, out int count) ? count : 0;
        Check(Quantity("herbs") == 6 && Quantity("dye") == dye && Quantity("silk") == silk &&
            goods.Count == 1 + (dye > 0 ? 1 : 0) + (silk > 0 ? 1 : 0) &&
            Damage.CargoKg == 36 + 12 * dye + 5 * silk && State.CurrentPlayer.Money == cash,
            "cove cargo and balance " + Damage.CargoKg + " / " + State.CurrentPlayer.Money);
    }

    private static void VerifyCoveCrew(int water, int food)
    {
        Check(voyage.Docked == IslandChart.Village && walker.Mode == "shore" && UnderTest.IsAnchored &&
            State.CurrentShip.Hull == 60 && State.CrewAgents.Count == 1 && !Encounter.Active &&
            Stock("water") == water && Stock("food") == food,
            "cove provisions " + Stock("water") + " / " + Stock("food") + " tick " + voyage.Tick);
    }

    private static IEnumerator CoveSupply()
    {
        VerifyCoveHold(0, 0, 453);
        VerifyCoveCrew(16, 18);
        yield return Press(Key.N);
        Check(CoveNotice.Day == 1 && !CoveNotice.War && CoveNotice.Authority == MaritimePower.Gull &&
            LabelOf("Authority").Contains("海鸟") && !GameObject.Find("CustomsReview"), "cove local gull");
        yield return InspectDispatch("peace");
        yield return Click("CustomsTown");
        Check(LocalOrders.Authority == MaritimePower.Anchor && LabelOf("Authority").Contains("金锚") &&
            !GameObject.Find("CustomsReview"), "cove remote anchor");
        yield return InspectDispatch("neighbour");
        yield return Click("CustomsVillage");
        Check(LabelOf("Authority").Contains("海鸟"), "cove returned to local notice");
        yield return Esc();

        yield return MarketAt(IslandChart.Village);
        Check(voyage.TestWeather.WindSpeed >= 12 && !CoveNotice.War, "cove gale purchase window");
        yield return Order("dye", false, 2, 392);
        yield return Order("silk", false, 2, 130);
        yield return Click("MarketClose");
        VerifyCoveHold(2, 2, 130);

        // 两段均通过物理步推进。换日补库和正午开始禁运是两个独立边界。
        yield return UntilHull(() => voyage.Tick >= 100100, 29500, 28);
        VerifyCoveCrew(14, 18);
        yield return Press(Key.N);
        Check(CoveNotice.Day == 2 && !CoveNotice.War && CoveNotice.Authority == MaritimePower.Star &&
            LocalOrders.Authority == MaritimePower.Sun && LabelOf("Authority").Contains("海星"),
            "cove flags rotated");
        yield return InspectDispatch("rotation");
        yield return Click("CustomsTown");
        Check(LabelOf("Authority").Contains("日轮") && !GameObject.Find("CustomsReview"),
            "cove remote sun before war");
        yield return Esc();
        yield return UntilHull(() => voyage.Tick >= 130100, 31000, 28);
        VerifyCoveCrew(12, 16);
        Check(CoveNotice.War && CoveNotice.Inspection && CoveNotice.Banned("dye") &&
            CoveNotice.Supply == "silk" && voyage.TestWeather.Rain < .65 &&
            voyage.TestWeather.WindSpeed < 12 && voyage.TestWeather.Visibility > 500,
            "cove wartime supply window");
        yield return Press(Key.F);
        yield return Click("MarketSell");
        yield return Click("MarketRow_dye");
        Check(!Available("MarketReview") && LabelOf("MarketResult").Contains("禁运"), "cove embargo");
        yield return Shot("embargo");
        yield return Order("silk", true, 2, 343);
        yield return Click("MarketClose");
        VerifyCoveHold(2, 0, 343);
        yield return Press(Key.N);
        Check(CoveNotice.Recognized && CoveNotice.Reputation == 4 && CoveNotice.RebateBps == 100 &&
            SaveSystem.Standing(MaritimePower.Sun) == -1 && LabelOf("Authority").Contains("海星") &&
            Available("CustomsReview"), "cove silk credited");
        yield return InspectDispatch("credited");
        yield return Esc();
        yield return Press(Key.F5);
    }

    private static IEnumerator CoveInspection()
    {
        VerifyCoveHold(2, 0, 343);
        VerifyCoveCrew(12, 16);
        Check(CoveNotice.War && CoveNotice.Inspection && !CoveNotice.Detained && CoveNotice.Reputation == 4,
            "cove same inspection shift");
        yield return Press(Key.N);
        yield return Click("CustomsTown");
        Check(!GameObject.Find("CustomsReview") && LabelOf("Authority").Contains("日轮"),
            "cove no remote delivery");
        yield return Click("CustomsVillage");
        yield return Click("CustomsReview");
        yield return Click("CustomsCancel");
        VerifyCoveHold(2, 0, 343);
        Check(Available("CustomsReview") && !CoveNotice.Detained && CoveNotice.Reputation == 4,
            "cove cancelled");
        yield return Click("CustomsReview");
        yield return new WaitForSecondsRealtime(.55f);
        Check(Available("CustomsConfirm") && LabelOf("Terms").Contains("6"), "cove six silver reviewed");
        yield return InspectDispatch("confirm");
        yield return Click("CustomsConfirm");
        VerifyCoveHold(1, 0, 337);
        Check(CoveNotice.Detained && CoveNotice.Wanted && CoveNotice.Reputation == -2 &&
            SaveSystem.Standing(MaritimePower.Sun) == -1 && CoveNotice.RebateBps == 0 &&
            !GameObject.Find("CustomsReview") && LabelOf("Consequence").Contains("没收 1"), "cove detained");
        yield return InspectDispatch("receipt");
        yield return Esc();
        yield return Press(Key.J);
        LogLayout();
        Check(LabelOf("LogFoot").Contains("罚金 6"), "cove fine is separate");
        yield return Shot("journal");
        yield return Esc();
        yield return Press(Key.F5);
        Check(State.Voyage.Tick < CoveNotice.ReleaseAt, "cove saved during detention");
    }

    private static IEnumerator CoveRelease()
    {
        VerifyCoveHold(1, 0, 337);
        VerifyCoveCrew(12, 16);
        long release = CoveNotice.ReleaseAt, clear = CoveNotice.ClearAt;
        yield return Press(Key.N);
        Check(CoveNotice.Detained && CoveNotice.Wanted && clear - release == 16500 &&
            LabelOf("Authority").Contains("Star") && LabelOf("Treaty").Contains("detained") &&
            !GameObject.Find("CustomsReview"), "cove restored detained");
        yield return InspectDispatch("detention");
        yield return Esc();
        yield return Press(Key.F);
        Check(!Available("MarketReview"), "cove market held");
        yield return Click("MarketClose");
        yield return UntilHull(() => voyage.Tick >= release, 1650, 7);
        yield return Press(Key.N);
        Check(!CoveNotice.Detained && CoveNotice.Wanted && CoveNotice.Inspection &&
            LabelOf("Treaty").Contains("Under watch"), "cove released still wanted");
        yield return InspectDispatch("released");
        yield return Esc();
        yield return Press(Key.F);
        Check(Available("MarketReview"), "cove reopened for ordinary goods");
        yield return Click("MarketClose");
        yield return UntilHull(() => voyage.Tick >= clear, 17000, 20);
        yield return Press(Key.N);
        Check(!CoveNotice.Detained && !CoveNotice.Wanted && !CoveNotice.Inspection && CoveNotice.War &&
            CoveNotice.Banned("dye") && CoveNotice.Reputation == -2 && SaveSystem.Standing(MaritimePower.Sun) == -1 &&
            LabelOf("Treaty").Contains("War embargo"), "cove watch expired");
        yield return InspectDispatch("clear");
        yield return Esc();
        VerifyCoveHold(1, 0, 337);
        VerifyCoveCrew(12, 16);
        yield return Press(Key.F5);
        Check(State.Voyage.Tick >= clear, "cove saved after extra patrol");
    }

    private static IEnumerator CoveDutyStage()
    {
        yield return SelectTrialLocale(mode == "cove-reload");
        yield return Click("BtnContinue");
        yield return Scene("InitialHarbor");
        DeliveryScene();
        if (mode == "cove-duty") yield return CoveSupply();
        else if (mode == "cove-inspect") yield return CoveInspection();
        else if (mode == "cove-reload") yield return CoveRelease();
        else throw new InvalidOperationException(mode);
        Check(State.Voyage.Mode == "shore" && State.Voyage.ShoreId == Goods.Village &&
            State.Voyage.BerthId == Goods.Village && State.Voyage.Boat.CargoMass == Damage.CargoKg,
            mode + " complete");
    }
}
