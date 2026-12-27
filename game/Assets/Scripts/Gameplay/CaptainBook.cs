using System;
using UnityEngine;
using UnityEngine.InputSystem;
using Whalebone.Gameplay.UI;
using Whalebone.Systems.Crew;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Events;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;
using static Whalebone.Gameplay.UI.SupplyText;
using Page = Whalebone.Gameplay.UI.LogbookPanel.Page;

namespace Whalebone.Gameplay
{
    /// <summary>将真实离泊、到港、交班接到各系统。账页打开时冻结时钟，确认只使用当前屏幕的快照。</summary>
    internal sealed class CaptainBook
    {
        private readonly HarborVoyage voyage;
        private readonly HarborWalker player;
        private readonly HarborCrewPanel crew;
        private readonly HarborInstruments hud;
        private readonly ShipSupplies stores;
        private readonly SaveSystem.SavedPassageLog log;
        private readonly SaveSystem.SavedWatchHost watch;
        internal SaveSystem.SavedWatchHost Watch => watch;
        private readonly SaveSystem.SavedHiringDesk desk;
        private readonly SaveSystem.SavedEventHost events;
        private readonly WeatherClock clock;
        private LogbookPanel panel;
        private PassageReport report;
        private PayChoice choice;
        private PayrollPreview quote;
        private string approval;
        private Page page;
        private int index, closed = -1;
        private float previousTime, allowConfirm;
        private long retryTick;
        private bool reviewing;
        private string feedback;
        internal bool Visible => panel && panel.IsVisible;
        internal bool Blocking => Visible || closed == Time.frameCount;

        internal CaptainBook(HarborVoyage voyage, HarborWalker player, FishingBoat boat, WeatherClock clock,
            HarborCrewPanel crew, HarborInstruments hud, ShipSupplies supplies)
        {
            this.voyage = voyage;
            this.player = player;
            this.crew = crew;
            this.clock = clock;
            this.hud = hud;
            stores = supplies;
            watch = SaveSystem.OpenWatchHost(boat, clock, () => crew.ConfirmedHelmsman,
                () => CanUse && page == Page.Watch && player.Mode != "shore");
            crew.DutyChanged = SyncDuty;
            player.CanBoard = () => !voyage.Away && (voyage.Docked?.HasMarket != true || Register());
            desk = SaveSystem.OpenHiringDesk(boat, voyage.Capture);
            events = SaveSystem.OpenEventHost(boat,clock,voyage.Capture,stores.Host,watch);
            log = SaveSystem.OpenPassageLog(boat, voyage.Capture);
            if (!voyage.Away) RefreshPassage();
        }

        internal void RefreshPassage()
        {
            report=log.Read();
        }

        private bool CanUse => Visible && Application.isFocused && voyage && voyage.isActiveAndEnabled &&
            !crew.Blocking && (!Core.GameManager.Instance || !Core.GameManager.Instance.IsLoading);

        internal void SyncDuty()
        {
            if (!watch.SyncDuty()) hud.Notify("crew_changed");
        }

        internal void StepWatch()
        {
            var lookout = watch.Lookout;
            if (!watch.Advance()) return;
            if (lookout != null && watch.Lookout == null)
                hud.NotifyText(T("瞭望员已下更休息。按 R 查看人选。","Lookout stood down. Press R to review the watch."));
            if (crew.ConfirmedHelmsman != null && watch.NeedsHelmRelief)
            {
                crew.RelieveDuty();
                hud.NotifyText(T("舵手需要休息，你已接回船舵。","The helmsman needs rest. You have the helm."));
            }
            if (voyage.Tick % 2500 == 0)
            {
                var plan = watch.Readings.Plan();
                if (plan.Helm.Need == WatchNeed.ReliefDue || plan.Lookout.Need == WatchNeed.ReliefDue)
                    hud.NotifyText(T("本更已满四小时。按 R 安排替班。","Four hours on duty. Review relief with R."));
            }
        }

