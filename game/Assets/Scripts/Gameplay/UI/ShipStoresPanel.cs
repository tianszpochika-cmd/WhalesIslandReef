using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Whalebone.Systems.Survival;
using Whalebone.Systems.Crew;
using static Whalebone.Gameplay.UI.SupplyText;
using static Whalebone.Gameplay.UI.BookStyle;

namespace Whalebone.Gameplay.UI
{
    /// <summary>船上补给与营地共用的双语账页。可用性来自同一份只读预览，提交时仍需再次裁决。</summary>
    internal sealed class ShipStoresPanel : UIPanel
    {
        private static Color Ivory => MenuTheme.Ivory;
        private static Color Gold => MenuTheme.Brass;
        private static readonly Color Muted = new Color32(181, 205, 202, 255);
        private static readonly Color Rule = new Color32(65, 98, 100, 255);
        private static readonly Color Mint = new Color32(133, 215, 184, 255);
        private static readonly Color Alert = new Color32(255, 172, 128, 255);
        private static readonly Color Pen = new Color32(27, 52, 51, 255);
        private static readonly Color Bronze = new Color32(115, 74, 32, 255);

        private static readonly SupplyAction[] Choices =
        {
            SupplyAction.Water, SupplyAction.Fruit, SupplyAction.Wood,
            SupplyAction.Fish, SupplyAction.Craft, SupplyAction.Light,
            SupplyAction.Cook, SupplyAction.Torch, SupplyAction.Extinguish
        };

        private sealed class Line
        {
            internal Text Amount, Detail;
            internal Image Meter;
        }

        private readonly Line[] goods = new Line[5];
        private readonly Button[] actions = new Button[Choices.Length];
        private readonly Text[] reasons = new Text[Choices.Length];
        private readonly Text[] legends = new Text[Choices.Length];
        private RectTransform board;
        private Text place, crew, notice, sources, renew, guide, fire, condition, tools;
        private Button leave, restKey;
        private Text restCaption, restState, rationCaption;
        private RationPage meals;
        private GameObject provisions;
        private Button rationTab;
        private Func<RationSummary> readMeals;

