#if UNITY_EDITOR
using System;
using System.Linq;
using System.IO;
using System.Reflection;
using System.Globalization;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Playables;
using Whalebone.Gameplay;
using Whalebone.Systems.Navigation;
using Object=UnityEngine.Object;

/// <summary>只用于独立工程。创建可审查的纵帆船 prefab，在局部场景副本测尺度和甲板路线，不写场景。</summary>
public static class CheckSloop
{
    const string Name="ship_sloop_v1";
    const string Model="Assets/Art/Models/Ships/"+Name+".fbx";
    const string Texture="Assets/Art/Textures/Ships/"+Name;
    const string MaterialPath="Assets/Art/Materials/Harbor/"+Name+".mat";
    const string Prefab="Assets/Prefabs/Ships/"+Name+".prefab";
    const BindingFlags Fields=BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Public;
    const int VisualLayer=30;
    static string root,output;
    static Transform ship;
    static HarborWalker walker;
    static HarborVoyage original;
    static Camera eye;
    static List<string> route=new List<string>{"path,index,x,y,z,walk,solid,visual,gap"};
    static List<string> cameras=new List<string>{"name,x,y,z,aimX,aimY,aimZ,vertical_fov"};
    static int bad,total;
    static T Get<T>(object actor,string name)=>(T)actor.GetType().GetField(name,Fields).GetValue(actor);
    static void Set(string name,object item)=>typeof(HarborWalker).GetField(name,Fields).SetValue(walker,item);
    static string Out(string name)=>Path.Combine(output,name);
    static void Log(string line){File.AppendAllText(Out("unity.txt"),line+"\n");Debug.Log("[Sloop] "+line);}
    static void Need(bool valid,string text){if(!valid)throw new InvalidOperationException(text);}
    static float Number(string text)=>float.Parse(text,CultureInfo.InvariantCulture);
    static Vector3 Point(string[] row,int i)=>new Vector3(Number(row[i]),Number(row[i+1]),Number(row[i+2]));
    static IEnumerable<string[]> Rows(string name)=>File.ReadLines(Path.Combine(root,"work",Name+"_"+name+".csv")).Skip(1).Select(line=>line.Split(','));
    static Transform Child(Transform parent,string name)
    {
        var tr=new GameObject(name).transform;
        tr.SetParent(parent,false);
        return tr;
    }

    static Texture2D Surface(string suffix,bool normal)
    {
        string path=Texture+"_"+suffix+".png";
        var importer=(TextureImporter)AssetImporter.GetAtPath(path);
        importer.textureType=normal?TextureImporterType.NormalMap:TextureImporterType.Default;
        importer.sRGBTexture=!normal;
        importer.mipmapEnabled=true;
        importer.anisoLevel=4;
        importer.maxTextureSize=2048;
        importer.wrapMode=TextureWrapMode.Clamp;
        importer.textureCompression=TextureImporterCompression.CompressedHQ;
        importer.SaveAndReimport();
        var image=AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        Need(image && image.width==2048 && image.height==2048,"Missing texture "+suffix);
        Log($"{suffix} {image.width}x{image.height} {image.format} mips={image.mipmapCount} nativeBytes={UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(image)}");
        return image;
    }

