using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Whalebone.Systems.Navigation;

namespace Whalebone.Gameplay.UI
{
    /// <summary>地图只读船只和地理信息。目标由航海控制器保管，选点不发出操船命令。</summary>
    internal sealed class HarborChart
    {
        private readonly Action close;
        private readonly Action<IslandSite> select;
        private Sheet sheet;
        internal bool Visible => sheet != null && sheet.Root && sheet.Root.activeSelf;

        internal HarborChart(Action close, Action<IslandSite> select)
        {
            this.close = close ?? throw new ArgumentNullException(nameof(close));
            this.select = select ?? throw new ArgumentNullException(nameof(select));
        }

        internal static string SiteName(IslandSite site) =>
            site == IslandChart.Town ? Localization.Get("harbor") :
            site == IslandChart.Village ? T("海湾村", "Cove Village") :
            site == IslandChart.Islet ? T("礁心岛", "Reef Islet") : T("未选泊位", "No berth selected");

        private static string T(string zh, string en) => Localization.IsEnglish ? en : zh;

        internal void Open(FishingBoat boat, IslandSite target)
        {
            if (boat == null) return;
            if (!Visible) sheet = new Sheet(close, select);
            Refresh(boat, target);
        }

        internal void Refresh(FishingBoat boat, IslandSite target)
        {
            if (Visible && boat != null) sheet.Show(boat, target);
        }

        internal void SeaConditions(FishingBoat boat, WeatherFrame weather)
        {
            if (Visible) sheet.Conditions(boat, weather);
        }

        internal void Hide()
        {
            if (sheet == null) return;
            var root = sheet.Root;
            sheet = null;
            if (!root) return;
            var selected = EventSystem.current?.currentSelectedGameObject;
            if (selected && selected.transform.IsChildOf(root.transform))
                EventSystem.current.SetSelectedGameObject(null);
            root.SetActive(false);
            UnityEngine.Object.Destroy(root);
        }

        // 每次打开创建一次。没有 Update、全局事件或独立时钟，关闭时连同画布释放。
        private sealed class Sheet
        {
            private static readonly Color Ink = new Color32(12, 35, 43, 255);
            private static readonly Color Rule = new Color32(67, 96, 95, 255);
            private static readonly Color Muted = new Color32(180, 207, 200, 255);
            private static readonly Color White = MenuTheme.Ivory;
            private static readonly Color Gold = MenuTheme.Brass;
            private readonly ChartProjection projection = new ChartProjection(IslandChart.All);
            private readonly ChartPaper paper;
            private readonly Button[] rows = new Button[IslandChart.All.Count];
            private readonly Text[] ranges = new Text[IslandChart.All.Count];
            private readonly Image[] flags = new Image[IslandChart.All.Count];
            private readonly Text destination, distance, bearing, heading, speed, outside, marine;
            private IslandSite previous;
            private double x = double.NaN, z, course, speedMps;
            internal readonly GameObject Root;

            internal Sheet(Action close, Action<IslandSite> select)
            {
                Root = new GameObject("HarborChartPanel", typeof(RectTransform), typeof(Canvas),
                    typeof(CanvasScaler), typeof(GraphicRaycaster));
                var canvas = Root.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 74;
                var scaler = Root.GetComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1780, 1080);
                scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
                var shade = Box(Root.transform, "Night", 0, 0, 0, 0, new Color32(1, 10, 15, 198));
                shade.anchorMin = Vector2.zero;
                shade.anchorMax = Vector2.one;
                shade.GetComponent<Image>().raycastTarget = true;
                var board = Box(Root.transform, "ChartBoard", 0, 0, 1656, 968, Ink);
                Box(board, "Trim", 0, 482, 1656, 4, Gold);
                Box(board, "Rule", 0, 354, 1560, 2, Rule);
                Rect(board, "Rose", -737, 416, 80, 80).gameObject.AddComponent<CompassRose>().raycastTarget = false;
                Label(board, "ChartTitle", T("群岛海图", "Island chart"), -437, 434, 470, 60, 40, White);
                Label(board, "Region", T("加勒比海    /    1675", "CARIBBEAN    /    1675"), -436, 387, 470, 38, 22, Gold);
                outside = Label(board, "ChartOutside", "", -320, 417, 206, 89, 21, Gold, TextAnchor.MiddleCenter);
                marine = Label(board, "ChartConditions", "", -98, 416, 266, 100, 22, White, TextAnchor.MiddleCenter);
                heading = Label(board, "ChartHeading", "", 159, 415, 233, 62, 28, White);
                speed = Label(board, "ChartSpeed", "", 429, 415, 267, 62, 28, White);
                var exit = Key(board, "ChartClose", 676, 415, 206, 66, close);
                Label(exit.transform, "Caption", T("收起海图", "Close chart"), 0, 0, 194, 56, 26, White, TextAnchor.MiddleCenter);

