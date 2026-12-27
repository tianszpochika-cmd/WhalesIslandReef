#if UNITY_EDITOR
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
using UnityEditor.SceneManagement;
using Object=UnityEngine.Object;

namespace Whalebone.Gameplay
{
    /// <summary>在空白编辑器场景复核船长、独立小艇和桨。没有场景或存档写入。</summary>
    public static class CheckSkiff
    {
        const string Rig="Assets/Art/Placeholder/Models/Crew/ph_crew_male.fbx";
        const string Prefab="Assets/Prefabs/Ships/ship_skiff_v1.prefab";
        static string Root => Directory.GetParent(Application.dataPath).Parent.FullName;
        static string Out => Path.Combine(Root,"report");
        static void Check(bool ok,string why)
        {
            if(!ok) throw new InvalidOperationException(why);
        }

        public static void Run()
        {
            CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
            Check(Application.isBatchMode && !Application.isPlaying && File.Exists(Path.Combine(Root,".skiff-art")),"Lab marker required");
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            var boat=((GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(Prefab))).transform;
            var player=new GameObject("PlayerSpawn").transform;
            player.SetParent(boat,false);
            var model=Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(Rig),player).transform;
            model.name="ph_captain";
            model.localScale=Vector3.one*.3327396f;
            model.localPosition=Vector3.up*.00196206f;
            model.localRotation=Quaternion.identity;
            var original=model.Find("Human_Mesh").GetComponent<SkinnedMeshRenderer>();
            var rig=original.bones;
            var viewer=new GameObject("CaptainDisplay").AddComponent<SkinnedMeshRenderer>();
            viewer.transform.SetParent(original.transform,false);
            viewer.bones=rig;
            viewer.rootBone=original.rootBone;
            viewer.sharedMesh=AssetDatabase.LoadAssetAtPath<Mesh>("Assets/Art/Models/Crew/crew_captain_v1.asset");
            viewer.sharedMaterials=new[]{"coat","detail"}.Select(n=>AssetDatabase.LoadAssetAtPath<Material>(
                "Assets/Art/Materials/Harbor/crew_captain_v1_"+n+".mat")).ToArray();
            viewer.forceMatrixRecalculationPerRender=true;
            viewer.updateWhenOffscreen=true;
            viewer.localBounds=new Bounds(Vector3.zero,new Vector3(.08f,.14f,.11f));
            original.enabled=false;
            var animator=model.GetComponent<Animator>();
            if(!animator) animator=model.gameObject.AddComponent<Animator>();
            animator.applyRootMotion=false;
            animator.cullingMode=AnimatorCullingMode.AlwaysAnimate;
            var graph=PlayableGraph.Create("Rowing study");
            graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
            var clip=AssetDatabase.LoadAllAssetsAtPath(Rig).OfType<AnimationClip>().Single(a=>a.name=="Human Armature|Idle");
            var animation=AnimationClipPlayable.Create(graph,clip);
            AnimationPlayableOutput.Create(graph,"Captain",animator).SetSourcePlayable(animation);
            graph.Play();
            graph.Evaluate(0);
            var pose=SkiffRowPose.Bind(model,boat);
            var seat=boat.Find("Seat");
            var port=boat.Find("PortOar");
            var starboard=boat.Find("StarboardOar");
            var baked=new Mesh();
            var names=viewer.sharedMesh.boneWeights.Select(w=>rig[w.boneIndex0].name).ToArray();
            bool[] foot=names.Select(n=>n.Contains("Foot")||n.Contains("Toe")).ToArray();
            bool[] hand=names.Select(n=>n.Contains("Hand")).ToArray();
            bool[] thigh=names.Select(n=>n=="Hips"||n.Contains("Leg")).ToArray();

