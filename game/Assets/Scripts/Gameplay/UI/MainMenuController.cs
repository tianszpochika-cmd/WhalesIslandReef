// ============================================================
// MainMenuController —— 主菜单控制中台（P1A）
//
// 归属：Gameplay/UI（表现层，见 DEVELOPMENT_STANDARDS §1）
// 职责：
//   1. 主菜单四项：新游戏 / 继续 / 设置 / 关于
//   2. 新游戏面板（船长名 InputField + 确认 → SaveSystem.NewGame）
//   3. 继续：HasSave() → Load() 成功切场景；无存档置灰 + 提示
//   4. 设置面板：音量×3 Slider / 画质 Dropdown / 语言 Dropdown（即时生效）
//   5. 关于面板：版本/开发/合规 + 退出
//   6. 所有文案走 Localization（语言切换即时刷新当前 UI）
//
// 说明：
//   - 只调用 SaveSystem 公开接口，不实现不修改（P0 契约）
//   - UGUI 由代码动态构建（场景文件保持最小，纯代码可复现）
//   - 面板文字全部注册到 _localized 列表，语言切换时统一刷新
// ============================================================

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Whalebone.Core;
using Whalebone.Systems.Save;
using Whalebone.Systems.Navigation;

namespace Whalebone.Gameplay.UI
{
    /// <summary>
    /// 挂载于 MainMenu 场景的 Bootstrap 空物体。运行后动态构建 UGUI。
    /// </summary>
    public class MainMenuController : MonoBehaviour
    {
        // ---- 自动挂载：每次进入 MainMenu 场景都创建控制器 ----
        // RuntimeInitializeOnLoadMethod(AfterSceneLoad) 只适合首次启动；
        // 从 InitialHarbor 返回 MainMenu 时必须监听 sceneLoaded，否则场景切换成功但 UI 不会重建。
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void InstallSceneBootstrap()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (scene.name != "MainMenu")
                return;

            if (FindFirstObjectByType<MainMenuController>(FindObjectsInactive.Include) != null)
                return;

            // 确保 GameManager 存在（P0 单例）
            if (GameManager.Instance == null)
                new GameObject("GameManager").AddComponent<GameManager>();

            var host = new GameObject("MainMenuController");
            host.AddComponent<MainMenuController>();
            Debug.Log("[MainMenu] 场景加载完成，主菜单控制器已重新创建");
        }

        // ---- 面板根（代码创建）----
        private GameObject _rootCanvas;
        private GameObject _mainMenuPanel;
        private GameObject _newGamePanel;
        private GameObject _settingsPanel;
        private GameObject _aboutPanel;

        // ---- 控件缓存 ----
        private InputField _captainInput;
        private Button _continueBtn;
        private Button _newButton;
        private GameObject _overwrite;
        private Text _overwriteText;
        private Button _keepButton;
        private SavePreview _preview;
        private bool _submitting;
        private bool _windowFocused = true;
        private bool _suspended;
        private int _resumeAfter;
        private int _lastClickFrame = -100;
        private GameObject _returnFocus;
        private Text _continueHintText;
        private Text _newGameErrorText;
        private Dropdown _langDropdown;

        // ---- 本地化注册表：所有随语言刷新的控件 ----
        private readonly List<LocalizedText> _localized = new List<LocalizedText>();
        private readonly List<LocalizedDropdown> _localizedDropdowns = new List<LocalizedDropdown>();
        private bool _refreshingTexts;   // 防递归标志

        private struct LocalizedText { public Text Text; public string Key; }
        private struct LocalizedDropdown { public Dropdown Dropdown; public string[] Keys; }

        private void Awake()
        {
            EnsureMainMenuCamera();
            BuildCanvas();
            BuildMainMenu();
            BuildNewGamePanel();
            BuildOverwrite();
            BuildMigration();
            BuildSettingsPanel();
            BuildAboutPanel();

            SettingsStore.ApplyAll();   // 启动应用持久化设置
            RefreshAllTexts();          // 初始语言应用
            RefreshContinueState();
            SelectDefault();
            Debug.Log("[MainMenu] UI 初始化完成：主菜单已显示");
        }

