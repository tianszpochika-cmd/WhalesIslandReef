using UnityEngine;
using UnityEngine.UI;

namespace Whalebone.Gameplay.UI
{
    /// <summary>港务告示上的四面中性旗。每面旗有独立纹章与尾口，不以颜色或文字区分。</summary>
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class PortEnsign : MaskableGraphic
    {
        private static readonly Color32 Ink = new Color32(19, 39, 53, 255);
        private static readonly Color32 Light = new Color32(255, 244, 209, 255);
        private static readonly Color32 Gold = new Color32(239, 189, 98, 255);
        private static readonly Color32 Ochre = new Color32(170, 109, 41, 255);
        private static readonly Color32[] Fields =
        {
            new Color32(32, 76, 121, 255), new Color32(24, 114, 105, 255),
            new Color32(164, 60, 37, 255), new Color32(108, 61, 110, 255)
        };

        [SerializeField] private int power;

        internal static PortEnsign Attach(Transform parent, string name, int power,
            float x, float y, float width, float height)
        {
            if (power < 1 || power > 4) throw new System.ArgumentOutOfRangeException(nameof(power));
            var rect = BookStyle.Element(parent, name, x, y, width, height);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, .5f);
            var flag = rect.gameObject.AddComponent<PortEnsign>();
            flag.raycastTarget = false;
            flag.power = power;
            flag.SetVerticesDirty();
            return flag;
        }

        protected override void Awake()
        {
            base.Awake();
            useLegacyMeshGeneration = false;
            raycastTarget = false;
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            Rect r = rectTransform.rect;
            if (power < 1 || power > 4 || r.width <= 0 || r.height <= 0) return;
            float scale = Mathf.Min(r.width / 110, r.height / 70);
            new Emblem(mesh, scale, r.center - Vector2.right * (9 * scale), power).Draw();
        }

        // 以徽心为原点，110 × 70 设计单位。海图画笔和旗面公用一张 UI 网格。
        internal static void DrawMark(VertexHelper mesh,int power) =>
            new Emblem(mesh,2f,new Vector2(92,70),power).Draw();
        internal static Vector2 ClothUV(int power,float u,float v) =>
            new Emblem(null,2f,new Vector2(92,70),power).Edge(u,v);

