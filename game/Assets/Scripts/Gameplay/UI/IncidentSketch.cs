using UnityEngine;
using UnityEngine.UI;
using Whalebone.Systems.Events;

namespace Whalebone.Gameplay.UI
{
    /// <summary>八幅航海日志钢笔画。共用一个透明 UI 网格，翻页时生成，不依赖贴图和场景物体。</summary>
    [RequireComponent(typeof(CanvasRenderer))]
    [DisallowMultipleComponent]
    internal sealed class IncidentSketch : MaskableGraphic
    {
        private static readonly Color32 Ink = new Color32(23, 60, 62, 255);
        private static readonly Color32 Sea = new Color32(36, 87, 85, 241);
        private static readonly Color32 Umber = new Color32(93, 60, 37, 255);
        private static readonly Color32 Gold = new Color32(188, 115, 35, 255);
        private static readonly Color32 Straw = new Color32(231, 182, 84, 255);
        private static readonly Color32 Light = new Color32(250, 241, 207, 255);
        private static readonly Color32 Mist = new Color32(82, 117, 103, 89);
        private static readonly Color32 Tint = new Color32(55, 122, 116, 69);
        private static readonly Color32 Sepia = new Color32(144, 87, 42, 84);
        private static readonly Color32 Far = new Color32(54, 93, 89, 145);
        private static readonly Color32 Wood = new Color32(177, 124, 68, 255);
        private static readonly Color32 Pale = new Color32(232, 214, 169, 255);

        private VoyageEvent current;
        private VertexHelper canvasMesh;
        private Vector2 origin;
        private float scale;
        private readonly int[] order = new int[64];

        protected override void Awake()
        {
            base.Awake();
            useLegacyMeshGeneration=false;
            raycastTarget = false;
        }

        /// <summary>按已提交的见闻选择图版。传入零或未知种类时清空。</summary>
        internal void Show(VoyageEvent kind)
        {
            if (kind == current) return;
            current = kind;
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            var rect = rectTransform.rect;
            scale = Mathf.Min(rect.width / 632, rect.height / 208);
            if (scale <= 0) return;
            origin = rect.center + new Vector2(-316, 104) * scale;
            canvasMesh = mesh;
            try
            {
                switch (current)
                {
                    case VoyageEvent.Squall: Squall(); break;
                    case VoyageEvent.FogWatch: Fog(); break;
                    case VoyageEvent.Embers: Fire(); break;
                    case VoyageEvent.RationFight: Rations(); break;
                    case VoyageEvent.Agitation: Discontent(); break;
                    case VoyageEvent.TavernQuarrel: Tavern(); break;
                    case VoyageEvent.WreckClue: Driftwood(); break;
                    case VoyageEvent.ParrotGrove: Macaw(); break;
                }
            }
            finally { canvasMesh = null; }
        }

        // 插图坐标为纸页左上角起点；只在送入画布时统一换算坐标和透明度。
        private void Vertex(Vector2 p, Color32 paint)
        {
            canvasMesh.AddVert(origin + new Vector2(p.x, -p.y) * scale, (Color)paint * color, Vector2.zero);
        }

        private void Link(int a, int b)
        {
            canvasMesh.AddTriangle(a, a + 1, b);
            canvasMesh.AddTriangle(a + 1, b + 1, b);
        }

        private void Edge(Vector2 a, Vector2 b, float width, Color32 paint)
        {
            Vector2 d = b - a;
            if (d.sqrMagnitude < .0001f) return;
            Vector2 n = new Vector2(-d.y, d.x).normalized;
            // 细笔触加透明边，降低在 720p 日志中缩小时的断线感。
            float radius = Mathf.Max(.14f, .5f * width - .41f);
            var body = n * radius;
            var fringe = n * (radius + .91f);
            var clear = new Color32(paint.r, paint.g, paint.b, 0);
            int k = canvasMesh.currentVertCount;
            Vertex(a - fringe, clear); Vertex(b - fringe, clear);
            Vertex(a - body, paint); Vertex(b - body, paint);
            Vertex(a + body, paint); Vertex(b + body, paint);
            Vertex(a + fringe, clear); Vertex(b + fringe, clear);
            for (int i = 0; i < 3; i++) Link(k + i * 2, k + i * 2 + 2);
        }

        private static Vector2 Pt(float[] xy, int i) => new Vector2(xy[i * 2], xy[i * 2 + 1]);

        private void Line(Color32 c, float w, float x, float y, float u, float v)
            => Edge(new Vector2(x, y), new Vector2(u, v), w, c);

        private void Pen(Color32 c, float w, params float[] xy)
        {
            for (int i = 1; i < xy.Length / 2; i++) Edge(Pt(xy, i - 1), Pt(xy, i), w, c);
        }

