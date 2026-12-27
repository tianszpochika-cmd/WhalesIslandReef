using System;
using UnityEngine;
using UnityEngine.Rendering;
using Whalebone.Systems.Navigation;

namespace Whalebone.Gameplay
{
    /// <summary>单独的双尾号旗，升降沿原斜桅，鼓动由船上相对风驱动。</summary>
    internal sealed class RivalSignal : IDisposable
    {
        private const int Columns = 24, Rows = 8;
        private readonly Vector3[] points = new Vector3[(Columns+1)*(Rows+1)];
        private readonly Mesh cloth;
        private readonly Transform hoist;
        private readonly Vector3 top;

        internal RivalSignal(Transform hull, Transform peak, Material material)
        {
            var flag = new GameObject("SignalFlag", typeof(MeshRenderer), typeof(MeshFilter));
            hoist = flag.transform;
            hoist.SetParent(hull,false);
            top = hull.InverseTransformPoint(peak.position) - Vector3.up*.114f;
            cloth = new Mesh { name="Rival colors", hideFlags=HideFlags.DontSave };
            cloth.MarkDynamic();
            flag.GetComponent<MeshFilter>().sharedMesh = cloth;
            var renderer = flag.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            var tex = new Vector2[points.Length];
            var faces = new int[Columns*Rows*6];
            int count = 0;
            for (int i=0;i<=Columns;i++)
            for (int j=0;j<=Rows;j++)
            {
                int a=i*(Rows+1)+j, b=a+Rows+1;
                tex[a] = new Vector2(i/(float)Columns, j/(float)Rows);
                if (i==Columns || j==Rows) continue;
                faces[count++]=a; faces[count++]=b; faces[count++]=a+1;
                faces[count++]=a+1; faces[count++]=b; faces[count++]=b+1;
            }
            cloth.vertices = points;
            cloth.uv = tex;
            cloth.triangles = faces;
        }

        internal void Show(FishingBoat boat, WeatherFrame frame, float down)
        {
            Vector3 breeze = new Vector3((float)(frame.WindEast-boat.VelocityEast),0,
                (float)(frame.WindNorth-boat.VelocityNorth));
            var flow = hoist.parent.InverseTransformDirection(breeze);
            float power = Mathf.Clamp01(flow.magnitude/9.4f);
            flow.y = 0;
            if (flow.sqrMagnitude < .01f) flow = Vector3.left;
            flow.Normalize();
            var cross = Vector3.Cross(Vector3.up,flow);
            float phase = (frame.Tick%200)*(2*Mathf.PI/200);
            // 靠桅升降。接近甲板时旗身折短，避免扫入前帆和甲板水手。
            float drop = 10.68f*down;
            hoist.localPosition = top + new Vector3(drop*(.47f/13.02f),-drop,0);
            float length = (2.17f+.78f*power)*(1-.79f*down);
            for (int i=0;i<=Columns;i++)
            {
                float u = i/(float)Columns;
                float wave = Mathf.Sin(9*u - 5*phase) + .38f*Mathf.Sin(17*u - 9*phase);
                float shift = Mathf.Sin(11*u - 7*phase+.73f);
                for (int j=0;j<=Rows;j++)
                {
                    float v = j/(float)Rows;
                    float tongue = 1-.24f*(1-Mathf.Abs(2*v-1));
                    float x = (.081f+down*.103f) + u*tongue*length;
                    float ripple = u*((.103f+.103f*power)*wave+.04f*v*shift);
                    float y = -v*(1.14f-.149f*u) - u*u*(.129f+.72f*(1-power)) + u*.092f*shift;
                    points[i*(Rows+1)+j] = flow*x + cross*ripple + Vector3.up*y;
                }
            }
            cloth.vertices = points;
            cloth.RecalculateNormals();
            cloth.RecalculateBounds();
        }

        public void Dispose() => HarborRival.Release(cloth);
    }
}