                var map = Rect(board, "ChartPaper", -235, -54, ChartProjection.Width, ChartProjection.Height);
                paper = map.gameObject.AddComponent<ChartPaper>();
                paper.raycastTarget = false;
                paper.Projection = projection;
                MarkLegend(map);
                Label(board, "Pick", T("选择目的地", "Choose a destination"), 564, 298, 432, 55, 30, Gold);
                for (int i = 0; i < IslandChart.All.Count; i++)
                    AddSite(board, map, IslandChart.All[i], i, select);

                Box(board, "Rule", 565, -62, 430, 2, Rule);
                destination = Label(board, "ChartDestination", "", 565, -110, 430, 58, 34, White);
                Label(board, "RangeTitle", T("泊位距离", "To berth"), 447, -173, 194, 45, 23, Muted);
                Label(board, "BearingTitle", T("真方位", "True bearing"), 685, -173, 190, 45, 23, Muted);
                distance = Label(board, "ChartDistance", "", 464, -220, 228, 59, 38, Gold);
                bearing = Label(board, "ChartBearing", "", 685, -220, 190, 59, 38, Gold);
                Label(board, "Alongside", T("靠泊时船艏向东", "Berth heading") + $"   {IslandChart.BerthHeading:000}°",
                    565, -276, 430, 44, 23, Muted);
                Box(board, "Rule", 565, -313, 430, 2, Rule);
                Label(board, "ChartSafety", T("虚线仅示方位，不会自动避障。\n驶近岛岸与栈桥时请减速避让。",
                    "Bearing only. No obstacle avoidance.\nSlow near land and keep clear of piers."),
                    565, -376, 430, 115, 23, Gold);
                EventSystem.current?.SetSelectedGameObject(exit.gameObject);
            }

            private void MarkLegend(Transform map)
            {
                Color ink = ChartPaper.Pen;
                void Print(string value, float x, float y, float width, int size = 21) =>
                    Label(map, "Key", value, x, y, width, 38, size, ink, TextAnchor.MiddleCenter);
                float cx = ChartPaper.RoseX, cy = ChartPaper.RoseY;
                Print(T("北向上   ·   主格 100 m", "North up   ·   100 m grid"), -362, 276, 298);
                Print("N", cx, cy + 117, 44, 27);
                Print("S", cx, cy - 115, 44);
                Print("W", cx - 119, cy, 44);
                Print("E", cx + 119, cy, 44);
                Print(T("本船", "Vessel"), -400, -326, 120);
                Print(T("泊位", "Berth"), -211, -326, 122);
                Print(T("近岸示意", "Coastal tint"), 23, -326, 190);
                Print("0", 236, -303, 38);
                Print("200 m", 236 + projection.Metres(200), -303, 98);
            }

            private void AddSite(Transform board, Transform map, IslandSite site, int i, Action<IslandSite> select)
            {
                string key = site == IslandChart.Town ? "Town" : site == IslandChart.Village ? "Village" : "Islet";
                string name = SiteName(site);
                float px = projection.East(site.BerthX), py = projection.North(site.BerthZ);
                float caption = projection.North(site.CenterZ - site.RadiusZ) - 36;
                float height = py + 31 - caption + 23;
                float width = site == IslandChart.Town ? 292 : 224;
                var island = Key(map, "ChartMap" + key, px, py + 31 - height / 2, width, height, () => select(site));
                // 覆盖岛形与地名的同一个命中区，不用按钮底色遮住地图。
                var colors = island.colors;
                colors.normalColor = new Color32(255, 246, 211, 1);
                colors.highlightedColor = colors.selectedColor = new Color32(77, 106, 89, 31);
                colors.pressedColor = new Color32(88, 49, 23, 51);
                colors.fadeDuration = 0;
                island.colors = colors;
                Label(island.transform, "Place", name, 0, 23 - height / 2, width, 48, 26, ChartPaper.Pen, TextAnchor.MiddleCenter);

                var button = Key(board, "Chart" + key, 565, 211 - i * 102, 430, 88, () => select(site));
                rows[i] = button;
                flags[i] = Box(button.transform, "Selected", -211, 0, 8, 88, Gold).GetComponent<Image>();
                Label(button.transform, "Name", name, -52, 0, 270, 67, 26, White);
                ranges[i] = Label(button.transform, "Distance", "", 130, 0, 141, 62, 23, White, TextAnchor.MiddleRight);
            }

