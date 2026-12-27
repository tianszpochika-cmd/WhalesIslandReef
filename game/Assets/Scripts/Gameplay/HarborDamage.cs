using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Whalebone.Gameplay.UI;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;
using static Whalebone.Gameplay.UI.MarketText;

namespace Whalebone.Gameplay
{
    /// <summary>船况界面、紧急提示和作业命令。输入只提交意图，船况、危险和落货由受控宿主裁决。</summary>
    public sealed partial class HarborVoyage
    {
        private SaveSystem.SavedHullHost hullHost;
        private HullPanel damagePage;
        private GameObject damageCanvas;
        private int damageClosed=-1;
        private float refreshHull;
        private HullNotice latest;
        private bool wantsRescue;
        private bool HullOpen => damagePage?.Visible==true;
        private bool HullBlocked => hullHost?.NeedsRetry==true || hullHost?.Sunk==true;
        private bool HullLock => HullOpen || HullBlocked || damageClosed==Time.frameCount;

        private void OpenDamage()
        {
            if (hullHost==null || Away) return;
            Neutralize();
            if (damagePage==null)
            {
                damageCanvas=new GameObject("DamageControl",typeof(RectTransform),typeof(Canvas),
                    typeof(CanvasScaler),typeof(GraphicRaycaster));
                var canvas=damageCanvas.GetComponent<Canvas>();
                canvas.renderMode=RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder=77;
                var scaler=damageCanvas.GetComponent<CanvasScaler>();
                scaler.uiScaleMode=CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution=new Vector2(1780,1080);
                scaler.screenMatchMode=CanvasScaler.ScreenMatchMode.Expand;
                damagePage=new HullPanel(damageCanvas.transform,ReadHull,IssueOrder,CloseDamage);
            }
            wantsRescue=false;
            refreshHull=0;
            damagePage.Show();
            instruments.SetMapVisible(true);
        }

        private bool DamageEscape()
        {
            if (damageClosed==Time.frameCount) return true;
            if (!HullOpen) return false;
            CloseDamage();
            return true;
        }

        private void CloseDamage()
        {
            if (!HullOpen) return;
            wantsRescue=false;
            damagePage.Hide();
            damageClosed=Time.frameCount;
            if (instruments) instruments.SetMapVisible(false);
            Neutralize();
        }

        private void IssueOrder(string order)
        {
            if (!HullOpen || InputBlocked || !Application.isFocused || unusable) return;
            var result=order switch
            {
                "pump"=>hullHost.StartWork(HullWork.Pump),
                "patch"=>hullHost.StartWork(HullWork.Patch),
                "tow"=>hullHost.RequestTow(),
                "salvage"=>hullHost.StartWork(HullWork.Salvage),
                _=>HullNotice.Refused
            };
            HullResult(result);
        }

        private void HullResult(HullNotice result)
        {
            if (result==HullNotice.None) return;
            latest=result;
            refreshHull=0;
            if (result==HullNotice.Towed)
            {
                CloseDamage();
                BoardNewShip();
                return;
            }
            if (result==HullNotice.Sunk) wantsRescue=!HullOpen;
            if (result==HullNotice.Breach && boat.Helm==HelmSource.Crew)
            {
                instruments.NotifyText(T("船舱进水！按 G 收回船舵，空格抛锚，H 抢险。",
                    "Taking water! G to retake helm, Space to anchor, H to patch."));
                return;
            }
            if (result==HullNotice.Retry || result==HullNotice.Reload)
            {
                CloseDamage();
                CloseManifest();
                CloseOrders();
                CloseDesk();
                if (crewPanel) crewPanel.Close();
                book?.Close();
                supplies?.Close();
                routes?.CloseMap();
                Neutralize();
            }
            if (!HullOpen) instruments.NotifyText(HullMessage(result));
        }

