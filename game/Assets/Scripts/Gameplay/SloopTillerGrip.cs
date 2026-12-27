using System;
using UnityEngine;

namespace Whalebone.Gameplay
{
    /// <summary>只调整船长外观的重心和左臂，玩家根仍在舵位。右手留给既有火把和物品挂点。</summary>
    internal sealed class SloopTillerGrip
    {
        private readonly Transform model, tiller, shoulder, elbow, wrist, index, thumb, head;
        private readonly Transform[] bones;
        private readonly Quaternion[] before;
        private Vector3 position;
        private bool held;

        internal SloopTillerGrip(Transform visual, Transform handle, Transform[] rig)
        {
            model = visual;
            tiller = handle;
            Transform Find(string name) => Array.Find(rig, t => t.name == name ||
                t.name.EndsWith(":" + name, StringComparison.Ordinal));
            shoulder = Find("LeftArm");
            elbow = Find("LeftForeArm");
            wrist = Find("LeftHand");
            index = Find("LeftHandIndex1");
            thumb = Find("LeftHandThumb1");
            head = Find("Head");
            bones = new[] { visual, head, shoulder, elbow, wrist, index, thumb, Find("LeftHandIndex2"),
                Find("LeftHandIndex3"), Find("LeftHandThumb2"), Find("LeftHandThumb3") };
            if (Array.Exists(bones, t => !t)) { bones = null; return; }
            before = new Quaternion[bones.Length];
        }

        internal void Restore()
        {
            if (!held) return;
            model.localPosition = position;
            for (int i = 0; i < bones.Length; i++) bones[i].localRotation = before[i];
            held = false;
        }

        internal void Apply()
        {
            if (held || bones == null || !tiller) return;
            position = model.localPosition;
            for (int i = 0; i < bones.Length; i++) before[i] = bones[i].localRotation;
            held = true;
            var actor = model.parent;
            Vector3 up = actor.up;
            Vector3 aim = tiller.TransformPoint(1.358f, .229f, 0) + up * .041f;
            var relative = actor.InverseTransformPoint(aim);
            model.localPosition = position + new Vector3(relative.x + .155f, 0, relative.z + .242f);
            model.localRotation = Quaternion.Euler(0, -61, 0);
            head.rotation = Quaternion.AngleAxis(37, up) * head.rotation;

            // 按真实上臂、前臂和掌根长度求解，左肘向艉外张。停舵时先还原再求值原动作。
            var palm = Vector3.Lerp(index.position, thumb.position, .35f) - wrist.position;
            var span = aim - shoulder.position;
            var axis = span.normalized;
            float a = Vector3.Distance(shoulder.position, elbow.position);
            float b = Vector3.Distance(elbow.position, wrist.position);
            float d = Mathf.Clamp(span.magnitude - palm.magnitude, Mathf.Abs(a - b) + .001f, a + b - .001f);
            float along = (a*a - b*b + d*d) / (2*d);
            var outward = Vector3.ProjectOnPlane(-actor.forward - .3f * actor.right, axis).normalized;
            var arm = axis * along + outward * Mathf.Sqrt(Mathf.Max(0, a*a - along*along));
            var hand = Quaternion.FromToRotation(palm, axis) * wrist.rotation;
            shoulder.rotation = Quaternion.FromToRotation(elbow.position - shoulder.position, arm) * shoulder.rotation;
            elbow.rotation = Quaternion.FromToRotation(wrist.position - elbow.position, axis*d - arm) * elbow.rotation;
            wrist.rotation = hand;
            var across = Vector3.Cross(up, tiller.right).normalized;
            Point(index, bones[7], across - up * .58f);
            Point(bones[7], bones[8], -up);
            Point(thumb, bones[9], -across - up * .71f);
            Point(bones[9], bones[10], -up);
        }

        private static void Point(Transform joint, Transform tip, Vector3 aim)
        {
            var current = tip.position - joint.position;
            if (current.sqrMagnitude > .000001f)
                joint.rotation = Quaternion.FromToRotation(current, aim) * joint.rotation;
        }
    }
}
