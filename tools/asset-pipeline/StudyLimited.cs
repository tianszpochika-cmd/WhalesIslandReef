using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Whalebone.Gameplay;
using Whalebone.Systems.Navigation;
using Object = UnityEngine.Object;
using static ImportCaptain;

/// <summary>船长的静态编辑器回放与火把净空检查。只操作独立克隆，不运行默认游戏逻辑。</summary>
public static class StudyLimited
{
    static readonly string[] Keys={"Hips","Head","LeftHand","RightHand","LeftFoot","RightFoot","LeftToeBase","RightToeBase"};
    static readonly Vector3 Preferred=new Vector3(.66f,1,.4f).normalized;
    static Vector3 Axis=Preferred;

    sealed class Actor
    {
        public readonly GameObject Root;
        public readonly SkinnedMeshRenderer Parent;
        public SkinnedMeshRenderer Skin;
        public readonly Transform[] Bones, Anchors;
        public readonly AnimationPlayableOutput Port;
        public readonly Mesh Bake=new Mesh();
        public int[] Side;
        public bool[] Hand, Wrist;
        public Vector3[] BindVertices;
        public Matrix4x4[] Bind;
        public BoneWeight[] Weights;

        public Actor(Transform source,float lift,PlayableGraph graph,string name)
        {
            Root=Object.Instantiate(source.gameObject);
            Root.name=name;
            Root.transform.SetPositionAndRotation(Vector3.up*lift,Quaternion.identity);
            Skin=Parent=Root.transform.Find("Human_Mesh").GetComponent<SkinnedMeshRenderer>();
            Bones=Skin.bones;
            Anchors=Keys.Select(n=>Bones.Single(b=>b.name==n)).ToArray();
            if (!Root.TryGetComponent<Animator>(out var animator)) animator=Root.AddComponent<Animator>();
            animator.applyRootMotion=false;
            animator.cullingMode=AnimatorCullingMode.AlwaysAnimate;
            Port=AnimationPlayableOutput.Create(graph,name,animator);
            var dye=new MaterialPropertyBlock();
            dye.SetColor("_BaseColor",new Color(.17f,.43f,.5f));
            Skin.SetPropertyBlock(dye,0);
            ReadSkin();
        }

        void ReadSkin()
        {
            var mesh=Skin.sharedMesh;
            Bind=mesh.bindposes;
            Weights=mesh.boneWeights;
            BindVertices=mesh.vertices;
            var labels=Weights.Select(w=>Bones[w.boneIndex0].name).ToArray();
            Side=labels.Select(n=>(n.Contains("Foot")||n.Contains("Toe")) ? (n.StartsWith("Left",StringComparison.Ordinal)?-1:1) : 0).ToArray();
            Hand=labels.Select(n=>n.StartsWith("RightHand",StringComparison.Ordinal)).ToArray();
            Wrist=labels.Select(n=>n=="RightForeArm").ToArray();
            Verify(Side.Contains(1) && Side.Contains(-1) && Hand.Contains(true),"Missing weighted limbs");
        }

        public void Dress()
        {
            var root=new GameObject("CaptainDisplay",typeof(SkinnedMeshRenderer));
            root.transform.SetParent(Parent.transform,false);
            root.layer=Parent.gameObject.layer;
            Skin=root.GetComponent<SkinnedMeshRenderer>();
            Skin.enabled=false;
            Skin.bones=Bones;
            Skin.rootBone=Parent.rootBone;
            Skin.sharedMesh=AssetDatabase.LoadAssetAtPath<Mesh>(MeshPath);
            Skin.sharedMaterials=new[]{"coat","detail"}.Select(s=>AssetDatabase.LoadAssetAtPath<Material>(Mat+s+".mat")).ToArray();
            Skin.quality=Parent.quality;
            Skin.shadowCastingMode=Parent.shadowCastingMode;
            Skin.receiveShadows=Parent.receiveShadows;
            Skin.updateWhenOffscreen=Parent.updateWhenOffscreen;
            Skin.localBounds=new Bounds(Vector3.zero,new Vector3(.06f,.10f,.08f));
            Parent.enabled=false;
            Skin.enabled=true;
            Verify(Skin.sharedMesh.bindposes.SequenceEqual(Bind) && Skin.sharedMesh.subMeshCount==2 &&
                Skin.sharedMaterials.All(m=>m&&m.GetTexture("_BaseMap")),"Binding or material mismatch");
            Verify(!Skin.HasPropertyBlock() && root.transform.localScale==Vector3.one &&
                root.transform.localPosition==Vector3.zero && root.transform.localRotation==Quaternion.identity,"Invalid display child");
            ReadSkin();
        }

