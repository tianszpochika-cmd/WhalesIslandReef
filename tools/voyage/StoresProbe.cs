using System;
using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Whalebone.Gameplay;
using UnityEngine.UI;
using Whalebone.Gameplay.UI;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Survival;
using State = Whalebone.Systems.Save.GameState;

/// <summary>独立测试脚本。只通过真实行动、输入事件、时钟和存档核对操作结果。</summary>
public sealed partial class VoyageProbe
{
    private static bool withSupplies => Environment.GetEnvironmentVariable("WIR_STORES") == "1";

    private static int Stock(string key)
        => State.CurrentShip.Supplies.TryGetValue(key, out var n) ? n : 0;

    private static void CheckLabel(string key, int n, int capacity)
        => Check(G("Stores"+key).GetComponent<Text>().text == $"{n} / {capacity}", "inventory " + key + "=" + n);

    private static Button Work(string name) => G("Supply"+name).GetComponent<Button>();

    private static IEnumerator Stores(bool atCamp = false)
    {
        yield return Press(atCamp ? Key.F : Key.B);
        yield return Wait(14);
        Check(G("ShipStores").activeInHierarchy && Time.timeScale == 1, "stores open, voyage clock live");
        Canvas.ForceUpdateCanvases();
        foreach (var t in G("ShipStores").GetComponentsInChildren<Text>())
        {
            if (string.IsNullOrWhiteSpace(t.text)) continue;
            if (t.cachedTextGenerator.characterCountVisible == 0 || t.preferredHeight > t.rectTransform.rect.height + 2)
                throw new InvalidOperationException("invisible or clipped: " + t.name + " / " + t.text);
        }
        Check(true, "stores captions fit");
    }

    private static IEnumerator CheckInitialStores()
    {
        yield return Stores();
        CheckLabel("Water", 20, 40);
        CheckLabel("Food", 20, 40);
        Check(!Work("Water").interactable && !Work("Fish").interactable, "ashore has no remote harvest");
        var before = walker.transform.position;
        yield return Press(Key.W);
        yield return Press(Key.M);
        yield return Press(Key.T);
        Check(!GameObject.Find("CrewPanel") && !GameObject.Find("HarborChartPanel") &&
            Vector3.Distance(before,walker.transform.position) < .005f, "stores block controls and other panels");
        yield return Shot("stores");
        yield return Esc();
        Check(!GameObject.Find("ShipStores") && Time.timeScale == 1, "escape closes stores only");
    }

    private static IEnumerator CheckFishing()
    {
        yield return Stores();
        Check(Work("Fish").interactable && !Work("Fruit").interactable, "anchored fishing, no remote fruit");
        yield return Click("SupplyFish");
        yield return Wait(8);
        Check(Stock("fish") == 1 && !Work("Fish").interactable, "catch and cooldown");
        CheckLabel("Fish", 1, 6);
        yield return Shot("fishing");
        yield return Press(Key.B);
        Check(!GameObject.Find("ShipStores"), "B closes stores");
    }

    private static IEnumerator Act(string name)
    {
        var limit = Time.realtimeSinceStartup + 4;
        while (!Work(name).interactable && Time.realtimeSinceStartup < limit) yield return null;
        Check(Work(name).interactable, name + " available");
        yield return Click("Supply"+name);
        yield return new WaitForSecondsRealtime(.32f);
        Check(G("SupplyResult").GetComponent<Text>().text.Contains(Localization.IsEnglish ? "Saved" : "已保存"),
            name + " committed " + G("SupplyResult").GetComponent<Text>().text);
    }

