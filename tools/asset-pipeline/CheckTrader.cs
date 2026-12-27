using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using Whalebone.Gameplay;
using Object = UnityEngine.Object;
using static ImportTrader;

/// <summary>商人现场样板。只在编辑器临时克隆上采样，不开局，不写场景。</summary>
public static class CheckTrader
{
    sealed class Vendor
    {
        public readonly Transform Stall,Root;
        public readonly SkinnedMeshRenderer Old,Display;
        public readonly Transform[] Bones;
        public readonly Mesh Bake;
        public readonly MeshCollider Surface;
        public readonly AnimationPlayableOutput Output;
        public readonly Matrix4x4[] Bind;
        public readonly BoneWeight[] Weights;
        public readonly Vector3[] Rest;
        public readonly int[] Feet;
        public readonly int Head;
        public readonly int[,] Rays=new int[5,3];
        public readonly string Id;
        public int CenterBlocked;

        public Vendor(string id,string booth,Transform actor,float lift,PlayableGraph graph,bool village)
        {
            Id=id;
            Stall=GameObject.Find(booth).transform;
            Root=Object.Instantiate(actor.gameObject,Stall).transform;
            Root.localPosition=new Vector3(0,lift,.08f);
            Root.localRotation=Quaternion.Euler(0,180,0);
            Old=Root.Find("Human_Mesh").GetComponent<SkinnedMeshRenderer>();
            var dye=new MaterialPropertyBlock();
            dye.SetColor("_BaseColor",new Color(.82f,.45f,.17f));
            Old.SetPropertyBlock(dye,0);
            Bones=Old.bones;
            Bind=Old.sharedMesh.bindposes;
            Head=Array.FindIndex(Bones,t=>t.name=="Head");
            var node=new GameObject("TraderDisplay",typeof(SkinnedMeshRenderer));
            node.transform.SetParent(Old.transform,false);
            node.layer=Old.gameObject.layer;
            Display=node.GetComponent<SkinnedMeshRenderer>();
            Display.enabled=false;
            Display.bones=Bones;
            Display.rootBone=Old.rootBone;
            Display.sharedMesh=AssetDatabase.LoadAssetAtPath<Mesh>(MeshPath);
            Display.sharedMaterials=new[]{"apron","detail"}.Select(s=>AssetDatabase.LoadAssetAtPath<Material>(Mat+s+".mat")).ToArray();
            Display.localBounds=new Bounds(Vector3.zero,new Vector3(.06f,.10f,.08f));
            Display.quality=Old.quality;
            Display.shadowCastingMode=Old.shadowCastingMode;
            Display.receiveShadows=Old.receiveShadows;
            Display.updateWhenOffscreen=Old.updateWhenOffscreen;
            Display.forceMatrixRecalculationPerRender=Old.forceMatrixRecalculationPerRender=true;
            if(village)
            {
                dye.Clear();
                dye.SetColor("_BaseColor",VillageDye);
                Display.SetPropertyBlock(dye,0);
            }
            Old.enabled=false;
            Display.enabled=true;
            Verify(Bind.SequenceEqual(Display.sharedMesh.bindposes) && Display.sharedMesh.subMeshCount==2 &&
                Display.sharedMaterials.All(m=>m&&m.GetTexture("_BaseMap")) && Head>=0,"Invalid merchant skin");
            Verify(!Root.GetComponentsInChildren<Collider>().Any(),"Actor changed collision layout");
            Rest=Display.sharedMesh.vertices;
            Weights=Display.sharedMesh.boneWeights;
            Feet=Weights.Select(w=>Bones[w.boneIndex0].name).Select(n=>
                (n.Contains("Toe") || n.Contains("Foot")) ? (n.StartsWith("Left",StringComparison.Ordinal)?-1:1) : 0).ToArray();
            Bake=new Mesh();
            var animator=Root.GetComponent<Animator>();
            if(!animator) animator=Root.gameObject.AddComponent<Animator>();
            animator.applyRootMotion=false;
            animator.cullingMode=AnimatorCullingMode.AlwaysAnimate;
            Output=AnimationPlayableOutput.Create(graph,id,animator);
            // 柜台原盒体代表整座摊位，不代表实际遮挡。只用现有 FBX 表面做视线测试。
            var geometry=Stall.GetComponentInChildren<MeshFilter>();
            var probe=new GameObject("TemporarySightMesh");
            probe.transform.SetPositionAndRotation(geometry.transform.position,geometry.transform.rotation);
            probe.transform.localScale=geometry.transform.lossyScale;
            Surface=probe.AddComponent<MeshCollider>();
            Surface.sharedMesh=geometry.sharedMesh;
        }

