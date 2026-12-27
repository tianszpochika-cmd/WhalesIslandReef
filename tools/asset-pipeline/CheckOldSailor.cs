using System;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Text;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using UnityEngine.Rendering;
using UnityEditor;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;
using static ImportOldSailor;

/// <summary>不进入 Play 的原骨架动作回放。在同一姿势分别烘焙新旧蒙皮，只拍摄临时副本。</summary>
public static class CheckOldSailor
{
    static readonly string[] Anchors = {"Hips","Head","LeftHand","RightHand","LeftFoot","RightFoot","LeftToeBase","RightToeBase"};

    sealed class Skin
    {
        public Mesh Mesh;
        public Material[] Materials;
        public Vector3[] Vertices;
        public BoneWeight[] Weights;
        public Matrix4x4[] Bind;
        public int[] Feet;
        public Skin(Mesh mesh,Material[] materials,Transform[] bones)
        {
            Mesh=mesh;
            Materials=materials;
            Vertices=mesh.vertices;
            Weights=mesh.boneWeights;
            Bind=mesh.bindposes;
            Feet=Weights.Select(w=>bones[w.boneIndex0].name).Select(n=>
                (n.Contains("Foot") || n.Contains("Toe")) ? (n.StartsWith("Left",StringComparison.Ordinal)?-1:1) : 0).ToArray();
            Need(Feet.Contains(1) && Feet.Contains(-1),"Missing shoe weights");
        }

        public void Set(SkinnedMeshRenderer smr)
        {
            smr.sharedMesh=Mesh;
            smr.sharedMaterials=Materials;
        }
    }

    static Vector4 Measure(SkinnedMeshRenderer smr,Mesh baked,Skin skin,Transform[] bones,bool verify,
        ref Bounds bounds,ref float residual)
    {
        Need(skin.Mesh==smr.sharedMesh,"Mismatched mesh");
        smr.BakeMesh(baked,false);
        var p = baked.vertices;
        var matrices = new Matrix4x4[bones.Length];
        for(int i=0;i<bones.Length;i++) matrices[i] = bones[i].localToWorldMatrix*skin.Bind[i];
        var toRoot = smr.rootBone.worldToLocalMatrix;
        var frame = Matrix4x4.TRS(smr.transform.position,smr.transform.rotation,Vector3.one);
        float left = 10, right = 10, top = -10, bottom = 10;
        for(int i=0;i<p.Length;i++)
        {
            // BakeMesh(false) 已经应用骨架缩放，不能再次乘 lossyScale。
            Vector3 world = frame.MultiplyPoint3x4(p[i]);
            if(verify)
            {
                var q=skin.Vertices[i];
                var w=skin.Weights[i];
                var expected = w.weight0*matrices[w.boneIndex0].MultiplyPoint3x4(q)+
                               w.weight1*matrices[w.boneIndex1].MultiplyPoint3x4(q)+
                               w.weight2*matrices[w.boneIndex2].MultiplyPoint3x4(q)+
                               w.weight3*matrices[w.boneIndex3].MultiplyPoint3x4(q);
                residual=Mathf.Max(residual,Vector3.Distance(expected,world));
                bounds.Encapsulate(toRoot.MultiplyPoint3x4(expected));
            }
            bottom=Mathf.Min(bottom,world.y);
            top=Mathf.Max(top,world.y);
            if(skin.Feet[i]<0) left=Mathf.Min(left,world.y);
            if(skin.Feet[i]>0) right=Mathf.Min(right,world.y);
        }
        return new Vector4(left,right,top,bottom);
    }