    static void Bake()
    {
        var imp=(ModelImporter)AssetImporter.GetAtPath(Model);
        imp.importAnimation=false;
        imp.importCameras=false;
        imp.importLights=false;
        imp.isReadable=false;
        imp.meshCompression=ModelImporterMeshCompression.Off;
        imp.materialImportMode=ModelImporterMaterialImportMode.None;
        imp.SaveAndReimport();
        var mat=AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
        if(!mat)
        {
            var shader=Shader.Find("Universal Render Pipeline/Lit");
            Need(shader,"URP lit missing");
            mat=new Material(shader);
            AssetDatabase.CreateAsset(mat,MaterialPath);
        }
        var albedo=Surface("albedo",false);
        mat.SetTexture("_BaseMap",albedo);
        mat.SetTexture("_MainTex",albedo);
        mat.SetColor("_BaseColor",Color.white);
        mat.SetFloat("_Smoothness",.253f);
        mat.SetFloat("_Metallic",0);
        mat.SetTexture("_BumpMap",Surface("normal",true));
        mat.SetFloat("_BumpScale",.49f);
        mat.EnableKeyword("_NORMALMAP");
        EditorUtility.SetDirty(mat);
        var rootObject=new GameObject(Name);
        var model=(GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(Model));
        model.name="Visual";
        model.transform.SetParent(rootObject.transform,false);
        foreach(var renderer in model.GetComponentsInChildren<Renderer>(true))
            renderer.sharedMaterial=mat;
        var anchors=Child(rootObject.transform,"Anchors");
        foreach(var row in Rows("anchors"))
        {
            var point=Child(anchors,row[0]);
            point.localPosition=Point(row,1);
            point.localRotation=Quaternion.Euler(0,Number(row[4]),0);
        }
        var deck=Child(rootObject.transform,"Walkable");
        var solids=Child(rootObject.transform,"Obstacles");
        foreach(var row in Rows("boxes"))
        {
            var item=Child(row[1]=="deck"?deck:solids,row[0]);
            item.localPosition=Point(row,2);
            item.gameObject.AddComponent<BoxCollider>().size=Point(row,5);
        }
        PrefabUtility.SaveAsPrefabAsset(rootObject,Prefab,out bool ok);
        Need(ok,"Sloop prefab save failed");
        Object.DestroyImmediate(rootObject);
        AssetDatabase.SaveAssets();
        AssetDatabase.ImportAsset(Prefab,ImportAssetOptions.ForceSynchronousImport);
    }

    static Mesh Geometry(Renderer part)
    {
        var mesh=part is SkinnedMeshRenderer skin ? skin.sharedMesh : part.GetComponent<MeshFilter>()?.sharedMesh;
        Need(mesh && mesh.subMeshCount==1,"Missing mesh or material slot "+part.name);
        return mesh;
    }

    // SkinnedMeshRenderer.bounds 覆盖多种形态，量静态船高时只取 FBX 中性顶点。
    static Bounds RestBounds(Renderer part)
    {
        if (!(part is SkinnedMeshRenderer)) return part.bounds;
        var points=Geometry(part).vertices;
        Need(points.Length>0,"Empty neutral pose "+part.name);
        var matrix=part.transform.localToWorldMatrix;
        var bounds=new Bounds(matrix.MultiplyPoint3x4(points[0]),Vector3.zero);
        for(int i=1;i<points.Length;i++)bounds.Encapsulate(matrix.MultiplyPoint3x4(points[i]));
        return bounds;
    }

