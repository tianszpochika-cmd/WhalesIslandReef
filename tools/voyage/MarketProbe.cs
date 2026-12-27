using System;
using System.Collections;
using System.Linq;
using System.IO;
using UnityEngine.EventSystems;
using SaveSystem = Whalebone.Systems.Save.SaveSystem;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Whalebone.Gameplay;
using Whalebone.Gameplay.UI;
using State = Whalebone.Systems.Save.GameState;

/// <summary>仅合入隔离测试包。以输入事件核对旧档、柜台、交易意图、成交回执和再次进入。</summary>
public sealed partial class VoyageProbe
{
    private static IEnumerator MarketOpening()
    {
        yield return Press(Key.F);
        yield return Wait(8);
        Check(G("MarketPanel").activeInHierarchy && G("MarketWallet").GetComponent<Text>().text.Contains(
            State.CurrentPlayer.Money.ToString()), "actual market opened with correct purse");
        Canvas.ForceUpdateCanvases();
        foreach (var text in G("MarketPanel").GetComponentsInChildren<Text>())
        {
            if (string.IsNullOrEmpty(text.text)) continue;
            if (text.cachedTextGenerator.characterCountVisible <= 0)
                throw new InvalidOperationException("market text invisible " + text.name);
            if (text.preferredHeight > text.rectTransform.rect.height + 2)
                throw new InvalidOperationException("market text clipped " + text.name + " " + text.preferredHeight);
        }
        Check(true, "visible ticket and ten lines fit");
    }

    private static IEnumerator WalkToCounter()
    {
        var walker = G("PlayerSpawn").transform;
        var counter = G("PortMarket").transform;
        InputSystem.QueueStateEvent(keys, new KeyboardState(Key.D));
        var limit = Time.realtimeSinceStartup + 5;
        while (counter.InverseTransformPoint(walker.position).z < -1.64f && Time.realtimeSinceStartup < limit)
            yield return null;
        InputSystem.QueueStateEvent(keys, new KeyboardState());
        yield return Wait(6);
        Debug.Log("[Voyage] counter relative " + counter.InverseTransformPoint(walker.position));
        Check(counter.InverseTransformPoint(walker.position).z > -1.9, "reached counter on foot");
    }

    private static IEnumerator InspectStall()
    {
        var stall = G("PortMarket").transform;
        var camera = Camera.main;
        var controller = camera.GetComponent<CameraFollow>();
        var oldPos = camera.transform.position;
        var oldRot = camera.transform.rotation;
        controller.enabled = false;
        var look = stall.TransformPoint(new Vector3(0, 1.26f, 0));
        camera.transform.position = stall.TransformPoint(new Vector3(1.36f, 1.64f, -4.8f));
        camera.transform.LookAt(look);
        yield return Shot("merchant");
        camera.transform.SetPositionAndRotation(oldPos,oldRot);
        controller.enabled = true;
    }

    // B 不加载港口或渲染 UI。使用与 A 相同的隔离数据库，唯一写操作是正常的 Save()。
    private static string SyncPath(string suffix)
    {
        string run = Environment.GetEnvironmentVariable("WIR_MARKET_SYNC");
        if (!Guid.TryParseExact(run, "N", out _) || !File.Exists(Path.Combine(root, "test.marker")))
            throw new InvalidOperationException("Missing the isolated two-player handshake");
        return Path.Combine(root, "market-stale-" + run + suffix);
    }

    private static void SaveInSecondProcess()
    {
        string expected = File.ReadAllText(SyncPath(".ready"));
        var source = SaveSystem.Preview();
        Check(source.Revision == expected && SaveSystem.LoadCurrent(source) && State.MarketProbeRevision == expected &&
            State.CurrentPlayer.Money == 361 && State.CurrentShip.Cargo["sugar"] == 10,
            "writer loaded buyer snapshot");
        SaveSystem.Save();
        var committed = SaveSystem.Preview();
        Check(!string.IsNullOrWhiteSpace(committed.Revision) && committed.Revision != expected &&
            State.MarketProbeRevision == committed.Revision && errors == 0, "writer committed one new revision");
        done = true;
        Debug.Log("[Voyage] DONE " + mode);
        Application.Quit(0);
    }

