using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using UnityEngine.Rendering;
using Whalebone.Systems.Navigation;
using Object = UnityEngine.Object;

namespace Whalebone.Gameplay
{
    /// <summary>对手只拥有外观。位置、收放帆、交锋和降旗由战局给出，重复绘制不推进世界。</summary>
    internal sealed class HarborRival : IDisposable
    {
        private const int LowerTicks = 72, FadeTicks = 125;
        private static readonly int Lighting = Shader.PropertyToID("_SeaLight");
        private readonly List<Material> owned = new List<Material>(18);
        private readonly AnimationClipPlayable[] hands = new AnimationClipPlayable[3];
        private readonly SloopRig rig;
        private readonly Shader paint;
        private readonly RivalSignal signal;
        private readonly HarborVolley exchange;
        private readonly SeaSampler water = new SeaSampler();
        private readonly Dictionary<Material,Material> fabrics = new Dictionary<Material, Material>();
        private PlayableGraph crew;
        private double idleSeconds;
        private long strikeTick = -1, endTick = -1, shownTick = -1;
        private bool disposed;
        internal Transform Root { get; }

        internal HarborRival(GameObject sloopPrefab, Transform sailor, AnimationClip idle)
        {
            if (!sloopPrefab) return;
            var model = sloopPrefab.transform.Find("Visual");
            var points = sloopPrefab.transform.Find("Anchors");
            paint = Resources.Load<Shader>("Effects/RivalSurface");
            if (!VisualOnly(model) || !VisualOnly(points) || !paint || !paint.isSupported)
            {
                Debug.LogWarning("[Rival] 未找到纯外观船体或图集着色器");
                return;
            }

            Root = new GameObject("HarborRival").transform;
            Root.gameObject.hideFlags = HideFlags.DontSave;
            Root.gameObject.SetActive(false);
            try
            {
                // 从源头排除 Walkable 和障碍体，连首帧也不注册对手碰撞或交互。
                var display = Object.Instantiate(model, Root, false);
                display.name = "Visual";
                var anchors = Object.Instantiate(points, Root, false);
                anchors.name = "Anchors";
                rig = new SloopRig(Root, true);
                foreach (var part in display.GetComponentsInChildren<Renderer>(true))
                {
                    int role = part.name == "Main" ? 1 : part.name == "Jib" ? 2 : part.name == "Mast" ? 3 : 0;
                    part.sharedMaterial = Paint(part.sharedMaterial, role, Color.white);
                    part.shadowCastingMode = ShadowCastingMode.Off;
                }
                var bunting = Paint(null,5,Color.white);
                bunting.SetFloat("_Cull",0);
                signal = new RivalSignal(Root, anchors.Find("Pennant"), bunting);
                exchange = new HarborVolley(Root, water);
                if (VisualOnly(sailor) && idle && idle.length > 0)
                    AddCrew(sailor, idle, anchors);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        private static bool VisualOnly(Transform source) => source &&
            !source.GetComponentInChildren<Collider>(true) &&
            !source.GetComponentInChildren<Rigidbody>(true) &&
            !source.GetComponentInChildren<MonoBehaviour>(true);

        private Material Paint(Material src, int role, Color dye)
        {
            var result = new Material(paint) { hideFlags = HideFlags.DontSave, name = "Rival_" + role };
            owned.Add(result);
            if (src && src.HasProperty("_BaseMap"))
            {
                result.SetTexture("_BaseMap", src.GetTexture("_BaseMap"));
                result.SetTextureOffset("_BaseMap", src.GetTextureOffset("_BaseMap"));
                result.SetTextureScale("_BaseMap", src.GetTextureScale("_BaseMap"));
            }
            if (src && src.HasProperty("_BaseColor")) dye *= src.GetColor("_BaseColor");
            result.SetColor("_BaseColor", dye);
            result.SetFloat("_RivalPart",role);
            return result;
        }

        private void AddCrew(Transform sailor, AnimationClip idle, Transform anchors)
        {
            // 共用原水手的骨架、织物和待机动画，舵手、第一炮位水手和瞭望各用独立相位。
            crew = PlayableGraph.Create("Rival crew");
            crew.SetTimeUpdateMode(DirectorUpdateMode.Manual);
            idleSeconds = idle.length;
            var stations = new[] { "Helm", "Crew08", "Crew06" };
            var labels = new[] { "RivalCaptain", "RivalGunner", "RivalLookout" };
            var dyes = new[] { new Color(.60f,.24f,.24f), new Color(.69f,.37f,.18f), new Color(.47f,.34f,.52f) };
            for (int i = 0; i < hands.Length; i++)
            {
                Transform station = anchors.Find(stations[i]);
                var hand = Object.Instantiate(sailor, Root, false);
                hand.name = labels[i];
                hand.gameObject.SetActive(true);
                var heading = station.rotation;
                if (i==1)
                    heading = Quaternion.LookRotation(anchors.Find("GunPort1").position - station.position - station.up*.32f, Root.up);
                if (i==2) heading = Root.rotation*Quaternion.Euler(0,113,0);
                hand.SetPositionAndRotation(station.position + Root.up*.002f,heading);
                var body = hand.Find("Human_Mesh");
                var special = body.Find("VeteranDisplay");
                if (special) special.gameObject.SetActive(i==0);
                body.GetComponent<SkinnedMeshRenderer>().enabled = i!=0 || !special;
                foreach (var skin in hand.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    if (!skin.enabled || !skin.gameObject.activeSelf) continue;
                    skin.SetPropertyBlock(null);
                    skin.shadowCastingMode = ShadowCastingMode.Off;
                    var list = skin.sharedMaterials;
                    for (int j=0;j<list.Length;j++)
                    {
                        var source = list[j];
                        if (j==0) list[j] = Paint(source,4,dyes[i]);
                        else
                        {
                            if (!fabrics.TryGetValue(source,out var cloth))
                                fabrics.Add(source,cloth = Paint(source,4,Color.white));
                            list[j] = cloth;
                        }
                    }
                    skin.sharedMaterials = list;
                }
                if (!hand.TryGetComponent<Animator>(out var animator))
                    animator = hand.gameObject.AddComponent<Animator>();
                animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                hands[i] = AnimationClipPlayable.Create(crew,idle);
                hands[i].SetSpeed(0);
                var output = AnimationPlayableOutput.Create(crew,labels[i],animator);
                output.SetSourcePlayable(hands[i]);
            }
            crew.Play();
        }

        internal void Draw(FishingBoat rival, WeatherFrame frame, bool struckColors, bool retired)
        {
            if (disposed || !Root) return;
            long now = frame.Tick;
            if (rival == null || now < shownTick)
            {
                Root.gameObject.SetActive(false);
                strikeTick = endTick = shownTick = -1;
                exchange.Clear();
                if (rival == null) return;
            }
            if (!struckColors && !retired) strikeTick = -1;
            else if (struckColors && strikeTick < 0) strikeTick = now;
            if (!retired) endTick = -1;
            else if (endTick < 0) endTick = now;
            float fade = endTick < 0 ? 0 : Mathf.SmoothStep(0,1,(now-endTick)/(float)FadeTicks);
            if (fade >= 1)
            {
                if (Root.gameObject.activeSelf) { Root.gameObject.SetActive(false); exchange.Clear(); }
                shownTick = now;
                return;
            }
            if (!Root.gameObject.activeSelf) Root.gameObject.SetActive(true);
            var position = new Vector3((float)rival.X,(float)rival.Height,(float)rival.Z);
            // 只在战局已移除、上层仍传最后一帧时延续尾速。活动船始终逐项沿用真实物理读数。
            if (retired && rival.LastTick < now)
            {
                float seconds = (now-Math.Max(endTick,rival.LastTick))/(float)WeatherClock.TicksPerSecond;
                position.x += seconds*(float)rival.VelocityEast;
                position.z += seconds*(float)rival.VelocityNorth;
                var sea = water.Sample(position.x,position.z,frame);
                if (!sea.IsFallback) position.y = Mathf.Lerp(position.y,(float)sea.Height,fade);
            }
            Quaternion attitude = Quaternion.Euler(0, (float)rival.Heading, 0) *
                Quaternion.Euler(-(float)rival.Pitch, 0, -(float)rival.Roll);
            Root.SetPositionAndRotation(position,attitude * Quaternion.Euler(0,-90,0));
            rig.Apply(rival.Sail,rival.TrimDegrees,rival.Rudder);
            if (shownTick != now && crew.IsValid())
            {
                for (int i=0;i<hands.Length;i++)
                    hands[i].SetTime((now/(double)WeatherClock.TicksPerSecond + i*.31*idleSeconds)%idleSeconds);
                crew.Evaluate(0);
            }
            float lowered = strikeTick < 0 ? 0 : Mathf.SmoothStep(0,1,(now-strikeTick)/(float)LowerTicks);
            var lighting = new Vector4((float)frame.Daylight,(float)frame.Rain,1-fade,lowered);
            foreach (var mat in owned) mat.SetVector(Lighting,lighting);
            signal.Show(rival,frame,lowered);
            exchange.Draw(frame,1-fade);
            shownTick = now;
        }

        internal void Volley(Transform attacker, Transform defender, int firedMask, int hitMask, long tick)
        {
            if (disposed || !Root || !Root.gameObject.activeSelf) return;
            exchange.Volley(attacker,defender,firedMask,hitMask,tick);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (crew.IsValid()) crew.Destroy();
            if (Root) Root.gameObject.SetActive(false);
            signal?.Dispose();
            exchange?.Dispose();
            if (Root) Release(Root.gameObject);
            foreach (var mat in owned) Release(mat);
            owned.Clear();
            fabrics.Clear();
        }

        internal static void Release(Object obj)
        {
            if (!obj) return;
            if (Application.isPlaying) Object.Destroy(obj);
            else Object.DestroyImmediate(obj);
        }
    }
}