        private static string HullMessage(HullNotice result) => result switch
        {
            HullNotice.Struck=>T("船体受损。按 H 查船况，回镇修船。","Hull damaged. H to inspect. Repair in town."),
            HullNotice.Breach=>T("船舱进水！空格抛锚，按 H 临时堵漏。","Taking water! Space to anchor, H to patch the leak."),
            HullNotice.Lost=>T("货物滑落海中。按 H 查看最近漂浮物。","Cargo overboard. H to locate the nearest lot."),
            HullNotice.Sunk=>T("船已沉没，货物落海。按 H 请求拖救。","Vessel lost. Cargo adrift. H to request a tow."),
            HullNotice.Working=>T("作业已开始并记录。起锚将中断作业。","Work started and saved. Weighing anchor stops work."),
            HullNotice.Patched=>T("破口已暂时封住。请排水，返港修理。","Leak patched. Pump out the hold and repair in town."),
            HullNotice.Dry=>T("积水已排净。临时修补不恢复耐久。","Bilge dry. A patch does not restore hull integrity."),
            HullNotice.Recovered=>T("这批货物已打捞回舱并保存。","Cargo recovered and saved."),
            HullNotice.Interrupted=>T("作业中断。请检查锚位后重试。","Work stopped. Check your anchorage and try again."),
            HullNotice.Retry=>T("航行记录未写入。按 F5 原地重试。","Save failed. Sailing stopped. F5 to retry."),
            HullNotice.Reload=>T("存档已变更。按 Esc 返回主菜单重新继续。","Save changed. Esc to leave and reload."),
            HullNotice.Refused=>T("条件不符，未执行。请重新核对船况。","Order unavailable. Check the vessel again."),
            _=>T("作业自动保存，可收起本页观察海面。","Work saves automatically. Close to watch the sea.")
        };

        private static string Advice(HullReadings v)
        {
            if (!v.Registered) return T("请在贸易港靠泊并上岸登记航次。\n登记后启用船损和抢险。","Moor at a trading port and register ashore.\nDamage control starts with a registered voyage.");
            if (v.Sunk) return T("请求拖救后船员会带伤返港，船体仅临时封堵。\n货物仍在海上，修整后可出港打捞。",
                "Tow the patched hull and injured crew to port.\nRecover drifting cargo after repairs.");
            if (!v.OnBoard && (v.Water>0 || v.Breached || v.Units>0))
                return T("请先登上母船，再进行抢险或打捞。","Board your ship before starting work.");
            if (v.Breached && v.AutoPump>0) return v.Anchored ?
                T($"泵每秒最多排水 {v.AutoPump} kg。仍须封住破口，防止继续进水。",
                    $"Pump capacity {v.AutoPump} kg/s. Patch the breach even if the bilge stays dry.") :
                T("已装水泵。请先收帆减速，抛锚后临时堵漏。",
                    "The pump is fitted. Slow down and anchor to patch the leak.");
            if (v.Breached) return v.Anchored
                ? T("先用帆布临时堵漏，再排水。\n横倾超过 25° 货物会滑动，超过 45° 可能落海。",
                    "Patch the leak first, then pump.\nCargo slides above 25° and can fall above 45°.")
                : T("收帆减速，按空格抛锚后才能抢修。\n收起面板也会继续进水。",
                    "Lower sail and slow down. Space drops anchor.\nFlooding continues while the panel is closed.");
            if (v.Water>0 && v.AutoPump>0)
                return T($"舱底泵每秒排水 {v.AutoPump} kg。抛锚后可同时手动排水。",
                    $"Pump draining {v.AutoPump} kg/s. Anchor to bail faster by hand.");
            if (v.Water>0) return T("抛锚排水可减轻横倾。清空舱底后再交易或放艇。",
                "Anchor and pump to reduce heel.\nDrain the hold before trading or launching the tender.");
            if (v.Units>0 && !v.HasSpace) return T("货舱剩余空间不足，须为整批漂浮物腾出位置。",
                "Make room for the entire lot before salvage.");
            if (v.Units>0) return T("驶入最近漂浮物 12 米内，抛锚后打捞。\n漂浮物保留三个游戏日，每批只能收回一次。",
                "Anchor within 12 m of the nearest lot.\nEach lot lasts three game days and can be recovered once.");
            if (v.Hull<v.Maximum) return T("回镇靠泊，到集市修复船体。再次碰撞可能冲开补丁。",
                "Repair at the town market.\nAnother impact can reopen a patched leak.");
            return T("避开浅滩和栈桥。接近泊位前提早收帆减速。",
                "Avoid shoals and piers. Lower sail well before port.");
        }

        private HullView ReadHull()
        {
            var v=hullHost.Read();
            if (v==null) return null;
            return new HullView
            {
                Hull=v.Hull,MaxHull=v.Maximum,FloodKg=v.Water,LimitKg=v.Limit,LeakPerSecond=v.Leak,
                Breached=v.Breached,Fitted=v.Fitted,AutoPump=v.AutoPump,
                Side=v.Side,CargoKg=v.CargoKg,AdriftUnits=v.Units,WorkSeconds=v.WorkSeconds,
                Heel=(float)v.Heel,Distance=(float)v.Distance,Sloop=sloop!=null,Patched=v.Patched,
                Sunk=v.Sunk,Anchored=v.Anchored,CanPump=v.CanPump,CanPatch=v.CanPatch,
                CanTow=v.CanTow,CanSalvage=v.CanSalvage,Busy=v.Job!=HullWork.None,Advice=Advice(v),
                Result=latest==HullNotice.Breach && v.Anchored ?
                    T($"已抛锚。撞击速度 {v.SpeedAtImpact*.001f:F1} 米/秒。",$"At anchor. Impact speed {v.SpeedAtImpact*.001f:F1} m/s.")
                    : HullMessage(latest),Bearing=((int)Math.Round(v.Bearing)%360).ToString("000")+"°",
                ActionName=v.Job switch
                {
                    HullWork.Patch=>T("临时堵漏","Patching"), HullWork.Pump=>T("排水","Pumping"),
                    HullWork.Salvage=>T("打捞","Salvaging"), _=>""
                }
            };
        }

