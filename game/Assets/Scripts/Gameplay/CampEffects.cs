using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Survival;
using Object = UnityEngine.Object;

namespace Whalebone.Gameplay
{
    /// <summary>依已结算的燃烧期限和营地库存呈现火光、手持火把和资源显隐，不推进游戏时间。</summary>
    internal sealed class CampEffects : IDisposable
    {
        private readonly Transform source, origin;
        private readonly HarborWalker player;
        private readonly GameObject water, fruit, brush;
        private readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
        private Material material;
        private Mesh tongues, handle;
        private MeshRenderer camp, torch;
        private Light glow, lamp;
        private AudioSource crackle;
        private Transform grip;
        private bool missing;
        private static readonly int Air = Shader.PropertyToID("_Air");

        internal CampEffects(Transform point, HarborWalker player)
        {
            this.player = player;
            source = point ? point.Find("ForageSet") : null;
            if (!source) return;
            origin = source.Find("Firepit/FireOrigin");
            water = source.Find("SpringWater")?.gameObject;
            fruit = source.Find("RipeFruit")?.gameObject;
            brush = source.Find("DryBranches")?.gameObject;
        }

        internal void Show(SupplyView state, WeatherFrame weather)
        {
            // 冻结时钟时原动画不求值，但每次重绘仍需避免姿态累加。
            if (player) player.ReleaseGrip();
            if (state == null)
            {
                SetActive(camp ? camp.gameObject : null, false);
                SetActive(grip ? grip.gameObject : null, false);
                return;
            }
            SetActive(water, state.WaterLeft > 0);
            SetActive(fruit, state.FruitLeft > 0);
            SetActive(brush, state.WoodLeft > 0);
            bool lit = state.FireUntil > weather.Tick && origin;
            bool held = state.TorchUntil > weather.Tick && player && !player.OnSkiff && player.RightHand;
            if (missing || !lit && !held && !material) return;
            if (!material)
            {
                var shader = Resources.Load<Shader>("Effects/CampEmbers");
                if (!shader) { missing = true; Debug.LogWarning("[Camp] Missing ember shader"); return; }
                material = new Material(shader) { hideFlags = HideFlags.DontSave };
                tongues = MeshFor(false);
            }
            if (lit && !camp)
            {
                camp = Visual("CampFlame", origin, tongues);
                glow = LightAt(camp.transform, 3.85f);
                var audio = HarborAudio.Active();
                if (audio) crackle = audio.Hearth(camp.gameObject);
            }
            if (held && !grip)
            {
                // 手腕由当前动画骨架驱动，火把和火焰保留世界米制，避免继承 FBX 骨骼缩放。
                handle = MeshFor(true);
                grip = Visual("PitchTorch", player.transform, handle).transform;
                torch = Visual("TorchFlame", grip, tongues);
                torch.transform.localPosition = Vector3.up * .43f;
                torch.transform.localScale = Vector3.one * .46f;
                lamp = LightAt(torch.transform, 3f);
            }
            SetActive(camp ? camp.gameObject : null, lit);
            SetActive(grip ? grip.gameObject : null, held);
            if (crackle && lit && origin.gameObject.activeInHierarchy)
            {
                float metres = Vector3.Distance(origin.position, player.transform.position);
                float gain = (1 - Mathf.SmoothStep(0, 1, (metres - 5) / 9f)) * .60f;
                crackle.volume = gain * UI.SettingsStore.SfxVolume * (Time.timeScale > 0 ? 1 : .18f);
                if (metres < 14 && !crackle.isPlaying) crackle.Play();
                if (metres >= 14 && crackle.isPlaying) crackle.Stop();
            }
            if (!lit && !held) return;
            float phase = weather.Tick % 168 * (2 * Mathf.PI / 168f);
            float flicker = 1f + .105f*Mathf.Sin(phase*9) + .052f*Mathf.Cos(phase*16);
            var wind = new Vector3((float)weather.WindEast, 0, (float)weather.WindNorth);
            float light = flicker * Mathf.Lerp(1.05f, .5f, (float)weather.Daylight);
            if (lit) Animate(camp, glow, phase, wind, light * .31f);
            if (held)
            {
                player.HoldTorch(grip);
                torch.transform.rotation = Quaternion.identity;
                Animate(torch, lamp, phase + 1.1f, wind, light * .095f);
            }
        }

        private void Animate(MeshRenderer mesh, Light point, float phase, Vector3 wind, float intensity)
        {
            var local = mesh.transform.InverseTransformDirection(wind);
            block.SetVector(Air, new Vector4(phase, local.x, local.z, 0));
            mesh.SetPropertyBlock(block);
            point.intensity = intensity;
        }

