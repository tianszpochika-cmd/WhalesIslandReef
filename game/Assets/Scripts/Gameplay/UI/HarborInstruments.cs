using UnityEngine;
using UnityEngine.UI;
using Whalebone.Systems.Navigation;
using static Whalebone.Gameplay.UI.Localization;

namespace Whalebone.Gameplay.UI
{
    /// <summary>灰盒航行读数仅使用同一物理步的实测状态。</summary>
    public sealed class HarborInstruments : MonoBehaviour
    {
        [SerializeField] private Text place;
        [SerializeField] private Text status;
        [SerializeField] private Text controls;
        private string notice;
        private HarborSkiff tender;
        private SkiffChart chart;

        internal void SetSkiff(HarborSkiff value)
        {
            tender=value;
            refresh=0;
        }
        internal HarborCrewPanel Crew { get; set; }
        internal string HelmGuide => string.Format(Get("crew_helm"),
            WatchText.Name(Crew?.ConfirmedHelmsman?.DisplayName) ?? "—");

        internal string ShoreHint { get; set; }
        internal string TavernHint { get; set; }
        internal string GatherHint { get; set; }
        internal string SupplyBar { get; set; }
        internal string BattleHint { get; set; }
        internal string DamageHint { get; set; }
        internal bool Foundered { get; set; }
        private float until;
        private float refresh;

        internal void Initialize()
        {
            var scaler = GetComponent<CanvasScaler>();
            scaler.matchWidthOrHeight = 1;
            Row(place, true, 44, 31, MenuTheme.Brass);
            Row(status, true, 94, 25, MenuTheme.Ivory);
            Row(controls, false, 52, 26, MenuTheme.Ivory);
            foreach (var label in new[] { controls, place, status })
            {
                label.resizeTextMaxSize = label.fontSize;
                label.resizeTextMinSize = 22;
                label.resizeTextForBestFit = true;
            }
        }

        private static void Row(Text text, bool top, float offset, int size, Color color)
        {
            var rect = text.rectTransform;
            rect.anchorMin = rect.anchorMax = new Vector2(.5f, top ? 1 : 0);
            rect.pivot = Vector2.one * .5f;
            rect.anchoredPosition = new Vector2(0, top ? -offset : offset);
            rect.sizeDelta = new Vector2(1240, 56);
            text.font = Fonts.Default;
            text.fontSize = size;
            text.color = color;
            text.raycastTarget = false;
            text.supportRichText = false;
            var backing = new GameObject("InstrumentBand", typeof(RectTransform), typeof(Image));
            backing.transform.SetParent(text.transform.parent, false);
            backing.transform.SetAsFirstSibling();
            var bg = (RectTransform)backing.transform;
            bg.anchorMin = bg.anchorMax = rect.anchorMin;
            bg.anchoredPosition = rect.anchoredPosition;
            bg.sizeDelta = new Vector2(1260, top ? 50 : 64);
            var image = backing.GetComponent<Image>();
            image.color = new Color(.025f,.07f,.11f,.86f);
            image.raycastTarget = false;
        }

        internal void SetMapVisible(bool visible)
        {
            if (TryGetComponent<Canvas>(out var canvas)) canvas.enabled = !visible;
        }

        internal void Notify(string key)
        {
            NotifyText(Get(key));
        }

        internal void NotifyText(string value)
        {
            notice = value;
            until = Time.unscaledTime + 2.4f;
            refresh = 0;
        }