    static void Check()
    {
        var vessel=AssetDatabase.LoadAssetAtPath<GameObject>(Prefab);
        Need(vessel,"Prefab missing");
        ship=((GameObject)PrefabUtility.InstantiatePrefab(vessel)).transform;
        Need(ship.localScale==Vector3.one && ship.position==Vector3.zero,"Bad root");
        var render=ship.GetComponentsInChildren<Renderer>();
        Need(render.Length==9,"Expected nine visual parts");
        var meshes=render.Select(Geometry).ToArray();
        var neutral=render.ToDictionary(part=>part.name,RestBounds);
        var bounds=neutral.Values.First();
        foreach(var box in neutral.Values) bounds.Encapsulate(box);
        int triangles=meshes.Sum(m=>(int)m.GetIndexCount(0)/3);
        Log($"Unity {Application.unityVersion} {SystemInfo.graphicsDeviceName}");
        Log($"model {AssetDatabase.AssetPathToGUID(Model)} prefab {AssetDatabase.AssetPathToGUID(Prefab)}");
        Log($"triangles={triangles} visibleMeshes={meshes.Length} min={bounds.min.ToString("F6")} max={bounds.max.ToString("F6")}");
        foreach(var part in render)
        {
            Log($"{part.name} pivot={part.transform.position.ToString("F5")} scale={part.transform.lossyScale.ToString("F5")} min={neutral[part.name].min.ToString("F4")} max={neutral[part.name].max.ToString("F4")}");
            Need(part.sharedMaterial && AssetDatabase.GetAssetPath(part.sharedMaterial)==MaterialPath,"Missing material "+part.name);
            Need((part.transform.lossyScale-Vector3.one).sqrMagnitude<.0001f,"Nonuniform "+part.name);
        }
        Need(meshes.Length==9 && triangles==57768,"Unexpected topology");
        Need(Vector3.Distance(bounds.min,new Vector3(-7.5f,-1.6f,-2.1f))<.002f &&
            Vector3.Distance(bounds.max,new Vector3(10.5f,14.28f,2.1f))<.002f,"Scale drift");
        var anchors=ship.Find("Anchors");
        var deck=ship.Find("Walkable");
        var obstacles=ship.Find("Obstacles");
        Log($"anchors={anchors.childCount} deck={deck.childCount} solid={obstacles.childCount}");
        Need(anchors.childCount==40 && deck.childCount==11 && obstacles.childCount==15,"Marker count");
        foreach(var name in new[]{"Main","Jib","Tiller","Rudder"})
        {
            var visual=Array.Find(render,r=>r.name==name);
            Need(visual && Vector3.Distance(visual.transform.position,anchors.Find(name+"Pivot").position)<.001f,"Bad pivot "+name);
        }
        Need(Mathf.Abs(neutral["Main"].min.y-1.2f-2.28f)<.003f,"Boom clearance");
        if (File.Exists(Path.Combine(root,".sloop-game")))
        {
            var moving=render.OfType<SkinnedMeshRenderer>().ToArray();
            Need(moving.Length==3 && moving.All(r=>r.sharedMesh.blendShapeCount==
                (r.name=="Rig"?10:r.name=="Jib" || r.name=="Main"?2:-1)),"Invalid moving rig");
            // 活动帆版以实际 prefab 的站位为准，静态源 CSV 的十个站位已移至舷侧。
            File.WriteAllLines(Out("anchors.csv"),new[]{"name,x,y,z"}.Concat(anchors.Cast<Transform>()
                .Select(t=>FormattableString.Invariant($"{t.name},{t.localPosition.x:R},{t.localPosition.y:R},{t.localPosition.z:R}"))));
            File.WriteAllLines(Out("boxes.csv"),new[]{"name,kind"}.Concat(deck.Cast<Transform>().Select(t=>t.name+",deck"))
                .Concat(obstacles.Cast<Transform>().Select(t=>t.name+",solid")));
            using(var hash=System.Security.Cryptography.SHA256.Create())
                foreach(string path in new[]{Model,Prefab,MaterialPath,Texture+"_albedo.png",Texture+"_normal.png"})
                    Log("sha256 "+path+" "+BitConverter.ToString(hash.ComputeHash(File.ReadAllBytes(path))).Replace("-","").ToLowerInvariant());
        }
        Need(!ship.GetComponentInChildren<MeshCollider>(),"No decorative collider allowed");
        Need(!ship.GetComponentInChildren<MonoBehaviour>(),"Visual only");
        ship.position=new Vector3(46,-.02f,52);
    }