        public void Remove()
        {
            Object.DestroyImmediate(Surface.gameObject);
            Object.DestroyImmediate(Bake);
            Object.DestroyImmediate(Root.gameObject);
        }

        public void Sight()
        {
            var local=Stall.TransformPoint(new Vector3(-.07f,2,-.796f));
            Verify(Surface.Raycast(new Ray(local,Vector3.down),out var desk,2) &&
                Mathf.Abs(Stall.InverseTransformPoint(desk.point).y-.895f)<.003f,"Counter ray calibration");
            var toWorld=Bones[Head].localToWorldMatrix*Bind[Head];
            // 眼睛来自生成器眉眼面的左右中心，局部小单位沿用原模型 41 骨绑定空间。
            for(int i=0;i<5;i++)
            for(int j=0;j<3;j++)
            {
                var customer=Stall.TransformPoint(new Vector3((i-2)*.62f,1.40f,-1.17f-.55f*j));
                for(int side=-1;side<=1;side+=2)
                {
                    var eye=toWorld.MultiplyPoint3x4(new Vector3(-.0802f,1.5847f,.0376f*side)/21.86f);
                    var d=eye-customer;
                    if(Surface.Raycast(new Ray(customer,d),out _,d.magnitude))
                    {
                        Rays[i,j]++;
                        if(i==2) CenterBlocked++;
                    }
                }
            }
        }

        public Vector4 Evaluate(ref Bounds bounds,ref float residual)
        {
            Display.BakeMesh(Bake,false);
            var points=Bake.vertices;
            var tr=Display.transform;
            var mat=Matrix4x4.TRS(tr.position,tr.rotation,Vector3.one);
            var inverse=Stall.worldToLocalMatrix;
            var hips=Display.rootBone.worldToLocalMatrix;
            var skin=Bones.Select((b,i)=>b.localToWorldMatrix*Bind[i]).ToArray();
            float high=-1,left=5,right=5,low=5;
            for(int i=0;i<points.Length;i++)
            {
                var q=mat.MultiplyPoint3x4(points[i]);
                var p=inverse.MultiplyPoint3x4(q);
                var w=Weights[i];
                var r=Rest[i];
                var expected=skin[w.boneIndex0].MultiplyPoint3x4(r)*w.weight0+
                    skin[w.boneIndex1].MultiplyPoint3x4(r)*w.weight1+
                    skin[w.boneIndex2].MultiplyPoint3x4(r)*w.weight2+
                    skin[w.boneIndex3].MultiplyPoint3x4(r)*w.weight3;
                residual=Mathf.Max(residual,Vector3.Distance(q,expected));
                bounds.Encapsulate(hips.MultiplyPoint3x4(q));
                if(Feet[i]<0) left=Mathf.Min(left,p.y);
                if(Feet[i]>0) right=Mathf.Min(right,p.y);
                high=Mathf.Max(high,p.y);
                low=Mathf.Min(low,p.y);
            }
            return new Vector4(left,right,high,low);
        }
    }

