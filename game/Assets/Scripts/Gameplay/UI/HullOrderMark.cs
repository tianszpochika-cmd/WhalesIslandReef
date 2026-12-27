using UnityEngine;
using UnityEngine.UI;

namespace Whalebone.Gameplay.UI
{
    /// <summary>抢险按钮的线刻图标。均配文字说明，启用状态由按钮统一控制。</summary>
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class HullOrderMark : MaskableGraphic
    {
        internal int Kind;

        protected override void Awake()
        {
            base.Awake();
            useLegacyMeshGeneration = false;
            raycastTarget = false;
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            var p = new ChartPen(mesh);
            Color32 ink = color;
            void Line(float x, float y, float u, float v, float width = 3)
                => p.Line(new Vector2(x, y), new Vector2(u, v), width, ink);
            switch (Kind)
            {
                case 0:
                    // 舱底泵与出水口
                    Line(-12,-13,7,-13);
                    Line(-7,-13,-7,8);
                    Line(2,-13,2,8);
                    Line(-10,8,5,8);
                    Line(-3,8,-3,14);
                    Line(-15,11,12,18);
                    Line(2,2,13,2);
                    Line(13,2,13,-3);
                    p.Oval(new Vector2(13,-10), 2.4f, 3.5f, ink);
                    break;
                case 1:
                    // 补片与交叉绑线
                    Line(-15,13,15,13);
                    Line(-15,-13,15,-13);
                    Line(-14,-14,-14,14);
                    Line(14,-14,14,14);
                    Line(-7,-7,7,7);
                    Line(-7,7,7,-7);
                    break;
                case 2:
                    // 救生环
                    p.Ring(Vector2.zero, 16, 16, 3, ink);
                    p.Ring(Vector2.zero, 9, 9, 2.7f, ink);
                    for (int i = 0; i < 4; i++)
                    {
                        var axis = ChartPen.Axis((i + .5f) * Mathf.PI / 2);
                        p.Line(axis * 8, axis * 15, 5.5f, ink);
                    }
                    break;
                default:
                    // 吊钩
                    p.Ring(new Vector2(0,14), 5, 5, 2.5f, ink);
                    Line(0,10,0,4);
                    Line(0,4,8,-2);
                    Line(8,-2,10,-9);
                    Line(10,-9,6,-15);
                    Line(6,-15,-2,-17);
                    Line(-2,-17,-9,-13);
                    Line(-9,-13,-11,-4);
                    p.Tri(new Vector2(-11,1),new Vector2(-13,-9),new Vector2(-5,-8),ink);
                    break;
            }
        }
    }
}
