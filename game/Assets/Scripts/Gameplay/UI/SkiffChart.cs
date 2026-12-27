using UnityEngine;
using UnityEngine.UI;
using Whalebone.Systems.Navigation;
using static Whalebone.Gameplay.UI.BookStyle;
using static Whalebone.Gameplay.UI.MarketText;

namespace Whalebone.Gameplay.UI
{
    /// <summary>北向局部海图，绘制同一套真实舷侧、岸点、主船与划艇位置。图中虚线不发送操纵指令。</summary>
    internal sealed class SkiffChart
    {
        private readonly RectTransform root;
        private readonly SkiffPlot plot;
        private readonly Text title,mode;
        private readonly GameObject note;
        private bool? zoom;

        internal SkiffChart(Transform parent)
        {
            root=Paper(parent,"SkiffChart",0,0,320,362,new Color32(11,36,43,240));
            var rect=Element(root,"SkiffPlot",0,0,296,253);
            plot=rect.gameObject.AddComponent<SkiffPlot>();
            plot.raycastTarget=false;
            title=Print(root,"SkiffLabel","",0,149,294,48,24,MenuTheme.Brass,TextAnchor.MiddleCenter);
            mode=Print(root,"SkiffMode","",0,-151,304,48,22,MenuTheme.Ivory,TextAnchor.MiddleCenter);
            note=Print(root,"SkiffAdvice",T("船艏对齐舷侧或栈桥，艇速降至 0.4 米/秒后按 K。虚线表示建议水路。",
                "Align alongside. Slow to 0.4 m/s and press K. Dots mark the suggested route."),
                0,-292,714,83,24,MenuTheme.Ivory,TextAnchor.MiddleCenter).gameObject;
        }

        internal void Hide()
        {
            if (root.gameObject.activeSelf) root.gameObject.SetActive(false);
        }

