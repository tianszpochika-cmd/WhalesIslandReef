using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.TestTools.TestRunner.Api;
using UnityEngine;

namespace Whalebone.EditorTools
{
    /// <summary>把测试和打开港口分开，测试不修改场景或生成资源。</summary>
    public static class D1Acceptance
    {
        // 编辑器只提供最低数量提醒。完整验收由 tools/verify_local.py 按类、方法和参数逐一核对。
        private const int MinimumCases = 627;

        /// <summary>只运行 EditMode。通过数不代表实际交互通过。</summary>
        [MenuItem("Tools/Whalebone/运行 EditMode 测试")]
        public static void Run()
        {
            var api = ScriptableObject.CreateInstance<TestRunnerApi>();
            api.RegisterCallbacks(new Callbacks(api));
            api.Execute(new ExecutionSettings(new Filter { testMode = TestMode.EditMode }));
        }

        /// <summary>显式打开港口，允许取消未保存场景的切换。</summary>
        [MenuItem("Tools/Whalebone/打开 InitialHarbor")]
        public static void OpenHarbor()
        {
            if (!EditorApplication.isPlayingOrWillChangePlaymode &&
                EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                EditorSceneManager.OpenScene("Assets/Scenes/InitialHarbor.unity");
        }

        private sealed class Callbacks : ICallbacks
        {
            private readonly TestRunnerApi api;
            internal Callbacks(TestRunnerApi api) => this.api = api;
            public void RunStarted(ITestAdaptor testsToRun) { }
            public void TestStarted(ITestAdaptor test) { }
            public void TestFinished(ITestResultAdaptor result) { }

            public void RunFinished(ITestResultAdaptor result)
            {
                api.UnregisterCallbacks(this);
                Object.DestroyImmediate(api);
                string counts = $"[EditMode] Passed={result.PassCount} Failed={result.FailCount} " +
                                $"Skipped={result.SkipCount} Inconclusive={result.InconclusiveCount}";
                if (result.PassCount < MinimumCases || result.FailCount + result.SkipCount + result.InconclusiveCount != 0)
                    Debug.LogError(counts);
                else
                    Debug.Log(counts);
            }
        }
    }
}
