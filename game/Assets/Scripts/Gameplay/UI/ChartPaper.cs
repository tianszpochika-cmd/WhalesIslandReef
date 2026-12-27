using UnityEngine;
using UnityEngine.UI;
using Whalebone.Systems.Navigation;

namespace Whalebone.Gameplay.UI
{
    /// <summary>一个原生 UGUI 网格。纸纹与雕版图形全部在本地生成，不加载贴图或创建材质。</summary>
    internal sealed class ChartPaper : MaskableGraphic
    {
        internal const int RoseX = 333, RoseY = -110;
        private const int HalfX = ChartProjection.Width / 2, HalfY = ChartProjection.Height / 2;
        private const int Left = -HalfX + 23, Right = HalfX - 23, Top = HalfY - 23, Bottom = ChartProjection.ChartBottom;
        internal static readonly Color32 Pen = new Color32(35, 58, 53, 255);
        private static readonly Color32 Brown = new Color32(111, 77, 43, 255);
        private static readonly Color32 Ochre = new Color32(195, 143, 65, 255);
        private static readonly Color32 Cream = new Color32(255, 243, 202, 255);
        private static readonly Color32 Teal = new Color32(32, 98, 93, 255);
        private static readonly Color32 Rust = new Color32(157, 48, 26, 255);
        private static readonly Color32 Wash = new Color32(91, 156, 138, 128);
        internal ChartProjection Projection;
        private Vector2 ship;
        private float heading;
        private bool inside;
        private IslandSite target;
        private string type="small_fishing";

        internal void Plot(Vector2 boat, float degrees, bool onSheet, IslandSite selected,string shipType="small_fishing")
        {
            ship = boat;
            heading = degrees;
            inside = onSheet;
            target = selected;
            type=shipType;
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            var pen = new ChartPen(mesh);
            Parchment(pen);
            Lattice(pen);
            SeaPattern(pen);
            Compass(pen);
            foreach (var site in IslandChart.All) Island(pen, site);
            if (target != null)
            {
                var berth = Point(target.MoorX(type), target.MoorZ(type));
                var offset = berth - ship;
                float distance = offset.magnitude;
                // 连接线只是两点的几何方位，不含避障推断。船离开图幅后禁止画虚构连线。
                if (inside && distance > 60)
                {
                    Vector2 direction = offset / distance;
                    for (float step = 36; step < distance - 27; step += 19)
                        pen.Line(ship + direction * step, ship + direction * Mathf.Min(step + 10, distance - 24), 3, Rust);
                }
                pen.Ring(berth, 21, 21, 2.6f, Rust);
                for (int i = 0; i < 4; ++i)
                {
                    Vector2 axis = ChartPen.Axis(i * Mathf.PI * .5f);
                    pen.Line(berth + axis * 18, berth + axis * 27, 2.8f, Rust);
                }
            }
            Vessel(pen, ship, heading, 1);
            Legend(pen);
        }

        private Vector2 Point(double x, double z) => new Vector2(Projection.East(x), Projection.North(z));

        private static void Parchment(ChartPen pen)
        {
            // 同一交点共享颜色，用线性插值晕染纸面。纸纤维使用私有序列，不改游戏随机状态。
            uint grain = 1675;
            float Next()
            {
                grain = unchecked(grain * 1664525u + 1013904223u);
                return (grain >> 8) / 16777216f;
            }
            const int cols = 42, rows = 32;
            var paints = new Color32[cols + 1];
            Color32 Tone(int i, int j)
            {
                float edge = Mathf.Max(Mathf.Abs(2f * i / cols - 1), Mathf.Abs(2f * j / rows - 1));
                float wear = .14f + .12f * (Next() - .5f) + .6f * edge * edge * edge * edge;
                return Color32.Lerp(new Color32(247, 235, 196, 255), new Color32(205, 172, 115, 255), wear);
            }
            for (int i = 0; i <= cols; ++i) paints[i] = Tone(i, 0);
            for (int j = 0; j < rows; ++j)
            {
                float y = -HalfY + 2f * HalfY * j / rows;
                float nextY = -HalfY + 2f * HalfY * (j + 1) / rows;
                Color32 prev = paints[0];
                paints[0] = Tone(0, j + 1);
                for (int i = 1; i <= cols; ++i)
                {
                    float x = -HalfX + 2f * HalfX * (i - 1) / cols;
                    float nextX = -HalfX + 2f * HalfX * i / cols;
                    var next = Tone(i, j + 1);
                    pen.Wash(x, y, nextX, nextY, prev, paints[i - 1], next, paints[i]);
                    prev = paints[i];
                    paints[i] = next;
                }
            }
            for (int i = 0; i < 1200; i++)
            {
                float x = Left + Next() * (Right - Left - 18), y = -Top + Next() * (Top * 2 - 2);
                pen.Box(x, y, 1 + 16 * Next() * Next(), .85f + Next(), new Color32(104, 69, 38, 22));
            }
            pen.Frame(HalfX - 10, HalfY - 10, 2.3f, Brown);
            pen.Frame(HalfX - 17, HalfY - 17, 1.3f, Brown);
            pen.Frame(Right, Top, 2.3f, Pen);
            for (int k = -1; k <= 1; k += 2)
                for (int j = -1; j <= 1; j += 2)
                {
                    var c = new Vector2(k * (HalfX - 16), j * (HalfY - 16));
                    pen.Oval(c, 6, 6, Brown);
                    pen.Oval(c, 3, 3, Cream);
                }
        }

