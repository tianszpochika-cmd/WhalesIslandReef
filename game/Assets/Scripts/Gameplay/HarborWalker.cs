using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Animations;
using UnityEngine.Playables;
using Whalebone.Systems.Save;
using Whalebone.Systems.Navigation;

namespace Whalebone.Gameplay
{
    /// <summary>灰盒的走跑、地面约束和登离舵位。甲板上的位置随船根运动。</summary>
    public sealed class HarborWalker : MonoBehaviour
    {
        [SerializeField] private Transform ship;
        [SerializeField] private Transform sailor;
        [SerializeField] private Transform helm;
        [SerializeField] private Collider[] walkable;
        [SerializeField] private AnimationClip idle;
        internal Transform SailorVisual => sailor;
        internal AnimationClip StandAnimation => idle;
        [SerializeField] private AnimationClip walk;
        [SerializeField] private AnimationClip run;
        [SerializeField] private CameraFollow follow;
        [SerializeField] private Mesh veteranMesh;
        [SerializeField] private Material veteranLinen;
        [SerializeField] private Material veteranDetail;
        [SerializeField] private Sprite veteranPortrait;
        [SerializeField] private Mesh captainMesh;
        [SerializeField] private Material captainCoat;
        [SerializeField] private Material captainDetail;
        [SerializeField] private Sprite captainPortrait;
        internal Sprite CaptainPortrait => captainPortrait;
        [SerializeField] private Mesh traderMesh;
        [SerializeField] private Material traderApron;
        [SerializeField] private Material traderDetail;
        [SerializeField] private Sprite traderPortrait;
        internal Sprite TraderPortrait => traderPortrait;
        private string veteranId;
        private SloopRig sloop;
        private SloopTillerGrip sloopGrip;
        private readonly System.Collections.Generic.List<Transform> sloopCrew =
            new System.Collections.Generic.List<Transform>();

        // 船根与母船快照的参照系保持一致。岸上、栈桥和独立跳板的行走面原样保留。
        internal void InstallSloop(Transform root, SloopRig rig)
        {
            if (ship != root || !sailor || !helm || sloop != null || model || motion.IsValid())
                throw new System.InvalidOperationException("船长必须在初始化前绑定纵帆船");
            var floors = new System.Collections.Generic.List<Collider>(walkable.Length + rig.Deck.Length);
            foreach (var surface in walkable)
                if (surface && !surface.transform.IsChildOf(root)) floors.Add(surface);
            floors.AddRange(rig.Deck);
            Vector3 lift = ship.up * (ship.InverseTransformPoint(sailor.position).y -
                                      ship.InverseTransformPoint(helm.position).y);
            var place = rig.Station(0);
            sailor.SetPositionAndRotation(place.position + lift, place.rotation);
            walkable = floors.ToArray();
            helm = rig.Helm;
            sloop = rig;
        }
        private readonly System.Collections.Generic.HashSet<string> hands =
            new System.Collections.Generic.HashSet<string>();

        internal Sprite PortraitFor(string actorId)
            => !string.IsNullOrEmpty(veteranId) && veteranId == actorId ? veteranPortrait : null;
        private Transform model;
        internal Transform Rig => model;
        // 岸上动物只允许落在已登记的岛屿网格。甲板、栈桥、箱子与树冠都不能充当沙滩。
        internal bool IslandSurface(Collider hit) => hit is MeshCollider && walkable!=null &&
            System.Array.IndexOf(walkable,hit)>=0 && (!ship || !hit.transform.IsChildOf(ship));
        internal bool OnSkiff { get; private set; }
        internal System.Action ResetRowing;
        internal Transform RightHand { get; private set; }
        private Transform thumb, indexFinger;
        private LimitedGrip pose;
        private CaptainFooting footing;

        internal void ReleaseGrip() => pose?.Restore();

        internal void HoldTorch(Transform handle)
        {
            var axis = (Vector3.up + .66f*transform.right + .4f*transform.forward).normalized;
            var point = TorchGrip;
            if (pose != null && pose.Apply(axis,transform.right))
            {
                axis = pose.Axis;
                point = pose.Handle;
            }
            handle.SetPositionAndRotation(point,Quaternion.FromToRotation(Vector3.up,axis));
        }

