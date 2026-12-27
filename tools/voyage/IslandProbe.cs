using System;
using System.Collections;
using System.IO;
using System.Globalization;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Whalebone.Gameplay;
using Whalebone.Gameplay.UI;
using Whalebone.Systems.Navigation;
using State = Whalebone.Systems.Save.GameState;
using IslandTrial;

/// <summary>三岛独立验证，岸上全程使用 UI 与输入事件，水上以控制器逐步发出合法操纵。</summary>
public sealed partial class VoyageProbe
{
    // 只供三岛测试。预期来自同种子、同库存的手算货单，不读取游戏余额或 UI 作为期望值。
    private static class IslandTerms
    {
        private static bool Legacy => Environment.GetEnvironmentVariable("WIR_ISLAND_TERMS") switch
        {
            "trade-v1" => true,
            null or "" or "trade-weather-v1" => false,
            _ => throw new InvalidOperationException("unknown island price fixture")
        };

        internal const int RoundTripLoss = 70;
        internal const int Wages = 3;
        internal const int Water = 11;
        internal static int SugarSale => Legacy ? 165 : 187;
        internal static int HerbsCost => Legacy ? 86 : 95;
        internal static int HerbsSale => Legacy ? 113 : 116;
        internal static int Purchases => 139 + HerbsCost;
        internal static int Sales => SugarSale + HerbsSale;
        internal static int Tax => Legacy ? 21 : 22;
        internal static int AfterSugar => 361 + SugarSale;
        internal static int AtVillage => AfterSugar - HerbsCost;
        internal static int AtReturn => AtVillage + HerbsSale;
        internal static int Profit => Sales - Purchases;
        internal static string ProfitText => "+" + Profit;
        internal static int LossBeforePay => AtReturn - RoundTripLoss;
        internal static int LossAfterPay => LossBeforePay - Wages;
        internal static string LossText => (Profit - RoundTripLoss).ToString(CultureInfo.InvariantCulture);
        internal static int WaterBonus => (Profit - Water - Wages) / 5;
        internal static int WaterAfterPay => AtReturn - Water - Wages - WaterBonus;
        internal static int AfterPay(int choice) => choice switch
        {
            0 => AtReturn - Wages,
            1 => AtReturn - Wages - (Profit - Wages) / 5,
            2 => AtReturn - Wages - (Profit - Wages) * 2 / 5,
            3 => AtReturn,
            _ => throw new ArgumentOutOfRangeException(nameof(choice))
        };
    }

    private static IIslandPilot pilot;
    private static StreamWriter route;
    private static int sailTicks, rowTicks, originalTick;
    private static bool midway;
    private static HarborVoyage voyage;
    private static HarborWalker walker;
    private static void Command(FishingBoat boat, VesselCommand cmd, double amount)
    {
        var outcome = boat.Command(HelmSource.Player, cmd, amount);
        if (outcome != VesselCommandResult.Applied && outcome != VesselCommandResult.AlreadySet)
            throw new InvalidOperationException("failed " + cmd + " at " + boat.LastTick + " " + outcome);
    }

    // 仅在测试工程副本的正常 FixedUpdate、Step 前调用。没有移动、写档或改钟入口。
    public static void IslandInput(FishingBoat vessel, WeatherFrame frame)
    {
        if (pilot == null) return;
        try
        {
            bool navigating = pilot.TryPlan(vessel, frame, out var request);
            if (frame.Tick % 50 == 0 || request.Weigh || request.Drop || !navigating)
                route.WriteLine(FormattableString.Invariant($"{frame.Tick},{pilot.Waypoint},{vessel.X:F5},{vessel.Z:F5},{vessel.Heading:F3},{vessel.Speed:F3},{vessel.Sail:F3},{vessel.CargoMass},{vessel.Draft:F5},{frame.Kind},{frame.WindSpeed},{request.Drive:F3},{request.Turn:F3}"));
            if (!navigating)
            {
                pilot = null;
                Time.timeScale = 1;
                return;
            }
            if (request.Weigh) Command(vessel,VesselCommand.WeighAnchor,0);
            Command(vessel,VesselCommand.Sail,request.Sail);
            Command(vessel,VesselCommand.Rudder,request.Rudder);
            if (request.Sail > 0) sailTicks++;
            if (request.Row)
            {
                if (vessel.Row(HelmSource.Player, request.Drive, request.Turn) != VesselCommandResult.Applied)
                    throw new InvalidOperationException("rowing refused");
                rowTicks++;
            }
            if (request.Drop) Command(vessel,VesselCommand.DropAnchor,0);
            if (request.Halfway) midway = true;
        }
        catch (Exception ex)
        {
            pilot = null;
            route.Flush();
            Debug.LogError("[Island] " + ex);
            Application.Quit(62);
        }
    }

