using System;
using System.Collections.Generic;
using UnityEngine;
using Whalebone.Systems.Navigation;
using Object = UnityEngine.Object;

namespace Whalebone.Gameplay
{
    /// <summary>当前船唯一改装位的外观。排水、载重和受风面积仍由航行系统裁决。</summary>
    internal sealed class HarborRefit : IDisposable
    {
        private static readonly int Weather = Shader.PropertyToID("_DriftWeather");
        private readonly Transform ship;
        private readonly bool large;
        private readonly List<Mesh> owned = new List<Mesh>(4);
        private Transform root, pump, handle, piston, outlet, discharge;
        private SkinnedMeshRenderer main, jib;
        private Material material;
        private Mesh spray;
        private Vector3[] drops;
        private bool disposed;
        private const int WaterCount = 34, StreamRings = 15;
        private const float PivotY = 1.292f;
        private const float LeverArm = .177f;

        internal HarborRefit(Transform ship, TrialRefit fitted, bool sloop)
        {
            this.ship = ship;
            large = sloop;
            if (!ship || fitted == TrialRefit.None || (!sloop && fitted != TrialRefit.BilgePump)) return;
            if (ship.Find("HarborRefit"))
            {
                Debug.LogWarning("[Refit] 当前船已挂载改装件");
                return;
            }
            bool sail = fitted == TrialRefit.Sailcloth;
            if (sail)
            {
                main = ship.Find("SloopRig/Visual/Main")?.GetComponent<SkinnedMeshRenderer>();
                jib = ship.Find("SloopRig/Visual/Jib")?.GetComponent<SkinnedMeshRenderer>();
                if (!main || !jib)
                {
                    Debug.LogWarning("[Refit] 纵帆船装配完成后才能安装加强帆");
                    return;
                }
            }
            else if (fitted != TrialRefit.BilgePump && fitted != TrialRefit.CargoRacks) return;
            var shader = Resources.Load<Shader>(sail ? "Effects/RefitCanvas" : "Effects/FlotsamSurface");
            if (!shader || !shader.isSupported)
            {
                Debug.LogWarning("[Refit] 改装材质不可用");
                return;
            }
            root = Child(ship, "HarborRefit");
            material = new Material(shader) { hideFlags = HideFlags.DontSave, name = sail ? "RefitCanvas" : "RefitTimber" };
            if (sail)
            {
                Child(root, "Sailcloth");
                // 在原蒙皮上追加一层针脚和防磨包布，直接继承主帆与前帆的每个形态键。
                Layer(main, true);
                Layer(jib, true);
            }
            else
            {
                material.SetFloat("_OnDeck", 1);
                if (fitted == TrialRefit.BilgePump) BuildPump();
                else
                {
                    var rack = Visual(root, "CargoRacks", new Builder().Rack());
                    // 前舱盖的包边上。后舱格栅留给可滑移的散货。
                    rack.localPosition = new Vector3(3, 1.378f, 0);
                }
            }
        }

        private static Transform Child(Transform parent, string name)
        {
            var child = new GameObject(name) { hideFlags = HideFlags.DontSave };
            child.transform.SetParent(parent, false);
            return child.transform;
        }

        private Transform Visual(Transform parent, string name, Mesh mesh)
        {
            var child = Child(parent, name);
            owned.Add(mesh);
            child.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = child.gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return child;
        }

        private void Layer(SkinnedMeshRenderer skin, bool add)
        {
            if (!skin || !material) return;
            var layers = new List<Material>(skin.sharedMaterials);
            if (add) layers.Add(material);
            else if (!layers.Remove(material)) return;
            skin.sharedMaterials = layers.ToArray();
        }

        private float Direction => large ? -1 : 1;

