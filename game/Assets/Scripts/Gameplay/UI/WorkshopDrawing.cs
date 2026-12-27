using UnityEngine;
using UnityEngine.UI;
using Whalebone.Systems.Navigation;

namespace Whalebone.Gameplay.UI
{
    /// <summary>船匠的三种构造图，复用海图的矢量画笔。图纸只作说明，不裁决实船效果。</summary>
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class WorkshopDrawing : MaskableGraphic
    {
        private static readonly Color32 Line=new Color32(44,63,58,255);
        private static readonly Color32 Brown=new Color32(100,62,32,255);
        private static readonly Color32 Rust=new Color32(158,65,37,255);
        private static readonly Color32 Beam=new Color32(188,119,57,255);
        private static readonly Color32 Pine=new Color32(223,174,100,255);
        private static readonly Color32 Brass=new Color32(229,170,64,255);
        private static readonly Color32 Pale=new Color32(255,239,186,255);
        private static readonly Color32 Water=new Color32(30,119,119,255);
        private static readonly Color32 Rule=new Color32(106,91,48,55);
        private static readonly Color32 Shade=new Color32(84,64,35,40);
        private TrialRefit part;

        protected override void Awake()
        {
            base.Awake();
            raycastTarget=false;
            useLegacyMeshGeneration=false;
        }

        internal void Draw(TrialRefit value)
        {
            if (part==value) return;
            part=value;
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            var p=new ChartPen(mesh);
            var cream=new Color32(248,235,199,255);
            var flax=new Color32(228,204,156,255);
            p.Wash(-246,-210,246,210,flax,cream,cream,flax);
            p.Frame(236,200,1.5f,Rule);
            for(int i=-5;i<=5;i++) p.Box(i*40,-187,.9f,374,Rule);
            for(int i=-4;i<=4;i++) p.Box(-222,i*40,444,.9f,Rule);
            for(int i=-20;i<=20;i++)
            {
                int mark=i%5==0 ? 13 : 6;
                p.Box(10*i,-187,1.6f,mark,Brown);
            }
            switch(part)
            {
                case TrialRefit.BilgePump: Pump(p); break;
                case TrialRefit.Sailcloth: CanvasSheet(p); break;
                case TrialRefit.CargoRacks: Racks(p); break;
            }
        }

        private static Vector2 V(float x,float y) => new Vector2(x,y);
        private static void Bar(ChartPen p,Vector2 a,Vector2 b,float w,Color32 color)
        {
            p.Line(a,b,w+4,Line);
            p.Line(a,b,w,color);
        }

        private static void Pin(ChartPen p,float x,float y,float radius=7)
        {
            p.Oval(V(x,y),radius+2,radius+2,Line);
            p.Oval(V(x,y),radius,radius,Brass);
            p.Oval(V(x-1,y+1),radius*.42f,radius*.42f,Brown);
        }

        private static void Pump(ChartPen p)
        {
            p.Oval(V(20,-136),150,15,Shade);
            Bar(p,V(-120,-128),V(129,-128),19,Beam);
            Bar(p,V(-96,-115),V(74,40),12,Pine);
            Bar(p,V(67,-112),V(67,115),22,Beam);
            Bar(p,V(-52,20),V(-52,94),11,Brass);
            Bar(p,V(-162,44),V(124,143),16,Pine);
            Bar(p,V(-165,43),V(-105,64),22,Brown);
            p.Box(-86,-119,68,172,Line);
            for (int i=0;i<5;i++)
            {
                float x=-83+i*12.6f;
                p.Box(x,-118,11.7f,168,i<2 ? Beam : Pine);
                p.Line(V(x+5,-96),V(x+8,36),1.5f,Shade);
            }
            p.Oval(V(-52,49),34,8,Line);
            p.Oval(V(-52,49),28,5,Brass);
            p.Oval(V(-52,49),19,3,Brown);
            foreach(var y in new[]{-95,-21,25})
            {
                p.Box(-89,y,74,13,Line);
                p.Box(-87,y+4,70,6,Water);
                Pin(p,-58,y+6,3.3f);
            }
            Bar(p,V(-18,11),V(139,-16),18,Beam);
            Bar(p,V(139,-8),V(139,-39),15,Brass);
            Pin(p,67,123,11);
            Pin(p,-52,82);
            Pin(p,66,-116);
            Pin(p,68,-5);
            for(int i=0;i<3;i++)
            {
                p.Line(V(134+i*5,-40),V(138+i*6,-74-i*5),2.4f,Water);
                p.Oval(V(138+i*6,-84-i*5),2,4,Water);
                p.Ring(V(143,-104),15+i*12,3+i*3,1.7f,Water);
            }
        }

        private static void CanvasSheet(ChartPen p)
        {
            var foot=V(-120,-114);var peak=V(-100,148);
            var tip=V(137,79);var end=V(169,-69);
            p.Oval(V(0,-139),173,9,Shade);
            Bar(p,V(-134,-145),V(-110,165),10,Brown);
            Bar(p,V(-105,155),V(152,82),9,Beam);
            Bar(p,V(-123,-121),V(182,-73),9,Beam);
            p.Line(V(-110,159),V(-184,-144),2,Line);
            p.Line(V(-109,159),V(181,-129),2,Line);
            for (int i=0;i<10;i++)
            {
                float n=i/10f,m=n+.1f;
                var a=Vector2.Lerp(foot,end,n);
                var b=Vector2.Lerp(peak,tip,n);
                var c=Vector2.Lerp(foot,end,m);
                var d=Vector2.Lerp(peak,tip,m);
                Color32 cloth=i%2==0 ? new Color32(255,248,218,255) : new Color32(239,223,177,255);
                p.Tri(a,c,b,cloth);
                p.Tri(b,c,d,cloth);
                p.Line(a,b,1.25f,Brown);
                for(int j=1;j<12;j++)
                    p.Line(Vector2.Lerp(a,b,j/12f)+V(3,0),Vector2.Lerp(a,b,(j+.4f)/12)+V(3,0),1.35f,Rust);
            }
            p.Tri(peak,V(-94,77),V(-36,129),Rust);
            p.Tri(end,V(110,-78),V(156,-12),Rust);
            p.Tri(foot,V(-115,-60),V(-63,-105),Rust);
            p.Line(foot,end,6,Water);p.Line(end,tip,6,Water);
            p.Line(tip,peak,6,Water);p.Line(peak,foot,6,Water);
            Pin(p,-98,142);Pin(p,-115,-107);Pin(p,164,-64);Pin(p,134,75);
        }

        private static void Racks(ChartPen p)
        {
            p.Oval(V(0,-135),196,13,Shade);
            for(int i=0;i<4;i++)
            {
                float x=-112+98*i;
                Bar(p,V(x,-80),V(x,140),12,Brown);
                Bar(p,V(x-55,96),V(x,140),11,Pine);
            }
            for(int level=0;level<3;level++)
            {
                float y=-119+103*level;
                for(int i=0;i<7;i++)
                {
                    var start=V(-181+i*46,y);
                    p.Tri(start,start+V(46,0),start+V(55,44),Pine);
                    p.Tri(start+V(46,0),start+V(101,44),start+V(55,44),Beam);
                    p.Line(start,start+V(55,44),1.5f,Brown);
                }
                Bar(p,V(-178,y),V(142,y),12,Beam);
                if(level>=2) continue;
                int count=level==0?3:2;
                for(int i=0;i<count;i++)
                {
                    float x=-144+i*100;
                    p.Box(x,y+7,67,58,Brown);
                    for(int j=0;j<4;j++) p.Box(x+3,y+10+13*j,61,11,j%2==0?Pine:Beam);
                    p.Tri(V(x,y+65),V(x+24,y+82),V(x+67,y+65),Pale);
                    p.Tri(V(x+67,y+65),V(x+24,y+82),V(x+91,y+82),Pale);
                    p.Tri(V(x+67,y+7),V(x+91,y+23),V(x+67,y+65),Beam);
                    p.Tri(V(x+67,y+65),V(x+91,y+23),V(x+91,y+82),Beam);
                    p.Box(x+12,y+7,6,58,Water);
                    p.Box(x+49,y+7,6,58,Water);
                    p.Line(V(x+15,y+65),V(x+39,y+82),6,Water);
                    p.Line(V(x+52,y+65),V(x+76,y+82),6,Water);
                }
            }
            for(int i=0;i<4;i++)
            {
                float x=-167+98*i;
                Bar(p,V(x,-139),V(x,100),14,Pine);
                for (int j=0;j<3;j++) Pin(p,x,-119+103*j,4.5f);
            }
        }
    }
}
