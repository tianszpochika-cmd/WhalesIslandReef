using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Whalebone.Gameplay.UI;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;

namespace Whalebone.Gameplay
{
    /// <summary>将舵位输入送到船只系统并显示已裁决的状态，不在表现层计算航速或结算。</summary>
    public sealed partial class HarborVoyage : MonoBehaviour
    {
        [SerializeField] private HarborWalker captain;
        [SerializeField] private Transform gangplank;
        [SerializeField] private Transform sail;
        [SerializeField] private Transform tiller;
        [SerializeField] private Light sunlight;
        [SerializeField] private HarborWater water;
        [SerializeField] private HarborInstruments instruments;
        [SerializeField] private int seed = 68;
        [SerializeField] private MarketCounter market;
        [SerializeField] private GameObject skiffPrefab;
        [SerializeField] private AudioClip[] oarSounds;
        private HarborSkiff skiff;
        private bool unusable;
        internal bool Away => skiff?.Away == true;

        private readonly SeaSampler sea = new SeaSampler();
        private WeatherClock clock;
        private FishingBoat boat;
        private Vector3 berth;
        private FishingSail canvas;
        private SloopRig sloop;
        private HarborRefit fittings;
        private Vector3 sailScale;
        private Vector3 sailBase;
        private Quaternion sailRotation;
        private Quaternion tillerRotation;
        private Func<double, double, double, bool> clear;
        private VesselStepResult lastStep;
        private HarborAtmosphere atmosphere;
        [SerializeField] private MarineCatalog marineLife;
        [SerializeField] private LittoralCatalog littoralLife;
        private HarborWildlife wildlife;
        private HarborAudio soundscape;
        private Camera view;
        private bool leaveInputNeutral;
        private Vector2 rowing;
        private HarborCrewPanel crewPanel;

        private HarborRoutes routes;
        private ShipSupplies supplies;
        private CaptainBook book;
        [SerializeField] private Transform tavernBuilding;
        [SerializeField] private Material keeperUniform;
        private HarborTavern tavern;
        internal bool RegisterBeforeTrade() => book == null || book.Register();
        internal bool CapturingInput => unusable || PatrolLock || DeskLock || BattleLock || HullLock || skiff?.Blocking == true || skiff?.PausedForSave == true || book?.Blocking == true || (crewPanel && crewPanel.Blocking) || routes?.Blocking == true || supplies?.Blocking == true;
        internal bool Connected => !Away && routes?.Docked != null && gangplank && gangplank.gameObject.activeInHierarchy;
        internal IslandSite Docked => routes?.Docked;
        internal bool ConsumeEscape() =>
            ManifestEscape() || DeskEscape() || BattleEscape() || DamageEscape() || skiff?.CloseChart() == true || book?.ConsumeEscape() == true || supplies?.ConsumeEscape() == true || routes?.ConsumeEscape() == true;

        private void OnDisable()
        {
            CloseManifest();
            CloseDesk();
            CloseOrders();
            CloseDamage();
            wildlife?.Hide();
            skiff?.CancelInput();
            skiff?.CloseChart();
            if (captain) captain.ReleaseGrip();
            book?.Close();
            routes?.CloseMap();
            supplies?.Close();
        }

        private void OnDestroy()
        {
            manifest?.Dispose();
            cutter?.Dispose();
            ordersDesk?.Dispose();
            orders?.Dispose();
            rival?.Dispose();
            if (damageCanvas) Destroy(damageCanvas);
            if (rescueFocus) Destroy(rescueFocus.gameObject);
            floatingCargo?.Dispose();
            deckCargo?.Dispose();
            fittings?.Dispose();
            wildlife?.Dispose();
            supplies?.Dispose();
        }

        /// <summary>实机验收可核对时钟步数，无需从头重放。</summary>
        public long Tick => clock.Tick;