    static void Walk()
    {
        var deck=ship.Find("Walkable").GetComponentsInChildren<Collider>();
        var anchors=ship.Find("Anchors");
        var obstacles=ship.Find("Obstacles");
        var solids=obstacles.GetComponentsInChildren<Collider>();
        walker=Object.FindFirstObjectByType<HarborWalker>();
        walker.Initialize(null);
        Set("ship",ship);
        Set("helm",anchors.Find("Helm"));
        Set("walkable",deck);
        var step=(Func<Vector3,bool>)Delegate.CreateDelegate(typeof(Func<Vector3,bool>),walker,typeof(HarborWalker).GetMethod("TryStep",Fields));
        // 仅在检查场景临时添加外观查询面。先用实际 TryStep 跑代理，再独立对照可见细节。
        var probes=new List<(string path,int index,Vector3 at,bool passed)>();
        Vector3 P(float x,float z)=>new Vector3(x,1.20f,z);
        void Probe(string path,int num,Vector3 at,bool first)
        {
            var world=ship.TransformPoint(at);
            if(first) walker.transform.position=world;
            bool passed=step(world);
            if(passed && Vector3.Distance(walker.transform.position,world)>.004f)passed=false;
            probes.Add((path,num,at,passed));
        }
        void PathTest(string name,params Vector3[] samples)
        {
            int count=0;
            for(int i=0;i<samples.Length-1;i++)
            {
                int n=Mathf.CeilToInt(Vector3.Distance(samples[i],samples[i+1])/.06f);
                for(int j=i==0?0:1;j<=n;j++)
                {
                    Probe(name,count,Vector3.Lerp(samples[i],samples[i+1],j/(float)n),count==0);
                    count++;
                }
            }
        }
        Physics.SyncTransforms();
        for(int i=1;i<=12;i++) Probe("crew",i,anchors.Find("Crew"+i.ToString("00")).localPosition,true);
        Probe("lookout",0,anchors.Find("BowWatch").localPosition,true);
        foreach(float s in new[]{-1f,1f})
        {
            string side=s>0?"Port":"Starboard";
            var start=anchors.Find("Gate"+side).localPosition;
            PathTest(side+"Fore",start,P(-1.15f,0),P(.771f,0),P(.771f,s*.745f),
                P(3.961f,s*.745f),P(3.961f,0));
            PathTest(side+"Aft",start,P(-1.15f,0),P(-2.03f,0),P(-2.03f,s*.81f),
                P(-3.96f,s*.81f),P(-3.96f,0),P(-4.8f,0));
            Log($"route {side} atHelm={walker.AtHelm}");
        }
        var temps=new List<MeshCollider>();
        // 登船后船长也是 ship 的子节点，只查询模型自身。
        foreach(var part in ship.Find("Visual").GetComponentsInChildren<Renderer>())
        {
            part.gameObject.layer=VisualLayer;
            var collider=part.gameObject.AddComponent<MeshCollider>();
            collider.sharedMesh=Geometry(part);
            temps.Add(collider);
        }
        Physics.SyncTransforms();
        foreach(var sample in probes)
        {
            Vector3 p=ship.TransformPoint(sample.at);
            var hits=Physics.OverlapCapsule(p+Vector3.up*.319f,p+Vector3.up*1.75f,.30f);
            var block=string.Join("+",hits.Where(c=>c.transform.IsChildOf(obstacles)).Select(c=>c.name));
            var visual=string.Join("+",hits.Where(c=>c.gameObject.layer==VisualLayer).Select(c=>c.name));
            float gap=1;
            foreach(var floor in deck)
                if(floor.Raycast(new Ray(p+Vector3.up*.12f,Vector3.down),out var hit,.24f))gap=Mathf.Min(gap,Mathf.Abs(hit.point.y-p.y));
            if(!sample.passed || block!="" || visual!="" || gap>.003f)bad++;
            total++;
            var v=sample.at;
            route.Add(FormattableString.Invariant($"{sample.path},{sample.index},{v.x:F5},{v.y:F5},{v.z:F5},{sample.passed},{block},{visual},{gap:F6}"));
        }
        File.WriteAllLines(Out("routes.csv"),route);
        foreach(var temp in temps)
        {
            temp.gameObject.layer=0;
            Object.DestroyImmediate(temp);
        }
        Log($"walk probes {total} conflicts={bad} diameter=.60 height=2.05");
        walker.transform.SetPositionAndRotation(anchors.Find("Helm").position,Quaternion.Euler(0,90,0));
        walker.Move(null);
    }

