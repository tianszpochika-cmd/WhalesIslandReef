using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
using Whalebone.Gameplay.UI;
using Whalebone.Systems.Factions;
using Whalebone.Systems.Navigation;

namespace Whalebone.Gameplay
{
    /// <summary>桅顶执旗方与两舷查验信号。仅在换旗时将原告示纹章烘成贴图，不构建 Canvas。</summary>
    internal sealed class PatrolColors : IDisposable
    {
        private const int Width=220, Height=140, Across=28, Down=12;
        private const int StripeX=16, StripeY=4, StripeVertices=(StripeX+1)*(StripeY+1);
        private readonly Transform ship, bunting, signal;
        private readonly Material coat;
        private readonly Mesh cloth, stripes, yard;
        private readonly Texture2D[] emblems = new Texture2D[4];
        private readonly Texture2D notices;
        private readonly Vector3[] flagPoints = new Vector3[(Across+1)*(Down+1)];
        private readonly Vector2[] pattern = new Vector2[(Across+1)*(Down+1)];
        private readonly Vector3[] pennants = new Vector3[2*StripeVertices];
        private readonly Vector2[] bands = new Vector2[2*StripeVertices];
        private readonly Vector3 top;
        private int flying;
        private long changedAt = -1, last = -1;
        private float from, raised;
        private bool requested, clear;

        internal PatrolColors(Transform root,Transform peak,Material spar,Material banner,Material checks)
        {
            ship=root;
            coat=banner;
            top=ship.InverseTransformPoint(peak.position)-Vector3.up*.112f;
            yard=Rigging();
            Mount("PatrolYard",yard,spar);
            cloth=Grid("Office colors",Across,Down,1);
            bunting=Mount("AuthorityFlag",cloth,coat);
            bunting.localPosition=top;
            bunting.gameObject.SetActive(false);

            // 查验与放行共用一张双面布贴图，整条横桁两端各有一片，从左右舷均可辨认。
            notices=Signals();
            checks.SetTexture("_BaseMap",notices);
            stripes=Grid("Inspection pennants",StripeX,StripeY,2);
            signal=Mount("InspectionSignal",stripes,checks);
            Bands(false);
            Reset();
        }

        private Transform Mount(string label,Mesh mesh,Material fabric)
        {
            var obj=new GameObject(label,typeof(MeshFilter),typeof(MeshRenderer));
            obj.transform.SetParent(ship,false);
            obj.GetComponent<MeshFilter>().sharedMesh=mesh;
            var renderer=obj.GetComponent<MeshRenderer>();
            renderer.sharedMaterial=fabric;
            renderer.shadowCastingMode=ShadowCastingMode.Off;
            return obj.transform;
        }

        private static Mesh Grid(string name,int nx,int ny,int count)
        {
            var result=new Mesh { name=name, hideFlags=HideFlags.DontSave };
            result.MarkDynamic();
            int n=(nx+1)*(ny+1);
            result.vertices=new Vector3[n*count];
            var faces=new int[nx*ny*6*count];
            int k=0;
            for (int panel=0;panel<count;panel++)
            for (int i=0;i<nx;i++)
            for (int j=0;j<ny;j++)
            {
                int a=panel*n+i*(ny+1)+j,b=a+ny+1;
                faces[k++]=a; faces[k++]=b; faces[k++]=b+1;
                faces[k++]=a; faces[k++]=b+1; faces[k++]=a+1;
            }
            result.triangles=faces;
            return result;
        }

        private static Texture2D Finish(string name,int w,int h,Color32[] pixels)
        {
            var tex=new Texture2D(w,h,TextureFormat.RGBA32,true,false)
            {
                name=name, wrapMode=TextureWrapMode.Clamp, filterMode=FilterMode.Trilinear,
                hideFlags=HideFlags.DontSave
            };
            tex.SetPixels32(pixels);
            tex.Apply(true,true);
            return tex;
        }

