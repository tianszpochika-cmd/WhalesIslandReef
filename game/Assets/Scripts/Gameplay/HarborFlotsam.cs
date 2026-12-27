using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Whalebone.Systems.Navigation;
using Object = UnityEngine.Object;

namespace Whalebone.Gameplay
{
    /// <summary>最近一批漂货的外观。所有坐标、货量和可见距离都由航行现场给出，不自行漂移或执行打捞。</summary>
    internal sealed class HarborFlotsam : IDisposable
    {
        private static readonly int State = Shader.PropertyToID("_DriftWeather");
        private GameObject root;
        private Mesh cargo;
        private Material finish;
        private bool unavailable, disposed;

        internal HarborFlotsam() { }

        internal void Draw(SeaSampler sea, WeatherFrame frame, double east, double north, int units, double distance)
        {
            if (disposed || unavailable) return;
            if (sea == null || units <= 0 || !(distance >= 0 && distance <= 90))
            {
                Hide();
                return;
            }
            var wave = sea.Sample(east, north, frame);
            if (wave.IsFallback)
            {
                Hide();
                return;
            }
            if (!root && !Create()) return;
            const int period = WeatherClock.TicksPerSecond * 8;
            float t = (frame.Tick % period) * (2 * Mathf.PI / period);
            float wind = Mathf.Clamp01((float)frame.WindSpeed / 14);
            var normal = new Vector3((float)wave.NormalX, (float)wave.NormalY, (float)wave.NormalZ);
            // 旗帜沿模型 +X 展开，风向是以北为零度、顺时针增加的吹向。
            float yaw = (float)frame.WindBearing - 90f + 4.5f * wind * Mathf.Sin(t * 2);
            var heading = Quaternion.Euler(0, yaw, 0) * Vector3.forward;
            var orientation = Quaternion.LookRotation(Vector3.ProjectOnPlane(heading, normal), normal);
            root.transform.SetPositionAndRotation(new Vector3((float)east, (float)wave.Height, (float)north), orientation);
            finish.SetVector(State, new Vector4(t, wind, (float)frame.Daylight, (float)frame.Rain));
            if (!root.activeSelf) root.SetActive(true);
        }

        // 甲板显示一件最外侧的散货。每个物理姿态可重建相同位置，不影响阻挡、重量或真实货单。
        internal void OnDeck(Transform vessel,bool large,double kilograms,double heel,WeatherFrame frame)
        {
            if (disposed || unavailable) return;
            if (kilograms<=0 || !vessel) { Hide(); return; }
            if (!root)
            {
                if (!Create(true)) return;
                root.transform.SetParent(vessel,false);
                root.transform.localScale=large ? new Vector3(.36f,.28f,.36f) : new Vector3(.19f,.17f,.19f);
                finish.SetFloat("_OnDeck",1);
            }
            float travel=Mathf.InverseLerp(25,45,(float)Math.Abs(heel));
            float offset=-Mathf.Sign((float)heel)*Mathf.SmoothStep(0,large ? .175f : .155f,travel);
            root.transform.localPosition=large ? new Vector3(-2.99f,1.446f,offset) : new Vector3(1.865f,.557f,offset);
            finish.SetVector(State,new Vector4(0,0,(float)frame.Daylight,(float)frame.Rain));
            if (!root.activeSelf) root.SetActive(true);
        }

        private bool Create(bool onDeck=false)
        {
            var shader = Resources.Load<Shader>("Effects/FlotsamSurface");
            if (!shader || !shader.isSupported)
            {
                unavailable = true;
                Debug.LogWarning("[Flotsam] 未能加载漂浮货箱材质");
                return false;
            }
            cargo = new Builder().Build(onDeck);
            finish = new Material(shader) { name = "Flotsam surface", hideFlags = HideFlags.DontSave };
            root = new GameObject(onDeck ? "DeckCargo" : "HarborFlotsam", typeof(MeshFilter), typeof(MeshRenderer))
            {
                hideFlags = HideFlags.DontSave
            };
            root.GetComponent<MeshFilter>().sharedMesh = cargo;
            var renderer = root.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = finish;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return true;
        }

        private void Hide()
        {
            if (root && root.activeSelf) root.SetActive(false);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            Hide();
            Release(root);
            Release(finish);
            Release(cargo);
            root = null;
            finish = null;
            cargo = null;
        }

        private static void Release(Object value)
        {
            if (!value) return;
            if (Application.isPlaying) Object.Destroy(value);
            else Object.DestroyImmediate(value);
        }