        // 首次登船、柜台交互、签约或手工登记时建立起点。继续游戏、翻页都不写库。
        internal bool Register()
        {
            if (report?.Current != null) return true;
            if (voyage.Tick < retryTick || log.RequiresReload) return false;
            var status = log.Observe();
            report = log.Read();
            if (report?.Current != null) return true;
            retryTick = voyage.Tick + 100;
            hud.NotifyText(PassageText.Failure(status));
            return false;
        }

        internal void StepEvents()
        {
            if (voyage.Tick < events.NextDueTick) return;
            var status = events.Step();
            if (status == EventStatus.Hit && events.Latest is EventRecord record)
            {
                stores.Reload();
                if (watch.NeedsHelmRelief) crew.RelieveDuty();
                stores.Announce(IncidentText.Notice(record));
            }
            else if (events.RequiresReload || status == EventStatus.Rejected)
                hud.NotifyText(events.RequiresReload ? MarketText.Reload : Localization.Get("save_failed"));
        }

        internal void StepPassage()
        {
            var current = report?.Current;
            if (voyage.Away || current == null || voyage.Tick < retryTick || log.RequiresReload) return;
            bool home = voyage.Docked?.Id == current.HomePort;
            if (current.DepartureTick.HasValue ? current.ReturnTick.HasValue == home :
                !log.OutsideHarbor(current.HomePort)) return;
            var result = log.Observe();
            if (result == PassageStatus.Departed || result == PassageStatus.Returned || result == PassageStatus.Unchanged)
            {
                report = log.Read();
                if (result == PassageStatus.Returned)
                    hud.NotifyText(T("已记录返港。上岸交易后按 J 结算。","Return logged. Trade ashore, then settle with J."));
                if (result != PassageStatus.Unchanged && report != null) return;
            }
            // 介质故障不应每物理步重试读写。
            retryTick = voyage.Tick + 150;
            if (result != PassageStatus.Unchanged) hud.Notify("save_failed");
        }

        internal void Open(bool roster, bool journal, bool hiring=false)
        {
            if (Blocking || Time.timeScale <= 0) return;
            if (!panel) panel = LogbookPanel.Create(Change, Move, Select, Apply, Cancel, Close, player.CaptainPortrait);
            previousTime = Time.timeScale;
            Time.timeScale = 0;
            hud.SetMapVisible(true);
            panel.Show();
            Change(hiring ? Page.Hire : journal ? Page.Journal : roster ? Page.Watch : Page.Trade);
        }

        internal void Close()
        {
            if (!Visible) return;
            closed = Time.frameCount;
            reviewing = false;
            panel.Hide();
            Time.timeScale = previousTime;
            if (hud) hud.SetMapVisible(false);
        }

        internal void HandleInput(Keyboard keys)
        {
            if (!Application.isFocused) { Close(); return; }
            if (keys == null) return;
            if (keys.lKey.wasPressedThisFrame)
            {
                if (page == Page.Journal) Close();
                else Change(Page.Journal);
                return;
            }
            if (keys.jKey.wasPressedThisFrame || keys.rKey.wasPressedThisFrame)
            {
                var target = keys.rKey.wasPressedThisFrame ? Page.Watch : Page.Trade;
                if (target == page) Close();
                else Change(target);
            }
        }

        internal bool ConsumeEscape()
        {
            if (!Visible) return closed == Time.frameCount;
            if (reviewing) Cancel();
            else Close();
            return true;
        }

        private void Change(Page target)
        {
            if (!CanUse || voyage.Away && target != Page.Journal) return;
            page = target;
            // 见闻只读已提交的事件列表。离艇期间没有母船账簿访问权。
            if (target is Page.Trade or Page.Hire) RefreshPassage();
            index = page == Page.Trade ? report?.Closed.Count ?? 0 : 0;
            choice = PayChoice.Wages;
            Cancel();
        }

