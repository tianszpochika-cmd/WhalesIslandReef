using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Whalebone.Systems.Navigation;
using static Whalebone.Gameplay.UI.BookStyle;

namespace Whalebone.Gameplay.UI
{
    /// <summary>单次只读显示数据。作业许可、耗时、资源与损伤均由调用方给出。</summary>
    internal sealed class HullView
    {
        internal int Hull, MaxHull, FloodKg, LimitKg, LeakPerSecond, Side, CargoKg, AdriftUnits, WorkSeconds;
        internal float Heel, Distance;
        internal TrialRefit Fitted;
        internal int AutoPump;
        internal bool Sloop, Patched, Breached, Sunk, Anchored, CanPump, CanPatch, CanTow, CanSalvage, Busy;
        internal string Advice, Result, ActionName, Bearing;
    }

    /// <summary>船况与抢险账页，使用外层自适应画布。快捷键、暂停及动作裁决留给宿主。</summary>
    internal sealed class HullPanel
    {
        private static readonly Color Ink = new Color32(11, 35, 43, 255);
        private static readonly Color Sea = new Color32(18, 53, 61, 255);
        private static readonly Color Rule = new Color32(60, 98, 102, 255);
        private static readonly Color Mist = new Color32(185, 213, 211, 255);
        private static readonly Color Mint = new Color32(134, 223, 185, 255);
        private static readonly Color Alert = new Color32(255, 166, 123, 255);
        private static readonly Color PaperTone = new Color32(243, 232, 201, 255);
        private static readonly Color Pen = new Color32(22, 55, 53, 255);
        private static readonly Color Ochre = new Color32(112, 65, 32, 255);
        private static readonly Color Rust = new Color32(143, 48, 29, 255);
        private static readonly Color Mended = new Color32(16, 95, 78, 255);
        private static Color Gold => MenuTheme.Brass;
        private static Color Ivory => MenuTheme.Ivory;
        private static readonly string[] Commands = { "pump", "patch", "tow", "salvage" };
        private static readonly string[] Keys = { "HullPump", "HullPatch", "HullTow", "HullSalvage" };
        private static readonly string[] Chinese = { "排水", "临时堵漏", "请求救援", "打捞" };
        private static readonly string[] English = { "Pump", "Patch leak", "Get a tow", "Salvage" };

        private readonly Func<HullView> read;
        private readonly Action<string> command;
        private readonly Action close;
        private readonly RectTransform root, board, integrityBar, floodBar;
        private readonly HullDiagram diagram;
        private readonly Text title, type, anchor, state, clock, closeTitle, reopening;
        private readonly Text planTitle, side, port, starboard, section, heel, empty;
        private readonly Text integrityLabel, integrity, floodLabel, flood, leakLabel, leak, cargoLabel, cargo;
        private readonly Text driftLabel, drift, distanceLabel, distance, bearingLabel, bearing;
        private readonly Text orders, work, advice, result;
        private readonly Image signal, integrityColor, floodColor, resultRail;
        private readonly Button exit;
        private readonly Button[] buttons = new Button[4];
        private readonly Text[] captions = new Text[4];
        private readonly HullOrderMark[] emblems = new HullOrderMark[4];
        private bool english, dirty = true;
        private int previousHull, previousMax, previousFlood, previousLimit, previousLeak, previousCargo;
        private int previousDrift, previousAngle, previousDistance, previousSeconds;
        private string previousAction;

        internal bool Visible => root && root.gameObject.activeInHierarchy;