    private static IEnumerator VisitCamp()
    {
        yield return Press(Key.F);
        Check(!GameObject.Find("ShipStores") && !GameObject.Find("MarketPanel"), "no trade or remote spring at landing");
        yield return Walk((float)SupplyRules.SpringX,(float)SupplyRules.SpringZ);
        yield return Wait(12);
        yield return Shot("spring");
        yield return Stores(true);
        CheckLabel("Water",18,40);
        CheckLabel("Fish",1,6);
        Check(!Work("Cook").interactable && !Work("Craft").interactable && !Work("Fish").interactable,
            "no fire, tools, or fishing at spring yet");
        yield return Shot("before");
        yield return Act("Wood");
        Check(Stock("wood")==2 && !Work("Water").interactable, "gathering delay shared");
        yield return Act("Craft");
        Check(Stock("wood")==0 && !Work("Craft").interactable, "tool made once");
        yield return Act("Water");
        Check(Stock("water")==26, "tool delivers eight water");
        yield return Act("Fruit");
        Check(Stock("fruit")==3, "fresh fruit held");
        yield return Act("Wood");
        Check(Stock("wood")==3, "improved wood yield");
        yield return Act("Light");
        yield return Act("Cook");
        Check(Stock("food")==22 && Stock("fish")==0, "fish consumed and two meals cooked");
        yield return Act("Torch");
        Check(Stock("wood")==1 && G("CampFlame") && G("PitchTorch"), "camp and hand torch both visible");
        yield return ObserveGrip();
        yield return Shot("camp-ready");
        yield return Click("StoresClose");
        yield return Wait(10);
        yield return Shot("fire");
        yield return Press(Key.F5);
    }

    private static IEnumerator ObserveGrip()
    {
        var digits = walker.GetComponentsInChildren<Transform>();
        var index = digits.Single(b=>b.name.EndsWith("RightHandIndex1",StringComparison.Ordinal));
        var thumb = digits.Single(b=>b.name.EndsWith("RightHandThumb1",StringComparison.Ordinal));
        var tip = digits.Single(b=>b.name.EndsWith("RightHandIndex4",StringComparison.Ordinal));
        var wrist = digits.Single(b=>b.name.EndsWith("RightHand",StringComparison.Ordinal));
        var rod = G("PitchTorch").transform;
        Debug.Log("[Grip] before LateUpdate tip="+Vector3.Distance(tip.position,wrist.position));
        yield return new WaitForEndOfFrame();
        var cross = Vector3.ProjectOnPlane(thumb.position-wrist.position,index.position-wrist.position);
        Debug.Log($"[Grip] rendered tip={Vector3.Distance(tip.position,wrist.position):F4} across={Vector3.Angle(cross,rod.up):F3} tilt={Vector3.Angle(rod.up,Vector3.up):F3} flame={Vector3.Angle(G("TorchFlame").transform.up,Vector3.up):F3}");
        Check(Vector3.Distance(tip.position,wrist.position)<.16f && Vector3.Angle(cross,rod.up)<4f &&
              Vector3.Angle(rod.up,Vector3.up)<=60.1f && Vector3.Angle(G("TorchFlame").transform.up,Vector3.up)<.1f,
              "fingers close around inclined shaft, flame upright");
    }