        private void BuildPump()
        {
            float spout = large ? .781f : 1.026f;
            pump = Visual(root, "BilgePump", new Builder().Pump(Direction, spout));
            // 泵体在船艉，纵帆船管口越过艉栏，渔船管口伸出左舷。
            pump.localPosition = large ? new Vector3(-6.463f,1.204f,-.400f) : new Vector3(-2.018f,.512f,.51f);
            pump.localRotation = Quaternion.Euler(0,large ? -90 : 0,0);
            pump.localScale = Vector3.one * (large ? 1 : .625f);
            handle = Visual(pump, "Handle", new Builder().Lever(Direction));
            handle.localPosition = new Vector3(-Direction * LeverArm, PivotY, 0);
            piston = Visual(pump, "Piston", new Builder().Rod());
            piston.localPosition = Vector3.up * PivotY;
            outlet = Child(pump, "Spout");
            outlet.localPosition = new Vector3(0,.979f,spout);
            spray = new Builder().Water(WaterCount, out drops);
            discharge = Visual(outlet, "Discharge", spray);
            discharge.gameObject.SetActive(false);
        }

        internal void Draw(WeatherFrame weather, int floodKg)
        {
            if (disposed || !root || !material) return;
            const int period = 4 * WeatherClock.TicksPerSecond;
            float phase = (weather.Tick % period) * (2 * Mathf.PI / period);
            material.SetVector(Weather, new Vector4(phase, (float)weather.WindSpeed,
                (float)weather.Daylight, (float)weather.Rain));
            if (!pump) return;
            float stroke = floodKg > 0 ? Mathf.Sin(phase * 4) : 0;
            float degrees = 21 * stroke;
            handle.localRotation = Quaternion.Euler(0,0,Direction * degrees);
            piston.localPosition = Vector3.up * (PivotY + LeverArm * Mathf.Sin(degrees * Mathf.Deg2Rad));
            float high = outlet.position.y - (float)(SeaSampler.MeanLevel + weather.Tide);
            bool running = floodKg > 0 && high > 0;
            if (running != discharge.gameObject.activeSelf) discharge.gameObject.SetActive(running);
            if (!running) return;
            // 不受船体横倾旋转影响的重力方向。出水量仅作观感，绝不写回船底积水。
            var direction = Vector3.ProjectOnPlane(outlet.forward, Vector3.up);
            if (direction.sqrMagnitude < .001f) direction = ship.right;
            discharge.rotation = Quaternion.LookRotation(direction, Vector3.up);
            const float launch = .67f;
            float duration = (Mathf.Sqrt(launch*launch + 19.62f * (high + .095f)) - launch) / 9.81f;
            float inverse = 1f / pump.localScale.x;
            float elapsed = (weather.Tick % period) / (float)WeatherClock.TicksPerSecond;
            for (int i = 0; i < WaterCount; i++)
            {
                // 紧贴斜管的水柱先连续收细，到弧线中段后才分裂成水滴。
                bool stream = i < StreamRings;
                float t = stream ? .574f * i / (StreamRings - 1)
                    : .555f + .445f * Mathf.Repeat(4 * elapsed + (i - StreamRings) / (float)(WaterCount - StreamRings), 1);
                float age = t * duration;
                float beat = (elapsed - age) * 2 * Mathf.PI;
                float speed = .72f + .107f * Mathf.Cos(beat);
                float spread = stream ? 0 : .281f * (t-.555f) * (t-.555f);
                float x = spread * Mathf.Sin(13.73f * i + phase * 2);
                float y = -launch * age - 4.905f * age * age;
                float z = speed * age + spread * Mathf.Cos(5.14f * i);
                float radius = (.030f + .006f * Mathf.Sin(beat + 1.3f)) * (1 - .674f * t);
                var point = new Vector3(x, y, z);
                var along = new Vector3(0, -launch - 9.81f * age, speed) * (duration * .011f);
                var up = Vector3.Cross(along.normalized, Vector3.right) * radius;
                var right = Vector3.right * radius;
                int n = i * 6;
                if (stream)
                {
                    for (int j = 0; j < 6; j++)
                    {
                        float a = j * (Mathf.PI / 3);
                        drops[n+j] = (point + right * Mathf.Cos(a) + up * Mathf.Sin(a)) * inverse;
                    }
                    continue;
                }
                drops[n]   = (point - along) * inverse;
                drops[n+1] = (point + right) * inverse;
                drops[n+2] = (point + up) * inverse;
                drops[n+3] = (point - right) * inverse;
                drops[n+4] = (point - up) * inverse;
                drops[n+5] = (point + along) * inverse;
            }
            spray.vertices = drops;
            spray.RecalculateNormals();
            spray.RecalculateBounds();
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            Layer(main, false);
            Layer(jib, false);
            if (root)
            {
                root.gameObject.SetActive(false);
                // Destroy 延迟到帧末，下一件改装当帧即可挂回同名位置。
                root.SetParent(null, false);
                Release(root.gameObject);
            }
            foreach (var mesh in owned) Release(mesh);
            owned.Clear();
            Release(material);
        }

