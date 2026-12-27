using System;
using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.UI;
using Whalebone.Systems.Save;

// A09-03、05 只进入 --profile 测试包。批处理模式下每帧手动调用一次相机，记录帧期间不截图、不写文件。
public sealed partial class VoyageProbe
{
    struct FrameSample
    {
        public string Phase;
        public double Elapsed, Delta, CPU, GPU;
        public int Collections;
        public long Heap;
        public int Renders;
    }

    static readonly FrameSample[] Samples = new FrameSample[65536];
    static readonly FrameTiming[] Timing = new FrameTiming[1];
    static int count, renders;
    static Camera view;
    static void CountRender(ScriptableRenderContext _, Camera camera)
    {
        if (camera == view) renders++;
    }

    static IEnumerator Window(string phase, double seconds, InputField request = null)
    {
        double started = Time.realtimeSinceStartupAsDouble, last = started;
        int firstRender = renders;
        while (last - started < seconds || (request != null && !request.interactable))
        {
            if (count >= Samples.Length || last - started > 28)
                throw new TimeoutException("Timing window overflow");
            FrameTimingManager.CaptureFrameTimings();
            int previous = renders;
            view.Render();
            yield return null;
            double now = Time.realtimeSinceStartupAsDouble;
            bool timed = FrameTimingManager.GetLatestTimings(1, Timing) > 0;
            Samples[count++] = new FrameSample {
                Phase = phase, Elapsed = now, Delta = (now-last)*1000,
                CPU = timed ? Timing[0].cpuFrameTime : 0, GPU = timed ? Timing[0].gpuFrameTime : 0,
                Heap = GC.GetTotalMemory(false), Collections = GC.CollectionCount(0), Renders = renders-previous
            };
            last = now;
        }
        Check(renders > firstRender, "URP frames " + phase);
    }

    static IEnumerator ProfileDeck()
    {
        var tier = int.Parse(Environment.GetEnvironmentVariable("WIR_PROFILE_TIER") ?? "1");
        bool connected = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WIR_GATEWAY_URL"));
        yield return Click("BtnContinue");
        yield return Scene("InitialHarbor");
        var actor = GameState.CrewAgents.Single();
        int turns = actor.Memory.ExportSnapshot().TurnCount;
        Check(actor.Memory.ExportSnapshot().Events.Count == 1, "profile pledge");
        int last = QualitySettings.names.Length - 1;
        QualitySettings.SetQualityLevel(Mathf.RoundToInt(last*tier/2f), true);
        QualitySettings.vSyncCount = 0;
        Application.targetFrameRate = -1;
        view = Camera.main;
        var canvas = FindObjectsByType<Canvas>(FindObjectsSortMode.None)
            .Where(c => c.isRootCanvas && c.renderMode == RenderMode.ScreenSpaceOverlay).ToArray();
        var texture = RenderTexture.GetTemporary(Screen.width, Screen.height, 24);
        view.targetTexture = texture;
        RenderPipelineManager.endCameraRendering += CountRender;
        try
        {
            view.cullingMask = -1;
            foreach (var c in canvas)
            {
                c.renderMode = RenderMode.ScreenSpaceCamera;
                c.worldCamera = view;
                c.planeDistance = view.nearClipPlane + .15f;
            }
            Debug.Log($"[Deck] {Screen.width}x{Screen.height} {QualitySettings.names[QualitySettings.GetQualityLevel()]} "
                      + $"target={Application.targetFrameRate} vSync={QualitySettings.vSyncCount} timings={FrameTimingManager.IsFeatureEnabled()}");
            // 批处理无原生窗口呈现。预热同一 RT 上的实际相机与材质，再按帧测量。
            for (int j = 0; j < 100; j++) { view.Render(); yield return null; }
            yield return Window("deck", 4);
            yield return Press(Key.T);
            // T 时才创建对话画布，必须并入同一渲染目标才能比较打开面板的成本。
            var input = G("CrewInput").GetComponent<InputField>();
            var overlay = input.GetComponentInParent<Canvas>().rootCanvas;
            if (overlay.renderMode == RenderMode.ScreenSpaceOverlay)
            {
                overlay.renderMode = RenderMode.ScreenSpaceCamera;
                overlay.worldCamera = view;
                overlay.planeDistance = view.nearClipPlane + .15f;
                canvas = canvas.Append(overlay).ToArray();
            }
            Check(overlay.worldCamera == view && overlay.renderMode == RenderMode.ScreenSpaceCamera, "dialogue camera");
            Canvas.ForceUpdateCanvases();
            yield return new WaitForSecondsRealtime(1);
            yield return Window("dialogue", 4);
            yield return SendChat("我答应回到港口后送你哪件东西？请只说这件东西的名字。", false);
            yield return Window("reply", 4, input);
            Check(actor.Memory.ExportSnapshot().TurnCount == turns + (connected ? 1 : 0), "profile turn count");
            if (!connected)
                Check(G("CrewResult").GetComponent<Text>().text ==
                    Whalebone.Gameplay.UI.Localization.Get("transport_Offline"), "actual offline response");
            var before = RenderTexture.active;
            RenderTexture.active = texture;
            var photo = new Texture2D(texture.width, texture.height, TextureFormat.RGB24, false);
            photo.ReadPixels(new Rect(0, 0, texture.width, texture.height), 0, 0);
            photo.Apply();
            File.WriteAllBytes(Path.Combine(root, "timing.png"), photo.EncodeToPNG());
            Destroy(photo);
            RenderTexture.active = before;
        }
        finally
        {
            RenderPipelineManager.endCameraRendering -= CountRender;
            view.targetTexture = null;
            foreach (var c in canvas) { c.renderMode = RenderMode.ScreenSpaceOverlay; c.worldCamera = null; }
            RenderTexture.ReleaseTemporary(texture);
        }
        using var file = new StreamWriter(Path.Combine(root, "timing.csv"));
        file.WriteLine("phase,elapsed_s,interval_ms,cpu_ms,gpu_ms,heap_bytes,gc0,urp");
        for (int i=0; i<count; i++)
        {
            var f = Samples[i];
            file.WriteLine(FormattableString.Invariant($"{f.Phase},{f.Elapsed:F6},{f.Delta:F4},{f.CPU:F4},{f.GPU:F4},{f.Heap},{f.Collections},{f.Renders}"));
        }
    }
}
