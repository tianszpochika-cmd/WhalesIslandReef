using System;
using UnityEngine;

namespace Whalebone.Gameplay
{
    /// <summary>小艇乘坐与双桨的纯表现层。只操作临时姿态，不驱动船根、时间、输入或存档。</summary>
    internal sealed class SkiffRowPose
    {
        private readonly Transform boat, hip, hipTarget, spine, head;
        private readonly Transform[] bones;
        private readonly Quaternion[] bind, previous;
        private readonly Side port, starboard;
        private Vector3 priorPosition;
        private bool applied;

        // 角色坐向艇尾，右手在左舷，左手在右舷。
        private sealed class Side
        {
            internal int Sign;
            internal Transform Oar, Pin, Footrest, Thigh, Shin, Boot, Arm, Forearm, Wrist;
            internal readonly Transform[] Finger = new Transform[4], Thumb = new Transform[4];
        }

        private static Transform Child(Transform root, string name)
        {
            var part = root ? root.Find(name) : null;
            if (!part) throw new InvalidOperationException("Missing skiff transform: " + name);
            return part;
        }

        private Transform Bone(string name)
        {
            foreach (var bone in bones)
                if (bone && bone.name == name) return bone;
            throw new InvalidOperationException("Missing rowing bone: " + name);
        }

        private Side Map(int sign)
        {
            string prefix = sign < 0 ? "Right" : "Left";
            string rail = sign < 0 ? "Port" : "Starboard";
            var limb = new Side
            {
                Sign = sign, Oar = Child(boat, rail+"Oar"), Pin = Child(boat, rail+"Pin"),
                Footrest = Child(boat, prefix+"Foot"), Thigh = Bone(prefix+"UpLeg"),
                Shin = Bone(prefix+"Leg"), Boot = Bone(prefix+"Foot"),
                Arm = Bone(prefix+"Arm"), Forearm = Bone(prefix+"ForeArm"), Wrist = Bone(prefix+"Hand")
            };
            for (int i=0;i<4;i++)
            {
                limb.Finger[i] = Bone(prefix+"HandIndex"+(i+1));
                limb.Thumb[i] = Bone(prefix+"HandThumb"+(i+1));
            }
            return limb;
        }

        private SkiffRowPose(Transform model,Transform hull)
        {
            boat = hull;
            var source = Child(model,"Human_Mesh").GetComponent<SkinnedMeshRenderer>();
            if (!source || !source.sharedMesh) throw new InvalidOperationException("Missing captain bind mesh");
            bones = source.bones;
            var inverse = source.sharedMesh.bindposes;
            if (bones.Length != 41 || inverse.Length != bones.Length)
                throw new InvalidOperationException("Unexpected captain rig");
            bind = new Quaternion[bones.Length];
            previous = new Quaternion[bones.Length];
            for (int i=0;i<bones.Length;i++)
            {
                if (!bones[i]) throw new InvalidOperationException("Missing bone in captain rig");
                // 原 41 骨绑定姿势朝 −X。基准保留骨长，只把躯干转至艇尾。
                bind[i] = Quaternion.Euler(0,-90,0)*inverse[i].inverse.rotation;
                if (i>0 && Array.IndexOf(bones,bones[i].parent)>=i)
                    throw new InvalidOperationException("Captain rig must be parent-first");
            }
            hip=Bone("Hips");
            spine=Bone("Spine");
            head=Bone("Head");
            port=Map(-1);
            starboard=Map(1);
            hipTarget=Child(boat,"Hip");
        }

        /// <summary>对当前船长和独立小艇建立一次引用。调用方保留原动画图与角色挂接关系。</summary>
        internal static SkiffRowPose Bind(Transform model,Transform boat) => new SkiffRowPose(model,boat);

        private static void SetStowed(Transform oar,int sign)
        {
            oar.localPosition=new Vector3(sign*.307f,.31f,-.396f);
            oar.localRotation=Quaternion.AngleAxis(-sign*90,Vector3.up)*Quaternion.AngleAxis(-90,Vector3.right);
        }

        /// <summary>无人或靠帮时放回两支桨，横向全部收在舷缘内。</summary>
        internal static void Stow(Transform boat)
        {
            SetStowed(Child(boat,"PortOar"),-1);
            SetStowed(Child(boat,"StarboardOar"),1);
        }

        /// <summary>在原动画求值前恢复上一帧的临时覆盖；离艇、停用与销毁前也需恢复。</summary>
        internal void Restore()
        {
            if (!applied) return;
            hip.localPosition=priorPosition;
            for (int i=0;i<bones.Length;i++) bones[i].localRotation=previous[i];
            applied=false;
        }

        private static void Aim(Transform joint,Transform tip,Vector3 axis)
        {
            var current=tip.position-joint.position;
            if (current.sqrMagnitude>1e-9f && axis.sqrMagnitude>1e-9f)
                joint.rotation=Quaternion.FromToRotation(current,axis)*joint.rotation;
        }