        // 由控制点插值出渐细的曲线。小半径和较大的姿态线分别控制采样数。
        private void Arc(Color32 c, float w, params float[] xy)
        {
            int end = xy.Length / 2 - 1;
            var previous = Pt(xy, 0);
            for (int i = 0; i < end; i++)
            {
                Vector2 a = Pt(xy, Mathf.Max(0, i - 1)), b = Pt(xy, i);
                Vector2 d = Pt(xy, i + 1), e = Pt(xy, Mathf.Min(end, i + 2));
                int count = Mathf.Clamp(Mathf.CeilToInt((b - d).magnitude / 6), 3, 12);
                for (int j = 1; j <= count; j++)
                {
                    float t = (float)j / count;
                    Vector2 q = b + .5f * t * (d - a + t * (2*a - 5*b + 4*d - e + t * (3*b - a - 3*d + e)));
                    float fade = Mathf.Min(1, 3 * Mathf.Min(i + t, end + .93f - i - t));
                    Edge(previous, q, w * (.42f + .58f * fade), c);
                    previous = q;
                }
            }
        }

        private void Oval(Color32 c, float x, float y, float rx, float ry)
        {
            int k = canvasMesh.currentVertCount;
            int count = Mathf.Clamp((int)Mathf.Max(rx, ry), 10, 36);
            for (int j = 0; j < count; ++j)
            {
                float t = 2 * Mathf.PI * j / count;
                Vertex(new Vector2(x + Mathf.Cos(t) * rx, y + Mathf.Sin(t) * ry), c);
                if (j >= 2) canvasMesh.AddTriangle(k, k + j - 1, k + j);
            }
        }

        private static float Cross(Vector2 a, Vector2 b, Vector2 p)
            => (b.x-a.x)*(p.y-a.y) - (b.y-a.y)*(p.x-a.x);

        // 耳切法填充有凹口的手、叶片和破帆，防止扇形三角跨过物体的镂空边界。
        private void Fill(Color32 c, params float[] xy)
        {
            int n = xy.Length / 2, k = canvasMesh.currentVertCount;
            float area = 0;
            for (int i = 0; i < n; i++)
            {
                Vector2 a = Pt(xy, i);
                Vertex(a, c);
                area += Cross(Vector2.zero, a, Pt(xy, (i+1)%n));
            }
            for (int i = 0; i < n; i++) order[i] = area > 0 ? i : n - i - 1;
            while (n > 2)
            {
                int clip = -1;
                for (int i = 0; i < n; i++)
                {
                    int u = order[(i+n-1)%n], v = order[i], w = order[(i+1)%n];
                    Vector2 a = Pt(xy,u), b = Pt(xy,v), d = Pt(xy,w);
                    float bend = Cross(a,b,d);
                    if (Mathf.Abs(bend) < .0001f) { clip = i; break; }
                    if (bend < 0) continue;
                    bool free = true;
                    for (int j = 0; j < n; ++j)
                    {
                        int q = order[j];
                        if (q == u || q == v || q == w) continue;
                        var p = Pt(xy,q);
                        if (Cross(a,b,p) < 0 || Cross(b,d,p) < 0 || Cross(d,a,p) < 0) continue;
                        free = false;
                        break;
                    }
                    if (!free) continue;
                    canvasMesh.AddTriangle(k+u,k+v,k+w);
                    clip = i;
                    break;
                }
                if (clip < 0) break;
                for (int j = clip; j < n-1; ++j) order[j] = order[j+1];
                n--;
            }
        }

        private void Cut(Color32 fill, Color32 border, params float[] xy)
        {
            Fill(fill, xy);
            Pen(border, 2.7f, xy);
            Edge(Pt(xy,0),Pt(xy,xy.Length/2-1),2.7f,border);
        }

        private void Bird(float x, float y, float span, Color32 c)
        {
            Arc(c, 2.4f, x-span,y-2,x-span*.39f,y-2,x,y+3,x+span*.4f,y-4,x+span,y-7);
        }

        private void Tide(int y)
        {
            Line(Far,1.6f,65,y,563,y);
            for (int j=0; j<84; ++j)
            {
                float x = 26 + ((j*137+43)%528);
                float v = y + 4 + j*23%(187-y);
                float width = 9 + (j*13)%42;
                Line(j%4==0?Far:Mist, 1.6f, x,v,x+width,v-(j%3)*.42f);
            }
        }

        private void Ground(int y)
        {
            for (int i=0;i<50;i++)
            {
                int x=58+i*137%452, z=y+i*17%22;
                Line(i%4==0?Umber:Sepia,i%3==1?1.2f:1.7f,x,z,x+9+i*13%48,z-1);
            }
            Oval(Sepia,313,y+7,191,9);
        }

        private void Palm(float x, float y, float h, float lean, Color32 c)
        {
            float a=x+lean, b=y-h;
            Arc(c,h*.066f,x,y,x+.28f*lean,y-h*.52f,a,b);
            for (int k=0;k<7;k++)
            {
                float t=(k-3)*.49f;
                var d=new Vector2(Mathf.Sin(t),-.95f*Mathf.Cos(t));
                var n=new Vector2(-d.y,d.x);
                var p=new Vector2(a,b);
                float w=h*(.43f+.046f*(k%3));
                for (int j=0;j<9;j++)
                {
                    float q=(j+1)/9f;
                    Vector2 next=new Vector2(a,b)+w*(q*d+Vector2.up*(q*q*.47f));
                    Edge(p,next,2.1f,c);
                    float size=(.068f+.04f*Mathf.Sin(q*3.14f))*h*(1-q*.57f);
                    Edge(p,p+n*size+d*size*.49f+Vector2.up*size*.4f,2.4f,c);
                    Edge(p,p-n*size+d*size*.45f+Vector2.up*size*.26f,2.4f,c);
                    p=next;
                }
            }
        }