        private bool HandleHull()
        {
            if (hullHost==null || Away) return false;
            if (damageClosed==Time.frameCount) return true;
            var keys=Keyboard.current;
            if (HullOpen)
            {
                if (!Application.isFocused || keys!=null && keys.hKey.wasPressedThisFrame) CloseDamage();
                else
                {
                    if (Time.unscaledTime>=refreshHull)
                    {
                        refreshHull=Time.unscaledTime+.12f;
                        damagePage.Refresh();
                    }
                    if (Time.timeScale>0 && !HullBlocked) captain.Move(null);
                }
                return true;
            }
            if (hullHost.NeedsRetry)
            {
                if (!InputBlocked && keys!=null && keys.f5Key.wasPressedThisFrame) SaveProgress();
                return true;
            }
            if (InputBlocked || routes?.Blocking==true || crewPanel && crewPanel.Blocking || book?.Blocking==true ||
                supplies?.Blocking==true || skiff?.Blocking==true) return HullBlocked;
            if (wantsRescue || keys!=null && keys.hKey.wasPressedThisFrame)
            {
                OpenDamage();
                return true;
            }
            return HullBlocked;
        }

        private float hullRefresh, immersion;
        private Transform rescueFocus;
        private HarborFlotsam floatingCargo, deckCargo;

        private void DrawCasualty(WeatherFrame weather)
        {
            if (hullHost==null) return;
            if (deckCargo==null && boat.CargoMass>0) deckCargo=new HarborFlotsam();
            deckCargo?.OnDeck(transform,sloop!=null,boat.CargoMass,hullHost.Heel,weather);
            int units=hullHost.NearestDrift(out var x,out var z,out var distance);
            if (units>0 && floatingCargo==null) floatingCargo=new HarborFlotsam();
            floatingCargo?.Draw(sea,weather,x,z,units,distance);
            if (!hullHost.Sunk || !view) return;
            if (!rescueFocus)
            {
                rescueFocus=new GameObject("RescueFocus").transform;
                rescueFocus.SetPositionAndRotation(new Vector3((float)boat.X,0,(float)boat.Z),
                    Quaternion.Euler(0,(float)boat.Heading,0));
                if (view.TryGetComponent<CameraFollow>(out var follow)) follow.FocusSkiff(rescueFocus);
            }
            // 沉没裁决及货损已提交。镜头留在水面，船体显示缓慢下沉，不再写入任何运动值。
            immersion=Mathf.MoveTowards(immersion,1,Time.deltaTime*.25f);
            float depth=(sloop!=null ? 7.6f : 4.8f)*Mathf.SmoothStep(0,1,immersion);
            transform.position=new Vector3((float)boat.X,(float)boat.Height-depth,(float)boat.Z);
        }
        private void UpdateHullGuide()
        {
            if (hullHost==null || Time.unscaledTime<hullRefresh) return;
            hullRefresh=Time.unscaledTime+.15f;
            string prompt=null;
            if (hullHost.NeedsRetry) prompt=HullMessage(hullHost.RequiresReload ? HullNotice.Reload : HullNotice.Retry);
            else if (hullHost.Sunk) prompt=HullMessage(HullNotice.Sunk);
            else if (hullHost.Unsafe)
            {
                var v=hullHost.Read();
                if (v!=null)
                {
                    string action=v.Job!=HullWork.None ? T($"作业还需 {v.WorkSeconds} 秒",$"Work   {v.WorkSeconds}s")
                        : v.Breached ? boat.IsAnchored ? T("立即堵漏","Patch now") : T("减速抛锚","Slow and anchor")
                        : T("抛锚排水","Anchor and pump");
                    prompt=T($"H 抢险   ·   积水 {v.Water}/{v.Limit} kg   ·   横倾 {v.Heel:F0}°   ·   {action}",
                        $"H Hull   ·   Water {v.Water}/{v.Limit} kg   ·   Heel {v.Heel:F0}°   ·   {action}");
                }
            }
            instruments.DamageHint=prompt;
            instruments.Foundered=hullHost.Sunk;
        }
    }
}