        internal Vector3 TorchGrip => thumb && indexFinger ?
            Vector3.Lerp(indexFinger.position,thumb.position,.35f)+.03f*(transform.right+transform.forward) :
            RightHand.position;
        internal bool CanSprint { get; set; } = true;
        private PlayableGraph motion;
        private AnimationMixerPlayable mixer;
        private AnimationClipPlayable sailorIdle;
        private readonly System.Collections.Generic.List<AnimationClipPlayable> merchantClips =
            new System.Collections.Generic.List<AnimationClipPlayable>();
        private AnimationClipPlayable[] clips;
        private int activeClip;
        private float stride;
        private bool onBoards;
        internal event System.Action<Vector3> WoodStep;
        internal System.Func<bool> CanBoard;
        private Vector3 modelOffset;
        private readonly RaycastHit[] hits = new RaycastHit[12];
        private readonly Collider[] obstacles = new Collider[16];

        /// <summary>驾驶和步行互斥。登船后以甲板局部坐标保存。</summary>
        public bool Steering { get; private set; }
        internal string Mode => OnSkiff ? "skiff" : Steering ? "helm" : OnDeck ? "deck" : "shore";
        private bool OnDeck => transform.parent == ship;
        internal bool AtHelm => OnDeck && Vector3.Distance(transform.position, helm.position) < .88f;

        internal void Initialize(VoyageSnapshot saved)
        {
            var visual = Instantiate(sailor.gameObject, transform);
            visual.name = "ph_captain";
            model = visual.transform;
            model.localRotation = Quaternion.identity;
            var bones = model.GetComponentsInChildren<Transform>(true);
            pose = LimitedGrip.Bind(bones);
            if (sloop != null) sloopGrip = new SloopTillerGrip(model, sloop.Tiller, bones);
            foreach (var bone in bones)
            {
                string label = bone.name.Substring(bone.name.LastIndexOf(':')+1);
                if (label == "RightHand") RightHand = bone;
                else if (label == "RightHandIndex1") indexFinger = bone;
                else if (label == "RightHandThumb1") thumb = bone;
            }
            modelOffset = Vector3.up * (ship.InverseTransformPoint(sailor.position).y - ship.InverseTransformPoint(helm.position).y);
            model.localPosition = modelOffset;
            Dress(model, captainMesh, captainCoat, captainDetail, "CaptainDisplay");
            footing = new CaptainFooting(transform, bones, walkable);
            BindMotion();

            Vector3 spawn = transform.position;
            if (saved?.Mode == "skiff")
            {
                // 身份与母船由已恢复的小艇会话核对，不能退回母船舵位。
                Play(idle,0);
                return;
            }
            if (saved != null)
            {
                if (saved.Mode != "shore") transform.SetParent(ship, false);
                transform.localPosition = new Vector3((float)saved.X, (float)saved.Y, (float)saved.Z);
                transform.localRotation = Quaternion.Euler(0, (float)saved.Yaw, 0);
                Steering = saved.Mode == "helm";
                bool deck = saved.Mode != "shore";
                // 快照可能来自另一版码头。只有在相同参照系中找到支撑时才接受原站位。
                if (Steering || !TryStep(transform.position) || OnDeck != deck)
                {
                    if (saved.Skiff != null)
                        throw new System.InvalidOperationException("小艇岸点失去支撑，保留原档");
                    transform.SetParent(deck ? ship : null, false);
                    if (deck) transform.position = helm.position;
                    else
                    {
                        // 岸上旧站位已被新建筑阻挡时，只在该岛已验收的斜坡下寻找支撑。
                        var site = IslandChart.Find(saved.ShoreId);
                        transform.position = site == null ? spawn :
                            new Vector3((float)site.LandingX, .28f, (float)site.LandingZ);
                        if (!TryStep(transform.position) || OnDeck)
                            throw new System.InvalidOperationException("本岛没有可用的岸上恢复点");
                    }
                    transform.localRotation = Quaternion.Euler(0, deck ? 90 : 0, 0);
                }
            }
            follow.Focus(Steering ? ship : transform, Steering);
            Play(idle, 0);
        }