        private void Wave(float x, float y, float s)
        {
            Vector2 P(float u,float v) => new Vector2(x+s*u,y+s*v);
            Fill(Tint,x-88*s,y+6*s,x-43*s,y-5*s,x-11*s,y-24*s,x+23*s,y-29*s,
                 x+39*s,y-16*s,x+22*s,y-17*s,x+38*s,y-4*s,x+63*s,y+4*s);
            for (int j=0;j<5;j++)
            {
                float v=y+j*4*s;
                Arc(j<2?Sea:Far,2.6f, x-91*s,v+4*s, x-52*s,v-3*s, x-18*s,v-21*s, x+4*s,v-29*s, x+21*s,v-27*s);
            }
            Arc(Ink,3.3f,x-45*s,y-7*s,x+1*s,y-29*s,x+24*s,y-29*s,x+39*s,y-15*s,
                x+26*s,y-19*s,x+22*s,y-11*s,x+48*s,y+2*s,x+86*s,y+5*s);
            for (int i=0;i<10;i++)
                Edge(P(-13+5*i,-18+Mathf.Abs(i-4)*2),P(1+5*i,-1+i*.37f),1.22f,Sea);
            for (int i=0;i<8;i++)
                Oval(i%3==1?Gold:Sea,x+(i*17%31+21)*s,y-(18+i*13%19)*s,1.8f*s,1.25f*s);
        }

        private void Squall()
        {
            Tide(116);
            // 斜风和卷浪与桅杆方向相反，主帆露出纸色，艏角的小旗指明来风。
            Fill(Tint,54,43,142,19,211,33,262,24,311,46,253,68,188,59,119,71);
            for(int j=0;j<17;j++)
            {
                int x=93+j*29,y=15+(j*19)%38;
                if(x>232 && x<368) continue;
                Line(Far,1.9f,x,y,x-48,y+49);
                Line(Mist,1.2f,x+6,y+11,x-39,y+58);
            }
            Arc(Sea,2.9f,52,58,88,45,156,47,194,30,199,19,187,20,191,28);
            Arc(Sea,2.1f,85,77,141,71,183,75,243,52,259,54,248,62);
            Arc(Far,1.8f,397,64,457,45,497,48,534,26,547,29,537,38);
            Wave(462,131,.95f);
            Wave(138,146,.85f);
            Pen(Umber,5.5f,324,142,276,22);
            Pen(Ink,1.7f,204,151,275,23,456,117);
            Cut(Gold,Umber,278,32,248,28,220,43,242,38,256,46,283,42);
            Cut(Light,Ink,283,35,343,39,384,54,409,77,421,104,326,126,315,110);
            Fill(Tint,310,48,345,54,377,70,395,90,402,110,326,126);
            Arc(Umber,3.5f,280,34,339,40,386,54,419,84);
            Arc(Sea,2,306,46,334,61,355,91,359,116);
            Arc(Umber,1.7f,352,48,384,70,398,90,401,108);
            for(int i=0;i<13;i++) Line(Sea,1.4f,332+6*i,122-1.37f*i,324+6*i,100-1.17f*i);
            Cut(Pale,Ink,277,50,264,79,222,135,308,121,290,94);
            Arc(Umber,2.6f,278,50,278,83,291,111,306,120);
            for(int i=0;i<10;i++) Line(Umber,1.4f,236+5*i,131-i*.81f,270+i*2,89+i*3);
            Line(Umber,4,205,148,454,115);
            Fill(Ink,185,144,226,146,312,138,410,118,465,102,420,145,350,168,251,178,215,169);
            Pen(Wood,4,195,149,234,151,310,145,416,124,449,113);
            Arc(Light,2.2f,225,160,288,159,364,146,412,132);
            for(int i=0;i<7;i++) Line(Umber,2,215+13*i,144-i,210+13*i,135-i);
            Wave(240,184,.88f);
            Wave(390,177,1.2f);
            Arc(Sea,2.1f,50,178,127,160,178,168,217,160);
            Arc(Sea,1.8f,333,194,388,188,464,186,514,162,574,165);
        }