        // 解析两骨链。限制到实际长度，避免肘尖、膝尖伸直瞬间翻转。
        private static void Reach(Transform a,Transform b,Transform c,Vector3 target,Vector3 bend)
        {
            float x=Vector3.Distance(a.position,b.position),y=Vector3.Distance(b.position,c.position);
            var path=target-a.position;
            float length=Mathf.Clamp(path.magnitude,Mathf.Abs(x-y)+.0005f,x+y-.0005f);
            var d=path.normalized;
            float along=(length*length+x*x-y*y)/(2*length);
            float lift=Mathf.Sqrt(Mathf.Max(0,x*x-along*along));
            Aim(a,b,d*along+Vector3.ProjectOnPlane(bend,d).normalized*lift);
            Aim(b,c,a.position+length*d-b.position);
        }

        private void Row(Side limb,float cycle,float push,float stroke,bool stowed,float arc)
        {
            int s=limb.Sign;
            var forward=boat.forward;
            var up=boat.up;
            var outward=boat.right*s;
            var sole=limb.Boot.rotation;
            Reach(limb.Thigh,limb.Shin,limb.Boot,limb.Footrest.position,up+.18f*outward);
            limb.Boot.rotation=Quaternion.AngleAxis(12,boat.right)*sole;
            var wrist=limb.Wrist;
            var axis=limb.Oar;
            Vector3 grip,thumbAxis;
            if (stowed)
            {
                SetStowed(axis,s);
                grip=boat.TransformPoint(new Vector3(.195f*s,.41f,-.038f));
                thumbAxis=-outward;
            }
            else
            {
                stroke=Mathf.Clamp(stroke,-1,1);
                float sweep=arc*stroke*cycle;
                float drop=13.4f+5.6f*Mathf.Abs(stroke)*(1+push);
                axis.localPosition=limb.Pin.localPosition;
                axis.localRotation=Quaternion.AngleAxis(-s*sweep,Vector3.up)*Quaternion.AngleAxis(-s*drop,Vector3.forward);
                grip=axis.TransformPoint(new Vector3(-s*.349f,0,0));
                thumbAxis=axis.right*-s;
            }
            var d=Vector3.ProjectOnPlane(-forward-.28f*up,thumbAxis).normalized;
            var palm=Vector3.Cross(d,thumbAxis).normalized*-s;
            float length=Vector3.Distance(wrist.position,limb.Finger[0].position);
            var goal=grip-d*(length+.004f)-palm*.032f;
            Reach(limb.Arm,limb.Forearm,wrist,goal,outward+.86f*forward-.18f*up);
            var was=(limb.Finger[0].position-wrist.position).normalized;
            var across=Vector3.ProjectOnPlane(limb.Thumb[0].position-wrist.position,was).normalized;
            wrist.rotation=Quaternion.LookRotation(d,thumbAxis)*Quaternion.Inverse(Quaternion.LookRotation(was,across))*wrist.rotation;
            Vector3 Curl(float degrees) => d*Mathf.Cos(degrees*Mathf.Deg2Rad)+palm*Mathf.Sin(degrees*Mathf.Deg2Rad);
            var finger=limb.Finger;
            var thumb=limb.Thumb;
            Aim(finger[0],finger[1],Curl(stowed?17:36));
            Aim(finger[1],finger[2],Curl(stowed?31:121));
            Aim(finger[2],finger[3],Curl(stowed?47:158));
            Aim(thumb[0],thumb[1],d*.42f+palm*.68f+thumbAxis*.36f);
            Aim(thumb[1],thumb[2],d*.61f+palm*.69f-thumbAxis*.29f);
            Aim(thumb[2],thumb[3],d*.79f-palm*.12f-thumbAxis*.31f);
        }

        /// <summary>基础 Idle 求值后调用。相位为弧度，左右舷分别取 −1 至 1，负值为倒划。</summary>
        internal void Apply(float phaseRadians,float leftStroke,float rightStroke,bool stowed)
            => Apply(phaseRadians,leftStroke,rightStroke,stowed,stowed);

        /// <summary>以艇自身舷侧为准。贴靠的一侧收在内侧支座，对舷只在具备横向净空时作短划。</summary>
        internal void Apply(float phaseRadians,float leftStroke,float rightStroke,bool stowPort,bool stowStarboard)
        {
            if (applied) Restore();
            priorPosition=hip.localPosition;
            for (int i=0;i<bones.Length;i++) previous[i]=bones[i].localRotation;
            applied=true;
            var orientation=boat.rotation;
            hip.position=hipTarget.position;
            for (int i=0;i<bones.Length;i++) bones[i].rotation=orientation*bind[i];
            hip.rotation=Quaternion.AngleAxis(-12,boat.right)*hip.rotation;
            float cycle=Mathf.Cos(phaseRadians),push=Mathf.Sin(phaseRadians);
            // 小摆角缩短桨叶沿前后方向的行程，横向净空仍须按完整桨长检查。
            leftStroke=stowPort ? 0 : Mathf.Clamp(leftStroke,-1,1);
            rightStroke=stowStarboard ? 0 : Mathf.Clamp(rightStroke,-1,1);
            bool single=stowPort!=stowStarboard;
            float arc=single?12:20;
            float reach=(single?.62f:.5f)*(leftStroke+rightStroke)*cycle;
            var tilt=Quaternion.AngleAxis(6-10*reach,boat.right);
            spine.rotation=tilt*spine.rotation;
            head.rotation=Quaternion.AngleAxis(1+7*reach,boat.right)*head.rotation;
            Row(port,cycle,push,leftStroke,stowPort,arc);
            Row(starboard,cycle,push,rightStroke,stowStarboard,arc);
        }
    }
}