            private static string Range(double metres) => metres < 1 ? $"{metres:F1} m" :
                metres < 1000 ? $"{metres:F0} m" : $"{metres / 1000:F1} km";

            internal void Conditions(FishingBoat boat, WeatherFrame frame)
            {
                string name = Localization.Get(frame.Kind.ToString());
                string distanceText = frame.Visibility < 1000 ? $"{frame.Visibility:F0} m" : $"{frame.Visibility / 1000:F1} km";
                marine.text = $"{name}    {distanceText}";
                if (frame.Model == WeatherModel.Legacy) return;
                var current = CoastalWater.At(boat.X, boat.Z, frame);
                double knots = Math.Sqrt(current.CurrentEast * current.CurrentEast + current.CurrentNorth * current.CurrentNorth) * 1.94384;
                marine.text += T($"\n潮 {frame.Tide*100:+0.0;-0.0;0} cm  流 {knots:F2} 节",
                    $"\nTide {frame.Tide*100:+0.0;-0.0;0} cm  {knots:F2} kn");
            }

            internal void Show(FishingBoat boat, IslandSite target)
            {
                if (x == boat.X && z == boat.Z && course == boat.Heading && speedMps == boat.Speed && target == previous)
                    return;
                previous = target;
                x = boat.X;
                z = boat.Z;
                course = boat.Heading;
                speedMps = boat.Speed;
                bool inside = projection.Place(x, z, out float u, out float v);
                outside.text = inside ? "" : T("船位在图外", "Vessel off chart");
                heading.text = T("航向", "Heading") + $"   {ChartProjection.Degrees(course):000}°";
                speed.text = T("航速", "Speed") + $"   {speedMps * 1.94384:F1} " + Localization.Get("kn");
                for (var i = 0; i < rows.Length; i++)
                {
                    var site = IslandChart.All[i];
                    bool active = site == target;
                    ranges[i].text = Range(ChartProjection.Distance(x, z, site, boat.ShipTypeId));
                    flags[i].enabled = active;
                    var colors = rows[i].colors;
                    colors.normalColor = active ? new Color32(112, 76, 38, 255) : new Color32(20, 54, 64, 255);
                    rows[i].colors = colors;
                }
                destination.text = SiteName(target);
                distance.text = target == null ? "—" : Range(ChartProjection.Distance(x, z, target, boat.ShipTypeId));
                int? angle = target == null ? null : ChartProjection.Bearing(x, z, target, boat.ShipTypeId);
                bearing.text = angle.HasValue ? $"{angle.Value:000}°" : "—";
                paper.Plot(new Vector2(u, v), (float)course, inside, target, boat.ShipTypeId);
            }

            private static RectTransform Rect(Transform parent, string name, float x, float y, float w, float h)
            {
                var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
                rect.SetParent(parent, false);
                rect.anchoredPosition = new Vector2(x, y);
                rect.sizeDelta = new Vector2(w, h);
                return rect;
            }

            private static RectTransform Box(Transform parent, string name, float x, float y, float w, float h, Color tint)
            {
                var rect = Rect(parent, name, x, y, w, h);
                var image = rect.gameObject.AddComponent<Image>();
                image.color = tint;
                image.raycastTarget = false;
                return rect;
            }

            private static Text Label(Transform parent, string name, string text, float x, float y, float w, float h,
                int size, Color tint, TextAnchor align = TextAnchor.MiddleLeft)
            {
                var t = Rect(parent, name, x, y, w, h).gameObject.AddComponent<Text>();
                t.font = Fonts.Default;
                t.fontSize = size;
                t.supportRichText = false;
                t.alignment = align;
                t.color = tint;
                t.text = text;
                t.raycastTarget = false;
                return t;
            }

            private static Button Key(Transform parent, string name, float x, float y, float w, float h, Action action)
            {
                var box = Box(parent, name, x, y, w, h, White);
                var image = box.GetComponent<Image>();
                image.raycastTarget = true;
                var button = box.gameObject.AddComponent<Button>();
                button.targetGraphic = image;
                MenuTheme.Apply(button);
                button.onClick.AddListener(() => action());
                return button;
            }
        }
    }
}