        internal void TakeHelm(bool steering)
        {
            sloopGrip?.Restore();
            Steering = steering;
            if (steering)
            {
                transform.position = helm.position;
                transform.localRotation = Quaternion.Euler(0, 90, 0);
            }
            follow.Focus(steering ? ship : transform, steering);
        }

        internal void Move(Keyboard keys)
        {
            if (OnSkiff || Steering || keys == null)
            {
                Play(idle, Time.deltaTime);
                return;
            }

            Vector3 shift = new Vector3((keys.dKey.isPressed ? 1 : 0) - (keys.aKey.isPressed ? 1 : 0),
                0, (keys.wKey.isPressed ? 1 : 0) - (keys.sKey.isPressed ? 1 : 0));
            if (shift.sqrMagnitude == 0)
            {
                Play(idle, Time.deltaTime);
                return;
            }
            Vector3 forward = Vector3.ProjectOnPlane(follow.transform.forward, Vector3.up).normalized;
            Vector3 heading = Quaternion.LookRotation(forward) * shift.normalized;
            bool sprint = keys.shiftKey.isPressed && CanSprint;
            float speed = sprint ? 3.5f : 1.65f;
            float remaining = speed * Mathf.Min(Time.deltaTime, .1f);
            float travelled = 0;
            // 分段探地，避免一次低帧跨过水隙或窄栏杆。
            while (remaining > 0)
            {
                float step = Mathf.Min(remaining, .07f);
                var displacement = heading * step;
                if (!TryStep(transform.position + displacement))
                {
                    // 斜走贴近舱口时保留沿舷方向的分量，仍使用同一套探地、舷栏与船员碰撞规则。
                    if (sloop == null || !OnDeck || !SlideOnDeck(displacement, out displacement)) break;
                }
                travelled += displacement.magnitude;
                remaining -= step;
            }
            stride = onBoards ? stride + travelled : 0;
            if (stride >= (sprint ? .92f : .72f))
            {
                stride = 0;
                WoodStep?.Invoke(transform.position);
            }
            Vector3 up = OnDeck ? ship.up : Vector3.up;
            var facing = Quaternion.LookRotation(Vector3.ProjectOnPlane(heading, up), up);
            transform.rotation = Quaternion.RotateTowards(transform.rotation, facing, 540 * Time.deltaTime);
            Play(travelled > 0 ? (sprint ? run : walk) : idle, travelled > 0 ? travelled / speed : Time.deltaTime);
        }

        private bool SlideOnDeck(Vector3 movement, out Vector3 slide)
        {
            Vector3 axis = Vector3.ProjectOnPlane(ship.right, Vector3.up).normalized;
            var along = Vector3.Project(movement, axis);
            var across = movement - along;
            bool longitudinal = along.sqrMagnitude >= across.sqrMagnitude;
            slide = longitudinal ? along : across;
            if (slide.sqrMagnitude > 1e-7f && TryStep(transform.position + slide)) return true;
            slide = longitudinal ? across : along;
            return slide.sqrMagnitude > 1e-7f && TryStep(transform.position + slide);
        }

        private bool TryStep(Vector3 point)
        {
            if (!Support(ref point,out var surface)) return false;
            bool boarding = surface.IsChildOf(ship);
            if (boarding && !OnDeck && CanBoard != null && !CanBoard()) return false;
            onBoards = !surface.TryGetComponent<MeshCollider>(out _);
            if (OnDeck != boarding) transform.SetParent(boarding ? ship : null,true);
            transform.position = point;
            return true;
        }

