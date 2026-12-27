using System;
using UnityEngine;
using UnityEngine.UI;

namespace Whalebone.Gameplay.UI
{
    /// <summary>航海日志边栏的水滴、面包、柑橘、鱼和木柴图记，随画布分辨率重建。</summary>
    internal sealed class StoresGlyph : MaskableGraphic
    {
        internal enum Kind { Water, Ration, Fruit, Fish, Wood }
        internal Kind Symbol;
        private static readonly Color32 Ink = new Color32(22, 54, 60, 255);
        private static readonly Color32 Brass = new Color32(223, 177, 95, 255);

        private void Fan(VertexHelper mesh, Color32 tint, params Vector2[] points)
        {
            int start = mesh.currentVertCount;
            foreach (var v in points) mesh.AddVert(v * rectTransform.rect.width / 48f, tint, Vector2.zero);
            for (int i = 2; i < points.Length; ++i) mesh.AddTriangle(start, start + i - 1, start + i);
        }

        private void Oval(VertexHelper mesh, float x, float y, float rx, float ry, Color32 tint)
        {
            var border = new Vector2[20];
            for (int i = 0; i < border.Length; i++)
            {
                float angle = 2f * Mathf.PI * i / border.Length;
                border[i] = new Vector2(x + rx * Mathf.Sin(angle), y + ry * Mathf.Cos(angle));
            }
            Fan(mesh, tint, border);
        }

        private void Stroke(VertexHelper mesh, Vector2 from, Vector2 to, float width, Color32 tint)
        {
            var d = (to - from).normalized;
            var n = new Vector2(-d.y, d.x) * width * .5f;
            Fan(mesh, tint, from+n, to+n, to-n, from-n);
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            var cream = new Color32(255, 236, 188, 255);
            var leaf = new Color32(127, 200, 153, 255);
            var aqua = new Color32(119, 207, 213, 255);
            switch (Symbol)
            {
                case Kind.Water:
                    Fan(mesh,aqua,new Vector2(0,21),new Vector2(12,1),new Vector2(-12,1));
                    Oval(mesh,0,-5,13.5f,13,aqua);
                    Stroke(mesh,new Vector2(-8,-4),new Vector2(-5,-11),2,Ink);
                    break;
                case Kind.Ration:
                    Oval(mesh,0,0,21,13,Brass);
                    for (int x = -10; x < 13; x += 9)
                        Stroke(mesh,new Vector2(x-2,1),new Vector2(x+2,10),2.4f,Ink);
                    Stroke(mesh,new Vector2(-13,-6),new Vector2(13,-6),1.8f,cream);
                    break;
                case Kind.Fruit:
                    Oval(mesh,-2,-5,15,14,new Color32(244,153,65,255));
                    Stroke(mesh,new Vector2(-1,8),new Vector2(3,18),2,cream);
                    Fan(mesh,leaf,new Vector2(2,14),new Vector2(9,20),new Vector2(19,18),new Vector2(11,12));
                    Stroke(mesh,new Vector2(-11,0),new Vector2(-7,4),2.3f,cream);
                    break;
                case Kind.Fish:
                    Fan(mesh,aqua,new Vector2(-20,10),new Vector2(-7,0),new Vector2(-20,-10));
                    Oval(mesh,4,0,17,10,aqua);
                    Oval(mesh,13,2,2,2,Ink);
                    Stroke(mesh,new Vector2(6,-8),new Vector2(6,8),2,Ink);
                    Fan(mesh,cream,new Vector2(-10,15),new Vector2(2,9),new Vector2(-6,8));
                    break;
                case Kind.Wood:
                    for (int y=-10; y<=10; y+=10)
                    {
                        Stroke(mesh,new Vector2(-15,y-5),new Vector2(15,y+5),8,Brass);
                        Oval(mesh,15,y+5,4,4,cream);
                        Oval(mesh,15,y+5,1.6f,1.6f,Ink);
                    }
                    Stroke(mesh,new Vector2(3,-16),new Vector2(-4,15),3,Ink);
                    break;
            }
        }
    }
}
