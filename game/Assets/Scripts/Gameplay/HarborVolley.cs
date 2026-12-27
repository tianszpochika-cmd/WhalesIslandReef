using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Whalebone.Systems.Navigation;

namespace Whalebone.Gameplay
{
    /// <summary>只读取交锋事件的射击与命中位图。同一炮位同一步至多一组特效，不发射物理弹体。</summary>
    internal sealed class HarborVolley : IDisposable
    {
        private const int Slots = 8, SmokeTicks = 66;
        private struct Burst
        {
            public bool Live, Hit;
            public long Tick;
            public int Delay;
            public Vector3 Muzzle, Outward, Impact;
        }

        private readonly Burst[] bursts = new Burst[Slots*2];
        private readonly Transform root;
        private readonly SeaSampler water;
        private readonly Mesh mesh;
        private readonly Material material;
        private readonly MeshRenderer smoke;
        private readonly List<Vector3> vertices = new List<Vector3>(3200);
        private readonly List<Color> colors = new List<Color>(3200);
        private readonly List<Vector2> radii = new List<Vector2>(3200);
        private readonly List<int> indices = new List<int>(12800);
        private Matrix4x4 toLocal;
        private WeatherFrame shown;
        private float strength;
        private bool active, changed;

        internal HarborVolley(Transform ship, SeaSampler sea)
        {
            root = ship;
            water = sea;
            var shader = Resources.Load<Shader>("Effects/RivalSpray");
            if (!shader || !shader.isSupported) { Debug.LogWarning("[Rival] 缺少交锋特效"); return; }
            var obj = new GameObject("VolleyEffect", typeof(MeshRenderer), typeof(MeshFilter));
            obj.transform.SetParent(ship,false);
            mesh = new Mesh { name="Broadside smoke and spray", hideFlags=HideFlags.DontSave };
            mesh.MarkDynamic();
            obj.GetComponent<MeshFilter>().sharedMesh = mesh;
            material = new Material(shader) { name="RivalSpray", hideFlags=HideFlags.DontSave };
            smoke = obj.GetComponent<MeshRenderer>();
            smoke.sharedMaterial = material;
            smoke.shadowCastingMode = ShadowCastingMode.Off;
            smoke.enabled = false;
        }

        internal void Volley(Transform attacker, Transform defender, int firedMask, int hitMask, long tick)
        {
            if (!smoke || !attacker || !defender || tick<0 || firedMask<=0 ||
                (attacker==root)==(defender==root)) return;
            var anchors = attacker.Find(attacker==root ? "Anchors" : "SloopRig/Anchors");
            if (!anchors) return;
            bool big = defender==root || defender.Find("SloopRig");
            for (int i=0;i<Slots;i++)
            {
                if ((firedMask & (1<<i))==0) continue;
                int id = i + (attacker==root ? Slots : 0);
                ref var effect = ref bursts[id];
                if (effect.Live && tick<=effect.Tick) continue;
                // 只找锚点；障碍体有同名节点，不能按全船名称搜索。
                var mount = anchors.Find(((i&1)==0 ? "GunPort" : "GunStarboard")+(i/2+1));
                if (!mount) continue;
                // 舷宽以内 0.45 m 的挂点延伸到本船 FBX 炮口，口沿高度 1.56 m。
                Vector3 origin = mount.TransformPoint(0,.04f,.484f);
                bool hit = (hitMask & (1<<i))!=0;
                Vector3 inbound = defender.InverseTransformPoint(origin);
                float bow = big ? 6.34f : 2.03f;
                float beam = big ? 2.01f : .81f;
                // 命中只作目标船近侧水线和木屑提示。未中则在船侧水域打出独立水花。
                float angle = Mathf.Atan2(inbound.z/beam,inbound.x/bow) + (i/2-1.5f)*.14f;
                var contact = new Vector3(bow*Mathf.Cos(angle),0,beam*Mathf.Sin(angle));
                if (!hit) contact += contact.normalized*(2.4f+.59f*(i/2));
                var impact = defender.TransformPoint(contact);
                effect = new Burst
                {
                    Live=true, Hit=hit, Tick=tick, Muzzle=origin, Outward=mount.forward, Impact=impact,
                    Delay=Mathf.Clamp(Mathf.RoundToInt((origin-impact).magnitude*.071f)+2,2,15)
                };
                active = changed = true;
            }
            if (changed && shown.Tick==tick && strength>0) Draw(shown,strength);
        }

