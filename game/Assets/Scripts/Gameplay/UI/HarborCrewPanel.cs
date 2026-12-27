using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Whalebone.Agent;
using Whalebone.Systems.Crew;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;
using static Whalebone.Gameplay.UI.Localization;

namespace Whalebone.Gameplay.UI
{
    /// <summary>甲板交谈和命令界面。下令前核对人物、在船状态与真实岗位，等待期间可取消或暂停。</summary>
    public sealed class HarborCrewPanel : MonoBehaviour
    {
        private readonly List<Button> orders = new List<Button>();
        private readonly Queue<string> log = new Queue<string>();
        private FishingBoat boat;
        private HarborWalker captain;
        private WeatherClock clock;
        private HarborInstruments hud;
        private CrewConversation conversation;
        private CrewMember helmsman;
        private CrewMember[] roster;
        private int selected;
        private Button nextMember;
        private GameObject panel;
        private Text speaker, journal, pledges, feedback, channel, offered, posting;
        private Image portrait;
        private CompassRose fallback;
        private ScrollRect transcript;
        private InputField input;
        private Button send, promise, takeover, accept;
        private bool retry;
        private float allowCancelAt;
        private int focusFrame = -10;
        private int deliveredFrame = -1, compositionFrame = -10, closedFrame = -1;
        private string lastInput = "";

        internal bool IsOpen => panel && panel.activeSelf;
        internal bool Blocking => IsOpen || Time.frameCount == closedFrame;
        internal bool HasHelmsman => helmsman != null && helmsman.Role == "helmsman" &&
            GameState.CurrentShip != null && GameState.CurrentShip.CrewIds.Contains(helmsman.Id) &&
            GameState.CrewAgents.Contains(helmsman);

        internal CrewMember ConfirmedHelmsman => boat.Helm == HelmSource.Crew && HasHelmsman ? helmsman : null;
        internal Action DutyChanged;

        internal void RefreshRoster()
        {
            if (Blocking) return;
            roster = GameState.CrewAgents.Where(c => GameState.CurrentShip.CrewIds.Contains(c.Id)).ToArray();
            if (roster.Length == 0) return;
            selected = Array.IndexOf(roster, conversation?.Member);
            if (selected >= 0) return;
            selected = 0;
            BeginConversation();
        }

        // 实际交接仍经 CrewOrders。翻页、推荐或模型建议均不自动交舵。
        internal OrderOutcome RequestHelm(CrewMember member)
        {
            if (!captain.Steering || Blocking || conversation == null || conversation.Busy ||
                !roster.Contains(member) || !GameState.CrewAgents.Contains(member) ||
                boat.Helm == HelmSource.Crew && member != ConfirmedHelmsman)
                return OrderOutcome.Unauthorized;
            if (member != conversation.Member)
            {
                selected = Array.IndexOf(roster, member);
                BeginConversation();
                log.Clear();
                if (journal) journal.text = "";
                if (input) input.text = "";
                retry = false;
                lastInput = "";
            }
            return ToggleSupervised();
        }

        internal void RelieveDuty()
        {
            if (boat.Helm != HelmSource.Crew) return;
            helmsman?.RelieveHelm();
            helmsman = null;
            boat.AssignHelm(captain.Steering ? HelmSource.Player : HelmSource.None);
            DutyChanged?.Invoke();
            if (IsOpen) RefreshButtons();
        }

        internal void Bind(HarborWalker player, FishingBoat vessel, WeatherClock weather, HarborInstruments instruments)
        {
            captain = player;
            boat = vessel;
            clock = weather;
            hud = instruments;
            hud.Crew = this;
            var crew = GameState.CrewAgents.Where(c => GameState.CurrentShip != null &&
                GameState.CurrentShip.CrewIds.Contains(c.Id));
            roster = crew.OrderByDescending(c => c.Role == "helmsman").ToArray();
            if (roster.Length == 0) return;
            if (vessel.Helm == HelmSource.Crew && roster[0].Role == "helmsman") helmsman = roster[0];
            BeginConversation();
        }

