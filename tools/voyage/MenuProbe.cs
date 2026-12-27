using System;
using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Whalebone.Core;
using Whalebone.Gameplay.UI;
using Whalebone.Systems.Save;
using State = Whalebone.Systems.Save.GameState;

/// <summary>仅注入独立 Player 的输入探针，绝不包含于正式工程。</summary>
public sealed class MenuProbe : MonoBehaviour
{
    private static string stage, lab;
    private static int errors, presses, transitions;
    private static Mouse mouse;
    private static Keyboard keys;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Install()
    {
        stage = Environment.GetEnvironmentVariable("WIR_MENU_STAGE");
        lab = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "lab"));
        if (!File.Exists(Path.Combine(lab, "test.marker")) ||
            SaveSystem.MenuDatabase != Path.Combine(lab, "save.db") ||
            SaveSystem.MenuLegacy != Path.Combine(lab, "legacy.db") ||
            Application.companyName != "Whalebone Studio Menu Tests")
        {
            Application.Quit(40);
            return;
        }
        Application.runInBackground = true;
        Application.targetFrameRate = 60;
        Application.logMessageReceived += (message, stack, type) =>
        {
            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert) errors++;
        };
        var probe = new GameObject("MenuProbe");
        DontDestroyOnLoad(probe);
        probe.AddComponent<MenuProbe>();
    }

    // 下面两个接缝只由回放脚本注入副本。检查失败后的真实 UI，不在正式代码中增加放行开关。
    internal static string ScenePath(string name) => stage == "missing" && name == "InitialHarbor"
        ? "Assets/Scenes/NotInBuild.unity" : "Assets/Scenes/" + name + ".unity";

    internal static AsyncOperation Load(string name)
    {
        transitions++;
        if (stage == "throw" || (stage == "return_fault" && name == "MainMenu")) throw new InvalidOperationException("injected exception");
        if (stage == "null") return null;
        return SceneManager.LoadSceneAsync(name, LoadSceneMode.Single);
    }

    private static GameObject G(string name) => GameObject.Find(name) ?? throw new Exception("missing " + name);
    private static Button B(string name) => G(name).GetComponent<Button>();
    private static string TextOf(string name) => G(name).GetComponent<Text>().text;
    private static string Focus => EventSystem.current.currentSelectedGameObject?.name;
    private static string Database => Path.Combine(lab, "save.db");

    private static void Check(bool ok, string label)
    {
        if (!ok)
        {
            Debug.LogError("[Menu] FAIL " + label + " focus=" + Focus);
            Application.Quit(35);
            throw new Exception(label);
        }
        Debug.Log("[Menu] PASS " + label);
    }

    private void Update()
    {
        if (errors > 0 || Time.realtimeSinceStartup > 45) Application.Quit(36);
    }

    private static IEnumerator Wait(int frames = 4)
    {
        for (int i = 0; i < frames; ++i) yield return null;
    }

    private static IEnumerator Click(string name, bool duplicate = false)
    {
        var target = B(name);
        if (duplicate)
        {
            // 首次由 Input System 触发，在同一帧重放第二次提交，覆盖普通鼠标双击难以稳定命中的窗口。
            target.onClick.AddListener(() =>
            {
                if (++presses == 1) target.onClick.Invoke();
            });
        }
        var point = RectTransformUtility.WorldToScreenPoint(null, target.transform.position);
        InputSystem.QueueStateEvent(mouse, new MouseState { position = point });
        yield return Wait(2);
        InputSystem.QueueStateEvent(mouse, new MouseState { position = point }.WithButton(MouseButton.Left));
        yield return Wait(2);
        InputSystem.QueueStateEvent(mouse, new MouseState { position = point });
        yield return Wait();
    }

    // 后台 Player 不保证调用 WaitForEndOfFrame。仅抓帧期间把现有 Canvas 交给同一相机。
    private static void Capture(string label)
    {
        var canvas = G("MainMenuCanvas").GetComponent<Canvas>();
        var cam = Camera.main;
        var oldMask = cam.cullingMask;
        var active = RenderTexture.active;
        var rt = RenderTexture.GetTemporary(Screen.width, Screen.height, 24);
        var texture = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
        try
        {
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = cam;
            canvas.planeDistance = cam.nearClipPlane + .15f;
            cam.cullingMask = -1;
            cam.targetTexture = rt;
            Canvas.ForceUpdateCanvases();
            cam.Render();
            RenderTexture.active = rt;
            texture.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            texture.Apply();
            File.WriteAllBytes(Path.Combine(lab, stage + "-" + label + ".png"), texture.EncodeToPNG());
        }
        finally
        {
            RenderTexture.active = active;
            cam.targetTexture = null;
            cam.cullingMask = oldMask;
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            RenderTexture.ReleaseTemporary(rt);
            Destroy(texture);
        }
    }

    private static IEnumerator NewPanel(string name)
    {
        yield return Click("BtnNewGame");
        Check(Focus == "CaptainInput", "name focus");
        G("CaptainInput").GetComponent<InputField>().text = name;
        yield return Wait(2);
    }

    private static IEnumerator ConfirmPanel()
    {
        yield return NewPanel("新船长");
        yield return Click("BtnConfirm");
        var text = TextOf("Summary");
        Check(Focus == "Keep" && text.Contains("归帆") && text.Contains(Localization.Get("harbor"))
              && G("OverwritePanel") && !GameObject.Find("NewGamePanel"), "target summary + Keep default");
    }

    private static void CheckMenu()
    {
        Check(SceneManager.GetActiveScene().name == "MainMenu" &&
              GameManager.Instance.State == Whalebone.Core.GameState.MainMenu &&
              !GameManager.Instance.IsLoading && Time.timeScale == 1 &&
              FindObjectsByType<EventSystem>(FindObjectsSortMode.None).Length == 1 &&
              FindObjectsByType<InputSystemUIInputModule>(FindObjectsSortMode.None).Length == 1 &&
              FindObjectsByType<MainMenuController>(FindObjectsSortMode.None).Length == 1,
              "menu interactive + single input");
    }

    private static IEnumerator TestFocus()
    {
        var before = File.ReadAllBytes(Database);
        yield return ConfirmPanel();
        var menu = FindFirstObjectByType<MainMenuController>();
        EventSystem.current.SetSelectedGameObject(B("Replace").gameObject);
        menu.SendMessage("OnApplicationFocus", false, SendMessageOptions.DontRequireReceiver);
        Check(!B("Replace").IsInteractable() && Focus == null, "suspended modal");
        InputSystem.QueueStateEvent(keys, new KeyboardState(Key.Enter));
        yield return Wait(2);
        menu.SendMessage("OnApplicationFocus", true, SendMessageOptions.DontRequireReceiver);
        yield return Wait(3);
        Check(!B("Replace").IsInteractable() && SaveSystem.MenuWrites == 0, "held submit suppressed");
        InputSystem.QueueStateEvent(keys, new KeyboardState());
        yield return Wait(6);
        Check(Focus == "Keep" && B("Keep").IsInteractable(), "restore safe focus");
        Capture("safe");
        yield return Click("Keep");
        Check(Focus == "CaptainInput" && G("CaptainInput").GetComponent<InputField>().text == "新船长",
            "cancel preserves draft");
        yield return Click("BtnCancel");
        Check(Focus == "BtnNewGame" && before.SequenceEqual(File.ReadAllBytes(Database)) &&
              SaveSystem.MenuWrites == 0, "cancel leaves original intact");
    }

    private static IEnumerator TestMigration()
    {
        var before = File.ReadAllBytes(Database);
        bool v1 = stage.StartsWith("v1_") || stage == "migration";
        Check(Focus == "BtnContinue" && B("BtnContinue").IsInteractable(), "older save available for review");
        yield return Click("BtnContinue");
        var summary = TextOf("MigrationSummary");
        Check(G("MigrationPanel") && Focus == "MigrationCancel" && B("MigrationCancel").IsInteractable() &&
            summary.Contains("归帆") && summary.Contains(v1 ? "v1" : "v2") && summary.Contains("v3") && summary.Contains("Backups") &&
            before.SequenceEqual(File.ReadAllBytes(Database)) && transitions == 0 && SaveSystem.MenuWrites == 0,
            "upgrade summary, safe default and original unchanged");
        Capture("approval");

        if (stage == "v1_cancel" || stage == "v2_cancel")
        {
            if (v1) yield return Click("MigrationCancel");
            else
            {
                InputSystem.QueueStateEvent(keys, new KeyboardState(Key.Escape));
                yield return Wait(2);
                InputSystem.QueueStateEvent(keys, new KeyboardState());
                yield return Wait();
            }
        }
        else if (stage == "v1_stale")
        {
            File.Copy(Path.Combine(lab, "outside-v1.db"), Database, true);
            before = File.ReadAllBytes(Database);
            yield return Click("MigrationConfirm");
            Check(G("MigrationPanel") && Focus == "MigrationCancel" && !B("MigrationConfirm").IsInteractable() &&
                TextOf("MigrationError").Contains(Localization.Get("save_changed")), "same id, changed facts rejected");
            yield return Click("MigrationCancel");
        }
        else if (stage == "migration" || stage == "backup_fault")
        {
            yield return Click("MigrationConfirm");
            string key = stage == "migration" ? "migration_failed" : "migration_backup_failed";
            Check(G("MigrationPanel") && Focus == "MigrationCancel" && TextOf("MigrationError").Contains(Localization.Get(key))
                && before.SequenceEqual(File.ReadAllBytes(Database)), "upgrade failure retains original");
            Capture("rollback");
            yield return Click("MigrationCancel");
        }
        else
        {
            yield return Click("MigrationConfirm", true);
            float deadline = Time.realtimeSinceStartup + 20;
            while (Time.realtimeSinceStartup < deadline && SceneManager.GetActiveScene().name != "InitialHarbor")
                yield return null;
            yield return Wait();
            Check(presses == 2 && SaveSystem.MenuWrites == 0 && transitions == 1 &&
                SceneManager.GetActiveScene().name == "InitialHarbor" &&
                GameManager.Instance.State == Whalebone.Core.GameState.InGame && !GameManager.Instance.IsLoading,
                "two approvals, no new game, one entry");
            Check(State.CurrentPlayer?.Name == "归帆" && State.CurrentPlayer.Money == 777 &&
                State.CurrentShip.Hull == 42 && State.CurrentShip.Cargo["sugar"] == 15 && State.CrewAgents.Count == 1 &&
                State.CrewAgents[0].Memory.ExportSnapshot().TurnCount == (v1 ? 0 : 1), "old assets and memory restored");
            yield break;
        }
        Check(!GameObject.Find("MigrationPanel") && Focus == "BtnContinue" &&
            before.SequenceEqual(File.ReadAllBytes(Database)) && transitions == 0 && SaveSystem.MenuWrites == 0,
            "cancel returns to menu without modifying the old file");
        CheckMenu();
        yield return Click("BtnSettings");
        Check(G("SettingsPanel").activeInHierarchy, "controls respond after migration cancellation");
    }

    private static IEnumerator TestReadOnly()
    {
        var before = File.ReadAllBytes(Database);
        Check(!B("BtnContinue").IsInteractable() && !B("BtnNewGame").IsInteractable() && Focus == "BtnSettings" &&
            TextOf("ContinueHint").Contains(Localization.Get("save_LegacyReadOnly")) &&
            TextOf("ContinueHint").Contains(Localization.Get("migration_UnknownCargo")) &&
            TextOf("ContinueHint").Contains(Localization.Get("save_folder")), "unrecognized cargo blocks overwrite");
        Capture("protected");
        yield return Click("BtnNewGame");
        yield return Click("BtnContinue");
        Check(!GameObject.Find("MigrationPanel") && !GameObject.Find("NewGamePanel") &&
            !GameObject.Find("OverwritePanel") && SaveSystem.MenuWrites == 0 && transitions == 0 &&
            before.SequenceEqual(File.ReadAllBytes(Database)), "disabled controls leave incompatible save alone");
    }

    private IEnumerator Start()
    {
        InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
        mouse = InputSystem.AddDevice<Mouse>();
        keys = InputSystem.AddDevice<Keyboard>();
        QualitySettings.vSyncCount = 0;
        yield return new WaitForSecondsRealtime(.75f);
        Debug.Log("[Menu] START " + stage + " gpu=" + SystemInfo.graphicsDeviceName);
        CheckMenu();
        if (stage == "v1_cancel" || stage == "v2_cancel" || stage == "v1_upgrade" || stage == "v2_upgrade" ||
            stage == "migration" || stage == "backup_fault" || stage == "v1_stale")
            yield return TestMigration();
        else if (stage == "return_fault")
        {
            yield return Click("BtnContinue");
            float until = Time.realtimeSinceStartup + 20;
            while (SceneManager.GetActiveScene().name != "InitialHarbor" && Time.realtimeSinceStartup < until)
                yield return null;
            yield return Wait();
            InputSystem.QueueStateEvent(keys, new KeyboardState(Key.Escape));
            yield return Wait(2);
            InputSystem.QueueStateEvent(keys, new KeyboardState());
            yield return Wait();
            Check(Time.timeScale == 0, "paused before attempted return");
            yield return Click("MainMenu");
            Check(transitions == 2 && !GameManager.Instance.IsLoading &&
                GameManager.Instance.State == Whalebone.Core.GameState.InGame && Time.timeScale == 0 &&
                B("Resume").IsInteractable(), "failed return keeps pause controls");
            yield return Click("Resume");
            Check(Time.timeScale == 1, "resume after failed return");
        }
        else if (stage == "seed" || stage == "replace" || stage == "v2_replace")
        {
            if (stage == "seed")
            {
                Check(!File.Exists(Database) && !B("BtnContinue").interactable && Focus == "BtnNewGame", "empty save");
                yield return NewPanel("归帆");
                yield return Click("BtnConfirm", true);
            }
            else
            {
                yield return ConfirmPanel();
                if (stage == "v2_replace")
                    Check(TextOf("Summary").Contains(Localization.Get("migration_replace")), "legacy replacement backup warning");
                yield return Click("Replace", true);
            }
            float deadline = Time.realtimeSinceStartup + 20;
            while (Time.realtimeSinceStartup < deadline && SceneManager.GetActiveScene().name != "InitialHarbor")
                yield return null;
            yield return Wait();
            Check(presses == 2 && SaveSystem.MenuWrites == 1 && transitions == 1,
                "two submits, one creation, one transition");
            Check(State.CurrentPlayer?.Name == (stage == "seed" ? "归帆" : "新船长")
                && State.CurrentPlayer.Money == 500 && State.CrewAgents.Count == 1 &&
                GameManager.Instance.State == Whalebone.Core.GameState.InGame && !GameManager.Instance.IsLoading,
                "new state committed");
        }
        else
        {
            if (stage == "focus") yield return TestFocus();
            else if (stage == "unknown_v1" || stage == "unknown_v2") yield return TestReadOnly();
            else if (stage == "stale")
            {
                yield return ConfirmPanel();
                File.Copy(Path.Combine(lab, "outside.db"), Database, true);
                var before = File.ReadAllBytes(Database);
                yield return Click("Replace", true);
                Check(Focus == "CaptainInput" && presses == 2 && SaveSystem.MenuWrites == 1 &&
                    TextOf("ErrorText").Contains(Localization.Get("save_changed")) &&
                    before.SequenceEqual(File.ReadAllBytes(Database)), "conflict or write rollback retains original");
                Capture("rollback");
                yield return Click("BtnCancel");
            }
            else if (stage == "missing")
            {
                yield return NewPanel("归帆");
                yield return Click("BtnConfirm", true);
                Check(!File.Exists(Database) && SaveSystem.MenuWrites == 0 && transitions == 0 &&
                    TextOf("ErrorText").Contains(Localization.Get("load_failed")), "missing scene before writes");
                yield return Click("BtnCancel");
            }
            else if (stage == "corrupt" || stage == "future")
            {
                Check(!B("BtnContinue").interactable && !B("BtnNewGame").interactable &&
                    Focus == "BtnSettings" && TextOf("ContinueHint").Contains(Localization.Get(
                        stage == "corrupt" ? "save_Corrupt" : "save_NewerVersion")) &&
                    TextOf("ContinueHint").Contains(Localization.Get("save_folder")), "protected save + recovery location");
            }
            else if (stage == "changed" || stage == "throw" || stage == "null")
            {
                Check(Focus == "BtnContinue", "valid save focused");
                if (stage == "changed") File.WriteAllBytes(Database, System.Text.Encoding.ASCII.GetBytes("synthetic damage"));
                yield return Click("BtnContinue");
                if (stage == "changed")
                    Check(transitions == 0 && Focus == "BtnSettings" && !B("BtnNewGame").interactable &&
                        TextOf("ContinueHint").Contains(Localization.Get("save_Corrupt")), "late read failure");
                else
                    Check(transitions == 1 && Focus == "BtnContinue" && B("BtnContinue").IsInteractable() &&
                        TextOf("ContinueHint").Contains(Localization.Get("load_failed")), "failed transition unlocks");
            }
            else throw new InvalidOperationException("Unknown test stage");
            CheckMenu();
            if (stage == "corrupt" || stage == "future" || stage == "throw") Capture("message");
            yield return Wait(2);
            yield return Click("BtnSettings");
            Check(G("SettingsPanel").activeInHierarchy, "controls respond after failure");
        }
        yield return Wait(5);
        Check(errors == 0, "no Unity error");
        Debug.Log("[Menu] DONE " + stage);
        Application.Quit(0);
    }
}
