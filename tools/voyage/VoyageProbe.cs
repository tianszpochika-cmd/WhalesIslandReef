using System;
using System.IO;
using System.Collections;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using Whalebone.Core;
using Whalebone.Systems.Save;
using Whalebone.Gameplay.UI;
using State = Whalebone.Systems.Save.GameState;
/// <summary>只在隔离测试构建注入键鼠事件，按进程验证返港和重开。</summary>
public sealed class VoyageProbe : MonoBehaviour
{
    static Mouse pointer;
    static Keyboard keys;
    static int errors;
    static string root, mode;
    static bool done;
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void StartProbe()
    {
        Application.runInBackground = true;
        Application.targetFrameRate = 60;
        Application.logMessageReceived += (s, t, ty) => { if (ty == LogType.Error || ty == LogType.Exception || ty == LogType.Assert) errors++; };
        root = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "lab"));
        mode = Environment.GetEnvironmentVariable("WIR_STAGE") ?? "seed";
        Debug.Log("[Voyage] player path=" + Application.persistentDataPath + " isolated=" + root + " GPU=" + SystemInfo.graphicsDeviceName);
        if (Path.GetFullPath(Application.persistentDataPath) == root || !Directory.Exists(root) || !File.Exists(Path.Combine(root, "test.marker"))) { Application.Quit(40); return; }
        var go = new GameObject("Probe"); DontDestroyOnLoad(go); go.AddComponent<VoyageProbe>();
    }
    static void Check(bool value, string msg)
    {
        if (!value) { Debug.LogError("[Voyage] FAIL " + msg); Application.Quit(30); throw new Exception(msg); }
        Debug.Log("[Voyage] PASS " + msg);
    }
    void Update() { if (!done && Time.realtimeSinceStartup > 85) Application.Quit(41); }
    static GameObject G(string name) => GameObject.Find(name) ?? throw new Exception("missing " + name);
    static IEnumerator Wait(int frames = 5) { for (int i = 0; i < frames; i++) yield return null; }
    static IEnumerator Click(string name)
    {
        var obj = G(name);
        var canvas = obj.GetComponentInParent<Canvas>()?.rootCanvas;
        var camera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
        var pos = RectTransformUtility.WorldToScreenPoint(camera, obj.transform.position);
        Debug.Log("[Voyage] click " + name + " " + pos);
        InputSystem.QueueStateEvent(pointer, new MouseState { position = pos });
        yield return Wait(2);
        InputSystem.QueueStateEvent(pointer, new MouseState { position = pos }.WithButton(MouseButton.Left));
        yield return Wait(2);
        InputSystem.QueueStateEvent(pointer, new MouseState { position = pos });
        yield return Wait(6);
    }
    static IEnumerator Esc()
    {
        InputSystem.QueueStateEvent(keys, new KeyboardState(Key.Escape)); yield return Wait(2);
        InputSystem.QueueStateEvent(keys, new KeyboardState()); yield return Wait(4);
    }
    static IEnumerator Shot(string name)
    {
        yield return Wait(4);
        if (mode.StartsWith("skiff-",StringComparison.Ordinal)) yield return new WaitForEndOfFrame();

        var cam = Camera.main;
        var canvases = FindObjectsByType<Canvas>(FindObjectsSortMode.None).Where(c => c.isRootCanvas && c.renderMode == RenderMode.ScreenSpaceOverlay).ToArray();
        var oldMask = cam.cullingMask;
        cam.cullingMask = -1;
        foreach (var c in canvases) { c.renderMode = RenderMode.ScreenSpaceCamera; c.worldCamera = cam; c.planeDistance = cam.nearClipPlane + .15f; }
        Canvas.ForceUpdateCanvases();
        var rt = RenderTexture.GetTemporary(Screen.width, Screen.height, 24);
        var last = RenderTexture.active;
        cam.targetTexture = rt; cam.Render(); RenderTexture.active = rt;
        var texture = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
        texture.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0); texture.Apply();
        File.WriteAllBytes(Path.Combine(root, mode + "-" + name + ".png"), texture.EncodeToPNG());
        Destroy(texture); RenderTexture.active = last; cam.targetTexture = null; RenderTexture.ReleaseTemporary(rt);
        cam.cullingMask = oldMask;
        foreach (var c in canvases) { c.renderMode = RenderMode.ScreenSpaceOverlay; c.worldCamera = null; }
        Canvas.ForceUpdateCanvases();
        yield return Wait(6);
    }
    static IEnumerator Scene(string name)
    {
        float deadline = Time.realtimeSinceStartup + 20; while (Time.realtimeSinceStartup < deadline && SceneManager.GetActiveScene().name != name) yield return null;
        yield return Wait(4);
        Check(SceneManager.GetActiveScene().name == name && !GameManager.Instance.IsLoading && Time.timeScale == 1f &&
            GameManager.Instance.State.ToString() == (name == "MainMenu" ? "MainMenu" : "InGame") &&
            FindObjectsByType<EventSystem>(FindObjectsSortMode.None).Length == 1 &&
            FindObjectsByType<UnityEngine.InputSystem.UI.InputSystemUIInputModule>(FindObjectsSortMode.None).Length == 1 &&
            FindObjectsByType<GameManager>(FindObjectsSortMode.None).Length == 1 &&
            FindObjectsByType<MainMenuController>(FindObjectsSortMode.None).Length == (name == "MainMenu" ? 1 : 0) &&
            FindObjectsByType<HarborPauseController>(FindObjectsSortMode.None).Length == (name == "MainMenu" ? 0 : 1), name + " state + single controller/input");
    }
    static IEnumerator Press(Key k, float seconds = .07f)
    {
        InputSystem.QueueStateEvent(keys, new KeyboardState(k));
        yield return new WaitForSecondsRealtime(seconds);
        InputSystem.QueueStateEvent(keys, new KeyboardState());
        yield return Wait(4);
    }
    // 主动输入合成发言，所有承诺、交舵与指令均经玩家可点击的操作进入系统。
    static IEnumerator SendChat(string statement, bool wait = true)
    {
        yield return Click("CrewInput");
        var field = G("CrewInput").GetComponent<InputField>();
        field.text = statement;
        yield return Wait(4);
        yield return Click("CrewSend");
        if (!wait) yield break;
        float until = Time.realtimeSinceStartup + 30;
        while (!field.interactable && Time.realtimeSinceStartup < until) yield return null;
        Check(field.interactable, "chat settled");
        yield return Wait(4);
    }

    static IEnumerator CheckVeteran()
    {
        var sailor = G("ph_crew_male").transform;
        var skin = sailor.Find("Human_Mesh/VeteranDisplay").GetComponent<SkinnedMeshRenderer>();
        Check(skin.enabled && !sailor.Find("Human_Mesh").GetComponent<SkinnedMeshRenderer>().enabled, "one active body");
        var avatar = G("ph_captain").transform.Find("Human_Mesh/CaptainDisplay").GetComponent<SkinnedMeshRenderer>();
        var shopkeeper = G("ph_harbor_merchant").transform.Find("Human_Mesh/TraderDisplay").GetComponent<SkinnedMeshRenderer>();
        Check(skin.sharedMesh.name == "crew_old_sailor_v1" && skin.bones.Length == 41 &&
            skin.sharedMaterials.Length == 2 && skin.sharedMaterials[0].name.EndsWith("_linen") &&
            skin.sharedMaterials[1].name.EndsWith("_detail"), "veteran binding");
        Check(avatar.enabled && shopkeeper.enabled && avatar.sharedMesh.name=="crew_captain_v1" &&
            shopkeeper.sharedMesh.name=="crew_trader_v1", "captain and merchant have their own models");
        Check(avatar.bones.Any(t => t.name == "RightHand"), "torch hand unchanged");
        var camera = Camera.main;
        var follow = camera.GetComponent<Whalebone.Gameplay.CameraFollow>();
        var p = camera.transform.position;
        var q = camera.transform.rotation;
        var fov = camera.fieldOfView;
        follow.enabled = false;
        var head = skin.bones.First(t => t.name == "Head");
        Vector3 focus = head.position - Vector3.up * .16f;
        camera.fieldOfView = 41;
        camera.transform.position = focus + sailor.forward*2.0f + sailor.right*.48f + Vector3.up*.105f;
        camera.transform.LookAt(focus);
        yield return Shot("veteran");
        camera.transform.SetPositionAndRotation(p, q);
        camera.fieldOfView = fov;
        follow.enabled = true;
    }

    static IEnumerator CrewStage()
    {
        const string fact = "回港后我会送你一枚刻着海豚的黄铜罗盘。";
        const string recall = "我答应回到港口后送你哪件东西？请只说这件东西的名字。";
        if (mode == "crew-start")
        {
            yield return Click("BtnNewGame");
            G("CaptainInput").GetComponent<InputField>().text = "白帆";
            yield return Click("BtnConfirm");
            yield return Scene("InitialHarbor");
            yield return Press(Key.T);
            Check(!GameObject.Find("CrewPanel"), "out of range");
            var walker = G("PlayerSpawn").transform;
            InputSystem.QueueStateEvent(keys, new KeyboardState(Key.W));
            var limit = Time.realtimeSinceStartup + 9;
            while (walker.position.z < 3.25f && Time.realtimeSinceStartup < limit) yield return null;
            InputSystem.QueueStateEvent(keys, new KeyboardState());
            yield return Wait(6);
            yield return Press(Key.E);
            Check(walker.GetComponent<Whalebone.Gameplay.HarborWalker>().Steering, "ready at helm");
            yield return CheckVeteran();
            yield return Press(Key.T);
            Check(G("CrewPanel").activeInHierarchy, "crew open");
            var portrait = G("CrewPortrait").GetComponent<Image>();
            Check(portrait.enabled && portrait.sprite && portrait.sprite.name.Contains("crew_old_sailor"),
                "veteran portrait assigned");
            Check(G("CrewPosting").GetComponent<Text>().text != "", "actual posting");
            Check(!G("CrewSend").GetComponent<Button>().interactable, "blank send disabled");
            var inputSpot = G("PlayerSpawn").transform.localPosition;
            yield return Press(Key.W);
            Check(Vector3.Distance(G("PlayerSpawn").transform.localPosition, inputSpot) < .001f, "focus blocks controls");
            yield return Click("CrewInput");
            G("CrewInput").GetComponent<InputField>().text = fact;
            yield return Click("CrewPromise");
            Check(G("CrewPledges").GetComponent<Text>().text.Contains(fact), "pledge visible");
            G("CrewInput").GetComponent<InputField>().text = fact;
            yield return Click("CrewPromise");
            Check(State.CrewAgents[0].Memory.ExportSnapshot().Events.Count == 1, "duplicate pledge ignored");
            yield return Click("crew_right");
            Check(G("CrewResult").GetComponent<Text>().text.Contains(Localization.Get("order_NoHelmsman")), "unauthorized steer");
            yield return Click("CrewHelm");
            Check(State.CrewAgents[0].Role == "helmsman", "explicit handover");
            yield return Click("crew_left");
            Check(G("CrewResult").GetComponent<Text>().text.Contains(Localization.Get("order_Anchored")), "anchored steer rejected");
            yield return Click("crew_action_drop_anchor");
            Check(G("CrewResult").GetComponent<Text>().text.Contains(Localization.Get("order_AlreadySet")), "already at anchor");
            yield return Click("crew_weather");
            yield return Click("crew_ship");
            yield return Shot("orders");
            yield return Click("CrewClose");
            yield return Press(Key.F5);
            Check(State.Voyage != null && (double)State.Voyage.Boat.ToFields()["sail"] == 0, "typing did not raise sail");
            Check(State.Voyage != null && (long)State.Voyage.Boat.ToFields()["helm"] == 2L, "crew took helm and saved");
            yield break;
        }

        if (mode == "crew-pair")
        {
            var prior = SaveSystem.Preview();
            Check(SaveSystem.LoadCurrent(prior) && State.CrewAgents.Count == 1 &&
                State.CrewAgents[0].Role == "helmsman", "load verified single crew");
            var existing = State.CrewAgents[0].Memory.ExportSnapshot();
            Check(existing.TurnCount == 0 && existing.Events.Count == 1 &&
                existing.Events[0].Kind == "captain_pledge" && existing.Events[0].Text == fact,
                "clean single-crew pledge before enrolment");
            var actor2 = Whalebone.Systems.Crew.CrewMember.Create("crew_" + Guid.NewGuid().ToString("N"),
                "玛丽", "deckhand", "fra");
            actor2.Memory.RecordEvent("captain_pledge", "回港送我一篮橘子。", .95f);
            State.AddPairProbeMember(actor2);
            SaveSystem.Save();
            State.Reset();
            var joined = SaveSystem.Preview();
            Check(joined.Status == SaveStatus.Ready && joined.Revision != prior.Revision,
                "saved roster and provisions before continue");
        }

        yield return Click("BtnContinue");
        yield return Scene("InitialHarbor");
        if (mode == "crew-pair")
        {
            Check(State.CrewAgents.Count == 2, "two crew in the active ship");
            var first = State.CrewAgents.First(c => c.Role == "helmsman");
            var second = State.CrewAgents.First(c => c.Role == "deckhand");
            yield return Press(Key.T);
            Check(G("CrewPledges").GetComponent<Text>().text.Contains("黄铜罗盘"), "first pledge");
            yield return SendChat("first", false);
            yield return Click("CrewNext");
            Check(G("CrewSpeaker").GetComponent<Text>().text.Contains("玛丽"), "second actor");
            Check(!G("CrewPortrait").GetComponent<Image>().enabled &&
                G("CrewMonogram").GetComponent<Graphic>().enabled, "other actor has no veteran portrait");
            yield return new WaitForSecondsRealtime(1.3f);
            Check(!G("CrewPledges").GetComponent<Text>().text.Contains("黄铜罗盘") &&
                !G("CrewJournal").GetComponent<Text>().text.Contains("罗盘"), "previous actor hidden");
            Check(first.Memory.ExportSnapshot().TurnCount == 0 && second.Memory.ExportSnapshot().TurnCount == 0,
                "pending actor replaced without credit");
            yield return SendChat("second");
            Check(first.Stats.Affinity == 0 && second.Stats.Affinity == 2, "second affinity only");
            Check(G("CrewPledges").GetComponent<Text>().text.Contains("橘子"), "second pledge");
            yield return Shot("second");
            yield return Click("crew_right");
            Check(G("CrewResult").GetComponent<Text>().text.Contains(Localization.Get("order_WrongRole")),
                "off-duty member cannot steer");
            yield return Click("CrewNext");
            Check(G("CrewPledges").GetComponent<Text>().text.Contains("黄铜罗盘") &&
                !G("CrewJournal").GetComponent<Text>().text.Contains("橘子"), "return isolated");
            yield return Click("CrewClose");
            yield return Press(Key.F5);
            Check((long)State.Voyage.Boat.ToFields()["helm"] == 2 && (double)State.Voyage.Boat.ToFields()["rudder"] == 0,
                "late and rejected orders left helm unchanged");
            yield break;
        }
        var actor = State.CrewAgents.Single();
        var start = actor.Memory.ExportSnapshot();
        Check(start.Events.Count == 1 && start.Events[0].Text == fact && actor.Role == "helmsman", "crew/pledge restored");
        yield return Press(Key.T);
        Check(G("CrewPledges").GetComponent<Text>().text.Contains(fact), "pledge reappeared");
        if (mode == "crew-faults")
        {
            float affinity = actor.Stats.Affinity;
            foreach (var error in new[] { "Unauthorized", "Quota", "Throttled", "Unreachable", "InvalidReply", "Template" })
            {
                yield return SendChat(error);
                Check(G("CrewResult").GetComponent<Text>().text == Localization.Get("transport_" + error),
                    "rejected " + error);
                Check(!GameObject.Find("CrewConfirm") && actor.Stats.Affinity == affinity &&
                    actor.Memory.ExportSnapshot().TurnCount == start.TurnCount, "no state mutation " + error);
            }
            yield return Shot("rejected");
            yield return SendChat("delay", false);
            Check(!G("CrewInput").GetComponent<InputField>().interactable, "waiting lock");
            yield return Esc();
            Check(Time.timeScale == 0, "pause during wait");
            yield return new WaitForSecondsRealtime(1.4f);
            yield return Click("Resume");
            Check(actor.Memory.ExportSnapshot().TurnCount == start.TurnCount && actor.Stats.Affinity == affinity,
                "late reply discarded");
            yield return SendChat("delay", false);
            yield return Esc();
            yield return Click("MainMenu");
            yield return Scene("MainMenu");
            yield return new WaitForSecondsRealtime(1.5f);
            yield return Click("BtnContinue");
            yield return Scene("InitialHarbor");
            Check(State.CrewAgents[0].Memory.ExportSnapshot().TurnCount == start.TurnCount &&
                State.CrewAgents[0].Stats.Affinity == affinity, "no cross-scene mutation");
            yield break;
        }
        if (mode == "crew-expired")
        {
            yield return SendChat(recall);
            Check(G("CrewResult").GetComponent<Text>().text == Localization.Get("transport_Expired"),
                "expired credential rejected before transport");
            Check(actor.Memory.ExportSnapshot().TurnCount == start.TurnCount, "expired session leaves memory unchanged");
            yield break;
        }
        if (mode == "crew-offline")
        {
            yield return SendChat(recall);
            Check(G("CrewResult").GetComponent<Text>().text == Localization.Get("transport_Offline"), "offline fallback");
            Check(actor.Memory.ExportSnapshot().TurnCount == start.TurnCount, "template is not a completed turn");
            yield return Click("crew_lower");
            yield return Click("crew_action_weigh_anchor");
            yield return Click("crew_left");
            yield return Shot("offline");
            yield return Click("CrewClose");
            yield return Press(Key.F5);
            var fields = State.Voyage.Boat.ToFields();
            Check(!(bool)fields["anchored"] && (double)fields["rudder"] == -1, "offline delegated rudder");
            yield return Press(Key.G);
            yield return Press(Key.F5);
            fields = State.Voyage.Boat.ToFields();
            Check((long)fields["helm"] == 1 && (double)fields["rudder"] == 0 &&
                actor.Role == "deckhand", "captain regained control");
            yield break;
        }

        yield return SendChat(recall);
        yield return Shot("recall");
        string journal = G("CrewJournal").GetComponent<Text>().text;
        Check(journal.Contains("罗盘") || journal.Contains("指南针") || journal.Contains("指南羅盤"), "recall from dialogue");
        Check(actor.Memory.ExportSnapshot().TurnCount == start.TurnCount + 1, "one reply added");
        yield return SendChat("请把主帆调整到一半，保留百分之五十帆面。");
        yield return Shot("proposed");
        Check(GameObject.Find("CrewConfirm") && G("CrewProposed").GetComponent<Text>().text.Contains("50"),
            "proposal awaits confirmation");
        string readout = G("HarborSubtitle").GetComponent<Text>().text;
        Check(readout.Contains("0%") && !readout.Contains("50%"), "proposal alone did not change sail");
        yield return Click("CrewConfirm");
        Check(!GameObject.Find("CrewConfirm"), "confirm consumed once");
        yield return new WaitForSecondsRealtime(.25f);
        Check(G("HarborSubtitle").GetComponent<Text>().text.Contains("50%"), "confirmed half sail");
        yield return Shot("accepted");
        yield return Click("CrewClose");
        yield return Press(Key.F5);
        Check((double)State.Voyage.Boat.ToFields()["sail"] == .5 && actor.Memory.ExportSnapshot().TurnCount == start.TurnCount + 2,
            "dialogue and validated order persisted");
    }

    IEnumerator Start()
    {
        InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
        pointer = InputSystem.AddDevice<Mouse>(); keys = InputSystem.AddDevice<Keyboard>();
        QualitySettings.vSyncCount = 0;
        Debug.Log("[Voyage] focus initial " + Application.isFocused);
        yield return new WaitForSecondsRealtime(1.2f);
        yield return Scene("MainMenu");
        yield return Shot("menu");
        var db = Path.Combine(root, "save.db");
        if (mode.StartsWith("crew-", StringComparison.Ordinal)) yield return CrewStage();
        else if (mode == "return")
        {
            yield return Click("BtnContinue"); yield return Scene("InitialHarbor");
            var hull = G("FishingBoat").transform;
            Check(G("PlayerSpawn").GetComponent<Whalebone.Gameplay.HarborWalker>().Steering, "resume sailing");
            float timeout = Time.realtimeSinceStartup + 6;
            while (!Application.isFocused && Time.realtimeSinceStartup < timeout) yield return null;
            Debug.Log("[Voyage] focused=" + Application.isFocused + " blocked=" + Whalebone.Gameplay.HarborVoyage.InputBlocked + " keyboard=" + Keyboard.current);
            yield return new WaitForSecondsRealtime(.25f);
            yield return Press(Key.S, 1.95f);
            yield return Shot("struck");
            InputSystem.QueueStateEvent(keys, new KeyboardState(Key.LeftShift, Key.S));
            float end = Time.realtimeSinceStartup + 21;
            while (hull.position.x > .05f && Time.realtimeSinceStartup < end) yield return null;
            InputSystem.QueueStateEvent(keys, new KeyboardState());
            yield return Wait(2);
            Debug.Log("[Voyage] back at " + hull.position);
            yield return Press(Key.Space);
            yield return Shot("back");
            Check(GameObject.Find("Gangplank") != null, "gangplank lowers on return");
            yield return Press(Key.E);
            var walker = G("PlayerSpawn").transform;
            Check(!walker.GetComponent<Whalebone.Gameplay.HarborWalker>().Steering, "release helm");
            yield return Press(Key.D, 4.8f);
            Debug.Log("[Voyage] landed at " + walker.position);
            yield return Shot("landed");
            Check(walker.position.z < -3 && walker.parent == null, "disembark");
            yield return Press(Key.F5);
            Check(State.Voyage.Mode == "shore", "on shore save");
        }
        else if (mode == "conflict")
        {
            Check(!G("BtnContinue").GetComponent<Button>().interactable && !G("BtnNewGame").GetComponent<Button>().interactable && SaveSystem.Preview().Status == SaveStatus.Conflict, "dual blocked");
        }
        else if (mode == "seed")
        {
            Check(!File.Exists(db) && !G("BtnContinue").GetComponent<Button>().interactable, "empty");
            yield return Click("BtnSettings"); yield return Shot("settings");
            var menus = G("SettingsPanel").GetComponentsInChildren<Dropdown>();
            menus[1].gameObject.name = "Lang";
            yield return Click("Lang"); yield return new WaitForSecondsRealtime(.35f); yield return Shot("drop");
            var options = menus[1].GetComponentsInChildren<Toggle>();
            Check(options.Length == 2, "dropdown");
            options[1].gameObject.name = "English"; yield return Click("English"); yield return new WaitForSecondsRealtime(.32f);
            Check(Localization.IsEnglish, "English");
            yield return Shot("settings-en"); yield return Click("BtnClose");
            yield return Click("BtnAbout"); yield return Shot("about"); yield return Click("BtnClose");
            yield return Click("BtnNewGame"); yield return Click("CaptainInput");
            G("CaptainInput").GetComponent<InputField>().text = "归帆";
            yield return Shot("new"); yield return Click("BtnConfirm"); yield return Scene("InitialHarbor");
            Check(File.Exists(db) && State.CurrentPlayer.Name == "归帆" && State.CurrentPlayer.Money == 500 && State.CrewAgents.Count == 1, "seeded");
            State.CrewAgents[0].Memory.RecordEvent("promise", "回港分红-1675", .99f);
            SaveSystem.Save();
            yield return new WaitForSecondsRealtime(.36f);
            yield return Shot("harbor");
            var walker = G("PlayerSpawn").GetComponent<Whalebone.Gameplay.HarborWalker>();
            Debug.Log("[Voyage] start " + walker.transform.position + " focused=" + Application.isFocused);
            var bone = walker.GetComponentsInChildren<Transform>().First(t => t.name == "LeftUpLeg");
            var startAngle = bone.localRotation;
            var end = Time.realtimeSinceStartup + 7.5f;
            InputSystem.QueueStateEvent(keys, new KeyboardState(Key.W));
            yield return new WaitForSecondsRealtime(.73f);
            Debug.Log("[Voyage] bone delta " + Quaternion.Angle(bone.localRotation, startAngle));
            yield return Shot("walk");
            while (walker.transform.position.z < 3.28f && Time.realtimeSinceStartup < end) yield return null;
            InputSystem.QueueStateEvent(keys, new KeyboardState());
            yield return Wait(6);
            Debug.Log("[Voyage] deck " + walker.transform.position);
            yield return Shot("deck");
            Check(Quaternion.Angle(bone.localRotation, startAngle) > .01f, "animation");
            Check(walker.transform.parent == G("FishingBoat").transform, "board via W");
            yield return Press(Key.E);
            Check(walker.Steering, "helm E");
            yield return Press(Key.Space);
            yield return Press(Key.W, 1.7f);
            yield return new WaitForSecondsRealtime(3.2f);
            yield return Shot("moving");
            var view = Camera.main.transform; var facing = view.rotation; var stand = view.position;
            var boat = G("FishingBoat").transform;
            var cam = view.GetComponent<Whalebone.Gameplay.CameraFollow>();
            cam.enabled = false;
            view.position = boat.position + new Vector3(-6.9f, 3.35f, 8.32f);
            view.LookAt(boat.position + Vector3.up * 2.72f);
            yield return Shot("portside");
            view.SetPositionAndRotation(stand, facing);
            cam.enabled = true;
            yield return Press(Key.F5);
            Debug.Log("[Voyage] pos " + walker.transform.position);
            Check(State.Voyage != null && State.Voyage.Mode == "helm" && State.Voyage.Boat.X > .25, "sailing saved " + State.Voyage?.Boat.X);
            yield return Shot("saved");
            yield return Esc(); Check(Time.timeScale == 0, "pause"); var tick = G("FishingBoat").GetComponent<Whalebone.Gameplay.HarborVoyage>().Tick; yield return Shot("pause"); Check(G("FishingBoat").GetComponent<Whalebone.Gameplay.HarborVoyage>().Tick == tick, "frozen"); yield return Click("Resume");
            Check(Time.timeScale == 1, "resume");
        }
        else
        {
            Check(Localization.IsEnglish, "cold language");
            var original = File.ReadAllBytes(db);
            yield return Click("BtnNewGame"); yield return Click("BtnConfirm");
            Check(EventSystem.current.currentSelectedGameObject.name == "Keep", "safe selection"); yield return Shot("overwrite");
            yield return Click("Keep"); yield return Click("BtnCancel");
            Check(original.SequenceEqual(File.ReadAllBytes(db)), "cancel unchanged");
            for (int i = 0; i < 10; i++)
            {
                yield return Click("BtnContinue"); yield return Scene("InitialHarbor");
                if (i == 0) { Check(State.Voyage?.Mode == "helm" && State.Voyage.Boat.X > .25 && G("PlayerSpawn").GetComponent<Whalebone.Gameplay.HarborWalker>().Steering, "cold sailing " + State.Voyage?.Boat.X); yield return Shot("continued"); }
                Check(State.CurrentPlayer.Name == "归帆" && State.CrewAgents[0].Memory.ExportSnapshot().Events.Single().Text == "回港分红-1675", "crew memory " + i);
                yield return Esc(); yield return Click("MainMenu"); yield return Scene("MainMenu");
            }
        }
        yield return Wait(12);
        Check(errors == 0, "no Unity error");
        done = true;
        Debug.Log("[Voyage] DONE " + mode); Application.Quit(0);
    }
}