        public void Remove()
        {
            Object.DestroyImmediate(Bake);
            Object.DestroyImmediate(Root);
        }
    }

    // 直接调用项目火把网格生成器，不自行仿制火焰，不产生生存状态或播放存档。
    sealed class Torch
    {
        public readonly GameObject Grip;
        public readonly Transform Flame;
        readonly Material material;
        readonly Mesh rod,embers;

        public Torch()
        {
            var kind=typeof(HarborWalker).Assembly.GetType("Whalebone.Gameplay.CampEffects",true);
            var factory=kind.GetMethod("MeshFor",BindingFlags.NonPublic|BindingFlags.Static);
            Verify(factory!=null,"CampEffects.MeshFor missing");
            rod=(Mesh)factory.Invoke(null,new object[]{true});
            embers=(Mesh)factory.Invoke(null,new object[]{false});
            var shader=Resources.Load<Shader>("Effects/CampEmbers");
            Verify(shader,"No existing flame shader");
            material=new Material(shader);
            material.SetVector("_Air",new Vector4(2.1f,.8f,.15f,0));
            Grip=Display("PitchTorch",rod);
            Flame=Display("TorchFlame",embers).transform;
            Flame.SetParent(Grip.transform,false);
            Flame.localPosition=Vector3.up*.43f;
            Flame.localScale=Vector3.one*.46f;
            Grip.SetActive(false);
        }

        GameObject Display(string name,Mesh mesh)
        {
            var go=new GameObject(name,typeof(MeshFilter),typeof(MeshRenderer));
            go.GetComponent<MeshFilter>().sharedMesh=mesh;
            var renderer=go.GetComponent<MeshRenderer>();
            renderer.sharedMaterial=material;
            renderer.shadowCastingMode=ShadowCastingMode.Off;
            renderer.receiveShadows=false;
            Verify(go.GetComponent<Collider>()==null,"Visual must not block movement");
            return go;
        }

        public void Pose(Vector3 anchor)
        {
            Grip.transform.SetPositionAndRotation(anchor,Quaternion.FromToRotation(Vector3.up,Axis));
            Flame.rotation=Quaternion.identity;
            Verify(Vector3.Distance(Flame.position,anchor+.43f*Axis)<.0001f,"Torch axis drift");
        }

        public void Remove()
        {
            Object.DestroyImmediate(Grip);
            Object.DestroyImmediate(material);
            Object.DestroyImmediate(rod);
            Object.DestroyImmediate(embers);
        }
    }

    struct Metrics
    {
        public float Left,Right,Top,Min,Residual,GripDistance,BodyClear,ArmClear,FlameClear;
    }

