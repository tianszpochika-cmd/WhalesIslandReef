using UnityEngine;
using Whalebone.Systems.Navigation;

namespace Whalebone.Gameplay
{
    /// <summary>只显示既有帆量、表观风和物理时刻。形态键由 export_reef_sail.py 生成。</summary>
    internal sealed class FishingSail
    {
        private readonly SkinnedMeshRenderer cloth;
        private readonly int reef, arc, reverse, sine, cosine;
        // 斜撑两端相差约 31 度，圆弧中点是第二个形态基向量。
        private const float HalfSweep = .545f * .5f;
        private static readonly float HalfChord = Mathf.Sin(HalfSweep);
        private static readonly float Sagitta = 1f - Mathf.Cos(HalfSweep);

        internal FishingSail(Transform root)
        {
            cloth = root.GetComponentInChildren<SkinnedMeshRenderer>();
            if (!cloth || !cloth.sharedMesh) return;
            var mesh = cloth.sharedMesh;
            reef = mesh.GetBlendShapeIndex("Reef");
            arc = mesh.GetBlendShapeIndex("SpritArc");
            reverse = mesh.GetBlendShapeIndex("Backwind");
            sine = mesh.GetBlendShapeIndex("LuffSin");
            cosine = mesh.GetBlendShapeIndex("LuffCos");
            if (reef < 0 || arc < 0 || reverse < 0 || sine < 0 || cosine < 0)
            {
                cloth = null;
                return;
            }
            // 收拢时斜撑的水平投影比展开时长。扩大剔除范围，不增加碰撞体。
            var bounds = mesh.bounds;
            bounds.Expand(new Vector3(1.86f, .20f, .48f));
            cloth.localBounds = bounds;
        }

        internal bool Render(float sail, float across, long tick)
        {
            if (!cloth) return false;
            float angle = (1f - 2f * sail) * HalfSweep;
            float folded = .5f * (1f + Mathf.Sin(angle) / HalfChord);
            float bend = (Mathf.Cos(angle) - Mathf.Cos(HalfSweep)) / Sagitta;
            float fill = Mathf.Clamp(across / 6f, -1f, 1f);
            // 固定帆脚、升帆索与角点。后缘随阵风颤动，暂停和续档按整数帧复现。
            const int period = 3 * WeatherClock.TicksPerSecond;
            float phase = (tick % period) * (Mathf.PI * 8f / period);
            float flutter = (1f - folded) * Mathf.Clamp01(Mathf.Abs(across) / 2f);
            cloth.SetBlendShapeWeight(reef, 100f * folded);
            cloth.SetBlendShapeWeight(arc, 100f * bend);
            cloth.SetBlendShapeWeight(reverse, 50f * (1f - folded) * (1f - fill));
            cloth.SetBlendShapeWeight(sine, 50f * flutter * (1f + Mathf.Sin(phase)));
            cloth.SetBlendShapeWeight(cosine, 50f * flutter * (1f + Mathf.Cos(phase)));
            return true;
        }
    }
}
