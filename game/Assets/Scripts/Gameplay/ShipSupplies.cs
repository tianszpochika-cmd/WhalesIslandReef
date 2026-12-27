using System;
using UnityEngine;
using Whalebone.Gameplay.UI;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Crew;
using Whalebone.Systems.Save;
using Whalebone.Systems.Survival;
using static Whalebone.Gameplay.UI.SupplyText;

namespace Whalebone.Gameplay
{
    /// <summary>把演算时钟和真实现场交给补给系统。只展示已提交的回执，不在界面保存数量。</summary>
    internal sealed class ShipSupplies : IDisposable
    {
        private readonly HarborVoyage ship;
        private readonly HarborWalker player;
        private readonly HarborInstruments hud;
        private readonly Transform point;
        private readonly CampEffects effects;
        private readonly SaveSystem.SavedSupplyHost host;
        private SupplyView view;
        private SaveSystem.SavedCampRest rest;
        private VoyageSnapshot observed;
        private ShipStoresPanel page;
        private int closed = -1;
        private long lastDraw = -100;
        private bool submitting, lastVisit;
        private float noticeUntil, nextInput;
        private string message;
        private bool error;

        internal SaveSystem.SavedSupplyHost Host => host;
        internal void Announce(string text)
        {
            if (Visible) Feedback(text, false);
            else hud.NotifyText(text);
        }

        internal bool Visible => page && page.IsVisible;
        internal bool Blocking => Visible || closed == Time.frameCount;
        internal double OarPower => view?.OarPower ?? 1;

        internal ShipSupplies(HarborVoyage voyage, HarborWalker player, FishingBoat boat, HarborInstruments hud,
            Transform point)
        {
            ship = voyage;
            this.player = player;
            this.hud = hud;
            this.point = point;
            effects = new CampEffects(point, player);
            host = SaveSystem.OpenSupplyHost(boat, ship.Capture, HasAccess);
            Reload();
        }

        internal void BindRest(FishingBoat boat, WeatherClock clock)
        {
            rest = SaveSystem.OpenCampRest(boat,clock,ship.Capture,HasAccess,() =>
            {
                var feet = player.transform.position;
                return (feet.x,feet.y,feet.z);
            });
        }

        private void ToggleRest()
        {
            if (rest == null || rest.RequiresReload || submitting || !Visible || host.RequiresReload ||
                Time.unscaledTime < nextInput || !Application.isFocused || Time.timeScale <= 0) return;
            nextInput = Time.unscaledTime + .35f;
            submitting = true;
            try
            {
                var status = rest.Active ? rest.Cancel() : rest.Begin(Guid.NewGuid().ToString("N"));
                Reload();
                Feedback(CampText.Message(status,rest.Read()),status != CampStatus.Started && status != CampStatus.Cancelled);
                Paint();
            }
            finally { submitting = false; }
        }

        internal void StepRest()
        {
            if (rest == null || rest.RequiresReload) return;
            var status = rest.Step();
            if (status == CampStatus.Active || status == CampStatus.Ready) return;
            Reload();
            Feedback(CampText.Message(status,rest.Read()),status != CampStatus.Completed);
        }

