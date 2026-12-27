#if UNITY_EDITOR
using System;
using System.IO;
using System.Text;
using System.Linq;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using Whalebone.Gameplay;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Ecology;

/// <summary>外部 Unity 场景内的生态观测。按连续船位和天气求姿态，镜头只用于观察。</summary>
public static class CheckPelagic
{
    private static Camera cam;
    private static HarborAtmosphere sky;
    private static HarborWater seaView;
    private static Light sun;
    private static HarborWildlife pool;
    private static SeaSampler sampler;
    private static Transform rod;
    private static string output;
    private static readonly StringBuilder rows=new StringBuilder("test,tick,track,x,y,z,stroke,offset,active,error\n");

    private static void Require(bool ok,string reason)
    {
        if (!ok) throw new InvalidOperationException(reason);
    }

    public static void Check()
    {
        string root=Path.GetFullPath(Path.Combine(Application.dataPath,"../.."));
        Require(File.Exists(Path.Combine(root,".voyage-lab")) && File.Exists(Path.Combine(root,".pelagic-lab")),
            "Marked external water replay only");
        string name=Environment.GetEnvironmentVariable("WIR_OBSERVE");
        Require(!string.IsNullOrEmpty(name) && name.All(char.IsLetterOrDigit),"Invalid report folder");
        output=Path.Combine(root,name);
        Require(!Directory.Exists(output),"Preserve older capture");
        Directory.CreateDirectory(output);
        var scene=EditorSceneManager.OpenScene("Assets/Scenes/InitialHarbor.unity");
        var ship=UnityEngine.Object.FindFirstObjectByType<HarborVoyage>();
        var bindings=new SerializedObject(ship);
        var source=(MarineCatalog)bindings.FindProperty("marineLife").objectReferenceValue;
        Require(source,"Missing scene catalog");
        sky=ship.GetComponent<HarborAtmosphere>();
        sun=(Light)bindings.FindProperty("sunlight").objectReferenceValue;
        seaView=(HarborWater)bindings.FindProperty("water").objectReferenceValue;
        pool=new HarborWildlife(source,scene,seaView);
        cam=new GameObject("SurveyEye").AddComponent<Camera>();
        cam.nearClipPlane=.05f;
        cam.farClipPlane=480;
        sampler=new SeaSampler();
        rod=ship.transform;
        var points=new AnimalPose[FaunaField.Capacity];
        foreach (var kind in new[]{AnimalKind.Humpback,AnimalKind.ReefShark,AnimalKind.Bottlenose})
        {
            bool found=false;
            double cx=kind==AnimalKind.ReefShark ? IslandChart.Islet.CenterX+58 : 125;
            double cz=kind==AnimalKind.ReefShark ? IslandChart.Islet.CenterZ-48 : 190;
            var b=new FishingBoat(cx,cz,90);
            if(kind==AnimalKind.Bottlenose)
            {
                b.Command(HelmSource.Player,VesselCommand.WeighAnchor);
                b.Command(HelmSource.Player,VesselCommand.Sail,1);
            }
            var clock=new WeatherClock(68,9450,WeatherModel.Coastal);
            for (int t=0;t<4000 && !found;t++,clock.Advance())
            {
                var now=clock.Current;
                b.Step(now,sampler);
                var input=new FaunaView(now,sampler,b.X,b.Z,b);
                int count=FaunaField.Sample(in input,points);
                if (kind==AnimalKind.Humpback && count==0)
                {
                    // 依次寻找可见鲸群的外海视点，迁徙轨迹始终由生态系统给出。
                    for(int k=1;k<7 && count==0;k++)
                    {
                        input=new FaunaView(now,sampler,125+70*k,210,b);
                        count=FaunaField.Sample(in input,points);
                    }
                }
                for(int i=0;i<count;i++)
                {
                    var p=points[i];
                    if (p.Kind!=kind || !p.Y.HasValue || kind==AnimalKind.Humpback && p.SurfaceOffset<.04 ||
                        kind==AnimalKind.Bottlenose && p.SurfaceOffset<.36) continue;
                    var point=new Vector3((float)p.X,(float)p.Y.Value,(float)p.Z);
                    var vesselPosition=new Vector3((float)b.X,(float)b.Height,(float)b.Z);
                    if (kind!=AnimalKind.Bottlenose) vesselPosition=new Vector3(-1000,-1000,-1000);
                    rod.SetPositionAndRotation(vesselPosition,Quaternion.Euler(0,(float)b.Heading-90,0));
                    Vector3 waterCenter=kind==AnimalKind.Bottlenose ? vesselPosition : point;
                    seaView.RenderFrame(now,sampler,waterCenter,rod.right,(float)b.Speed);
                    pool.Show(now,sampler,b,point);
                    var anchor=GameObject.Find("LocalMarineLife");
                    Require(anchor && anchor.transform.childCount<=6,"Track count");
                    var target=anchor.transform.Find("Marine-"+p.Kind+"-"+p.Track);
                    Require(target && target.gameObject.activeInHierarchy,"Missing marine renderer");
                    float error=Vector3.Distance(target.position,point);
                    Require(error<.0002f,"Render position differs from observation");
                    var forward=Quaternion.Euler(0,(float)p.Heading,0)*Vector3.forward;
                    var side=Vector3.Cross(Vector3.up,forward);
                    float length=(float)p.Length;
                    var offset=(side*.97f+forward*.46f+Vector3.up*.34f)*length;
                    if(kind==AnimalKind.ReefShark) offset.y=.92f*length;
                    cam.transform.position=point+offset;
                    cam.transform.LookAt(point);
                    sky.RenderFrame(now,sun,cam);
                    cam.fieldOfView=40;
                    foreach(var skin in anchor.GetComponentsInChildren<SkinnedMeshRenderer>())
                    {
                        skin.updateWhenOffscreen=true;
                        skin.enabled=false;
                        skin.enabled=true;
                    }
                    Take(kind.ToString());
                    rows.AppendLine(FormattableString.Invariant(
                        $"{p.Kind},{now.Tick},{p.Track},{point.x},{point.y},{point.z},{p.StrokePhase},{p.SurfaceOffset},{anchor.GetComponentsInChildren<Renderer>().Length},{error}"));
                    int id=target.GetInstanceID();
                    pool.Hide();
                    Require(!anchor.activeInHierarchy,"Hidden group still visible");
                    pool.Show(now,sampler,b,point);
                    Require(target.gameObject.activeInHierarchy && target.GetInstanceID()==id,"Duplicate after hide");
                    var next=clock.Next;
                    b.Step(next,sampler);
                    pool.Show(next,sampler,b,new Vector3(-900,0,-900));
                    Require(!anchor.activeInHierarchy,"Offsite group still visible");
                    found=true;
                    break;
                }
            }
            Require(found,"No eligible view for "+kind);
        }
        File.WriteAllText(Path.Combine(output,"visits.csv"),rows.ToString());
        Debug.Log("[Marine] World rendering, identity and exit passed");
    }

