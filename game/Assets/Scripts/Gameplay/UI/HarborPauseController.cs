// ============================================================
// HarborPauseController —— InitialHarbor 暂停与返回入口（D1 收尾）
//
// 归属：Gameplay/UI（表现层）
// 职责：
//   1. ESC 打开/关闭暂停面板
//   2. 继续游戏 / 返回主菜单 / 退出游戏
//   3. 为港口场景补齐 EventSystem + InputSystemUIInputModule
//
// 说明：
//   - 船只航行、人物移动属于 D2，不在此类中伪造控制逻辑
//   - 不写 SaveSystem 数据；返回主菜单后由 MainMenuController 负责继续读档
// ============================================================

using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Whalebone.Core;

namespace Whalebone.Gameplay.UI
{
    /// <summary>初始港口场景的 ESC 暂停菜单。</summary>
    public sealed class HarborPauseController : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void InstallSceneBootstrap()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (scene.name != "InitialHarbor")
                return;

            if (FindFirstObjectByType<HarborPauseController>(FindObjectsInactive.Include) != null)
                return;

            if (GameManager.Instance == null) new GameObject("GameManager").AddComponent<GameManager>();
            new GameObject("HarborPauseController").AddComponent<HarborPauseController>();
            Debug.Log("[HarborPause] 场景加载完成，暂停控制器已创建");
        }

        private GameObject _canvasGo;
        private GameObject _panel;
        private GameObject _stale;
        private Button _keepPlaying;
        private Button _resumeButton;
        private HarborCrewPanel _dialogue;
        private HarborVoyage _voyage;
        private bool _paused;
        private bool _sceneChangeRequested;
        private float _previousTimeScale = 1f;

        private void Awake()
        {
            Time.timeScale = 1f;
            EnsureEventSystem();
            BuildCanvas();
            BuildPanel();
            Debug.Log("[HarborPause] 已就绪：ESC 暂停/恢复，菜单可返回主菜单");
        }

        private void Update()
        {
            if (_sceneChangeRequested || !Application.isFocused) return;
            if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
            {
                if (_stale && _stale.activeSelf) { KeepPlaying(); return; }
                if (!_voyage) _voyage = FindFirstObjectByType<HarborVoyage>();
                if (!_paused && _voyage && _voyage.ConsumeEscape()) return;
                if (!_dialogue) _dialogue = FindFirstObjectByType<HarborCrewPanel>();
                if (!_paused && _dialogue && _dialogue.ConsumeEscape()) return;
                TogglePause();
            }
        }

        private void OnDestroy()
        {
            if (_paused)
                Time.timeScale = _previousTimeScale;
        }

        private void TogglePause()
        {
            if (_paused) ResumeGame();
            else PauseGame();
        }

        private void PauseGame()
        {
            _paused = true;
            _previousTimeScale = Time.timeScale;
            Time.timeScale = 0f;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            if (_dialogue && _dialogue.IsOpen) _dialogue.SetPaused(true);
            _panel.SetActive(true);
            Canvas.ForceUpdateCanvases();
            Debug.Log("[HarborPause] 游戏已暂停");

            if (EventSystem.current != null && _resumeButton != null)
                EventSystem.current.SetSelectedGameObject(_resumeButton.gameObject);
        }

        private void ResumeGame()
        {
            _paused = false;
            Time.timeScale = _previousTimeScale <= 0f ? 1f : _previousTimeScale;
            _panel.SetActive(false);
            Debug.Log("[HarborPause] 游戏已恢复");
            if (EventSystem.current != null)
                EventSystem.current.SetSelectedGameObject(null);
            if (_dialogue && _dialogue.IsOpen) _dialogue.SetPaused(false);
        }

        private void ReturnToMainMenu()
        {
            if (_sceneChangeRequested)
                return;

            if (!SaveBeforeLeaving()) return;
            LeaveForMenu();
        }

        private void LeaveForMenu()
        {
            if (_sceneChangeRequested) return;
            _sceneChangeRequested = true;
            Debug.Log("[HarborPause] 返回主菜单按钮被点击");
            if (GameManager.Instance == null || !GameManager.Instance.LoadMainMenu())
            {
                _sceneChangeRequested = false;
                _panel.transform.Find("Title").GetComponent<Text>().text = Localization.Get("load_failed");
                return;
            }
            _paused = false;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            foreach (var button in _panel.GetComponentsInChildren<Button>(true))
                button.interactable = false;

        }

        private bool SaveBeforeLeaving()
        {
            var voyage = FindFirstObjectByType<HarborVoyage>();
            if (voyage == null || Whalebone.Systems.Save.GameState.CurrentPlayer == null ||
                voyage.SaveProgress()) return true;
            ShowLeaveChoice(Whalebone.Systems.Save.SaveSystem.ChangedOnDisk());
            return false;
        }

        private void ShowLeaveChoice(bool newer)
        {
            if (!_stale)
            {
                _stale = new GameObject("StaleSavePanel", typeof(RectTransform), typeof(Image));
                _stale.transform.SetParent(_canvasGo.transform, false);
                Stretch((RectTransform)_stale.transform);
                _stale.GetComponent<Image>().color = new Color(.02f, .055f, .08f, .97f);
                CreateText(_stale, "StaleTitle", Localization.Get("stale_title"), 42, new Vector2(0, 161));
                CreateText(_stale, "StaleExplanation", Localization.Get("stale_explain"), 28, new Vector2(0, 27))
                    .rectTransform.sizeDelta = new Vector2(1100, 134);
                _keepPlaying = CreateButton(_stale, "KeepPlaying", Localization.Get("stale_keep"),
                    new Vector2(-202, -130), KeepPlaying);
                CreateButton(_stale, "DiscardToMenu", Localization.Get("stale_discard"),
                    new Vector2(202, -130), DiscardToMenu);
            }
            _stale.transform.Find("StaleTitle").GetComponent<Text>().text =
                Localization.Get(newer ? "stale_title" : "unsaved_title");
            _stale.transform.Find("StaleExplanation").GetComponent<Text>().text =
                Localization.Get(newer ? "stale_explain" : "unsaved_explain");
            _panel.SetActive(false);
            _stale.SetActive(true);
            EventSystem.current?.SetSelectedGameObject(_keepPlaying.gameObject);
        }

        private void KeepPlaying()
        {
            if (_sceneChangeRequested || !_stale || !_stale.activeSelf) return;
            _stale.SetActive(false);
            _panel.SetActive(true);
            EventSystem.current?.SetSelectedGameObject(_resumeButton.gameObject);
        }

        private void DiscardToMenu()
        {
            if (!_paused || !_stale || !_stale.activeSelf || _sceneChangeRequested) return;
            KeepPlaying();
            // 明确放弃只影响当前窗口。此分支不再尝试写入磁盘。
            LeaveForMenu();
        }

        private void ExitGame()
        {
            if (!SaveBeforeLeaving()) return;
            Time.timeScale = 1f;
#if UNITY_EDITOR
            Debug.Log("[HarborPause] 编辑器中执行退出：停止 Play Mode");
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        private void EnsureEventSystem()
        {
            var eventSystem = FindFirstObjectByType<EventSystem>(FindObjectsInactive.Include);
            if (eventSystem == null)
            {
                var eventSystemGo = new GameObject("EventSystem");
                eventSystem = eventSystemGo.AddComponent<EventSystem>();
            }

            foreach (var other in FindObjectsByType<EventSystem>(
                         FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (other != eventSystem) other.gameObject.SetActive(false);
            }

            eventSystem.gameObject.SetActive(true);
            if (EventSystem.current != eventSystem)
                EventSystem.current = eventSystem;

            var inputModule = eventSystem.GetComponent<InputSystemUIInputModule>();
            if (inputModule == null)
                inputModule = eventSystem.gameObject.AddComponent<InputSystemUIInputModule>();
            inputModule.enabled = true;
            inputModule.AssignDefaultActions();
            foreach (var module in eventSystem.GetComponents<BaseInputModule>())
            {
                if (module != inputModule) module.enabled = false;
            }
            eventSystem.UpdateModules();
        }

        private void BuildCanvas()
        {
            _canvasGo = new GameObject("HarborPauseCanvas", typeof(RectTransform), typeof(Canvas),
                typeof(CanvasScaler), typeof(GraphicRaycaster));
            _canvasGo.transform.SetParent(transform, false);

            var canvas = _canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 100;

            var scaler = _canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 1f;
        }

        private void BuildPanel()
        {
            _panel = new GameObject("PausePanel", typeof(RectTransform), typeof(Image));
            _panel.transform.SetParent(_canvasGo.transform, false);
            Stretch((RectTransform)_panel.transform);

            var panelImage = _panel.GetComponent<Image>();
            panelImage.sprite = UiSprites.White;
            panelImage.color = new Color(0.02f, 0.04f, 0.07f, 0.82f);

            CreateText(_panel, "Title", Localization.Get("paused"), 64, new Vector2(0f, 180f));
            _resumeButton = CreateButton(_panel, "Resume", Localization.Get("resume"), new Vector2(0f, 40f), ResumeGame);
            CreateButton(_panel, "MainMenu", Localization.Get("back_menu"), new Vector2(0f, -50f), ReturnToMainMenu);
            CreateButton(_panel, "Exit", Localization.Get("about_exit"), new Vector2(0f, -140f), ExitGame);

            _panel.SetActive(false);
        }

        private static Button CreateButton(GameObject parent, string name, string label, Vector2 position,
            UnityEngine.Events.UnityAction onClick)
        {
            var buttonGo = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
            buttonGo.transform.SetParent(parent.transform, false);
            var rect = (RectTransform)buttonGo.transform;
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(360f, 64f);
            rect.anchoredPosition = position;

            var image = buttonGo.GetComponent<Image>();
            image.sprite = UiSprites.White;

            var button = buttonGo.GetComponent<Button>();
            button.targetGraphic = image;
            MenuTheme.Apply(button);
            button.onClick.AddListener(onClick);

            var text = CreateText(buttonGo, "Label", label, 28, Vector2.zero);
            Stretch(text.rectTransform);
            return button;
        }

        private static Text CreateText(GameObject parent, string name, string content, int size, Vector2 position)
        {
            var textGo = new GameObject(name, typeof(RectTransform), typeof(Text));
            textGo.transform.SetParent(parent.transform, false);
            var rect = (RectTransform)textGo.transform;
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(1100f, size * 2f);
            rect.anchoredPosition = position;

            var text = textGo.GetComponent<Text>();
            text.font = Fonts.Default;
            text.fontSize = size;
            text.alignment = TextAnchor.MiddleCenter;
            text.color = MenuTheme.Ivory;
            text.text = content;
            text.raycastTarget = false;
            return text;
        }

        private static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }
    }
}
