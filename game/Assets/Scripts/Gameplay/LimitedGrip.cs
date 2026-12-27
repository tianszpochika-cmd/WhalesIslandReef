using System;
using UnityEngine;

namespace Whalebone.Gameplay
{
    /// <summary>可逆的右手持杆叠加试验。在求值原动作前调用 Restore，求完原动作后每帧至多调用一次 Apply。</summary>
    internal sealed class LimitedGrip
    {
        readonly Transform forearm,wrist;
        readonly Transform[] fingers,thumb;
        readonly Quaternion[] saved=new Quaternion[8];
        bool applied;
        internal Vector3 Handle { get; private set; }
        internal Vector3 Axis { get; private set; }
        internal float WristTurn { get; private set; }
        internal float Twist { get; private set; }
        internal float Mismatch { get; private set; }

        private LimitedGrip(Transform forearm, Transform wrist, Transform[] fingers, Transform[] thumb)
        {
            this.forearm = forearm;
            this.wrist = wrist;
            this.fingers = fingers;
            this.thumb = thumb;
        }

        internal static LimitedGrip Bind(Transform[] bones)
        {
            var ends = new Transform[4];
            var thumbs = new Transform[4];
            Transform Find(string label) => Array.Find(bones,b => b.name == label ||
                b.name.EndsWith(":"+label,StringComparison.Ordinal));
            var arm = Find("RightForeArm");
            var palm = Find("RightHand");
            if (!arm || !palm || !palm.IsChildOf(arm)) return null;
            for (int i=0; i<4; ++i)
            {
                ends[i] = Find("RightHandIndex"+(i+1));
                thumbs[i] = Find("RightHandThumb"+(i+1));
                if (!ends[i] || !thumbs[i] || !ends[i].IsChildOf(i==0 ? palm : ends[i-1]) ||
                    !thumbs[i].IsChildOf(i==0 ? palm : thumbs[i-1])) return null;
            }
            return new LimitedGrip(arm,palm,ends,thumbs);
        }

        static void Direct(Transform bone,Transform tip,Vector3 aim,float blend)
        {
            var v=tip.position-bone.position;
            if(v.sqrMagnitude<1e-8f || aim.sqrMagnitude<1e-8f)return;
            bone.rotation=Quaternion.Slerp(Quaternion.identity,Quaternion.FromToRotation(v,aim),blend)*bone.rotation;
        }

        /// <summary>preferred 使用世界空间持杆轴，right 为玩家右方。返回 false 时应回退到原挂点。</summary>
        internal bool Apply(Vector3 preferred,Vector3 right,float blend=1)
        {
            if(applied || blend<=0 || preferred.sqrMagnitude<1e-6f) return false;
            blend=Mathf.Clamp01(blend);
            preferred=preferred.normalized;
            var initial=(fingers[0].position-wrist.position).normalized;
            var across=Vector3.ProjectOnPlane(thumb[0].position-wrist.position,initial).normalized;
            var line=(wrist.position-forearm.position).normalized;
            var projected=Vector3.ProjectOnPlane(initial,preferred).normalized;
            var outward=Vector3.ProjectOnPlane(right,preferred).normalized;
            if(across.sqrMagnitude<.5f || projected.sqrMagnitude<.5f || line.sqrMagnitude<.5f || outward.sqrMagnitude<.5f)
                return false;
            saved[6]=wrist.localRotation;
            saved[7]=forearm.localRotation;
            for(int i=0;i<3;i++)
            {
                saved[i]=fingers[i].localRotation;
                saved[i+3]=thumb[i].localRotation;
            }
            applied=true;
            // 先分离前臂轴向旋转，限制在 56°。手腕仅承担剩余旋转中的至多 50°。
            var target=Vector3.Slerp(projected,outward,.15f).normalized;
            var q=Quaternion.LookRotation(target,preferred)*Quaternion.Inverse(Quaternion.LookRotation(initial,across));
            float sign=q.w<0 ? -1:1;
            float radians=2*Mathf.Atan2(sign*Vector3.Dot(new Vector3(q.x,q.y,q.z),line),Mathf.Abs(q.w));
            float degrees=Mathf.Clamp(radians*Mathf.Rad2Deg*.88f,-56,56)*blend;
            var twist=Quaternion.AngleAxis(degrees,line);
            var remainder=q*Quaternion.Inverse(twist);
            var limited=Quaternion.RotateTowards(Quaternion.identity,remainder,50);
            var swing=Quaternion.Slerp(Quaternion.identity,limited,blend);
            var turn=swing*twist;
            var armOrigin=wrist.rotation;
            forearm.rotation=twist*forearm.rotation;
            wrist.rotation=turn*armOrigin;
            WristTurn=Quaternion.Angle(wrist.localRotation,saved[6]);
            Twist=Quaternion.Angle(forearm.localRotation,saved[7]);
            var d=turn*initial;
            var e=turn*across;
            var n=Vector3.Cross(d,e).normalized;
            // 只让杆偏离首选轴最多 23°，焰头在外部保持 Quaternion.identity。
            var inclined=Vector3.RotateTowards(preferred,e,23*Mathf.Deg2Rad,0);
            Axis=Vector3.RotateTowards(Vector3.up,inclined,60*Mathf.Deg2Rad,0).normalized;
            Handle=fingers[0].position+.004f*d+.037f*n;
            Mismatch=Vector3.Angle(Axis,e);
            Vector3 Curl(float degree)=>d*Mathf.Cos(degree*Mathf.Deg2Rad)+n*Mathf.Sin(degree*Mathf.Deg2Rad);
            Direct(fingers[0],fingers[1],Curl(36),blend);
            Direct(fingers[1],fingers[2],Curl(117),blend);
            Direct(fingers[2],fingers[3],Curl(157),blend);
            Direct(thumb[0],thumb[1],d*.21f+n*.67f+e*.32f,blend);
            Direct(thumb[1],thumb[2],d*.5f+n*.73f-e*.29f,blend);
            Direct(thumb[2],thumb[3],d*.82f-n*.12f-e*.31f,blend);
            return true;
        }

        /// <summary>退出持杆、切模、停用或下一次动作求值前先还原，避免把姿态写回基础状态。</summary>
        internal void Restore()
        {
            if(!applied)return;
            forearm.localRotation=saved[7];
            wrist.localRotation=saved[6];
            for(int i=0;i<3;i++)
            {
                fingers[i].localRotation=saved[i];
                thumb[i].localRotation=saved[i+3];
            }
            applied=false;
        }
    }
}