        internal void Clear()
        {
            Array.Clear(bursts,0,bursts.Length);
            if (smoke) smoke.enabled = false;
            active = changed = false;
            strength = 0;
        }

        internal void Draw(WeatherFrame frame, float visibility)
        {
            if (!smoke) return;
            if (!changed && frame.Tick==shown.Tick && strength==visibility) return;
            shown = frame;
            strength = visibility;
            if (!active) return;
            active = changed = false;
            vertices.Clear();
            colors.Clear();
            radii.Clear();
            indices.Clear();
            toLocal = root.worldToLocalMatrix;
            var wind = new Vector3((float)frame.WindEast,0,(float)frame.WindNorth);
            float light = .30f+.70f*(float)frame.Daylight;
            for (int i=0;i<bursts.Length;i++)
            {
                ref var p = ref bursts[i];
                if (!p.Live) continue;
                long age = frame.Tick-p.Tick;
                if (age < 0) { active=true; continue; }
                if (age >= SmokeTicks) { p.Live=false; continue; }
                active = true;
                Blow(p,(int)age,i,wind,light);
                if (age >= p.Delay && age < p.Delay+42)
                    Splash(p,(int)age-p.Delay,i,frame,light);
            }
            smoke.enabled = vertices.Count>0;
            if (!smoke.enabled) return;
            mesh.Clear(false);
            mesh.SetVertices(vertices);
            mesh.SetColors(colors);
            mesh.SetUVs(0,radii);
            mesh.SetTriangles(indices,0,true);
            Bounds bounds = mesh.bounds;
            bounds.Expand(2.8f);
            mesh.bounds = bounds;
        }

        private void Blow(in Burst burst, int age, int salt, Vector3 wind, float light)
        {
            var origin = burst.Muzzle;
            var axis = burst.Outward;
            if (age < 7)
            {
                float flash = 1-age/7f;
                Bloom(origin+axis*.21f,.92f*flash,new Color(3.6f,.453f,.044f,.72f*flash));
                Bloom(origin+axis*.24f,.456f*flash,new Color(4.6f,2.34f,.813f,.98f*flash));
                Puff(origin+axis*.205f,axis*(.44f*flash),.104f*flash,new Color(4.6f,1.82f,.46f,.92f*flash));
                for (int spark=0;spark<4;spark++)
                {
                    var side = Vector3.Cross(axis,Vector3.up);
                    float turn = spark*2.44f + salt*.19f;
                    var path = axis*(.34f+.12f*spark) + (side*Mathf.Cos(turn)+Vector3.up*Mathf.Sin(turn))*.26f;
                    Puff(origin+path*(1.24f-.44f*flash),path*.125f,.014f,new Color(3.9f,.62f,.055f,flash));
                }
            }
            float f = age/(float)SmokeTicks;
            float expansion = Mathf.Sqrt(f);
            var centre = origin+axis*(.133f+1.57f*expansion) + wind*(f*f*.214f) + Vector3.up*(1.21f*f);
            for (int i=0;i<9;i++)
            {
                float a = salt*3.76f+i*2.418f;
                var offset = new Vector3(Mathf.Sin(a),Mathf.Sin(1.66f*a),Mathf.Cos(a));
                float size = (.108f+expansion*.683f)*(1+.173f*Mathf.Sin(a*2));
                var at = centre + offset*(size*.91f);
                float shade = (.498f+.206f*Mathf.Sin(a))*light;
                float haze = Mathf.Clamp01((age+1)/8f);
                Bloom(at,size*1.6f,new Color(shade,shade*.953f,shade*.875f,.587f*haze*(1-f)*(1-f)));
            }
        }