        private void Fog()
        {
            Tide(128);
            // 雾中只留下航标上沿、隐约山形和一盏远火。
            Oval(Sepia,468,72,36,36);
            Oval(Straw,468,72,17,17);
            Oval(Light,468,72,11,11);
            Fill(Tint,349,125,387,109,411,104,426,97,463,96,507,101,538,116,594,125);
            Pen(Far,2.3f,377,117,416,103,443,93,497,104,539,119);
            Pen(Umber,3.4f,451,109,461,80,475,80,485,111);
            Pen(Umber,1.6f,453,105,478,89,459,87,482,104);
            Line(Umber,4,453,80,482,80);
            Fill(Gold,463,77,459,69,467,61,466,66,473,55,476,71,472,78);
            for(int i=0;i<11;i++)
            {
                float x=345+(71*i)%77, y=92+6*i;
                Line(Light,6,x,y,x+129+(19*i)%57,y-2);
                Line(Far,1.5f,x+24,y+2,x+161,y);
            }
            Bird(395,51,12,Far);
            Bird(420,37,8,Far);
            Arc(Far,2,236,34,309,31,337,37,395,33);
            // 甲板栏索和瞭望员侧影。
            Line(Umber,4.6f,84,179,125,14);
            Line(Umber,2,104,163,157,17);
            for(int i=0;i<8;i++) Line(Far,1.8f,124-i*5,24+i*19,154-7*i,19+i*19);
            Cut(Sea,Ink,136,181,148,138,171,113,198,102,198,79,238,79,231,115,261,125,
                281,166,294,183);
            Fill(Ink,143,175,157,136,203,112,186,156,202,180);
            Cut(Pale,Umber,190,57,205,40,239,45,243,65,253,75,243,78,242,92,232,101,214,96,210,110,190,103);
            Fill(Ink,180,66,189,43,212,34,240,40,250,53,227,54,215,69,211,89,192,99,182,82);
            Cut(Gold,Umber,181,60,209,46,246,43,249,53,220,57,186,71,160,80);
            Fill(Umber,214,78,224,81,236,77,243,85,240,103,222,96);
            Arc(Umber,2.3f,209,71,202,65,198,69,203,79,209,78);
            Pen(Ink,2.3f,218,63,227,60,234,64);
            Oval(Ink,228,66,2.6f,2.3f);
            Pen(Pale,2,231,85,241,87,239,90);
            Cut(Sea,Ink,206,129,256,135,276,113,293,74,310,80,301,144,274,166,228,166);
            Pen(Light,2.2f,216,140,250,147,276,138,287,118);
            Cut(Pale,Umber,292,86,288,70,279,62,286,57,293,59,296,49,307,50,314,63,308,82);
            Cut(Umber,Ink,231,62,354,39,359,60,234,75);
            Cut(Gold,Umber,304,48,349,38,353,59,308,67);
            Pen(Straw,3.1f,240,65,288,56,306,53);
            Line(Ink,6,354,35,359,62);
            Line(Gold,5,277,51,281,71);
            for(int j=0;j<3;j++) Line(Umber,1.7f,294+5*j,64,296+5*j,74);
            Arc(Pale,2.1f,175,113,192,122,216,126,229,120);
            for(int i=0;i<7;i++) Line(Pale,1.5f,192+6*i,132,173+6*i,166);
            Line(Umber,8,74,185,368,159);
            Line(Gold,1.8f,86,180,361,156);
            Arc(Ink,2,92,196,195,183,284,180,373,162);
        }

        private void Leaf(float x,float y,float dx,float dy,float width,Color32 c)
        {
            Vector2 p=new Vector2(x,y), d=new Vector2(dx,dy), n=new Vector2(-dy,dx).normalized*width;
            var a=p+d*.36f+n;
            var b=p+d*.65f-n*.59f;
            var tip=p+d;
            Fill(c,x,y,a.x,a.y,tip.x,tip.y,b.x,b.y);
            Edge(p+d*.07f,tip-d*.15f,1.3f,Light);
        }

        private void Fire()
        {
            Ground(167);
            Fill(Tint,62,134,112,94,175,114,238,87,303,116,362,91,430,109,477,89,558,136);
            Pen(Far,2,51,137,110,96,173,118,229,93,257,99);
            Line(Far,2,63,138,562,138);
            Palm(143,145,86,-25,Far);
            Palm(179,144,58,7,Far);
            for(int s=-1;s<=1;s+=2)
            for(int j=0;j<8;j++)
            {
                float x=313+s*(124+j*13);
                Leaf(x,166-j%3*5,s*(j%2==0?27:-19),-21-j*5,5+j*.56f,j%2==0?Sea:Far);
            }
            for(int i=0;i<9;i++)
            {
                float x=218+i*23, h=164-9*Mathf.Sin(i*.41f);
                Oval(Umber,x,h,21,11); Oval(Pale,x,h-2,18,8);
            }
            // 内外两层火舌向灌木方向倾斜，火花疏密沿阵风变化。
            Cut(Straw,Umber,252,145,237,126,233,96,253,108,254,77,274,94,285,66,283,47,
                303,61,313,18,332,46,330,78,354,62,351,96,377,84,369,117,391,101,382,133,358,154,298,164);
            Fill(Gold,248,132,245,116,277,135,268,103,291,112,305,79,320,49,319,102,
                337,91,332,121,362,108,356,135,379,118,362,154,287,162);
            Fill(Light,275,149,294,130,293,109,308,128,319,92,334,129,352,114,349,143,326,157);
            Arc(Umber,2.3f,280,118,274,98,282,82,282,67);
            Arc(Umber,1.9f,323,85,343,50,342,34,358,17);
            Arc(Gold,2.2f,354,72,382,42,419,38,452,21);
            Arc(Sepia,3,370,89,409,59,451,49,489,28);
            for(int i=0;i<21;i++)
            {
                float x=344+i*8, y=29+((i*41)%49);
                Fill(i%4==0?Umber:Gold,x,y,x+9,y-7,x+4,y+3,x-1,y+5);
            }
            Cut(Umber,Ink,230,143,239,130,386,159,379,176);
            Line(Wood,3,241,135,365,161);
            Cut(Wood,Ink,232,169,358,132,376,143,244,186);
            for(int i=0;i<6;i++) Line(Umber,1.6f,245+i*7,169+i,342+4*i,141+i);
            Oval(Umber,240,177,11,10); Oval(Straw,240,177,7,7); Oval(Umber,240,177,3,4);
            for(int i=0;i<7;i++)
            {
                float x=185+i*43, y=174+11*Mathf.Sin(i*.56f);
                Cut(i%3==1?Sea:Pale,Ink,x-16,y+5,x-11,y-8,x+6,y-11,x+17,y-2,x+13,y+7);
                for(int j=0;j<3;j++) Line(Far,1.4f,x+8+j*3,y-5,x+3+j*3,y+4);
            }
        }


