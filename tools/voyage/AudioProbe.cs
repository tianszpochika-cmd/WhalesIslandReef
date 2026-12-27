using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Whalebone.Gameplay;
using Whalebone.Gameplay.UI;
using Whalebone.Systems.Save;
using State = Whalebone.Systems.Save.GameState;

/// <summary>只累计游戏内部 DSP 能量，不采集音频文件、不访问麦克风或操作系统音量。</summary>
public sealed class ListenerMeter : MonoBehaviour
{
    private long energy, samples, blocks;
    private void OnAudioFilterRead(float[] data, int channels)
    {
        double sum = 0;
        for (int i = 0; i < data.Length; i++) sum += data[i] * (double)data[i];
        Interlocked.Add(ref energy, (long)(sum * 1000000000));
        Interlocked.Add(ref samples, data.Length);
        Interlocked.Increment(ref blocks);
    }

    public long Blocks => Interlocked.Read(ref blocks);

    public double Take()
    {
        long n = Interlocked.Exchange(ref samples, 0);
        long e = Interlocked.Exchange(ref energy, 0);
        return n == 0 ? 0 : Math.Sqrt(e / 1000000000.0 / n);
    }
}

/// <summary>只由 run_audio.py 放入隔离副本，输入及数值断言不依赖当前机器的系统音量。</summary>
public sealed class AudioProbe : MonoBehaviour
{
    private static int errors;
    private static string stage;
    private Mouse mouse;
    private Keyboard keys;
    private HarborAudio bus;
    private ListenerMeter meter;
    private readonly Dictionary<string, AudioSource> outputs = new Dictionary<string, AudioSource>();
    private readonly HashSet<string> playing = new HashSet<string>();
    private readonly Dictionary<string, float> peaks = new Dictionary<string, float>();
    private readonly float[] buffer = new float[1024];
    private static readonly string[] Loops = { "Music", "Sea", "Wind", "Rain", "Harbor" };
    private float mixedPeak;
    private bool complete;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Install()
    {
        string lab = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "lab"));
        stage = Environment.GetEnvironmentVariable("WIR_AUDIO_STAGE");
        if (!File.Exists(Path.Combine(lab, "test.marker")) || Application.companyName != "Whalebone Studio Audio Tests"
            || SaveSystem.AudioLabPath != Path.Combine(lab, "save.db")
            || SaveSystem.AudioLegacyPath != Path.Combine(lab, "legacy.db"))
        {
            Application.Quit(41);
            return;
        }
        Application.logMessageReceived += (text, trace, type) =>
        {
            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert) errors++;
        };
        Application.runInBackground = true;
        var root = new GameObject("AudioProbe");
        DontDestroyOnLoad(root);
        root.AddComponent<AudioProbe>();
    }

    private static void Check(bool ok, string message)
    {
        Debug.Log("[Audio] " + (ok ? "PASS " : "FAIL ") + message);
        if (!ok)
        {
            Application.Quit(32);
            throw new Exception(message);
        }
    }

    private static GameObject Find(string name) => GameObject.Find(name) ?? throw new Exception("missing " + name);
    private static IEnumerator Seconds(float seconds) { yield return new WaitForSecondsRealtime(seconds); }
    private static float Peak(float[] data)
    {
        float max = 0;
        for (int i = 0; i < data.Length; i++) max = Math.Max(max, Math.Abs(data[i]));
        return max;
    }

    private void Update()
    {
        if (complete) return;
        if (errors != 0 || Time.realtimeSinceStartup > 100) { Application.Quit(33); return; }
        foreach (var pair in outputs)
        {
            if (!pair.Value || !pair.Value.isPlaying) continue;
            playing.Add(pair.Key);
            Array.Clear(buffer, 0, buffer.Length);
            pair.Value.GetOutputData(buffer, 0);
            peaks[pair.Key] = Math.Max(Peak(buffer), peaks[pair.Key]);
        }
        if (meter)
        {
            Array.Clear(buffer, 0, buffer.Length);
            AudioListener.GetOutputData(buffer, 0);
            mixedPeak = Math.Max(mixedPeak, Peak(buffer));
        }
    }

    private void ResetWindow()
    {
        playing.Clear();
        foreach (var track in outputs.Keys) peaks[track] = 0;
        mixedPeak = 0;
        if (meter) meter.Take();
    }

    private void Measure(string label)
    {
        var tracks = string.Join(" ", outputs.Select(p =>
            $"{p.Key}={p.Value.volume:F5}/{peaks[p.Key]:F6}/{(playing.Contains(p.Key) ? 1 : 0)}"));
        Debug.Log($"[Audio] WINDOW {label} master={AudioListener.volume:F3} dsp={AudioSettings.dspTime:F3} " +
            $"blocks={meter.Blocks} listenerRms={meter.Take():F7} mixPeak={mixedPeak:F7} {tracks}");
    }

    private IEnumerator Window(string label, float settle = 1.3f, float span = .52f)
    {
        yield return Seconds(settle);
        ResetWindow();
        yield return Seconds(span);
        Measure(label);
    }

    private void BindScene(string scene)
    {
        var listeners = FindObjectsByType<AudioListener>(FindObjectsSortMode.None);
        var buses = FindObjectsByType<HarborAudio>(FindObjectsSortMode.None);
        Check(listeners.Length == 1 && listeners[0].enabled && buses.Length == 1 &&
              (ReferenceEquals(bus, null) || bus == buses[0]), scene + " single listener and persistent HarborAudio");
        bus = buses[0];
        Debug.Log($"[Audio] SCENE {scene} bus={bus.GetInstanceID()} listener={listeners[0].GetInstanceID()}");
        outputs.Clear();
        foreach (var output in bus.GetComponentsInChildren<AudioSource>()) outputs.Add(output.name, output);
        Check(outputs.Count == 9 && Loops.All(n => outputs[n].loop && outputs[n].clip != null),
            "nine channels + five loop references");
        foreach (string n in Loops)
            Debug.Log($"[Audio] LOOP {n} {outputs[n].clip.name} channels={outputs[n].clip.channels} " +
                $"state={outputs[n].clip.loadState} position={outputs[n].timeSamples} playing={outputs[n].isPlaying}");
        meter = listeners[0].gameObject.AddComponent<ListenerMeter>();
        ResetWindow();
    }

    private IEnumerator Scene(string name)
    {
        float end = Time.realtimeSinceStartup + 24;
        while (SceneManager.GetActiveScene().name != name && Time.realtimeSinceStartup < end)
            yield return null;
        yield return Seconds(.18f);
        Check(SceneManager.GetActiveScene().name == name, "scene " + name);
        BindScene(name);
    }

    private IEnumerator Click(string name)
    {
        var pos = RectTransformUtility.WorldToScreenPoint(null, Find(name).transform.position);
        InputSystem.QueueStateEvent(mouse, new MouseState { position = pos });
        yield return null;
        InputSystem.QueueStateEvent(mouse, new MouseState { position = pos }.WithButton(MouseButton.Left));
        yield return null;
        yield return null;
        InputSystem.QueueStateEvent(mouse, new MouseState { position = pos });
        yield return Seconds(.14f);
    }

    private IEnumerator KeyPress(Key key, float seconds = .085f)
    {
        InputSystem.QueueStateEvent(keys, new KeyboardState(key));
        yield return Seconds(seconds);
        InputSystem.QueueStateEvent(keys, new KeyboardState());
        yield return Seconds(.17f);
    }

    private static void Slider(string channel, float value) =>
        Find("settings_volume_" + channel + "_Slider").GetComponent<Slider>().value = value;

    private IEnumerator Settings()
    {
        ResetWindow();
        yield return Click("BtnSettings");
        Measure("settings_click");
        Check(playing.Contains("Interface"), "button plays UI source");
        Slider("master", .38f);
        Slider("music", 0);
        Slider("sfx", 1);
        yield return Window("effects_only");
        Check(Math.Abs(AudioListener.volume - .38f) < .001f && outputs["Music"].volume < .001f &&
              outputs["Sea"].volume > .15f && outputs["Interface"].volume > .99f, "music off / SFX on");
        Slider("music", 1);
        Slider("sfx", 0);
        yield return Window("music_only");
        Check(outputs["Music"].volume > .67f &&
              outputs.Where(p => p.Key != "Music").All(p => p.Value.volume < .001f), "music on / SFX off");
        Slider("master", 0);
        yield return Window("master_zero", .4f);
        Check(AudioListener.volume == 0 && outputs["Music"].isPlaying, "master zero preserves music clock");
        Slider("music", .64f);
        Slider("sfx", .73f);
        Slider("master", .35f);
        yield return Window("restored");
        Check(mixedPeak > .00001f || meter.Blocks > 0, "audio output data available");
        yield return Click("BtnClose");
    }

    private IEnumerator Harbor()
    {
        yield return Scene("InitialHarbor");
        yield return Window("harbor_clear");
        Check(outputs["Wind"].volume > .1f && outputs["Harbor"].volume > .5f &&
              outputs["Rain"].volume < .001f && outputs["Music"].volume < .2f, "clear harbor layers");
        float sea = outputs["Sea"].volume, wind = outputs["Wind"].volume, score = outputs["Music"].volume;
        yield return KeyPress(Key.Escape);
        yield return Window("paused");
        Check(Time.timeScale == 0 && Math.Abs(outputs["Sea"].volume / sea - .18f) < .01f &&
              Math.Abs(outputs["Wind"].volume / wind - .18f) < .01f &&
              Math.Abs(outputs["Music"].volume - score) < .002f, "paused world gain 18 percent");
        yield return Click("Resume");
        yield return Window("resumed");
        Check(Time.timeScale == 1 && Math.Abs(outputs["Sea"].volume - sea) < .002f,
              "resume restores world gain");
        yield return Board();
        ResetWindow();
        yield return KeyPress(Key.W, .78f);
        yield return Seconds(.7f);
        Measure("set_sail");
        Check(playing.Contains("Vessel"), "sail raised");
        ResetWindow();
        yield return KeyPress(Key.S, .3f);
        yield return Seconds(.5f);
        Measure("reef");
        Check(playing.Contains("Vessel"), "sail reduced");
        ResetWindow();
        yield return KeyPress(Key.Space);
        yield return Seconds(.62f);
        Measure("weigh");
        Check(playing.Contains("Vessel"), "weigh anchor");
        ResetWindow();
        yield return KeyPress(Key.Space);
        yield return Seconds(.78f);
        Measure("drop");
        Check(playing.Contains("Vessel"), "drop anchor");
        yield return KeyPress(Key.Space);
        yield return KeyPress(Key.F5);
        Check(State.Voyage != null && State.Voyage.Mode == "helm", "saved at helm");
        yield return KeyPress(Key.Escape);
        yield return Click("MainMenu");
        yield return Scene("MainMenu");
        yield return Window("menu_again");
        Check(outputs["Harbor"].volume < .001f && outputs["Rain"].volume < .001f &&
              !playing.Contains("Vessel") && !playing.Contains("Footsteps"), "return clears world cues");
    }

    private IEnumerator Board()
    {
        var walker = Find("PlayerSpawn").GetComponent<HarborWalker>();
        ResetWindow();
        InputSystem.QueueStateEvent(keys, new KeyboardState(Key.W));
        float end = Time.realtimeSinceStartup + 10;
        while (walker.transform.position.z < 3.25f && Time.realtimeSinceStartup < end) yield return null;
        InputSystem.QueueStateEvent(keys, new KeyboardState());
        yield return Seconds(.18f);
        Measure("boards");
        Check(playing.Contains("Footsteps"), "wooden footfalls play");
        yield return KeyPress(Key.E);
        Check(walker.Steering, "at helm");
    }

    private static void CheckStoredMixer()
    {
        Check(Math.Abs(AudioListener.volume - .35f) < .001f && Math.Abs(SettingsStore.MusicVolume - .64f) < .001f &&
              Math.Abs(SettingsStore.SfxVolume - .73f) < .001f, "stored mixer levels");
    }

    private IEnumerator ReopenDry()
    {
        CheckStoredMixer();
        yield return Click("BtnContinue");
        yield return Scene("InitialHarbor");
        Check(State.Voyage != null && State.Voyage.Seed == 68 && State.Voyage.Mode == "helm", "original dry voyage restored");
        yield return Window("dry_cold");
        Check(!playing.Contains("Vessel") && outputs["Rain"].volume < .001f &&
            outputs["Wind"].volume > .1f && outputs["Music"].volume < .2f, "dry cold load preserves quiet mix");
    }

    private IEnumerator PrepareRain()
    {
        CheckStoredMixer();
        Check(!Find("BtnContinue").GetComponent<Button>().interactable, "rain starts from a fresh test world");
        yield return Click("BtnNewGame");
        Find("CaptainInput").GetComponent<InputField>().text = "雨航回归";
        yield return Click("BtnConfirm");
        yield return Scene("InitialHarbor");
        yield return Board();
        yield return KeyPress(Key.W, .78f);
        yield return KeyPress(Key.Space);
        yield return KeyPress(Key.F5);
        Check(State.Voyage != null && State.Voyage.Mode == "helm" && State.Voyage.Seed == 1,
            "input-driven rain voyage saved");
    }

    private IEnumerator Rain()
    {
        CheckStoredMixer();
        yield return Click("BtnContinue");
        yield return Scene("InitialHarbor");
        Check(State.Voyage != null && State.Voyage.Seed == 1, "synthetic rainy voyage loaded");
        yield return Window("rain_cold");
        Check(!playing.Contains("Vessel") && outputs["Rain"].volume > .40f &&
              outputs["Wind"].volume > .28f, "no anchor replay + rain and wind activated");
        ResetWindow();
        yield return Seconds(9);
        Measure("thunder");
        Check(playing.Contains("Thunder") && playing.Contains("Vessel"), "weather thunder and timed hull creak");
    }

    private IEnumerator Start()
    {
        InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
        QualitySettings.vSyncCount = 0;
        mouse = InputSystem.AddDevice<Mouse>();
        keys = InputSystem.AddDevice<Keyboard>();
        Application.targetFrameRate = 60;
        AudioSettings.GetDSPBufferSize(out int frames, out int buffers);
        Debug.Log($"[Audio] START {stage} sampleRate={AudioSettings.outputSampleRate} frames={frames} buffers={buffers}");
        yield return Scene("MainMenu");
        var positions = Loops.ToDictionary(n => n, n => outputs[n].timeSamples);
        yield return Window("menu", .87f);
        Check(Loops.All(n => outputs[n].isPlaying && outputs[n].clip.loadState == AudioDataLoadState.Loaded) &&
              Loops.All(n => outputs[n].timeSamples != positions[n]), "music and four beds advance");
        if (stage == "dry")
        {
            yield return Settings();
            yield return Click("BtnNewGame");
            Find("CaptainInput").GetComponent<InputField>().text = "声场回归";
            yield return Click("BtnConfirm");
            yield return Harbor();
        }
        else if (stage == "dry-reopen") yield return ReopenDry();
        else if (stage == "rain-setup") yield return PrepareRain();
        else if (stage == "rain") yield return Rain();
        else throw new InvalidOperationException("Unknown audio stage");
        Check(errors == 0, "no Unity errors");
        complete = true;
        Debug.Log("[Audio] DONE " + stage);
        Application.Quit(0);
    }
}