        internal void Show(HarborSkiff tender,FishingBoat mother,HarborWalker captain)
        {
            if (!root.gameObject.activeSelf) root.gameObject.SetActive(true);
            bool expanded=tender.Expanded;
            if (zoom!=expanded)
            {
                zoom=expanded;
                root.anchorMin=root.anchorMax=expanded ? new Vector2(.5f,.5f) : new Vector2(1,1);
                root.pivot=expanded ? new Vector2(.5f,.5f) : new Vector2(1,1);
                root.anchoredPosition=expanded ? Vector2.zero : new Vector2(-29,-153);
                root.sizeDelta=expanded ? new Vector2(784,692) : new Vector2(320,362);
                plot.rectTransform.sizeDelta=expanded ? new Vector2(741,473) : new Vector2(296,253);
                plot.rectTransform.anchoredPosition=new Vector2(0,expanded?22:0);
                title.rectTransform.anchoredPosition=new Vector2(0,expanded?303:149);
                title.fontSize=expanded?32:24;
                mode.rectTransform.anchoredPosition=new Vector2(0,expanded?-246:-151);
                note.SetActive(expanded);
            }
            title.text=tender.Rowing ? (tender.ToPier ? T("前往栈桥","To pier") : T("返回母船","To ship")) :
                T("小艇系泊点","Tender berth");
            mode.text=tender.Rowing ? (tender.Assisted ? T("辅助划行  ·  C 接管","Assisted   ·   C Manual") :
                T("手动划行  ·  C 辅助","Manual   ·   C Assist")) : T("回到圆圈处按 K","K at the ring");
            plot.Show(tender,mother,captain.transform.position);
        }
    }

    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class SkiffPlot : MaskableGraphic
    {
        private HarborSkiff control;
        private Vector2 ship,walker;
        private Vector2 center;
        private float heading, scale;
        private static readonly Color32 Gold=new Color32(245,190,99,255);
        private static readonly Color32 Foam=new Color32(247,239,211,255);
        private static readonly Color32 Green=new Color32(116,234,197,255);
        private static readonly Color32 Shallow=new Color32(34,83,88,255);
        private static readonly Color32 Jetty=new Color32(171,129,84,255);
        private static readonly Color32 Edge=new Color32(89,140,138,175);

        internal void Show(HarborSkiff skiff,FishingBoat mother,Vector3 player)
        {
            control=skiff;
            ship=new Vector2((float)mother.X,(float)mother.Z);
            heading=(float)mother.Heading;
            walker=new Vector2(player.x,player.z);
            SetVerticesDirty();
        }

        private static Vector2 Pos(SkiffPoint p) => new Vector2((float)p.X,(float)p.Z);
        private Vector2 Map(Vector2 p) => (p-center)*scale;
        private static void Triangle(VertexHelper m, Vector2 a,Vector2 b,Vector2 c,Color32 ink)
        {
            int i=m.currentVertCount;
            m.AddVert(a,ink,Vector2.zero);
            m.AddVert(b,ink,Vector2.zero);
            m.AddVert(c,ink,Vector2.zero);
            m.AddTriangle(i,i+1,i+2);
        }
        private static void Bar(VertexHelper m,Vector2 a,Vector2 b,float weight,Color32 ink)
        {
            var t=(b-a).normalized;
            var v=new Vector2(-t.y,t.x)*(.5f*weight);
            Triangle(m,a-v,a+v,b+v,ink);
            Triangle(m,a-v,b+v,b-v,ink);
        }
        private static void Ring(VertexHelper m,Vector2 p,float r,Color32 ink)
        {
            Vector2 prev=Vector2.right;
            for (int k=1;k<=24;++k)
            {
                float a=k*(Mathf.PI/12);
                Vector2 next=new Vector2(Mathf.Cos(a),Mathf.Sin(a));
                Bar(m,p+prev*r,p+next*r,2.8f,ink);
                prev=next;
            }
        }
        private static void Track(VertexHelper m,Vector2 a,Vector2 b)
        {
            int count=Mathf.Max(1,Mathf.CeilToInt((b-a).magnitude/10));
            for (int i=0;i<count;++i)
                Bar(m,Vector2.Lerp(a,b,i/(float)count),Vector2.Lerp(a,b,(i+.52f)/count),2.6f,Green);
        }
        private static void Hull(VertexHelper m,Vector2 p,float h,float size,Color32 ink)
        {
            float a=h*Mathf.Deg2Rad;
            var f=new Vector2(Mathf.Sin(a),Mathf.Cos(a))*size;
            var v=new Vector2(f.y,-f.x)*.42f;
            Bar(m,p-f*.84f,p+f*.31f,v.magnitude*2,ink);
            Triangle(m,p+f,p+f*.31f+v,p+f*.31f-v,ink);
        }

        protected override void OnPopulateMesh(VertexHelper m)
        {
            m.Clear();
            if (control==null || !control.Away) return;
            var craft=control.Session;
            var route=craft.Route;
            var site=route.Site;
            Rect r=rectTransform.rect;
            var pier=new Vector2((float)site.BerthX,(float)((site.PierNorth+site.PierSouth)/2));
            var half=Vector2.right*(float)site.PierHalfWidth;
            var p=new Vector2((float)craft.X,(float)craft.Z);
            var lo=Vector2.Min(Vector2.Min(pier-half,ship),p);
            var hi=Vector2.Max(Vector2.Max(pier+half,ship),p);
            lo=Vector2.Min(lo,Vector2.Min(Pos(route.Outer),Pos(route.Approach)));
            hi=Vector2.Max(hi,Vector2.Max(Pos(route.Outer),Pos(route.Approach)));
            if (!control.Rowing) { lo=Vector2.Min(lo,walker); hi=Vector2.Max(hi,walker); }
            center=(lo+hi)*.5f;
            scale=Mathf.Min((r.width-28)/(hi.x-lo.x+4.5f),(r.height-30)/(hi.y-lo.y+6.8f));
            Bar(m,new Vector2(r.xMin,0),new Vector2(r.xMax,0),r.height,Shallow);
            for (int n=1;n<6;n++)
            {
                float x=r.xMin+r.width*n/6, y=r.yMin+r.height*n/6;
                Bar(m,new Vector2(x,r.yMin),new Vector2(x,r.yMax),.8f,Edge);
                Bar(m,new Vector2(r.xMin,y),new Vector2(r.xMax,y),.8f,Edge);
            }
            Bar(m,Map(pier-half),Map(pier+half),3.4f*scale,Jetty);
            Bar(m,Map(pier-half+Vector2.up*1.7f),Map(pier+half+Vector2.up*1.7f),2,Gold);
            int boards=Mathf.Min(40,(int)(site.PierHalfWidth*2));
            for (int i=1;i<boards;++i)
            {
                var at=Vector2.Lerp(pier-half,pier+half,i/(float)boards);
                Bar(m,Map(at-Vector2.up*1.64f),Map(at+Vector2.up*1.64f),1,new Color32(102,76,49,168));
            }
            var deck=Map(Pos(route.Mother.Water));
            var stop=Map(Pos(route.Pier.Water));
            if (control.Rowing)
            {
                var clear=Map(Pos(route.ClearSide));
                var outer=Map(Pos(route.Outer));
                var turn=Map(Pos(route.Approach));
                Track(m,deck,clear);
                Track(m,clear,outer);
                Track(m,outer,turn);
                Track(m,turn,stop);
            }
            Hull(m,Map(ship),heading,Mathf.Max(11,2.34f*scale),Foam);
            Hull(m,Map(p),(float)craft.Heading,Mathf.Max(8,1.08f*scale),Gold);
            var goal=control.Rowing ? (control.ToPier?stop:deck) :
                Map(new Vector2((float)route.Pier.Foot.X,(float)route.Pier.Foot.Z));
            Ring(m,goal,Mathf.Max(10,.52f*scale),Green);
            if (!control.Rowing) Ring(m,Map(walker),5,Foam);
            Vector2 north=new Vector2(r.xMax-21,r.yMax-27);
            Triangle(m,north+Vector2.up*17,north-Vector2.right*7-Vector2.up*7,north,Foam);
            Triangle(m,north+Vector2.up*17,north+Vector2.right*7-Vector2.up*7,north,Gold);
        }
    }
}