        private void Rations()
        {
            Ground(168);
            // 共用一只浅碗，两手从画面的对角伸向裂开的最后一块面包。
            for(int i=0;i<6;i++)
            {
                float x=88+i*64;
                Line(Mist,1.7f,x,177,x+43,121);
            }
            Pen(Far,2,55,130,151,128,219,128);
            Oval(Umber,319,151,111,31); Oval(Pale,319,148,106,28);
            Oval(Umber,319,146,91,21); Oval(Light,319,145,88,18);
            for(int j=0;j<6;j++)
            {
                float x=252+j*22,y=145+(j*7)%13;
                Fill(Gold,x,y,x+7,y-5,x+11,y+2,x+3,y+4);
            }
            // 左侧翻起的麻布袖口与手背骨节。
            Cut(Tint,Sea,31,97,108,94,150,83,177,136,88,152,46,146);
            for(int j=0;j<12;j++)
                Line(Far,1.5f,57+j*7,105-j*.75f,45+j*8,143-j*.5f);
            Cut(Pale,Ink,119,86,151,73,178,140,144,154);
            Pen(Umber,2,135,87,151,115,158,144);
            Oval(Umber,151,132,5,5); Oval(Straw,151,132,2,2);
            Cut(Light,Umber,156,86,181,76,204,58,250,52,282,63,286,74,264,79,240,76,
                272,88,275,103,258,105,258,117,240,122,219,120,199,129,174,135);
            Pen(Umber,2,210,80,244,78,260,82);
            Arc(Umber,1.8f,211,91,240,91,258,103);
            Pen(Umber,1.8f,209,105,236,104,254,115);
            for(int i=0;i<6;i++) Line(Sepia,1.8f,177+i*4,120,189+i*5,99);
            // 右侧指尖扣住饼沿，动作与另一侧交错。
            Cut(Sea,Ink,583,32,516,42,473,49,445,54,461,109,551,85,598,74);
            for(int j=0;j<11;j++) Line(Tint,2,493+8*j,54-j,483+8*j,94-2*j);
            Cut(Pale,Ink,446,44,474,44,488,107,456,118);
            Line(Umber,2.3f,456,47,472,108);
            Oval(Umber,467,94,5,5); Oval(Straw,467,94,2,2);
            Cut(Pale,Umber,447,52,422,55,390,45,364,49,341,65,337,77,362,75,350,90,
                342,101,351,109,365,103,370,115,383,114,398,105,413,111,435,101,456,103);
            Pen(Umber,2.1f,402,80,381,89,365,103);
            Arc(Umber,2,411,92,394,99,382,112);
            for(int j=0;j<6;j++) Line(Umber,1.45f,418+5*j,62,406+7*j,77);
            Cut(Straw,Umber,232,98,245,81,268,72,311,69,304,86,315,100,302,114,310,131,
                266,130,245,121,234,113);
            Cut(Wood,Umber,319,68,355,67,377,76,388,90,384,111,365,123,319,130,311,114,325,99,313,86);
            Arc(Light,4,242,98,264,83,295,80);
            for(int j=0;j<4;j++)
            {
                float x=255+13*j;
                Arc(Umber,2.5f,x,82-j*2,x+8,94-j*2,x+5,106-j);
            }
            for(int j=0;j<7;j++) Line(Umber,1.6f,329+j*6,121-j,340+j*6,105-j);
            Cut(Light,Umber,184,85,215,70,248,79,272,91,273,102,258,106,234,99,215,104);
            Arc(Umber,1.5f,241,92,251,90,260,95,261,102);
            Cut(Pale,Umber,410,64,391,56,369,62,345,83,346,93,355,95,375,83,399,82);
            Pen(Umber,1.6f,351,84,360,82,365,88);
            Pen(Umber,1.7f,200,79,209,70,229,66);
            Pen(Umber,1.6f,386,60,399,56,413,60);
            for(int j=0;j<3;j++) Line(Umber,1.9f,553+j*9,45-j*2,551+j*10,77-j*3);
            for(int j=0;j<6;j++) Line(Pale,1.7f,491+j*6,73-j,486+j*6,93-j*2);
            for(int i=-1;i<=1;i++)
            {
                Line(Gold,3.1f,310+i*11,55,309+i*23,28-4*(1-Mathf.Abs(i)));
                Line(Umber,2.2f,314+i*9,55,312+i*15,40);
            }
        }