        private void Lattice(ChartPen pen)
        {
            Color32 minor = new Color32(41, 90, 85, 38);
            Color32 major = new Color32(45, 80, 68, 79);
            float unit = Projection.Metres(ChartProjection.GridMetres) * .5f;
            for (int i = Mathf.CeilToInt((Left - Projection.East(0)) / unit); ; ++i)
            {
                float x = Projection.East(0) + i * unit;
                if (x >= Right) break;
                bool main = i % 2 == 0;
                pen.Line(new Vector2(x, Bottom), new Vector2(x, Top), main ? 1.6f : 1, main ? major : minor);
                pen.Box(x - 1, Bottom, 2, main ? 10 : 5, Brown);
                pen.Box(x - 1, Top - (main ? 10 : 5), 2, main ? 10 : 5, Brown);
            }
            for (int i = Mathf.CeilToInt((Bottom - Projection.North(0)) / unit); ; ++i)
            {
                float y = Projection.North(0) + i * unit;
                if (y >= Top) break;
                bool main = i % 2 == 0;
                pen.Line(new Vector2(Left, y), new Vector2(Right, y), main ? 1.6f : 1, main ? major : minor);
                pen.Box(Left, y - 1, main ? 10 : 5, 2, Brown);
                pen.Box(Right - (main ? 10 : 5), y - 1, main ? 10 : 5, 2, Brown);
            }
        }

        private static void SeaPattern(ChartPen pen)
        {
            // 版画式海纹。避开港名与指北针，不提供水流信息。
            void Waves(float x, float y, float scale, Color32 color)
            {
                for (int row = 0; row < 3; ++row)
                {
                    float left = x - (row == 1 ? 32 : 24) * scale;
                    float lower = y - row * 8 * scale;
                    var from = new Vector2(left, lower);
                    int count = row == 1 ? 32 : 24;
                    for (int i = 1; i <= count; ++i)
                    {
                        var end = new Vector2(left + i * 2 * scale,
                            lower + Mathf.Sin(i * Mathf.PI * .25f) * 2.1f * scale);
                        pen.Line(from, end, 1.7f * scale, color);
                        from = end;
                    }
                }
            }
            var sea = new Color32(48, 113, 104, 77);
            Waves(-420, 63, .8f, sea);
            Waves(-211, 162, 1, sea);
            Waves(112, 311, .8f, sea);
            Waves(-59, -132, 1, sea);
            Waves(132, -224, .7f, sea);
            Waves(-362, 327, 1.14f, Teal);
            pen.Box(-475, 317, 60, 1.6f, Brown);
            pen.Box(-309, 317, 60, 1.6f, Brown);
        }