        private void BeginConversation()
        {
            conversation?.Dispose();
            conversation = new CrewConversation(roster[selected], boat, () => captain && (captain.Mode == "helm" || captain.Mode == "deck"));
        }

        private void NextMember()
        {
            if (!IsOpen || Composing || roster.Length < 2) return;
            selected = (selected + 1) % roster.Length;
            BeginConversation();
            log.Clear();
            journal.text = "";
            input.text = "";
            lastInput = "";
            retry = false;
            if (!conversation.Eligible) { Close(); hud.Notify("crew_changed"); return; }
            PresentMember();
        }

        internal void Open()
        {
            if (IsOpen || Time.timeScale == 0) return;
            if (conversation == null || !conversation.Eligible)
            {
                hud.Notify(conversation == null ? "crew_no_one" : "crew_near");
                return;
            }
            if (!panel) Build();
            panel.SetActive(true);
            PresentMember();
        }

        private void PresentMember()
        {
            nextMember.gameObject.SetActive(roster.Length > 1);
            portrait.sprite = captain.PortraitFor(conversation.Member.Id);
            portrait.enabled = portrait.sprite;
            fallback.enabled = !portrait.enabled;
            speaker.text = IsEnglish && conversation.Member.DisplayName == "老水手" ?
                Get("crew_sailor") : DisplayLine(conversation.Member.DisplayName);
            ((Text)input.placeholder).text = string.Format(Get("crew_say"), speaker.text);
            channel.text = Get(conversation.Available ? "crew_authorized" : "crew_offline");
            feedback.text = Get("crew_ready");
            offered.text = "";
            RefreshPledges();
            RefreshButtons();
            FocusInput();
        }

        private void FocusInput()
        {
            if (!IsOpen || !input.interactable) return;
            EventSystem.current.SetSelectedGameObject(input.gameObject);
            input.ActivateInputField();
        }

        private void Update()
        {
            if (!IsOpen || Time.timeScale <= 0) return;
            if (!conversation.Eligible) { Close(); hud.Notify("crew_changed"); return; }
            if (conversation.Status == ChatTransportStatus.Expired) channel.text = Get("crew_expired");
            if (!Application.isFocused) return;
            if (!string.IsNullOrEmpty(Input.compositionString)) compositionFrame = Time.frameCount;
            var keyboard = Keyboard.current;
            if (keyboard == null || Composing || Time.frameCount <= focusFrame + 1) return;
            if ((keyboard.enterKey.wasPressedThisFrame || keyboard.numpadEnterKey.wasPressedThisFrame) &&
                EventSystem.current.currentSelectedGameObject == input.gameObject)
                Submit();
            if (!keyboard.tabKey.wasPressedThisFrame) return;
            var buttons = panel.GetComponentsInChildren<Selectable>().Where(s => s.IsInteractable()).ToArray();
            if (buttons.Length == 0) return;
            int index = Array.FindIndex(buttons, s => s.gameObject == EventSystem.current.currentSelectedGameObject);
            int next = (index + buttons.Length + (keyboard.shiftKey.isPressed ? -1 : 1)) % buttons.Length;
            EventSystem.current.SetSelectedGameObject(buttons[next].gameObject);
        }

        private bool Composing => !string.IsNullOrEmpty(Input.compositionString) || Time.frameCount <= compositionFrame + 1;

        internal bool ConsumeEscape()
        {
            if (!IsOpen) return false;
            if (Composing) return true;
            if (conversation.Busy)
            {
                conversation.Cancel();
                return false; // 允许上层暂停，恢复后保留草稿。
            }
            if (input.isFocused)
            {
                input.DeactivateInputField();
                EventSystem.current.SetSelectedGameObject(null);
                return true;
            }
            Close();
            return true;
        }

        internal void SetPaused(bool paused)
        {
            var group = panel.GetComponent<CanvasGroup>();
            group.interactable = group.blocksRaycasts = !paused;
            group.alpha = paused ? 0 : 1;
            if (!paused) FocusInput();
        }

        private void OnApplicationFocus(bool focused)
        {
            focusFrame = Time.frameCount;
            if (!focused && IsOpen) { conversation.Cancel(); RefreshButtons(); }
        }