    private static IEnumerator Walk(float x, float z, bool narrow=false)
    {
        var target = new Vector3(x, 0, z);
        // 顶住终点方向会积累横向偏航。逐段追踪脚下路径，仍走正常相机和键鼠事件。
        var start = Vector3.ProjectOnPlane(walker.transform.position, Vector3.up);
        var direction = (target - start).normalized;
        float timeout = Time.realtimeSinceStartup + 12;
        Key held = Key.None;
        while (true)
        {
            var delta = target - walker.transform.position;
            delta.y = 0;
            if (delta.magnitude < (narrow ? .034f : .11f)) break;
            if (Time.realtimeSinceStartup > timeout)
            {
                Debug.LogError($"[Island] walk from {walker.transform.position} to {target} stalled");
                Application.Quit(63);
                yield break;
            }
            var forward = Vector3.ProjectOnPlane(Camera.main.transform.forward, Vector3.up).normalized;
            float along = Vector3.Dot(delta, direction);
            Vector3 steering = delta - direction * Mathf.Max(0, along - (narrow ? .052f : .19f));
            float f = Vector3.Dot(steering, forward), r = Vector3.Dot(steering, Vector3.Cross(Vector3.up, forward));
            var key = Mathf.Abs(f) > Mathf.Abs(r) ? (f > 0 ? Key.W : Key.S) : (r > 0 ? Key.D : Key.A);
            if (key != held) InputSystem.QueueStateEvent(keys, new KeyboardState(key));
            held = key;
            yield return null;
        }
        InputSystem.QueueStateEvent(keys, new KeyboardState());
        yield return Wait(6);
    }

    private static IEnumerator Board(IslandSite site)
    {
        yield return Walk((float)site.LandingX, (float)site.LandingZ);
        yield return Walk((float)site.FootX, (float)site.FootZ);
        var plank = G("Gangplank").transform.position;
        yield return Walk(plank.x, plank.z);
        var deck = voyage.transform.TransformPoint(-.86f, .51f, -.12f);
        yield return Walk(deck.x, deck.z);
        if (withSupplies && mode == "island-out") yield return CheckFishing();
        yield return Press(Key.E);
        Check(walker.Steering && voyage.Docked == site, "board and take helm " + site.Id);
    }

    private static IEnumerator Shore(IslandSite site)
    {
        yield return Press(Key.E);
        Check(!walker.Steering && voyage.Docked == site, "release helm " + site.Id);
        var plank = G("Gangplank").transform.position;
        yield return Walk(plank.x, plank.z);
        yield return Walk((float)site.FootX, (float)site.FootZ);
        yield return Walk((float)site.LandingX, (float)site.LandingZ);
        Check(walker.Mode == "shore" && IslandChart.ShoreAt(walker.transform.position.x,
            walker.transform.position.z) == site, "ashore " + site.Id);
        yield return Shot("ashore");
    }

    // 所有派生副本共用本次构建的隔离语言键。显式选择目标，避免英文旧档污染下一轮。
    private static IEnumerator SelectTrialLocale(bool english)
    {
        if (english==Localization.IsEnglish) yield break;
        yield return Click("BtnSettings");
        var list=G("SettingsPanel").GetComponentsInChildren<Dropdown>()[1];
        list.name="TrialLanguage";
        yield return Click("TrialLanguage");
        yield return new WaitForSecondsRealtime(.33f);
        list.GetComponentsInChildren<Toggle>()[english ? 1 : 0].name="TrialLocale";
        yield return Click("TrialLocale");
        yield return new WaitForSecondsRealtime(.33f);
        yield return Click("BtnClose");
        Check(Localization.IsEnglish==english,english ? "English from settings" : "restored Chinese from settings");
    }

    private static IEnumerator MarketAt(IslandSite site)
    {
        yield return Walk((float)site.BerthX + .4f, (float)site.BerthZ - 8.3f);
        yield return Press(Key.F);
        Check(G("MarketPanel").activeInHierarchy &&
            G("MarketPanel").GetComponentsInChildren<Text>().Any(t => t.name == "Port" &&
            t.text == HarborChart.SiteName(site)), "correct port " + site.Id);
        var merchant = G("ph_harbor_merchant").transform.Find("Human_Mesh/TraderDisplay").GetComponent<SkinnedMeshRenderer>();
        Check(merchant.enabled && merchant.bones.Length == 41 && merchant.sharedMesh.name == "crew_trader_v1" &&
            merchant.HasPropertyBlock() == (site == IslandChart.Village) &&
            G("TraderPortrait").GetComponent<Image>().sprite.name == "crew_trader_v1_portrait","trader rig and apron "+site.Id);
        Check(G("MarketRepair").GetComponent<Button>().interactable == (site == IslandChart.Town),
            "repair limited to town");
        yield return Shot("ledger");
    }

