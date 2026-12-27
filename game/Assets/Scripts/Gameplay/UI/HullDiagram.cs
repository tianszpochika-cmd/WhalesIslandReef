using UnityEngine;
using UnityEngine.UI;

namespace Whalebone.Gameplay.UI
{
    /// <summary>船况账页雕版。艏向画面右方，上侧为左舷。剖面朝艏看，右舷在画面右侧。</summary>
    [RequireComponent(typeof(CanvasRenderer))]
    [DisallowMultipleComponent]
    internal sealed class HullDiagram : MaskableGraphic
    {
        private static readonly Color32 Ink = new Color32(31, 61, 58, 255);
        private static readonly Color32 Wood = new Color32(170, 114, 63, 255);
        private static readonly Color32 Deck = new Color32(222, 179, 112, 255);
        private static readonly Color32 Pine = new Color32(239, 208, 148, 255);
        private static readonly Color32 Deep = new Color32(114, 67, 36, 255);
        private static readonly Color32 Cream = new Color32(251, 240, 208, 255);
        private static readonly Color32 Bronze = new Color32(157, 103, 38, 255);
        private static readonly Color32 Red = new Color32(165, 53, 30, 255);
        private static readonly Color32 Teal = new Color32(16, 108, 91, 255);
        private static readonly Color32 Water = new Color32(40, 133, 149, 233);
        private static readonly Color32 Pale = new Color32(89, 133, 120, 77);
        private static readonly Color32 Fade = new Color32(119, 84, 41, 63);
        private static readonly Color32 Shadow = new Color32(83, 68, 48, 48);
        private const float Center = 108;
        private const float Pivot = -169;
        private bool ready, sloop, patched;
        private int side, level, tenths;

        // 近似横剖面只用于显示积水占限额的比例，实际吃水和横倾由航行系统裁决。
        private static readonly Vector2[] Section =
        {
            new Vector2(-99,35), new Vector2(-90,-7), new Vector2(-72,-35),
            new Vector2(-46,-53), new Vector2(-20,-62), new Vector2(0,-65),
            new Vector2(20,-62), new Vector2(46,-53), new Vector2(72,-35),
            new Vector2(90,-7), new Vector2(99,35)
        };
        private readonly Vector2[] frame = new Vector2[Section.Length];
        private readonly Vector2[] fill = new Vector2[Section.Length + 2];

        protected override void Awake()
        {
            base.Awake();
            useLegacyMeshGeneration = false;
            raycastTarget = false;
        }

        internal void Draw(bool hasView, bool longHull, int damaged, int flooded, int degrees, bool repaired)
        {
            if (hasView == ready && sloop == longHull && side == damaged && level == flooded &&
                tenths == degrees && patched == repaired) return;
            ready = hasView;
            sloop = longHull;
            side = damaged;
            level = flooded;
            tenths = degrees;
            patched = repaired;
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            var p = new ChartPen(mesh);
            p.Wash(-295, -362, 295, 362, new Color32(220, 198, 151, 255),
                Cream, new Color32(241, 226, 190, 255), new Color32(239, 222, 183, 255));
            p.Frame(286, 353, 1.4f, Fade);
            p.Box(-259, 276, 518, 1.8f, Bronze);
            p.Box(-259, -57, 518, 1.5f, Fade);
            p.Box(-259, -278, 518, 1.5f, Bronze);
            // 固定纸纹，不读写游戏随机序列。
            for (int i = 0; i < 120; i++)
                p.Box(-274 + (i * 197 % 538), -340 + (i * 223 % 677), 3 + (i % 9), .63f, Shadow);
            if (!ready) return;
            Plan(p);
            SectionView(p);
        }

        private Vector2 Rail(float t, float edge)
        {
            float x = -213 + (sloop ? 393 : 437) * t;
            float q = (t - .432f) / .568f;
            float half = (sloop ? 66 : 86) * Mathf.Sqrt(Mathf.Max(0, 1 - q * q));
            if (t > .75f) half *= 1 - (t - .75f) * (sloop ? 2.6f : 1.85f);
            return new Vector2(x, Center + half * edge);
        }

        private static void Quad(ChartPen p, Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color32 color)
        {
            p.Tri(a, b, c, color);
            p.Tri(a, c, d, color);
        }