            int[] sign=names.Select(n=>n.StartsWith("Left",StringComparison.Ordinal)?1:-1).ToArray();
            var csv=new StringBuilder("trial,phase,left,right,stowPort,stowStarboard,leftFootY,rightFootY,seatDelta,handError,legRadial,bodyRadial,bootAnchorError,restoreError\n");
            var summary=new StringBuilder();
            var camera=new GameObject("Proof").AddComponent<Camera>();
            var light=new GameObject("Sun").AddComponent<Light>();
            light.type=LightType.Directional;
            light.transform.rotation=Quaternion.LookRotation(new Vector3(-.51f,-.84f,.6f));
            light.intensity=.83f;
            light.color=new Color(1,.973f,.891f);
            light.shadows=LightShadows.Soft;
            RenderSettings.sun=light;
            RenderSettings.ambientMode=AmbientMode.Flat;
            RenderSettings.ambientLight=new Color(.53f,.601f,.688f);
            camera.clearFlags=CameraClearFlags.SolidColor;
            camera.backgroundColor=new Color(.109f,.296f,.31f);
            camera.nearClipPlane=.03f;
            var rt=RenderTexture.GetTemporary(1440,960,24,RenderTextureFormat.ARGB32);
            camera.targetTexture=rt;
            var image=new Texture2D(1440,960,TextureFormat.RGB24,false);
            var previous=RenderTexture.active;
            var water=GameObject.CreatePrimitive(PrimitiveType.Plane);
            water.transform.localScale=Vector3.one*150;
            var sea=new Material(Shader.Find("Universal Render Pipeline/Lit"));
            sea.SetColor("_BaseColor",new Color(.082f,.336f,.42f));
            sea.SetFloat("_Smoothness",.12f);
            water.GetComponent<MeshRenderer>().sharedMaterial=sea;
            Transform Get(string name)=>rig.Single(t=>t.name==name);
            float Grip(string name,int s,Transform oar)
            {
                Vector3 wrist=Get(name+"Hand").position;
                Vector3 index=Get(name+"HandIndex1").position;
                Vector3 thumb=Get(name+"HandThumb1").position;
                Vector3 d=(index-wrist).normalized;
                Vector3 across=Vector3.ProjectOnPlane(thumb-wrist,d).normalized;
                var grip=index+d*.004f-Vector3.Cross(d,across)*(.032f*s);
                return Vector3.Distance(grip,oar.TransformPoint(new Vector3(-s*.349f,0,0)));
            }
            int samples=0,singleSamples=0;
            float foldedBeam=0,activeBeam=0,minBlade=9,maxBlade=-9,minHandle=9,maxHandle=-9;
            var sweep=new StringBuilder("trial,railSide,stroke,phase,gripX,gripY,gripZ,bladeX,bladeY,bladeZ,storedMaxX,activeMaxX,gripError,legGap\n");
            var localOar= new[]{port,starboard}.ToDictionary(s=>s,s=>
            {
                var visual=s.GetComponentInChildren<MeshFilter>();
                var intoPivot=s.worldToLocalMatrix*visual.transform.localToWorldMatrix;
                return visual.sharedMesh.vertices.Select(p=>intoPivot.MultiplyPoint3x4(p)).ToArray();
            });
            float HalfBeam(Transform pivot)
            {
                var matrix=boat.worldToLocalMatrix*pivot.localToWorldMatrix;
                float outer=0;
                foreach(var vertex in localOar[pivot])
                    outer=Mathf.Max(outer,Mathf.Abs(matrix.MultiplyPoint3x4(vertex).x));
                return outer;
            }
            float lowest=10,highest=-10,contact=10,contactHigh=-10,maxGrip=0,minLeg=10,minBody=10,maxBoot=0,maxRestore=0;
            Bounds local=new Bounds();
            try
            {
                foreach((float l,float r,bool leftIn,bool rightIn) in new(float,float,bool,bool)[]{
                    (1,1,false,false),(-1,-1,false,false),(1,0,false,false),(0,1,false,false),(1,-1,false,false),(-1,1,false,false),
                    (.5f,.5f,false,false),(.25f,-.75f,false,false),(.25f,1,false,false),(-1,.375f,false,false),
                    (.75f,-.25f,false,false),(-.5f,-.5f,false,false),(0,0,false,false),(0,0,true,true),
                    (1,1,true,false),(1,1,false,true),(-1,-1,true,false),(-1,-1,false,true),(.25f,.25f,true,false),
                    (.25f,.25f,false,true),(-.64f,.75f,true,false),(.75f,-.64f,false,true),
                    (1,0,true,false),(0,1,false,true),(0,0,true,false),(0,0,false,true)})
                {
                    bool stowed=leftIn && rightIn;
                    bool single=leftIn!=rightIn;
                    for(int j=0;j<(stowed||l==0&&r==0?2:36);j++)
                    {
                        bool first=l==1&&r==1;
                        boat.SetPositionAndRotation(j%2==1&&!first?new Vector3(650,.02f,340):Vector3.zero,
                            j%2==1&&!first?Quaternion.Euler(4,73,-7):Quaternion.identity);
                        animation.SetTime((samples%240)/24.0);
                        graph.Evaluate(0);
                        var before=rig.Select(b=>b.localRotation).ToArray();
                        var beforeHip=viewer.rootBone.localPosition;
                        float phase=j*10*Mathf.Deg2Rad;
                        if(single)pose.Apply(phase,l,r,leftIn,rightIn);
                        else pose.Apply(phase,l,r,stowed);
                        float ankle=Mathf.Max(Vector3.Distance(Get("LeftFoot").position,boat.Find("LeftFoot").position),
                            Vector3.Distance(Get("RightFoot").position,boat.Find("RightFoot").position));
                        float grip=Mathf.Max(rightIn?0:Grip("Left",1,starboard),leftIn?0:Grip("Right",-1,port));
                        viewer.BakeMesh(baked,false);
                        var mat=boat.worldToLocalMatrix*Matrix4x4.TRS(viewer.transform.position,viewer.transform.rotation,Vector3.one);
                        var toHips=viewer.rootBone.worldToLocalMatrix*boat.localToWorldMatrix;
                        float heelL=9,heelR=9,butt=9,legs=9,body=9;
                        var points=baked.vertices;
                        var p1=port.worldToLocalMatrix*boat.localToWorldMatrix;
                        var p2=starboard.worldToLocalMatrix*boat.localToWorldMatrix;
                        for(int i=0;i<points.Length;i++)
                        {
                            var p=mat.MultiplyPoint3x4(points[i]);
                            local.Encapsulate(toHips.MultiplyPoint3x4(p));
                            if(foot[i] && sign[i]>0) heelL=Mathf.Min(heelL,p.y);
                            if(foot[i] && sign[i]<0) heelR=Mathf.Min(heelR,p.y);
                            if(thigh[i] && Mathf.Abs(p.x)<.19f && p.z>.15f && p.z<.4f) butt=Mathf.Min(butt,p.y);
                            if(hand[i])continue;
                            var q=(p.x>0?p2:p1).MultiplyPoint3x4(p);
                            float x=q.x*(p.x>0?1:-1);
                            float dx=x-Mathf.Clamp(x,-.414f,.691f);
                            float clearance=Mathf.Sqrt(dx*dx+q.y*q.y+q.z*q.z)-(x<-.265f?.018f:.025f);
                            if(thigh[i]) legs=Mathf.Min(legs,clearance);
                            body=Mathf.Min(body,clearance);
                        }
                        if(single)
                        {
                            singleSamples++;
                            int s=leftIn?1:-1;
                            var folded=leftIn?port:starboard;
                            var live=leftIn?starboard:port;
                            var pin=boat.Find(leftIn?"StarboardPin":"PortPin");
                            float stroke=leftIn?r:l;
                            float tucked=HalfBeam(folded);
                            float span=HalfBeam(live);
                            Check(tucked<.3792f && span<1.579f && Vector3.Distance(live.position,pin.position)<.0001f,
                                  "Oar handoff or clearance failed");
                            foldedBeam=Mathf.Max(foldedBeam,tucked);
                            activeBeam=Mathf.Max(activeBeam,span);
                            var oarFrame=boat.worldToLocalMatrix*live.localToWorldMatrix;
                            var handle=oarFrame.MultiplyPoint3x4(new Vector3(-s*.349f,0,0));
                            var tip=oarFrame.MultiplyPoint3x4(new Vector3(s*1.108f,0,0));
                            if(first)
                            {
                                minBlade=Mathf.Min(minBlade,tip.y);
                                maxBlade=Mathf.Max(maxBlade,tip.y);
                                minHandle=Mathf.Min(minHandle,handle.z);
                                maxHandle=Mathf.Max(maxHandle,handle.z);
                            }
                            sweep.AppendLine($"{samples},{(leftIn?"port":"starboard")},{stroke},{j*10},{handle.x:F5},{handle.y:F5},{handle.z:F5},{tip.x:F5},{tip.y:F5},{tip.z:F5},{tucked:F6},{span:F6},{grip:F6},{legs:F6}");
                            if(first && j%9==0)
                                Shot((leftIn?"port-stowed-":"starboard-stowed-")+j,new Vector3(s*1.34f,3.1f,-2.31f),
                                    new Vector3(s*.46f,.282f,0),36);
                        }
                        if(first&&!single&&j%9==0)
                        {
                            Shot("row-"+j,new Vector3(2.461f,1.955f,-3.391f),new Vector3(0,.364f,0),39);
                            Shot("side-"+j,new Vector3(3.6f,1.205f,.092f),new Vector3(0,.499f,0),34);
                        }
                        if(first&&!single&&j==9) Shot("seat",new Vector3(.131f,2.051f,-1.257f),new Vector3(0,.419f,.045f),39);
                        if(stowed&&j==0) Shot("stowed-crewed",new Vector3(2.156f,1.974f,-2.587f),new Vector3(0,.432f,0),34);
                        pose.Restore();
                        float drift=Vector3.Distance(beforeHip,viewer.rootBone.localPosition);
                        for(int i=0;i<rig.Length;i++)
                            drift=Mathf.Max(drift,1-Mathf.Abs(Quaternion.Dot(before[i],rig[i].localRotation)));
                        butt-=seat.localPosition.y;
                        lowest=Mathf.Min(lowest,heelL,heelR);
                        highest=Mathf.Max(highest,heelL,heelR);
                        contact=Mathf.Min(contact,butt);
                        contactHigh=Mathf.Max(contactHigh,butt);
                        minLeg=Mathf.Min(minLeg,legs);
                        minBody=Mathf.Min(minBody,body);
                        maxBoot=Mathf.Max(maxBoot,ankle);
                        maxGrip=Mathf.Max(maxGrip,grip);
                        maxRestore=Mathf.Max(maxRestore,drift);
                        csv.AppendLine($"{samples++},{j*10},{l},{r},{leftIn},{rightIn},{heelL:F6},{heelR:F6},{butt:F6},{grip:F6},{legs:F6},{body:F6},{ankle:F7},{drift:F9}");
                    }
                }
                player.gameObject.SetActive(false);
                boat.SetPositionAndRotation(Vector3.zero,Quaternion.identity);
                SkiffRowPose.Stow(boat);
                Shot("stowed",new Vector3(2.29f,1.995f,2.61f),new Vector3(0,.1f,0),29);
            }
            finally
            {
                pose.Restore();
                camera.targetTexture=null;
                RenderTexture.active=previous;
                RenderTexture.ReleaseTemporary(rt);
                graph.Destroy();
                Object.DestroyImmediate(baked);
                Object.DestroyImmediate(image);
                Object.DestroyImmediate(sea);
            }
            summary.AppendLine($"singleSamples={singleSamples} foldedHalfBeam={foldedBeam:F6} activeHalfBeam={activeBeam:F6}");
            summary.AppendLine($"fullPowerHandleZ=[{minHandle:F6},{maxHandle:F6}] fullPowerBladeTipY=[{minBlade:F6},{maxBlade:F6}]");
            File.WriteAllText(Path.Combine(Out,"side-sweep.csv"),sweep.ToString());
            Check(minBlade<-.09f && maxBlade>.015f && maxHandle-minHandle>.125f,"Insufficient stroke");
            summary.AppendLine($"samples={samples} heelY=[{lowest:F6},{highest:F6}] seatDelta=[{contact:F6},{contactHigh:F6}]");
            summary.AppendLine($"maxGrip={maxGrip:F6} maxAnkle={maxBoot:F6} minLegMargin={minLeg:F6} minBodyMargin={minBody:F6} maxRestore={maxRestore:F9}");
            summary.AppendLine($"Hips center={local.center:F6} extents={local.extents:F6}");
            File.WriteAllText(Path.Combine(Out,"skiff-check.txt"),summary.ToString());
            File.WriteAllText(Path.Combine(Out,"skiff-motion.csv"),csv.ToString());
            Debug.Log("[Skiff] "+summary);
            Check(maxBoot<.002f && maxGrip<.005f && maxRestore<.00001f && minBody>0 &&
                  lowest>.024f && highest<.026f && contact>-.006f && contactHigh<.006f,"Alignment error");

            void Shot(string name,Vector3 eye,Vector3 aim,float fov)
            {
                camera.transform.SetPositionAndRotation(eye,Quaternion.LookRotation(aim-eye));
                camera.fieldOfView=fov;
                for(int i=0;i<3;i++)camera.Render();
                RenderTexture.active=rt;
                image.ReadPixels(new Rect(0,0,1440,960),0,0);
                image.Apply();
                var png=image.EncodeToPNG();
                Check(png.Length>40000,"Blank shot");
                File.WriteAllBytes(Path.Combine(Out,"unity-"+name+".png"),png);
            }
        }
    }
}
#endif
