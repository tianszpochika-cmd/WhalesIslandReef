using System;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using Whalebone.Gameplay.UI;
using Whalebone.Systems.Navigation;

namespace Whalebone.Gameplay
{
    /// <summary>三处静态岸区与同一条船。远处只停用场景对象，切换目标不会传送或更改泊位。</summary>
    internal sealed class HarborRoutes
    {
        private readonly HarborChart chart;
        private readonly FishingBoat boat;
        private readonly WeatherClock weather;
        private readonly GameObject[] shores;
        private readonly IslandSite[] sites;
        private readonly MarketCounter town;
        private readonly MarketCounter village;
        private readonly HarborInstruments hud;
        private readonly float cutoff;
        private float priorTime;
        private int closed = -1;
        private long nextVisibility;
        private bool visible;

        internal IslandSite Nearest { get; private set; }
        internal IslandSite Docked { get; private set; }
        internal IslandSite Destination { get; private set; }
        internal bool Blocking => visible || Time.frameCount == closed ||
            (town && town.Blocking) || (village && village.Blocking);
        internal bool MapOpen => visible;
        internal Transform ReefSource => shores[2].transform.Find("ReefGatherPoint");

        internal HarborRoutes(HarborVoyage voyage, FishingBoat ship, MarketCounter original, Camera view,
            HarborInstruments display, WeatherClock clock)
        {
            boat = ship;
            weather = clock;
            hud = display;
            chart = new HarborChart(CloseMap, SetDestination);
            var roots = voyage.gameObject.scene.GetRootGameObjects();
            shores = new[] { "TownIsland", "VillageIsland", "ReefIsland" }
                .Select(n => roots.Single(r => r.name == n)).ToArray();
            sites = new[] { IslandChart.Town, IslandChart.Village, IslandChart.Islet };
            town = original;
            village = shores[1].GetComponentInChildren<MarketCounter>(true);
            if (!town || !village || town == village || !town.transform.IsChildOf(shores[0].transform))
                throw new InvalidOperationException("市集未绑定正确的港口");
            cutoff = Mathf.Max(500, view ? view.farClipPlane : 500) + 60;
            Nearest = IslandChart.Nearest(boat.X, boat.Z);
        }

        internal void BindCounters(HarborVoyage voyage, HarborWalker captain)
        {
            town.Bind(voyage, captain, boat, hud, IslandChart.Town);
            village.Bind(voyage, captain, boat, hud, IslandChart.Village);
        }

        internal void Step(long tick)
        {
            Docked = IslandChart.MooredAt(boat);
            if (tick < nextVisibility) return;
            Nearest = IslandChart.Nearest(boat.X, boat.Z);
            nextVisibility = tick + 15;
            for (int i = 0; i < shores.Length; ++i)
            {
                var site = sites[i];
                double dx = boat.X - site.CenterX, dz = boat.Z - site.CenterZ;
                double limit = cutoff + site.RadiusX + (shores[i].activeSelf ? 24 : 0);
                bool enabled = dx * dx + dz * dz < limit * limit;
                if (enabled != shores[i].activeSelf) shores[i].SetActive(enabled);
            }
        }

        internal string CounterPort() => Docked==IslandChart.Village ? village.ArmoryPort() :
            Docked==IslandChart.Town ? town.ArmoryPort() : null;

        internal void Trade()
        {
            if (Docked == IslandChart.Islet)
                hud.NotifyText(MarketText.T("这座荒岛没有商人。", "No market on this islet."));
            else if (Docked == IslandChart.Village) village.Interact();
            else if (Docked == IslandChart.Town) town.Interact();
            else hud.NotifyText(MarketText.T("请先在有集市的港口安全停靠。", "Moor at a trading port first."));
        }

        internal void OpenMap()
        {
            if (Blocking || Time.timeScale <= 0) return;
            priorTime = Time.timeScale;
            chart.Open(boat, Destination);
            chart.SeaConditions(boat, weather.Current);
            visible = chart.Visible;
            if (visible)
            {
                hud.SetMapVisible(true);
                Time.timeScale = 0;
            }
        }

        private void SetDestination(IslandSite destination)
        {
            if (!visible || destination == null) return;
            Destination = destination;
            chart.Refresh(boat, destination);
        }

        internal void CloseMap()
        {
            if (!visible) return;
            visible = false;
            closed = Time.frameCount;
            Time.timeScale = priorTime;
            if (hud) hud.SetMapVisible(false);
            chart.Hide();
        }

        internal bool ConsumeEscape()
        {
            if (visible) { CloseMap(); return true; }
            return closed == Time.frameCount || (town && town.ConsumeEscape()) || (village && village.ConsumeEscape());
        }
    }
}