        internal HullPanel(Transform parent, Func<HullView> read, Action<string> command, Action close)
        {
            this.read = read;
            this.command = command;
            this.close = close;
            root = Paper(parent, "HullPanel", 0, 0, 0, 0, new Color32(1, 12, 18, 184));
            root.anchorMin = Vector2.zero;
            root.anchorMax = Vector2.one;
            root.offsetMin = root.offsetMax = Vector2.zero;
            root.gameObject.SetActive(false);
            board = Paper(root, "HullLedger", 0, 0, 1580, 944, Ink);
            Paper(board, "BrassTrim", 0, 470, 1580, 4, Gold);
            Element(board, "HullRose", -693, 391, 91, 91).gameObject.AddComponent<CompassRose>().raycastTarget = false;
            title = Print(board, "HullTitle", "", -349, 404, 561, 73, 41, Ivory);
            type = Print(board, "HullType", "", -499, 347, 262, 46, 25, Gold);
            anchor = Print(board, "HullAnchor", "", -190, 347, 318, 46, 24, Mist);
            signal = Paper(board, "HullStateTab", 108, 402, 278, 60, Sea).GetComponent<Image>();
            state = Center(signal.transform, "HullState", 0, 0, 260, 56, 26, Mint);
            clock = Center(board, "HullClock", 388, 402, 259, 58, 24, Gold);
            reopening = Center(board, "HullHint", 244, 345, 559, 47, 22, Mist);
            exit = Key(board, "HullClose", 645, 389, 192, 68, RequestClose);
            closeTitle = Center(exit.transform, "Label", 0, 0, 184, 60, 25, Ivory);
            Paper(board, "Rule", 0, 307, 1484, 2, Rule);

            var page = Paper(board, "HullSheet", -447, -70, 590, 724, PaperTone);
            diagram = Element(page, "HullDiagram", 0, 0, 590, 724).gameObject.AddComponent<HullDiagram>();
            diagram.raycastTarget = false;
            planTitle = Print(page, "HullPlanTitle", "", -133, 314, 249, 57, 28, Pen);
            side = Right(page, "HullSide", 130, 314, 255, 53, 24, Ochre);
            port = Center(page, "HullPort", 0, 244, 452, 46, 23, Pen);
            starboard = Center(page, "HullStarboard", 0, -26, 452, 46, 23, Pen);
            section = Print(page, "HullSection", "", -148, -312, 220, 53, 24, Pen);
            heel = Right(page, "HullHeel", 120, -312, 275, 55, 25, Pen);
            empty = Center(page, "HullNoReading", 0, 60, 505, 84, 27, Pen);

            integrityLabel = Print(board, "HullIntegrityCaption", "", 79, 266, 401, 52, 25, Mist);
            integrity = Print(board, "HullIntegrity", "", 79, 206, 401, 70, 37, Ivory);
            floodLabel = Print(board, "HullFloodCaption", "", 537, 266, 406, 52, 25, Mist);
            flood = Print(board, "HullFlood", "", 537, 206, 406, 70, 35, Ivory);
            integrityBar = Bar("HullIntegrityMeter", 79, out integrityColor);
            floodBar = Bar("HullWaterMeter", 537, out floodColor);
            leakLabel = Print(board, "HullLeakCaption", "", -26, 111, 193, 48, 23, Mist);
            leak = Right(board, "HullLeak", 179, 111, 201, 49, 25, Ivory);
            cargoLabel = Print(board, "HullCargoCaption", "", 427, 111, 188, 48, 23, Mist);
            cargo = Right(board, "HullCargo", 636, 111, 208, 49, 25, Ivory);
            Paper(board, "ReadingRule", 306, 185, 2, 184, Rule);

            var adrift = Paper(board, "HullRecovery", 309, 22, 866, 98, Sea);
            driftLabel = Print(adrift, "HullDriftCaption", "", -299, 21, 213, 40, 22, Mist);
            drift = Print(adrift, "HullDrift", "", -299, -20, 213, 47, 25, Ivory);
            distanceLabel = Print(adrift, "HullDistanceCaption", "", -50, 21, 205, 40, 22, Mist);
            distance = Print(adrift, "HullDistance", "", -50, -20, 205, 47, 25, Gold);
            bearingLabel = Print(adrift, "HullBearingCaption", "", 237, 21, 331, 40, 22, Mist);
            bearing = Print(adrift, "HullBearing", "", 237, -20, 331, 47, 25, Gold);
            Paper(adrift, "RuleA", -174, 0, 2, 56, Rule);
            Paper(adrift, "RuleB", 50, 0, 2, 56, Rule);

            orders = Print(board, "HullOrders", "", 5, -65, 258, 56, 27, Gold);
            work = Right(board, "HullWork", 447, -65, 586, 54, 24, Mint);
            for (int i = 0; i < buttons.Length; i++)
            {
                int choice = i;
                var key = Key(board, Keys[i], -22.5f + i * 221, -144, 203, 79, () => Issue(choice));
                var colors = key.colors;
                colors.normalColor = new Color32(23, 88, 85, 255);
                colors.highlightedColor = new Color32(36, 108, 102, 255);
                colors.disabledColor = new Color32(29, 54, 62, 255);
                colors.fadeDuration = .06f;
                key.colors = colors;
                var emblem = Element(key.transform, "Mark", -70, 0, 40, 44).gameObject.AddComponent<HullOrderMark>();
                emblem.raycastTarget = false;
                emblem.Kind = i;
                captions[i] = Center(key.transform, "Label", 23, 0, 144, 54, 24, Ivory);
                buttons[i] = key;
                emblems[i] = emblem;
            }

            var guidance = Paper(board, "HullGuidance", 309, -254, 866, 102, PaperTone);
            Paper(guidance, "Stripe", -429, 0, 8, 102, new Color32(186, 136, 63, 255));
            advice = Print(guidance, "HullAdvice", "", 4, 0, 808, 93, 25, Pen);
            var log = Paper(board, "HullReceipt", 309, -376, 866, 106, Sea);
            resultRail = Paper(log, "Stripe", -429, 0, 8, 106, Rule).GetComponent<Image>();
            result = Print(log, "HullResult", "", 4, 0, 808, 94, 24, Ivory);
        }