    private static IEnumerator StaleMarket()
    {
        yield return Click("MarketSell");
        var original = State.MarketProbeRevision;
        string db = Path.Combine(root, "save.db");
        Check(!string.IsNullOrEmpty(original) && original == SaveSystem.Preview().Revision &&
            G("MarketReview").GetComponent<Button>().IsInteractable(), "reader ready to request review");
        string ready = SyncPath(".ready");
        string saved = SyncPath(".saved");
        // 先写完整版本再发布标志。B 在 Python 确认当前读者已进入正确柜台后才会启动。
        File.WriteAllText(ready + ".tmp", original);
        File.Move(ready + ".tmp", ready);
        float limit = Time.realtimeSinceStartup + 40;
        while (!File.Exists(saved) && Time.realtimeSinceStartup < limit) yield return null;
        Check(File.Exists(saved), "writer completed before review");
        string latest = SaveSystem.Preview().Revision;
        byte[] contents = File.ReadAllBytes(db);
        bool Unchanged() => contents.SequenceEqual(File.ReadAllBytes(db)) && SaveSystem.Preview().Revision == latest;
        Check(!string.IsNullOrEmpty(latest) && latest != original && State.MarketProbeRevision == original &&
            G("MarketPanel").activeInHierarchy, "reader still holds the older revision");

        yield return Click("MarketReview");
        Check(G("SlipDetail").GetComponent<Text>().text == MarketText.Reload &&
            G("SlipClose").GetComponent<Button>().IsInteractable() && !GameObject.Find("MarketConfirm") &&
            !GameObject.Find("MarketAgain") && State.CurrentPlayer.Money == 361 &&
            State.CurrentShip.Cargo["sugar"] == 10 && Unchanged(), "stale review blocked without trade");
        yield return Shot("conflict");
        yield return Esc();
        Check(!GameObject.Find("MarketPanel") && Time.timeScale == 1 && !GameObject.Find("PausePanel"),
            "first escape closes market only");
        yield return Esc();
        Check(Time.timeScale == 0 && G("PausePanel").activeInHierarchy, "second escape pauses voyage");
        for (int pass = 0; pass < 3; ++pass)
        {
            yield return Click("MainMenu");
            string explanation = G("StaleExplanation").GetComponent<Text>().text;
            Check(explanation.Split('\n').Length == 2 && !explanation.Contains("\\n"),
                "save conflict explanation has two lines");
            Check(Time.timeScale == 0 && G("StaleSavePanel").activeInHierarchy &&
                EventSystem.current.currentSelectedGameObject == G("KeepPlaying") &&
                G("KeepPlaying").GetComponent<Button>().IsInteractable() &&
                G("DiscardToMenu").GetComponent<Button>().IsInteractable() &&
                State.MarketProbeRevision == original && Unchanged(), "discard requires safe confirmation " + pass);
            if (pass == 2) break;
            if (pass == 0)
            {
                yield return Shot("discard");
                yield return Click("KeepPlaying");
            }
            else yield return Esc();
            Check(Time.timeScale == 0 && !GameObject.Find("StaleSavePanel") && G("PausePanel").activeInHierarchy &&
                G("MainMenu").GetComponent<Button>().IsInteractable() && State.MarketProbeRevision == original &&
                Unchanged(), pass == 0 ? "keep returns to pause" : "escape returns to pause");
        }
        yield return Click("DiscardToMenu");
        yield return Scene("MainMenu");
        Check(Unchanged() && G("BtnContinue").GetComponent<Button>().IsInteractable(),
            "discard exits without overwriting the writer");
        yield return Click("BtnContinue");
        yield return Scene("InitialHarbor");
        Check(State.MarketProbeRevision == latest && State.CurrentPlayer.Money == 361 &&
            State.CurrentShip.Cargo["sugar"] == 10 && State.Voyage.Mode == "shore" &&
            (double)State.Voyage.Boat.ToFields()["cargo"] == 180 && Unchanged(),
            "continue loads writer revision and original cargo");
        yield return Shot("reloaded");
    }