        private static void Release(Object obj)
        {
            if (!obj) return;
            if (Application.isPlaying) Object.Destroy(obj);
            else Object.DestroyImmediate(obj);
        }

        private sealed class Builder
        {
            private enum Surface { Wood, Iron, Hemp, Cloth, Brass = 5 }
            private static readonly Color32 Oak = new Color32(165, 99, 49, 255);
            private static readonly Color32 Edge = new Color32(190, 132, 70, 255);
            private static readonly Color32 Sap = new Color32(210, 159, 93, 255);
            private static readonly Color32 Tar = new Color32(81, 47, 30, 255);
            private static readonly Color32 Teal = new Color32(28, 99, 101, 255);
            private static readonly Color32 Band = new Color32(53, 58, 54, 255);
            private static readonly Color32 Brass = new Color32(190, 129, 58, 255);
            private static readonly Color32 Twine = new Color32(201, 164, 105, 255);
            private static readonly Color32 Sail = new Color32(249, 226, 167, 255);
            private static readonly Vector3 X = Vector3.right, Y = Vector3.up, Z = Vector3.forward;
            private const float Tau = Mathf.PI * 2;
            private readonly List<Vector3> vertices = new List<Vector3>(3500);
            private readonly List<Color32> paints = new List<Color32>(3500);
            private readonly List<Vector2> uv = new List<Vector2>(3500);
            private readonly List<Vector2> details = new List<Vector2>(3500);
            private readonly List<int> faces = new List<int>(5200);

            private void Vertex(Vector3 v, float u, float w, Color32 paint, Surface type, float loose)
            {
                vertices.Add(v);
                paints.Add(paint);
                uv.Add(new Vector2(u, w));
                details.Add(new Vector2((float)type, loose));
            }

            private void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color32 paint, Surface type,
                float start = 0, float left = 0, float right = 0)
            {
                float length = Vector3.Distance(a,b), width = Vector3.Distance(a,d);
                int n = vertices.Count;
                Vertex(a,start,0,paint,type,left);
                Vertex(b,start+length,0,paint,type,right);
                Vertex(c,start+length,width,paint,type,right);
                Vertex(d,start,width,paint,type,left);
                faces.Add(n); faces.Add(n+1); faces.Add(n+2);
                faces.Add(n); faces.Add(n+2); faces.Add(n+3);
            }

            private void Plank(Vector3 c, Vector3 size, Color32 paint, Surface type = Surface.Wood)
            {
                Vector3 u = X * (.5f * size.x), v = Y * (.5f * size.y), w = Z * (.5f * size.z);
                if (size.y > size.x && size.y > size.z) (u,v) = (v,-u);
                else if (size.z > size.x) (u,w) = (w,-u);
                Quad(c-u-v+w,c+u-v+w,c+u+v+w,c-u+v+w,paint,type);
                Quad(c+u-v-w,c-u-v-w,c-u+v-w,c+u+v-w,paint,type);
                Quad(c-u+v+w,c+u+v+w,c+u+v-w,c-u+v-w,paint,type);
                Quad(c-u-v-w,c+u-v-w,c+u-v+w,c-u-v+w,paint,type);
                Quad(c+u-v+w,c+u-v-w,c+u+v-w,c+u+v+w,paint,type);
                Quad(c-u-v-w,c-u-v+w,c-u+v+w,c-u+v-w,paint,type);
            }

