#if UNITY_EDITOR
using System;
using System.IO;
using System.Reflection;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Whalebone.Gameplay;
using Whalebone.Systems.Navigation;
using Object=UnityEngine.Object;

public static class CheckHarborRefit
{
    static string root,output;
    static Camera eye;
    static Transform ship;
    static HarborWalker walker;
    static SloopRig rig;
    static WeatherClock clock;
    static HarborFlotsam cargo;
    static bool large;
    static readonly List<string> metrics=new List<string>{"ship,refit,frame,lever,rod_y,water_dx,probes,hits,slide_overlap"};
    const BindingFlags Private=BindingFlags.NonPublic|BindingFlags.Instance;
    static T Get<T>(object target,string name)=>(T)target.GetType().GetField(name,Private).GetValue(target);
    static void Need(bool state,string error){if(!state)throw new InvalidOperationException(error);}
    static void Log(string text)
    {
        File.AppendAllText(Path.Combine(output,"check.txt"),text+"\n");
        Debug.Log("[RefitCheck] "+text);
    }
    static void Setup()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/InitialHarbor.unity");
        var controller=Object.FindFirstObjectByType<HarborVoyage>();
        ship=controller.transform;
        walker=Get<HarborWalker>(controller,"captain");
        ship.position=new Vector3(72,-.02f,55);
        eye=new GameObject("Refit review").AddComponent<Camera>();
        eye.nearClipPlane=.028f;
        eye.farClipPlane=630;
        eye.enabled=false;
        clock=new WeatherClock(68,9800,WeatherModel.Coastal);
        var frame=clock.Current;
        ship.GetComponent<HarborAtmosphere>().RenderFrame(frame,Get<Light>(controller,"sunlight"),eye);
        Get<HarborWater>(controller,"water").RenderFrame(frame,new SeaSampler(),ship.position,ship.right,0);
        var sail=Get<Transform>(controller,"sail");
        new FishingSail(sail).Render(0,0,frame.Tick);
        cargo=new HarborFlotsam();
    }

    static int PixelDelta(Color32[] a,Color32[] b)
    {
        int n=0;
        for(int i=0;i<a.Length;i++)
            if(Math.Abs(a[i].r-b[i].r)+Math.Abs(a[i].g-b[i].g)+Math.Abs(a[i].b-b[i].b)>53)n++;
        return n;
    }

    static Color32[] Frame(string name,Vector3 p,Vector3 aim,float fov)
    {
        const int w=1280,h=720;
        var buffer=RenderTexture.GetTemporary(w,h,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
        var prev=RenderTexture.active;
        eye.targetTexture=buffer;
        eye.transform.position=ship.TransformPoint(p);
        eye.transform.LookAt(ship.TransformPoint(aim));
        eye.fieldOfView=fov;
        foreach(var skin in ship.GetComponentsInChildren<SkinnedMeshRenderer>())if(skin.enabled){skin.enabled=false;skin.enabled=true;}
        eye.Render();
        eye.Render();
        RenderTexture.active=buffer;
        var image=new Texture2D(w,h,TextureFormat.RGB24,false);
        image.ReadPixels(new Rect(0,0,w,h),0,0);
        image.Apply();
        File.WriteAllBytes(Path.Combine(output,name+".png"),image.EncodeToPNG());
        var pixels=image.GetPixels32();
        Object.DestroyImmediate(image);
        eye.targetTexture=null;
        RenderTexture.active=prev;
        RenderTexture.ReleaseTemporary(buffer);
        return pixels;
    }

    static List<Vector3> Footprints()
    {
        var p=new List<Vector3>();
        if(large)
        {
            foreach(var line in File.ReadLines(Path.Combine(root,"temp/path.csv")).Skip(1))
            {
                var col=line.Split(',');
                var point=new Vector3(float.Parse(col[3],CultureInfo.InvariantCulture),1.2f,float.Parse(col[5],CultureInfo.InvariantCulture));
                if(Mathf.Abs(point.z)<=1.82f)p.Add(point);
            }
            for(int i=0;i<12;i++)p.Add(ship.InverseTransformPoint(rig.Station(i).position));
            p.Add(new Vector3(-4.8f,1.20f,0));
            for(int i=-5;i<=5;i++)p.Add(new Vector3(-5.07f,1.20f,i*.09f));
        }
        else
        {
            for(int i=0;i<42;i++)p.Add(new Vector3(-.86f,.51f,-.47f+.012f*i));
            for(int i=0;i<80;i++)p.Add(new Vector3(-1.12f+.033f*i,.51f,.07f));
            p.Add(new Vector3(.03f,.512f,-.41f));
            p.Add(new Vector3(1.04f,.512f,-.34f));
            p.Add(new Vector3(.42f,.512f,.38f));
            p.Add(new Vector3(1.23f,.512f,.38f));
            p.Add(new Vector3(-1.12f,.51f,0));
        }
        return p.Distinct().ToList();
    }

    static void ProbePhysical(TrialRefit kind)
    {
        string id=large?"sloop":"fishing";
        int count=ship.GetComponentsInChildren<Collider>(true).Length;
        var points=Footprints();
        var item=new HarborRefit(ship,kind,large);
        var instance=ship.Find("HarborRefit");
        Need(instance && !instance.GetComponentInChildren<Collider>(true),"unbound refit");
        Need(count==ship.GetComponentsInChildren<Collider>(true).Length,"collider change");
        var models=instance.GetComponentsInChildren<MeshRenderer>(true);
        Need(models.All(r=>r.sharedMaterial && r.sharedMaterial.shader.isSupported &&
            !ShaderUtil.ShaderHasError(r.sharedMaterial.shader)),"part shader");
        var pump=instance.Find("BilgePump");
        var arm=instance.Find("BilgePump/Handle");
        var rod=instance.Find("BilgePump/Piston");
        var spray=instance.Find("BilgePump/Spout/Discharge");
        var mats=Get<Material>(item,"material");
        var meshes=models.Select(r=>r.GetComponent<MeshFilter>().sharedMesh).ToArray();
        float yMin=99,yMax=-99;
        float minimum=float.PositiveInfinity;
        int errors=0;
        for(int i=0;i<(pump?51:1);i++)
        {
            var w=new WeatherClock(68,9800+i,WeatherModel.Coastal).Current;
            int kg=i==0?0:123;
            if (large) rig.Apply(.5, 36, (i-25)/25d);
            item.Draw(w,kg);
            if(pump)
            {
                Need(spray.gameObject.activeSelf==(i!=0),"outflow activation");
                yMin=Mathf.Min(yMin,rod.localPosition.y);
                yMax=Mathf.Max(yMax,rod.localPosition.y);
            }
            int collisions=0;
            foreach(var p in points)
            foreach(var r in models)
            {
                if(r.name=="Discharge")continue;
                var check=ship.TransformPoint(p+Vector3.up*.8f);
                var b=r.bounds;
                check.y=Mathf.Clamp(check.y,b.min.y,b.max.y);
                minimum=Mathf.Min(minimum,b.SqrDistance(check));
                if(b.SqrDistance(check)<.09f)collisions++;
            }
            int overlap=0;
            foreach(float heel in new[]{-45f,0f,45f})
            {
                cargo.OnDeck(ship,large,10,heel,w);
                var c=ship.Find("DeckCargo").GetComponent<MeshRenderer>().bounds;
                if(models.Any(r=>r.enabled && r.gameObject.activeInHierarchy && r.bounds.Intersects(c)))overlap++;
            }
            errors+=collisions+overlap;
            float reach=pump&&i>0?spray.GetComponent<MeshFilter>().sharedMesh.bounds.size.z:0;
            metrics.Add(FormattableString.Invariant($"{id},{kind},{i},{(arm?arm.localEulerAngles.z:0):F4},{(rod?rod.localPosition.y:0):F5},{reach:F4},{points.Count},{collisions},{overlap}"));
            if(pump && (i==0 || i==12 || i==37))
            {
                Vector3 p=large?new Vector3(-8.62f,2.45f,-2.07f):new Vector3(-3.53f,1.63f,1.36f);
                Vector3 aim=large?new Vector3(-6.81f,2.05f,-.38f):new Vector3(-2.03f,.895f,.883f);
                Frame(id+"-pump-"+i,p,aim,large?48:55);
            }
        }
        if(pump)
        {
            Need(yMax-yMin>.12f,"rod travel");
            item.Draw(clock.Current,0);
            Need(!spray.gameObject.activeSelf,"stale water jet");
            var rot=ship.localRotation;
            foreach(float heel in new[] {-35f,0f,35f})
            {
                ship.localRotation=rot*Quaternion.Euler(heel,0,0);
                item.Draw(clock.Current,39);
                Need(spray.gameObject.activeSelf && Vector3.Dot(spray.up,Vector3.up)>.999f,"Water followed heeling hull");
                var water=spray.GetComponent<MeshFilter>().sharedMesh;
                Need(water.vertices.All(v=>!float.IsNaN(v.sqrMagnitude) && !float.IsInfinity(v.sqrMagnitude)),"nonfinite pump water");
                var q=water.vertices;
                var ids=water.triangles;
                for(int i=0;i<ids.Length;i+=3)
                    Need(Vector3.Cross(q[ids[i+1]]-q[ids[i]],q[ids[i+2]]-q[ids[i]]).sqrMagnitude>1e-14f,"water geometry");
            }
            ship.localRotation=rot;
            Log(FormattableString.Invariant($"{id} rod travel={(yMax-yMin)*pump.localScale.x:F5} m, gravity and finite triangles checked at -35,0,+35"));
        }
        else Frame("rack",new Vector3(4.14f,2.26f,-1.51f),new Vector3(3f,1.57f,.02f),41);
        Log(FormattableString.Invariant($"{id} {kind} minimum deck probe distance {Mathf.Sqrt(minimum):F5} m"));
        Log($"{id} {kind} samples={points.Count} conflicts={errors} meshes={meshes.Length} triangles={meshes.Sum(m=>(int)m.GetIndexCount(0)/3)}");
        item.Dispose();
        item.Dispose();
        Need(!ship.Find("HarborRefit") && !mats && meshes.All(m=>!m),"stale pump or rack");
        File.WriteAllLines(Path.Combine(output,"physical.csv"),metrics);
    }

    static void CanvasCheck()
    {
        var parts=new[]{ship.Find("SloopRig/Visual/Main").GetComponent<SkinnedMeshRenderer>(),
            ship.Find("SloopRig/Visual/Jib").GetComponent<SkinnedMeshRenderer>()};
        var materials=parts.Select(r=>r.sharedMaterial).ToArray();
        var p=new Vector3(9,9,-24);
        var aim=new Vector3(1,6.6f,0);
        rig.Apply(1,18,0);
        var old=Frame("cloth-before",p,aim,37);
        var item=new HarborRefit(ship,TrialRefit.Sailcloth,true);
        Need(ship.Find("HarborRefit/Sailcloth"),"Missing canvas anchor");
        item.Draw(clock.Current,0);
        foreach(var skin in parts)
        {
            Log(skin.name+" materials="+string.Join(",",skin.sharedMaterials.Select(m=>m.name))+" submeshes="+skin.sharedMesh.subMeshCount);
            foreach(var message in ShaderUtil.GetShaderMessages(skin.sharedMaterials.Last().shader))
                Log("shader "+message.line+" "+message.message);
        }
        var now=Frame("cloth-after",p,aim,37);
        Need(parts.All(r=>r.sharedMaterials.Length==2 && r.sharedMaterials[1].name=="RefitCanvas" &&
            !ShaderUtil.ShaderHasError(r.sharedMaterials[1].shader)),"Missing canvas layer");
        Log("cloth changed pixels "+PixelDelta(old,now));
        var baked=new Mesh();
        for(int i=0;i<=50;i++)
        {
            float area=i/50f;
            rig.Apply(area,54,0);
            var captures=parts.SelectMany(r=>Enumerable.Range(0,2).Select(r.GetBlendShapeWeight)).ToArray();
            item.Draw(clock.Current,17);
            Need(captures.SequenceEqual(parts.SelectMany(r=>Enumerable.Range(0,2).Select(r.GetBlendShapeWeight))),"Overwrote base rig");
            foreach(var skin in parts){skin.BakeMesh(baked,false);Need(baked.vertexCount==skin.sharedMesh.vertexCount,"missing skin vertices");}
            if(i==0||i==25) Frame("cloth-"+i,p,aim,37);
        }
        Object.DestroyImmediate(baked);
        item.Dispose();
        Need(!ship.Find("HarborRefit") && parts.Select(r=>r.sharedMaterial).SequenceEqual(materials) &&
            parts.All(r=>r.sharedMaterials.Length==1),"did not restore original sails");
        rig.Apply(1,18,0);
        var after=Frame("cloth-restored",p,aim,37);
        int residual=PixelDelta(old,after);
        Log("cloth restore residual pixels "+residual);
        Need(PixelDelta(old,now)>1000 && residual<100,"cloth not visible or not removable");
    }

    public static void Run()
    {
        root=Path.GetFullPath(Path.Combine(Application.dataPath,"../.."));
        Need(File.Exists(Path.Combine(root,".fit-art")),"Isolated fixture required");
        string pass=File.ReadAllText(Path.Combine(root,"pass.txt")).Trim();
        Need(pass.Length>0 && pass.All(c=>char.IsLetterOrDigit(c)||c=='-'||c=='_'),"Invalid report name");
        output=Path.Combine(root,"report",pass);
        Need(!Directory.Exists(output),"New report directory required");
        Directory.CreateDirectory(output);
        File.WriteAllText(Path.Combine(output,"check.txt"),"");
        Setup();
        foreach(var kind in new[]{TrialRefit.None,TrialRefit.Sailcloth,TrialRefit.CargoRacks})
        {
            var ignored=new HarborRefit(ship,kind,false);
            Need(!ship.Find("HarborRefit"),"Installed invalid fitting");
            ignored.Dispose();
        }
        ProbePhysical(TrialRefit.BilgePump);
        cargo.Dispose();
        cargo=new HarborFlotsam();
        var prefab=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Ships/ship_sloop_v1.prefab");
        rig=SloopRig.Attach(ship,prefab,walker);
        large=true;
        rig.Apply(.5,36,0);
        ProbePhysical(TrialRefit.BilgePump);
        ProbePhysical(TrialRefit.CargoRacks);
        CanvasCheck();
        cargo.Dispose();
        Need(metrics.Skip(1).All(line=>line.EndsWith(",0,0",StringComparison.Ordinal)),"Inspect deck clearances");
        Log("REFIT PASS");
    }
}
#endif