        private void Sailor(float x, float y, float s, Color32 garment, bool scarf)
        {
            // 面朝中心，头巾与束发让两人的侧面剪影彼此不同。
            float X(float dx) => x+s*dx;
            Cut(Pale,Umber,X(-24),y+18,X(-13),y+8,X(25),y+6,X(29),y+23,X(39),y+34,X(29),y+37,
                X(28),y+44,X(33),y+48,X(28),y+53,X(23),y+61,X(12),y+63,X(9),y+78,X(-27),y+70);
            Fill(Ink,X(-28),y+52,X(-40),y+30,X(-35),y+5,X(-19),y-4,X(1),y-7,X(25),y,
                X(29),y+11,X(11),y+14,X(1),y+28,X(-13),y+32,X(-6),y+57);
            if (scarf)
            {
                Cut(Gold,Umber,X(-39),y+12,X(-15),y+6,X(29),y+11,X(31),y+18,X(-36),y+21);
                Fill(Umber,X(-35),y+18,X(-63),y+23,X(-51),y+28,X(-71),y+38,X(-46),y+33);
            }
            else
            {
                Oval(Ink,X(-43),y+26,13,12);
                Line(Gold,4.1f,X(-34),y+17,X(-38),y+34);
            }
            Fill(Umber,X(3),y+33,X(9),y+48,X(21),y+48,X(29),y+55,X(23),y+65,X(8),y+69,X(-6),y+52);
            Pen(Ink,2.3f,X(9),y+20,X(24),y+25,X(16),y+28);
            Oval(Ink,X(22),y+27,2.8f,2.6f);
            Line(Umber,2.5f,X(16),y+41,X(29),y+43);
            Arc(Wood,2.4f,X(-8),y+32,X(-15),y+29,X(-14),y+39,X(-8),y+42);
            Cut(garment,Ink,X(-106),y+135,X(-95),y+100,X(-72),y+78,X(-38),y+62,X(-4),y+71,
                X(18),y+78,X(37),y+104,X(42),y+137);
            Pen(Light,3,X(-35),y+66,X(-18),y+84,X(7),y+87,X(28),y+111);
            Pen(Umber,2,X(-72),y+81,X(-54),y+102,X(-52),y+129);
            for(int i=0;i<9;i++)
                Line(Pale,1.5f,X(-83+8*i),y+119-i*2,X(-76+8*i),y+132-i%3*3);
        }

        private void Discontent()
        {
            Tide(136);
            // 起伏的索梯围出甲板空间，前景两人对峙，中景有人探身旁听。
            for(int side=-1;side<=1;side+=2)
            {
                Line(Far,2.6f,316+side*104,18,316+side*236,174);
                Line(Far,3.2f,316+side*163,12,316+side*268,174);
                for(int j=0;j<11;j++)
                    Line(Mist,1.8f,316+side*(112+j*11),30+j*13,316+side*(176+j*8),30+j*13);
            }
            Bird(115,64,15,Far);
            Bird(539,48,14,Far);
            Oval(Far,154,97,25,28);
            Fill(Far,83,169,108,134,135,118,163,117,196,133,207,169);
            Pen(Ink,2,133,91,150,87,175,90);
            Line(Umber,3,284,23,339,23);
            Line(Umber,4,312,17,312,180);
            Line(Far,2,322,13,322,165);
            Sailor(220,39,1,Sea,true);
            Sailor(421,32,-1,Ink,false);
            Cut(Light,Umber,236,151,266,124,290,112,309,102,342,103,352,107,349,113,
                319,114,332,123,328,132,319,136,310,145,292,146,275,165);
            Pen(Umber,1.8f,302,118,320,122,326,131);
            Pen(Umber,1.8f,294,127,308,127,317,137);
            Cut(Sea,Ink,181,159,217,141,257,132,279,159,242,180,169,177);
            Pen(Pale,3,251,136,269,161);
            Arc(Ink,2.7f,67,180,216,184,401,179,571,181);
            for(int j=0;j<3;j++) Line(Gold,2.9f,275,71+j*9,295,64+j*14);
        }