            private void Tube(Vector3 a, Vector3 b, float r, Color32 paint, Surface type,
                int count = 7, float endRadius = 0, bool close = true)
            {
                if (endRadius <= 0) endRadius = r;
                var axis = (b-a).normalized;
                var p = Vector3.Cross(axis, Mathf.Abs(axis.y) < .9f ? Y : Z).normalized;
                var q = Vector3.Cross(axis,p);
                Vector3 Point(int i) => p * Mathf.Cos(i * Tau / count) + q * Mathf.Sin(i * Tau / count);
                for (int i=0;i<count;i++)
                {
                    Vector3 s = Point(i), t = Point((i+1)%count);
                    Quad(a+t*r,b+t*endRadius,b+s*endRadius,a+s*r,paint,type);
                    if (!close) continue;
                    Cap(a,a+t*r,a+s*r,paint,type);
                    Cap(b,b+s*endRadius,b+t*endRadius,paint,type);
                }
            }

            private void Cap(Vector3 a,Vector3 b,Vector3 c,Color32 paint,Surface type)
            {
                int n=vertices.Count;
                Vertex(a,0,0,paint,type,0);
                Vertex(b,.05f,0,paint,type,0);
                Vertex(c,0,.05f,paint,type,0);
                faces.Add(n); faces.Add(n+1); faces.Add(n+2);
            }

            private void Strand(float radius, params Vector3[] path)
            {
                for (int i=1;i<path.Length;i++)
                {
                    var direction=(path[i]-path[i-1]).normalized;
                    Tube(path[i-1]-direction*radius*.36f,path[i]+direction*radius*.36f,
                        radius,Twine,Surface.Hemp,6,close:false);
                }
            }

            private void Lashing(Vector3 origin,float radius,int turns)
            {
                var previous=origin+X*radius;
                for(int i=1;i<=turns*10;i++)
                {
                    float angle=i*Tau/10;
                    var next=origin+Y*(i*.00215f)+radius*(X*Mathf.Cos(angle)+Z*Mathf.Sin(angle));
                    Tube(previous,next,.012f,Twine,Surface.Hemp,5,close:false);
                    previous=next;
                }
            }

            private Mesh Finish(string name)
            {
                var mesh = new Mesh { name=name, hideFlags=HideFlags.DontSave };
                mesh.SetVertices(vertices);
                mesh.SetColors(paints);
                mesh.SetUVs(0,uv);
                mesh.SetUVs(1,details);
                mesh.SetTriangles(faces,0);
                mesh.RecalculateNormals();
                mesh.RecalculateBounds();
                mesh.UploadMeshData(true);
                return mesh;
            }

            private static readonly Color32 Copper = new Color32(191, 105, 52, 255);
            private static readonly Color32 Aged = new Color32(67, 126, 112, 255);