        internal void Refresh(FishingBoat boat, WeatherFrame weather, HarborWalker player, VesselStepResult step,
            IslandSite nearest, IslandSite docked, IslandSite destination)
        {
            if (Time.unscaledTime < refresh) return;
            refresh = Time.unscaledTime + .1f;
            bool near = System.Math.Abs(boat.X - nearest.MoorX(boat.ShipTypeId)) < 26 &&
                System.Math.Abs(boat.Z - nearest.MoorZ(boat.ShipTypeId)) < 22;
            string zone = docked != null || near ? HarborChart.SiteName(docked ?? nearest) : Get("sea");
            int minutes = (int)(weather.Hour * 60);
            place.text = $"{zone}    ·    {minutes / 60:00}:{minutes % 60:00}    ·    {Get(weather.Kind.ToString())}";
            if (weather.Fog > .35)
                place.text += IsEnglish ? $"  ·  Visibility {weather.Visibility:F0} m" : $"  ·  能见度 {weather.Visibility:F0} m";
            if (tender?.PausedForSave==true)
            {
                status.text=MarketText.T("小艇状态尚未保存，时钟已暂停。","Transfer not saved. Clock stopped.");
                controls.text=MarketText.T("F5 原地重试   ·   Esc 暂停菜单，可保留原档退出",
                    "F5 Retry   ·   Esc Leave via pause menu and keep the previous save");
                return;
            }
            if (tender?.Away==true)
            {
                chart ??= new SkiffChart(transform);
                chart.Show(tender,boat,player);
                if (tender.Rowing)
                {
                    status.text=SkiffText.RowStatus(tender);
                    controls.text=Time.unscaledTime<until && !tender.Expanded ? notice : SkiffText.RowHint(tender);
                }
                else
                {
                    var target=tender.Session.Route.Pier.Foot;
                    var delta=new Vector2((float)target.X-player.transform.position.x,(float)target.Z-player.transform.position.z);
                    var degrees=(360+Mathf.RoundToInt(Mathf.Atan2(delta.x,delta.y)*Mathf.Rad2Deg))%360;
                    status.text=MarketText.T($"小艇已系泊     ·    登艇点 {delta.magnitude:F1} 米    方位 {degrees:000}°",
                        $"Tender secured     ·    Boarding point {delta.magnitude:F1} m    Bearing {degrees:000}°");
                    controls.text=Time.unscaledTime<until ? notice : delta.magnitude<=.32f ?
                        MarketText.T("K  重新登艇    ·    F5 保存","K   Board tender    ·    F5 Save") :
                        MarketText.T("WASD 行走    ·    回到原栈桥端按 K 登艇    ·    L 见闻    F5 保存",
                            "WASD Walk    ·    Return to the pier end and press K    ·    L Journal    F5 Save");
                }
                return;
            }
            chart?.Hide();
            if (Foundered)
            {
                status.text=MarketText.T("船已沉没    ·    等待救援    ·    航行时钟已停",
                    "Vessel sunk    ·    Awaiting a tow    ·    Clock stopped");
                controls.text=DamageHint;
                return;
            }
            if (player.Steering)
            {
                var target = destination ?? nearest;
                double dx = target.MoorX(boat.ShipTypeId) - boat.X;
                double dz = target.MoorZ(boat.ShipTypeId) - boat.Z;
                double metres = System.Math.Sqrt(dx * dx + dz * dz);
                int bearing = ((int)System.Math.Round(System.Math.Atan2(dx, dz) * 180 / System.Math.PI) + 360) % 360;
                string guide = docked == target ? Get("moored") : metres < .65 ? Get("moor") :
                    $"{HarborChart.SiteName(target)}  {bearing:000}°  {metres:F1} m";
                place.text += "    ·    " + guide;
            }
            status.text = $"{Get(boat.IsAnchored ? "settled" : "moving")}    {boat.Speed * 1.94384:F1} {Get("kn")}    " +
                          $"{Get("bearing")} {boat.Heading:000}°    {Get("sail")} {boat.Sail * 100:F0}%    " +
                          $"{Get("wind")} {weather.WindBearing:000}°  {weather.WindSpeed:F1} m/s";
            if (!string.IsNullOrEmpty(SupplyBar)) status.text += "    ·    " + SupplyBar;
            string key = player.Steering ? "drive" : player.AtHelm ? "take_helm" : player.Mode == "deck" ? "deck" : "walk";
            if (step == VesselStepResult.Blocked) key = "voyage_blocked";
            string hint = Get(key);
            if (player.Steering && boat.Helm == HelmSource.Crew) hint = HelmGuide;
            else if (player.Mode == "deck") hint += "    ·    " + Get("talk");
            if (player.Mode=="deck" && boat.IsAnchored && tender!=null)
                hint+=MarketText.T("    ·    K 舷边放艇","    ·    K Launch amidships");
            else if (player.Mode == "shore" && !string.IsNullOrEmpty(TavernHint)) hint = TavernHint;
            else if (player.Mode == "shore" && !string.IsNullOrEmpty(ShoreHint)) hint = ShoreHint;
            else if (player.Mode == "shore" && docked == IslandChart.Islet && !string.IsNullOrEmpty(GatherHint))
                hint = GatherHint;
            controls.text = Time.unscaledTime < until ? notice : BattleHint ?? DamageHint ??
                (hint + MarketText.T("    ·    N 港令  V 戒备  H 船况  M 海图  B 补给  J 账簿  R 值更",
                    "    ·    N Ports  V Guns  H Hull  M Chart  B Stores  J Log  R Watch"));
        }
    }
}