        internal void Close()
        {
            if (!IsOpen) return;
            conversation.Cancel();
            panel.SetActive(false);
            if (EventSystem.current) EventSystem.current.SetSelectedGameObject(null);
            closedFrame = Time.frameCount;
        }

        private void OnDestroy()
        {
            conversation?.Dispose();
            conversation = null;
            if (panel) Destroy(panel);
        }

        private void RefreshPledges()
        {
            var items = conversation.Pledges();
            pledges.text = items.Count == 0 ? Get("crew_empty") : string.Join("\n", items.Select(s => "•  " + DisplayLine(s)));
        }

        private void Pledge()
        {
            if (Composing || !IsOpen || conversation.Busy) return;
            string text = input.text.Trim();
            if (text.Length == 0) { FocusInput(); return; }
            bool added = conversation.Promise(text);
            feedback.text = Get(added ? "crew_saved" : "crew_duplicate");
            if (added) input.text = "";
            RefreshPledges();
            RefreshButtons();
            FocusInput();
        }

        private void Submit()
        {
            if (!IsOpen || deliveredFrame == Time.frameCount || Composing) return;
            deliveredFrame = Time.frameCount;
            if (conversation.Busy)
            {
                if (Time.unscaledTime >= allowCancelAt) conversation.Cancel();
                return;
            }
            string text = input.text.Trim();
            if (text.Length == 0) { FocusInput(); return; }
            allowCancelAt = Time.unscaledTime + .35f;
            _ = SendAsync(text);
        }

        private async Task SendAsync(string text)
        {
            var active = conversation;
            retry = false;
            offered.text = "";
            feedback.text = Get("crew_busy");
            try
            {
                var task = active.Send(text);
                RefreshButtons();
                var reply = await task;
                if (!this || active != conversation || !IsOpen || !active.Eligible) return;
                Append(Get("crew_standing"), text);
                Append(speaker.text, reply.Speech);
                if (active.Status == ChatTransportStatus.Received)
                {
                    input.text = "";
                    float delta = active.AffinityDelta;
                    feedback.text = delta == 0 ? Get("crew_ready") :
                        Get("crew_affinity") + "  " + delta.ToString("+0;-0;0");
                }
                else
                {
                    feedback.text = Get("transport_" + active.Status);
                    retry = active.Available;
                    if (!retry) input.text = "";
                }
                lastInput = text;
            }
            catch (OperationCanceledException)
            {
                if (this && active == conversation && IsOpen) feedback.text = Get("crew_cancelled");
            }
            catch (Exception ex)
            {
                if (!this || active != conversation || !IsOpen) return;
                feedback.text = Get("crew_error");
                Debug.LogWarning("[Crew] " + ex.GetType().Name);
            }
            finally
            {
                if (this && active == conversation && IsOpen)
                {
                    RefreshButtons();
                    if (Time.timeScale > 0 && Application.isFocused && !active.HasProposal) FocusInput();
                }
            }
        }

        private void Append(string name, string text)
        {
            while (log.Count >= 16) log.Dequeue();
            // 不能让一条回复靠换行、方向控制符或超长网格伪装成另一条系统通知。
            log.Enqueue(name + "   " + DisplayLine(text));
            journal.text = string.Join("\n\n", log);
            Canvas.ForceUpdateCanvases();
            transcript.verticalNormalizedPosition = 0;
        }

        private static string DisplayLine(string value)
        {
            int n = Math.Min(value.Length, 384);
            if (n > 0 && char.IsHighSurrogate(value[n - 1])) n--;
            var line = new System.Text.StringBuilder(n + 1);
            for (int i = 0; i < n; i++)
            {
                char c = value[i];
                if (char.IsControl(c) || c == 0x2028 || c == 0x2029 ||
                    char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format)
                    c = ' ';
                line.Append(c);
            }
            if (n < value.Length) line.Append('…');
            return line.ToString();
        }