        private static Text Center(Transform host, string id, float x, float y, float w, float h, int size, Color color)
            => Print(host, id, "", x, y, w, h, size, color, TextAnchor.MiddleCenter);

        private static Text Right(Transform host, string id, float x, float y, float w, float h, int size, Color color)
            => Print(host, id, "", x, y, w, h, size, color, TextAnchor.MiddleRight);

        private RectTransform Bar(string id, float x, out Image image)
        {
            var track = Paper(board, id, x, 159, 400, 12, Rule);
            var fill = Paper(track, "Level", 0, 0, 400, 12, Mint);
            fill.anchorMin = fill.anchorMax = fill.pivot = new Vector2(0, .5f);
            fill.anchoredPosition = Vector2.zero;
            image = fill.GetComponent<Image>();
            return fill;
        }

        internal void Show()
        {
            if (!root) return;
            root.SetAsLastSibling();
            root.gameObject.SetActive(true);
            dirty = true;
            Refresh();
            if (EventSystem.current) EventSystem.current.SetSelectedGameObject(exit.gameObject);
        }

        internal void Hide()
        {
            if (!root) return;
            var events = EventSystem.current;
            if (events && events.currentSelectedGameObject && events.currentSelectedGameObject.transform.IsChildOf(root))
                events.SetSelectedGameObject(null);
            root.gameObject.SetActive(false);
        }

        private void RequestClose()
        {
            if (!Visible) return;
            if (close != null) close();
            else Hide();
        }

        private static bool Allowed(HullView view, int choice) => view != null && !view.Busy && (choice switch
        {
            0 => view.CanPump,
            1 => view.CanPatch,
            2 => view.CanTow,
            3 => view.CanSalvage,
            _ => false
        });

        private void Issue(int choice)
        {
            if (!Visible || command == null || !buttons[choice].interactable) return;
            if (Allowed(read?.Invoke(), choice)) command(Commands[choice]);
            Refresh();
        }

        private string T(string zh, string en) => english ? en : zh;

        private void Captions()
        {
            title.text = T("船况与抢险", "Hull & damage control");
            clock.text = T("航行时钟继续", "Clock running");
            reopening.text = T("收起后可按 H 重开", "Press H to reopen");
            closeTitle.text = T("收起  Esc", "Close  Esc");
            planTitle.text = T("甲板俯视", "Deck plan");
            port.text = T("左舷", "Port");
            starboard.text = T("右舷", "Starboard");
            section.text = T("积水与横倾", "Water & heel");
            empty.text = T("暂无船体图", "No vessel diagram");
            integrityLabel.text = T("船体耐久", "Hull integrity");
            floodLabel.text = T("舱内积水", "Water aboard");
            leakLabel.text = T("进水速度", "Inflow");
            cargoLabel.text = T("在船货重", "Cargo");
            driftLabel.text = T("最近一批", "Nearest lot");
            distanceLabel.text = T("最近距离", "Nearest");
            bearingLabel.text = T("漂浮物方位", "Bearing to cargo");
            orders.text = T("抢险行动", "Damage control");
            for (int i = 0; i < captions.Length; i++) captions[i].text = english ? English[i] : Chinese[i];
        }

        private static void Fit(Text field, string value, int size, bool multiline = false)
        {
            if (field.text == value) return;
            field.text = value;
            field.fontSize = size;
            while (field.fontSize > 21 && (field.preferredHeight > field.rectTransform.rect.height - 1 ||
                !multiline && field.preferredWidth > field.rectTransform.rect.width - 2))
                field.fontSize--;
        }

