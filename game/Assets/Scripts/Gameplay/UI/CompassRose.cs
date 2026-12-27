using UnityEngine;
using UnityEngine.UI;

namespace Whalebone.Gameplay.UI
{
    /// <summary>风向玫瑰，按画布缩放生成八方位双色指针与黄铜刻度。</summary>
    internal sealed class CompassRose : MaskableGraphic
    {
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            float radius = rectTransform.rect.width * 0.5f;
            Color shadow = new Color32(109, 83, 51, 255);
            for (int i = 0; i < 64; i++)
            {
                float angle = i * Mathf.PI / 32f;
                Vector2 axis = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                Vector2 side = new Vector2(-axis.y, axis.x);
                float tick = (i % 4 == 0 ? .73f : .81f) * radius;
                AddTriangle(mesh, axis * tick - side, axis * tick + side, axis * radius, MenuTheme.Brass);
                if (i % 8 != 0) continue;
                Vector2 tip = axis * (i % 16 == 0 ? radius : radius * .63f);
                AddTriangle(mesh, Vector2.zero, side * radius * .17f, tip, MenuTheme.Brass);
                AddTriangle(mesh, Vector2.zero, tip, -side * radius * .17f, shadow);
            }
        }

        private static void AddTriangle(VertexHelper mesh, Vector2 a, Vector2 b, Vector2 c, Color color)
        {
            int i = mesh.currentVertCount;
            mesh.AddVert(a, color, Vector2.zero);
            mesh.AddVert(b, color, Vector2.zero);
            mesh.AddVert(c, color, Vector2.zero);
            mesh.AddTriangle(i, i + 1, i + 2);
        }
    }
}
