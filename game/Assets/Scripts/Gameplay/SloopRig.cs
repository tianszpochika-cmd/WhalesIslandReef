using System;
using UnityEngine;

namespace Whalebone.Gameplay
{
    /// <summary>把现有船体根换装为单桅纵帆船。只显示已裁决的帆和舵，船体、跳板和泊位仍归航行控制器。</summary>
    internal sealed class SloopRig
    {
        private static readonly string[] FishingNodes =
        {
            "FishingRig", "DeckPlanking", "MastSupport", "WalkableDeck", "ForeDeck", "Tiller", "Helm", "Boarding"
        };

        // 优先从船尾和中部两侧安排老水手与新雇员，避免依次占满登船一侧。
        private static readonly int[] CrewOrder = { 1, 7, 10, 4, 6, 12, 3, 9, 5, 11, 2, 8 };
        private readonly Transform[] stations = new Transform[CrewOrder.Length];
        private readonly Transform main, rudder, tiller;
        private readonly Channels canvas, headsail, lines;
        private readonly Vector3 mainOrigin;
        private const float HalfSweep = .375f * .5f;
        private static readonly Vector3 Mast = new Vector3(-.47f, 13.02f, 0).normalized;
        private static readonly Vector3 Pivot = new Vector3(1.65f - .47f * 2.35f / 13.02f, 3.55f, 0);
        private readonly Quaternion mainZero, rudderZero, tillerZero;

        // FBX 的形态键分别表示折帆、帆桁圆弧和索具连接端的运动基。所有索具仍使用船用图集。
        private sealed class Channels
        {
            private readonly SkinnedMeshRenderer renderer;
            private readonly int[] ids;

            internal Channels(Transform part, params string[] keys)
            {
                renderer = part.GetComponent<SkinnedMeshRenderer>();
                if (!renderer || !renderer.sharedMesh)
                    throw new InvalidOperationException("缺少活动帆具 " + part.name);
                ids = new int[keys.Length];
                for (int i = 0; i < keys.Length; i++)
                {
                    ids[i] = renderer.sharedMesh.GetBlendShapeIndex(keys[i]);
                    if (ids[i] < 0) throw new InvalidOperationException(part.name + " 缺少 " + keys[i]);
                }
                var bounds = renderer.sharedMesh.bounds;
                bounds.Expand(Vector3.one * .42f);
                renderer.localBounds = bounds;
            }

            internal void Set(int index, float value) => renderer.SetBlendShapeWeight(ids[index], value * 100);
        }
        internal Transform Helm { get; }
        internal Transform Tiller => tiller;
        internal Transform Gate { get; }
        internal Collider[] Deck { get; }
        internal int CrewLimit => stations.Length;
        internal Transform Station(int number) => stations[number];

        private static Transform Required(Transform parent, string path)
        {
            var item = parent.Find(path);
            if (!item) throw new InvalidOperationException("纵帆船预制体缺少 " + path);
            return item;
        }

        internal SloopRig(Transform rig,bool visualOnly=false)
        {
            var anchors = Required(rig, "Anchors");
            Helm = Required(anchors, "Helm");
            Gate = Required(anchors, "GateStarboard");
            for (int i = 0; i < stations.Length; i++)
                stations[i] = Required(anchors, "Crew" + CrewOrder[i].ToString("00"));
            var visual = Required(rig, "Visual");
            main = Required(visual, "Main");
            canvas = new Channels(main, "Reef", "Arc");
            headsail = new Channels(Required(visual, "Jib"), "Furl", "Trim");
            lines = new Channels(Required(visual, "Rig"), "Reef", "Arc", "Sin", "Versine",
                "ReefSin", "ReefVersine", "ArcSin", "ArcVersine", "Furl", "Trim");
            rudder = Required(visual, "Rudder");
            tiller = Required(visual, "Tiller");
            mainZero = main.localRotation;
            mainOrigin = main.localPosition;
            tillerZero = tiller.localRotation;
            rudderZero = rudder.localRotation;
            if (visualOnly) { Deck=Array.Empty<Collider>(); return; }
            Deck = Required(rig, "Walkable").GetComponentsInChildren<Collider>(true);
            if (Deck.Length == 0 || Array.Exists(Deck, c => !c.enabled || c.isTrigger))
                throw new InvalidOperationException("纵帆船没有有效甲板");
        }

        internal static SloopRig Attach(Transform ship, GameObject prefab, HarborWalker captain)
        {
            if (!ship || !prefab || !captain) throw new ArgumentException("缺少纵帆船、船体根或船长");
            if (ship.Find("SloopRig")) throw new InvalidOperationException("纵帆船已安装");
            var rig = UnityEngine.Object.Instantiate(prefab, ship, false);
            rig.name = "SloopRig";
            rig.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            try
            {
                var result = new SloopRig(rig.transform);
                captain.InstallSloop(ship, result);
                foreach (var name in FishingNodes)
                {
                    var old = ship.Find(name);
                    if (old) old.gameObject.SetActive(false);
                }
                rig.SetActive(true);
                return result;
            }
            catch
            {
                rig.SetActive(false);
                if (Application.isPlaying) UnityEngine.Object.Destroy(rig);
                else UnityEngine.Object.DestroyImmediate(rig);
                throw;
            }
        }

        internal void Apply(double sail, double trim, double rudder)
        {
            float area = Mathf.Clamp01((float)sail);
            float angle = Mathf.Clamp((float)trim, 0, 54f) * area;
            float helm = Mathf.Clamp((float)rudder, -1, 1);
            var yaw = Quaternion.AngleAxis(angle, Mast);
            main.localPosition = Pivot + yaw * (mainOrigin - Pivot);
            main.localRotation = yaw * mainZero;
            float pitch = (1 - 2 * area) * HalfSweep;
            float reef = .5f * (1 + Mathf.Sin(pitch) / Mathf.Sin(HalfSweep));
            float arc = (Mathf.Cos(pitch) - Mathf.Cos(HalfSweep)) / (1 - Mathf.Cos(HalfSweep));
            float s = Mathf.Sin(angle * Mathf.Deg2Rad);
            float v = 1 - Mathf.Cos(angle * Mathf.Deg2Rad);
            float sheet = s * area;
            canvas.Set(0, reef);
            canvas.Set(1, arc);
            // 完全叠到同一支索会让前帆两面的边条压成零面积。保留少量卷帆厚度。
            float furl = Mathf.Min(.985f, reef);
            headsail.Set(0, furl);
            headsail.Set(1, sheet);
            // 每根走索的活动端使用与帆桁同一旋转，固定端权重为零。
            lines.Set(0, reef);
            lines.Set(1, arc);
            lines.Set(2, s);
            lines.Set(3, v);
            lines.Set(4, reef * s);
            lines.Set(5, reef * v);
            lines.Set(6, arc * s);
            lines.Set(7, arc * v);
            lines.Set(8, furl);
            lines.Set(9, sheet);
            // 舵柄向前、舵叶向后，二者在同一垂直轴向上转动，末端分别向两舷移动。
            tiller.localRotation = Quaternion.Euler(0, -17f * helm, 0) * tillerZero;
            this.rudder.localRotation = Quaternion.Euler(0, -28f * helm, 0) * rudderZero;
        }
    }
}