        private void RefreshButtons()
        {
            string role = conversation.Member.Role;
            posting.text = !IsEnglish ? CrewMember.RoleName(role) : role switch
            {
                "deckhand" => "Deckhand", "helmsman" => "Helmsman", "lookout" => "Lookout",
                "gunner" => "Gunner", "medic" => "Surgeon", "carpenter" => "Carpenter",
                "cook" => "Cook", _ => "Sailor"
            };
            bool ready = !conversation.Busy;
            input.interactable = ready;
            foreach (var order in orders) order.interactable = ready;
            takeover.interactable = ready && captain.Steering;
            Label(takeover).text = Get(boat.Helm == HelmSource.Crew ? "crew_reclaim" : "crew_shift");
            Label(send).text = Get(!ready ? "crew_cancel" : retry && input.text.Trim() == lastInput ?
                "crew_retry" : "crew_send");
            send.interactable = !ready || !string.IsNullOrWhiteSpace(input.text);
            promise.interactable = ready && send.interactable;
            var rejected = CrewOrders.RejectInput(conversation.ProposedAction, conversation.ProposedArgs);
            accept.gameObject.SetActive(ready && conversation.HasProposal && !rejected.HasValue);
            offered.text = !conversation.HasProposal ? "" : rejected.HasValue ? Get("order_" + rejected.Value) :
                Get("crew_pending") + "    " + Describe(conversation.ProposedAction, conversation.ProposedArgs);
        }

        private static string Describe(string action, string[] args)
        {
            string label = action switch
            {
                "steer" or "trim_sail" or "weigh_anchor" or "drop_anchor" or "report" =>
                    Get("crew_action_" + action),
                _ => Get("crew_invalid")
            };
            if (args.Length == 2 && action == "trim_sail") return label + "  " + args[1] + "%";
            if (args.Length == 1 && action == "report") return Get(args[0] == "weather" ? "crew_weather" : "crew_ship");
            if (args.Length == 1 && action == "steer")
            {
                double amount = double.Parse(args[0], System.Globalization.CultureInfo.InvariantCulture);
                if (amount == 0) return Get("crew_mid");
                return Get(amount < 0 ? "crew_port" : "crew_starboard") + " " + Math.Abs(amount).ToString("P0");
            }
            return label;
        }

        internal void ToggleHelm()
        {
            if (conversation == null || !conversation.Eligible || !captain.Steering)
            {
                hud.Notify("crew_depart");
                return;
            }
            var result = ToggleSupervised();
            if (!IsOpen)
            {
                if (result == OrderOutcome.Applied && boat.Helm == HelmSource.Crew) hud.NotifyText(hud.HelmGuide);
                else hud.Notify(result == OrderOutcome.Applied ? "drive" : "order_" + result);
                return;
            }
            ShowResult(Get("crew_hand"), result);
        }

        private OrderOutcome ToggleSupervised()
        {
            OrderOutcome result;
            if (boat.Helm == HelmSource.Crew && helmsman != conversation.Member)
            {
                // 当前交谈对象不是值班者。船长能直接收回操作权，不借用该对象的身份。
                helmsman?.RelieveHelm();
                boat.AssignHelm(HelmSource.Player);
                result = OrderOutcome.Applied;
            }
            else result = conversation.HandOver(boat.Helm != HelmSource.Crew);
            if (result == OrderOutcome.Applied)
            {
                helmsman = boat.Helm == HelmSource.Crew ? conversation.Member : null;
                DutyChanged?.Invoke();
            }
            return result;
        }

        private void ShowResult(string order, OrderOutcome result)
        {
            string fact;
            if (result == OrderOutcome.WeatherReport)
            {
                var w = clock.Current;
                fact = $"{Get(w.Kind.ToString())}    {Get("wind")} {w.WindBearing:000}°   {w.WindSpeed:F1} m/s";
            }
            else if (result == OrderOutcome.ShipReport)
                fact = $"{Get(boat.IsAnchored ? "settled" : "moving")}   {boat.Speed * 1.94384:F1} {Get("kn")}   " +
                    $"{Get("bearing")} {boat.Heading:000}°   {Get("sail")} {boat.Sail * 100:F0}%";
            else fact = Get("order_" + result);
            feedback.text = order + "    ·    " + fact;
            Append(Get("crew_decision"), feedback.text);
            RefreshButtons();
        }