        // 单个渲染器。只在首次进入观察范围时生成一次，顶点颜色决定部件底色，第二套 UV 指定表面和帆布形变权重。
        private sealed class Builder
        {
            private enum Surface { Wood, Iron, Hemp, Cloth, Glass, Brass }
            private static readonly Color32 Oak = new Color32(165, 99, 49, 255);
            private static readonly Color32 Edge = new Color32(190, 132, 70, 255);
            private static readonly Color32 Sap = new Color32(210, 159, 93, 255);
            private static readonly Color32 Tar = new Color32(81, 47, 30, 255);
            private static readonly Color32 Teal = new Color32(28, 99, 101, 255);
            private static readonly Color32 Band = new Color32(53, 58, 54, 255);
            private static readonly Color32 Brass = new Color32(190, 129, 58, 255);
            private static readonly Color32 Twine = new Color32(201, 164, 105, 255);
            private static readonly Color32 Sail = new Color32(249, 226, 167, 255);
            private static readonly Color32 Rust = new Color32(221, 65, 33, 255);
            private static readonly Color32 Lamp = new Color32(255, 183, 66, 255);
            private static readonly Vector3 X = Vector3.right, Y = Vector3.up, Z = Vector3.forward;
            private const float Tau = Mathf.PI * 2;
            private readonly List<Vector3> vertices = new List<Vector3>(10000);
            private readonly List<Color32> paints = new List<Color32>(10000);
            private readonly List<Vector2> uv = new List<Vector2>(10000);
            private readonly List<Vector2> details = new List<Vector2>(10000);
            private readonly List<int> faces = new List<int>(15000);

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

            private void Chest()
            {
                // 箱体 1.14 × 0.78 m。板芯下沉，外包局部脱漆的木边、铁箍和铆头。
                Plank(new Vector3(0,.046f,0),new Vector3(1.10f,.59f,.73f),Tar);
                for(int i=0;i<5;i++)
                {
                    var paint=i==0 || i==4 ? Edge : i==2 ? Sap : Oak;
                    Plank(new Vector3(0,.356f,(i-2)*.15f),new Vector3(1.107f,.041f,.145f),paint);
                    for(int sign=-1;sign<=1;sign+=2)
                        Plank(new Vector3(0,-.178f+.114f*i,.371f*sign),new Vector3(1.095f,.109f,.033f),
                            i==3 ? Teal : paint);
                }
                for(int sign=-1;sign<=1;sign+=2)
                {
                    float edge=.569f*sign;
                    for(int i=0;i<5;i++)
                        Plank(new Vector3(edge,-.178f+.114f*i,0),new Vector3(.042f,.109f,.752f),
                            i==3 ? Teal : i%2==0 ? Edge : Oak);
                    for(int face=-1;face<=1;face+=2)
                    {
                        float z=.396f*face;
                        Plank(new Vector3(.507f*sign,.053f,z),new Vector3(.078f,.628f,.037f),Tar);
                        Plank(new Vector3(.354f*sign,.061f,z),new Vector3(.062f,.653f,.026f),Band,Surface.Iron);
                        for(int row=0;row<3;row++)
                        {
                            Vector3 stud=new Vector3(.354f*sign,.026f+.148f*row,z);
                            Tube(stud,stud+Z*face*.023f,.013f,Brass,Surface.Brass,7,.009f);
                        }
                    }
                    Plank(new Vector3(.354f*sign,.387f,0),new Vector3(.062f,.023f,.803f),Band,Surface.Iron);
                    Plank(new Vector3(0,.332f,.39f*sign),new Vector3(1.14f,.041f,.031f),Edge);
                    Plank(new Vector3(0,.22f,.407f*sign),new Vector3(.137f,.185f,.028f),Band,Surface.Iron);
                    Plank(new Vector3(0,.205f,.431f*sign),new Vector3(.093f,.094f,.021f),Brass,Surface.Brass);
                    Plank(new Vector3(0,.209f,.444f*sign),new Vector3(.017f,.044f,.009f),Band,Surface.Iron);
                }
            }