    static Metrics Sample(Actor a,bool check,ref Bounds bounds,Vector3 grip)
    {
        var m=new Metrics{Left=9,Right=9,Min=9,GripDistance=9,BodyClear=9,ArmClear=9,FlameClear=9};
        a.Skin.BakeMesh(a.Bake,false);
        var points=a.Bake.vertices;
        var tr=a.Skin.transform;
        var toWorld=Matrix4x4.TRS(tr.position,tr.rotation,Vector3.one);
        var toHips=a.Skin.rootBone.worldToLocalMatrix;
        var weights=new Matrix4x4[a.Bones.Length];
        for (int i=0;i<weights.Length;i++) weights[i]=a.Bones[i].localToWorldMatrix*a.Bind[i];
        for (int i=0;i<points.Length;i++)
        {
            var p=toWorld.MultiplyPoint3x4(points[i]);
            m.Min=Mathf.Min(m.Min,p.y);
            m.Top=Mathf.Max(m.Top,p.y);
            if(a.Side[i]<0) m.Left=Mathf.Min(m.Left,p.y);
            if(a.Side[i]>0) m.Right=Mathf.Min(m.Right,p.y);
            if (!check) continue;
            var w=a.Weights[i];
            var v=a.BindVertices[i];
            var reference=w.weight0*weights[w.boneIndex0].MultiplyPoint3x4(v)+
                w.weight1*weights[w.boneIndex1].MultiplyPoint3x4(v)+
                w.weight2*weights[w.boneIndex2].MultiplyPoint3x4(v)+
                w.weight3*weights[w.boneIndex3].MultiplyPoint3x4(v);
            m.Residual=Mathf.Max(m.Residual,Vector3.Distance(p,reference));
            bounds.Encapsulate(toHips.MultiplyPoint3x4(p));
            // 在世界米制下区分握持区与其余身体。采用轴段外包半径估计顶点净距，未模拟动态火舌。
            var d=p-grip;
            float along=Vector3.Dot(d,Axis);
            float shaft=(d-Axis*Mathf.Clamp(along,-.15f,.28f)).magnitude;
            float head=(d-Axis*Mathf.Clamp(along,.28f,.44f)).magnitude;
            float clearance=Mathf.Min(shaft-.023f,head-.05f);
            m.FlameClear=Mathf.Min(m.FlameClear,(d-Axis*.43f).magnitude);
            if (a.Hand[i]) m.GripDistance=Mathf.Min(m.GripDistance,shaft);
            else if(a.Wrist[i]) m.ArmClear=Mathf.Min(m.ArmClear,clearance);
            else m.BodyClear=Mathf.Min(m.BodyClear,clearance);
        }
        return m;
    }

    static int CheckPath(SerializedObject walker,Actor actor)
    {
        var colliders=walker.FindProperty("walkable");
        var floors=Enumerable.Range(0,colliders.arraySize).Select(i=>colliders.GetArrayElementAtIndex(i).objectReferenceValue as Collider).ToArray();
        Verify(floors.Length==18 && floors.All(c=>c) && actor.Root.GetComponentsInChildren<Collider>(true).Length==0,
            "Unexpected collision owner");
        Physics.SyncTransforms();
        int count=0;
        foreach(var site in IslandChart.All)
        {
            var pier=new Vector3((float)site.FootX,(float)site.PierY,(float)site.FootZ);
            var land=new Vector3((float)site.LandingX,(float)site.LandingY,(float)site.LandingZ);
            var goal=site.HasMarket?new Vector3((float)site.BerthX+.4f,.28f,(float)site.BerthZ-8.3f):
                GameObject.Find("ReefGatherPoint").transform.position;
            var current=pier;
            foreach(var target in new[]{land,goal,land,pier})
            {
                var start=current;
                int n=Mathf.CeilToInt(Vector3.Distance(start,target)/.06f);
                for(int j=0;j<=n;j++)
                {
                    var p=Vector3.Lerp(start,target,(float)j/n);
                    p.y=current.y;
                    var hits=Physics.RaycastAll(p+Vector3.up*.34f,Vector3.down,.72f,Physics.DefaultRaycastLayers,
                        QueryTriggerInteraction.Ignore);
                    Verify(hits.Length<=12 && hits.Any(h=>floors.Contains(h.collider)),"Floor missing at "+p);
                    p.y=hits.Where(h=>floors.Contains(h.collider)).OrderBy(h=>h.distance).First().point.y;
                    var obstacles=Physics.OverlapCapsule(p+Vector3.up*.32f,p+Vector3.up*1.5f,.23f,
                        Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore);
                    Verify(obstacles.Length<=16 && obstacles.All(floors.Contains) && p.y>=.06f &&
                        IslandChart.ShoreAt(p.x,p.z)==site,"Path blocked at "+p);
                    current=p;
                    count++;
                }
                Verify(Vector3.Distance(current,target)<.006f,"Wrong foot height "+current);
            }
        }
        return count;
    }