    static void Frame(string label,Vector3 from,Vector3 to,float angle)
    {
        const int width=1440,height=900;
        var rt=RenderTexture.GetTemporary(width,height,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
        var old=RenderTexture.active;
        eye.targetTexture=rt;
        eye.transform.position=ship.TransformPoint(from);
        eye.transform.LookAt(ship.TransformPoint(to));
        eye.fieldOfView=angle;
        eye.Render();
        eye.Render();
        RenderTexture.active=rt;
        var image=new Texture2D(width,height,TextureFormat.RGB24,false);
        image.ReadPixels(new Rect(0,0,width,height),0,0);
        image.Apply();
        File.WriteAllBytes(Out(label+".png"),image.EncodeToPNG());
        Object.DestroyImmediate(image);
        eye.targetTexture=null;
        RenderTexture.active=old;
        RenderTexture.ReleaseTemporary(rt);
        cameras.Add(FormattableString.Invariant($"{label},{from.x},{from.y},{from.z},{to.x},{to.y},{to.z},{angle}"));
    }

    static void Pictures()
    {
        eye=new GameObject("Sloop study").AddComponent<Camera>();
        eye.nearClipPlane=.05f;
        eye.farClipPlane=700;
        var sun=Get<Light>(original,"sunlight");
        var water=Get<HarborWater>(original,"water");
        var sky=original.GetComponent<HarborAtmosphere>();
        var sea=new SeaSampler();
        var weather=new WeatherClock(68,9800,WeatherModel.Coastal).Current;
        sky.RenderFrame(weather,sun,eye);
        water.RenderFrame(weather,sea,ship.position,ship.right,0);
        Log($"daylight {weather.Daylight:F5} tick {weather.Tick} weather {weather.Kind} local {weather.Hour:F2}");
        Frame("unity-broadside",new Vector3(8,9,-23),new Vector3(.95f,6.89f,0),37);
        Frame("unity-stern",new Vector3(-16.2f,8.9f,-15.2f),new Vector3(-.7f,6f,0),47);
        Frame("unity-port",new Vector3(7,7,22),new Vector3(.84f,6.88f,0),39);
        Frame("unity-deck",new Vector3(-8.3f,4.21f,-3.65f),new Vector3(-.28f,1.80f,0),45);
        Frame("unity-helm",new Vector3(-4.49f,2.84f,0),new Vector3(4.9f,2.21f,0),54);
        Frame("unity-stitch",new Vector3(.15f,8.02f,-2.16f),new Vector3(-.32f,7.85f,.2f),53);
        File.WriteAllLines(Out("cameras.csv"),cameras);
    }
    public static void Run()
    {
        root=Path.GetFullPath(Path.Combine(Application.dataPath,"../.."));
        bool current=File.Exists(Path.Combine(root,".sloop-game"));
        Need(current || File.Exists(Path.Combine(root,".sloop-lab")),"Only run on disposable copy");
        var model=AssetDatabase.LoadAssetAtPath<GameObject>(Model);
        Need(model && current==(model.GetComponentInChildren<SkinnedMeshRenderer>(true)!=null),
            "Use .sloop-game for the active rig, .sloop-lab for the static source");
        output=current?Path.Combine(root,"report","current-sloop"):Path.Combine(root,"report");
        Directory.CreateDirectory(output);
        File.WriteAllText(Out("unity.txt"),"");
        try
        {
            if(!current) Bake(); // 不用静态站位覆盖已装好活动帆的 prefab。
            EditorSceneManager.OpenScene("Assets/Scenes/InitialHarbor.unity");
            original=Object.FindFirstObjectByType<HarborVoyage>();
            Check();
            Walk();
            Pictures();
            Need(bad==0,"Inspect route report");
            Log("SLOOP PASS");
        }
        finally
        {
            if(walker)
            {
                var graph=Get<PlayableGraph>(walker,"motion");
                if(graph.IsValid())graph.Destroy();
            }
        }
    }
}
#endif