        private void Start()
        {
            var snapshot = GameState.Voyage;
            berth = transform.position;
            boat = snapshot == null ? new FishingBoat(berth.x, berth.z, 90) : FishingBoat.Restore(snapshot.Boat);
            if (snapshot == null && GameState.CurrentShip != null && GameState.CurrentShip.Cargo.Count > 0 &&
                !boat.SetCargoMass(SaveSystem.GetCargoMassKg(GameState.CurrentShip)))
                throw new InvalidOperationException("无法恢复货舱的实际重量");
            clock = new WeatherClock(snapshot?.Seed ?? seed, snapshot?.Tick ?? 0,
                GameState.CurrentShip?.Climate ?? WeatherModel.Legacy);
            clear = (x,z,heading) => IslandChart.CanOccupy(boat.ShipTypeId,x,z,heading) &&
                (action?.CanMove(x,z,heading)??true) && (patrol?.CanMove(x,z,heading)??true);
            if (boat.ShipTypeId=="sloop")
            {
                if (!market || !market.TransferModel || snapshot==null ||
                    GameState.CurrentShip?.ShipTypeId!=boat.ShipTypeId)
                    throw new InvalidOperationException("单桅船或交船记录缺失");
                sloop=SloopRig.Attach(transform,market.TransferModel,captain);
            }
            else canvas = new FishingSail(sail);
            sailScale = sail.localScale;
            sailBase = sail.localPosition;
            sailRotation = sail.localRotation;
            tillerRotation = tiller.localRotation;
            instruments.Initialize();
            if (GameState.CurrentShip!=null && GameState.CurrentPlayer!=null)
            {
                hullHost=SaveSystem.OpenHullHost(boat,clock,Capture);
                wantsRescue=hullHost.Sunk;
                if (boat.Fitted!=TrialRefit.None)
                    fittings=new HarborRefit(transform,boat.Fitted,sloop!=null);
            }
            soundscape = HarborAudio.Active();
            if (soundscape) soundscape.Follow(captain);
            atmosphere = GetComponent<HarborAtmosphere>();
            if (atmosphere) atmosphere.TavernRoof = tavernBuilding;
            if (marineLife) wildlife = new HarborWildlife(marineLife, gameObject.scene, water, littoralLife, captain);
            view = Camera.main;
            routes = new HarborRoutes(this, boat, market, view, instruments, clock);
            ApplyPose();
            Physics.SyncTransforms();
            try
            {
                if (GameState.CurrentPlayer!=null && GameState.CurrentShip?.ShipTypeId=="small_fishing")
                    skiff = new HarborSkiff(this,captain,boat,clock,sea,skiffPrefab,oarSounds,instruments);
                SyncAccess();
                captain.Initialize(snapshot);
                skiff?.Restore();
            }
            catch (Exception e) when (snapshot?.Skiff!=null)
            {
                FailClosed(e);
                return;
            }
            // 舵权必须和在船舵手相符，加载旧档不能把空岗误作已托管。
            bool crewAtHelm = captain.Steering && boat.Helm == HelmSource.Crew &&
                System.Linq.Enumerable.Count(GameState.CrewAgents, c => c.Role == "helmsman" &&
                    GameState.CurrentShip != null && GameState.CurrentShip.CrewIds.Contains(c.Id)) == 1;
            boat.AssignHelm(!captain.Steering ? HelmSource.None : crewAtHelm ? HelmSource.Crew : HelmSource.Player);
            crewPanel = gameObject.AddComponent<HarborCrewPanel>();
            crewPanel.Bind(captain, boat, clock, instruments);
            if (GameState.CurrentShip != null)
            {
                routes.BindCounters(this, captain);
                if (tavernBuilding && keeperUniform)
                    tavern=new HarborTavern(this,tavernBuilding,keeperUniform,captain,instruments);
                var veteran = System.Linq.Enumerable.FirstOrDefault(GameState.CrewAgents, member =>
                    GameState.CurrentShip.CrewIds.Contains(member.Id) && member.DisplayName == "老水手" &&
                    System.Linq.Enumerable.Contains(member.TraitIds, "trait_old_sailor"));
                if (veteran != null) captain.DressVeteran(veteran.Id);
                captain.RefreshHands();
                supplies = new ShipSupplies(this, captain, boat, instruments, routes.ReefSource);
                if (GameState.CurrentPlayer != null)
                {
                    book = new CaptainBook(this, captain, boat, clock, crewPanel, instruments, supplies);
                    supplies.BindRest(boat,clock);
                    BindEncounter();
                    patrol=SaveSystem.OpenPatrolHost(boat,clock);
                    customs=SaveSystem.OpenTradeHost(boat,Capture,routes.CounterPort);
                }
            }
            Physics.SyncTransforms();
        }