        private static Texture2D Emblem(int power)
        {
            // 使用 PortEnsign 自身的扁平着色三角形。逐面覆盖保留金边、缝线和铆眼的叠放顺序。
            var pixels=new Color32[Width*Height];
            for (int i=0;i<pixels.Length;i++) pixels[i]=new Color32(19,39,53,255);
            var parts=new List<UIVertex>(4800);
            using (var drawing=new VertexHelper())
            {
                PortEnsign.DrawMark(drawing,power);
                drawing.GetUIVertexStream(parts);
            }
            for (int i=0;i<parts.Count;i+=3)
            {
                Vector2 a=parts[i].position,b=parts[i+1].position,c=parts[i+2].position;
                var ink=parts[i].color;
                int left=Mathf.Max(0,Mathf.FloorToInt(Mathf.Min(a.x,Mathf.Min(b.x,c.x))));
                int right=Mathf.Min(Width-1,Mathf.FloorToInt(Mathf.Max(a.x,Mathf.Max(b.x,c.x))));
                int low=Mathf.Max(0,Mathf.FloorToInt(Mathf.Min(a.y,Mathf.Min(b.y,c.y))));
                int high=Mathf.Min(Height-1,Mathf.FloorToInt(Mathf.Max(a.y,Mathf.Max(b.y,c.y))));
                float sign=Side(a,b,c)<0 ? -1 : 1;
                for (int y=low;y<=high;y++)
                for (int x=left;x<=right;x++)
                {
                    var p=new Vector2(x+.5f,y+.5f);
                    if (Side(a,b,p)*sign>=0 && Side(b,c,p)*sign>=0 && Side(c,a,p)*sign>=0)
                        pixels[y*Width+x]=ink;
                }
            }
            return Finish("Harbor ensign "+power,Width,Height,pixels);
        }

        private static float Side(Vector2 a,Vector2 b,Vector2 p)
            => (b.x-a.x)*(p.y-a.y)-(b.y-a.y)*(p.x-a.x);

        private static Texture2D Signals()
        {
            const int w=256,h=64;
            var pixels=new Color32[w*h];
            var blue=new Color32(13,33,43,255);
            var yellow=new Color32(255,204,49,255);
            var linen=new Color32(255,251,221,255);
            var green=new Color32(17,127,91,255);
            for (int y=0;y<h;y++)
            for (int x=0;x<w;x++)
            {
                int u=x%128,v=Math.Abs(2*y-63);
                // 停船：黄底两道深色横杠。放行：绿底白色双折线。均用浅色包边。
                int arrow=u+v/2;
                var tint=x<128 ? (v>10 && v<37 ? blue : yellow) :
                    (Math.Abs(arrow-57)<10 || Math.Abs(arrow-99)<10 ? linen : green);
                if (v>=57 || u<5 || u>=124) tint=linen;
                if (u>=6 && u<=9) tint=blue;
                if ((x+y*3)%7==0) tint=Color32.Lerp(tint,blue,.095f);
                pixels[y*w+x]=tint;
            }
            return Finish("Hold and release",w,h,pixels);
        }

        private void Change(int power)
        {
            if (power==flying) return;
            flying=power;
            bool known=power>=1 && power<=4;
            bunting.gameObject.SetActive(known);
            if (!known) return;
            if (!emblems[power-1]) emblems[power-1]=Emblem(power);
            coat.SetTexture("_BaseMap",emblems[power-1]);
            for (int i=0;i<=Across;i++)
            for (int j=0;j<=Down;j++)
            {
                var v=PortEnsign.ClothUV(power,i/(float)Across,1-2*j/(float)Down);
                pattern[i*(Down+1)+j]=new Vector2(v.x/Width,v.y/Height);
            }
            cloth.uv=pattern;
        }

        private void Bands(bool release)
        {
            clear=release;
            for (int panel=0;panel<2;panel++)
            for (int i=0;i<=StripeX;i++)
            for (int j=0;j<=StripeY;j++)
                bands[panel*StripeVertices+i*(StripeY+1)+j]=new Vector2(
                    (release ? .5f : 0)+(.5f+127*i/(float)StripeX)/256, (.5f+63*j/(float)StripeY)/64);
            stripes.uv=bands;
        }

        internal void Reset()
        {
            last=changedAt=-1;
            from=raised=0;
            requested=false;
            signal.gameObject.SetActive(false);
            if (clear) Bands(false);
        }

        internal void Draw(FishingBoat boat,WeatherFrame frame,MaritimePower power,bool stop,bool release,int elapsed)
        {
            long tick=frame.Tick;
            bool visible=release ? elapsed<62 : stop;
            if (last==tick && visible==requested && clear==release && flying==(int)power) return;
            if (flying!=(int)power) Change((int)power);
            if (clear!=release) Bands(release);
            if (visible!=requested)
            {
                from=raised;
                changedAt=tick;
                requested=visible;
            }
            if (changedAt>=0)
                raised=Mathf.SmoothStep(from,requested ? 1:0,(tick-changedAt)/38f);
            float phase=(tick%200)*(2*Mathf.PI/200);
            var wind=ship.InverseTransformDirection(new Vector3((float)(frame.WindEast-boat.VelocityEast),
                0,(float)(frame.WindNorth-boat.VelocityNorth)));
            wind.y=0;
            float fullness=Mathf.Clamp01(wind.magnitude/9);
            var flow=wind.sqrMagnitude>.01f ? wind.normalized : Vector3.left;
            var cross=Vector3.Cross(Vector3.up,flow);
            if (bunting.gameObject.activeSelf)
            {
                for (int i=0;i<pattern.Length;i++)
                {
                    // 以原图展开坐标定位每个顶点，保留燕尾、单尖、三舌和斜尾的真实外轮廓。
                    float u=(pattern[i].x*Width-8)/206;
                    float v=(pattern[i].y*Height-131)/206;
                    float wave=Mathf.Sin(8*u-4*phase+.38f*v)+.32f*Mathf.Sin(16*u-7*phase);
                    float ripple=u*(.17f+.083f*fullness)*wave;
                    float lift=3.18f*v + u*(.083f*wave-u*(.12f+.55f*(1-fullness)));
                    flagPoints[i]=flow*(.085f+u*(2.94f+.24f*fullness))+cross*ripple+Vector3.up*lift;
                }
                Update(cloth,flagPoints);
            }
            if (signal.gameObject.activeSelf!=(requested || raised>0))
                signal.gameObject.SetActive(requested || raised>0);
            if (signal.gameObject.activeSelf) Raise(phase,fullness);
            last=tick;
        }