            internal Mesh Pump(float side, float reach)
            {
                // 榫座和铆钉，桶身沿边分成十二道纵纹木板。
                Plank(Y*.036f,new Vector3(.432f,.072f,.373f),Tar);
                Plank(Y*.089f,new Vector3(.381f,.047f,.33f),Edge);
                for(int i=-1;i<=1;i+=2)
                for(int j=-1;j<=1;j+=2)
                {
                    var v=new Vector3(i*.157f,.109f,j*.129f);
                    Tube(v,v+Y*.027f,.015f,Brass,Surface.Brass,6);
                }
                for(int j=0;j<12;j++)
                {
                    float a=j*Tau/12,b=(j+1)*Tau/12;
                    var p=X*Mathf.Cos(a)+Z*Mathf.Sin(a);
                    var q=X*Mathf.Cos(b)+Z*Mathf.Sin(b);
                    Quad(Y*.11f+p*.144f,Y*1.032f+p*.112f,Y*1.032f+q*.112f,Y*.11f+q*.144f,
                         j%3==0 ? Oak : j%3==1 ? Edge : Sap,Surface.Wood);
                }
                for(int j=0;j<4;j++)
                {
                    float h=.135f+j*.262f,r=.155f-.0088f*j;
                    Tube(Y*h,Y*(h+.052f),r,j==2 ? Teal : Band,Surface.Iron,12);
                    for(int i=0;i<6;i++)
                    {
                        var axis=X*Mathf.Cos(i*Tau/6)+Z*Mathf.Sin(i*Tau/6);
                        var p=Y*(h+.026f)+axis*(r-.009f);
                        Tube(p,p+axis*.014f,.009f,Brass,Surface.Brass,6,.007f);
                    }
                }
                Tube(Y*.228f,Y*.356f,.147f,Teal,Surface.Wood,12);
                Lashing(Y*.367f,.15f,3);
                Tube(Y*.99f,Y*1.052f,.131f,Copper,Surface.Brass,12,.112f);
                Tube(Y*1.05f,Y*1.098f,.092f,Band,Surface.Iron,10);
                Tube(Y*1.081f,Y*1.113f,.083f,Brass,Surface.Brass,10);
                Tube(Y*1.107f,Y*1.12f,.055f,Tar,Surface.Iron,10);
                // 出水颈经铜弯管转向舷外，端口设暗色内壁。
                var a0=Y*.827f+Z*.044f;
                var a1=Y*1.075f+Z*.254f;
                var a2=Y*1.075f+Z*(reach-.081f);
                var a3=Y*.984f+Z*reach;
                Tube(a0,a1,.075f,Copper,Surface.Brass,10,.058f);
                Tube(a1,a2,.059f,Copper,Surface.Brass,10);
                Tube(a2,a3,.060f,Copper,Surface.Brass,10);
                Tube(a1-Z*.035f,a1+Z*.05f,.069f,Aged,Surface.Brass,10);
                Tube(a2-Z*.038f,a2+Z*.019f,.068f,Brass,Surface.Brass,10);
                var outlet=(a3-a2).normalized;
                Tube(a3-outlet*.032f,a3+outlet*.006f,.065f,Brass,Surface.Brass,10);
                Tube(a3+outlet*.007f,a3+outlet*.01f,.05f,Band,Surface.Iron,10);
                // 摇臂双叉支架夹住转轴，避免活塞悬空。
                for(int sign=-1;sign<=1;sign+=2)
                {
                    var p=new Vector3(-side*LeverArm,0,sign*.055f);
                    Plank(p+Y*.824f,new Vector3(.059f,.983f,.031f),Oak);
                    Plank(p+Y*1.253f,new Vector3(.071f,.161f,.036f),Band,Surface.Iron);
                    Tube(p+Y*.35f,p*.57f+Y*.115f,.023f,Band,Surface.Iron);
                }
                Tube(new Vector3(-side*LeverArm,PivotY,-.097f),new Vector3(-side*LeverArm,PivotY,.097f),
                     .027f,Brass,Surface.Brass,10);
                return Finish("Reinforced timber pump");
            }

            internal Mesh Lever(float sign)
            {
                Vector3 axis=sign*X;
                Plank(axis*.266f,new Vector3(.686f,.059f,.064f),Edge);
                Plank(axis*.132f,new Vector3(.364f,.064f,.071f),Teal);
                Tube(axis*.49f,axis*.701f,.046f,Tar,Surface.Wood,10,.038f);
                for(int i=0;i<4;i++)
                    Tube(axis*(.507f+i*.046f),axis*(.527f+i*.046f),.046f-i*.0015f,
                        i==0 || i==3 ? Brass : Twine,i==0 || i==3 ? Surface.Brass : Surface.Hemp,10);
                return Finish("Brake and grip");
            }

            internal Mesh Rod()
            {
                Tube(-Y*.291f,Y*.004f,.034f,Copper,Surface.Brass,12);
                Tube(-Y*.101f,-Y*.073f,.043f,Brass,Surface.Brass,10);
                Tube(-Z*.052f,Z*.052f,.021f,Band,Surface.Iron,8);
                return Finish("Copper pump rod");
            }

