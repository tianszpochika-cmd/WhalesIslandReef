using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Reflection;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Whalebone.Gameplay;
using Whalebone.Gameplay.UI;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;

/// <summary>只注入隔离构建。菜单、步行、船舵与划桨均走键鼠事件，按实测船位闭环操纵。</summary>
public sealed class LongSailingProbe : MonoBehaviour
{
    private static string lab;
    private static bool finished;
    private static readonly bool Trade = Environment.GetEnvironmentVariable("WIR_LONG_TRADE") == "1";
    private static readonly string CrewMode = Environment.GetEnvironmentVariable("WIR_LONG_CREW");
    private bool WithCrew => CrewMode == "offline" || CrewMode == "model" || CrewMode == "reconnect";
    private const string Pledge = "返航后我把刻着海豚的黄铜罗盘送给你。";
    private static string stage;
    private Keyboard keyboard;
    private Mouse mouse;
    private HarborVoyage voyage;
    private HarborWalker captain;
    private FishingBoat boat;
    private WeatherClock clock;
    private StreamWriter path;
    private StreamWriter input;
    private long lastRow = -50;
    private string phase = "menu";
    private string held = "";
    private float started;
    private bool dockVisible => GameObject.Find("Gangplank");

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Enter()
    {
        lab = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "lab"));
        string primary = (string)typeof(SaveSystem).GetProperty("DbPath",
            BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
        string legacy = (string)typeof(SaveSystem).GetProperty("LegacyDbPath",
            BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
        stage = Environment.GetEnvironmentVariable("WIR_STAGE");
        bool resume = stage == "continue" || stage == "land-check";
        if (!(stage == "long" || stage == "save" || resume) ||
            !File.Exists(Path.Combine(lab, "test.marker")) || !File.Exists(Path.Combine(lab, "..", "..", ".voyage-lab")) ||
            primary != Path.Combine(lab, "save.db") || legacy != Path.Combine(lab, "legacy.db") ||
            (resume ? (!File.Exists(primary) || File.Exists(legacy) || !File.Exists(Path.Combine(lab, "long-checkpoint.txt")))
                    : Directory.GetFiles(lab).Length != 1) || SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
        {
            Debug.LogError("[LongSailing] rejected nonempty or unisolated run");
            Application.Quit(64);
            return;
        }
        Application.logMessageReceived += (s, trace, type) =>
        {
            if (!finished && (type == LogType.Exception || type == LogType.Error || type == LogType.Assert))
                Application.Quit(65);
        };
        var probe = new GameObject("LongSailing");
        DontDestroyOnLoad(probe);
        probe.AddComponent<LongSailingProbe>();
    }

    private static void Require(bool condition, string why)
    {
        if (!condition) throw new InvalidOperationException("[LongSailing] " + why);
    }

    private void Update()
    {
        if (!finished && Time.realtimeSinceStartup - started > 200f)
        {
            Debug.LogError("[LongSailing] timed out in " + phase);
            Application.Quit(66);
        }
    }

    private static IEnumerator Wait(int frames)
    {
        for (int i = 0; i < frames; i++) yield return null;
    }

    private static T Read<T>(HarborVoyage owner, string member) where T : class =>
        typeof(HarborVoyage).GetField(member, BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(owner) as T
        ?? throw new InvalidOperationException("Missing state " + member);

    private void Trace(bool force = false)
    {
        long tick = voyage.Tick;
        if (!force && tick - lastRow < 25) return;
        lastRow = tick;
        var frame = clock.Current;
        var pos = captain.transform.position;
        var root = voyage.transform;
        float bearing = Mathf.Atan2(root.right.x, root.right.z) * Mathf.Rad2Deg;
        Require(tick == boat.LastTick && tick == frame.Tick, "clock drift");
        Require(Mathf.Abs(Mathf.DeltaAngle(bearing, (float)boat.Heading)) < .5f &&
            Math.Abs(root.position.x - boat.X) < .001 && Math.Abs(root.position.z - boat.Z) < .001,
            "root and physics disagree");
        path.WriteLine(FormattableString.Invariant(
            $"{tick},{phase},{boat.X:F4},{boat.Z:F4},{boat.Height:F4},{boat.Heading:F3},{boat.Speed:F4},{boat.Roll:F3},{boat.Sail:F4},{boat.Rudder:F3},{boat.IsAnchored},{frame.Kind},{frame.WindBearing:F3},{frame.WindSpeed:F3},{frame.Hour:F4},{pos.x:F4},{pos.z:F4},{captain.Mode},{held}"));
    }

    private void Mark(string label, bool shot = true)
    {
        phase = label;
        Trace(true);
        Debug.Log(FormattableString.Invariant(
            $"[LongSailing] {label} tick={voyage.Tick} x={boat.X:F3} z={boat.Z:F3} heading={boat.Heading:F3} speed={boat.Speed:F3} sky={clock.Current.Kind}"));
        if (!shot) return;
        var camera = Camera.main;
        var previous = RenderTexture.active;
        var original = camera.targetTexture;
        var target = RenderTexture.GetTemporary(1280, 720, 24);
        var rgb = new Texture2D(1280, 720, TextureFormat.RGB24, false);
        try
        {
            camera.targetTexture = target;
            camera.Render();
            RenderTexture.active = target;
            rgb.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
            rgb.Apply();
            File.WriteAllBytes(Path.Combine(lab, "long-" + label + ".png"), rgb.EncodeToPNG());
        }
        finally
        {
            camera.targetTexture = original;
            RenderTexture.active = previous;
            Destroy(rgb);
            RenderTexture.ReleaseTemporary(target);
        }
    }

    private void Keys(params Key[] keys)
    {
        string next = string.Join("+", keys);
        if (held == next) return;
        InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys));
        held = next;
        input.WriteLine(FormattableString.Invariant($"{voyage.Tick},{phase},{Time.timeScale:F2},{held}"));
    }

    private IEnumerator Press(Key key)
    {
        Keys(key);
        yield return Wait(2);
        Keys();
        yield return Wait(3);
    }

    private IEnumerator Click(string name)
    {
        var target = GameObject.Find(name).GetComponent<Selectable>();
        Require(target.interactable, name + " disabled");
        Vector2 p = RectTransformUtility.WorldToScreenPoint(null, target.transform.position);
        InputSystem.QueueStateEvent(mouse, new MouseState { position = p });
        yield return Wait(2);
        InputSystem.QueueStateEvent(mouse, new MouseState { position = p }.WithButton(MouseButton.Left));
        yield return Wait(2);
        InputSystem.QueueStateEvent(mouse, new MouseState { position = p });
        yield return Wait(6);
    }

    private IEnumerator SelectOption(Dropdown dropdown, int index, string id)
    {
        dropdown.gameObject.name = id;
        yield return Click(id);
        yield return new WaitForSecondsRealtime(.35f);
        var choices = dropdown.GetComponentsInChildren<Toggle>();
        Require(index < choices.Length, "dropdown selection unavailable");
        choices[index].gameObject.name = id + "Choice";
        yield return Click(id + "Choice");
        yield return new WaitForSecondsRealtime(.35f);
        Require(dropdown.value == index, "dropdown did not change");
    }

    private IEnumerator ReturnToMenu()
    {
        yield return Press(Key.Escape);
        Require(Time.timeScale == 0, "pause on shore");
        yield return Click("MainMenu");
        float limit = Time.realtimeSinceStartup + 18;
        while ((!GameObject.Find("BtnSettings") || SceneManager.GetActiveScene().name != "MainMenu")
               && Time.realtimeSinceStartup < limit) yield return null;
        yield return Wait(12);
        Require(Time.timeScale == 1 && GameObject.Find("BtnContinue").GetComponent<Button>().interactable,
            "return lost continuation");
        yield return Click("BtnSettings");
        var menus = GameObject.Find("SettingsPanel").GetComponentsInChildren<Dropdown>();
        Require(menus.Length == 2 && !Localization.IsEnglish && SettingsStore.QualityLevel == 1, "initial settings");
        yield return SelectOption(menus[0], 2, "LongQuality");
        yield return SelectOption(menus[1], 1, "LongLanguage");
        yield return Click("BtnClose");
        Require(Localization.IsEnglish && SettingsStore.QualityLevel == 2, "failed to update settings");
        Debug.Log("[LongSailing] returned to menu and selected English + high");
    }

    private IEnumerator WalkOnShore(float x, float z)
    {
        var end = voyage.Tick + 440;
        while (true)
        {
            Vector3 gap = new Vector3(x, 0, z) - captain.transform.position;
            gap.y = 0;
            if (gap.magnitude < .12f) break;
            Vector3 forward = Vector3.ProjectOnPlane(Camera.main.transform.forward, Vector3.up).normalized;
            Vector3 right = Vector3.Cross(Vector3.up, forward);
            float h = Vector3.Dot(right, gap), v = Vector3.Dot(forward, gap);
            Keys(Mathf.Abs(h) > Mathf.Abs(v) ? (h > 0 ? Key.D : Key.A) : (v > 0 ? Key.W : Key.S));
            Guard(end);
            yield return null;
        }
        Keys();
        yield return Wait(5);
    }

    private IEnumerator TradeAtPier(bool selling)
    {
        phase = selling ? "return-sale" : "load";
        // 离开跳板后先沿岸向内移动，避开扶手。每一步仍由地面和障碍判定。
        yield return WalkOnShore(-.86f, -4.5f);
        yield return WalkOnShore(.39f, -4.65f);
        yield return Press(Key.F);
        Require(GameObject.Find("MarketPanel"), "no local counter");
        if (selling) yield return Click("MarketSell");
        yield return Click("MarketRow_sugar");
        yield return Click("MarketDelta10");
        yield return Click("MarketDelta-1");
        yield return Click("MarketReview");
        if (selling)
            Require(GameObject.Find("SlipDetail").GetComponent<Text>().text.Contains("112%"),
                "return sale must use the gale price before midnight");
        yield return Click("MarketConfirm");
        Require(GameObject.Find("MarketAgain") &&
            GameState.CurrentPlayer.Money == (selling ? 478 : 361) && boat.CargoMass == (selling ? 0 : 180),
            "cargo or receipt mismatch");
        Debug.Log(FormattableString.Invariant($"[LongSailing] market {(selling ? "sale" : "purchase")} purse={GameState.CurrentPlayer.Money} kg={boat.CargoMass} draft={boat.Draft:F5}"));
        yield return Click("MarketClose");
        if (!selling) yield return WalkOnShore(-.86f, -4.5f);
    }

    private void Guard(long deadline)
    {
        Trace();
        Require(voyage.Tick < deadline && !HarborVoyage.InputBlocked && Keyboard.current == keyboard,
            "lost input or missed deadline in " + phase);
    }

    private double TurnError(double target) => (target - boat.Heading + 540) % 360 - 180;
    private double Distance(double x, double z) => Math.Sqrt((x-boat.X)*(x-boat.X) + (z-boat.Z)*(z-boat.Z));

    private IEnumerator Pivot(double bearing)
    {
        long deadline = voyage.Tick + 1800;
        while (Math.Abs(TurnError(bearing)) > .28 || Math.Abs(boat.YawRate) > .29)
        {
            Guard(deadline);
            double error = TurnError(bearing);
            Time.timeScale = Math.Abs(error) > 7 ? 8 : 1;
            double remaining = error - boat.YawRate * (.38 + Time.deltaTime);
            if (Math.Abs(remaining) > .18) Keys(Key.LeftShift, remaining > 0 ? Key.D : Key.A);
            else Keys();
            yield return null;
        }
        Keys();
        yield return Wait(2);
    }

    private IEnumerator RowTo(string label, double x, double z, bool last = false)
    {
        Time.timeScale = 1;
        phase = label;
        if (boat.IsAnchored) yield return Press(Key.Space);
        Require(!boat.IsAnchored && boat.Sail == 0, "not ready to row");
        double Bearing() => Math.Atan2(x - boat.X, z - boat.Z) * 180 / Math.PI;
        yield return Pivot(Bearing());
        long deadline = voyage.Tick + 4500;
        while (Distance(x, z) > .095 || boat.Speed > .22)
        {
            Guard(deadline);
            double d = Distance(x, z);
            Time.timeScale = d > 3 ? 8 : d > .7 ? 3 : 1;
            double desired = Math.Min(.88, Math.Sqrt(Math.Max(0, (d-.04)*.24)));
            double steer = TurnError(Bearing()) - boat.YawRate * (.38 + Time.deltaTime);
            bool turn = d > .42 && Math.Abs(steer) > 1.05;
            if (boat.Speed > desired+.018) Keys(Key.LeftShift, Key.S);
            else if (turn) Keys(Key.LeftShift, Key.W, steer > 0 ? Key.D : Key.A);
            else if (boat.Speed < desired-.018) Keys(Key.LeftShift, Key.W);
            else Keys();
            yield return null;
        }
        Keys();
        Time.timeScale = 1;
        yield return Wait(2);
        Require(boat.Speed < .25, "too fast at waypoint");
        if (last) yield return Pivot(90);
        Trace(true);
        yield return Press(Key.Space);
        Require(boat.IsAnchored && Distance(x, z) < .44, "missed " + label);
        yield return Wait(12);
        Mark(label + "-anchor");
    }

    private static string Snapshot(VoyageSnapshot saved)
    {
        Require(saved != null && saved.Mode == "helm" && saved.Tick == saved.Boat.LastTick, "invalid snapshot");
        var fields = saved.Boat.ToFields();
        var names = new System.Collections.Generic.List<string>(fields.Keys);
        names.Sort(StringComparer.Ordinal);
        var record = new System.Text.StringBuilder(FormattableString.Invariant(
            $"{saved.Seed},{saved.Tick},{saved.Mode},{saved.X:F6},{saved.Y:F6},{saved.Z:F6},{saved.Yaw:F6}"));
        foreach (string name in names)
        {
            string value = fields[name] is double n ? n.ToString("F7", CultureInfo.InvariantCulture)
                : Convert.ToString(fields[name], CultureInfo.InvariantCulture);
            record.Append(',').Append(name).Append('=').Append(value);
        }
        return record.ToString();
    }

    private void Finish()
    {
        path.Dispose();
        input.Dispose();
        finished = true;
        Debug.Log("[LongSailing] DONE " + stage);
        Application.Quit(0);
    }

    // 使用游戏的 UI 记录承诺和下令，不直接改船只、天气、记忆或数据库。
    private IEnumerator DepartWithCrew()
    {
        yield return Press(Key.T);
        yield return Wait(4);
        var field = GameObject.Find("CrewInput").GetComponent<InputField>();
        field.text = Pledge;
        yield return Click("CrewPromise");
        Require(GameState.CrewAgents[0].Memory.ExportSnapshot().Events.Exists(e =>
            e.Kind == "captain_pledge" && e.Text == Pledge), "promise entry");
        yield return Click("crew_action_drop_anchor");
        Require(boat.IsAnchored, "duplicate drop changed state");
        yield return Click("crew_action_weigh_anchor");
        Require(!boat.IsAnchored, "crew failed to raise anchor");
        yield return Click("CrewClose");
        yield return Wait(4);
        Debug.Log("[LongSailing] crew recorded pledge and raised anchor");
    }

    private IEnumerator CrewAtSea()
    {
        Time.timeScale = 1;
        yield return Press(Key.T);
        yield return Wait(3);
        yield return Click("crew_lower");
        Require(boat.Sail == 0, "crew failed to lower sail");
        yield return Click("crew_weather");
        yield return Click("CrewClose");
        yield return Wait(3);
        Debug.Log("[LongSailing] crew lowered sails");
    }

    private IEnumerator LinkSignal(string signal)
    {
        float until=Time.realtimeSinceStartup+15;
        string file=Path.Combine(lab,"reconnect-"+signal);
        while (!File.Exists(file) && Time.realtimeSinceStartup<until) yield return null;
        Require(File.Exists(file),"missing isolated link marker "+signal);
    }

    private IEnumerator WaitForLink(InputField field,string text,string expected)
    {
        field.text=text;
        yield return Click("CrewSend");
        float until=Time.realtimeSinceStartup+28;
        while (!field.interactable && Time.realtimeSinceStartup<until) yield return null;
        Require(field.interactable &&
                GameObject.Find("CrewResult").GetComponent<Text>().text==Localization.Get("transport_"+expected),
                "missing transport status "+expected);
    }

    private IEnumerator RestoreLink(InputField field)
    {
        var sailor=GameState.CrewAgents[0];
        float before=sailor.Stats.Affinity;
        yield return WaitForLink(field,"恢复值班","Unreachable");
        Mark("connection-refused");
        File.WriteAllText(Path.Combine(lab,"reconnect-start"),"go");
        yield return LinkSignal("listening");
        yield return WaitForLink(field,"模板值班","Template");
        Mark("template");
        field.text="迟到回答";
        yield return Click("CrewSend");
        yield return LinkSignal("pending");
        Require(!field.interactable,"connection should still be pending");
        yield return Press(Key.Escape);
        long frozen=voyage.Tick;
        Require(Time.timeScale==0,"waiting pause failed");
        Mark("waiting-paused");
        File.WriteAllText(Path.Combine(lab,"reconnect-release"),"release");
        yield return LinkSignal("late");
        yield return Wait(12);
        Require(voyage.Tick==frozen,"pause advanced voyage");
        yield return Click("Resume");
        yield return Wait(8);
        Require(Time.timeScale==1 && field.interactable && sailor.Memory.ExportSnapshot().TurnCount==0 &&
                sailor.Stats.Affinity==before && boat.IsAnchored && boat.Sail==0 &&
                !GameObject.Find("CrewJournal").GetComponent<Text>().text.Contains("迟到的旧回答"),
                "cancelled reply crossed into resumed session");
        Debug.Log("[LongSailing] disconnect, template, cancelled reply and resume passed");
    }

    private IEnumerator RecallAndWeather()
    {
        yield return Press(Key.T);
        yield return Wait(4);
        Require(GameObject.Find("CrewPledges").GetComponent<Text>().text.Contains(Pledge), "pledge lost on reload");
        var field = GameObject.Find("CrewInput").GetComponent<InputField>();
        if (CrewMode == "reconnect") yield return RestoreLink(field);
        field.text = "我曾经答应回港后送你什么礼物？";
        yield return Click("CrewSend");
        var responseBy = Time.realtimeSinceStartup + 28;
        while (!field.interactable && Time.realtimeSinceStartup < responseBy) yield return null;
        Require(field.interactable, "dialogue timeout");
        string answer = GameObject.Find("CrewJournal").GetComponent<Text>().text;
        if (CrewMode == "reconnect")
        {
            Require(answer.Contains("您提过那枚黄铜罗盘。") &&
                GameState.CrewAgents[0].Memory.ExportSnapshot().TurnCount == 1,
                "expected exactly one accepted synthetic answer after reconnect");
            Mark("reconnected");
        }
        else if (CrewMode == "model")
            Require(answer.Contains("罗盘") || answer.Contains("指南针"), "no recall in actual response");
        else Require(GameState.CrewAgents[0].Memory.ExportSnapshot().TurnCount == 0, "offline changed memory");
        yield return Click("CrewClose");
        yield return Wait(4);
        yield return Press(Key.Escape);
        long frozen = voyage.Tick;
        yield return Wait(8);
        Require(Time.timeScale == 0 && voyage.Tick == frozen, "clock was not paused");
        yield return Click("Resume");
        Require(Time.timeScale == 1, "resume");
        Debug.Log("[LongSailing] cross-process pledge and pause passed " + CrewMode);

        // 固定天气序列必须在同一真实时钟中遍历，不能替换种子或写入渲染结果。
        phase = "anchored-watch";
        Time.timeScale = 20;
        long through = voyage.Tick + 50000;
        var weatherSeen = new System.Collections.Generic.HashSet<WeatherKind>();
        while (!weatherSeen.Contains(WeatherKind.Clear) || !weatherSeen.Contains(WeatherKind.Rain) ||
               !weatherSeen.Contains(WeatherKind.Gale))
        {
            Guard(through);
            var weather = clock.Current;
            if (weatherSeen.Add(weather.Kind)) Mark("watch-" + weather.Kind);
            Require(boat.IsAnchored && boat.Speed == 0, "anchor slipped");
            yield return null;
        }
        Time.timeScale = 1;
        yield return Wait(3);
    }

    private IEnumerator Start()
    {
        started = Time.realtimeSinceStartup;
        Application.runInBackground = true;
        QualitySettings.vSyncCount = 0;
        Application.targetFrameRate = 60;
        InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
        mouse = InputSystem.AddDevice<Mouse>();
        keyboard = InputSystem.AddDevice<Keyboard>();
        bool resume = stage == "continue" || stage == "land-check";
        string checkpoint = Path.Combine(lab, "long-checkpoint.txt");
        path = new StreamWriter(Path.Combine(lab, "long-route.csv"), resume) { AutoFlush = true };
        if (!resume) path.WriteLine("tick,phase,x,z,height,heading,speed,roll,sail,rudder,anchored,weather,windBearing,windSpeed,hour,playerX,playerZ,mode,keys");
        input = new StreamWriter(Path.Combine(lab, "long-input.csv"), resume) { AutoFlush = true };
        if (!resume) input.WriteLine("tick,phase,timeScale,keys");
        Debug.Log("[LongSailing] GPU=" + SystemInfo.graphicsDeviceName);
        yield return new WaitForSecondsRealtime(1.2f);
        Require(SceneManager.GetActiveScene().name == "MainMenu" &&
            GameObject.Find("BtnContinue").GetComponent<Button>().interactable == resume, "unexpected continue state");
        if (resume) yield return Click("BtnContinue");
        else
        {
            yield return Click("BtnNewGame");
            if (WithCrew) GameObject.Find("CaptainInput").GetComponent<InputField>().text = "远帆";
            yield return Click("BtnConfirm");
        }
        float until = Time.realtimeSinceStartup + 20;
        while (SceneManager.GetActiveScene().name != "InitialHarbor" && Time.realtimeSinceStartup < until)
            yield return null;
        yield return Wait(16);
        Require(File.Exists(Path.Combine(lab, "save.db")) && GameState.CurrentPlayer.Money == (!resume || !Trade ? 500 :
            stage == "land-check" ? 478 : 361), "new game or restored balance");
        voyage = FindFirstObjectByType<HarborVoyage>();
        captain = FindFirstObjectByType<HarborWalker>();
        clock = Read<WeatherClock>(voyage, "clock");
        boat = Read<FishingBoat>(voyage, "boat");
        double homeX = boat.X, homeZ = boat.Z;
        long deadline;
        if (stage == "land-check")
        {
            Require(Localization.IsEnglish && SettingsStore.QualityLevel == 2 &&
                QualitySettings.GetQualityLevel() == QualitySettings.names.Length - 1, "cold settings");
            Require(GameState.CurrentPlayer.Name == "远帆" && GameState.CrewAgents.Count == 1 &&
                GameState.Voyage.Mode == "shore" && captain.Mode == "shore" && boat.IsAnchored && dockVisible,
                "cold landing");
            var memory = GameState.CrewAgents[0].Memory.ExportSnapshot();
            Require(memory.Events.Exists(e => e.Text == Pledge && e.Kind == "captain_pledge") &&
                memory.TurnCount == (CrewMode == "offline" ? 0 : 1), "cold pledge after landing");
            Debug.Log("[LongSailing] cold landing confirmed English + high + one crew + pledge");
            Finish();
            yield break;
        }
        if (resume)
        {
            string[] lines = File.ReadAllLines(checkpoint);
            homeX = double.Parse(lines[0], CultureInfo.InvariantCulture);
            homeZ = double.Parse(lines[1], CultureInfo.InvariantCulture);
            Require(Snapshot(GameState.Voyage) == lines[2], "saved fields changed after restart");
            Require(captain.Steering && !boat.IsAnchored && boat.Sail > .95 && boat.Speed > .5 &&
                voyage.Tick >= GameState.Voyage.Tick && boat.X >= GameState.Voyage.Boat.X, "lost headway");
            if (Trade)
                Require(boat.CargoMass == 180 && GameState.CurrentShip.Cargo["sugar"] == 10 &&
                    Math.Abs(boat.Draft - .30084) < .0001, "loaded draft or cargo did not survive");
            Mark("resumed");
        }
        else
        {
            Mark("pier");
            if (Trade) yield return TradeAtPier(false);
            deadline = voyage.Tick + 440;
            Keys(Key.W);
            while (captain.transform.position.z < 3.28f)
            {
                Guard(deadline);
                yield return null;
            }
            Keys();
            yield return Wait(5);
            Require(captain.transform.parent == voyage.transform && captain.AtHelm, "boarding");
            Mark("board");
            yield return Press(Key.E);
            Require(captain.Steering, "helm");
            if (WithCrew) yield return DepartWithCrew();
            else yield return Press(Key.Space);
            Require(!boat.IsAnchored && !dockVisible, "weigh anchor");
            phase = "depart";
            Time.timeScale = 5;
            Keys(Key.W);
            deadline = voyage.Tick + 2200;
            while (boat.X < 16.4)
            {
                Guard(deadline);
                if (boat.Sail >= .99) Keys();
                yield return null;
            }
            Require(boat.Speed > .5 && boat.Sail > .95, "sailing clear of pier");
            Mark("beyond-pier");
            if (stage == "save")
            {
                Time.timeScale = 1;
                yield return Press(Key.F5);
                File.WriteAllLines(checkpoint, new[] { homeX.ToString("R", CultureInfo.InvariantCulture),
                    homeZ.ToString("R", CultureInfo.InvariantCulture), Snapshot(GameState.Voyage) });
                Debug.Log("[LongSailing] checkpoint tick=" + GameState.Voyage.Tick);
                Finish();
                yield break;
            }
        }
        phase = "turning";
        Time.timeScale = 3;
        Keys(Key.A);
        deadline = voyage.Tick + 680;
        while (boat.Heading > 35 && boat.Heading < 180)
        {
            Guard(deadline);
            yield return null;
        }
        Keys();
        yield return Wait(5);
        Require(Math.Abs(TurnError(90)) > 48 && boat.Z > homeZ, "turn to sea");
        Mark("turn");
        if (WithCrew) yield return CrewAtSea();
        Keys(Key.S);
        deadline = voyage.Tick + 250;
        while (boat.Sail > 0)
        {
            Guard(deadline);
            yield return null;
        }
        Keys();
        deadline = voyage.Tick + 3000;
        while (boat.Speed > .32)
        {
            Guard(deadline);
            if (boat.Speed <= 1.18) Keys(Key.LeftShift, Key.S);
            yield return null;
        }
        Keys();
        Time.timeScale = 1;
        yield return Wait(3);
        yield return Press(Key.Space);
        Require(boat.IsAnchored, "stop after turn");
        Mark("reefed");
        if (WithCrew) yield return RecallAndWeather();
        double passage = Math.Max(16, boat.Z + 5);
        yield return RowTo("east", 16.4, passage);
        yield return RowTo("west", -16.4, passage);
        yield return RowTo("approach", -16.4, homeZ);
        yield return RowTo("home", homeX, homeZ, true);
        Require(dockVisible && Math.Abs(TurnError(90)) < 3, "gangplank");
        yield return Press(Key.E);
        Require(!captain.Steering, "release helm");
        phase = "ashore";
        Keys(Key.D);
        deadline = voyage.Tick + 395;
        while (captain.transform.position.z > -3.6f)
        {
            Guard(deadline);
            yield return null;
        }
        Keys();
        yield return Wait(5);
        Require(captain.transform.parent == null && captain.Mode == "shore", "walked ashore");
        yield return Press(Key.F5);
        Require(GameState.Voyage?.Mode == "shore" && GameState.Voyage.Boat.LastTick == GameState.Voyage.Tick,
            "shore snapshot");
        Mark("landed");
        if (Trade) yield return TradeAtPier(true);
        if (WithCrew) yield return ReturnToMenu();
        Finish();
    }
}