        private void Mug(float x,float y,float s)
        {
            Arc(Umber,14,x+37*s,y-72*s,x+70*s,y-72*s,x+69*s,y-42*s,x+44*s,y-26*s);
            Arc(Straw,3.2f,x+40*s,y-75*s,x+68*s,y-75*s,x+67*s,y-43*s,x+44*s,y-29*s);
            Cut(Wood,Ink,x-34*s,y-96*s,x+36*s,y-96*s,x+44*s,y-5*s,x+28*s,y+2*s,x-32*s,y+1*s,x-41*s,y-5*s);
            for(int i=0;i<8;i++) Line(Umber,2,x+(-29+i*9)*s,y-93*s,x+(-35+i*10)*s,y-5*s);
            for(int k=0;k<2;k++)
            {
                float z=y-(k==0?75:16)*s;
                Arc(Ink,8,x-37*s,z,x,z+6*s,x+40*s,z);
                Arc(Pale,1.7f,x-37*s,z-2,x,z+3*s,x+40*s,z-2);
            }
            Oval(Umber,x,y-95*s,37*s,9*s); Oval(Pale,x,y-95*s,32*s,6*s);
            for(int i=0;i<7;i++) Oval(Light,x+(i-3)*9*s,y-(96+i%3*3)*s,8*s,7*s);
        }

        private void Tavern()
        {
            Ground(168);
            // 窗外月夜、系泊船与悬灯，桌上木杯倒下，酒沫朝另一只杯子飞溅。
            for(int j=0;j<14;j++) Line(Mist,1.4f,73+32*j,35,58+32*j,117);
            Pen(Umber,3.5f,94,127,94,24,253,24,253,122);
            Line(Far,4,170,24,170,112);
            Line(Far,2,95,80,252,80);
            Oval(Straw,132,54,15,15); Oval(new Color32(241,231,201,255),139,50,14,13);
            Fill(Far,107,110,136,105,162,108,150,116,118,117);
            Pen(Far,2,119,101,141,64,155,100,139,99,141,62,141,112);
            Line(Umber,3,86,121,520,121);
            Line(Umber,3,452,10,452,32);
            Oval(Sepia,452,70,57,56);
            Cut(Umber,Ink,413,46,440,31,440,24,463,24,465,31,492,46);
            Cut(Straw,Ink,423,48,482,48,473,102,431,102);
            Fill(Light,441,95,449,69,454,82,460,61,465,95);
            Pen(Umber,2.8f,423,48,472,101,482,48,431,102);
            Line(Umber,8,425,105,480,105);
            Mug(219,166,1.1f);
            Oval(Gold,360,168,102,11); Oval(Straw,338,164,67,7);
            Cut(Wood,Ink,314,122,394,94,420,141,337,166);
            for(int j=0;j<6;j++) Line(Umber,1.8f,322+j*3,124+j*7,392+4*j,102+j*6);
            Oval(Umber,327,143,16,24); Oval(Straw,328,142,12,21); Oval(Umber,326,141,9,17);
            Line(Ink,6,381,101,401,148);
            Arc(Umber,7,356,111,348,81,374,73,390,98);
            Arc(Gold,5.5f,331,160,320,131,294,114,288,90,310,83);
            Arc(Gold,3,341,166,321,120,315,102,324,87,354,68);
            for(int i=0;i<11;i++) Oval(i%3==0?Umber:Gold,273+i*9,53+i*13%39,2.5f,4);
            for(int j=0;j<7;j++) Line(Umber,1.6f,489+j*7,120,500+j*7,73+j*6);
            for(int i=0;i<2;i++)
            {
                float x=473+i*36,y=143+i*12;
                Cut(Pale,Umber,x-15,y,x+6,y-8,x+17,y+3,x+13,y+22,x-7,y+22);
                Pen(Umber,2,x-15,y,x+5,y+6,x+17,y+3,x+5,y+6,x+2,y+22);
                Oval(Ink,x-6,y+6,2,2); Oval(Ink,x-2,y+16,2,2); Oval(Ink,x+9,y+12,2,2);
            }
        }


        private void Driftwood()
        {
            Tide(112);
            Oval(Sepia,190,79,45,45);
            Oval(Straw,190,79,38,38);
            for(int j=0;j<6;j++)
                Line(Light,2.3f,136,86+j*6,230+j*3,86+j*6);
            Fill(Far,61,111,109,92,133,101,151,96,207,113);
            Palm(114,104,40,-16,Far);
            Bird(257,54,14,Sea);
            Bird(296,33,11,Ink);
            Bird(492,72,17,Far);
            // 折断的撑杆和撕裂的帆角仅是搜寻线索，远处不画已找到的沉船。
            Cut(Wood,Umber,249,147,390,33,394,43,411,34,400,52,416,49,266,166);
            Line(Pale,2.6f,260,147,385,48);
            for(int i=0;i<8;i++)
                Line(Umber,1.5f,268+14*i,153-11*i,284+14*i,136-11*i);
            Cut(Light,Ink,376,69,419,65,461,79,488,66,466,82,477,91,444,90,454,104,
                422,98,432,109,405,111,421,129,383,118,391,132,370,127,352,149,297,128);
            Fill(Tint,313,124,373,79,410,77,388,96,412,96,373,111,378,122,349,119,347,135);
            Arc(Umber,2.1f,376,69,421,75,445,84,476,77);
            Arc(Sea,2.4f,352,91,377,97,400,93,421,103);
            for(int j=0;j<7;j++) Line(Far,1.8f,330+6*j,114-4*j,351+8*j,125-2*j);
            for(int j=0;j<4;j++) Line(Ink,3.6f,357+j*4,57-j*3,376+j*4,78-j*3);
            Arc(Umber,3.4f,376,68,340,80,337,108,312,122,265,105,247,116,246,139);
            Arc(Umber,2,374,71,336,84,335,111,317,125,270,110,249,117);
            // 漂木散在不同波峰。
            Cut(Wood,Umber,171,129,193,120,204,123,189,116,288,147,255,163);
            Pen(Umber,2,191,130,222,134,269,151);
            Wave(172,169,.86f);
            Wave(364,174,1.13f);
            Wave(495,153,.69f);
            Arc(Ink,2.5f,236,182,279,177,309,183,370,189,421,184);
            for(int j=0;j<9;j++) Oval(Sea,212+j*13,152+(j*11)%16,2.3f,1.7f);
        }