        private void Plan(ChartPen p)
        {
            for (int i = -4; i <= 4; i++)
            {
                float y = Center + i * 23;
                for (int j = 0; j < 9; j++)
                {
                    float x = -263 + j * 60;
                    p.Line(new Vector2(x, y), new Vector2(x + 39, y), 1.3f, Pale);
                }
            }
            for (int i = -5; i <= 5; i++)
                p.Box(i * 47, Center - 101, .94f, 202, Fade);
            // 艏向箭头和中心线。舵、艏斜桅和舷缘分别按两种船的实际布置绘制。
            p.Box(-265, Center - 1, 529, 2, Pale);
            p.Tri(new Vector2(266, Center), new Vector2(251, Center + 7), new Vector2(251, Center - 7), Ink);
            p.Box(-232, Center - 9, 33, 18, Ink);
            p.Box(-230, Center - 5, 24, 10, Wood);
            if (sloop)
            {
                p.Box(144, Center - 5, 98, 10, Ink);
                p.Box(147, Center - 2.6f, 94, 5.2f, Pine);
                for (int i = 0; i < 3; i++) p.Box(207 + 7 * i, Center - 6, 2, 12, Deep);
            }
            const int segments = 28;
            for (int i = 0; i < segments; i++)
            {
                float u = i / (float)segments, v = (i + 1) / (float)segments;
                var a = Rail(u, 1);
                var b = Rail(v, 1);
                var c = Rail(v, -1);
                var d = Rail(u, -1);
                Vector2 offset = new Vector2(2, -6);
                Quad(p, a + offset, b + offset, c + offset, d + offset, Shadow);
                Quad(p, a, b, c, d, Pine);
                for (int j = -4; j < 4; j++)
                {
                    float band = j * .25f;
                    if (j % 2 == 0)
                        Quad(p, Rail(u, band), Rail(v, band), Rail(v, band + .25f), Rail(u, band + .25f), Deck);
                    p.Line(Rail(u, band), Rail(v, band), 1, Fade);
                }
                if (i % 3 == 0)
                    p.Line(Rail(u, -.91f), Rail(u, .91f), sloop ? 1.3f : 2f, Fade);
                p.Line(a, b, 9, Ink);
                p.Line(c, d, 9, Ink);
                p.Line(a, b, 3, Wood);
                p.Line(c, d, 3, Wood);
            }
            p.Line(Rail(0, -1), Rail(0, 1), 8, Ink);
            p.Line(Rail(0, -1), Rail(0, 1), 3, Wood);
            if (sloop)
            {
                Hatch(p, -102, 39, 34);
                Hatch(p, 64, 32, 27);
                for (int i = 0; i < 4; i++)
                {
                    float t = i == 0 ? .18f : i == 1 ? .292f : i == 2 ? .51f : .725f;
                    for (int s = -1; s <= 1; s += 2)
                    {
                        var gun = Rail(t, s * .826f);
                        p.Box(gun.x - 8, gun.y - 10, 16, 20, Deep);
                        p.Box(gun.x - 4, gun.y - 13, 8, 26, Ink);
                        p.Box(gun.x - 6, gun.y + s * 11 - 2, 12, 4, Bronze);
                    }
                }
                p.Ring(new Vector2(114, Center), 11, 11, 3, Ink);
                p.Box(112, Center - 21, 4, 42, Deep);
                p.Box(-175, Center + 17, 15, 15, Ink);
                p.Oval(new Vector2(-167.5f, Center + 24.5f), 5, 5, Cream);
            }
            else
            {
                for (int i = 0; i < 3; i++)
                {
                    float t = .167f + i * .186f;
                    p.Line(Rail(t, -.86f), Rail(t, .86f), 13, Deep);
                    p.Line(Rail(t, -.84f), Rail(t, .84f), 8, Wood);
                }
                for (int i = 0; i < 3; i++)
                    p.Ring(new Vector2(114, Center + 16), 19 - i * 5, 16 - i * 4, 2.4f, Deep);
            }
            float mast = sloop ? 29 : 68;
            p.Box(-207, Center - 4, sloop ? 49 : 72, 8, Deep);
            p.Oval(new Vector2(mast, Center), 16, 16, Ink);
            p.Oval(new Vector2(mast, Center), 12, 12, Wood);
            p.Ring(new Vector2(mast, Center), 7, 7, 1.6f, Pine);
            if (side == 0) return;

            // 只标整段受损舷侧，不推断破口在艏、艉或具体舱室。
            var paint = patched ? Teal : Red;
            float sign = side < 0 ? 1 : -1;
            for (int i = 1; i < segments; i++)
            {
                float u = i / (float)segments, v = (i + 1) / (float)segments;
                var a = Rail(u, sign);
                var b = Rail(v, sign);
                p.Line(a, b, 12, paint);
                if (i % 2 == 1)
                {
                    var mid = (a + b) * .5f;
                    p.Line(mid + new Vector2(-4, -4), mid + new Vector2(4, 4), 2.1f, Cream);
                    if (patched) p.Line(mid + new Vector2(-4, 4), mid + new Vector2(4, -4), 2.1f, Cream);
                }
            }
        }