        private static float Ratio(int value, int limit) => limit > 0 ? Mathf.Clamp01((float)value / limit) : 0;

        private void SetPermission(HullView v)
        {
            for (int i = 0; i < buttons.Length; i++)
            {
                bool enabled = command != null && Allowed(v, i);
                var button = buttons[i];
                if (!enabled && EventSystem.current && EventSystem.current.currentSelectedGameObject == button.gameObject)
                    EventSystem.current.SetSelectedGameObject(exit.gameObject);
                button.interactable = enabled;
                captions[i].color = enabled ? Ivory : Mist;
                emblems[i].color = enabled ? Gold : new Color32(124, 156, 161, 255);
            }
        }

        private void Empty()
        {
            type.text = anchor.text = integrity.text = flood.text = leak.text = cargo.text = drift.text =
                distance.text = bearing.text = side.text = heel.text = work.text = "—";
            state.text = T("暂无船况", "No vessel data");
            state.color = Mist;
            signal.color = Sea;
            integrityBar.localScale = floodBar.localScale = new Vector3(0, 1, 1);
            diagram.Draw(false, false, 0, 0, 0, false);
            empty.gameObject.SetActive(true);
            port.gameObject.SetActive(false);
            starboard.gameObject.SetActive(false);
            Fit(advice, T("未收到当前船只的状态，请稍后再试。", "No vessel reading. Try again shortly."), 25, true);
            Fit(result, T("按 Esc 收起，按 H 再次查看。", "Press Esc to close and H to check again."), 24, true);
            result.color = Mist;
            resultRail.color = Rule;
            previousMax = -1;
        }

