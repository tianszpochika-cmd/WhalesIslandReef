using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Whalebone.EditorTools
{
    /// <summary>设置由 ProjectSettings 管理。启动诊断不得写入资产或切换存档目录。</summary>
    [InitializeOnLoad]
    public static class WhaleboneProjectSetup
    {
        static WhaleboneProjectSetup() => EditorApplication.delayCall += RunOnce;

        /// <summary>只读检查工程身份、输入配置和渲染管线。</summary>
        [MenuItem("Tools/Whalebone/检查工程配置")]
        public static void RunOnce()
        {
            if (PlayerSettings.companyName != "Whalebone Studio" ||
                PlayerSettings.productName != "WhalesIslandReef")
                Debug.LogWarning("[WhaleboneSetup] 工程标识不匹配，请先核对历史存档路径。");

            if (GraphicsSettings.defaultRenderPipeline == null)
                Debug.LogWarning("[WhaleboneSetup] 未配置默认渲染管线。");
#if !ENABLE_INPUT_SYSTEM
            Debug.LogWarning("[WhaleboneSetup] 未启用新版 Input System。");
#endif
            Debug.Log($"[WhaleboneSetup] {PlayerSettings.companyName}/{PlayerSettings.productName} " +
                      $"target={EditorUserBuildSettings.activeBuildTarget}, pipeline={GraphicsSettings.defaultRenderPipeline}");
        }
    }
}
