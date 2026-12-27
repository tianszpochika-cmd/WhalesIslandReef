using System;
using UnityEngine;

namespace Whalebone.Gameplay
{
    /// <summary>仅调整已求值的船长蒙皮，探地、碰撞、步速与存档仍使用 HarborWalker 的原始根。</summary>
    internal sealed class CaptainFooting
    {
        private readonly Transform actor, hips, spine;
        private readonly Collider[] support;
        private readonly RaycastHit[] hits = new RaycastHit[12];
        private readonly Transform[] joints;
        private readonly Quaternion[] animated;
        private readonly BoxCollider[] treads;
        private bool applied;
        private Vector3 animatedHips;

        internal CaptainFooting(Transform root, Transform[] rig, Collider[] walkable)
        {
            actor = root;
            support = walkable;
            Transform Bone(string name) => Array.Find(rig, bone => bone.name == name);
            hips = Bone("Hips");
            spine = Bone("Spine");
            joints = new[] { hips, spine, Bone("LeftUpLeg"), Bone("LeftLeg"), Bone("LeftFoot"),
                Bone("LeftToeBase"), Bone("RightUpLeg"), Bone("RightLeg"), Bone("RightFoot"), Bone("RightToeBase") };
            if (Array.Exists(joints, joint => !joint)) { joints = null; return; }
            animated = new Quaternion[joints.Length];
            var steps = Array.FindAll(walkable ?? Array.Empty<Collider>(), c => c is BoxCollider && c &&
                c.transform.parent && c.transform.parent.name == "Walkable" && c.name.StartsWith("Step", StringComparison.Ordinal));
            treads = Array.ConvertAll(steps, c => (BoxCollider)c);
        }

        internal void Restore()
        {
            if (!applied) return;
            hips.localPosition = animatedHips;
            for (int i = 0; i < joints.Length; i++) joints[i].localRotation = animated[i];
            applied = false;
        }