    // 用同一份抵达礁岛的副本验证事件、受扰休息与两个重开。除键鼠外仅调整回放倍率。
    private static IEnumerator CampStage()
    {
        yield return Click("BtnContinue");
        yield return Scene("InitialHarbor");
        voyage = UnityEngine.Object.FindFirstObjectByType<HarborVoyage>();
        walker = UnityEngine.Object.FindFirstObjectByType<HarborWalker>();
        var member=State.CrewAgents.Single();
        Check(voyage.Docked==IslandChart.Islet && walker.Mode=="shore" && member.Role=="deckhand",
            "crew safe at spring");
        if (mode=="camp-check")
        {
            var payment=member.Stats.Fatigue;
            var snapshot=File.ReadAllBytes(Path.Combine(root,"save.db"));
            yield return Press(Key.L);
            LogLayout();
            Check(LabelOf("LogSubject").Contains("飞火") && LabelOf("LogDetails").Contains("扑灭"),
                "fire incident retained after successful rest and reload");
            yield return Esc();
            yield return Stores(true);
            Check(LabelOf("RestLabel").Contains("围火") && member.Stats.Fatigue==payment &&
                snapshot.SequenceEqual(File.ReadAllBytes(Path.Combine(root,"save.db"))),
                "opening after completed rest does not repeat the benefit");
            yield break;
        }
        yield return Stores(true);
        if (mode=="camp-start")
        {
            yield return ObserveGrip();
            Check(voyage.Tick<43700 && member.Stats.Fatigue>10 && G("CampRest").GetComponent<Button>().interactable,
                "tired crew eligible before embers");
            yield return Click("CampRest");
            yield return Wait(12);
            Check(LabelOf("RestLabel").Contains("中止"),"off watch rest started");
            yield return Shot("rest-at-fire");
            var fatigue = member.Stats.Fatigue;
            yield return WaitTick(43765);
            yield return Wait(18);
            Check(!GameObject.Find("CampFlame") && GameObject.Find("PitchTorch") &&
                member.Stats.Fatigue==fatigue && !G("CampRest").GetComponent<Button>().interactable,
                "windblown embers stop rest without reward or extinguishing torch");
            yield return Esc();
            yield return Press(Key.L);
            LogLayout();
            Check(LabelOf("LogSubject").Contains("飞火"),"just committed fire incident visible");
            yield return Shot("embers");
            yield return Esc();
            yield return Stores(true);
            yield return Act("Light");
            yield return Click("CampRest");
            yield return Wait(12);
            Check(LabelOf("RestLabel").Contains("中止"),"fresh rest after relighting");
            yield return Esc();
            yield return Press(Key.F5);
            Check(State.Voyage.Tick==voyage.Tick || State.Voyage.Tick>=voyage.Tick-30,"rest saved mid-session");
            yield break;
        }

        Check(LabelOf("RestLabel").Contains("中止"),"active rest resumed");
        var start=voyage.Tick;
        float prior=member.Stats.Fatigue;
        yield return WaitTick(start+1330);
        yield return Wait(15);
        Check(LabelOf("RestLabel").Contains("围火") && member.Stats.Fatigue<=prior-2 &&
            LabelOf("SupplyResult").Contains("额外"),"complete rest and apply fatigue bonus once");
        yield return Shot("rested");
        yield return Esc();
        yield return Press(Key.F5);
    }

    private static IEnumerator ResumeCamp()
    {
        Check(Stock("water")==26 && Stock("food")==22 && Stock("fruit")==3 &&
            Stock("wood")==1 && Stock("fish")==0, "fresh stock after cold start");
        Check(G("CampFlame") && G("PitchTorch"), "both lights restored on cold start");
        var crackle = G("CampFlame").GetComponent<AudioSource>();
        Check(crackle && crackle.clip && crackle.clip.name == "campfire_loop" && crackle.loop &&
            crackle.isPlaying && crackle.volume > 0, "campfire spatial loop restored");
        yield return Shot("resumed-fire");
        yield return Stores(true);
        Check(G("StoresSources").GetComponent<Text>().text.Contains("16") && !Work("Craft").interactable,
            "depleted spring and tool survive restart");
        yield return Act("Extinguish");
        Check(!GameObject.Find("CampFlame") && G("PitchTorch"), "putting out campfire preserves hand torch");
        Check(!crackle.isPlaying, "campfire audio stopped with fire");
        yield return Act("Light");
        for (int i = 0; i < 3; i++) yield return Act("Wood");
        Check(Stock("wood")==7 && !GameObject.Find("DryBranches"), "last bundle taken; source hidden");
        yield return Shot("depleted");
        yield return Esc();
        var before = voyage.Tick;
        yield return Press(Key.M);
        yield return new WaitForSecondsRealtime(.45f);
        long stop = voyage.Tick;
        yield return Wait(12);
        Check(Time.timeScale == 0 && voyage.Tick == stop && stop >= before, "chart freezes supply clock");
        yield return Esc();
        Check(Time.timeScale == 1, "map returned to active voyage");
        yield return Shot("gathered");
    }

    private static IEnumerator CheckFinalStores()
    {
        Check(Stock("water")==20 && Stock("food")==21 && Stock("fruit")==0 &&
              Stock("wood")==7 && Stock("fish")==0, "ration history: fruit first, no duplicate issue");
        Check(!GameObject.Find("PitchTorch") && !GameObject.Find("CampFlame"), "fires expired");
        yield return Stores();
        CheckLabel("Food",21,40);
        yield return Shot("home-stores");
        yield return Click("StoresClose");
    }

    private static IEnumerator WaitTick(long target)
    {
        Time.maximumDeltaTime = 2f;
        Time.timeScale = 100;
        while (voyage.Tick < target) yield return null;
        Time.timeScale = 1;
        yield return Wait(6);
    }