    private static IEnumerator MarketStage()
    {
        bool initial = mode == "market-buy";
        bool english = mode == "market-sell";
        if (english)
        {
            yield return Click("BtnSettings");
            var menu = G("SettingsPanel").GetComponentsInChildren<Dropdown>()[1];
            menu.name = "TradingLanguage";
            yield return Click("TradingLanguage");
            yield return new WaitForSecondsRealtime(.32f);
            var choices = menu.GetComponentsInChildren<Toggle>();
            choices[1].name = "TradingEnglish";
            yield return Click("TradingEnglish");
            yield return new WaitForSecondsRealtime(.32f);
            yield return Click("BtnClose");
            Check(Localization.IsEnglish, "set English");
        }
        if (initial)
        {
            yield return Click("BtnNewGame");
            G("CaptainInput").GetComponent<InputField>().text = "归帆";
            yield return Click("BtnConfirm");
        }
        else yield return Click("BtnContinue");
        yield return Scene("InitialHarbor");
        var walker = G("PlayerSpawn").transform;
        Check(State.CrewAgents.Count == 1 && G("ph_harbor_merchant"), "merchant is not extra crew");
        if (initial)
        {
            yield return Shot("spawn");
            yield return InspectStall();
            yield return Press(Key.F);
            Check(!GameObject.Find("MarketPanel"), "cannot trade remotely");
            yield return WalkToCounter();
            yield return Shot("counter");
        }
        else
        {
            Check(State.CurrentPlayer.Money == 361 && State.CurrentShip.Cargo["sugar"] == 10,
                "purse and hold after restart");
            Check((double)State.Voyage.Boat.ToFields()["cargo"] == 180, "180kg physics load restored");
        }
        if (mode == "market-nosave")
        {
            string file = Path.Combine(root, "save.db");
            byte[] original = File.ReadAllBytes(file);
            yield return Esc();
            yield return Click("MainMenu");
            Check(G("StaleTitle").GetComponent<Text>().text == Localization.Get("unsaved_title") &&
                EventSystem.current.currentSelectedGameObject.name == "KeepPlaying",
                "write error offers safe default");
            yield return Shot("retry");
            yield return Esc();
            Check(G("PausePanel").activeInHierarchy && Time.timeScale == 0, "retry keeps paused world");
            yield return Click("MainMenu");
            yield return Click("DiscardToMenu");
            yield return Scene("MainMenu");
            Check(original.SequenceEqual(File.ReadAllBytes(file)) && G("BtnContinue").GetComponent<Button>().interactable,
                "explicit discard leaves the last good world intact");
            yield break;
        }
        yield return MarketOpening();
        yield return Shot("prices");
        if (mode == "market-stale")
        {
            yield return StaleMarket();
            yield break;
        }
        if (initial)
        {
            var spot = walker.position;
            yield return Press(Key.W);
            yield return Press(Key.T);
            Check(!GameObject.Find("CrewPanel") && Vector3.Distance(walker.position, spot) < .001,
                "market blocks walking and conversation");
            yield return Click("MarketSell");
            Check(!G("MarketReview").GetComponent<Button>().interactable, "empty hold rejected");
            yield return Click("MarketRepair");
            Check(!G("MarketReview").GetComponent<Button>().interactable, "healthy hull rejected");
            yield return Click("MarketBuy");
            yield return Click("MarketRow_silk");
            yield return Click("MarketDelta10");
            Check(!G("MarketReview").GetComponent<Button>().interactable, "over budget rejected");
            yield return Shot("funds");
            yield return Click("MarketRow_sugar");
            yield return Click("MarketDelta10");
            yield return Click("MarketDelta-1");
            Check(G("MarketUnits").GetComponent<Text>().text == "10" &&
                G("MarketNet").GetComponent<Text>().text.Contains("139"), "sugar quote with duty");
            yield return Click("MarketReview");
            yield return Esc();
            Check(!GameObject.Find("MarketSlip") && State.CurrentPlayer.Money == 500 &&
                State.CurrentShip.Cargo.Count == 0 && Time.timeScale == 1, "cancel is free");
            yield return Click("MarketReview");
            yield return Shot("check");
            yield return Click("MarketConfirm");
            Check(State.CurrentPlayer.Money == 361 && State.CurrentShip.Cargo["sugar"] == 10 &&
                (double)State.Voyage.Boat.ToFields()["cargo"] == 180, "buy settled and boat loaded");
            Check(!GameObject.Find("MarketConfirm") && G("MarketAgain").activeInHierarchy,
                "confirm consumed once");
            yield return Shot("settled");
        }
        else
        {
            yield return Click("MarketSell");
            if (english)
            {
                yield return Click("MarketDelta10");
                yield return Click("MarketDelta-1");
            }
            yield return Click("MarketReview");
            if (mode == "market-expired")
            {
                Time.timeScale = 8;
                yield return new WaitForSecondsRealtime(2.6f);
                Time.timeScale = 1;
                yield return Wait(4);
                Check(!GameObject.Find("MarketConfirm") && G("SlipDetail").GetComponent<Text>().text.Contains("过期"),
                    "expired quote has no confirmation");
                yield return Shot("expired");
                yield return Click("MarketAgain");
                Check(G("MarketReview").activeInHierarchy, "new quote on request");
            }
            else
            {
                yield return Click("MarketConfirm");
                if (mode == "market-fault")
                {
                    Check(G("SlipDetail").GetComponent<Text>().text.Contains("未写入") &&
                        State.CurrentPlayer.Money == 361 && State.CurrentShip.Cargo["sugar"] == 10,
                        "commit failure preserves board and purse");
                    yield return Shot("failed");
                }
                else
                {
                    Check(State.CurrentShip.Cargo.Count == 0 && State.CurrentPlayer.Money > 361 &&
                        State.CurrentPlayer.Money < 500 && (double)State.Voyage.Boat.ToFields()["cargo"] == 0,
                        "resale includes spread, unloaded ship");
                    yield return Shot("sale");
                }
            }
        }
        yield return Esc();
        Check(!GameObject.Find("MarketPanel") && Time.timeScale == 1, "back to pier without pause");
        if (initial || english) yield return Press(Key.F5);
    }
}
