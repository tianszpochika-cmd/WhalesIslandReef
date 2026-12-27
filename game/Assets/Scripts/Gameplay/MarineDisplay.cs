using System;
using UnityEngine;
using Whalebone.Systems.Ecology;

namespace Whalebone.Gameplay
{
    /// <summary>已有动物实例的只读姿态适配。用 AnimalPose.Track 复用实例，进出活动区由调用方管理。</summary>
    public sealed class MarineDisplay
    {
        private const int Frames = 12;
        private readonly Transform root;
        private readonly AnimalKind kind;
        private readonly float sourceLength;
        private readonly SkinnedMeshRenderer skin;
        private readonly Vector3 basisScale;
        private readonly int[] channels = new int[Frames];
        private int last = -1;

        public MarineDisplay(Transform instance, AnimalKind species)
        {
            if (!instance) throw new ArgumentNullException(nameof(instance));
            kind = species;
            sourceLength = kind switch
            {
                AnimalKind.Humpback => 11f,
                AnimalKind.Bottlenose => 2.5f,
                AnimalKind.ReefShark => 2.4f,
                _ => throw new ArgumentOutOfRangeException(nameof(species))
            };
            root = instance;
            basisScale = instance.localScale;
            skin = instance.GetComponentInChildren<SkinnedMeshRenderer>(true);
            if (!skin || !skin.sharedMesh) throw new ArgumentException("海洋动物缺少蒙皮网格");
            var mesh = skin.sharedMesh;
            for (int i = 0; i < Frames; i++)
            {
                channels[i] = mesh.GetBlendShapeIndex("Stroke" + i.ToString("00"));
                if (channels[i] < 0) throw new ArgumentException("海洋动物缺少摆尾相位 " + i);
                skin.SetBlendShapeWeight(channels[i], 0);
            }
            // 避免摆尾超出静止模型的剔除范围。模型长轴为 +Z，垂直轴为 +Y。
            var bounds = mesh.bounds;
            bounds.Expand(new Vector3(.13f, .22f, .025f) * sourceLength);
            skin.localBounds = bounds;
        }

        /// <summary>在船体和海面更新后调用。Y 已含相对海面的高度，不再叠加 SurfaceOffset。</summary>
        public void Render(in AnimalPose pose)
        {
            if (pose.Kind != kind || pose.Medium != AnimalMedium.Water || !pose.Y.HasValue)
                throw new ArgumentException("姿态与水生动物模型不匹配");
            root.SetPositionAndRotation(
                new Vector3((float)pose.X, (float)pose.Y.Value, (float)pose.Z),
                Quaternion.Euler(0, (float)pose.Heading, 0) * Quaternion.Euler(-(float)pose.Pitch, 0, 0));
            root.localScale = basisScale * ((float)pose.Length / sourceLength);
            SetStroke(pose.StrokePhase);
        }

        /// <summary>仅供生态时钟相位及离线验收调用。模型本身不累计时间。</summary>
        public void SetStroke(double phase)
        {
            if (!(phase >= 0 && phase < 1)) throw new ArgumentOutOfRangeException(nameof(phase));
            Weights(phase, out int current, out float blend);
            if (last >= 0 && last != current)
            {
                skin.SetBlendShapeWeight(channels[last], 0);
                skin.SetBlendShapeWeight(channels[(last + 1) % Frames], 0);
            }
            skin.SetBlendShapeWeight(channels[current], 100f - blend);
            skin.SetBlendShapeWeight(channels[(current + 1) % Frames], blend);
            last = current;
        }

        internal static void Weights(double phase, out int current, out float blend)
        {
            double frame = phase * Frames;
            current = (int)frame;
            blend = (float)((frame - current) * 100);
        }
    }
}