        private static void Compass(ChartPen pen)
        {
            var center = new Vector2(RoseX, RoseY);
            // 罗盘方位辐条以图框为界，不代表航线。
            for (int i = 0; i < 16; ++i)
            {
                Vector2 axis = ChartPen.Axis(i * Mathf.PI / 8f);
                float edge = 1600;
                if (Mathf.Abs(axis.x) > .001f) edge = ((axis.x > 0 ? Right : Left) - center.x) / axis.x;
                if (Mathf.Abs(axis.y) > .001f)
                    edge = Mathf.Min(edge, ((axis.y > 0 ? Top : Bottom) - center.y) / axis.y);
                pen.Line(center + axis * (i % 4 == 0 ? 138 : 99), center + axis * edge,
                    1.2f, new Color32(164, 103, 48, 78));
            }
            pen.Oval(center, 94, 94, new Color32(237, 217, 168, 244));
            pen.Ring(center, 95, 95, 2.5f, Brown);
            pen.Ring(center, 89, 89, 1.3f, Brown);
            pen.Ring(center, 74, 74, 1.7f, Brown);
            for (int i = 0; i < 64; i++)
            {
                Vector2 d = ChartPen.Axis(i * Mathf.PI / 32f);
                Vector2 side = new Vector2(-d.y, d.x);
                pen.Line(center + d * (i % 4 == 0 ? 74 : 82), center + d * 89, i % 4 == 0 ? 2.4f : 1.5f, Pen);
                if (i % 4 != 0) continue;
                float reach = i % 16 == 0 ? 99 : i % 8 == 0 ? 69 : 49;
                float spread = i % 8 == 0 ? 13 : 8;
                var point = center + d * reach;
                pen.Tri(center, center + side * spread, point, i == 0 ? Rust : i % 8 == 0 ? Pen : Brown);
                pen.Tri(center, point, center - side * spread, i % 8 == 0 ? Ochre : Cream);
                pen.Line(center - side * spread, point, 1.6f, Brown);
            }
            pen.Oval(center, 12, 12, Pen);
            pen.Oval(center, 8, 8, Cream);
            pen.Oval(center, 5, 5, Rust);
        }

        private void Island(ChartPen pen, IslandSite site)
        {
            var center = Point(site.CenterX, site.CenterZ);
            float rx = Projection.Metres(site.RadiusX), rz = Projection.Metres(site.RadiusZ);
            // 水色晕染只表示近岸。不标注未经测量的深度，外缘不参与航行裁决。
            pen.Oval(center, rx + 17, rz + 14, new Color32(104, 168, 147, 65));
            pen.Oval(center, rx + 10, rz + 8, Wash);
            pen.Oval(center, rx + 4, rz + 4, Teal);
            pen.Oval(center, rx, rz, new Color32(213, 175, 99, 255));
            pen.Ring(center, rx, rz, 2.0f, Pen);
            pen.Oval(center, rx * .82f, rz * .78f, new Color32(107, 135, 81, 255));
            // 岛内刻线收在椭圆轮廓内，保持岸线与判定边界同形。
            for (int j = -2; j <= 2; ++j)
            {
                var peak = center + new Vector2(.23f * rx * j, (j % 2 == 0 ? .52f : .28f) * rz);
                pen.Tri(peak, peak - new Vector2(.25f * rx, rz * .82f),
                    peak - new Vector2(-.1f * rx, .8f * rz), new Color32(50, 91, 67, 255));
                pen.Line(peak, peak + new Vector2(.16f * rx, -.63f * rz), 1.8f, Cream);
            }
            for (int j = 0; j < 32; j++)
            {
                Vector2 d = ChartPen.Axis((j + .5f) * Mathf.PI / 16);
                float size = 7 + (j * 7 % 11);
                var fleck = center + new Vector2(d.x * (rx + size), d.y * (rz + size * .8f));
                pen.Box(fleck.x, fleck.y, 2.8f, 1.7f, new Color32(42, 111, 109, 145));
            }
            var pier = Point(site.BerthX, (site.PierNorth + site.PierSouth) / 2);
            float half = Projection.Metres(site.PierHalfWidth);
            pen.Line(pier - Vector2.right * half, pier + Vector2.right * half,
                Projection.Metres(site.PierNorth - site.PierSouth), Brown);
            Berth(pen, Point(site.MoorX(type), site.MoorZ(type)));
        }

        private static void Berth(ChartPen pen, Vector2 point)
        {
            pen.Oval(point, 10, 10, Cream);
            pen.Ring(point, 10, 10, 2.8f, Pen);
            pen.Oval(point, 5, 5, Rust);
        }

        private static void Vessel(ChartPen pen, Vector2 center, float angle, float size)
        {
            Vector2 d = ChartPen.Axis(angle * Mathf.Deg2Rad) * size;
            Vector2 side = new Vector2(d.y, -d.x);
            var tip = center + d * 26;
            var tail = center - d * 17;
            var notch = center - d * 9;
            var left = tail - side * 16;
            var right = tail + side * 16;
            pen.Tri(notch, left, tip, Rust);
            pen.Tri(notch, tip, right, Pen);
            pen.Line(left, tip, 3, Cream);
            pen.Line(right, tip, 3, Cream);
            pen.Line(left, notch, 3, Cream);
            pen.Line(right, notch, 3, Cream);
        }