        // 物理现场不满足受控存档的上下艇条件时阻止后续自动写入，仍可 Esc 返回菜单。
        private void FailClosed(Exception e)
        {
            unusable = true;
            skiff?.CancelInput();
            Debug.LogWarning("[Tender] "+e.GetType().Name);
            instruments.NotifyText(MarketText.T("无法确认小艇或落脚点。按 Esc 返回菜单，原档保留。",
                "Cannot verify the tender or landing. Esc to leave. Save preserved."));
        }

        internal void BoardNewShip()
        {
            // 唯一可写快照已是新船。重载失败时也不能让旧物理帧覆盖该档案。
            unusable=true;
            var manager=Whalebone.Core.GameManager.Instance;
            if (manager && (manager.ReloadHarbor() || manager.LoadMainMenu())) return;
            instruments.NotifyText(MarketText.T("交船已保存。请返回主菜单继续。","Ship saved. Continue from the title screen."));
        }

        internal void SyncAccess()
        {
            bool allow = routes?.Docked!=null && !Away && !HullBlocked;
            if (gangplank.gameObject.activeSelf != allow) gangplank.gameObject.SetActive(allow);
        }

        internal static bool InputBlocked => Time.timeScale <= 0 || !Application.isFocused ||
            (Whalebone.Core.GameManager.Instance && Whalebone.Core.GameManager.Instance.IsLoading) ||
            (EventSystem.current && EventSystem.current.currentSelectedGameObject &&
             EventSystem.current.currentSelectedGameObject.GetComponentInParent<InputField>());