        private static void SetActive(GameObject obj, bool visible)
        {
            if (obj && obj.activeSelf != visible) obj.SetActive(visible);
        }

        private MeshRenderer Visual(string name, Transform parent, Mesh mesh)
        {
            var obj = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            obj.transform.SetParent(parent, false);
            obj.GetComponent<MeshFilter>().sharedMesh = mesh;
            var layer = obj.GetComponent<MeshRenderer>();
            layer.sharedMaterial = material;
            layer.shadowCastingMode = ShadowCastingMode.Off;
            layer.receiveShadows = false;
            return layer;
        }

        private static Light LightAt(Transform parent, float radius)
        {
            var light = new GameObject("AmberLight", typeof(Light)).GetComponent<Light>();
            light.transform.SetParent(parent, false);
            light.transform.localPosition = Vector3.up * .3f;
            light.type = LightType.Point;
            light.color = new Color(1,.61f,.28f);
            light.range = radius;
            light.shadows = LightShadows.None;
            return light;
        }

        // 每束火由三圈差异化多边形构成。底部炭红、焰心明黄，末端受局部风和时钟共同影响。
        private static Mesh MeshFor(bool handle)
        {
            var positions = new List<Vector3>();
            var colors = new List<Color>();
            var motion = new List<Vector2>();
            var indices = new List<int>();
            void Ring(Vector3 center, float radius, float height, float seed, Color color,
                float bend, bool connect, int sides = 6)
            {
                int start = positions.Count;
                for (int i = 0; i < sides; i++)
                {
                    float angle = i * Mathf.PI*2 / sides + seed;
                    positions.Add(center + new Vector3(Mathf.Sin(angle)*radius,height,Mathf.Cos(angle)*radius));
                    colors.Add(color);
                    motion.Add(new Vector2(seed, bend));
                    if (!connect) continue;
                    int a = start + i, b = start + (i + 1) % sides;
                    indices.Add(a-sides); indices.Add(b-sides); indices.Add(b);
                    indices.Add(a-sides); indices.Add(b); indices.Add(a);
                }
            }
            if (handle)
            {
                var wood = new Color(.22f,.10f,.035f);
                Ring(Vector3.zero, 0, -.15f, 0, wood, 0, false);
                Ring(Vector3.zero, .018f, -.15f, 0, wood, 0, true);
                Ring(Vector3.zero, .023f, .28f, 0, wood, 0, true);
                for (int i = 0; i < 9; ++i)
                {
                    var tint = i % 2 == 0 ? new Color(.12f,.04f,.01f) : new Color(.47f,.22f,.06f);
                    Ring(Vector3.zero,.043f + (i%2)*.007f,.29f + .016f*i,0,tint,0,true);
                }
                Ring(Vector3.zero,0,.44f,0,wood,0,true);
            }
            else
            {
                for (int i = 0; i < 11; i++)
                {
                    float seed = i*2.39996f;
                    float r = .051f*Mathf.Sqrt(i);
                    var offset = new Vector3(Mathf.Cos(seed)*r,0,Mathf.Sin(seed)*r);
                    float height = .60f - .031f*i + .053f*Mathf.Sin(i*3.6f);
                    Ring(offset,.089f,0,seed,new Color(.95f,.125f,.014f),0,false);
                    Ring(offset,.077f,.11f,seed,new Color(1.38f,.78f,.17f),.22f,true);
                    Ring(offset,.044f,height*.63f,seed,new Color(1.21f,.27f,.021f),.61f,true);
                    Ring(offset,0,height,seed,new Color(1.2f,.082f,.009f),1,true);
                }
                for (int i=0; i<20; i++)
                {
                    float seed = i*1.3149f;
                    var tint = new Color(2,.58f,.069f);
                    Ring(Vector3.zero,.009f,0,seed,tint,2,false,3);
                    Ring(Vector3.zero,0,.046f,seed,tint,2,true,3);
                }
            }
            var mesh = new Mesh { name = handle ? "Wrapped torch" : "Windblown embers" };
            mesh.SetVertices(positions);
            mesh.SetColors(colors);
            mesh.SetUVs(0,motion);
            mesh.SetTriangles(indices,0);
            mesh.bounds = new Bounds(Vector3.up*.45f, Vector3.one*2.6f);
            mesh.UploadMeshData(true);
            return mesh;
        }

        public void Dispose()
        {
            if (camp) Object.Destroy(camp.gameObject);
            if (grip) Object.Destroy(grip.gameObject);
            if (handle) Object.Destroy(handle);
            if (tongues) Object.Destroy(tongues);
            if (material) Object.Destroy(material);
        }
    }
}