        private void ConfirmOrder()
        {
            if (!conversation.HasProposal || !IsOpen || Composing) return;
            string name = Describe(conversation.ProposedAction, conversation.ProposedArgs);
            ShowResult(name, conversation.Confirm());
        }

        private void OrderButton(string label, float x, float y, float width, string action, params string[] args)
        {
            orders.Add(ButtonAt(label, label, x, y, width, () =>
            {
                if (!conversation.Busy && IsOpen && !Composing)
                    ShowResult(Get(label), conversation.Issue(action, args));
            }));
        }

        private void Build()
        {
            panel = new GameObject("CrewPanel", typeof(RectTransform), typeof(Canvas), typeof(CanvasGroup), typeof(CanvasScaler),
                typeof(GraphicRaycaster));
            var canvas = panel.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 70;
            var scaler = panel.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 1;
            RectTransform mask = Box("CrewBackdrop", 0, 0, 1, 1, new Color(.01f, .025f, .04f, .62f));
            mask.anchorMin = Vector2.zero;
            mask.anchorMax = Vector2.one;
            mask.sizeDelta = Vector2.zero;
            Box("CrewPaper", 0, 0, 1344, 856, new Color32(12, 34, 43, 253));
            Box("Gold", 0, 426, 1344, 4, MenuTheme.Brass);
            Box("Divider", 139, -21, 2, 696, new Color32(62, 82, 80, 255));
            var brass = Box("CrewPortraitFrame", -572, 354, 102, 106, MenuTheme.Brass);
            var matte = Element("CrewMatte", 0, 0, 98, 102, brass);
            matte.gameObject.AddComponent<Image>().color = new Color32(35, 73, 78, 255);
            matte.gameObject.AddComponent<RectMask2D>();
            fallback = Element("CrewMonogram", 0, 0, 72, 72, matte).gameObject.AddComponent<CompassRose>();
            fallback.raycastTarget = false;
            portrait = Element("CrewPortrait", 0, -31, 165, 165, matte).gameObject.AddComponent<Image>();
            portrait.preserveAspect = true;
            portrait.raycastTarget = false;
            speaker = TextAt("CrewSpeaker", "", -398, 375, 206, 64, 37, MenuTheme.Ivory);
            speaker.resizeTextForBestFit = true;
            speaker.resizeTextMinSize = 20;
            speaker.resizeTextMaxSize = 37;
            posting = TextAt("CrewPosting", "", -385, 327, 231, 45, 23, MenuTheme.Brass);
            nextMember = ButtonAt("CrewNext", "crew_next", -211, 352, 146, NextMember);
            channel = TextAt("CrewChannel", "", 4, 352, 234, 92, 22, MenuTheme.Brass);
            channel.alignment = TextAnchor.MiddleCenter;
            TextAt("CrewOrders", Get("crew_orders"), 317, 352, 260, 56, 28, MenuTheme.Brass);
            ButtonAt("CrewClose", "crew_close", 533, 352, 180, Close);
            TextAt("CrewNotes", Get("crew_pledges"), -255, 268, 735, 45, 24, MenuTheme.Brass);
            pledges = Scroll("CrewPledges", -255, 177, 735, 125, 24, out _);
            TextAt("CrewLogHeader", Get("crew_notes"), -255, 69, 735, 42, 24, MenuTheme.Brass);
            journal = Scroll("CrewJournal", -255, -56, 735, 184, 25, out transcript);
            feedback = TextAt("CrewResult", "", -255, -203, 735, 81, 23, MenuTheme.Brass);
            BuildInput();
            send = ButtonAt("CrewSend", "crew_send", -424, -349, 367, Submit);
            promise = ButtonAt("CrewPromise", "crew_remember", -66, -349, 310, Pledge);
            input.onValueChanged.AddListener(_ => { if (conversation != null) RefreshButtons(); });

            OrderButton("crew_weather", 292, 238, 206, "report", "weather");
            OrderButton("crew_ship", 518, 238, 206, "report", "ship");
            OrderButton("crew_raise", 257, 154, 138, "trim_sail", "main", "100");
            OrderButton("crew_half", 405, 154, 138, "trim_sail", "main", "50");
            OrderButton("crew_lower", 553, 154, 138, "trim_sail", "main", "0");
            OrderButton("crew_action_weigh_anchor", 292, 70, 206, "weigh_anchor");
            OrderButton("crew_action_drop_anchor", 518, 70, 206, "drop_anchor");
            takeover = ButtonAt("CrewHelm", "crew_shift", 405, -14, 432, ToggleHelm);
            OrderButton("crew_left", 257, -98, 138, "steer", "-1");
            OrderButton("crew_mid", 405, -98, 138, "steer", "0");
            OrderButton("crew_right", 553, -98, 138, "steer", "1");
            offered = TextAt("CrewProposed", "", 405, -233, 432, 136, 24, MenuTheme.Brass);
            accept = ButtonAt("CrewConfirm", "crew_confirm", 405, -349, 432, ConfirmOrder);
        }