    private static IEnumerator Order(string item, bool sell, int amount, int expected)
    {
        yield return Click(sell ? "MarketSell" : "MarketBuy");
        yield return Click("MarketRow_" + item);
        if (amount == 10)
        {
            yield return Click("MarketDelta10");
            yield return Click("MarketDelta-1");
        }
        else for (int n = 1; n < amount; n++) yield return Click("MarketDelta1");
        yield return Click("MarketReview");
        yield return Click("MarketConfirm");
        Check(G("MarketAgain").activeSelf && State.CurrentPlayer.Money == expected,
            "settled " + item + " " + amount + " purse=" + State.CurrentPlayer.Money);
        yield return Shot("receipt-" + item);
        yield return Click("MarketAgain");
    }

    private static IEnumerator Choose(IslandSite destination, string button)
    {
        yield return Press(Key.M);
        Check(Time.timeScale == 0 && G("HarborChartPanel").activeSelf, "opened chart");
        var before = voyage.Tick;
        yield return Click(button);
        Check(G("ChartDestination").GetComponent<Text>().text == HarborChart.SiteName(destination), "choose " + destination.Id);
        Check(voyage.Tick == before, "selection did not alter physics");
        yield return Shot("chart");
        if (destination == IslandChart.Town) yield return Esc();
        else yield return Click("ChartClose");
        Check(!GameObject.Find("HarborChartPanel") && Time.timeScale == 1, "chart closed safely");
    }

    private static IEnumerator Navigate(IslandSite from, IslandSite to)
    {
        Check(voyage.Docked == from && walker.Steering, "ready for pilot");
        bool observe=Environment.GetEnvironmentVariable("WIR_SEA_CHECK")=="1";
        originalTick = (int)voyage.Tick;
        Time.maximumDeltaTime = .8f;
        Time.timeScale = 35;
        using (route = new StreamWriter(Path.Combine(root, mode + "-route.csv")))
        {
            route.WriteLine("tick,waypoint,x,z,heading,speed,sail,kg,draft,weather,wind,drive,turn");
            pilot = State.CurrentShip.ShipTypeId=="sloop" ? (IIslandPilot)new SloopPilot(from,to) : new IslandPilot(from,to);
            while (pilot != null)
            {
                if (observe) yield return ObserveWater();
                if (midway)
                {
                    midway = false;
                    Time.timeScale = 1;
                    yield return Press(Key.F5);
                    Check(State.Voyage != null && State.Voyage.Mode == "helm" && State.Voyage.BerthId == null &&
                        State.Voyage.Tick > originalTick, "mid-ocean snapshot");
                    yield return Shot("ocean");
                    Time.timeScale = 35;
                }
                yield return null;
            }
        }
        yield return Wait(12);
        Check(voyage.Docked == to && GameObject.Find("Gangplank") && rowTicks > 0,
            $"arrived {to.Id} tick={voyage.Tick} row={rowTicks} sail={sailTicks}");
        Check(UnityEngine.Object.FindObjectsByType<HarborVoyage>(FindObjectsSortMode.None).Length == 1 &&
            State.CrewAgents.Count == 1, "one ship and one sailor");
        if (observe) CheckObservations();
        yield return Shot("moored");
    }

    private static IEnumerator Journal(bool afterLoad)
    {
        yield return Press(Key.L);
        LogLayout();
        Check(G("CaptainsLog").GetComponentsInChildren<Text>().Any(x=>x.text.Contains("沉船线索")),
            afterLoad ? "wreck clue survives process restart" : "lookout sees wreckage underway");
        Check(G("JournalSketch").GetComponent<Graphic>().canvasRenderer.cull==false,
            "journal illustration visible");
        long tick=voyage.Tick;
        yield return Shot("journal");
        Check(tick==voyage.Tick,"journal pauses event clock");
        yield return Esc();
    }

