#if UNITY_EDITOR
using System;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Media;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Playables;
using Whalebone.Gameplay;
using Whalebone.Systems.Navigation;
using Object=UnityEngine.Object;

public static class FeetAudit
{
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
    static HarborWalker walker;
    static HarborVoyage voyage;
    static Transform actor,boat,bar,keeper,helm;
    static SkinnedMeshRenderer captain,innkeeper;
    static List<string> rows=new List<string>{"surface,clip,frame,x,y,z,localLeft,localRight,groundLeft,groundRight,ankleL_x,ankleL_z,ankleR_x,ankleR_z,footYawL,footYawR,kneeL,kneeR,elbowL,elbowR,torsoYaw,headY,leftX,leftZ,rightX,rightZ"};
    static List<string> viewRows=new List<string>{"frame,offset,blockedL,blockedR,xL,yL,xR,yR,mouth,chin"};
    static string output;
    static Mesh baked;
    static List<Vector3> points=new List<Vector3>();
    static int[] indices;
    static bool[] left;
    static Dictionary<string,Transform> bones;
    static Collider[] support;
    static RaycastHit[] hits=new RaycastHit[16];
    static Action<AnimationClip,float> play;
    static Func<Vector3,bool> step;
    static Camera view,followCam;
    static CameraFollow follow;
    static AnimationClip idle,walk,run;
    static T Get<T>(object target,string field)=>(T)target.GetType().GetField(field,Flags).GetValue(target);
    static T W<T>(string field)=>Get<T>(walker,field);
    static string[] limbs={"Left","Right"};
    static string PathIn(string name)=>Path.Combine(output,name);
    static void Log(string line){File.AppendAllText(PathIn("info.txt"),line+"\n");Debug.Log("[feet] "+line);}
    static void Require(bool valid,string note){if(!valid)throw new InvalidOperationException(note);}
    static float Yaw(Vector3 value)=>Mathf.Atan2(value.x,value.z)*Mathf.Rad2Deg;
    static void Init()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/InitialHarbor.unity");
        walker=Object.FindFirstObjectByType<HarborWalker>();
        voyage=Object.FindFirstObjectByType<HarborVoyage>();
        actor=walker.transform;
        boat=voyage.transform;
        bar=Get<Transform>(voyage,"tavernBuilding");
        helm=W<Transform>("helm");
        support=W<Collider[]>("walkable");
        follow=W<CameraFollow>("follow");
        followCam=follow.GetComponent<Camera>();
        walker.Initialize(null);
        walker.StaffTavern(bar.Find("Anchors/Bartender"),bar.Find("Anchors/Greeter"),Get<Material>(voyage,"keeperUniform"));
        keeper=bar.Find("Anchors/Bartender/Innkeeper");
        captain=walker.Rig.Find("Human_Mesh/CaptainDisplay").GetComponent<SkinnedMeshRenderer>();
        innkeeper=keeper.Find("Human_Mesh/InnkeeperDisplay").GetComponent<SkinnedMeshRenderer>();
        bones=captain.bones.ToDictionary(t=>t.name);
        Log("bones "+string.Join(" ",bones.Keys));
        var weights=captain.sharedMesh.boneWeights;
        var verts=captain.sharedMesh.vertices;
        var bind=captain.sharedMesh.bindposes;
        var footRows=new List<string>{"bone,x,y,z"};
        for(int i=0;i<verts.Length;i++)
        {
            int b=weights[i].boneIndex0;
            var bone=captain.bones[b];
            if(!bone.name.Contains("Foot") && !bone.name.Contains("Toe"))continue;
            var q=bind[b].MultiplyPoint3x4(verts[i]);
            footRows.Add(FormattableString.Invariant($"{bone.name},{q.x:F7},{q.y:F7},{q.z:F7}"));
        }
        File.WriteAllLines(PathIn("foot-local.csv"),footRows);
        Log("Rig boot scale "+bones["LeftFoot"].lossyScale.ToString("F6"));
        left=weights.Select(w=>captain.bones[w.boneIndex0].name.StartsWith("Left",StringComparison.Ordinal)).ToArray();
        indices=Enumerable.Range(0,weights.Length).Where(i=>{
            string name=captain.bones[weights[i].boneIndex0].name;
            return name.Contains("Foot")||name.Contains("Toe");
        }).ToArray();
        Log($"sole samples {indices.Length} bar {bar.position} {bar.eulerAngles} helm {helm.localPosition} offset {W<Vector3>("modelOffset")}");
        baked=new Mesh();
        play=(Action<AnimationClip,float>)Delegate.CreateDelegate(typeof(Action<AnimationClip,float>),walker,typeof(HarborWalker).GetMethod("Play",Flags));
        step=(Func<Vector3,bool>)Delegate.CreateDelegate(typeof(Func<Vector3,bool>),walker,typeof(HarborWalker).GetMethod("TryStep",Flags));
        idle=W<AnimationClip>("idle");
        walk=W<AnimationClip>("walk");
        run=W<AnimationClip>("run");
        foreach(var clip in new[]{idle,walk,run})Log($"{clip.name.Split('|').Last()} {clip.frameRate} fps {clip.length}s");
        view=new GameObject("feet audit").AddComponent<Camera>();
        view.enabled=false;
        followCam.aspect=16f/9f;
        view.nearClipPlane=.035f;
        view.farClipPlane=470;
        var weather=new WeatherClock(68,35250,WeatherModel.Coastal).Current;
        boat.GetComponent<HarborAtmosphere>().RenderFrame(weather,Get<Light>(voyage,"sunlight"),view);
        Get<HarborWater>(voyage,"water").RenderFrame(weather,new SeaSampler(),boat.position,boat.right,0);
        foreach(var lamp in bar.Find("Lights").GetComponentsInChildren<Light>(true))
        {
            lamp.enabled=true;
            lamp.intensity=lamp.name=="BarLamp" ? 1.65f : lamp.name=="SignLamp" ? 1.05f : 1.25f;
        }
        Physics.SyncTransforms();
    }
    static float FootGap(Vector3 p)
    {
        const float reach=1.35f;
        int n=Physics.RaycastNonAlloc(p+actor.up*reach,-actor.up,hits,2f*reach,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore);
        float best=999;
        for(int j=0;j<n;++j) if(Array.IndexOf(support,hits[j].collider)>=0) best=Mathf.Min(best,hits[j].distance-reach);
        return best;
    }
    static void Sample(string surface,AnimationClip clip,int index,bool detail)
    {
        captain.BakeMesh(baked,false);
        baked.GetVertices(points);
        Matrix4x4 world=Matrix4x4.TRS(captain.transform.position,captain.transform.rotation,Vector3.one);
        Matrix4x4 local=actor.worldToLocalMatrix*world;
        if(surface=="bar" && index==0)
        {
            foreach(var name in new[]{"LeftUpLeg","RightUpLeg","LeftLeg","LeftFoot","LeftToeBase"})
            {
                var focus=bones[name];
                Log(clip.name+" "+name+" pos "+actor.InverseTransformPoint(focus.position).ToString("F4")+" local rot "+(Quaternion.Inverse(actor.rotation)*focus.rotation).eulerAngles.ToString("F3"));
            }
        }
        float l=999,r=999,gl=999,gr=999;
        Vector3 pl=Vector3.zero,pr=Vector3.zero;
        foreach(int i in indices)
        {
            var p=points[i];
            var v=local.MultiplyPoint3x4(p);
            if(left[i] && v.y<l){l=v.y;pl=v;}
            if(!left[i] && v.y<r){r=v.y;pr=v;}
            if(!detail && v.y>.18f)continue;
            float g=FootGap(world.MultiplyPoint3x4(p));
            if(left[i])gl=Mathf.Min(gl,g);else gr=Mathf.Min(gr,g);
        }
        Vector3 B(string name)=>actor.InverseTransformPoint(bones[name].position);
        float Bend(string side,string top,string middle,string end)
        {
            var root=B(side+top);
            var joint=B(side+middle);
            return Vector3.Angle(root-joint,B(side+end)-joint);
        }
        var a=B("LeftFoot");var b=B("RightFoot");
        var ca=Yaw(B("LeftToeBase")-a);var cb=Yaw(B("RightToeBase")-b);
        float kl=Bend("Left","UpLeg","Leg","Foot"),kr=Bend("Right","UpLeg","Leg","Foot");
        float el=Bend("Left","Arm","ForeArm","Hand"),er=Bend("Right","Arm","ForeArm","Hand");
        float chest=Yaw(Vector3.Cross(B("RightArm")-B("LeftArm"),Vector3.up));
        var x=actor.position;
        rows.Add(FormattableString.Invariant($"{surface},{clip.name.Split('|').Last()},{index},{x.x:F5},{x.y:F5},{x.z:F5},{l:F5},{r:F5},{gl:F5},{gr:F5},{a.x:F4},{a.z:F4},{b.x:F4},{b.z:F4},{ca:F2},{cb:F2},{kl:F2},{kr:F2},{el:F2},{er:F2},{chest:F2},{B("Head").y:F4},{pl.x:F4},{pl.z:F4},{pr.x:F4},{pr.z:F4}"));
    }
    static void Place(Vector3 p,Quaternion facing)
    {
        actor.SetParent(null,true);
        actor.SetPositionAndRotation(p,facing);
        Require(step(p),"No support at "+p);
    }
    static void Stable(string surface, Vector3 p,Quaternion facing)
    {
        Place(p,facing);
        foreach(var clip in new[]{idle,walk,run})
        {
            int frames=Mathf.RoundToInt(clip.length*clip.frameRate);
            for(int j=0;j<48;j++)play(clip,1/24f);
            for(int i=0;i<frames;i++)
            {
                play(clip,1/clip.frameRate);
                Sample(surface,clip,i,true);
                if(surface=="bar" && (i==0 || (clip!=idle && i==5)))
                {
                    Shot($"{surface}-{clip.name.Split('|').Last()}-{i}",actor.TransformPoint(-.65f,1.06f,-1.70f),actor.TransformPoint(0,.89f,0),55);
                    if(clip==idle) Shot("feet",actor.TransformPoint(-1f,.41f,-.70f),actor.TransformPoint(0,.21f,0),34);
                }
            }
        }
        Save();
    }
    static void Stairs(AnimationClip clip,bool up)
    {
        float start=up ? -4.82f : -2.69f;
        float sign=up?1f:-1f;
        float inc=clip==walk ? 1.65f/60f : 3.5f/60f;
        var pos=bar.TransformPoint(0,up?-.87f:0,start);
        Place(pos,bar.rotation*Quaternion.Euler(0,up?0f:180f,0));
        for(int i=0;i<90;i++)play(clip,1/60f);
        for(int i=0;i*inc<2.13f;i++)
        {
            var next=bar.TransformPoint(0,0,start+sign*i*inc);
            next.y=actor.position.y;
            Require(step(next),"Blocked stair "+i+" "+next);
            play(clip,1/60f);
            Sample(up?"up":"down",clip,i,true);
            if(clip==walk && (i==21 || i==31 || i==44 || i==59))
                Shot((up?"up":"down")+i,bar.TransformPoint(-2.4f,.37f,-4.4f),bar.TransformPoint(0,.22f,-3.81f),57);
        }
        Save();
    }
    static void CrossChecks()
    {
        foreach(float x in new[]{-.72f,.72f})
        foreach(int fps in new[]{30,120})
        foreach(var clip in new[]{walk,run})
        foreach(bool up in new[]{true,false})
        {
            float start=up?-4.82f:-2.69f;
            float inc=(clip==walk?1.65f:3.5f)/fps;
            Place(bar.TransformPoint(x,up?-.87f:0,start),bar.rotation*Quaternion.Euler(0,up?0:180,0));
            for(int j=0;j<90;j++)play(clip,1/60f);
            for(int i=0;i*inc<2.13f;i++)
            {
                var next=bar.TransformPoint(x,0,start+(up?1:-1)*i*inc);
                next.y=actor.position.y;
                Require(step(next),"Side lane blocked");
                play(clip,1f/fps);
                Sample((up?"up":"down")+fps+(x>0?"right":"left"),clip,i,true);
            }
        }
        Save();
    }

    static void StopChecks()
    {
        int i=0;
        foreach(float x in new[]{-.72f,0,.72f})
        foreach(bool up in new[]{false,true})
        foreach(var tread in support.Where(c=>c && c.name.StartsWith("Step",StringComparison.Ordinal)))
        foreach(float z in new[]{-.13f,0,.13f})
        {
            var at=tread.bounds.center+bar.right*x+bar.forward*z;
            at.y=tread.bounds.max.y;
            Place(at,bar.rotation*Quaternion.Euler(0,up?0:180,0));
            for(int j=0;j<32;j++)play(walk,1/60f);
            for(int j=0;j<36;j++)
            {
                play(idle,1/60f);
                if (j==2 || j==6 || j==12)Sample("stopping",idle,i*36+j,true);
            }
            Sample("stairs-idle",idle,i++,true);
        }
        Save();
    }

    static void Save()
    {
        File.WriteAllLines(PathIn("samples.csv"),rows);
        File.WriteAllLines(PathIn("sight.csv"),viewRows);
    }
    static void Shot(string name,Vector3 from,Vector3 to,float fov)
    {
        view.transform.position=from;
        view.transform.LookAt(to);
        view.fieldOfView=fov;
        Render(view,name);
    }
    static void Render(Camera eye,string name)
    {
        var prior=RenderTexture.active;
        var rt=RenderTexture.GetTemporary(1280,720,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
        eye.targetTexture=rt;
        captain.enabled=false;captain.enabled=true;
        eye.Render();
        eye.Render();
        RenderTexture.active=rt;
        var image=new Texture2D(1280,720,TextureFormat.RGB24,false);
        image.ReadPixels(new Rect(0,0,1280,720),0,0);
        image.Apply();
        File.WriteAllBytes(PathIn(name+".png"),image.EncodeToPNG());
        Object.DestroyImmediate(image);
        eye.targetTexture=null;
        RenderTexture.active=prior;
        RenderTexture.ReleaseTemporary(rt);
    }
    static void Sight()
    {
        Place(bar.Find("Anchors/BarService").position,bar.rotation);
        follow.Focus(actor,false);
        var camera=followCam.transform;
        var center=camera.position;
        var rotation=camera.rotation;
        var h=Array.FindIndex(innkeeper.bones,b=>b.name=="Head");
        var bind=innkeeper.sharedMesh.bindposes[h];
        for(int k=0;k<85;k++)play(idle,1/60f);
        for(int frame=0;frame<60;frame++)
        {
            play(idle,1/6f);
            var m=innkeeper.bones[h].localToWorldMatrix*bind;
            var l=m.MultiplyPoint3x4(new Vector3(-.0802f,1.5847f,-.0376f)/21.86f);
            var r=m.MultiplyPoint3x4(new Vector3(-.0802f,1.5847f,.0376f)/21.86f);
            captain.BakeMesh(baked,false);
            baked.GetVertices(points);
            var mat=Matrix4x4.TRS(captain.transform.position,captain.transform.rotation,Vector3.one);
            var toModel=mat.inverse;
            var triangles=baked.triangles;
            bool Hit(Vector3 eye)
            {
                var origin=toModel.MultiplyPoint3x4(camera.position);
                var dir=toModel.MultiplyPoint3x4(eye)-origin;
                for(int i=0;i<triangles.Length;i+=3)
                {
                    var a=points[triangles[i]];
                    var b=points[triangles[i+1]]-a;
                    var c=points[triangles[i+2]]-a;
                    var h=Vector3.Cross(dir,c);
                    float det=Vector3.Dot(b,h);
                    if(Mathf.Abs(det)<1e-10f)continue;
                    var s=origin-a;
                    float u=Vector3.Dot(s,h)/det;
                    if(u<0 || u>1)continue;
                    var q=Vector3.Cross(s,b);
                    float v=Vector3.Dot(dir,q)/det;
                    if(v<0 || v+u>1)continue;
                    float t=Vector3.Dot(c,q)/det;
                    if(t>0 && t<1)return true;
                }
                return false;
            }
            foreach(float offset in new[]{0f,.85f})
            {
                camera.SetPositionAndRotation(center+bar.right*offset,rotation);
                camera.LookAt(actor.position+Vector3.up*1.2f);
                var lp=followCam.WorldToViewportPoint(l);var rp=followCam.WorldToViewportPoint(r);
                bool blockedL=Hit(l),blockedR=Hit(r);
                bool mouth=Hit((l+r)*.5f-Vector3.up*.072f);
                bool chin=Hit((l+r)*.5f-Vector3.up*.117f);
                viewRows.Add(FormattableString.Invariant($"{frame},{offset},{blockedL},{blockedR},{lp.x:F5},{lp.y:F5},{rp.x:F5},{rp.y:F5},{mouth},{chin}"));
                if(frame==0)Render(followCam,$"sight-{offset*100:F0}");
            }
        }
        Save();
    }
    public static void Movie()
    {
        var root=Path.GetFullPath(Path.Combine(Application.dataPath,"../.."));
        Require(File.Exists(Path.Combine(root,".feet-lab")),"Need isolated project");
        output=Path.Combine(root,"report","motion");
        Directory.CreateDirectory(output);
        File.WriteAllText(PathIn("info.txt"),"");
        Init();
        const int width=1280,height=720;
        var rt=RenderTexture.GetTemporary(width,height,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
        var image=new Texture2D(width,height,TextureFormat.RGBA32,false);
        view.targetTexture=rt;
        view.fieldOfView=53;
        view.transform.position=bar.TransformPoint(-3.6f,.70f,-4.87f);
        view.transform.LookAt(bar.TransformPoint(0,.45f,-3.78f));
        var last=RenderTexture.active;
        try
        {
            var track = new VideoTrackAttributes {frameRate=new MediaRational(30),width=width,height=height,includeAlpha=false};
            using(var encoder=new MediaEncoder(PathIn("stair-pass.mp4"),track))
            foreach(bool up in new[]{true,false})
            {
                float z=up?-4.82f:-2.68f;
                var pos=bar.TransformPoint(0,up?-.87f:0,z);
                Place(pos,bar.rotation*Quaternion.Euler(0,up?0f:180f,0));
                for(int k=0;k<90;k++)play(idle,1/60f);
                for(int i=0;i<180;i++)
                {
                    bool walking=(i>=26 && i<66) || (i>=106 && i<144);
                    if(walking)
                    {
                        z+=(up?1:-1)*1.65f/60f;
                        var next=bar.TransformPoint(0,0,z);
                        next.y=actor.position.y;
                        Require(step(next),"Blocked live step "+i);
                    }
                    play(walking?walk:idle,1/60f);
                    Sample(up?"ascent":"descent",walking?walk:idle,i,true);
                    if((i&1)==0)continue;
                    captain.enabled=false;
                    captain.enabled=true;
                    view.Render();
                    if(i==1)view.Render();
                    RenderTexture.active=rt;
                    image.ReadPixels(new Rect(0,0,width,height),0,0);
                    image.Apply();
                    Require(encoder.AddFrame(image),"Encoder at "+i);
                    if(i==45 || i==91 || i==127)File.WriteAllBytes(PathIn((up?"up":"down")+i+".png"),image.EncodeToPNG());
                    RenderTexture.active=last;
                }
            }
            Log("PASS 2 x 180 substeps, 180 frames");
        }
        finally
        {
            Save();
            view.targetTexture=null;
            RenderTexture.active=last;
            RenderTexture.ReleaseTemporary(rt);
            Object.DestroyImmediate(image);
            Object.DestroyImmediate(baked);
            W<PlayableGraph>("motion").Destroy();
        }
    }

    public static void Run()
    {
        var root=Path.GetFullPath(Path.Combine(Application.dataPath,"../.."));
        Require(File.Exists(Path.Combine(root,".feet-lab")),"Need isolated project");
        output=Path.Combine(root,"report",File.ReadAllText(Path.Combine(root,"case.txt")).Trim());
        Directory.CreateDirectory(output);
        File.WriteAllText(PathIn("info.txt"),"");
        try
        {
            Init();
            Sight();
            Stable("bar",bar.TransformPoint(0,0,-.25f),bar.rotation);
            boat.rotation=Quaternion.Euler(7,0,12);
            Physics.SyncTransforms();
            Stable("deck",helm.position,boat.rotation*Quaternion.Euler(0,90,0));
            foreach(var clip in new[]{walk,run})
            {
                Stairs(clip,true);
                Stairs(clip,false);
            }
            StopChecks();
            CrossChecks();
            Log("PASS");
        }
        finally
        {
            Save();
            if(baked)Object.DestroyImmediate(baked);
            if(walker)
            {
                var graph=W<PlayableGraph>("motion");
                if(graph.IsValid())graph.Destroy();
            }
        }
    }
}
#endif