        private bool HasAccess()
        {
            if (!point || !point.gameObject.activeInHierarchy || !player ||
                point.gameObject.scene != player.gameObject.scene || player.Mode != "shore" ||
                player.transform.parent || !ship.Connected || ship.Docked != IslandChart.Islet)
                return false;
            var position = player.transform.position;
            var local = position - point.position;
            if (Math.Abs(local.y) > SupplyRules.SpringHeight ||
                local.x*local.x + local.z*local.z > SupplyRules.SpringRadius * SupplyRules.SpringRadius)
                return false;
            return !Physics.Linecast(position + Vector3.up*1.35f, point.position + Vector3.up*.75f,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        }

        internal void Reload()
        {
            bool updateMeals = !ReferenceEquals(observed,GameState.Voyage) || host.RequiresReload;
            observed = GameState.Voyage;
            view = host.RequiresReload ? null : host.Read();
            player.CanSprint = view?.CanSprint ?? true;
            lastDraw = -100;
            if (updateMeals && Visible) page.RefreshMeals();
        }

        internal void Open()
        {
            if (Visible || Time.timeScale <= 0) return;
            if (!page) page = ShipStoresPanel.Create(Apply, Close, ToggleRest, () => SaveSystem.ReadRations(host));
            noticeUntil = nextInput = 0;
            Reload();
            page.Show();
            hud.SetMapVisible(true);
            Paint();
        }

        internal void Interact()
        {
            if (HasAccess()) Open();
            else hud.NotifyText(T("走到林中泉眼旁，再按 F 采集。", "Walk to the spring and press F."));
        }

        internal void Close()
        {
            if (!Visible) return;
            page.Hide();
            closed = Time.frameCount;
            if (hud) hud.SetMapVisible(false);
        }

        internal bool ConsumeEscape()
        {
            if (!Visible) return Time.frameCount == closed;
            if (page.ShowingMeals) { page.ReturnToStores(); return true; }
            Close();
            return true;
        }

        private void Feedback(string text, bool failed)
        {
            error = failed;
            message = text;
            noticeUntil = Time.unscaledTime + 3.2f;
            if (!Visible) hud.NotifyText(text);
        }

        private void Apply(SupplyAction action)
        {
            if (submitting || !Visible || host.RequiresReload || Time.unscaledTime < nextInput ||
                !Application.isFocused || Time.timeScale <= 0) return;
            submitting = true;
            nextInput = Time.unscaledTime + .25f;
            try
            {
                var result = host.Execute(Guid.NewGuid().ToString("N"), action);
                if (result.Status == SupplyStatus.Applied && action == SupplyAction.Water)
                    HarborAudio.Active()?.Refill();
                Reload();
                Feedback(Receipt(action, result, ship.Tick),
                    !(result.Status is SupplyStatus.Applied or SupplyStatus.Replay));
                Paint();
            }
            finally { submitting = false; }
        }

        internal void Step()
        {
            // 交易、跨日补库或 F5 都可能提交了另一份同船快照，按引用换代刷新，不反复查库。
            if (!ReferenceEquals(observed, GameState.Voyage) || (host.RequiresReload && view != null)) Reload();
            if (host.RequiresReload || ship.Tick < host.NextDueTick) return;
            var before = view;
            var result = host.Advance();
            if (result.Status == SupplyStatus.Ready && result.View == null) return;
            if (result.Status is not (SupplyStatus.Applied or SupplyStatus.Ready or SupplyStatus.Replay))
            {
                if (host.RequiresReload) Reload();
                Feedback(host.RequiresReload ? MarketText.Reload :
                    T("补给未结算，将重试保存。", "Stores not saved. Will retry."), true);
                return;
            }
            Reload();
            if (view == null || before == null) return;
            if (view.WaterMissed > before.WaterMissed || view.FoodMissed > before.FoodMissed)
                Feedback(Shortage(view) + T("，请尽快补充。", ". Refill soon."), true);
            else if (view.Spoiled > before.Spoiled)
                Feedback(T("部分生鲜已变质。","Some provisions have spoiled."), true);
            else if ((before.Fire && !view.Fire) || (before.Torch && !view.Torch))
                Feedback(T("火焰已熄灭。","The flame has gone out."), false);
        }

        private void Paint()
        {
            string where = player.Mode == "shore" ? HarborChart.SiteName(ship.Docked) :
                GameState.CurrentShip?.ShipTypeId=="sloop" ? T("纵帆船甲板","Sloop") : T("渔船甲板","Fishing boat");
            if (view?.AtSpring == true) where = T("礁心岛  /  林中泉眼", "Reef Islet  /  Spring");
            bool busy = Time.unscaledTime < noticeUntil;
            var copy = view == null ? (host.RequiresReload ? MarketText.Reload :
                T("无法读取补给，请重新打开。", "Could not read stores. Reopen to retry.")) : busy ? message : "";
            page.Present(view, where, ship.Tick, copy, view == null || busy && error,
                view?.AtSpring == true ? rest?.Read() : null);
        }

        internal void Draw(WeatherFrame frame)
        {
            effects.Show(view, frame);
            if (frame.Tick - lastDraw < 10) return;
            lastDraw = frame.Tick;
            if (Visible)
            {
                view = host.RequiresReload ? null : host.Read();
                player.CanSprint = view?.CanSprint ?? true;
                Paint();
            }
            string warning = view == null ? "" : Shortage(view);
            hud.SupplyBar = view == null ? "—" : warning.Length != 0 ? warning :
                T($"水 {view.Water}   粮 {view.Food}+{view.Fruit}",
                  $"Water {view.Water}   Food {view.Food}+{view.Fruit}");
            if (!ship.Away && point && ship.Docked == IslandChart.Islet && player.Mode == "shore")
            {
                bool here = HasAccess();
                var distance = Vector3.Distance(player.transform.position, point.position);
                hud.GatherHint = here ? T("F  泉边采集与营火","F  Gather at the spring") :
                    T($"礁心岛    ·    林中泉眼  {distance:F1} m", $"Reef Islet    ·    Spring  {distance:F1} m");
                if (here && !lastVisit) hud.NotifyText(hud.GatherHint);
                lastVisit = here;
            }
            else
            {
                lastVisit = false;
                hud.GatherHint = null;
            }
        }

        public void Dispose()
        {
            effects.Dispose();
            if (page) UnityEngine.Object.Destroy(page.gameObject);
        }
    }
}