        internal void Apply(float idle)
        {
            if (joints == null) return;
            for (int i = 0; i < joints.Length; i++) animated[i] = joints[i].localRotation;
            applied = true;
            animatedHips = hips.localPosition;
            // 通用待机双脚同时向右约 58°。以髋部为轴换回船长面向，保留上身和手部朝向。
            var chest = spine.rotation;
            hips.rotation = Quaternion.AngleAxis(-56f * idle, actor.up) * hips.rotation;
            spine.rotation = chest;
            if (treads.Length != 4) return;
            BoxCollider low = null, high = null;
            float distance = float.PositiveInfinity;
            foreach (var tread in treads)
            {
                if (!tread || !tread.enabled || !tread.gameObject.activeInHierarchy) continue;
                distance = Mathf.Min(distance, Vector3.Distance(actor.position, tread.ClosestPoint(actor.position)));
                if (!low || tread.transform.position.y < low.transform.position.y) low=tread;
                if (!high || tread.transform.position.y > high.transform.position.y) high=tread;
            }
            if (distance >= .94f || !low || !high || low == high) return;
            var span = Vector3.ProjectOnPlane(high.transform.position-low.transform.position,Vector3.up);
            var forward = span.normalized;
            float pitch = span.magnitude / (treads.Length - 1);
            if (low.transform.parent != high.transform.parent || pitch < .30f || pitch > .36f) return;
            float facing = Vector3.Dot(actor.forward, forward);
            float weight = Mathf.Clamp01((.94f-distance)/.37f) * Mathf.Clamp01((Mathf.Abs(facing)-.55f)/.30f);
            if (weight <= 0) return;
            var direction = forward * Mathf.Sign(facing);
            float station = Vector3.Dot(actor.position-low.transform.position,forward) / pitch;
            // 以现有踏板作交替落脚点，同一只脚每跨两级回到支撑期。相位只读当前站位。
            Vector3 Goal(int side, int first)
            {
                int step = 2 * Mathf.FloorToInt((station-side)*.5f) + side;
                float t = Mathf.Clamp01((station-step-.52f)/.96f);
                Vector3 start = actor.position + forward * ((step-station)*pitch) +
                    Vector3.Cross(Vector3.up,direction) * ((2*side-1)*.105f);
                Vector3 end = start + 2*pitch*forward;
                float a = Ground(start), b = Ground(end);
                // 先抬脚再越棱，反向下楼沿同一路径先过棱再落脚。
                Vector3 point = Vector3.Lerp(start,end,Mathf.SmoothStep(0,1,(t-.255f)/.745f));
                point.y = Mathf.Lerp(a,b,Mathf.SmoothStep(0,1,t/.65f)) + .072f + .10f*Mathf.Sin(t*Mathf.PI);
                if (idle > .01f)
                {
                    // 半途停步不能把摆动腿留在空中。两脚都移到脚下台阶。
                    var rest = start + (Mathf.Round(station)-step)*pitch*forward;
                    rest.y = Ground(rest) + .072f;
                    float blend = Mathf.Clamp01((idle-.01f)/.98f);
                    bool rising = rest.y > point.y;
                    float vertical = Mathf.SmoothStep(0,1,2*blend-(rising?0:1));
                    float horizontal = Mathf.SmoothStep(0,1,2*blend-(rising?1:0));
                    float level = Mathf.Lerp(point.y,rest.y,vertical);
                    point = Vector3.Lerp(point,rest,horizontal);
                    point.y = level;
                }
                // 靴长约 31 厘米。两端分别查地，避免脚踝越过棱边时鞋头或后跟仍卡在前一级。
                float rim = Mathf.Max(Ground(point+direction*.157f),Ground(point-direction*.157f));
                point.y = Mathf.Max(point.y,rim+.072f);
                return Vector3.Lerp(joints[first+2].position,point-direction*.073f,weight);
            }
            Vector3 left=Goal(0,2), right=Goal(1,6);
            // 人物碰撞中心仍在脚下那级。骨盆沿台阶坡度平移，支撑腿保留少量弯曲。
            float Reach(int first, Vector3 target)
            {
                var top = joints[first].position;
                var knee = joints[first+1].position;
                float length = Vector3.Distance(top,knee) + Vector3.Distance(knee,joints[first+2].position) - .004f;
                float h2 = Vector3.ProjectOnPlane(target-top,Vector3.up).sqrMagnitude;
                return target.y + Mathf.Sqrt(Mathf.Max(0,length*length-h2)) - top.y;
            }
            float line = low.bounds.max.y + Mathf.Clamp(station,-1,treads.Length) *
                (high.bounds.max.y-low.bounds.max.y) / (treads.Length-1);
            float slope = Mathf.Clamp(line - actor.position.y,-.10f,.10f) * weight;
            hips.position += Vector3.up * Mathf.Clamp(Mathf.Min(Reach(2,left), Reach(6,right)), -.24f, slope);
            Quaternion alignment = Quaternion.LookRotation(direction, Vector3.up);
            void Leg(int first, Vector3 point)
            {
                var foot = joints[first+2];
                var toe = joints[first+3];
                var toeRotation = toe.rotation;
                Solve(joints[first],joints[first+1],foot,point);
                foot.rotation=Quaternion.Slerp(foot.rotation,alignment*Quaternion.Euler(-67f,0,180),weight);
                toe.rotation=Quaternion.Slerp(toeRotation,alignment*Quaternion.Euler(-90f,0,180),weight);
            }
            Leg(2,left);
            Leg(6,right);
        }

        private float Ground(Vector3 p)
        {
            const float high = .86f;
            int count = Physics.RaycastNonAlloc(p + Vector3.up*high, Vector3.down, hits,
                2*high, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            float y = float.NegativeInfinity;
            for (int i = 0; i < count; i++)
                if (Array.IndexOf(support, hits[i].collider) >= 0) y = Mathf.Max(y,hits[i].point.y);
            return float.IsNegativeInfinity(y) ? p.y : y;
        }

        // 两骨解析解，保持腿段长度、原膝盖弯曲方向和原鞋底世界朝向。
        private static void Solve(Transform thigh, Transform knee, Transform ankle, Vector3 target)
        {
            var rotation = ankle.rotation;
            var from = ankle.position - thigh.position;
            var axis = (target - thigh.position).normalized;
            float a = Vector3.Distance(thigh.position, knee.position);
            float b = Vector3.Distance(knee.position, ankle.position);
            float d = Mathf.Clamp(Vector3.Distance(target, thigh.position), Mathf.Abs(a-b)+.01f, a+b-.001f);
            float along = (a*a - b*b + d*d) / (2*d);
            var bend = Vector3.ProjectOnPlane(knee.position - thigh.position, from).normalized;
            if (bend.sqrMagnitude < .5f || axis.sqrMagnitude < .5f) return;
            bend = Quaternion.FromToRotation(from, axis) * bend;
            var leg = axis * along + bend * Mathf.Sqrt(Mathf.Max(0, a*a - along*along));
            thigh.rotation = Quaternion.FromToRotation(knee.position - thigh.position, leg) * thigh.rotation;
            knee.rotation = Quaternion.FromToRotation(ankle.position - knee.position, axis*d-leg) * knee.rotation;
            ankle.rotation = rotation;
        }
    }
}