        private void Cancel()
        {
            reviewing = false;
            approval = null;
            feedback = "";
            Paint();
        }

        private int Last => page == Page.Journal ? events.Recent.Count-1 : page == Page.Watch ? GameState.CrewAgents.Count-1 :
            page == Page.Hire ? desk.Count-1 : report?.Closed.Count ?? 0;

        private void Move(int step)
        {
            if (!CanUse) return;
            index = Mathf.Clamp(index+step, 0, Mathf.Max(0,Last));
            Cancel();
        }

        private void Select(int n)
        {
            if (!CanUse || reviewing) return;
            if (page == Page.Trade)
            {
                choice = (PayChoice)n;
                Cancel();
                return;
            }
            if (page != Page.Watch || index > Last || player.Mode == "shore") return;
            var member = GameState.CrewAgents[index];
            bool success;
            if (n == 0)
            {
                var result = watch.AssignLookout(watch.Lookout == member ? null : member);
                success = result == CrewDecision.Allowed;
                feedback = success ? "" : Localization.Get("order_"+result);
            }
            else
            {
                var result = crew.RequestHelm(member);
                success = result == OrderOutcome.Applied;
                feedback = success ? "" : Localization.Get("order_"+result);
            }
            if (success) feedback = T("已交班。按 F5 保存当前值更。","Watch changed. Save with F5 after closing.");
            Paint();
        }

        private void Apply()
        {
            if (!CanUse || report == null || page == Page.Watch || page == Page.Journal) return;
            if (page == Page.Trade)
            {
                if (report.Current == null)
                {
                    Register();
                    Change(page);
                    return;
                }
                if (index < Last || quote?.CanConfirm != true) return;
            }
            else if (desk.Check(index,report) != HiringStatus.Ready) return;

            if (!reviewing)
            {
                reviewing = true;
                approval = Guid.NewGuid().ToString("N");
                allowConfirm = Time.unscaledTime + .35f;
                Paint();
                return;
            }
            if (Time.unscaledTime < allowConfirm) return;
            if (page == Page.Hire)
            {
                var signed = desk.Sign(index, report);
                feedback = WatchText.Hiring(signed);
                if (signed == HiringStatus.Signed)
                {
                    if (!watch.Rebind()) feedback = Localization.Get("crew_changed");
                    crew.RefreshRoster();
                    player.RefreshHands();
                    stores.Reload();
                }
            }
            else
            {
                var status = log.Confirm(approval, report, choice);
                feedback = status == PassageStatus.Confirmed || status == PassageStatus.Replay ?
                    T("结算回执已保存。下一航次可整备。","Saved. Ready to provision the next voyage.") :
                    PassageText.Failure(status);
                stores.Reload();
            }
            reviewing = false;
            approval = null;
            report = log.Read();
            Paint();
        }

        private void Paint()
        {
            quote = null;
            string where = voyage.Docked == null ? Localization.Get("sea") : HarborChart.SiteName(voyage.Docked);
            if (page == Page.Journal)
            {
                IncidentText.Draw(panel,where,clock,events,index);
                if (voyage.Away) panel.JournalOnly();
                return;
            }
            if (page == Page.Trade && report != null)
            {
                if (index == Last && report.CanConfirm) quote = log.PreviewPayroll(report, choice);
                PassageText.Draw(panel, where, report, index, quote, reviewing, feedback);
                return;
            }
            if (page == Page.Watch && Last >= 0)
            {
                WatchText.Draw(panel, where, watch, player, crew, index, feedback);
                return;
            }
            if (page == Page.Hire && report != null)
            {
                WatchText.Desk(panel, where, desk, index, report, reviewing, feedback);
                return;
            }
            panel.Begin(page,where,T("暂不可用","Unavailable"),false,false);
            panel.Prompt(log.RequiresReload ? MarketText.Reload : T("没有可核对的记录。","No records to verify."));
        }
    }
}