    private static IEnumerator IslandStage()
    {
        var town = IslandChart.Town;
        var reef = IslandChart.Islet;
        var village = IslandChart.Village;
        bool first = mode == "island-out";
        bool losing = Environment.GetEnvironmentVariable("WIR_LOSS") == "1";
        int spread = losing ? IslandTerms.RoundTripLoss : 0;
        if (first)
        {
            yield return Click("BtnNewGame");
            G("CaptainInput").GetComponent<InputField>().text = "群岛";
            yield return Click("BtnConfirm");
        }
        else yield return Click("BtnContinue");
        yield return Scene("InitialHarbor");
        voyage = UnityEngine.Object.FindFirstObjectByType<HarborVoyage>();
        walker = UnityEngine.Object.FindFirstObjectByType<HarborWalker>();
        var origin = first || mode == "island-check" ? town : mode == "island-cove" ? reef : village;
        Check(voyage.Docked == origin && walker.Mode == "shore" &&
            (first || State.Voyage.ShoreId == origin.Id), "restored " + origin.Id);
        if (mode == "island-check")
        {
            if (withSupplies) yield return CheckFinalStores();
            Check(State.CurrentPlayer.Money == IslandTerms.AtReturn-spread && State.CurrentShip.Cargo.Count == 0, "final balance after restart");
            if (losing)
            {
                yield return Press(Key.J);
                LogLayout();
                Check(LabelOf("Value7")==IslandTerms.LossText && LabelOf("Value8")==IslandTerms.LossBeforePay.ToString(),"loss shown after restart");
                for (int n=1; n<=2; n++)
                {
                    yield return Click("LogOption"+n);
                    Check(!GameObject.Find("LogSubmit") && LabelOf("LogNote").Contains("利润不足"),
                        "negative result blocks percentage "+n);
                }
                yield return Shot("loss");
                yield return Click("LogOption0");
                yield return Click("LogSubmit");
                yield return new WaitForSecondsRealtime(.42f);
                yield return Click("LogSubmit");
                Check(State.CurrentPlayer.Money==IslandTerms.LossAfterPay && LabelOf("Value8")==IslandTerms.LossAfterPay.ToString() &&
                    State.CrewAgents.Single().Memory.ExportSnapshot().Events.Count(e=>e.Kind.StartsWith("payroll:"))==1,
                    "loss permits wages without a bonus");
                yield return Shot("earned");
                yield return Esc();
                yield break;
            }
            yield return MarketAt(town);
            yield return Click("MarketClose");
            yield return Board(town);
            yield return Press(Key.Space);
            yield return Press(Key.W,.55f);
            Check(!voyage.Connected && voyage.Docked == null, "next departure");
            yield break;
        }
        if (first)
        {
            if (withSupplies) yield return CheckInitialStores();
            yield return Shot("town");
            yield return MarketAt(town);
            if (losing)
            {
                // 两次按同港买卖差价成交，使用实际柜台和税率。出港货舱与盈利路线相同。
                for (int i=0; i<2; ++i)
                {
                    yield return Order("sugar", false, 10, 361-i*35);
                    yield return Order("sugar", true, 10, 465-i*35);
                }
            }
            yield return Order("sugar", false, 10, 361-spread);
            yield return Click("MarketClose");
        }
        if (origin == reef && withSupplies)
        {
            yield return Journal(true);
            yield return ResumeCamp();
        }
        if (origin == reef && !withSupplies)
        {
            yield return Press(Key.F);
            Check(!GameObject.Find("MarketPanel"), "no market on reef");
            yield return Walk(255.9f,446.4f);
            yield return Shot("inland");
        }
        var target = first ? reef : origin == reef ? village : town;
        yield return Board(origin);
        if (first && withSupplies)
        {
            yield return Press(Key.L);
            LogLayout();
            Check(LabelOf("LogBalance").EndsWith(" 次") && LabelOf("LogBalance").Contains("0"),"journal initially empty");
            yield return Press(Key.R);
            yield return Click("LogOption0");
            Check(State.CrewAgents.Single().Role=="lookout","lookout explicitly assigned for the outward leg");
            yield return Esc();
        }
        yield return Choose(target, first ? "ChartMapIslet" : origin == reef ? "ChartVillage" : "ChartMapTown");
        yield return Navigate(origin, target);
        if (first && withSupplies)
        {
            yield return Journal(false);
            yield return Press(Key.R);
            if (State.CrewAgents.Single().Role=="lookout") yield return Click("LogOption0");
            Check(State.CrewAgents.Single().Role=="deckhand" && State.CrewAgents.Single().Stats.Fatigue>0,
                "lookout can stand down at reef after work");
            yield return Esc();
        }
        yield return Shore(target);
        if (target == reef && withSupplies) yield return VisitCamp();
        if (target == village)
        {
            yield return MarketAt(village);
            yield return Order("sugar", true, 10, IslandTerms.AfterSugar-spread);
            yield return Order("herbs", false, 6, IslandTerms.AtVillage-spread);
            yield return Click("MarketClose");
        }
        if (target == town)
        {
            // 不安排露营的路线约早到 20 秒。两条对照路线统一在同一场降雨内卖出草药。
            // 仅等待原世界时钟推进，无改价、改时、写档或主动操作。
            while (voyage.Tick < 132600) yield return null;
            yield return MarketAt(town);
            yield return Order("herbs", true, 6, IslandTerms.AtReturn-spread);
            yield return Click("MarketClose");
        }
        yield return Press(Key.F5);
        Check(State.Voyage.ShoreId == target.Id && State.Voyage.BerthId == target.Id, "saved shore " + target.Id);
    }
}