        internal static ShipStoresPanel Create(Action<SupplyAction> apply, Action close, Action toggleRest, Func<RationSummary> reader)
        {
            var obj = new GameObject("ShipStores", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler),
                typeof(GraphicRaycaster));
            var canvas = obj.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 77;
            var scaler = obj.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1780, 1080);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            var view = obj.AddComponent<ShipStoresPanel>();
            view.readMeals = reader;
            view.Build(apply, close, toggleRest);
            return view;
        }

        private void Build(Action<SupplyAction> apply, Action close, Action toggleRest)
        {
            var shade = Paper(transform, "Backdrop", 0, 0, 0, 0, new Color32(0, 11, 17, 183));
            shade.anchorMin = Vector2.zero;
            shade.anchorMax = Vector2.one;
            board = Paper(transform, "Ledger", 0, 0, 1570, 922, new Color32(11, 34, 42, 255));
            Paper(board, "Brass", 0, 459, 1570, 4, Gold);
            Element(board, "Rose", -698, 383, 83, 83).gameObject.AddComponent<CompassRose>().raycastTarget = false;
            Print(board, "StoresTitle", T("补给与营火","Stores & camp"), -418, 402, 396, 73, 39, Ivory);
            rationTab=Key(board,"RationTab",-92,384,204,62,ToggleMeals);
            rationCaption=Print(rationTab.transform,"Label",T("配给记录","Meal log"),0,0,194,54,24,Ivory,TextAnchor.MiddleCenter);
            place = Print(board, "StoresLocation", "", -410, 348, 420, 46, 24, Gold);
            crew = Print(board, "StoresCrew", "", 284, 384, 486, 65, 28, Ivory, TextAnchor.MiddleRight);
            leave = Key(board, "StoresClose", 640, 384, 188, 64, close);
            Print(leave.transform, "Label", T("收起  B","Close  B"), 0, 0, 180, 59, 25, Ivory, TextAnchor.MiddleCenter);
            Paper(board, "Line", 0, 305, 1478, 2, Rule);

            Print(board, "Inventory", T("船舱存量","On board"), -544, 253, 380, 62, 30, Gold);
            Print(board, "Timing", T("剩余时间","Time left"), -225, 253, 193, 46, 23, Muted, TextAnchor.MiddleRight);
            AddLine(0, "Water", T("淡水","Water"), StoresGlyph.Kind.Water);
            AddLine(1, "Food", T("口粮","Rations"), StoresGlyph.Kind.Ration);
            AddLine(2, "Fruit", T("野果","Fruit"), StoresGlyph.Kind.Fruit);
            AddLine(3, "Fish", T("鲜鱼","Fish"), StoresGlyph.Kind.Fish);
            AddLine(4, "Wood", T("柴火","Wood"), StoresGlyph.Kind.Wood);
            Paper(board, "FootRule", -431, -229, 605, 2, Rule);
            condition = Print(board, "StoresCondition", "", -424, -289, 625, 106, 24, Mint);
            tools = Print(board, "StoresTools", "", -424, -383, 625, 90, 23, Muted);
            restKey = Key(board,"CampRest",-609,-381,247,83,toggleRest);
            restCaption = Print(restKey.transform,"RestLabel","",0,0,235,74,25,Ivory,TextAnchor.MiddleCenter);
            restState = Print(board,"RestState","",-291,-382,355,94,22,Muted);

            var page = Paper(board, "FieldBook", 345, -66, 790, 702, new Color32(243, 232, 201, 255));
            provisions=page.gameObject;
            Print(page, "Tasks", T("补给行动","Provisioning"), -163, 295, 390, 68, 31, Pen);
            renew = Print(page, "StoresRefresh", "", 183, 295, 360, 58, 22, Bronze, TextAnchor.MiddleRight);
            sources = Print(page, "StoresSources", "", 0, 236, 725, 63, 24, Bronze);
            for (int i = 0; i < Choices.Length; i++)
            {
                SupplyAction action = Choices[i];
                var b = Key(page, "Supply" + action, (i % 3 - 1) * 246, 138 - i / 3 * 120, 232, 105, () => apply(action));
                var colors = b.colors;
                colors.normalColor = new Color32(21, 83, 83, 255);
                colors.disabledColor = new Color32(223, 212, 180, 255);
                colors.fadeDuration = .04f;
                b.colors = colors;
                legends[i] = Print(b.transform, "Name", Name(action), 0, 19, 220, 49, 26, Ivory, TextAnchor.MiddleCenter);
                reasons[i] = Print(b.transform, "Reason", "", 0, -21, 222, 46, 22, Gold, TextAnchor.MiddleCenter);
                actions[i] = b;
            }
            fire = Print(page, "StoresFire", "", 0, -202, 727, 64, 24, Pen);
            Paper(page, "Ink", 0, -247, 728, 2, new Color32(179, 154, 109, 255));
            guide = Print(page, "StoresGuide", "", 0, -297, 728, 88, 23, Bronze);
            meals=new RationPage(board,RefreshMeals);
            notice = Print(board, "SupplyResult", "", -412, -289, 647, 104, 24, Mint);
        }

        private void AddLine(int i, string id, string text, StoresGlyph.Kind kind)
        {
            int y = 174 - 89 * i;
            var icon = Element(board, "Ink" + id, -708, y - 5, 52, 52).gameObject.AddComponent<StoresGlyph>();
            icon.Symbol = kind;
            icon.raycastTarget = false;
            Print(board, id + "Title", text, -570, y+7, 192, 52, 26, Ivory);
            var amount = Print(board, "Stores" + id, "", -426, y+7, 146, 51, 26, Ivory);
            var detail = Print(board, id + "Timing", "", -258, y+7, 267, 51, 23, Muted, TextAnchor.MiddleRight);
            var bar = Paper(board, id + "Gauge", -396, y-24, 539, 6, Rule);
            var mark = Paper(bar, "Fill", 0, 0, 539, 6, Mint);
            mark.pivot = mark.anchorMin = mark.anchorMax = new Vector2(0, .5f);
            mark.anchoredPosition = Vector2.zero;
            goods[i] = new Line { Amount = amount, Detail = detail, Meter = mark.GetComponent<Image>() };
        }

        protected override void OnShow() => EventSystem.current?.SetSelectedGameObject(leave.gameObject);

        internal bool ShowingMeals => meals.Visible;

        private void ToggleMeals()
        {
            if (!IsVisible) return;
            if (meals.Visible) ReturnToStores();
            else
            {
                provisions.SetActive(false);
                rationCaption.text=T("补给行动","Actions");
                meals.Show(readMeals());
            }
            if (EventSystem.current) EventSystem.current.SetSelectedGameObject(rationTab.gameObject);
        }

        internal void RefreshMeals()
        {
            if (IsVisible && meals.Visible) meals.Show(readMeals());
        }

        internal void ReturnToStores()
        {
            meals.Close();
            provisions.SetActive(true);
            rationCaption.text=T("配给记录","Meal log");
            if (EventSystem.current) EventSystem.current.SetSelectedGameObject(rationTab.gameObject);
        }

        protected override void OnHide()
        {
            if (meals!=null && meals.Visible) ReturnToStores();
            if (EventSystem.current) EventSystem.current.SetSelectedGameObject(null);
        }

        internal void Present(SupplyView v, string location, long tick, string feedback, bool failed, CampRestView rest)
        {
            place.text = location;
            tools.enabled = rest == null;
            restKey.gameObject.SetActive(rest != null);
            restState.enabled = rest != null;
            if (rest != null)
            {
                restKey.interactable = rest.CanBegin || rest.Active;
                restCaption.text = rest.Active ? T("中止休息","End rest") : T("围火休息","Rest by fire");
                restState.text = rest.Active ? T("正在休息   ","Resting   ")+Countdown(rest.EndTick,tick) :
                    CampText.Message(rest.Reason,rest);
            }
            if (v == null)
            {
                foreach (var b in actions) b.interactable = false;
                foreach (var line in goods)
                {
                    line.Amount.text = "—";
                    line.Detail.text = "";
                    line.Meter.enabled = false;
                }
                for (int i = 0; i < Choices.Length; ++i)
                {
                    reasons[i].text = "—";
                    legends[i].color = Pen;
                    reasons[i].color = Bronze;
                }
                renew.text = crew.text = tools.text = sources.text = condition.text = fire.text = guide.text = "";
                notice.text = feedback;
                notice.color = Alert;
                return;
            }

            crew.text = T($"船上共 {v.People} 人", $"{v.People} aboard") + "    ·    " +
                (v.Anchored ? T("已抛锚","Anchored") : T("航行中","Under way"));
            string Next(long t) => Countdown(t, tick);
            string Expiry(long t) => t <= 0 ? "—" : T("保鲜 ", "Fresh ") + Next(t);
            Set(0, v.Water, SupplyRules.WaterMax, T("饮水 ", "Drink ") + Next(v.NextWaterTick), v.Thirsty);
            Set(1, v.Food, SupplyRules.FoodMax, T("开饭 ", "Meal ") + Next(v.NextFoodTick), v.Hungry);
            Set(2, v.Fruit, SupplyRules.FruitMax, Expiry(v.FruitExpires), false);
            Set(3, v.Fish, SupplyRules.FishMax, Expiry(v.FishExpires), false);
            Set(4, v.Wood, SupplyRules.WoodMax, T("营火与工具","Fire & tools"), false);

            condition.text = v.Hungry || v.Thirsty
                ? T($"缺水 {v.WaterDebt} 份，缺粮 {v.FoodDebt} 份。暂停冲刺，划桨减力。",
                    $"Short by {v.WaterDebt} water and {v.FoodDebt} food. No sprint. Weaker rowing.")
                : T("每人每天需 2 份水、1 份食物。先吃易坏的野果。",
                    "Each person needs 2 water and 1 meal per day. Fruit is eaten first.");
            condition.color = v.Hungry || v.Thirsty ? Alert : Muted;
            condition.enabled = string.IsNullOrEmpty(feedback);
            notice.text = feedback;
            notice.color = failed ? Alert : Mint;
            tools.text = (v.Tool ? T("已备采集工具","Tools equipped") : T("徒手采集","Gathering by hand")) +
                T($"    ·    累计腐坏 {v.Spoiled} 份", $"    ·    Spoiled {v.Spoiled}");
            renew.text = v.AtSpring ? T("下次恢复  ", "Renews in  ") + Next(v.NextRefreshTick) : "";
            sources.text = v.AtSpring ?
                T($"泉水 {v.WaterLeft}       野果 {v.FruitLeft}       枯枝 {v.WoodLeft}",
                  $"Spring  {v.WaterLeft}     Fruit  {v.FruitLeft}     Branches  {v.WoodLeft}") :
                v.OnDeck ? T("抛锚后可在甲板下钩。", "Anchor before fishing from the deck.") :
                T("靠近礁心岛泉边，可以采集、生火和做饭。", "Gather and cook at the spring on Reef Islet.");
            for (int i = 0; i < Choices.Length; i++)
            {
                var status = v.Check(Choices[i]);
                bool ready = status == SupplyStatus.Ready;
                actions[i].interactable = ready;
                legends[i].color = ready ? Ivory : Pen;
                reasons[i].color = ready ? Gold : Bronze;
                reasons[i].text = Reason(status, Choices[i], v, tick);
            }
            fire.text = T("篝火  ", "Fire  ") + (v.Fire ? Next(v.FireUntil) : T("未点燃","Unlit")) +
                T("     ·     火把  ", "     ·     Torch  ") + (v.Torch ? Next(v.TorchUntil) : T("未点燃","Unlit"));
            guide.text = v.Raining ? T("雨会熄灭火焰。等待天晴再点火。", "Rain puts out flames. Wait for dry weather.") :
                v.AtSpring ? tools.text + T("    ·    行动自动保存","    ·    Actions save") :
                T("行动会自动保存。计时按游戏时钟推进，打开本页不会暂停。", "Actions save automatically. The voyage clock keeps running here.");
        }

        private void Set(int i, int amount, int max, string note, bool shortage)
        {
            var line = goods[i];
            line.Amount.text = $"{amount} / {max}";
            line.Detail.text = note;
            line.Meter.enabled = true;
            line.Meter.rectTransform.localScale = new Vector3(Mathf.Clamp01((float)amount / max), 1, 1);
            line.Meter.color = shortage ? Alert : Mint;
            line.Amount.color = shortage ? Alert : Ivory;
        }
    }
}