        private readonly struct Emblem
        {
            private readonly ChartPen pen;
            private readonly Vector2 origin;
            private readonly float scale;
            private readonly int kind;
            private readonly Color32 field;

            internal Emblem(VertexHelper mesh, float scale, Vector2 origin, int kind)
            {
                pen = new ChartPen(mesh);
                this.scale = scale;
                this.origin = origin;
                this.kind = kind;
                field = Fields[kind - 1];
            }

            private Vector2 P(float x, float y) => origin + new Vector2(x, y) * scale;
            private void Line(Vector2 a, Vector2 b, float width, Color32 hue)
                => pen.Line(a, b, width * scale, hue);
            private void Dot(Vector2 at, float radius, Color32 hue)
                => pen.Oval(at, radius * scale, radius * scale, hue);
            private void Ring(Vector2 at, float radius, float width, Color32 hue)
                => pen.Ring(at, radius * scale, radius * scale, width * scale, hue);
            private void Quad(Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color32 hue)
            {
                pen.Tri(a, b, c, hue);
                pen.Tri(a, c, d, hue);
            }

            internal Vector2 Edge(float u, float v)
            {
                //      锚：燕尾；海鸟：单尖；日轮：三舌；海星：斜尾。
                float a = Mathf.Abs(v);
                float cut = kind == 1 ? 19 * (1-a) : kind == 2 ? 17 * a :
                    kind == 3 ? 13 * (1-Mathf.Abs(2*a-1)) : 10 - 8*v;
                float wave = Mathf.Sin(u * 2 * Mathf.PI) * 1.4f + u * Mathf.Sin(11*u) * 1.1f;
                return P(-42 + 103*u - cut*u*u*u, wave + v*(30.5f - u * 2.6f));
            }

            private void Panel(float left, float right, Color32 hue)
            {
                for (int k=-2; k<2; k++)
                    Quad(Edge(left,k*.5f), Edge(left,(k+1)*.5f),
                        Edge(right,(k+1)*.5f), Edge(right,k*.5f), hue);
            }

            private void Cloth()
            {
                const int columns = 28;
                for (int i=0; i<columns; i++)
                {
                    float a=i/(float)columns, b=(i+1)/(float)columns;
                    float shade = .115f + .095f * Mathf.Sin(14*a) + .043f * Mathf.Sin(24*a);
                    Panel(a,b,Color32.Lerp(field,Ink,shade));
                }
                // 旗尾有一道回折边，顶部和底部留细小针脚。
                Panel(.961f,.973f,Gold);
                Panel(.973f,1,Color32.Lerp(field,Ink,.55f));
                for (int s=-1; s<=1; s+=2)
                {
                    for (int i=0; i<columns; i++)
                    {
                        float a=i/(float)columns, b=(i+1)/(float)columns;
                        Line(Edge(a,s), Edge(b,s), 1.8f, Ink);
                        Line(Edge(a,s*.95f), Edge(b,s*.95f), 1.38f, Gold);
                        if (i>2 && i<26 && scale>=.67f)
                            Line(Edge(a,s*.893f),Edge(a+.021f,s*.893f),.81f,Light);
                    }
                    for (int i=0; i<2; i++)
                        Line(Edge(1,s*i*.5f),Edge(1,s*(i+1)*.5f),1.65f,Ink);
                }
                // 黄铜绳眼和帆布套筒。
                Panel(0,.077f,Gold);
                Panel(.012f,.05f,Light);
                Line(Edge(0,-1),Edge(0,1),1.55f,Ink);
                Line(Edge(.077f,-1),Edge(.077f,1),1.3f,Ink);
                for (int s=-1; s<=1; s+=2)
                {
                    Vector2 eye=Edge(.038f,s*.716f);
                    Dot(eye,2.44f,Ochre);
                    Dot(eye,1.39f,Ink);
                    // 尾部的菱形收针。
                    var pin = P(34,s*14);
                    var dx = Vector2.right*(3.3f*scale);
                    var dy = Vector2.up*(2.3f*scale);
                    Quad(pin-dx,pin+dy,pin+dx,pin-dy,Gold);
                }
            }

            internal void Draw()
            {
                Cloth();
                Dot(origin,24.55f,Color32.Lerp(field,Ink,.61f));
                Ring(origin,25.1f,1.36f,Gold);
                Ring(origin,23.26f,.67f,Color32.Lerp(Gold,field,.48f));
                switch (kind)
                {
                    case 1: Anchor(); break;
                    case 2: Bird(); break;
                    case 3: Sun(); break;
                    case 4: Starfish(); break;
                }
            }

            private void Anchor()
            {
                Line(P(0,11),P(0,-16),4.4f,Light);
                Ring(P(0,14.6f),5.45f,2.7f,Light);
                Line(P(-11,6.6f),P(11,6.6f),3.6f,Gold);
                for (int s=-1; s<=1; s+=2)
                {
                    Dot(P(11*s,6.6f),2.3f,Light);
                    var last=P(0,-15.9f);
                    for (int i=1; i<=8; i++)
                    {
                        float a=i*.15f;
                        var next=P(s*16.9f*Mathf.Sin(a),.5f-16.4f*Mathf.Cos(a));
                        Line(last,next,3.5f,Light);
                        last=next;
                    }
                    pen.Tri(P(s*18.8f,1.8f),P(s*10.2f,-4.8f),P(s*18.5f,-8.2f),Gold);
                }
                pen.Tri(P(-4.1f,-15.6f),P(0,-20.3f),P(4.1f,-15.6f),Gold);
                Line(P(-2.5f,-1),P(2.5f,1),1.45f,Ochre);
                Line(P(-2.5f,-4),P(2.5f,-2),1.45f,Gold);
            }

            private void Bird()
            {
                // 振翅的海鸟，翼尖、喙和分叉的尾羽在缩图上也保持分离。
                for (int s=-1; s<=1; s+=2)
                {
                    var shoulder=P(1.2f*s,-1.4f);
                    var elbow=P(10*s,11.4f);
                    var wing=P(21*s,7.3f);
                    Quad(shoulder,P(0,4),elbow,P(14*s,4.8f),Light);
                    pen.Tri(elbow,P(14*s,4.8f),wing,Light);
                    pen.Tri(shoulder,P(9*s,6.8f),P(18*s,2.5f),Light);
                    pen.Tri(shoulder,P(7*s,3.2f),P(13*s,-1.7f),Gold);
                    pen.Tri(P(0,-3),P(3*s,-4.6f),P(8*s,-17.5f),Light);
                    pen.Tri(P(0,-4),P(0,-11),P(8*s,-17.5f),Gold);
                }
                pen.Oval(P(0,-1.8f),4.17f*scale,7.57f*scale,Light);
                Dot(P(1.9f,6.6f),3.7f,Light);
                pen.Tri(P(4.7f,7.7f),P(10.2f,5.2f),P(4.4f,4.5f),Gold);
                Dot(P(2.9f,7.5f),.98f,Ink);
            }

            private void Sun()
            {
                for (int i=0;i<16;i++)
                {
                    float a=i*Mathf.PI/8;
                    var dir=ChartPen.Axis(a);
                    var side=new Vector2(dir.y,-dir.x);
                    bool longRay=(i%2)==0;
                    var basePoint=origin+dir*(11.65f*scale);
                    var w=side*((longRay ? 2.15f : 1.5f)*scale);
                    var tip=origin+dir*((longRay ? 21 : 16.4f)*scale);
                    pen.Tri(basePoint-w,tip,basePoint+w,longRay ? Light : Gold);
                }
                Dot(origin,10.1f,Light);
                Dot(origin,7.92f,Gold);
                Dot(P(-1.15f,1.3f),5.1f,Light);
            }

            private void Starfish()
            {
                for (int i=0;i<5;i++)
                {
                    Vector2 dir=ChartPen.Axis(i*2*Mathf.PI/5+.09f);
                    Vector2 side=new Vector2(dir.y,-dir.x);
                    Vector2 root=origin+dir*(6.4f*scale);
                    Vector2 mid=origin+(dir*13+side*.74f)*scale;
                    Vector2 tip=origin+(dir*19.9f+side*2.25f)*scale;
                    var wide=side*(5.18f*scale);
                    var narrow=side*(2.65f*scale);
                    Quad(root-wide,mid-narrow,mid+narrow,root+wide,Light);
                    Quad(mid-narrow,tip-side*scale,tip+side*scale,mid+narrow,Light);
                    pen.Tri(root,mid,mid+narrow,Gold);
                    pen.Tri(mid,tip,mid+narrow,Gold);
                    Dot(tip,1.15f,Light);
                    Dot(root,1.4f,Ochre);
                    Dot(mid-dir*(2.55f*scale),1.05f,field);
                    if (scale>=.68f) Dot(mid+dir*(1.65f*scale),.83f,Ochre);
                }
                Dot(origin,7.5f,Light);
                Dot(origin,4.15f,Gold);
                Dot(origin,1.83f,field);
            }
        }
    }
}