        private void Raise(float phase,float fullness)
        {
            float y=Mathf.Lerp(3.01f,9.96f,raised);
            signal.localPosition=new Vector3(1.65f-(y-1.2f)*(.47f/13.02f),y,0);
            for (int panel=0;panel<2;panel++)
            for (int i=0;i<=StripeX;i++)
            {
                float u=i/(float)StripeX;
                float bend=u*Mathf.Sin(9*u-6*phase+panel*.67f);
                for (int j=0;j<=StripeY;j++)
                {
                    float v=j/(float)StripeY;
                    float x=.047f*v + u*(.31f+2.07f*raised);
                    float drop=1.14f*v + u*u*(.18f+.12f*(1-fullness))+.081f*bend;
                    float side=1.56f+(.145f+.048f*fullness)*bend+.08f*u*v;
                    pennants[panel*StripeVertices+i*(StripeY+1)+j]=new Vector3(x,-drop,panel==0 ? -side : side);
                }
            }
            Update(stripes,pennants);
        }

        private static void Update(Mesh mesh,Vector3[] points)
        {
            mesh.vertices=points;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
        }

        private static Mesh Rigging()
        {
            // 横桁、滑轮铜套和两根下垂的信号索使用原船图集。
            var points=new List<Vector3>();
            var uv=new List<Vector2>();
            var faces=new List<int>();
            void Stay(Vector3 a,Vector3 b,float radius,int cell)
            {
                var axis=(b-a).normalized;
                var x=Vector3.Cross(axis,Vector3.right).normalized;
                var z=Vector3.Cross(axis,x);
                var tile=new Vector2(cell%4,cell/4)*.25f;
                int start=points.Count;
                for (int i=0;i<=8;i++)
                {
                    float t=Mathf.PI*i*.25f;
                    var v=radius*(x*Mathf.Cos(t)+z*Mathf.Sin(t));
                    points.Add(a+v);
                    points.Add(b+v);
                    uv.Add(tile+new Vector2(.017f,.019f+i*.026f));
                    uv.Add(tile+new Vector2(.233f,.019f+i*.026f));
                    if (i==0) continue;
                    int n=start+i*2;
                    faces.Add(n-2); faces.Add(n); faces.Add(n+1);
                    faces.Add(n-2); faces.Add(n+1); faces.Add(n-1);
                }
            }
            var yardCentre=new Vector3(1.329f,10.081f,0);
            Stay(yardCentre-Vector3.forward*1.76f,yardCentre+Vector3.forward*1.76f,.069f,3);
            for (int side=-1;side<=1;side+=2)
            {
                var tip=yardCentre+Vector3.forward*(1.56f*side);
                Stay(tip-Vector3.forward*.081f,tip+Vector3.forward*.081f,.105f,6);
                Stay(tip,new Vector3(1.26f,12.3f,0),.014f,11);
                var post=new Vector3(1.62f,1.84f,side*1.56f);
                Stay(tip,post,.016f,11);
                Stay(post-Vector3.up*.64f,post,.049f,3);
                Stay(post-Vector3.up*.065f,post+Vector3.up*.029f,.062f,6);
            }
            var mesh=new Mesh { name="Inspection halyards",hideFlags=HideFlags.DontSave };
            mesh.SetVertices(points);
            mesh.SetUVs(0,uv);
            mesh.SetTriangles(faces,0);
            mesh.RecalculateNormals();
            mesh.UploadMeshData(true);
            return mesh;
        }

        public void Dispose()
        {
            HarborRival.Release(cloth);
            HarborRival.Release(stripes);
            HarborRival.Release(yard);
            HarborRival.Release(notices);
            foreach (var emblem in emblems) HarborRival.Release(emblem);
        }
    }
}
