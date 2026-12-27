using UnityEngine;
using UnityEngine.SceneManagement;

namespace Whalebone.Core
{
    /// <summary>游戏全局状态（供其他系统查询）。</summary>
    public enum GameState
    {
        MainMenu,   // 主菜单
        NewGame,    // 创建新游戏流程中
        InGame      // 游戏中（航行/港口）
    }

    /// <summary>
    /// 全局单例状态机。挂载于"GameManager"常驻对象（DontDestroyOnLoad）。
    /// </summary>
    public class GameManager : MonoBehaviour
    {
        public static GameManager Instance { get; private set; }

        /// <summary>当前游戏状态，默认主菜单。</summary>
        public GameState State { get; private set; } = GameState.MainMenu;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            DontDestroyOnLoad(gameObject);
            if (SceneManager.GetActiveScene().name == "InitialHarbor") State = GameState.InGame;
        }

        /// <summary>切换期间拒绝重复请求，只有目标场景加载成功才发布状态。</summary>
        public bool IsLoading { get; private set; }

        private void OnEnable()
        {
            if (Instance == this) SceneManager.sceneLoaded += OnLoaded;
        }

        private void OnDisable()
        {
            SceneManager.sceneLoaded -= OnLoaded;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void OnLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode != LoadSceneMode.Single) return;
            IsLoading = false;
            if (scene.name == "MainMenu") State = GameState.MainMenu;
            else if (scene.name == "InitialHarbor") State = GameState.InGame;
            Time.timeScale = 1f;
        }

        /// <summary>返回主菜单，加载失败时保留当前操作上下文。</summary>
        public bool LoadMainMenu() => RequestScene("MainMenu");

        /// <summary>进入初始港口，返回值表示是否成功发起切换。</summary>
        public bool LoadInitialHarbor() => RequestScene("InitialHarbor");

        /// <summary>创建或载入快照前先检查目标。发起切换时仍须再次检查。</summary>
        public bool CanEnterHarbor => !IsLoading && IsIncluded("InitialHarbor");

        private static bool IsIncluded(string name) =>
            SceneUtility.GetBuildIndexByScenePath("Assets/Scenes/" + name + ".unity") >= 0;

        /// <summary>船坞提交后按新船重建场景，旧船的值更、交易和输入绑定不能复用。</summary>
        public bool ReloadHarbor() => SceneManager.GetActiveScene().name == "InitialHarbor" &&
            RequestScene("InitialHarbor", true);

        private bool RequestScene(string name, bool replace = false)
        {
            if (IsLoading || !replace && SceneManager.GetActiveScene().name == name) return false;
            if (!IsIncluded(name))
                return false;
            IsLoading = true;
            try
            {
                if (SceneManager.LoadSceneAsync(name, LoadSceneMode.Single) != null) return true;
            }
            catch (System.Exception e)
            {
                Debug.LogWarning($"[GameManager] {name} 加载失败，{e.Message}");
            }
            IsLoading = false;
            return false;
        }
    }
}