        private void BuildInput()
        {
            var holder = Box("CrewInput", -255, -272, 735, 60, new Color32(33, 64, 74, 255));
            input = holder.gameObject.AddComponent<InputField>();
            input.targetGraphic = holder.GetComponent<Image>();
            input.characterLimit = 160;
            input.lineType = InputField.LineType.SingleLine;
            input.textComponent = TextAt("CrewText", "", 0, 0, 700, 58, 26, MenuTheme.Ivory, holder);
            input.placeholder = TextAt("CrewHint", Get("crew_say"), 0, 0, 700, 58, 26,
                new Color32(157, 180, 179, 255), holder);
        }

        private Text Scroll(string name, float x, float y, float width, float height, int size, out ScrollRect scroll)
        {
            var view = Box(name + "View", x, y, width, height, new Color32(8, 26, 34, 255));
            view.gameObject.AddComponent<RectMask2D>();
            scroll = view.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 28;
            var value = TextAt(name, "", 0, 0, width - 30, height, size, MenuTheme.Ivory, view);
            var rt = value.rectTransform;
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(.5f, 1);
            rt.anchoredPosition = new Vector2(0, -4);
            value.alignment = TextAnchor.UpperLeft;
            value.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            scroll.viewport = view;
            scroll.content = rt;
            return value;
        }

        private Button ButtonAt(string name, string key, float x, float y, float width, UnityEngine.Events.UnityAction click)
        {
            var box = Box(name, x, y, width, 62, Color.white);
            var button = box.gameObject.AddComponent<Button>();
            button.targetGraphic = box.GetComponent<Image>();
            button.onClick.AddListener(click);
            MenuTheme.Apply(button);
            TextAt("Label", Get(key), 0, 0, width - 10, 62, 23, MenuTheme.Ivory, box).alignment = TextAnchor.MiddleCenter;
            return button;
        }

        private static Text Label(Button button) => button.GetComponentInChildren<Text>(true);

        private RectTransform Box(string name, float x, float y, float width, float height, Color color)
        {
            var rt = Element(name, x, y, width, height, panel.transform);
            rt.gameObject.AddComponent<Image>().color = color;
            return rt;
        }

        private Text TextAt(string name, string value, float x, float y, float width, float height, int size,
            Color color, Transform parent = null)
        {
            var rt = Element(name, x, y, width, height, parent ? parent : panel.transform);
            var label = rt.gameObject.AddComponent<Text>();
            label.font = Fonts.Default;
            label.fontSize = size;
            label.color = color;
            label.alignment = TextAnchor.MiddleLeft;
            label.supportRichText = false;
            label.raycastTarget = false;
            label.text = value;
            return label;
        }

        private static RectTransform Element(string name, float x, float y, float width, float height, Transform parent)
        {
            var obj = new GameObject(name, typeof(RectTransform));
            var rt = (RectTransform)obj.transform;
            rt.SetParent(parent, false);
            rt.anchoredPosition = new Vector2(x, y);
            rt.sizeDelta = new Vector2(width, height);
            return rt;
        }
    }
}