        private void Update()
        {
            if (unusable) return;
            if (skiff?.PausedForSave == true)
            {
                if (!InputBlocked && Keyboard.current!=null && Keyboard.current.f5Key.wasPressedThisFrame) SaveProgress();
                return;
            }
            if (skiff?.Expanded == true)
            {
                if (!Application.isFocused || Keyboard.current!=null && Keyboard.current.mKey.wasPressedThisFrame)
                    skiff.CloseChart();
                return;
            }
            if (book?.Visible == true)
            {
                book.HandleInput(Keyboard.current);
                return;
            }
            if (supplies?.Visible == true)
            {
                var key = Keyboard.current;
                if (!Application.isFocused || (key != null && key.bKey.wasPressedThisFrame)) supplies.Close();
                else if (Time.timeScale > 0) captain.Move(null);
                Neutralize();
                return;
            }
            if (routes?.MapOpen == true)
            {
                if (Application.isFocused && Keyboard.current != null && Keyboard.current.mKey.wasPressedThisFrame)
                    routes.CloseMap();
                return;
            }
            if (PatrolInput() || DeskInput() || OrdersInput() || HandleHull()) return;
            if (boat == null || InputBlocked || CapturingInput)
            {
                if (boat != null && Time.timeScale > 0 && CapturingInput) captain.Move(null);
                Neutralize();
                return;
            }
            var keys = Keyboard.current;
            if (keys == null) { Neutralize(); return; }
            if (leaveInputNeutral && (keys.wKey.isPressed || keys.sKey.isPressed || keys.aKey.isPressed ||
                keys.dKey.isPressed || keys.eKey.isPressed || keys.spaceKey.isPressed)) return;
            leaveInputNeutral = false;
            if (hullHost?.Unsafe==true && (keys.kKey.wasPressedThisFrame || keys.fKey.wasPressedThisFrame))
            {
                instruments.NotifyText(MarketText.T("按 H 先处理船险，再交易或放艇。","H to secure the vessel before trade or launch."));
                return;
            }
            if (sloop!=null && keys.kKey.wasPressedThisFrame)
            {
                instruments.NotifyText(MarketText.T("单桅船需靠泊后走跳板。","Moor the sloop and use the gangplank."));
                return;
            }
            if (skiff!=null && (Away || keys.kKey.wasPressedThisFrame))
            {
                if (Away && keys.lKey.wasPressedThisFrame && book!=null)
                {
                    Neutralize();
                    book.Open(false,true);
                    return;
                }
                if (keys.kKey.wasPressedThisFrame) Neutralize();
                skiff.Read(keys);
                if (keys.f5Key.wasPressedThisFrame && !keys.kKey.wasPressedThisFrame) SaveProgress();
                return;
            }
            if ((keys.jKey.wasPressedThisFrame || keys.rKey.wasPressedThisFrame || keys.lKey.wasPressedThisFrame) && book != null)
            {
                Neutralize();
                book.Open(keys.rKey.wasPressedThisFrame, keys.lKey.wasPressedThisFrame);
                return;
            }
            if (keys.bKey.wasPressedThisFrame && supplies != null)
            {
                Neutralize();
                supplies.Open();
                return;
            }
            if (keys.mKey.wasPressedThisFrame)
            {
                Neutralize();
                routes.OpenMap();
                return;
            }
            if (keys.fKey.wasPressedThisFrame)
            {
                Neutralize();
                if (tavern?.Interact(book)==true) return;
                if (supplies != null && Docked == IslandChart.Islet && captain.Mode == "shore")
                    supplies.Interact();
                else routes.Trade();
                return;
            }
            if (keys.tKey.wasPressedThisFrame)
            {
                Neutralize();
                crewPanel.Open();
                return;
            }
            if (keys.gKey.wasPressedThisFrame)
            {
                Neutralize();
                crewPanel.ToggleHelm();
                return;
            }
            if (keys.eKey.wasPressedThisFrame)
            {
                if (!captain.Steering && !captain.AtHelm) instruments.Notify("helm_far");
                else if (captain.Steering && !boat.IsAnchored) instruments.Notify("anchor_first");
                else
                {
                    rowing = Vector2.zero;
                    if (captain.Steering && boat.Helm == HelmSource.Crew) crewPanel.RelieveDuty();
                    captain.TakeHelm(!captain.Steering);
                    boat.AssignHelm(captain.Steering ? HelmSource.Player : HelmSource.None);
                    book?.SyncDuty();
                    leaveInputNeutral = true;
                    return;
                }
            }
            if (captain.Steering && boat.Helm == HelmSource.Player)
            {
                int turn = (keys.dKey.isPressed ? 1 : 0) - (keys.aKey.isPressed ? 1 : 0);
                int direction = (keys.wKey.isPressed ? 1 : 0) - (keys.sKey.isPressed ? 1 : 0);
                rowing = keys.shiftKey.isPressed ? new Vector2(turn, direction) : Vector2.zero;
                boat.Command(HelmSource.Player, VesselCommand.Rudder, keys.shiftKey.isPressed ? 0 : turn);
                if (direction != 0 && !keys.shiftKey.isPressed)
                    boat.Command(HelmSource.Player, VesselCommand.Sail,
                        Mathf.Clamp01((float)boat.Sail + direction * Time.deltaTime * .65f));
                if (keys.spaceKey.wasPressedThisFrame)
                {
                    var result = boat.Command(HelmSource.Player,
                        boat.IsAnchored ? VesselCommand.WeighAnchor : VesselCommand.DropAnchor);
                    if (result == VesselCommandResult.TooFast) instruments.Notify("reduce_speed");
                }
            }
            captain.Move(keys);
            if (keys.f5Key.wasPressedThisFrame) SaveProgress();
        }

