using System;
using UnityEngine;
using Whalebone.Systems.Ecology;

namespace Whalebone.Gameplay
{
    /// <summary>按 Track 复用已有模型，只读 AnimalPose。地面高度和法线由场景的真实支撑面给出。</summary>
    public sealed class LittoralDisplay
    {
        private const int Count = 12;
        private readonly Transform root;
        private readonly AnimalKind kind;
        private readonly float sourceLength;
        private readonly Vector3 basisScale;
        private readonly SkinnedMeshRenderer skin;
        private readonly int[] stroke = new int[Count];
        private readonly int[] crawl;
        private readonly int rest, alert, foldedGround;
        private int a = -1, b = -1, c = -1;

        public LittoralDisplay(Transform instance, AnimalKind species)
        {
            if (!instance) throw new ArgumentNullException(nameof(instance));
            kind = species;
            sourceLength = kind switch
            {
                AnimalKind.GreenTurtle => 1,
                AnimalKind.Manta => 2.8f,
                AnimalKind.Macaw => .73f,
                AnimalKind.Iguana => 1.1f,
                AnimalKind.HermitCrab => .09f,
                _ => throw new ArgumentOutOfRangeException(nameof(species))
            };
            root = instance;
            basisScale = instance.localScale;
            skin = instance.GetComponentInChildren<SkinnedMeshRenderer>(true);
            if (!skin || !skin.sharedMesh) throw new ArgumentException("岸边动物缺少形态网格");
            var mesh = skin.sharedMesh;
            int Channel(string name)
            {
                int i = mesh.GetBlendShapeIndex(name);
                if (i < 0) throw new ArgumentException("动作未绑定 " + name);
                skin.SetBlendShapeWeight(i, 0);
                return i;
            }
            for (int i = 0; i < Count; i++) stroke[i] = Channel("Stroke" + i.ToString("00"));
            rest = Channel("Rest");
            alert = kind == AnimalKind.Iguana ? Channel("Alert") : rest;
            foldedGround = kind == AnimalKind.Macaw ? Channel("FoldedGround") : rest;
            if (kind == AnimalKind.GreenTurtle)
            {
                crawl = new int[6];
                for (int i = 0; i < crawl.Length; i++) crawl[i] = Channel("Crawl" + i.ToString("00"));
            }
            var bounds = mesh.bounds;
            bounds.Expand(Vector3.one * (.07f * sourceLength));
            skin.localBounds = bounds;
        }

        /// <summary>Ground 缺实际地面时返回 false，调用方隐藏该实例。停栖鸟类传入 groundY 时落地，否则按枝面和生态高度呈现。</summary>
        public bool Render(in AnimalPose pose, long tick, float? groundY = null, Vector3 groundNormal = default)
        {
            if (pose.Kind != kind) throw new ArgumentException("物种和模型不匹配", nameof(pose));
            bool onLand = kind == AnimalKind.Macaw && pose.Action == AnimalAction.Perch && groundY.HasValue;
            bool grounded = pose.Medium == AnimalMedium.Ground || onLand;
            float? y = grounded ? groundY : (float?)pose.Y;
            if (!y.HasValue || float.IsNaN(y.Value) || float.IsInfinity(y.Value)) return false;
            var heading = Quaternion.Euler(0, (float)pose.Heading, 0);
            Quaternion attitude = heading * Quaternion.Euler(-(float)pose.Pitch, 0, 0);
            if (grounded && groundNormal.sqrMagnitude > .01f)
            {
                var up = groundNormal.normalized;
                var forward = Vector3.ProjectOnPlane(heading * Vector3.forward, up);
                if (up.y <= 0 || forward.sqrMagnitude < .0001f) return false;
                attitude = Quaternion.LookRotation(forward, up);
            }
            root.SetPositionAndRotation(new Vector3((float)pose.X, y.Value, (float)pose.Z), attitude);
            root.localScale = basisScale * ((float)pose.Length / sourceLength);
            SetMotion(pose.Action, onLand ? AnimalMedium.Ground : pose.Medium, tick, pose.Track, pose.StrokePhase);
            return true;
        }

        /// <summary>地面和飞行动物没有水中划动相位，仅按已有整数时钟定位步态，不自建时钟。</summary>
        public void SetMotion(AnimalAction action, AnimalMedium medium, long tick, int track, double phase)
        {
            if (tick < 0 || track < 0 || !(phase >= 0 && phase < 1))
                throw new ArgumentException("无效的动物姿态时刻");
            double Cycle(int period) => (tick % period + (long)track * 7) % period / (double)period;
            if (a >= 0) skin.SetBlendShapeWeight(a, 0);
            if (b >= 0) skin.SetBlendShapeWeight(b, 0);
            if (c >= 0) skin.SetBlendShapeWeight(c, 0);
            a = b = c = -1;
            bool flee = action == AnimalAction.Flee;
            if (action == AnimalAction.Perch || action == AnimalAction.Bask ||
                action == AnimalAction.Shelter || action == AnimalAction.Alert)
            {
                a = action == AnimalAction.Alert ? alert :
                    action == AnimalAction.Perch && medium == AnimalMedium.Ground ? foldedGround : rest;
                skin.SetBlendShapeWeight(a, 100);
                return;
            }
            var sequence = stroke;
            if (kind == AnimalKind.GreenTurtle && medium == AnimalMedium.Ground)
            {
                phase = Cycle(flee ? 43 : 159);
                sequence = crawl;
            }
            else if (kind == AnimalKind.Macaw) phase = Cycle(flee ? 14 : 17);
            else if (kind == AnimalKind.Iguana) phase = Cycle(flee ? 20 : 46);
            else if (kind == AnimalKind.HermitCrab) phase = Cycle(flee ? 20 : 31);
            var f = phase * sequence.Length;
            int frame = (int)f;
            float weight = kind == AnimalKind.Manta && action == AnimalAction.Leap ? 35 : 100;
            float blend = (float)(f - frame) * weight;
            a = sequence[frame];
            b = sequence[(frame + 1) % sequence.Length];
            c = rest;
            skin.SetBlendShapeWeight(a, weight - blend);
            skin.SetBlendShapeWeight(b, blend);
            skin.SetBlendShapeWeight(c, 100 - weight);
        }
    }
}