        /// <summary>
        /// 主菜单使用 ScreenSpaceOverlay，不依赖相机；这里补一台只负责清屏的相机，
        /// 避免 Unity Game 视图显示 “No cameras rendering” 造成“切换卡住”的误判。
        /// </summary>
        private void EnsureMainMenuCamera()
        {
            if (FindFirstObjectByType<Camera>(FindObjectsInactive.Include) != null)
                return;

            var cameraGo = new GameObject("MainMenuCamera");
            cameraGo.transform.SetParent(transform, false);
            var camera = cameraGo.AddComponent<Camera>();
            if (!FindFirstObjectByType<AudioListener>()) cameraGo.AddComponent<AudioListener>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.025f, 0.055f, 0.09f, 1f);
            camera.cullingMask = 0;
            camera.depth = -100f;
            camera.tag = "MainCamera";
        }

        // ============================================================
        // Canvas 骨架
        // ============================================================
        private void BuildCanvas()
        {
            _rootCanvas = new GameObject("MainMenuCanvas");
            _rootCanvas.transform.SetParent(transform, false);
            var canvas = _rootCanvas.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = _rootCanvas.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 1f;
            _rootCanvas.AddComponent<GraphicRaycaster>();

            // 不再 DestroyImmediate 旧 EventSystem：Play Mode 下销毁旧对象可能让
            // EventSystem.current 暂时指向失效实例，表现为 UI 能显示但 Button 不收点击。
            var es = FindFirstObjectByType<UnityEngine.EventSystems.EventSystem>(FindObjectsInactive.Include);
            if (es == null)
            {
                var esGo = new GameObject("EventSystem");
                esGo.transform.SetParent(transform, false);
                es = esGo.AddComponent<UnityEngine.EventSystems.EventSystem>();
            }

            // 主菜单是运行时创建的，不能让其他场景/残留对象继续竞争当前 EventSystem。
            foreach (var other in FindObjectsByType<UnityEngine.EventSystems.EventSystem>(
                         FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (other != es) other.gameObject.SetActive(false);
            }

            es.gameObject.SetActive(true);
            if (UnityEngine.EventSystems.EventSystem.current != es)
                UnityEngine.EventSystems.EventSystem.current = es;
            es.sendNavigationEvents = true;

            // 保证场景中始终只有一个启用的 UI 输入模块；保留旧模块对象可避免
            // Unity 在当前帧仍持有已销毁模块的引用。
            var inputModule = es.GetComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>();
            if (inputModule == null)
                inputModule = es.gameObject.AddComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>();
            inputModule.enabled = true;

            foreach (var module in es.GetComponents<UnityEngine.EventSystems.BaseInputModule>())
            {
                if (module != inputModule) module.enabled = false;
            }

            // 明确重置运行时模块的默认 Point/LeftClick/Submit 动作，避免复用到
            // 没有有效动作引用的旧实例（动态 AddComponent 不会替我们修复旧实例）。
            inputModule.AssignDefaultActions();
            es.UpdateModules();
            Debug.Log("[MainMenu] EventSystem 已就绪：" + es.gameObject.name + " / " +
                      inputModule.GetType().Name + " / actions=Default");
        }

        private static RectTransform CreateFullRect(GameObject parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent.transform, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            return rt;
        }

        /// <summary>
        /// 创建锚点居中、显式 sizeDelta 的子 RectTransform（小 UI 用；勿用 CreateFullRect）。
        /// 修复 P1A CreateMenuButton 误用 CreateFullRect 导致按钮被拉伸到全屏、相互重叠的问题（2026-08-08 统筹修复）。
        /// </summary>
        private static RectTransform CreateAnchoredRect(GameObject parent, string name, Vector2 size, Vector2 pos)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent.transform, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = size;
            rt.anchoredPosition = pos;
            return rt;
        }

        // ============================================================
        // 主菜单（标题 + 4 按钮）
        // ============================================================
        private void BuildMainMenu()
        {
            _mainMenuPanel = CreateFullRect(_rootCanvas, "MainMenu").gameObject;

            var title = CreateLocalizedText(_mainMenuPanel, "Title", "title", 82, new Vector2(0, 280));
            title.color = MenuTheme.Ivory;
            title.rectTransform.sizeDelta = new Vector2(1000, 164);
            var sea = CreateText(_mainMenuPanel, "Era", "C A R I B B E A N    /    1 6 7 5", 23, new Vector2(0, 184));
            sea.color = MenuTheme.Brass;
            var rose = new GameObject("Compass", typeof(RectTransform), typeof(CompassRose));
            rose.transform.SetParent(_mainMenuPanel.transform, false);
            rose.GetComponent<CompassRose>().raycastTarget = false;
            ((RectTransform)rose.transform).anchoredPosition = new Vector2(0, 410);
            ((RectTransform)rose.transform).sizeDelta = new Vector2(108, 108);

            CreateMenuButton(_mainMenuPanel, "BtnNewGame", "menu_new_game", new Vector2(0, 80), () => OpenPanel(_newGamePanel));
            CreateMenuButton(_mainMenuPanel, "BtnContinue", "menu_continue", new Vector2(0, 0), () => TryContinue());
            CreateMenuButton(_mainMenuPanel, "BtnSettings", "menu_settings", new Vector2(0, -80), () => OpenPanel(_settingsPanel));
            CreateMenuButton(_mainMenuPanel, "BtnAbout", "menu_about", new Vector2(0, -160), () => OpenPanel(_aboutPanel));

            _continueHintText = CreateText(_mainMenuPanel, "ContinueHint", "", 26, new Vector2(0, -316));
            _continueHintText.color = MenuTheme.Brass;
            _continueHintText.rectTransform.sizeDelta = new Vector2(1110, 200);
            _continueHintText.supportRichText = false;
        }

        private void CreateMenuButton(GameObject parent, string name, string textKey, Vector2 pos, UnityEngine.Events.UnityAction onClick)
        {
            var rt = CreateAnchoredRect(parent, name, new Vector2(448, 68), pos);

            var img = rt.gameObject.AddComponent<Image>();
            img.sprite = UiSprites.White;

            var btn = rt.gameObject.AddComponent<Button>();
            btn.targetGraphic = img;
            MenuTheme.Apply(btn);
            btn.onClick.AddListener(onClick);

            if (name == "BtnNewGame") _newButton = btn;
            if (name == "BtnContinue") _continueBtn = btn;

            // 按钮文字（本地化注册）
            var label = CreateText(rt.gameObject, "Label", "", 32, Vector2.zero);
            label.rectTransform.anchorMin = Vector2.zero;
            label.rectTransform.anchorMax = Vector2.one;
            label.rectTransform.offsetMin = Vector2.zero;
            label.rectTransform.offsetMax = Vector2.zero;
            label.alignment = TextAnchor.MiddleCenter;
            _localized.Add(new LocalizedText { Text = label, Key = textKey });
        }

        // ============================================================
        // 新游戏面板
        // ============================================================
        private void BuildNewGamePanel()
        {
            _newGamePanel = CreatePanel("NewGamePanel");

            CreateLocalizedText(_newGamePanel, "Title", "newgame_title", 48, new Vector2(0, 150));

            // 船长名输入
            CreateLocalizedText(_newGamePanel, "NameLabel", "newgame_captain_name", 26, new Vector2(-280, 70));
            var inputGo = new GameObject("CaptainInput", typeof(RectTransform), typeof(Image), typeof(InputField));
            inputGo.transform.SetParent(_newGamePanel.transform, false);
            var inputRt = (RectTransform)inputGo.transform;
            inputRt.anchoredPosition = new Vector2(96, 70);
            inputRt.sizeDelta = new Vector2(460, 48);
            inputGo.GetComponent<Image>().sprite = UiSprites.White;
            inputGo.GetComponent<Image>().color = new Color(0.12f, 0.18f, 0.24f, 0.95f);
            _captainInput = inputGo.GetComponent<InputField>();

            var textArea = new GameObject("TextArea", typeof(RectTransform));
            textArea.transform.SetParent(inputGo.transform, false);
            var taRt = (RectTransform)textArea.transform;
            taRt.anchorMin = Vector2.zero; taRt.anchorMax = Vector2.one;
            taRt.offsetMin = new Vector2(10, 0); taRt.offsetMax = new Vector2(-10, 0);

            var inputText = textArea.AddComponent<Text>();
            inputText.font = Fonts.Default;
            inputText.fontSize = 26;
            inputText.color = Color.white;
            inputText.alignment = TextAnchor.MiddleLeft;
            inputText.raycastTarget = false;
            inputText.supportRichText = false;
            _captainInput.characterLimit = 32;
            _captainInput.textComponent = inputText;

            var placeholder = new GameObject("Placeholder", typeof(RectTransform));
            placeholder.transform.SetParent(textArea.transform, false);
            var phRt = (RectTransform)placeholder.transform;
            phRt.anchorMin = Vector2.zero; phRt.anchorMax = Vector2.one;
            var phText = placeholder.AddComponent<Text>();
            phRt.offsetMin = phRt.offsetMax = Vector2.zero;
            phText.font = Fonts.Default;
            phText.fontSize = 26;
            phText.alignment = TextAnchor.MiddleLeft;
            phText.color = new Color(0.7f, 0.7f, 0.7f, 0.8f);
            phText.raycastTarget = false;
            _captainInput.placeholder = phText;
            _captainInput.textComponent.text = "";
            _localized.Add(new LocalizedText { Text = phText, Key = "newgame_placeholder_name" });

            _newGameErrorText = CreateText(_newGamePanel, "ErrorText", "", 26, new Vector2(0, -30));
            _newGameErrorText.rectTransform.sizeDelta = new Vector2(1120, 132);
            _newGameErrorText.fontSize = 24;
            _newGameErrorText.supportRichText = false;
            _newGameErrorText.color = MenuTheme.Brass;
            CreateLocalizedButton(_newGamePanel, "BtnConfirm", "newgame_confirm", new Vector2(-164, -142), PrepareNew);
            CreateLocalizedButton(_newGamePanel, "BtnCancel", "newgame_cancel", new Vector2(164, -142), () => ClosePanel(_newGamePanel));
        }

        private GameObject _migration;
        private Text _migrationSummary;
        private Text _migrationError;
        private Button _migrationCancel;
        private Button _migrationConfirm;

        private void BuildMigration()
        {
            _migration = CreatePanel("MigrationPanel");
            CreateLocalizedText(_migration, "Title", "migration_title", 44, new Vector2(0, 225));
            _migrationSummary = CreateText(_migration, "MigrationSummary", "", 28, new Vector2(0, 69));
            _migrationSummary.rectTransform.sizeDelta = new Vector2(1120, 202);
            _migrationSummary.supportRichText = false;
            _migrationError = CreateText(_migration, "MigrationError", "", 23, new Vector2(0, -95));
            _migrationError.rectTransform.sizeDelta = new Vector2(1120, 108);
            _migrationError.color = MenuTheme.Brass;
            _migrationError.supportRichText = false;
            _migrationCancel = CreateLocalizedButton(_migration, "MigrationCancel", "migration_cancel",
                new Vector2(-192, -218), CancelMigration);
            _migrationConfirm = CreateLocalizedButton(_migration, "MigrationConfirm", "migration_confirm",
                new Vector2(192, -218), ConfirmMigration);
            _migrationConfirm.GetComponent<RectTransform>().sizeDelta = new Vector2(336, 64);
            _migrationCancel.GetComponent<RectTransform>().sizeDelta = new Vector2(336, 64);
        }

        private void OfferMigration(SavePreview preview)
        {
            _preview = preview;
            _lastClickFrame = Time.frameCount;
            _migrationConfirm.interactable = true;
            _migrationSummary.text = string.Format(Localization.Get("migration_summary"),
                preview.Captain, preview.Version);
            _migrationError.text = "";
            OpenPanel(_migration);
            EventSystem.current.SetSelectedGameObject(_migrationCancel.gameObject);
        }

        private void CancelMigration()
        {
            if (_submitting || _suspended || !_migration.activeSelf) return;
            HidePanel(_migration);
            _returnFocus = _continueBtn.gameObject;
            ClosePanel(_migration);
        }

        private void MigrationFailure(string key, bool changed = false)
        {
            _submitting = false;
            _migrationConfirm.interactable = !changed;
            _migrationError.text = Localization.Get(key);
            EventSystem.current.SetSelectedGameObject(_migrationCancel.gameObject);
        }

        private void ConfirmMigration()
        {
            if (_suspended || _submitting || !_migration.activeSelf || !_migrationConfirm.interactable ||
                Time.frameCount == _lastClickFrame || GameManager.Instance.IsLoading) return;
            _lastClickFrame = Time.frameCount;
            if (!GameManager.Instance.CanEnterHarbor)
            {
                MigrationFailure("load_failed");
                return;
            }
            _submitting = true;
            var result = SaveSystem.UpgradeAndLoad(_preview);
            if (!result.Succeeded)
            {
                bool changed = result.Status == SaveMigrationStatus.Changed ||
                    result.Status == SaveMigrationStatus.Blocked;
                MigrationFailure(changed ? "save_changed" : result.Status == SaveMigrationStatus.BackupFailed
                    ? "migration_backup_failed" : "migration_failed", changed);
                return;
            }
            HidePanel(_migration);
            ShowPanel(_mainMenuPanel);
            RefreshContinueState();
            EnterHarbor();
        }


        private void BuildOverwrite()
        {
            _overwrite = CreatePanel("OverwritePanel");
            CreateLocalizedText(_overwrite, "Title", "overwrite_title", 48, new Vector2(0, 185));
            _overwriteText = CreateText(_overwrite, "Summary", "", 28, new Vector2(0, 25));
            _overwriteText.supportRichText = false;
            _overwriteText.rectTransform.sizeDelta = new Vector2(1100, 210);
            _keepButton = CreateLocalizedButton(_overwrite, "Keep", "keep_save", new Vector2(-164, -142), CancelOverwrite);
            CreateLocalizedButton(_overwrite, "Replace", "overwrite", new Vector2(164, -142), () => SubmitNew(_preview.Revision));
        }

        private void PrepareNew()
        {
            if (_suspended || _submitting || !_newGamePanel.activeSelf || GameManager.Instance.IsLoading) return;
            _preview = SaveSystem.Preview();
            if (_preview.Status == SaveStatus.Ready)
            {
                _lastClickFrame = Time.frameCount;
                var site = IslandChart.Find(_preview.Location);
                string location = site == null ? Localization.Get("sea") : HarborChart.SiteName(site);
                _overwriteText.text = string.Format(Localization.Get("overwrite_body"),
                    _preview.Captain, location, _preview.PlaySeconds / 60);
                if (_preview.RequiresUpgrade) _overwriteText.text += "\n" + Localization.Get("migration_replace");
                HidePanel(_newGamePanel);
                ShowPanel(_overwrite);
                EventSystem.current.SetSelectedGameObject(_keepButton.gameObject);
            }
            else if (_preview.Status == SaveStatus.Missing || _preview.Status == SaveStatus.Empty)
                SubmitNew(null);
            else
                _newGameErrorText.text = RecoveryHint("save_" + _preview.Status);
        }

        private void CancelOverwrite()
        {
            if (_submitting) return;
            HidePanel(_overwrite);
            ShowPanel(_newGamePanel);
            EventSystem.current.SetSelectedGameObject(_captainInput.gameObject);
        }

        private void SubmitNew(string revision)
        {
            if (_suspended || _submitting || GameManager.Instance.IsLoading || Time.frameCount == _lastClickFrame) return;
            if (revision == null ? !_newGamePanel.activeSelf : !_overwrite.activeSelf) return;
            if (!GameManager.Instance.CanEnterHarbor)
            {
                CancelOverwrite();
                _newGameErrorText.text = Localization.Get("load_failed");
                return;
            }
            _lastClickFrame = Time.frameCount;
            _submitting = true;
            var name = _captainInput.text.Trim();
            if (name.Length == 0) name = Localization.Get("default_captain");
            try
            {
                SaveSystem.NewGame(new NewGameParams
                {
                    CaptainName = name, ShipTypeId = "small_fishing", ConfirmedRevision = revision,
                    ConfirmedLegacy = revision != null && _preview.RequiresUpgrade ? _preview : null
                });
            }
            catch (System.Exception ex)
            {
                Debug.LogWarning("[MainMenu] " + ex.GetType().Name);
                _submitting = false;
                CancelOverwrite();
                _newGameErrorText.text = RecoveryHint(SaveSystem.Preview().Revision == revision ?
                    "save_failed" : "save_changed");
                return;
            }
            HidePanel(_overwrite);
            ClosePanel(_newGamePanel);
            EnterHarbor();
        }

        // ============================================================
        // 设置面板
        // ============================================================
        private void BuildSettingsPanel()
        {
            _settingsPanel = CreatePanel("SettingsPanel");

            CreateLocalizedText(_settingsPanel, "Title", "settings_title", 48, new Vector2(0, 220));

            CreateSliderRow(_settingsPanel, "settings_volume_master", SettingsStore.MasterVolume, 110f, v => { SettingsStore.MasterVolume = v; AudioListener.volume = v; });
            CreateSliderRow(_settingsPanel, "settings_volume_music", SettingsStore.MusicVolume, 40f, v => SettingsStore.MusicVolume = v);
            CreateSliderRow(_settingsPanel, "settings_volume_sfx", SettingsStore.SfxVolume, -30f, v => SettingsStore.SfxVolume = v);

            // 画质
            CreateLocalizedText(_settingsPanel, "QualityLabel", "settings_quality", 26, new Vector2(-330, -100));
            var qualityDropdown = CreateDropdown(_settingsPanel, new Vector2(0, -100), new[] { "quality_low", "quality_medium", "quality_high" });
            qualityDropdown.Dropdown.SetValueWithoutNotify(SettingsStore.QualityLevel);
            qualityDropdown.Dropdown.onValueChanged.AddListener(v =>
            {
                SettingsStore.QualityLevel = v;
                SettingsStore.ApplyAll();
            });

            // 语言
            CreateLocalizedText(_settingsPanel, "LangLabel", "settings_language", 26, new Vector2(-330, -170));
            _langDropdown = CreateDropdown(_settingsPanel, new Vector2(0, -170), new[] { "lang_zh", "lang_en" }).Dropdown;
            _langDropdown.SetValueWithoutNotify(SettingsStore.Lang == "en" ? 1 : 0);
            _langDropdown.onValueChanged.AddListener(v =>
            {
                SettingsStore.Lang = v == 1 ? "en" : "zh";
                RefreshAllTexts();
                RefreshContinueState();
            });

            // 键位说明（只读）
            CreateLocalizedText(_settingsPanel, "ControlsTitle", "settings_controls", 28, new Vector2(0, -240));
            CreateLocalizedText(_settingsPanel, "ControlsBody", "controls_text", 22, new Vector2(0, -310));

            CreateLocalizedButton(_settingsPanel, "BtnClose", "btn_back", new Vector2(0, -430), () => ClosePanel(_settingsPanel));
        }

        private void CreateSliderRow(GameObject parent, string labelKey, float initial, float y,
                                     UnityEngine.Events.UnityAction<float> onChanged)
        {
            CreateLocalizedText(parent, labelKey + "_Label", labelKey, 26, new Vector2(-360, y));

            var sliderGo = new GameObject(labelKey + "_Slider", typeof(RectTransform), typeof(Slider));
            sliderGo.transform.SetParent(parent.transform, false);
            var srt = (RectTransform)sliderGo.transform;
            srt.anchoredPosition = new Vector2(60, y);
            srt.sizeDelta = new Vector2(460, 24);

            var slider = sliderGo.GetComponent<Slider>();
            slider.minValue = 0f; slider.maxValue = 1f;
            slider.value = initial;

            var bg = new GameObject("Background", typeof(RectTransform), typeof(Image));
            bg.transform.SetParent(sliderGo.transform, false);
            var bgRt = (RectTransform)bg.transform;
            bgRt.anchorMin = new Vector2(0, 0.25f); bgRt.anchorMax = new Vector2(1, 0.75f);
            bgRt.sizeDelta = Vector2.zero;
            bg.GetComponent<Image>().sprite = UiSprites.White;
            bg.GetComponent<Image>().color = new Color(0.12f, 0.18f, 0.24f, 0.8f);

            var fill = new GameObject("Fill", typeof(RectTransform), typeof(Image));
            fill.transform.SetParent(sliderGo.transform, false);
            var fRt = (RectTransform)fill.transform;
            fRt.anchorMin = Vector2.zero; fRt.anchorMax = Vector2.one;
            fRt.offsetMin = new Vector2(0, 4); fRt.offsetMax = new Vector2(0, -4);
            fill.GetComponent<Image>().sprite = UiSprites.White;
            fill.GetComponent<Image>().color = new Color(0.3f, 0.55f, 0.75f, 0.9f);
            slider.fillRect = fRt;
            slider.targetGraphic = bg.GetComponent<Image>();
            slider.onValueChanged.AddListener(onChanged);
        }

        private LocalizedDropdown CreateDropdown(GameObject parent, Vector2 pos, string[] optionKeys)
        {
            var go = DefaultControls.CreateDropdown(new DefaultControls.Resources
            {
                standard = UiSprites.White, background = UiSprites.White, mask = UiSprites.White,
                checkmark = UiSprites.White
            });
            go.transform.SetParent(parent.transform, false);
            var rt = (RectTransform)go.transform;
            rt.anchoredPosition = pos;
            rt.sizeDelta = new Vector2(350, 52);
            go.GetComponent<Image>().sprite = UiSprites.White;
            go.GetComponent<Image>().color = new Color(0.12f, 0.18f, 0.24f, 0.95f);

            var dropdown = go.GetComponent<Dropdown>();

            dropdown.options.Clear();
            foreach (string key in optionKeys) dropdown.options.Add(new Dropdown.OptionData(Localization.Get(key)));
            foreach (var t in go.GetComponentsInChildren<Text>(true))
            {
                t.font = Fonts.Default;
                t.fontSize = 24;
                t.color = t == dropdown.captionText ? MenuTheme.Ivory : Color.black;
            }
            dropdown.template.sizeDelta = new Vector2(0, 156);
            var content = dropdown.itemText.transform.parent.GetComponent<RectTransform>();
            content.sizeDelta = new Vector2(0, 49);
            ((RectTransform)content.parent).sizeDelta = new Vector2(0, 52);
            var marker = go.transform.Find("Arrow").GetComponent<Image>();
            marker.sprite = UiSprites.White;
            marker.color = MenuTheme.Brass;
            marker.rectTransform.sizeDelta = new Vector2(11, 11);
            marker.rectTransform.localRotation = Quaternion.Euler(0, 0, 45);
            dropdown.RefreshShownValue();

            var result = new LocalizedDropdown { Dropdown = dropdown, Keys = optionKeys };
            _localizedDropdowns.Add(result);
            return result;
        }

        // ============================================================
        // 关于面板
        // ============================================================
        private void BuildAboutPanel()
        {
            _aboutPanel = CreatePanel("AboutPanel");

            CreateLocalizedText(_aboutPanel, "Title", "about_title", 48, new Vector2(0, 200));
            CreateLocalizedText(_aboutPanel, "Version", "about_version", 28, new Vector2(0, 90));
            CreateLocalizedText(_aboutPanel, "Dev", "about_dev", 28, new Vector2(0, 30));
            CreateLocalizedText(_aboutPanel, "Compliance", "about_compliance", 22, new Vector2(0, -110));

            CreateLocalizedButton(_aboutPanel, "BtnExit", "about_exit", new Vector2(0, -300), () =>
            {
#if UNITY_EDITOR
                UnityEditor.EditorApplication.isPlaying = false;
#else
                Application.Quit();
#endif
            });

            CreateLocalizedButton(_aboutPanel, "BtnClose", "btn_back", new Vector2(0, -380), () => ClosePanel(_aboutPanel));
        }

        // ============================================================
        // 通用工具
        // ============================================================
        private GameObject CreatePanel(string name)
        {
            var go = CreateFullRect(_rootCanvas, name).gameObject;
            var img = go.AddComponent<Image>();
            img.sprite = UiSprites.White;
            img.color = new Color(0.05f, 0.09f, 0.13f, 0.97f);
            img.raycastTarget = false;
            go.SetActive(false);   // 初始隐藏，由控制器开关
            return go;
        }

        private void OpenPanel(GameObject panel)
        {
            // 修复 P1A 单 SetActive(false) 在 Canvas 嵌套下失效导致双面板显示（2026-08-08 统筹）
            // 改用 CanvasGroup.alpha + blocksRaycasts 双保险（Unity 6 推荐方式，alpha 0 立即隐藏内容）
            if (_suspended || _submitting || !_mainMenuPanel.activeSelf) return;
            _returnFocus = EventSystem.current.currentSelectedGameObject;
            _newGameErrorText.text = "";
            HidePanel(_mainMenuPanel);
            HidePanel(_newGamePanel);
            HidePanel(_settingsPanel);
            HidePanel(_aboutPanel);
            ShowPanel(panel);
            EventSystem.current.SetSelectedGameObject(panel == _aboutPanel ?
                panel.transform.Find("BtnClose").gameObject : panel.GetComponentInChildren<Selectable>().gameObject);
            // 强制 Canvas 立即重绘（避免下一帧才生效）
            Canvas.ForceUpdateCanvases();
        }

        private static void HidePanel(GameObject panel)
        {
            if (panel == null) return;
            var cg = GetOrAddCanvasGroup(panel);
            cg.alpha = 0f;
            cg.interactable = false;
            cg.blocksRaycasts = false;
            panel.SetActive(false);
        }

        private static void ShowPanel(GameObject panel)
        {
            if (panel == null) return;
            var cg = GetOrAddCanvasGroup(panel);
            cg.alpha = 1f;
            cg.interactable = true;
            cg.blocksRaycasts = true;
            panel.SetActive(true);
        }

        private static CanvasGroup GetOrAddCanvasGroup(GameObject panel)
        {
            var cg = panel.GetComponent<CanvasGroup>();
            if (cg == null) cg = panel.AddComponent<CanvasGroup>();
            return cg;
        }

        private void ClosePanel(GameObject panel)
        {
            panel.SetActive(false);
            ShowPanel(_mainMenuPanel);
            if (panel == _settingsPanel) PlayerPrefs.Save();
            RefreshContinueState();
            if (_returnFocus && _returnFocus.activeInHierarchy &&
                _returnFocus.TryGetComponent<Selectable>(out var item) && item.IsInteractable())
                EventSystem.current.SetSelectedGameObject(_returnFocus);
            else SelectDefault();
            Canvas.ForceUpdateCanvases();
        }

        private Text CreateText(GameObject parent, string name, string content, int size, Vector2 pos)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent.transform, false);
            var rt = (RectTransform)go.transform;
            rt.anchoredPosition = pos;
            rt.sizeDelta = new Vector2(900, size * 2);
            var text = go.GetComponent<Text>();
            text.font = Fonts.Default;
            text.fontSize = size;
            text.alignment = TextAnchor.MiddleCenter;
            text.color = MenuTheme.Ivory;
            text.text = content;
            // 文本只负责显示，不能覆盖按钮/输入框的 GraphicRaycaster 命中区域。
            text.raycastTarget = false;
            return text;
        }

        private Text CreateLocalizedText(GameObject parent, string name, string key, int size, Vector2 pos)
        {
            var text = CreateText(parent, name, "", size, pos);
            _localized.Add(new LocalizedText { Text = text, Key = key });
            return text;
        }

        private Button CreateLocalizedButton(GameObject parent, string name, string labelKey, Vector2 pos, UnityEngine.Events.UnityAction onClick)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent.transform, false);
            var rt = (RectTransform)go.transform;
            rt.anchoredPosition = pos;
            rt.sizeDelta = new Vector2(280, 64);
            var img = go.GetComponent<Image>();
            img.sprite = UiSprites.White;

            var btn = go.GetComponent<Button>();
            btn.targetGraphic = img;
            MenuTheme.Apply(btn);
            btn.onClick.AddListener(onClick);

            var label = CreateText(go, "Label", "", 26, Vector2.zero);
            label.rectTransform.anchorMin = Vector2.zero;
            label.rectTransform.anchorMax = Vector2.one;
            label.rectTransform.offsetMin = Vector2.zero;
            label.rectTransform.offsetMax = Vector2.zero;
            label.alignment = TextAnchor.MiddleCenter;
            _localized.Add(new LocalizedText { Text = label, Key = labelKey });
            return btn;
        }

        // ============================================================
        // 继续按钮逻辑（SaveSystem 调用，P0 契约）
        // ============================================================
        private void SelectDefault()
        {
            EventSystem.current.SetSelectedGameObject((_continueBtn.interactable ? _continueBtn :
                _newButton.interactable ? _newButton : _mainMenuPanel.transform.Find("BtnSettings").GetComponent<Button>()).gameObject);
        }

        // 失焦期间先阻断事件系统，再等待重新聚焦时残留的按键释放。
        // 直接恢复上次选中的 Replace 会让 Alt+Tab 后的 Enter 意外覆盖原档。
        private void OnApplicationFocus(bool focused)
        {
            _windowFocused = focused;
            if (!_rootCanvas) return;
            if (!focused)
            {
                _suspended = true;
                var group = GetOrAddCanvasGroup(_rootCanvas);
                group.interactable = group.blocksRaycasts = false;
                if (EventSystem.current) EventSystem.current.SetSelectedGameObject(null);
            }
            else if (_suspended) _resumeAfter = Time.frameCount + 1;
        }

        private void RestoreAfterFocus(Keyboard keys)
        {
            var mouse = Mouse.current;
            var pad = Gamepad.current;
            if ((keys != null && (keys.enterKey.isPressed || keys.numpadEnterKey.isPressed ||
                    keys.spaceKey.isPressed || keys.escapeKey.isPressed || keys.tabKey.isPressed))
                || (mouse != null && mouse.leftButton.isPressed)
                || (pad != null && (pad.buttonSouth.isPressed || pad.buttonEast.isPressed)))
            {
                _resumeAfter = Time.frameCount + 1;
                return;
            }
            if (Time.frameCount <= _resumeAfter || !EventSystem.current) return;
            _suspended = false;
            var group = GetOrAddCanvasGroup(_rootCanvas);
            group.interactable = group.blocksRaycasts = true;
            if (_migration.activeSelf)
            {
                if (!_preview.SameSource(SaveSystem.Preview())) MigrationFailure("save_changed", true);
                else EventSystem.current.SetSelectedGameObject(_migrationCancel.gameObject);
            }
            else if (_overwrite.activeSelf)
            {
                if (!_preview.SameSource(SaveSystem.Preview()))
                {
                    CancelOverwrite();
                    _newGameErrorText.text = RecoveryHint("save_changed");
                }
                else EventSystem.current.SetSelectedGameObject(_keepButton.gameObject);
            }
            else if (_mainMenuPanel.activeSelf)
            {
                RefreshContinueState();
                SelectDefault();
            }
            else if (_newGamePanel.activeSelf)
                EventSystem.current.SetSelectedGameObject(_captainInput.gameObject);
            else
            {
                var panel = _settingsPanel.activeSelf ? _settingsPanel : _aboutPanel;
                EventSystem.current.SetSelectedGameObject(panel.transform.Find("BtnClose").gameObject);
            }
        }

        private void Update()
        {
            var keys = Keyboard.current;
            if (_submitting || !_windowFocused || !Application.isFocused) return;
            if (_suspended) { RestoreAfterFocus(keys); return; }
            if (keys == null) return;
            foreach (var item in _localizedDropdowns)
                if (item.Dropdown.GetComponentInChildren<Toggle>() != null) return;
            if (keys.escapeKey.wasPressedThisFrame && string.IsNullOrEmpty(Input.compositionString))
            {
                if (_migration.activeSelf) CancelMigration();
                else if (_overwrite.activeSelf) CancelOverwrite();
                else if (_newGamePanel.activeSelf) ClosePanel(_newGamePanel);
                else if (_settingsPanel.activeSelf) ClosePanel(_settingsPanel);
                else if (_aboutPanel.activeSelf) ClosePanel(_aboutPanel);
            }
            if (!keys.tabKey.wasPressedThisFrame) return;
            var choices = new List<Selectable>();
            foreach (var item in _rootCanvas.GetComponentsInChildren<Selectable>())
                if (item.isActiveAndEnabled && item.IsInteractable()) choices.Add(item);
            if (choices.Count == 0) return;
            var current = EventSystem.current.currentSelectedGameObject;
            int index = choices.FindIndex(c => c.gameObject == current);
            int next = (index + choices.Count + (keys.shiftKey.isPressed ? -1 : 1)) % choices.Count;
            EventSystem.current.SetSelectedGameObject(choices[next].gameObject);
        }

        private void TryContinue()
        {
            if (_suspended || _submitting || !_mainMenuPanel.activeSelf || GameManager.Instance.IsLoading) return;
            var preview = SaveSystem.Preview();
            if (preview.RequiresUpgrade)
            {
                OfferMigration(preview);
                return;
            }
            _submitting = true;
            if (GameManager.Instance.CanEnterHarbor && SaveSystem.LoadCurrent(preview)) EnterHarbor();
            else
            {
                _submitting = false;
                RefreshContinueState();
                if (_continueBtn.interactable) _continueHintText.text = RecoveryHint("load_failed");
                // 档案在菜单显示后变坏，原焦点可能已经不可点击。
                SelectDefault();
            }
        }

        private void EnterHarbor()
        {
            if (GameManager.Instance.LoadInitialHarbor())
            {
                _continueHintText.text = Localization.Get("loading");
                var group = GetOrAddCanvasGroup(_mainMenuPanel);
                group.interactable = group.blocksRaycasts = false;
                return;
            }
            _submitting = false;
            _continueHintText.text = Localization.Get("load_failed");
            SelectDefault();
        }

        private static string RecoveryHint(string key) =>
            Localization.Get(key) + "\n" + Localization.Get("save_folder") + "  " + Application.persistentDataPath;

        private void RefreshContinueState()
        {
            var preview = SaveSystem.Preview();
            var status = preview.Status;
            _continueBtn.interactable = status == SaveStatus.Ready;
            _newButton.interactable = _continueBtn.interactable ||
                status == SaveStatus.Missing || status == SaveStatus.Empty;
            string key = "save_" + status;
            if (preview.RequiresUpgrade)
                _continueHintText.text = string.Format(Localization.Get("migration_hint"), preview.Version);
            else if (preview.WillAddProvisions)
                _continueHintText.text = Localization.Get("stores_backup");
            else if (status == SaveStatus.LegacyReadOnly && preview.ConflictingIslandId != null)
                _continueHintText.text = Localization.Get("migration_NewShoreline") + "\n" +
                    HarborChart.SiteName(IslandChart.Find(preview.ConflictingIslandId)) +
                    $"   X {preview.ConflictingBoatX:F1}    Z {preview.ConflictingBoatZ:F1}";
            else if (status == SaveStatus.LegacyReadOnly)
                _continueHintText.text = preview.Captain + "   ·   v" + preview.Version + "\n" +
                    RecoveryHint(key) + "\n" + Localization.Get("migration_" + preview.MigrationIssue);
            else
                _continueHintText.text = _newButton.interactable ? Localization.Get(key) : RecoveryHint(key);
        }

        // ============================================================
        // 本地化刷新（语言切换即时生效）
        // ============================================================
        private void RefreshAllTexts()
        {
            if (_refreshingTexts) return;   // 防递归（Dropdown 回调互触）
            _refreshingTexts = true;
            try
            {
                foreach (var lt in _localized)
                    if (lt.Text != null) lt.Text.text = Localization.Get(lt.Key);

                foreach (var ld in _localizedDropdowns)
                {
                    if (ld.Dropdown == null) continue;
                    ld.Dropdown.options.Clear();
                    foreach (var key in ld.Keys)
                        ld.Dropdown.options.Add(new Dropdown.OptionData(Localization.Get(key)));
                    ld.Dropdown.RefreshShownValue();
                }

                // 语言变化时重置语言下拉自身高亮（避免选中项残留英文）
                if (_langDropdown != null)
                    _langDropdown.SetValueWithoutNotify(SettingsStore.Lang == "en" ? 1 : 0);
            }
            finally
            {
                _refreshingTexts = false;
            }
        }
    }

    /// <summary>内置字体（UGUI 兼容，避免 TMP 资源依赖）。</summary>
    internal static class Fonts
    {
        private static Font _default;
        public static Font Default
        {
            get
            {
                if (_default == null)
                {
                    // 优先加载 Noto Sans CJK（中文字形；位于 Assets/Resources/Fonts/，统筹修复 2026-08-08）
                    _default = Resources.Load<Font>("Fonts/ph_font_noto_sans_cjk_sc");
                    if (_default == null)
                        _default = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"); // 兜底（无中文字形）
                }
                return _default;
            }
        }
    }

    /// <summary>UI Image 默认白底 sprite（修复 P1A 漏 sprite bug：Unity Image 不设 sprite 就不渲染）。</summary>
    internal static class UiSprites
    {
        private static Sprite _white;
        public static Sprite White
        {
            get
            {
                if (_white == null)
                {
                    var tex = Texture2D.whiteTexture;
                    _white = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f));
                    _white.name = "Whalebone_WhiteSprite";
                }
                return _white;
            }
        }
    }
}