    /// <summary>重载持久化 Mesh，按原片段帧率进行独立逐帧检查。场景文件按字节核对。</summary>
    public static void Verify()
    {
        CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
        var originalBytes=File.ReadAllBytes(ImportOldSailor.Scene);
        var source=Source(out var walker);
        var helm=(Transform)walker.FindProperty("helm").objectReferenceValue;
        var ship=(Transform)walker.FindProperty("ship").objectReferenceValue;
        float lift=ship.InverseTransformPoint(source.position).y-ship.InverseTransformPoint(helm.position).y;
        var rig=Object.Instantiate(source.gameObject);
        rig.transform.SetPositionAndRotation(Vector3.up*lift,Quaternion.identity);
        var smr=rig.GetComponentInChildren<SkinnedMeshRenderer>();
        var bones=smr.bones;
        var anchors=Anchors.Select(name=>bones.Single(b=>b.name==name)).ToArray();
        var original=new Skin(smr.sharedMesh,smr.sharedMaterials,bones);
        var candidate=new Skin(AssetDatabase.LoadAssetAtPath<Mesh>(MeshPath),
            new[]{"linen","detail"}.Select(s=>AssetDatabase.LoadAssetAtPath<Material>(MaterialPrefix+s+".mat")).ToArray(),bones);
        Need(candidate.Bind.SequenceEqual(original.Bind) && candidate.Mesh.subMeshCount==2 &&
             candidate.Materials.All(m=>m && m.GetTexture("_BaseMap")),"Saved binding mismatch");
        Need(AssetDatabase.LoadAssetAtPath<Sprite>(Portrait),"Portrait was not imported as Sprite");
        // 先按玩法创建两份独立的原角色。动画开始后，只给第二份添加 VeteranDisplay。
        var reference=Object.Instantiate(source.gameObject);
        reference.transform.SetPositionAndRotation(Vector3.up*lift,Quaternion.identity);
        var control=reference.GetComponentInChildren<SkinnedMeshRenderer>();
        var originalBones=control.bones;
        var originalAnchors=Anchors.Select(name=>originalBones.Single(b=>b.name==name)).ToArray();
        var sourceBounds=smr.localBounds;
        var graph=PlayableGraph.Create("Sailor offline check");
        graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
        var port=AnimationPlayableOutput.Create(graph,"Sailor",AnimatorOf(rig));
        var oldPort=AnimationPlayableOutput.Create(graph,"Reference",AnimatorOf(reference));
        var initial=(AnimationClip)walker.FindProperty("idle").objectReferenceValue;
        var initialPose=AnimationClipPlayable.Create(graph,initial);
        initialPose.SetTime(initial.length*.4);
        port.SetSourcePlayable(initialPose);
        oldPort.SetSourcePlayable(AnimationClipPlayable.Create(graph,initial));
        graph.Play();
        graph.Evaluate(0);
        // 不在同一渲染器反复替换不同结构的顶点缓冲。旧人物保留原骨架及动画。
        var sourceSkin=smr;
        var visual=new GameObject("VeteranDisplay");
        visual.transform.SetParent(sourceSkin.transform,false);
        smr=visual.AddComponent<SkinnedMeshRenderer>();
        smr.bones=bones;
        smr.rootBone=sourceSkin.rootBone;
        candidate.Set(smr);
        smr.localBounds=new Bounds(Vector3.zero,new Vector3(.06f,.10f,.08f));
        smr.updateWhenOffscreen=true;
        sourceSkin.enabled=false;
        Need(smr.transform.localPosition==Vector3.zero && smr.transform.localScale==Vector3.one &&
            smr.transform.localRotation==Quaternion.identity && smr.bones.SequenceEqual(sourceSkin.bones) &&
            smr.rootBone==sourceSkin.rootBone && !reference.transform.Find("Human_Mesh/VeteranDisplay"),
            "Nested renderer binding does not match source");
        var baked=new Mesh();
        var report=new StringBuilder();
        report.AppendLine($"Unity {Application.unityVersion} renderer={smr.transform.parent.name}/{smr.name} root={smr.rootBone.name} bones={bones.Length} lift={lift:F7}");
        report.AppendLine($"mesh={candidate.Mesh.name} vertices={candidate.Mesh.vertexCount} shirt={candidate.Mesh.GetIndexCount(0)/3} detail={candidate.Mesh.GetIndexCount(1)/3}");
        var csv=new StringBuilder("clip,frame,time,oldLeft,oldRight,newLeft,newRight,oldTop,newTop,oldFloor,newFloor,boneDelta,bakeError\n");
        var bounds = new Bounds();
        float largestBone=0,largestBake=0,maxStance=0;
        int sampled=0;
        var camera=Camera.main ? Camera.main : Object.FindFirstObjectByType<Camera>();
        var light=Object.FindFirstObjectByType<Light>();
        foreach(var root in SceneManager.GetActiveScene().GetRootGameObjects())
            if(root!=rig && root!=reference && root!=camera.transform.root.gameObject && root!=light.transform.root.gameObject) root.SetActive(false);
        RenderSettings.fog=false;
        RenderSettings.ambientMode=AmbientMode.Flat;
        RenderSettings.ambientLight=new Color(.52f,.6f,.675f);
        light.transform.rotation=Quaternion.LookRotation(new Vector3(.53f,-.62f,-.79f));
        light.intensity=.913f;
        camera.clearFlags=CameraClearFlags.SolidColor;
        camera.backgroundColor=new Color(.118f,.191f,.219f);
        var previous=RenderTexture.active;
        var target=RenderTexture.GetTemporary(960,1080,24,RenderTextureFormat.ARGB32);
        var image=new Texture2D(960,1080,TextureFormat.RGB24,false);
        camera.targetTexture=target;
        try
        {
            foreach(var id in new[]{"idle","walk","run"})
            {
                var clip=(AnimationClip)walker.FindProperty(id).objectReferenceValue;
                var playable=AnimationClipPlayable.Create(graph,clip);
                var oldPlayer=AnimationClipPlayable.Create(graph,clip);
                port.SetSourcePlayable(playable);
                oldPort.SetSourcePlayable(oldPlayer);
                graph.Play();
                int frames=Mathf.RoundToInt(clip.length*clip.frameRate);
                float minY=10,maxY=-10,minTop=10,maxTop=-10,maxDelta=0;
                for(int f=0;f<=frames;f++)
                {
                    double t=Math.Min(f/(double)clip.frameRate,clip.length);
                    oldPlayer.SetTime(t);
                    playable.SetTime(t);
                    graph.Evaluate(0);
                    rig.transform.SetPositionAndRotation(Vector3.up*lift,Quaternion.identity);
                    reference.transform.SetPositionAndRotation(Vector3.up*lift,Quaternion.identity);
                    float residual=0;
                    var old=Measure(control,baked,original,originalBones,false,ref bounds,ref residual);
                    var oldAnchors=originalAnchors.Select(a=>a.localToWorldMatrix).ToArray();
                    var next=Measure(smr,baked,candidate,bones,true,ref bounds,ref residual);
                    float drift=0;
                    for(int i=0;i<anchors.Length;i++)
                    for(int j=0;j<16;j++) drift=Mathf.Max(drift,Mathf.Abs(anchors[i].localToWorldMatrix[j]-oldAnchors[i][j]));
                    largestBone=Mathf.Max(largestBone,drift);
                    largestBake=Mathf.Max(largestBake,residual);
                    minY=Mathf.Min(minY,next.w);
                    maxY=Mathf.Max(maxY,next.w);
                    minTop=Mathf.Min(minTop,next.z);
                    maxTop=Mathf.Max(maxTop,next.z);
                    maxDelta=Mathf.Max(maxDelta,Mathf.Abs(next.w-old.w));
                    if(id=="idle") maxStance=Mathf.Max(maxStance,Mathf.Abs(next.x),Mathf.Abs(next.y));
                    sampled++;
                    csv.AppendLine($"{id},{f},{t:F6},{old.x:F6},{old.y:F6},{next.x:F6},{next.y:F6},{old.z:F6},{next.z:F6},{old.w:F6},{next.w:F6},{drift:F9},{residual:F9}");
                    if(id=="idle" && f==96)
                    {
                        foreach(bool oldSkin in new[]{true,false})
                        {
                            control.enabled=oldSkin;
                            smr.enabled=!oldSkin;
                            string tag=oldSkin?"old":"new";
                            Shot(tag+"-front",new Vector3(.02f,1.13f,3.71f),new Vector3(.01f,.893f,0),31);
                            Shot(tag+"-face",new Vector3(-.221f,1.616f,1.037f),new Vector3(.036f,1.573f,.112f),29);
                        }
                    }
                    if(id=="walk" && (f==4 || f==9 || f==16))
                    {
                        var eye=new Vector3(-3.6f,1.13f,1.44f);
                        var center=new Vector3(0,.905f,0);
                        control.enabled=true;
                        smr.enabled=false;
                        Shot("old-walk-"+f,eye,center,31);
                        control.enabled=false;
                        smr.enabled=true;
                        Shot("new-walk-"+f,eye,center,31);
                    }
                }
                report.AppendLine($"{id} frames={frames+1} floor=[{minY:F6},{maxY:F6}] top=[{minTop:F6},{maxTop:F6}] maxFloorDelta={maxDelta:F6}");
            }
        }
        finally
        {
            camera.targetTexture=null;
            RenderTexture.active=previous;
            RenderTexture.ReleaseTemporary(target);
            graph.Destroy();
            Object.DestroyImmediate(baked);
            Object.DestroyImmediate(image);
            Object.DestroyImmediate(reference);
            Object.DestroyImmediate(rig);
        }
        report.AppendLine($"sampled={sampled} maxBoneDrift={largestBone:F9} maxBakeError={largestBake:F9} maxIdleSoles={maxStance:F6}");
        report.AppendLine($"sourceBounds={sourceBounds.center:F6}/{sourceBounds.extents:F6} measuredHipsCenter={bounds.center:F6} measuredHipsExtents={bounds.extents:F6}");
        File.WriteAllText(Path.Combine(Report,"playables.csv"),csv.ToString());
        File.WriteAllText(Path.Combine(Report,"unity-sailor.txt"),report.ToString());
        Debug.Log("[Sailor] "+report);
        Need(originalBytes.SequenceEqual(File.ReadAllBytes(ImportOldSailor.Scene)),"Unexpected scene write");
        Need(largestBone<.00001f && largestBake<.0001f && maxStance<.02f,"Alignment outside tolerance");

        Animator AnimatorOf(GameObject actor)
        {
            var animator=actor.GetComponent<Animator>();
            if(!animator) animator=actor.AddComponent<Animator>();
            animator.applyRootMotion=false;
            animator.cullingMode=AnimatorCullingMode.AlwaysAnimate;
            return animator;
        }

        void Shot(string name,Vector3 eye,Vector3 center,float fov)
        {
            camera.transform.SetPositionAndRotation(eye,Quaternion.LookRotation(center-eye));
            camera.fieldOfView=fov;
            for(int j=0;j<3;j++) camera.Render();
            RenderTexture.active=target;
            image.ReadPixels(new Rect(0,0,960,1080),0,0);
            image.Apply();
            var png=image.EncodeToPNG();
            File.WriteAllBytes(Path.Combine(Report,name+".png"),png);
            Need(png.Length>25000,"Blank capture "+name);
        }
    }
}