        internal void Refresh()
        {
            if (!Visible) return;
            var bounds = root.rect;
            if (bounds.width > 1 && bounds.height > 1)
            {
                float fit = Mathf.Min(1, Mathf.Min(bounds.width / 1640, bounds.height / 1000));
                if (Mathf.Abs(board.localScale.x - fit) > .0001f) board.localScale = Vector3.one * fit;
            }
            bool en = Localization.IsEnglish;
            bool changed = dirty || english != en;
            bool force = changed || previousMax < 0;
            if (changed) { english = en; Captions(); }
            dirty = false;
            var v = read?.Invoke();
            SetPermission(v);
            if (v == null)
            {
                if (changed || previousMax >= 0) Empty();
                return;
            }

            if (force)
            {
                port.gameObject.SetActive(true);
                starboard.gameObject.SetActive(true);
                empty.gameObject.SetActive(false);
            }
            type.text = v.Sloop ? T("单桅纵帆船", "Sloop") : T("小渔船", "Fishing boat");
            anchor.text = v.Sunk ? T("漂流中", "Adrift") :
                v.Anchored ? T("已抛锚", "Anchored") : T("已起锚", "Anchor raised");
            reopening.text=v.Fitted==TrialRefit.None ? T("收起后可按 H 重开","Press H to reopen") :
                T("已装   ","Fitted   ")+RefitWindow.Label(v.Fitted)+(v.AutoPump>0 ? $"    ·    {v.AutoPump} kg/s" : "");
            leakLabel.text=v.AutoPump>0 ? T("净进水速度","Net inflow") : T("进水速度","Inflow");
            state.text = v.Sunk ? T("船已沉没", "Vessel sunk") :
                v.LeakPerSecond > 0 ? T("持续进水", "Taking on water") :
                v.Breached ? T("破口未封", "Open breach") :
                v.Patched ? T("已临时堵漏", "Patched") :
                v.FloodKg > 0 ? T("舱内有水", "Water aboard") :
                v.Hull < v.MaxHull ? T("船体受损", "Hull damaged") : T("船况良好", "Sound hull");
            clock.text=v.Sunk ? T("等待救援","Awaiting tow") : T("航行时钟继续","Clock running");
            signal.color = v.Sunk ? new Color32(100, 48, 39, 255) : Sea;
            state.color = v.Sunk ? Ivory : v.LeakPerSecond > 0 ? Alert : v.Hull < v.MaxHull ? Gold : Mint;
            if (force || previousHull != v.Hull || previousMax != v.MaxHull)
            {
                Fit(integrity, v.MaxHull > 0 ? $"{v.Hull} / {v.MaxHull}" : "—", 37);
                integrityBar.localScale = new Vector3(Ratio(v.Hull, v.MaxHull), 1, 1);
                previousHull = v.Hull;
                previousMax = v.MaxHull;
            }
            float flooded = Ratio(v.FloodKg, v.LimitKg);
            if (force || previousFlood != v.FloodKg || previousLimit != v.LimitKg)
            {
                Fit(flood, v.LimitKg > 0 ? $"{v.FloodKg} / {v.LimitKg} kg" : "—", 35);
                floodBar.localScale = new Vector3(flooded, 1, 1);
                previousFlood = v.FloodKg;
                previousLimit = v.LimitKg;
            }
            integrityColor.color = v.Sunk || v.LeakPerSecond > 0 ? Alert : Mint;
            floodColor.color = v.Sunk ? Alert : new Color32(96, 181, 211, 255);
            if (force || previousLeak != v.LeakPerSecond)
            {
                Fit(leak, $"{v.LeakPerSecond} kg/s", 25);
                previousLeak = v.LeakPerSecond;
            }
            leak.color = v.LeakPerSecond > 0 ? Alert : Ivory;
            if (force || previousCargo != v.CargoKg)
            {
                Fit(cargo, $"{v.CargoKg} kg", 25);
                previousCargo = v.CargoKg;
            }
            if (force || previousDrift != v.AdriftUnits)
            {
                Fit(drift, T($"{v.AdriftUnits} 件", v.AdriftUnits == 1 ? "1 unit" : $"{v.AdriftUnits} units"), 25);
                previousDrift = v.AdriftUnits;
            }
            int metres = v.Distance < 0 || float.IsNaN(v.Distance) || float.IsInfinity(v.Distance)
                ? -1 : Mathf.RoundToInt(v.Distance * 10);
            if (force || metres != previousDistance)
            {
                Fit(distance, metres >= 0 ? $"{metres * .1f:0.0} m" : "—", 25);
                previousDistance = metres;
            }
            Fit(bearing, metres < 0 || string.IsNullOrWhiteSpace(v.Bearing) ? "—" : v.Bearing, 25);
            int tenths = Mathf.RoundToInt(v.Heel * 10);
            if (force || previousAngle != tenths)
            {
                string direction = tenths < 0 ? port.text : starboard.text;
                Fit(heel, tenths == 0 ? T("平稳  0°", "Level  0°") :
                    $"{direction}  {Mathf.Abs(tenths) * .1f:0.0}°", 25);
                previousAngle = tenths;
            }
            side.text = v.Side == 0 ? (v.Hull == v.MaxHull && v.MaxHull > 0 ? T("两舷完好", "Both sides sound") : T("舷侧未定", "Side unknown")) :
                v.Side < 0 ? (v.Patched ? T("左舷已堵", "Port patched") : T("左舷受损", "Port damage")) :
                (v.Patched ? T("右舷已堵", "Stbd. patched") : T("右舷受损", "Stbd. damage"));
            side.color = v.Side == 0 ? Ochre : v.Patched ? Mended : Rust;
            port.color = v.Side < 0 ? side.color : Pen;
            starboard.color = v.Side > 0 ? side.color : Pen;
            diagram.Draw(true, v.Sloop, v.Side, Mathf.RoundToInt(flooded * 500), tenths, v.Patched);

            if (force || previousAction != v.ActionName || previousSeconds != v.WorkSeconds || !v.Busy)
            {
                string name = string.IsNullOrWhiteSpace(v.ActionName) ? T("作业中", "Working") : v.ActionName;
                string action = !v.Busy ? (v.Sunk ? T("救援将返回登记港", "Tow to home port") : "") :
                    v.WorkSeconds > 0 ? $"{name}   ·   {v.WorkSeconds} {T("秒", "s")}" : name;
                Fit(work, action, 24);
                previousSeconds = v.Busy ? v.WorkSeconds : -1;
                previousAction = v.ActionName;
            }
            work.color = v.Sunk ? Alert : Mint;
            Fit(advice, !string.IsNullOrWhiteSpace(v.Advice) ? v.Advice :
                v.Sunk ? T("可请求救援，也可先收起本页。", "Request a tow or close this page for now.") :
                T("查看船体、积水和漂浮物的位置。", "Check the hull, flooding and drifting cargo."), 25, true);
            bool hasResult = !string.IsNullOrWhiteSpace(v.Result);
            Fit(result, hasResult ? v.Result : T("尚无抢险记录", "No orders logged"), 24, true);
            result.color = hasResult ? Ivory : Mist;
            resultRail.color = hasResult ? Gold : Rule;
        }
    }
}