            internal Mesh Rack()
            {
                // 两层、双面开口，每面每层三格。下部横梁跨前舱盖，边缘不伸入两侧通道。
                for(int level=0;level<3;level++)
                {
                    float h=.04f+.229f*level;
                    for(int j=0;j<5;j++)
                        Plank(new Vector3(0,h,(j-2)*.13f),new Vector3(.94f,.032f,.127f),j%2==0?Edge:Oak);
                    for(int s=-1;s<=1;s+=2)
                        Plank(new Vector3(0,h+.006f,s*.318f),new Vector3(.944f,.049f,.027f),
                            level==1 ? Teal : Tar);
                }
                for(int i=0;i<4;i++)
                {
                    float x=(i-1.5f)*.295f;
                    for(int s=-1;s<=1;s+=2)
                    {
                        var upright=new Vector3(x,.275f,s*.302f);
                        Plank(upright,new Vector3(.037f,.551f,.045f),Oak);
                        for(int j=0;j<3;j++)
                        {
                            var trim=new Vector3(x,.05f+j*.229f,s*.331f);
                            Plank(trim,new Vector3(.049f,.081f,.014f),Band,Surface.Iron);
                            Tube(trim,trim+Z*s*.013f,.011f,Brass,Surface.Brass,6);
                        }
                    }
                    if(i==0 || i==3)
                    {
                        Tube(new Vector3(x,.076f,-.296f),new Vector3(x,.484f,.296f),.016f,Teal,Surface.Wood,6);
                        Tube(new Vector3(x,.076f,.296f),new Vector3(x,.484f,-.296f),.016f,Teal,Surface.Wood,6);
                    }
                }
                for(int i=0;i<4;i++)
                    Plank(new Vector3((i-1.5f)*.229f,.272f,0),new Vector3(.226f,.448f,.018f),Tar);
                for(int s=-1;s<=1;s+=2)
                for(int i=0;i<2;i++)
                {
                    float h=.141f+.23f*i;
                    // 可拆卸的布衬和限位绳，空架不表示玩家已装货。
                    for(int j=-1;j<=1;j++)
                    {
                        float x=j*.294f;
                        Plank(new Vector3(x,h-.077f,.156f*s),new Vector3(.232f,.011f,.273f),
                            i==1 ? Sail : Teal,Surface.Cloth);
                        Strand(.008f,new Vector3(x-.145f,h,s*.341f),
                            new Vector3(x,h-.022f,s*.347f),new Vector3(x+.145f,h,s*.341f));
                    }
                }
                for(int i=-1;i<=1;i+=2)
                {
                    float x=i*.276f;
                    Plank(new Vector3(x,.524f,0),new Vector3(.056f,.019f,.66f),Band,Surface.Iron);
                    for(int s=-1;s<=1;s+=2)
                    {
                        var p=new Vector3(x,.533f,.271f*s);
                        Tube(p,p+Y*.009f,.013f,Brass,Surface.Brass);
                    }
                }
                return Finish("Twelve open cargo bays");
            }

            internal Mesh Water(int count, out Vector3[] points)
            {
                points=new Vector3[count*6];
                for(int i=0;i<count;i++)
                {
                    var hue=i%4==0 ? new Color32(224,248,240,255) : new Color32(99,185,209,255);
                    int first=i*6;
                    for(int j=0;j<6;j++) Vertex(Vector3.zero,0,0,hue,Surface.Iron,0);
                    if(i<StreamRings)
                    {
                        if(i>0)
                        for(int j=0;j<6;j++)
                        {
                            int a=first+j,b=first+(j+1)%6;
                            faces.Add(a-6); faces.Add(b-6); faces.Add(b);
                            faces.Add(a-6); faces.Add(b); faces.Add(a);
                        }
                        continue;
                    }
                    for(int j=0;j<4;j++)
                    {
                        int a=first+1+j,b=first+1+(j+1)%4;
                        faces.Add(first); faces.Add(b); faces.Add(a);
                        faces.Add(first+5); faces.Add(a); faces.Add(b);
                    }
                }
                var mesh=new Mesh { name="Pump outflow",hideFlags=HideFlags.DontSave };
                mesh.MarkDynamic();
                mesh.SetVertices(vertices);
                mesh.SetColors(paints);
                mesh.SetUVs(0,uv);
                mesh.SetUVs(1,details);
                mesh.SetTriangles(faces,0);
                return mesh;
            }
        }
    }
}
