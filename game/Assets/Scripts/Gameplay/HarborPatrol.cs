using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using UnityEngine.Rendering;
using Whalebone.Systems.Factions;
using Whalebone.Systems.Navigation;
using Object = UnityEngine.Object;

namespace Whalebone.Gameplay
{
    /// <summary>港防巡船的外观。船位与执勤状态全部由调用方提供，没有航行、交易或登船入口。</summary>
    internal sealed class HarborPatrol : IDisposable
    {
        private const int DepartureTicks = 125;
        private static readonly int SeaLight = Shader.PropertyToID("_SeaLight");
        private readonly List<Material> paints = new List<Material>();
        private readonly Dictionary<Material,Material> plain = new Dictionary<Material,Material>();
        private readonly AnimationClipPlayable[] poses = new AnimationClipPlayable[3];
        private readonly SloopRig rig;
        private readonly Shader surface;
        private readonly PatrolColors colors;
        private PlayableGraph watch;
        private double period;
        private long departed = -1, last = -1;
        private bool disposed;
        internal Transform Root { get; }

        internal HarborPatrol(GameObject sloopPrefab, Transform sailor, AnimationClip idle)
        {
            if (!sloopPrefab) return;
            var model = sloopPrefab.transform.Find("Visual");
            var points = sloopPrefab.transform.Find("Anchors");
            surface = Resources.Load<Shader>("Effects/RivalSurface");
            if (!Ready(model) || !Ready(points) || !surface || !surface.isSupported)
            {
                Debug.LogWarning("[Patrol] 巡船缺少可独立显示的模型或材质");
                return;
            }

            Root = new GameObject("HarborPatrol") { hideFlags = HideFlags.DontSave }.transform;
            Root.gameObject.SetActive(false);
            try
            {
                var display = Object.Instantiate(model,Root,false);
                display.name = "Visual";
                var anchors = Object.Instantiate(points,Root,false);
                anchors.name = "Anchors";
                rig = new SloopRig(Root,true);

                // 直通原图集；仅在桅顶去掉原船固定红色飘带。两片帆保留自身缝线、桁和形态键。
                var atlas = display.Find("Main").GetComponent<Renderer>().sharedMaterial;
                var mast = Paint(atlas,Color.white,"PatrolMast",3);
                var sails = Paint(atlas,new Color(.90f,.97f,1),"PatrolLinen");
                foreach (var part in display.GetComponentsInChildren<Renderer>(true))
                {
                    part.sharedMaterial = part.name == "Mast" ? mast :
                        part.name == "Main" || part.name == "Jib" ? sails : Original(part.sharedMaterial);
                    part.shadowCastingMode = ShadowCastingMode.Off;
                }
                colors = new PatrolColors(Root,anchors.Find("Pennant"),Original(atlas),
                    Paint(null,Color.white,"AuthorityFlag"),Paint(null,Color.white,"InspectionSignal"));
                if (Ready(sailor) && sailor.Find("Human_Mesh") && idle && idle.length>0)
                {
                    period = idle.length;
                    watch = PlayableGraph.Create("Patrol duty");
                    watch.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                    Station(0,"PatrolMaster",sailor,idle,rig.Helm,90,new Color(.19f,.41f,.56f));
                    Station(1,"PatrolOfficer",sailor,idle,anchors.Find("Crew03"),153,new Color(.96f,.79f,.46f));
                    Station(2,"PatrolLookout",sailor,idle,anchors.Find("Crew12"),58,new Color(.24f,.52f,.60f));
                    watch.Play();
                }
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        private static bool Ready(Transform item) => item &&
            !item.GetComponentInChildren<Collider>(true) && !item.GetComponentInChildren<Rigidbody>(true) &&
            !item.GetComponentInChildren<MonoBehaviour>(true);

        // 同源材质只克隆一份，退出时不会修改原船或港口角色的材质。
        private Material Original(Material source)
        {
            if (!plain.TryGetValue(source,out var copy))
                plain.Add(source,copy=Paint(source,Color.white,"Patrol_"+source.name));
            return copy;
        }

        private Material Paint(Material source, Color dye, string name, int part=4)
        {
            var result = new Material(surface) { name=name,hideFlags=HideFlags.DontSave };
            paints.Add(result);
            result.SetFloat("_RivalPart",part);
            if (!source) result.SetFloat("_Cull",0);
            else if (source.HasProperty("_BaseMap"))
            {
                result.SetTexture("_BaseMap",source.GetTexture("_BaseMap"));
                result.SetTextureOffset("_BaseMap",source.GetTextureOffset("_BaseMap"));
                result.SetTextureScale("_BaseMap",source.GetTextureScale("_BaseMap"));
            }
            if (source && source.HasProperty("_BaseColor")) dye*=source.GetColor("_BaseColor");
            result.SetColor("_BaseColor",dye);
            return result;
        }

        private void Station(int i,string label,Transform sailor,AnimationClip idle,Transform station,float yaw,Color jacket)
        {
            var hand = Object.Instantiate(sailor,Root,false);
            hand.name = label;
            hand.gameObject.SetActive(true);
            hand.SetPositionAndRotation(station.position + Root.up*.002f, Root.rotation*Quaternion.Euler(0,yaw,0));
            var body = hand.Find("Human_Mesh");
            var veteran = body.Find("VeteranDisplay");
            bool senior = i==0 && veteran;
            if (veteran) veteran.gameObject.SetActive(senior);
            body.GetComponent<SkinnedMeshRenderer>().enabled = !senior;
            var skin = (senior ? veteran : body).GetComponent<SkinnedMeshRenderer>();
            skin.enabled = true;
            skin.SetPropertyBlock(null);
            skin.shadowCastingMode = ShadowCastingMode.Off;
            var list = skin.sharedMaterials;
            for (int j=0; j<list.Length; j++)
                list[j] = j==0 ? Paint(list[j],jacket,label+"Linen") : Original(list[j]);
            skin.sharedMaterials = list;
            if (!hand.TryGetComponent<Animator>(out var actor))
                actor = hand.gameObject.AddComponent<Animator>();
            actor.applyRootMotion = false;
            actor.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            poses[i] = AnimationClipPlayable.Create(watch,idle);
            poses[i].SetSpeed(0);
            AnimationPlayableOutput.Create(watch,label,actor).SetSourcePlayable(poses[i]);
        }

        internal void Draw(FishingBoat cutter, WeatherFrame frame, MaritimePower power, bool stopSignal, bool released)
        {
            if (disposed || !Root) return;
            long tick = frame.Tick;
            if (cutter==null || tick<last)
            {
                Root.gameObject.SetActive(false);
                departed = last = -1;
                colors.Reset();
                if (cutter==null) return;
            }
            if (!released) departed = -1;
            else if (departed<0) departed = tick;
            long elapsed = released ? tick-departed : 0;
            if (elapsed>=DepartureTicks)
            {
                Root.gameObject.SetActive(false);
                colors.Reset();
                last = tick;
                return;
            }

            if (!Root.gameObject.activeSelf) Root.gameObject.SetActive(true);
            var attitude = Quaternion.Euler(0,(float)cutter.Heading,0) *
                Quaternion.Euler(-(float)cutter.Pitch,0,-(float)cutter.Roll);
            Root.SetPositionAndRotation(new Vector3((float)cutter.X,(float)cutter.Height,(float)cutter.Z),
                attitude*Quaternion.Euler(0,-90,0));
            rig.Apply(cutter.Sail,cutter.TrimDegrees,cutter.Rudder);
            if (watch.IsValid() && tick!=last)
            {
                for (int i=0;i<poses.Length;i++)
                    poses[i].SetTime((tick/(double)WeatherClock.TicksPerSecond+.327*period*i)%period);
                watch.Evaluate(0);
            }

            // 先明示放行，避免一升旗就被淡出遮住。暂停中信号与人物均保持原状。
            float alpha = 1-Mathf.SmoothStep(0,1,(elapsed-35)/(float)(DepartureTicks-35));
            var light = new Vector4((float)frame.Daylight,(float)frame.Rain,alpha,0);
            foreach (var paint in paints) paint.SetVector(SeaLight,light);
            colors.Draw(cutter,frame,power,stopSignal,released,(int)elapsed);
            last = tick;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (Root) Root.gameObject.SetActive(false);
            if (watch.IsValid()) watch.Destroy();
            colors?.Dispose();
            foreach (var mat in paints) HarborRival.Release(mat);
            paints.Clear();
            plain.Clear();
            if (Root) HarborRival.Release(Root.gameObject);
        }
    }
}