        private void Legend(ChartPen pen)
        {
            pen.Line(new Vector2(Left, Bottom), new Vector2(Right, Bottom), 1.6f, Brown);
            Vessel(pen, new Vector2(-474, -326), 31, .74f);
            Berth(pen, new Vector2(-281, -326));
            pen.Oval(new Vector2(-73, -326), 20, 13, Wash);
            pen.Oval(new Vector2(-73, -326), 13, 7, Teal);
            float length = Projection.Metres(ChartProjection.GridMetres * 2);
            for (int i = 0; i < 4; ++i)
                pen.Box(236 + i * length / 4, -342, length / 4, 13, i % 2 == 0 ? Pen : Cream);
            pen.Line(new Vector2(236, -342), new Vector2(236 + length, -342), 1.5f, Pen);
            pen.Line(new Vector2(236, -329), new Vector2(236 + length, -329), 1.5f, Pen);
            for (int i = 0; i <= 4; ++i) pen.Box(235 + i * length / 4, -345, 2, 20, Pen);
        }
    }

    /// <summary>简单矢量图元，所有顶点在同一 UI 批次中提交。</summary>
    internal readonly struct ChartPen
    {
        private readonly VertexHelper mesh;
        internal ChartPen(VertexHelper mesh) => this.mesh = mesh;

        internal static Vector2 Axis(float radians) => new Vector2(Mathf.Sin(radians), Mathf.Cos(radians));

        internal void Tri(Vector2 a, Vector2 b, Vector2 c, Color32 tint)
        {
            int i = mesh.currentVertCount;
            mesh.AddVert(a, tint, Vector2.zero);
            mesh.AddVert(b, tint, Vector2.zero);
            mesh.AddVert(c, tint, Vector2.zero);
            mesh.AddTriangle(i, i + 1, i + 2);
        }

        private void Quad(Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color32 color)
        {
            int i = mesh.currentVertCount;
            mesh.AddVert(a, color, Vector2.zero);
            mesh.AddVert(b, color, Vector2.zero);
            mesh.AddVert(c, color, Vector2.zero);
            mesh.AddVert(d, color, Vector2.zero);
            mesh.AddTriangle(i, i + 1, i + 2);
            mesh.AddTriangle(i, i + 2, i + 3);
        }

        internal void Wash(float x, float y, float right, float top, Color32 a, Color32 b, Color32 c, Color32 d)
        {
            int i = mesh.currentVertCount;
            mesh.AddVert(new Vector2(x, y), a, Vector2.zero);
            mesh.AddVert(new Vector2(x, top), b, Vector2.zero);
            mesh.AddVert(new Vector2(right, top), c, Vector2.zero);
            mesh.AddVert(new Vector2(right, y), d, Vector2.zero);
            mesh.AddTriangle(i, i + 1, i + 2);
            mesh.AddTriangle(i, i + 2, i + 3);
        }

        internal void Box(float x, float y, float w, float h, Color32 color)
            => Quad(new Vector2(x, y), new Vector2(x, y + h), new Vector2(x + w, y + h), new Vector2(x + w, y), color);

        internal void Frame(float x, float y, float width, Color32 color)
        {
            Box(-x, -y, width, 2 * y, color);
            Box(x - width, -y, width, 2 * y, color);
            Box(-x, -y, 2 * x, width, color);
            Box(-x, y - width, 2 * x, width, color);
        }

        internal void Line(Vector2 a, Vector2 b, float width, Color32 color)
        {
            Vector2 d = b - a;
            Vector2 normal = new Vector2(-d.y, d.x).normalized * (width / 2);
            Quad(a - normal, a + normal, b + normal, b - normal, color);
        }

        internal void Oval(Vector2 center, float rx, float ry, Color32 color) => Ellipse(center, rx, ry, 0, color);
        internal void Ring(Vector2 center, float rx, float ry, float width, Color32 color)
            => Ellipse(center, rx, ry, width, color);

        private void Ellipse(Vector2 center, float rx, float ry, float width, Color32 color)
        {
            int count = rx < 15 ? 24 : 64;
            Vector2 edge = center + Vector2.up * ry;
            Vector2 inner = edge - Vector2.up * width;
            for (int i = 1; i <= count; ++i)
            {
                Vector2 direction = Axis(i * (Mathf.PI * 2f / count));
                var next = center + new Vector2(direction.x * rx, direction.y * ry);
                var inset = next - direction * width;
                if (width > 0) Quad(edge, next, inset, inner, color);
                else Tri(center, edge, next, color);
                edge = next;
                inner = inset;
            }
        }
    }
}