    private static IEnumerator Observe(WeatherKind kind, long target)
    {
        yield return WaitTick(target);
        var weather = voyage.TestWeather;
        Check(weather.Model == WeatherModel.Coastal && weather.Kind == kind, "five-weather frame " + kind);
        var sample = CoastalWater.At(0,3.45,weather);
        Debug.Log(FormattableString.Invariant($"[Climate] {kind} tick={weather.Tick} rain={weather.Rain:F3} tide={sample.Tide:F5} visibility={weather.Visibility:F2} density={RenderSettings.fogDensity:F6}"));
        Check(Math.Abs(RenderSettings.fogDensity - 3.912 / weather.Visibility) < .00001,
            "physical visibility applied");
        yield return Shot(kind.ToString());
        if (kind == WeatherKind.Fog)
        {
            yield return Press(Key.M);
            Check(G("ChartConditions").GetComponent<Text>().text.Contains("135 m"), "chart shows fog visibility");
            yield return Shot("fog-chart");
            yield return Esc();
        }
    }

    private static IEnumerator ProvisionsStage()
    {
        bool cold = mode == "provision-reload";
        if (cold) yield return Click("BtnContinue");
        else
        {
            yield return Click("BtnSettings");
            var menu = G("SettingsPanel").GetComponentsInChildren<Dropdown>()[1];
            menu.name = "StoresLanguage";
            yield return Click("StoresLanguage");
            yield return new WaitForSecondsRealtime(.32f);
            var choices = menu.GetComponentsInChildren<Toggle>();
            choices[1].name = "StoresEnglish";
            yield return Click("StoresEnglish");
            yield return new WaitForSecondsRealtime(.32f);
            yield return Click("BtnClose");
            yield return Click("BtnNewGame");
            G("CaptainInput").GetComponent<InputField>().text = "Skipper";
            yield return Click("BtnConfirm");
        }
        yield return Scene("InitialHarbor");
        voyage = UnityEngine.Object.FindFirstObjectByType<HarborVoyage>();
        walker = UnityEngine.Object.FindFirstObjectByType<HarborWalker>();
        Check(Localization.IsEnglish && walker.Mode == "shore" && voyage.Docked == IslandChart.Town, "English harbor");
        if (!cold)
        {
            yield return Stores();
            yield return Shot("starting");
            yield return Click("StoresClose");
            yield return Observe(WeatherKind.Clear, 1000);
            yield return Observe(WeatherKind.Rain, 3000);
            yield return Observe(WeatherKind.Cloudy, 6000);
            yield return Observe(WeatherKind.Fog, 24000);
            yield return Observe(WeatherKind.Gale, 30000);
            Check(Stock("water") == 18 && Stock("food") == 20, "one water round by 30000");
            yield return WaitTick(60000);
            Check(Stock("water") == 16 && Stock("food") == 18, "water and food by 60000");
            yield return WaitTick(330000);
            Check(Stock("water") == 0 && Stock("food") == 10 && !walker.CanSprint, "thirst stops sprint");
            yield return Stores();
            yield return Shot("thirst");
            yield return Esc();
            yield return WaitTick(660000);
            yield return Press(Key.F5);
        }
        Check(voyage.Tick >= 660000 && voyage.Tick < 670000 &&
              Stock("water") == 0 && Stock("food") == 0 && !walker.CanSprint,
              "empty larder and reduced effort");
        yield return Stores();
        Check(G("StoresCondition").GetComponent<Text>().text.Contains("Short by 2 water and 2 food"),
            "current shortfalls shown");
        CheckLabel("Water", 0, 40);
        CheckLabel("Food", 0, 40);
        yield return Shot("empty");
        yield return Esc();
        if (cold)
        {
            var before = walker.transform.position;
            var start = voyage.Tick;
            InputSystem.QueueStateEvent(keys, new KeyboardState(Key.LeftShift,Key.D));
            yield return new WaitForSecondsRealtime(.46f);
            InputSystem.QueueStateEvent(keys, new KeyboardState());
            yield return Wait(4);
            float distance = Vector3.Distance(before, walker.transform.position);
            float elapsed = (voyage.Tick-start) / 50f;
            Check(distance > .15f && distance < elapsed*2.2f,
                $"can walk but not sprint {distance:F2}m over {elapsed:F2}s");
        }
    }
}