        private void Neutralize()
        {
            skiff?.CancelInput();
            if (!HullBlocked && captain && captain.Steering && boat?.Helm == HelmSource.Player) boat.Command(HelmSource.Player, VesselCommand.Rudder, 0);
            rowing = Vector2.zero;
            leaveInputNeutral = true;
        }

        private void FixedUpdate()
        {
            if (boat == null || unusable || HullBlocked || skiff?.PausedForSave==true) return;
            if (boat.Helm == HelmSource.Crew && (!crewPanel || !crewPanel.HasHelmsman))
            {
                if (crewPanel) crewPanel.RelieveDuty();
                else boat.AssignHelm(captain.Steering ? HelmSource.Player : HelmSource.None);
            }
            if (captain.Steering && rowing.sqrMagnitude > 0 && !InputBlocked && !CapturingInput)
            {
                double effort = supplies?.OarPower ?? 1;
                var result = boat.Row(HelmSource.Player, rowing.y, rowing.x, effort);
                if (result != VesselCommandResult.Applied) instruments.Notify("row_blocked");
            }
            var next = clock.Next;
            lastStep = boat.Step(next, sea, clear);
            if (lastStep == VesselStepResult.InvalidEnvironment || lastStep == VesselStepResult.OutOfSequence)
                return;
            clock.Advance();
            ApplyPose();
            if (Away)
            {
                if (InputBlocked || CapturingInput) skiff.CancelInput();
                try { skiff.Step(supplies?.OarPower ?? 1); }
                catch (InvalidOperationException e) { FailClosed(e); return; }
            }
            book?.StepWatch();
            if (hullHost!=null)
            {
                var notice=hullHost.Step();
                if (notice==HullNotice.Refused) { FailClosed(new InvalidOperationException("船况未同步")); return; }
                if (notice!=HullNotice.None)
                {
                    HullResult(notice);
                    if (HullBlocked) { ApplyPose(); return; }
                }
            }
            supplies?.Step();
            book?.StepEvents();
            supplies?.StepRest();
            book?.StepPassage();
        }

        private void ApplyPose()
        {
            Quaternion attitude = Quaternion.Euler(0, (float)boat.Heading, 0) *
                Quaternion.Euler(-(float)boat.Pitch, 0, -(float)(hullHost?.Heel ?? boat.Roll));
            transform.SetPositionAndRotation(new Vector3((float)boat.X, (float)boat.Height, (float)boat.Z),
                attitude * Quaternion.Euler(0, -90, 0));
            // 保留一块与船绑定的动态跳板。连接位置取真实泊位，导航选择不参与停靠裁决。
            routes.Step(clock.Tick);
            var site = routes.Docked ?? routes.Nearest;
            berth = new Vector3((float)site.MoorX(boat.ShipTypeId), 0, (float)site.MoorZ(boat.ShipTypeId));
            bool connected = routes.Docked != null && !Away;
            SyncAccess();
            if (connected)
            {
                // 两端各自落在栈桥与甲板之内，随吃水和泊位偏差调整长度与坡度。
                Vector3 foot = new Vector3((float)site.FootX, .508f, (float)site.FootZ);
                Vector3 end = sloop==null ? transform.TransformPoint(-.86f,.518f,-.47f)
                    : transform.TransformPoint(-1.15f,1.21f,-1.63f);
                Vector3 span = end - foot;
                Quaternion tilt = Quaternion.LookRotation(span);
                gangplank.SetPositionAndRotation((foot + end) * .5f - tilt * Vector3.up * .035f, tilt);
                gangplank.localScale = new Vector3(1.15f, .07f, span.magnitude);
            }
            if (sloop!=null)
            {
                sloop.Apply(boat.Sail,boat.TrimDegrees,boat.Rudder);
                return;
            }
            sail.localPosition = sailBase;
            sail.localRotation = Quaternion.Euler(0, (float)(boat.TrimDegrees * boat.Sail), 0) * sailRotation;
            var weather = clock.Current;
            var apparent = new Vector3((float)(weather.WindEast - boat.VelocityEast), 0,
                (float)(weather.WindNorth - boat.VelocityNorth));
            if (!canvas.Render((float)boat.Sail, Vector3.Dot(apparent, sail.forward), weather.Tick))
            {
                // 旧 FBX 没有形态键，保留原来的收放显示。
                var scale = sailScale;
                scale.y *= Mathf.Lerp(.045f, 1f, (float)boat.Sail);
                sail.localScale = scale;
            }
            tiller.localRotation = Quaternion.Euler(0, (float)boat.Rudder * 35f, 0) * tillerRotation;
        }