        private static void Hatch(ChartPen p, float x, float w, float h)
        {
            p.Box(x - w/2, Center - h/2, w, h, Deep);
            p.Box(x - w/2 + 3, Center - h/2 + 3, w - 6, h - 6, Ink);
            for (int i = -1; i <= 1; i++)
            {
                p.Box(x - w/2 + 4, Center + i*6, w - 8, 1.7f, Deck);
                p.Box(x + i*7, Center - h/2 + 4, 1.7f, h - 8, Deck);
            }
        }

        private void SectionView(ChartPen p)
        {
            var pivot = new Vector2(0, Pivot);
            for (int i = 0; i < 8; i++)
            {
                float a = 135 + i*16;
                p.Box(a, Pivot, 10, 1.8f, Ink);
                p.Box(-a - 10, Pivot, 10, 1.8f, Ink);
            }
            for (int i = -18; i <= 18; i++)
            {
                var direction = ChartPen.Axis(i * 5 * Mathf.Deg2Rad);
                float inner = i % 3 == 0 ? 100 : 108;
                p.Line(pivot + inner * direction, pivot + 113 * direction, i % 3 == 0 ? 2.5f : 1.6f, Bronze);
            }
            float angle = -Mathf.Clamp(tenths * .1f, -90, 90) * Mathf.Deg2Rad;
            Vector2 across = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
            Vector2 up = new Vector2(-across.y, across.x);
            float low = float.MaxValue, high = float.MinValue;
            for (int i = 0; i < Section.Length; i++)
            {
                var q = Section[i];
                var pt = pivot + across * q.x + up * q.y;
                frame[i] = pt;
                low = Mathf.Min(low, pt.y);
                high = Mathf.Max(high, pt.y);
            }
            for (int i = 1; i < frame.Length - 1; i++) p.Tri(frame[0], frame[i], frame[i+1], Pine);

            // 剖面随船转，积水线相对海平面保持水平。用半平面裁剪把颜色限制在船壳里。
            if (level > 0)
            {
                float line = Mathf.Lerp(low, high, level / 500f);
                int count = 0;
                var a = frame[frame.Length - 1];
                foreach (var b in frame)
                {
                    if ((a.y <= line) != (b.y <= line))
                        fill[count++] = Vector2.Lerp(a, b, (line - a.y) / (b.y - a.y));
                    if (b.y <= line) fill[count++] = b;
                    a = b;
                }
                for (int i = 1; i < count - 1; i++) p.Tri(fill[0], fill[i], fill[i+1], Water);
                for (int i = 0; i < count; i++)
                {
                    var a0 = fill[i];
                    var b0 = fill[(i+1)%count];
                    if (Mathf.Abs(a0.y - line) < .01f && Mathf.Abs(b0.y - line) < .01f)
                        p.Line(a0, b0, 3, Ink);
                }
                for (int s = -1; s <= 1; s += 2)
                {
                    var edge = new Vector2(s * 139, line);
                    p.Line(edge, edge + Vector2.right * (s * 84), 3, Water);
                    p.Tri(edge - Vector2.right * (s * 9), edge + Vector2.up * 6, edge - Vector2.up * 6, Teal);
                }
            }

            for (int i = 1; i < frame.Length; i++)
            {
                bool affected = side < 0 ? i <= 4 : side > 0 && i >= frame.Length - 4;
                p.Line(frame[i-1], frame[i], affected ? 7 : 5, affected ? (patched ? Teal : Red) : Ink);
            }
            p.Line(frame[0], frame[frame.Length - 1], 4, Ink);
            p.Line(pivot + up * 35, pivot + up * 96, 3.5f, Deep);
            p.Tri(pivot + up * 105, pivot + up * 89 - across * 6, pivot + up * 89 + across * 6, Deep);
            p.Oval(pivot + up * 35, 6, 6, Ink);
            p.Oval(pivot + up * 35, 3, 3, Cream);
        }
    }
}
