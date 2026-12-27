using UnityEngine;
using UnityEngine.InputSystem;
using Whalebone.Gameplay.UI;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;
using static Whalebone.Gameplay.UI.MarketText;

namespace Whalebone.Gameplay
{
    public sealed partial class HarborVoyage
    {
        private SaveSystem.PatrolHost patrol;
        private HarborPatrol cutter;
        private BoardingNotice manifest;
        private PatrolResult watchedPatrol;
        private PatrolReply choice;
        private int patrolClosed=-1;
        private float confirmAfter,refreshManifest;
        private string patrolMessage;
        private bool ManifestOpen=>manifest?.Visible==true;
        private bool PatrolLock=>ManifestOpen || patrol?.Held==true || patrolClosed==Time.frameCount;

        private bool ManifestEscape()
        {
            if (!ManifestOpen) return patrolClosed==Time.frameCount;
            CloseManifest();
            return true;
        }

        private void CloseManifest()
        {
            if (!ManifestOpen) return;
            choice=PatrolReply.None;
            manifest.Hide();
            patrolClosed=Time.frameCount;
            if (instruments) instruments.SetMapVisible(false);
            Neutralize();
        }

        private void RefreshManifest()
        {
            if (!patrol.Active || HullBlocked) { CloseManifest(); return; }
            if (!patrol.MayBoard) choice=PatrolReply.None;
            manifest.Draw(patrol,Tick,choice,Time.unscaledTime>=confirmAfter,patrolMessage);
            refreshManifest=Time.unscaledTime+.075f;
        }

        private void ReceiveOrder(string key)
        {
            if (!ManifestOpen || InputBlocked || unusable || !patrol.Active || HullBlocked) return;
            if (key=="Close") { CloseManifest(); return; }
            if (!patrol.MayBoard) return;
            patrolMessage="";
            if (key=="Cancel") choice=PatrolReply.None;
            else if (key=="Pay" || key=="Wait")
            {
                if (key=="Pay" && !patrol.CanPay) return;
                choice=key=="Pay"?PatrolReply.Pay:PatrolReply.Wait;
                confirmAfter=Time.unscaledTime+.45f;
            }
            else if (key=="Papers" || key=="Confirm" && choice!=PatrolReply.None && Time.unscaledTime>=confirmAfter)
            {
                if (!patrol.Request(key=="Papers"?PatrolReply.Papers:choice))
                    patrolMessage=T("船位或港令已变，请重新核对。","Position or orders changed. Review again.");
                choice=PatrolReply.None;
            }
            RefreshManifest();
        }

        private bool PatrolInput()
        {
            if (patrol==null) return false;
            if (!patrol.Active || HullBlocked)
            {
                CloseManifest();
                return false;
            }
            var key=Keyboard.current;
            bool toggle=key!=null && key.nKey.wasPressedThisFrame;
            if (ManifestOpen)
            {
                if (toggle || !Application.isFocused) CloseManifest();
                else if (!InputBlocked && !patrol.Waiting && key!=null && key.f5Key.wasPressedThisFrame)
                    patrolMessage=SaveProgress()?T("巡查进度已保存。","Inspection saved."):T("保存失败。","Save failed.");
                Neutralize();
                return true;
            }
            if (InputBlocked || HullLock || routes?.Blocking==true || crewPanel && crewPanel.Blocking ||
                book?.Blocking==true || supplies?.Blocking==true) return patrol.Held;
            if (toggle)
            {
                Neutralize();
                patrolMessage="";
                manifest??=new BoardingNotice(ReceiveOrder);
                instruments.SetMapVisible(true);
                RefreshManifest();
                return true;
            }
            if (patrol.Held)
            {
                if (key!=null && key.f5Key.wasPressedThisFrame) SaveProgress();
                Neutralize();
                return true;
            }
            if (key!=null && (key.eKey.wasPressedThisFrame || key.kKey.wasPressedThisFrame ||
                key.vKey.wasPressedThisFrame || key.rKey.wasPressedThisFrame || key.fKey.wasPressedThisFrame ||
                key.tKey.wasPressedThisFrame || key.gKey.wasPressedThisFrame && !patrol.Delegated))
            {
                instruments.NotifyText(T("先完成巡查。按 N 查看信号。","N for the inspection signal."));
                Neutralize();
                return true;
            }
            return false;
        }

        private void DrawPatrol()
        {
            if (patrol==null) return;
            if (watchedPatrol!=patrol.Result)
            {
                bool justEnded=watchedPatrol is PatrolResult.Hailed or PatrolResult.Held;
                watchedPatrol=patrol.Result;
                if (patrol.Active)
                {
                    CloseDesk();
                    CloseOrders();
                    if (!patrol.Held) instruments.NotifyText(T("黄黑号旗！减速抛锚，按 N 查看巡查。","Patrol signal! Slow down, anchor and press N."));
                }
                if (justEnded && !HullBlocked)
                {
                    book.RefreshPassage();
                    var news=patrol.Result switch
                    {
                        PatrolResult.Paid=>T($"查扣 {patrol.Pieces} 件，缴罚 {patrol.Fine} 银币。准予离开。",
                            $"{patrol.Pieces} seized. Paid {patrol.Fine} silver. Free to sail."),
                        PatrolResult.Cleared=>T("货单核准，准予离开。","Papers in order. Free to sail."),
                        PatrolResult.Served=>T("留置结束。空格起锚。","Released. Space to weigh anchor."),
                        PatrolResult.Held=>T("已扣下禁运品，留船等候。","Goods seized. Remain on board."),
                        _=>T("巡船已收起信号。","Patrol signal lowered.")
                    };
                    instruments.NotifyText(news);
                }
                refreshManifest=0;
            }
            if (patrol.Vessel!=null && market && market.TransferModel)
            {
                cutter??=new HarborPatrol(market.TransferModel,captain.SailorVisual,captain.StandAnimation);
                cutter.Draw(patrol.Vessel,clock.Current,patrol.Flag,patrol.Active,!patrol.Active);
            }
            if (!patrol.Active || HullBlocked) { CloseManifest(); return; }
            if (ManifestOpen && Time.unscaledTime>=refreshManifest) RefreshManifest();
            if (!Engaged)
                instruments.BattleHint=patrol.Held?
                    T($"船上留置    {(patrol.ReleaseAt-Tick+49)/50} 秒    ·    N 查看    ·    F5 保存",
                        $"Under guard    {(patrol.ReleaseAt-Tick+49)/50} s    ·    N Orders   F5 Save"):
                    patrol.Delegated?T("巡船示警    ·    G 收回舵权    ·    N 查验","Patrol    ·    G Retake helm    ·    N Inspection"):
                    T($"巡船 {patrol.Range:F0} 米    ·    减速抛锚    ·    N 登检    ·    F5 保存",
                        $"Patrol {patrol.Range:F0} m    ·    Slow and anchor    ·    N Inspection    ·    F5 Save");
        }
    }
}