        private void LateUpdate()
        {
            if (boat == null || unusable) return;
            var weather = clock.Current;
            if (!view) view = Camera.main;
            DrawCasualty(weather);
            fittings?.Draw(weather,hullHost.FloodKg);
            if (atmosphere) atmosphere.RenderFrame(weather, sunlight, view);
            float along = Vector3.Dot(new Vector3((float)boat.VelocityEast, 0, (float)boat.VelocityNorth),
                transform.right);
            if (skiff?.Rowing==true)
            {
                var craft=skiff.Session;
                var forward=skiff.Hull.forward;
                float metresPerSecond=(float)(craft.VelocityEast*forward.x+craft.VelocityNorth*forward.z);
                water.RenderFrame(weather,sea,skiff.Hull.position,forward,metresPerSecond*.46f);
            }
            else water.RenderFrame(weather, sea, transform.position, transform.right, along);
            wildlife?.Show(weather,sea,boat,captain.transform.position);
            if (soundscape) soundscape.RenderFrame(weather, boat, berth, transform.position);
            skiff?.Draw();
            supplies?.Draw(weather);
            tavern?.Show(weather);
            if (DeskOpen && (HullBlocked || Engaged)) CloseDesk();
            DrawEncounter();
            DrawPatrol();
            UpdateHullGuide();
            instruments.Refresh(boat, weather, captain, lastStep, routes.Nearest, routes.Docked, routes.Destination);
        }

        internal VoyageSnapshot Capture()
        {
            if (unusable) throw new InvalidOperationException("未恢复小艇现场");
            var pos = captain.transform.localPosition;
            return new VoyageSnapshot(clock.Seed, clock.Tick, boat.ExportSnapshot(), captain.Mode,
                pos.x, pos.y, pos.z, captain.transform.localEulerAngles.y % 360,skiff?.Capture());
        }

        /// <summary>将同一帧物理状态和相对甲板位置交给存档域统一提交。</summary>
        public bool SaveProgress()
        {
            try
            {
                if (hullHost?.NeedsRetry==true)
                {
                    var verdict=hullHost.Retry();
                    HullResult(verdict);
                    return verdict!=HullNotice.Retry && verdict!=HullNotice.Reload && verdict!=HullNotice.Refused;
                }
                if (hullHost?.Sunk==true) return !SaveSystem.ChangedOnDisk();
                bool recovered=skiff?.PausedForSave==true && !Away;
                SaveSystem.SaveVoyage(Capture());
                skiff?.Saved();
                if (recovered) book?.RefreshPassage();
                supplies?.Reload();
                instruments.Notify("saved");
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Voyage] " + e.GetType().Name);
                instruments.Notify("save_failed");
                return false;
            }
        }
    }
}