    /// <summary>两份同源临时实例分别播放现有动作，逐帧量鞋底、八处关键变换、火把及角色网格。结束不保存场景。</summary>
    public static void Run() => Inspect(true);

    /// <summary>比较前移至掌心的候选锚点。只改变试验室画面，不写入玩法脚本或资产。</summary>
    public static void RunPalm() => Inspect(true);

    static void Inspect(bool palm)
    {
        CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
        var bytes=File.ReadAllBytes(ScenePath);
        var original=Source(out var walker);
        var ship=(Transform)walker.FindProperty("ship").objectReferenceValue;
        var helm=(Transform)walker.FindProperty("helm").objectReferenceValue;
        float lift=ship.InverseTransformPoint(original.position).y-ship.InverseTransformPoint(helm.position).y;
        var graph=PlayableGraph.Create("Captain measurements");
        graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
        var before=new Actor(original,lift,graph,"Before");
        var after=new Actor(original,lift,graph,"After");
        var idle=(AnimationClip)walker.FindProperty("idle").objectReferenceValue;
        foreach (var actor in new[]{before,after}) actor.Port.SetSourcePlayable(AnimationClipPlayable.Create(graph,idle));
        graph.Play();
        graph.Evaluate(0);
        after.Dress();
        // 这里会在同一个 Editor 更新中拍摄很多不同姿态，要求每次绘制都重新计算骨骼矩阵。
        before.Skin.forceMatrixRecalculationPerRender=true;
        after.Skin.forceMatrixRecalculationPerRender=true;
        Verify(!before.Root.transform.Find("Human_Mesh/CaptainDisplay") &&
            !original.Find("Human_Mesh/CaptainDisplay") && !after.Parent.enabled,"Shared actor changed");
        Verify(AssetDatabase.LoadAssetAtPath<Sprite>(ImportCaptain.Avatar),"Portrait was not imported as sprite");
        int walked=CheckPath(walker,after);
        var camera=Camera.main ? Camera.main : Object.FindFirstObjectByType<Camera>();
        var light=Object.FindFirstObjectByType<Light>();
        foreach (var root in SceneManager.GetActiveScene().GetRootGameObjects())
            if (root!=before.Root && root!=after.Root && root!=camera.transform.root.gameObject && root!=light.transform.root.gameObject)
                root.SetActive(false);
        var output=Path.Combine(Report,"limited");
        var closure=Whalebone.Gameplay.LimitedGrip.Bind(after.Bones);
        Verify(closure != null, "Missing hand joints");
        var tip=after.Bones.Single(b=>b.name=="RightHandIndex4");
        var thumbTip=after.Bones.Single(b=>b.name=="RightHandThumb4");
        var grips=new StringBuilder("clip,frame,openWristTip,closedWristTip,openThumbGap,closedThumbGap,wristDrift,restoreDrift,indexTipAxis,thumbTipAxis,wristTurn,forearmTwist,rodTilt,rodDeviation,flameTilt,acrossError\n");
        Directory.CreateDirectory(output);
        var torch=new Torch();
        var index=after.Bones.Single(b=>b.name=="RightHandIndex1");
        var thumb=after.Bones.Single(b=>b.name=="RightHandThumb1");
        RenderSettings.fog=false;
        RenderSettings.ambientMode=AmbientMode.Flat;
        RenderSettings.ambientLight=new Color(.52f,.60f,.675f);
        light.transform.rotation=Quaternion.LookRotation(new Vector3(.51f,-.66f,-.77f));
        light.intensity=.82f;
        camera.clearFlags=CameraClearFlags.SolidColor;
        camera.backgroundColor=new Color(.155f,.221f,.249f);
        var prior=RenderTexture.active;
        var target=RenderTexture.GetTemporary(960,1080,24,RenderTextureFormat.ARGB32);
        var pixels=new Texture2D(960,1080,TextureFormat.RGB24,false);
        camera.targetTexture=target;
        var rows=new StringBuilder("clip,frame,time,oldLeft,oldRight,newLeft,newRight,oldTop,newTop,oldFloor,newFloor,anchorError,bakeError,handToAxis,bodyMargin,wristMargin,flameOriginMargin\n");
        var notes=new StringBuilder();
        notes.AppendLine($"Unity {Application.unityVersion}, Human_Mesh/CaptainDisplay lift={lift:F7} bones={after.Bones.Length} root={after.Skin.rootBone.name}");
        notes.AppendLine(palm?"test=limited forearm+wrist+finger orientation, excluding RightHand rotation from unchanged test":"baseline=RightHand");
        notes.AppendLine($"vertices={after.BindVertices.Length} coat={after.Skin.sharedMesh.GetIndexCount(0)/3} detail={after.Skin.sharedMesh.GetIndexCount(1)/3} pathSamples={walked}");
        var bounds=new Bounds();
        int total=0;
        float worstAnchor=0,worstBake=0,worstIdle=0;
        try
        {
            foreach (string name in new[]{"idle","walk","run"})
            {
                var clip=(AnimationClip)walker.FindProperty(name).objectReferenceValue;
                var a=AnimationClipPlayable.Create(graph,clip);
                var b=AnimationClipPlayable.Create(graph,clip);
                before.Port.SetSourcePlayable(a);
                after.Port.SetSourcePlayable(b);
                graph.Play();
                int frames=Mathf.RoundToInt(clip.frameRate*clip.length);
                float low=9,high=-9,loTop=9,hiTop=-9,soleDiff=0,hand=0,body=9,arm=9,flame=9;
                int bodyContacts=0;
                for(int f=0;f<=frames;f++)
                {
                    double time=Math.Min(clip.length,f/(double)clip.frameRate);
                    a.SetTime(time);
                    b.SetTime(time);
                    graph.Evaluate(0);
                    before.Root.transform.SetPositionAndRotation(Vector3.up*lift,Quaternion.identity);
                    after.Root.transform.SetPositionAndRotation(Vector3.up*lift,Quaternion.identity);
                    var grip = palm ? Vector3.Lerp(index.position,thumb.position,.35f)+
                        .03f*(after.Root.transform.right+after.Root.transform.forward) : after.Anchors[3].position;
                    float tipOpen=Vector3.Distance(after.Anchors[3].position,tip.position);
                    float gapOpen=Vector3.Distance(tip.position,thumbTip.position);
                    var beforePose=tip.position;
                    var beforeThumb=thumbTip.position;
                    var baseWrist=after.Anchors[3].position;
                    Verify(closure.Apply(Preferred,Vector3.right),"No palm frame");
                    Axis=closure.Axis;
                    float tipClosed=Vector3.Distance(after.Anchors[3].position,tip.position);
                    float gapClosed=Vector3.Distance(tip.position,thumbTip.position);
                    float pivotDrift=Vector3.Distance(baseWrist,after.Anchors[3].position);
                    grip=closure.Handle;
                    var indexTipAxis=Vector3.ProjectOnPlane(tip.position-grip,Axis).magnitude;
                    var thumbTipAxis=Vector3.ProjectOnPlane(thumbTip.position-grip,Axis).magnitude;
                    torch.Pose(grip);
                    Verify(closure.WristTurn<=50.01f && closure.Twist<=56.01f &&
                        Vector3.Angle(Axis,Vector3.up)<=60.01f && Vector3.Angle(torch.Flame.up,Vector3.up)<.01f,"Turn limit");
                    var priorSkin=Sample(before,false,ref bounds,grip);
                    var next=Sample(after,true,ref bounds,grip);
                    float drift=0;
                    for(int i=0;i<Keys.Length;i++) if(i!=3)
                    for(int j=0;j<16;j++) drift=Mathf.Max(drift,Mathf.Abs(before.Anchors[i].localToWorldMatrix[j]-after.Anchors[i].localToWorldMatrix[j]));
                    worstAnchor=Mathf.Max(worstAnchor,drift);
                    worstBake=Mathf.Max(worstBake,next.Residual);
                    if(name=="idle") worstIdle=Mathf.Max(worstIdle,Mathf.Abs(next.Left),Mathf.Abs(next.Right));
                    low=Mathf.Min(low,next.Min);
                    high=Mathf.Max(high,next.Min);
                    hiTop=Mathf.Max(hiTop,next.Top);
                    loTop=Mathf.Min(loTop,next.Top);
                    soleDiff=Mathf.Max(soleDiff,Mathf.Abs(priorSkin.Min-next.Min));
                    hand=Mathf.Max(hand,next.GripDistance);
                    body=Mathf.Min(body,next.BodyClear);
                    arm=Mathf.Min(arm,next.ArmClear);
                    flame=Mathf.Min(flame,next.FlameClear);
                    if(next.BodyClear<0) bodyContacts++;
                    rows.AppendLine($"{name},{f},{time:F6},{priorSkin.Left:F6},{priorSkin.Right:F6},{next.Left:F6},{next.Right:F6},{priorSkin.Top:F6},{next.Top:F6},{priorSkin.Min:F6},{next.Min:F6},{drift:F9},{next.Residual:F9},{next.GripDistance:F6},{next.BodyClear:F6},{next.ArmClear:F6},{next.FlameClear:F6}");
                    total++;
                    if(name=="idle" && f==96)
                    {
                        foreach(bool previous in new[]{true,false})
                        {
                            var prefix=previous?"old-":"new-";
                            Shot(prefix+"face",new Vector3(-.27f,1.61f,1.061f),new Vector3(.04f,1.58f,.123f),29,previous,false);
                            Shot(prefix+"front",new Vector3(.02f,1.13f,3.71f),new Vector3(.01f,.893f,0),31,previous,false);
                            Shot(prefix+"back",new Vector3(.02f,1.13f,-3.71f),new Vector3(.01f,.893f,0),31,previous,false);
                        }
                        Shot("captain-torch",new Vector3(2.97f,1.252f,2.571f),new Vector3(.04f,.91f,0),31,false,true);
                        Shot("captain-grip",new Vector3(1.895f,.967f,.744f),after.Anchors[3].position,19,false,true);
                    }
                    if(name=="walk" && (f==4 || f==16))
                    {
                        foreach(bool previous in new[]{true,false})
                            Shot((previous?"old-":"new-")+"walk-"+f,new Vector3(3.65f,1.15f,.93f),
                                new Vector3(0,.916f,0),32,previous,false);
                        Shot("torch-walk-"+f,new Vector3(2.136f,1.457f,-3.19f),new Vector3(.06f,.883f,0),32,false,true);
                    }
                    if(name=="run" && f==5)
                        Shot("captain-run-close",new Vector3(2.441f,1.1f,1.676f),new Vector3(.111f,1.044f,0),34,false,true);
                    if((name=="idle" && f==96) || (name=="walk" && (f==4 || f==12 || f==16)) || (name=="run" && (f==5 || f==12)))
                    {
                        var aim=grip;
                        var eye=aim+new Vector3(.61f,.22f,.16f);
                        Shot($"{name}-{f}-outer",eye,aim,32,false,true);
                        Shot($"{name}-{f}-front",aim+new Vector3(.27f,.17f,.56f),aim,32,false,true);
                        Shot($"{name}-{f}-bare",eye,aim,32,false,false);
                        closure.Restore();
                        Axis=Preferred;
                        torch.Pose(Vector3.Lerp(index.position,thumb.position,.35f)+new Vector3(.03f,0,.03f));
                        Shot($"{name}-{f}-open",eye,aim,32,false,true);
                        Verify(closure.Apply(Preferred,Vector3.right),"No palm frame");
                        Axis=closure.Axis;
                        torch.Pose(closure.Handle);
                    }
                    if(name=="run" && f==6)
                        Shot("captain-run",new Vector3(.141f,1.383f,-3.58f),new Vector3(.035f,.923f,0),34,false,true);
                    closure.Restore();
                    float restore=Mathf.Max(Vector3.Distance(tip.position,beforePose),Vector3.Distance(thumbTip.position,beforeThumb));
                    Verify(restore<.00001f && pivotDrift<.00001f,"Unexpected grip drift");
                    grips.AppendLine($"{name},{f},{tipOpen:F6},{tipClosed:F6},{gapOpen:F6},{gapClosed:F6},{pivotDrift:F9},{restore:F9},{indexTipAxis:F6},{thumbTipAxis:F6},{closure.WristTurn:F4},{closure.Twist:F4},{Vector3.Angle(Axis,Vector3.up):F4},{Vector3.Angle(Axis,Preferred):F4},{Vector3.Angle(torch.Flame.up,Vector3.up):F4},{closure.Mismatch:F4}");
                }
                notes.AppendLine($"{name} frames={frames+1} floor=[{low:F6},{high:F6}] top=[{loTop:F6},{hiTop:F6}] maxFloorDelta={soleDiff:F6}");
                notes.AppendLine($"maxHandToAxis={hand:F6} minBodyMargin={body:F6} minWristMargin={arm:F6} minFlameOrigin={flame:F6} bodyEnvelopeOverlaps={bodyContacts}");
            }
        }
        finally
        {
            camera.targetTexture=null;
            RenderTexture.active=prior;
            RenderTexture.ReleaseTemporary(target);
            Object.DestroyImmediate(pixels);
            graph.Destroy();
            torch.Remove();
            before.Remove();
            after.Remove();
        }
        notes.AppendLine($"frames={total} maxOtherBoneDrift={worstAnchor:F9} maxBakeError={worstBake:F9} maxIdleSoles={worstIdle:F6}");
        notes.AppendLine($"hipsCenter={bounds.center:F6} extents={bounds.extents:F6}");
        File.WriteAllText(Path.Combine(output,"grip.csv"),grips.ToString());
        File.WriteAllText(Path.Combine(output,"captain-check.txt"),notes.ToString());
        File.WriteAllText(Path.Combine(output,"captain-motion.csv"),rows.ToString());
        Debug.Log("[Captain] "+notes);
        Verify(bytes.SequenceEqual(File.ReadAllBytes(ScenePath)),"Unexpected scene write");
        Verify(total==282 && worstAnchor<.00001f && worstBake<.0001f && worstIdle<.02f,"Motion tolerances exceeded");
        var cube=new Bounds(Vector3.zero,new Vector3(.06f,.10f,.08f));
        Verify(cube.Contains(bounds.min) && cube.Contains(bounds.max),"Bounds require enlargement");

        void Shot(string name,Vector3 from,Vector3 center,float fov,bool old,bool held)
        {
            if(palm && !held && !name.EndsWith("-bare")) return;
            before.Skin.enabled=old;
            after.Skin.enabled=!old;
            torch.Grip.SetActive(held);
            camera.transform.SetPositionAndRotation(from,Quaternion.LookRotation(center-from));
            camera.fieldOfView=fov;
            if (held)
                Debug.Log($"[Grip] {name} wrist={after.Anchors[3].position:F5} index={index.position:F5} hand={camera.WorldToScreenPoint(index.position):F3} grip={camera.WorldToScreenPoint(torch.Grip.transform.position):F3}");
            for(int j=0;j<3;j++) camera.Render();
            RenderTexture.active=target;
            pixels.ReadPixels(new Rect(0,0,960,1080),0,0);
            pixels.Apply();
            var png=pixels.EncodeToPNG();
            Verify(png.Length>25000,"Blank preview "+name);
            File.WriteAllBytes(Path.Combine(output,name+".png"),png);
            if (held && (name=="captain-run-close" || name=="captain-grip"))
            {
                var pose=new GameObject("BakedPose",typeof(MeshRenderer),typeof(MeshFilter));
                pose.transform.SetPositionAndRotation(after.Skin.transform.position,after.Skin.transform.rotation);
                pose.GetComponent<MeshFilter>().sharedMesh=after.Bake;
                pose.GetComponent<MeshRenderer>().sharedMaterials=after.Skin.sharedMaterials;
                after.Skin.enabled=false;
                camera.Render();
                RenderTexture.active=target;
                pixels.ReadPixels(new Rect(0,0,960,1080),0,0);
                pixels.Apply();
                File.WriteAllBytes(Path.Combine(output,name+"-baked.png"),pixels.EncodeToPNG());
                Object.DestroyImmediate(pose);
                after.Skin.enabled=true;
            }
        }
    }
}