        private void Splash(in Burst burst, int age, int salt, WeatherFrame frame, float light)
        {
            var point = burst.Impact;
            var sample = water.Sample(point.x,point.z,frame);
            if (sample.IsFallback) return;
            point.y = (float)sample.Height;
            float t = age/(float)WeatherClock.TicksPerSecond;
            if (burst.Hit && age<5)
                Bloom(point+Vector3.up*.76f,.66f,new Color(1.46f,.376f,.069f,.84f-age*.129f));
            float spray = 1-age/42f;
            for (int k=0;k<4;k++)
            {
                float f = k/4f;
                var crest = point+Vector3.up*(.072f+f*spray*(burst.Hit ? 1.34f : .91f))+
                    Vector3.right*(Mathf.Sin(k*8.3f)*.062f);
                Bloom(crest,(.55f-.17f*f)*spray,new Color(.64f*light,1.05f*light,1.16f*light,.86f*spray));
            }
            int count = burst.Hit ? 16 : 13;
            for (int i=0;i<count;i++)
            {
                float a = (salt*1.97f+i*2.529f);
                float pull = .54f+.47f*Mathf.Abs(Mathf.Cos(a*3));
                bool wood = burst.Hit && i<6;
                var radial = new Vector3(Mathf.Sin(a),0,Mathf.Cos(a));
                float up = wood ? 3.64f : (burst.Hit ? 5.1f : 4.25f);
                float h = (wood ? .77f : .055f) + t*(pull*up-4.905f*t);
                if (h<=0) continue;
                var pos = point + radial*((.088f+t*1.74f)*pull) + Vector3.up*h;
                float fade = 1-age/42f;
                var velocity = radial*(pull*1.74f) + Vector3.up*(pull*up-9.81f*t);
                float size = wood ? .031f : (.024f+.052f*pull)*fade;
                var color = wood ? new Color(.51f*light,.18f*light,.047f*light,fade)
                    : new Color(.61f*light,1.12f*light,1.31f*light,.85f*fade);
                Puff(pos,velocity.normalized*(wood ? .142f : size*3.26f),size,color);
            }
        }

        // 烟气和雾沫在世界中心处展开。相机朝向的软边只处理扩散体，不改水珠和木屑方位。
        private void Bloom(Vector3 centre, float radius, Color tint)
        {
            int first = vertices.Count;
            centre = toLocal.MultiplyPoint3x4(centre);
            tint.a *= strength;
            for (int i=0;i<4;i++)
            {
                vertices.Add(centre);
                colors.Add(tint);
            }
            radii.Add(new Vector2(-radius,-radius));
            radii.Add(new Vector2(-radius, radius));
            radii.Add(new Vector2( radius, radius));
            radii.Add(new Vector2( radius,-radius));
            indices.Add(first); indices.Add(first+1); indices.Add(first+2);
            indices.Add(first); indices.Add(first+2); indices.Add(first+3);
        }

        // 水珠与碎片使用六顶点八面体，世界坐标不随下一帧的船位移动。
        private void Puff(Vector3 centre, Vector3 axis, float width, Color tint)
        {
            if (axis.sqrMagnitude<1e-8f) return;
            centre = toLocal.MultiplyPoint3x4(centre);
            axis = toLocal.MultiplyVector(axis);
            var normal = axis.normalized;
            var right = Vector3.Cross(normal,Mathf.Abs(normal.y)>.92f ? Vector3.forward : Vector3.up).normalized*width;
            var forward = Vector3.Cross(normal,right);
            int start = vertices.Count;
            vertices.Add(centre-axis);
            vertices.Add(centre+right);
            vertices.Add(centre+forward);
            vertices.Add(centre-right);
            vertices.Add(centre-forward);
            vertices.Add(centre+axis);
            for (int i=0;i<6;i++) radii.Add(Vector2.zero);
            tint.a *= strength;
            colors.Add(new Color(tint.r*.67f,tint.g*.67f,tint.b*.67f,tint.a));
            for (int i=0;i<4;i++)
            {
                colors.Add(tint);
                int a = start+1+i, b=start+1+(i+1)%4;
                indices.Add(start); indices.Add(b); indices.Add(a);
                indices.Add(start+5); indices.Add(a); indices.Add(b);
            }
            colors.Add(new Color(tint.r*1.27f,tint.g*1.27f,tint.b*1.27f,tint.a));
        }

        public void Dispose()
        {
            Clear();
            HarborRival.Release(mesh);
            HarborRival.Release(material);
        }
    }
}