        private bool Support(ref Vector3 point, out Transform surface)
        {
            int count = Physics.RaycastNonAlloc(point + Vector3.up * .34f, Vector3.down, hits, .72f,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            float best = float.PositiveInfinity;
            surface = null;
            for (int i = 0; i < count; i++)
            {
                if (hits[i].distance >= best || System.Array.IndexOf(walkable, hits[i].collider) < 0) continue;
                best = hits[i].distance;
                surface = hits[i].transform;
                point.y = hits[i].point.y;
            }
            if (surface == null || point.y < .06f || sailor.gameObject.activeSelf && Vector3.Distance(sailor.position, point) < .52f) return false;
            if (sloop != null && surface.IsChildOf(ship))
                foreach (var hand in sloopCrew)
                    if (hand && hand.gameObject.activeSelf && (hand.position - point).sqrMagnitude < .44f * .44f)
                        return false;
            int blocked = Physics.OverlapCapsuleNonAlloc(point + Vector3.up * .32f, point + Vector3.up * 1.5f,
                .23f, obstacles, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < blocked; i++)
                if (System.Array.IndexOf(walkable, obstacles[i]) < 0) return false;
            return true;
        }

        // 放艇和返艇共用实际行走面的探地与碰撞过滤。预检不会改动船长父节点或脚步音效。
        internal bool CanCross(SkiffGate gate)
        {
            var foot = gate.Foot;
            bool deck = foot.Surface == SkiffSurface.MotherDeck;
            var start = new Vector3((float)foot.X,(float)foot.Y,(float)foot.Z);
            if (deck) start = ship.TransformPoint(start);
            var support = start;
            if (!Support(ref support,out var surface) || surface.IsChildOf(ship)!=deck ||
                Mathf.Abs(start.y-support.y)>.10f) return false;
            // 目标小艇无碰撞组件。这里核对船员胸前到艇边以及水上预留空间，忽略水下桩基。
            var target = new Vector3((float)gate.Water.X,.92f,(float)gate.Water.Z);
            if (Physics.Linecast(start+Vector3.up,target,Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore)) return false;
            return !Physics.CheckBox(target-Vector3.up*.38f,new Vector3(.43f,.30f,1.04f),
                Quaternion.Euler(0,(float)gate.Water.Heading,0),Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore);
        }

        internal void SeatIn(Transform skiff)
        {
            Steering=false;
            OnSkiff=true;
            stride=0;
            transform.SetParent(skiff,false);
            transform.SetLocalPositionAndRotation(Vector3.zero,Quaternion.identity);
            Play(idle,0);
            follow.FocusSkiff(skiff);
        }

        internal void StepOff(SkiffFoot destination)
        {
            ResetRowing?.Invoke();
            OnSkiff=false;
            Steering=false;
            bool deck=destination.Surface==SkiffSurface.MotherDeck;
            transform.SetParent(deck ? ship : null,false);
            transform.SetLocalPositionAndRotation(new Vector3((float)destination.X,(float)destination.Y,
                (float)destination.Z),Quaternion.Euler(0,(float)destination.Yaw,0));
            Play(idle,0);
            follow.Focus(transform,false);
        }

        // FBX 是 Generic 动画。通过 Animator 绑定曲线，船长位移只由探地和船体驱动。
        private void BindMotion()
        {
            motion = PlayableGraph.Create("Harbor locomotion");
            motion.SetTimeUpdateMode(DirectorUpdateMode.Manual);
            mixer = AnimationMixerPlayable.Create(motion, 3);
            clips = new[] { AnimationClipPlayable.Create(motion, idle),
                AnimationClipPlayable.Create(motion, walk), AnimationClipPlayable.Create(motion, run) };
            for (int i = 0; i < clips.Length; i++) motion.Connect(clips[i], 0, mixer, i);
            mixer.SetInputWeight(0, 1);
            AnimationPlayableOutput.Create(motion, "Captain", BindRig(model)).SetSourcePlayable(mixer);
            sailorIdle = AnimationClipPlayable.Create(motion, idle);
            AnimationPlayableOutput.Create(motion, "Sailor", BindRig(sailor)).SetSourcePlayable(sailorIdle);
            sailorIdle.SetTime(idle.length * .4);
            motion.Play();
        }

        // 商户与船员只有外观骨架共用。没有船员身份，也不会写入船员名册或对话记忆。
        internal void StaffCounter(Transform counter, bool village)
        {
            if (!counter || !motion.IsValid()) return;
            var trader = Instantiate(sailor.gameObject, counter).transform;
            trader.name = "ph_harbor_merchant";
            trader.localPosition = modelOffset + new Vector3(0, 0, .08f);
            trader.localRotation = Quaternion.Euler(0, 180, 0);
            if (Dress(trader,traderMesh,traderApron,traderDetail,"TraderDisplay") && village)
            {
                var dye = new MaterialPropertyBlock();
                dye.SetColor("_BaseColor",new Color(.168f,.569f,.545f));
                trader.Find("Human_Mesh/TraderDisplay").GetComponent<SkinnedMeshRenderer>().SetPropertyBlock(dye,0);
            }
            StaffIdle(trader,.82);
        }

        private void StaffIdle(Transform rig,double speed)
        {
            var clip=AnimationClipPlayable.Create(motion,idle);
            merchantClips.Add(clip);
            AnimationPlayableOutput.Create(motion,rig.name,BindRig(rig)).SetSourcePlayable(clip);
            clip.SetTime(idle.length*((.74+merchantClips.Count*.08)%1));
            clip.SetSpeed(speed);
        }

        // 酒馆工作人员只做场景接待，不计入船员或工资名册。节点已经带朝向与阻挡。
        internal void StaffTavern(Transform bar, Transform porch, Material detail)
        {
            Transform Staff(Transform spot,string label)
            {
                var modelRoot=Instantiate(sailor.gameObject,spot).transform;
                modelRoot.name=label;
                modelRoot.SetLocalPositionAndRotation(modelOffset,Quaternion.identity);
                return modelRoot;
            }
            var keeper=Staff(bar,"Innkeeper");
            var tint=new MaterialPropertyBlock();
            if (Dress(keeper,traderMesh,traderApron,detail,"InnkeeperDisplay"))
            {
                tint.SetColor("_BaseColor",new Color(.13f,.34f,.55f));
                keeper.Find("Human_Mesh/InnkeeperDisplay").GetComponent<SkinnedMeshRenderer>().SetPropertyBlock(tint,0);
            }
            StaffIdle(keeper,.88);
            var greeter=Staff(porch,"DoorKeeper");
            tint.SetColor("_BaseColor",new Color(.51f,.19f,.12f));
            greeter.Find("Human_Mesh").GetComponent<SkinnedMeshRenderer>().SetPropertyBlock(tint,0);
            StaffIdle(greeter,.73);
        }

        /// <summary>先完成所有通用模型克隆，再只给当前船上的老水手装配原创蒙皮和肖像。</summary>
        internal void DressVeteran(string id)
        {
            if (string.IsNullOrWhiteSpace(id) || !sailor) return;
            if (veteranPortrait && Dress(sailor,veteranMesh,veteranLinen,veteranDetail,"VeteranDisplay"))
                veteranId = id;
        }

        private static bool Dress(Transform figure, Mesh mesh, Material coat, Material detail, string label)
        {
            var renderer = figure.Find("Human_Mesh")?.GetComponent<SkinnedMeshRenderer>();
            if (!renderer || !mesh || !coat || !detail || mesh.subMeshCount != 2 ||
                mesh.bindposes.Length != renderer.bones.Length)
            {
                Debug.LogWarning("[Crew] Incomplete rig for " + label);
                return false;
            }
            // 原人物与新版顶点格式不同。保留旧网格不切换缓冲区，独立渲染器共享当前骨骼动画。
            var skin = new GameObject(label, typeof(SkinnedMeshRenderer));
            skin.transform.SetParent(renderer.transform, false);
            skin.layer = renderer.gameObject.layer;
            var next = skin.GetComponent<SkinnedMeshRenderer>();
            next.enabled = false;
            next.rootBone = renderer.rootBone;
            next.bones = renderer.bones;
            next.quality = renderer.quality;
            next.sharedMesh = mesh;
            next.sharedMaterials = new[] { coat, detail };
            // 使用烘焙过的全部 282 帧测量范围（Hips 坐标），并保留动作余量。
            next.localBounds = new Bounds(Vector3.zero, new Vector3(.06f, .10f, label=="CaptainDisplay" ? .10f : .08f));
            next.shadowCastingMode = renderer.shadowCastingMode;
            next.receiveShadows = renderer.receiveShadows;
            next.updateWhenOffscreen = renderer.updateWhenOffscreen;
            renderer.enabled = false;
            next.enabled = true;
            return true;
        }

        // 新签约者保留通用服装。独立骨架与动作相位，避免把老水手专属外观复制给其他人。
        internal void RefreshHands()
        {
            if (!sailor || !motion.IsValid() || GameState.CurrentShip == null) return;
            // 空名册的历史档仍需要原型来绑定船长动作，不应额外显示一名不存在的船员。
            sailor.gameObject.SetActive(veteranId != null);
            int occupied = veteranId == null ? 0 : 1;
            int limit = sloop == null ? 3 : sloop.CrewLimit - occupied;
            foreach (var actor in GameState.CrewAgents)
            {
                if (actor.Id == veteranId || !GameState.CurrentShip.CrewIds.Contains(actor.Id) ||
                    hands.Contains(actor.Id) || hands.Count >= limit) continue;
                int station = hands.Count;
                hands.Add(actor.Id);
                var hand = Instantiate(sailor.gameObject, ship).transform;
                hand.name = "Deckhand_" + actor.Id;
                hand.gameObject.SetActive(true);
                var mesh = hand.Find("Human_Mesh");
                var special = mesh.Find("VeteranDisplay");
                if (special) special.gameObject.SetActive(false);
                var body = mesh.GetComponent<SkinnedMeshRenderer>();
                body.enabled = true;
                if (sloop != null)
                {
                    var place = sloop.Station(station + occupied);
                    hand.SetPositionAndRotation(place.position + ship.up * modelOffset.y, place.rotation);
                    sloopCrew.Add(hand);
                }
                else
                {
                    hand.localPosition = new Vector3(station == 0 ? 1.04f : station == 1 ? .42f : 1.23f,
                        sailor.localPosition.y, station == 0 ? -.34f : .38f);
                    hand.localRotation = Quaternion.Euler(0,station == 0 ? 125 : 220,0);
                }
                var dye = new MaterialPropertyBlock();
                dye.SetColor("_BaseColor",station == 0 ? new Color(.45f,.23f,.15f) :
                    station == 1 ? new Color(.27f,.42f,.31f) : new Color(.64f,.49f,.21f));
                body.SetPropertyBlock(dye,0);
                var clip = AnimationClipPlayable.Create(motion,idle);
                merchantClips.Add(clip);
                AnimationPlayableOutput.Create(motion, "Deckhand",BindRig(hand)).SetSourcePlayable(clip);
                clip.SetTime(idle.length*(.17+.24*station));
                clip.SetSpeed(.85+.08*station);
            }
        }

        private static Animator BindRig(Transform rig)
        {
            if (!rig.TryGetComponent<Animator>(out var animator)) animator = rig.gameObject.AddComponent<Animator>();
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            return animator;
        }

        private void Play(AnimationClip clip, float elapsed)
        {
            int choice = clip == walk ? 1 : clip == run ? 2 : 0;
            if (choice != activeClip)
            {
                activeClip = choice;
                clips[choice].SetTime(0);
            }
            float blend = 1 - Mathf.Exp(-elapsed * 15);
            for (int i = 0; i < clips.Length; i++)
            {
                mixer.SetInputWeight(i, Mathf.Lerp(mixer.GetInputWeight(i), i == choice ? 1 : 0, blend));
                Loop(clips[i]);
            }
            Loop(sailorIdle);
            foreach (var idleClip in merchantClips) Loop(idleClip);
            ReleaseGrip();
            ResetRowing?.Invoke();
            sloopGrip?.Restore();
            footing.Restore();
            motion.Evaluate(elapsed);
            model.localPosition = modelOffset;
            model.localRotation = Quaternion.identity;
            if (!OnSkiff) footing.Apply(mixer.GetInputWeight(0));
            if (Steering) sloopGrip?.Apply();
        }

        private static void Loop(AnimationClipPlayable clip)
        {
            double length = clip.GetAnimationClip().length;
            if (length > 0 && clip.GetTime() >= length) clip.SetTime(clip.GetTime() % length);
        }

        private void OnDisable()
        {
            sloopGrip?.Restore();
            ReleaseGrip();
            ResetRowing?.Invoke();
        }

        private void OnDestroy()
        {
            if (motion.IsValid()) motion.Destroy();
        }
    }
}