            private void Bale()
            {
                // 船帆布包，封口缝和交叉麻绳沿圆角截面包紧。
                var c=new Vector3(.162f,.506f,.021f);
                for(int i=0;i<12;i++)
                {
                    Vector3 Arc(int j,float end)
                    {
                        float a=Tau*j/12;
                        return c+X*end+Y*(.127f*Mathf.Sin(a))+Z*(.228f*Mathf.Cos(a));
                    }
                    float shift=i%2==0 ? .006f : -.006f;
                    var left=Arc(i,-.264f+shift);
                    var right=Arc(i,.264f+shift);
                    var nextL=Arc(i+1,-.264f-shift);
                    var nextR=Arc(i+1,.264f-shift);
                    Quad(left,right,nextR,nextL,i==2||i==3 ? Sail : new Color32(205,174,120,255),Surface.Cloth);
                    Cap(c-X*.294f,left,nextL,Sail,Surface.Cloth);
                    Cap(c+X*.294f,nextR,right,Sail,Surface.Cloth);
                }
                for (int i=-1;i<=1;i++)
                {
                    float x=c.x+i*.183f;
                    Strand(.016f,new Vector3(x,-.146f,-.415f),new Vector3(x,.361f,-.415f),
                        new Vector3(x,.451f,-.251f),new Vector3(x,.589f,-.135f),
                        new Vector3(x,.651f,.024f),new Vector3(x,.586f,.194f),
                        new Vector3(x,.432f,.272f),new Vector3(x,.36f,.417f),
                        new Vector3(x,-.145f,.417f));
                }
                Strand(.014f,new Vector3(-.6f,-.085f,0),new Vector3(-.6f,.387f,0),new Vector3(-.14f,.444f,0),
                    new Vector3(-.084f,.644f,0),new Vector3(.39f,.656f,0),new Vector3(.468f,.442f,0),
                    new Vector3(.603f,.39f,0),new Vector3(.603f,-.089f,0));
                for(int s=-1;s<=1;s+=2)
                {
                    Strand(.010f,c+Y*.149f,c+new Vector3(s*.052f,.198f,.039f),c+new Vector3(s*.082f,.16f,.035f),
                        c+new Vector3(s*.014f,.148f,0),c+new Vector3(s*.064f,.138f,-.122f));
                }
            }

            private void Daymark()
            {
                Vector3 staff=new Vector3(-.37f,0,.114f);
                Tube(staff+Y*.355f,staff+Y*1.749f,.039f,Edge,Surface.Wood,9,.022f);
                Tube(staff+Y*1.731f,staff+Y*1.796f,.041f,Brass,Surface.Brass,8,.014f);
                Lashing(staff+Y*.416f,.044f,4);
                Lashing(staff+Y*1.253f,.034f,2);
                Lashing(staff+Y*1.665f,.032f,2);
                // 上下两道绳索扣住旗角，尾端叉口与旗边在风中独立起伏。
                for(int i=0;i<10;i++)
                for(int j=0;j<4;j++)
                {
                    Vector3 Point(int col,int row)
                    {
                        float t=col*.1f, f=row*.25f;
                        float notch=Mathf.Max(0,t-.69f)*(1-Mathf.Abs(2*f-1))*.52f;
                        return staff+new Vector3(.018f+t*.781f-notch,1.278f+.41f*f-.049f*t,
                            t*.038f*Mathf.Sin(t*7));
                    }
                    Quad(Point(i,j),Point(i+1,j),Point(i+1,j+1),Point(i,j+1),
                        i==2||i==3 ? Sail : Rust,Surface.Cloth,i*.078f,i*.1f,(i+1)*.1f);
                }
                Vector3 pole=staff+Y*1.16f;
                Tube(pole-X*.027f,pole+X*.315f,.022f,Band,Surface.Iron);
                Vector3 lamp=new Vector3(-.132f,.924f,.114f);
                Tube(pole+X*.238f,lamp+Y*.139f,.011f,Band,Surface.Iron,6);
                Tube(lamp-Y*.114f,lamp+Y*.114f,.091f,Lamp,Surface.Glass,8);
                Tube(lamp-Y*.146f,lamp-Y*.107f,.113f,Brass,Surface.Brass,8);
                Tube(lamp+Y*.107f,lamp+Y*.170f,.129f,Band,Surface.Iron,8,.048f);
                for(int i=0;i<4;i++)
                {
                    float a=(i+.5f)*Tau/4;
                    Vector3 stem=lamp+.096f*(X*Mathf.Cos(a)+Z*Mathf.Sin(a));
                    Tube(stem-Y*.117f,stem+Y*.117f,.009f,Brass,Surface.Brass,5);
                }
            }

            internal Mesh Build(bool onDeck)
            {
                Chest();
                Bale();
                if (!onDeck) Daymark();
                var mesh=new Mesh { name="Roped cargo and signal pennant",hideFlags=HideFlags.DontSave };
                mesh.SetVertices(vertices);
                mesh.SetColors(paints);
                mesh.SetUVs(0,uv);
                mesh.SetUVs(1,details);
                mesh.SetTriangles(faces,0);
                mesh.RecalculateNormals();
                var limits=mesh.bounds;
                limits.Expand(new Vector3(.20f,.26f,.38f));
                mesh.bounds=limits;
                mesh.UploadMeshData(true);
                return mesh;
            }
        }
    }
}