    public static void Coast()
    {
        string root=Path.GetFullPath(Path.Combine(Application.dataPath,"../.."));
        Require(File.Exists(Path.Combine(root,".voyage-lab")) && File.Exists(Path.Combine(root,".pelagic-lab")),
            "Marked external water replay only");
        string name=Environment.GetEnvironmentVariable("WIR_OBSERVE");
        Require(!string.IsNullOrEmpty(name) && name.All(char.IsLetterOrDigit),"Invalid report folder");
        output=Path.Combine(root,name);
        Require(!Directory.Exists(output),"Keep previous frames");
        Directory.CreateDirectory(output);
        var scene=EditorSceneManager.OpenScene("Assets/Scenes/InitialHarbor.unity");
        foreach (var obj in scene.GetRootGameObjects())
            if (obj.name=="ReefIsland" || obj.name=="VillageIsland") obj.SetActive(true);
        Physics.SyncTransforms();
        var ship=UnityEngine.Object.FindFirstObjectByType<HarborVoyage>();
        var bindings=new SerializedObject(ship);
        var source=(MarineCatalog)bindings.FindProperty("marineLife").objectReferenceValue;
        var shore=(LittoralCatalog)bindings.FindProperty("littoralLife").objectReferenceValue;
        var walker=(HarborWalker)bindings.FindProperty("captain").objectReferenceValue;
        Require(shore && source && walker,"Missing island bindings");
        sky=ship.GetComponent<HarborAtmosphere>();
        sun=(Light)bindings.FindProperty("sunlight").objectReferenceValue;
        seaView=(HarborWater)bindings.FindProperty("water").objectReferenceValue;
        pool=new HarborWildlife(source,scene,seaView,shore,walker);
        cam=new GameObject("ShoreEye").AddComponent<Camera>();
        cam.nearClipPlane=.009f;
        cam.farClipPlane=480;
        sampler=new SeaSampler();
        var b=new FishingBoat(0,3.45,90);
        var points=new AnimalPose[FaunaField.Capacity];
        var report=new StringBuilder("species,action,tick,x,y,z,normal_y,track\n");
        var observed=new System.Collections.Generic.HashSet<AnimalKind>();
        foreach (var kind in new[]{AnimalKind.GreenTurtle,AnimalKind.Iguana,AnimalKind.Macaw,
                                    AnimalKind.Manta,AnimalKind.HermitCrab})
        {
            bool village=kind==AnimalKind.Manta || kind==AnimalKind.HermitCrab;
            var site=village ? IslandChart.Village : IslandChart.Islet;
            b=new FishingBoat(0,3.45,90);
            bool roost=kind==AnimalKind.Macaw && name.EndsWith("Roost",StringComparison.Ordinal);
            var clock=new WeatherClock(68,roost?32000:9800,WeatherModel.Coastal);
            for(int step=0;step<2700;step++,clock.Advance())
            {
                var frame=clock.Current;
                b.Step(frame,sampler);
                var pos=new Vector3((float)site.CenterX,2,(float)site.CenterZ);
                var input=new FaunaView(frame,sampler,pos.x,pos.z,b);
                int count=FaunaField.Sample(in input,points);
                int found=Array.FindIndex(points,0,count,p=>p.Kind==kind);
                if(found<0)continue;
                AnimalPose pose=points[found];
                if(kind==AnimalKind.Manta && (pose.SurfaceOffset<.40 || pose.Action!=AnimalAction.Leap))continue;
                if(kind==AnimalKind.Macaw && (roost ? pose.Action!=AnimalAction.Perch :
                    pose.Action!=AnimalAction.Landward || pose.Y<6))continue;
                pool.Hide();
                Vector3 point=new Vector3((float)pose.X,0,(float)pose.Z);
                seaView.RenderFrame(frame,sampler,point,Vector3.forward,0);
                pool.Show(frame,sampler,b,pos);
                var animal=GameObject.Find("Marine-"+kind+"-"+pose.Track);
                if(!animal)continue;
                point=animal.transform.position;
                var travel=Quaternion.Euler(0,(float)pose.Heading,0);
                var forward=travel*Vector3.forward;
                var side=travel*Vector3.right;
                float height=kind==AnimalKind.GreenTurtle ? 1.3f : kind==AnimalKind.HermitCrab ? .64f : .48f;
                float size=(float)pose.Length;
                var delta=(side*1.18f+forward*.60f+Vector3.up*height)*size;
                if (roost)delta=new Vector3(.58f,.34f,-.71f);
                else if (kind==AnimalKind.Macaw || kind==AnimalKind.Manta)delta*=1.55f;
                Vector3 look=point+Vector3.up*(pose.Medium==AnimalMedium.Ground ? size*.1f : 0);
                cam.transform.position=look+delta;
                cam.transform.LookAt(look);
                cam.fieldOfView=37;
                sky.RenderFrame(frame,sun,cam);
                var skin=animal.GetComponentInChildren<SkinnedMeshRenderer>();
                skin.updateWhenOffscreen=true;
                skin.enabled=false;
                skin.enabled=true;
                Take(kind.ToString());
                report.AppendLine(FormattableString.Invariant(
                    $"{kind},{pose.Action},{frame.Tick},{point.x},{point.y},{point.z},{animal.transform.up.y},{pose.Track}"));
                File.WriteAllText(Path.Combine(output,"coast.csv"),report.ToString());
                observed.Add(kind);
                break;
            }
        }
        Require(observed.Count==5,"Missing visible species: "+string.Join(",",observed));
    }

    private static void Take(string name)
    {
        var last=RenderTexture.active;
        var buffer=RenderTexture.GetTemporary(1280,720,24,RenderTextureFormat.ARGB32);
        var tex=new Texture2D(1280,720,TextureFormat.RGB24,false);
        try
        {
            cam.targetTexture=buffer;
            cam.Render();
            RenderTexture.active=buffer;
            tex.ReadPixels(new Rect(0,0,1280,720),0,0);
            tex.Apply();
            File.WriteAllBytes(Path.Combine(output,name+".png"),tex.EncodeToPNG());
        }
        finally
        {
            cam.targetTexture=null;
            RenderTexture.active=last;
            RenderTexture.ReleaseTemporary(buffer);
            UnityEngine.Object.DestroyImmediate(tex);
        }
    }
}
#endif