        private void Macaw()
        {
            // 远处林冠和鸟影，近处留出鹦鹉钩喙、长尾与果簇的负形。
            Oval(Sepia,295,92,71,71);
            Palm(125,144,81,-27,Mist);
            Palm(525,147,89,13,Mist);
            Line(Far,1.4f,36,146,588,146);
            Bird(164,45,10,Far); Bird(199,31,14,Sea); Bird(427,36,13,Far);
            Arc(Umber,13,78,189,158,168,228,158,324,145,409,131,481,98,558,87);
            Arc(Wood,4.2f,89,184,166,161,231,154,323,141,407,126,489,94);
            Arc(Umber,5.6f,409,132,431,113,446,88,483,66);
            for(int j=0;j<6;j++)
            {
                float x=110+j*15,y=178-j*4;
                Leaf(x,y,-43+8*j,-29-j*3,10, j%2==0?Sea:Ink);
            }
            for(int j=0;j<8;j++)
            {
                float x=441+j*13, y=115-4*j;
                Leaf(x,y,31+7*(j%4),(j%2==0?1:-1)*(31+j*3),11+(j%4),j%2==0?Ink:Sea);
            }
            for(int i=0;i<3;i++)
            {
                float x=417+i*37, y=144+i%2*18;
                Line(Umber,3,x-2,y-17,x+3,y-45);
                Oval(Umber,x,y,22,22); Oval(Straw,x,y-1,19,19);
                for(int j=0;j<5;j++) Line(Gold,1.8f,x-3+j*4,y+15-j,x+8+j*2,y+10-j*4);
                Oval(Light,x-8,y-7,3.8f,4);
                Leaf(x,y-19,-24,-14,7,Sea);
            }
            // 尾羽、足趾、胸和覆羽由远到近叠印。
            Cut(Sea,Ink,284,93,248,143,168,193,221,182,262,166,296,128);
            Pen(Light,2.2f,195,184,236,167,276,123);
            Cut(Ink,Sea,265,123,209,192,258,174,299,128);
            Line(Pale,1.8f,230,182,266,150);
            for(int i=0;i<2;i++)
            {
                float x=289+i*34;
                Pen(Umber,5,x,127,x-2,140,x+6,145);
                for(int j=0;j<3;j++) Arc(Umber,3.1f,x-8+j*6,145-i*4,x-4+j*6,141-i*4,x+j*6,144-i*4,x+j*6,152-i*4);
            }
            Cut(Straw,Ink,250,116,261,76,292,53,297,33,309,20,331,15,351,21,365,39,357,58,
                350,62,353,88,346,112,328,133,312,140,282,135);
            Fill(Sea,253,115,261,75,293,51,297,32,310,20,332,15,347,21,358,31,331,33,
                319,46,324,69,304,72,282,97,282,124);
            Cut(Light,Ink,318,40,328,31,345,29,357,37,355,54,342,67,328,65,318,56);
            Oval(Ink,339,43,6.8f,7); Oval(Straw,339,43,5,5); Oval(Ink,340,43,3.3f,3.3f);
            Oval(Light,341,42,1.4f,1.4f);
            for(int i=0;i<3;i++) Line(Umber,1.4f,324+i*4,49+i*4,337+i*4,52+i*4);
            Cut(Ink,Umber,354,35,373,39,386,54,385,67,379,76,375,61,364,57,353,59);
            Arc(Wood,2.6f,358,39,371,42,379,51,382,59);
            Fill(Umber,354,60,371,60,364,70,347,69);
            Cut(Sea,Ink,224,151,244,126,250,100,263,80,288,68,307,76,315,91,306,111,277,132);
            for(int i=0;i<5;i++)
                Arc(Pale,2.1f,274+7*i,82+3*i,266+8*i,101+3*i,252+8*i,122+2*i,235+10*i,143);
            Arc(Ink,3,253,101,269,106,287,105,309,91);
            Arc(Pale,2.1f,275,67,286,60,295,47,303,33);
            for(int j=0;j<5;j++) Line(Gold,1.7f,324+j*4,117-j*4,337+j*3,103-j*4);
        }
    }
}
