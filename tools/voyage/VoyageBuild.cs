using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using Whalebone.EditorTools;

/// <summary>只允许在专用副本运行，正式可玩包永不包含回放驱动。</summary>
public static class VoyageBuild
{
    /// <summary>核查隔离标记并生成选定的 Windows x64 包。</summary>
    public static void Run()
    {
        var root = Directory.GetParent(Application.dataPath).Parent.FullName;
        if (!File.Exists(Path.Combine(root, ".voyage-lab")))
            throw new InvalidOperationException("缺少独立副本标记");
        bool preview = Environment.GetEnvironmentVariable("WIR_PREVIEW") == "1";
        if (File.Exists("Assets/VoyageProbe.cs") == preview)
            throw new InvalidOperationException("测试驱动与输出模式不匹配");
        string output = Path.Combine(root, preview ? "Preview" : "TestPlayer", "WhalesIslandReef.exe");
        if (File.Exists(output)) throw new IOException("输出目录已占用");
        if (preview)
        {
            // 双档决议前，体验包以独立公司名隔离 PlayerPrefs 与两个历史目录。
            PlayerSettings.companyName = "Whalebone Studio Preview";
            PlayerSettings.productName = "WhalesIslandReef";
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultScreenWidth = 1920;
            PlayerSettings.defaultScreenHeight = 1080;
            PlayerSettings.resizableWindow = true;
        }
        PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone,
            Environment.GetEnvironmentVariable("WIR_BACKEND") == "il2cpp" ?
            ScriptingImplementation.IL2CPP : ScriptingImplementation.Mono2x);
        EditorSceneManager.OpenScene("Assets/Scenes/InitialHarbor.unity");
        HarborArtSmoke.Run();
        var report = BuildPipeline.BuildPlayer(EditorBuildSettings.scenes, output,
            BuildTarget.StandaloneWindows64, BuildOptions.None);
        Debug.Log($"[VoyageBuild] {report.summary.result} error={report.summary.totalErrors} warning={report.summary.totalWarnings}");
        if (report.summary.result != BuildResult.Succeeded || report.summary.totalErrors > 0)
            throw new InvalidOperationException("构建失败");
    }
}