    /// <summary>两处市场复用原姿态和着色器。测量待机、行走和跑步，只有待机用于静态柜台。</summary>
    public static void Run()
    {
        CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
        var bytes=File.ReadAllBytes(ScenePath);
        var actor=Source(out var walker);
        var helm=(Transform)walker.FindProperty("helm").objectReferenceValue;
        var ship=(Transform)walker.FindProperty("ship").objectReferenceValue;
        float lift=ship.InverseTransformPoint(actor.position).y-ship.InverseTransformPoint(helm.position).y;
        var graph=PlayableGraph.Create("Markets");
        graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
        var town=new Vendor("town","PortMarket",actor,lift,graph,false);
        var village=new Vendor("village","VillageMarket",actor,lift,graph,true);
        Verify(!actor.Find("Human_Mesh/TraderDisplay") && AssetDatabase.LoadAssetAtPath<Sprite>(ImportTrader.Avatar),
            "Original changed or sprite missing");
        Physics.SyncTransforms();
        var output=new StringBuilder();
        var table=new StringBuilder("port,clip,frame,left,right,top,low,bakeError\n");
        var sight=new StringBuilder("port,lateral,distance,rays,blocked\n");
        var camera=Camera.main?Camera.main:Object.FindFirstObjectByType<Camera>();
        var previous=RenderTexture.active;
        var target=RenderTexture.GetTemporary(1440,900,24,RenderTextureFormat.ARGB32);
        camera.targetTexture=target;
        var pixels=new Texture2D(1440,900,TextureFormat.RGB24,false);
        var extents=new Bounds();
        int count=0;
        float soles=0,bake=0;
        try
        {
            foreach(string name in new[]{"idle","walk","run"})
            {
                var clip=(AnimationClip)walker.FindProperty(name).objectReferenceValue;
                var a=AnimationClipPlayable.Create(graph,clip);
                var b=AnimationClipPlayable.Create(graph,clip);
                town.Output.SetSourcePlayable(a);
                village.Output.SetSourcePlayable(b);
                graph.Play();
                int frames=Mathf.RoundToInt(clip.length*clip.frameRate);
                for(int f=0;f<=frames;f++)
                {
                    a.SetTime(f/(double)clip.frameRate);
                    b.SetTime(f/(double)clip.frameRate);
                    graph.Evaluate(0);
                    foreach(var model in new[]{town,village})
                    {
                        float residual=0;
                        var m=model.Evaluate(ref extents,ref residual);
                        if(name=="idle")
                        {
                            model.Sight();
                            soles=Mathf.Max(soles,Mathf.Abs(m.x),Mathf.Abs(m.y));
                        }
                        bake=Mathf.Max(bake,residual);
                        table.AppendLine($"{model.Id},{name},{f},{m.x:F6},{m.y:F6},{m.z:F6},{m.w:F6},{residual:F9}");
                        count++;
                    }
                }
                if(name!="idle") continue;
                // 两位摊主分别取与游戏相同的待机起点。只在截图中切换可见的渲染器。
                a.SetTime(clip.length*.82);
                b.SetTime(clip.length*.9);
                graph.Evaluate(0);
                foreach(var model in new[]{town,village})
                {
                    foreach(bool old in new[]{true,false})
                    {
                        model.Old.enabled=old;
                        model.Display.enabled=!old;
                        var tag=model.Id+(old?"-old":"-new");
                        Shot(model,tag+"-counter",new Vector3(0,1.515f,-1.72f),new Vector3(0,1.392f,0),42);
                        Shot(model,tag+"-market",new Vector3(-1.63f,1.74f,-4.31f),new Vector3(0,1.249f,-.16f),42);
                    }
                    Shot(model,model.Id+"-face",new Vector3(-.193f,1.591f,-1.324f),new Vector3(0,1.571f,-.09f),24);
                }
            }
            foreach(var model in new[]{town,village})
            {
                int blocked=0;
                for(int i=0;i<5;i++)
                for(int j=0;j<3;j++)
                {
                    sight.AppendLine($"{model.Id},{(i-2)*.62f:F2},{1.17f+j*.55f:F2},482,{model.Rays[i,j]}");
                    blocked+=model.Rays[i,j];
                }
                output.AppendLine($"{model.Id} centerBlocked={model.CenterBlocked}/1446 allBlocked={blocked}/7230");
            }
        }
        finally
        {
            camera.targetTexture=null;
            RenderTexture.active=previous;
            RenderTexture.ReleaseTemporary(target);
            Object.DestroyImmediate(pixels);
            graph.Destroy();
            town.Remove();
            village.Remove();
        }
        output.AppendLine($"Unity {Application.unityVersion} poseSamples={count} maxIdleSoles={soles:F6}m maxBakeError={bake:F8}m");
        output.AppendLine($"Hips center={extents.center:F6} extents={extents.extents:F6}");
        File.WriteAllText(Path.Combine(Report,"trader-check.txt"),output.ToString());
        File.WriteAllText(Path.Combine(Report,"trader-motion.csv"),table.ToString());
        File.WriteAllText(Path.Combine(Report,"trader-sight.csv"),sight.ToString());
        Debug.Log("[Trader] "+output);
        Verify(bytes.SequenceEqual(File.ReadAllBytes(ScenePath)),"Unexpected scene write");
        Verify(count==564 && soles<=.02f && bake<.00055f && town.CenterBlocked==0 && village.CenterBlocked==0,"Merchant tolerances exceeded");

        void Shot(Vendor model,string name,Vector3 eye,Vector3 aim,float fov)
        {
            var start=model.Stall.TransformPoint(eye);
            camera.transform.SetPositionAndRotation(start,Quaternion.LookRotation(model.Stall.TransformPoint(aim)-start));
            camera.fieldOfView=fov;
            for(int j=0;j<3;j++) camera.Render();
            RenderTexture.active=target;
            pixels.ReadPixels(new Rect(0,0,1440,900),0,0);
            pixels.Apply();
            var png=pixels.EncodeToPNG();
            Verify(png.Length>40000,"Empty capture "+name);
            File.WriteAllBytes(Path.Combine(Report,name+".png"),png);
        }
    }
}
