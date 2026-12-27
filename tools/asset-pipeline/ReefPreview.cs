#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Whalebone.Gameplay;
using Whalebone.Systems.Navigation;

public static class ReefPreview
{
    private const string Model = "Assets/Art/Models/Ships/ship_fishing_sail_v1.fbx";
    private static string Out;
    private static Transform boat, sail;
    private static Camera eye;
    private static SkinnedMeshRenderer cloth;
    private static FishingSail rig;
    private static readonly List<string> report = new List<string>();
    private static void Log(string text)
    {
        report.Add(text);
        File.WriteAllLines(Path.Combine(Out,"check.txt"),report);
        Debug.Log("Reef: "+text);
    }
    private static void Require(bool ok, string error)
    {
        if (!ok) throw new InvalidOperationException(error);
    }

    public static void Run()
    {
        var root = Path.GetFullPath(Path.Combine(Application.dataPath,"../.."));
        Require(File.Exists(Path.Combine(root,".sail-lab")), "Only run in disposable sail lab");
        Out = Path.Combine(root,"report");
        var model = AssetDatabase.LoadAssetAtPath<GameObject>(Model);
        var imported = model.GetComponentInChildren<SkinnedMeshRenderer>();
        Require(imported, "Should import as skinned");
        AssetDatabase.TryGetGUIDAndLocalFileIdentifier(imported, out string guid, out long id);
        var mesh = imported.sharedMesh;
        Log($"fbx {guid} renderer {id} vertices {mesh.vertexCount} triangles {mesh.GetIndexCount(0)/3} readable {mesh.isReadable}");
        Log("shapes "+string.Join(" ",Enumerable.Range(0,mesh.blendShapeCount).Select(mesh.GetBlendShapeName)));
        Log($"mesh bounds {mesh.bounds} graphics {SystemInfo.graphicsDeviceName}");
        EditorSceneManager.OpenScene("Assets/Scenes/InitialHarbor.unity");
        var voyage = UnityEngine.Object.FindFirstObjectByType<HarborVoyage>();
        boat = voyage.transform;
        var so = new SerializedObject(voyage);
        sail = (Transform)so.FindProperty("sail").objectReferenceValue;
        Require(sail, "Missing sail after reimport");
        cloth = sail.GetComponentInChildren<SkinnedMeshRenderer>();
        Require(cloth, "Missing sail renderer");
        var mat = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath("26ed6585370174348b1461a7b4359359"));
        Log($"sail {sail.name} position {sail.localPosition} rotation {sail.localRotation} scale {sail.localScale} material {AssetDatabase.GetAssetPath(cloth.sharedMaterial)}");
        Log($"cloth {cloth.name} rotation {cloth.transform.rotation} local bounds {cloth.localBounds}");
        Require(mat && mesh == cloth.sharedMesh, "Missing visual asset");
        Require(cloth.sharedMaterial == mat, "Ship atlas missing");
        var reference = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Editor/SailOriginal.fbx");
        var original = UnityEngine.Object.Instantiate(reference,sail.parent).transform;
        original.localPosition = sail.localPosition;
        original.localRotation = sail.localRotation;
        original.GetComponentInChildren<Renderer>().sharedMaterial = mat;
        Require(!new FishingSail(original).Render(.5f,5f,122), "Missing old renderer fallback");
        rig = new FishingSail(sail);
        Require(rig.Render(0f, 0f, 0), "Rig binding failed");
        Require(sail.GetComponentsInChildren<Collider>().Length == 0, "Unexpected sail collision");
        Log($"ship colliders {boat.GetComponentsInChildren<Collider>().Length} sail colliders 0");
        var light = (Light)so.FindProperty("sunlight").objectReferenceValue;
        var water = (HarborWater)so.FindProperty("water").objectReferenceValue;
        eye = new GameObject("Reef check").AddComponent<Camera>();
        eye.nearClipPlane=.04f;
        eye.farClipPlane=500;
        var weather = new WeatherClock(68,11250,WeatherModel.Coastal).Current;
        boat.GetComponent<HarborAtmosphere>().RenderFrame(weather,light,eye);
        water.RenderFrame(weather,new SeaSampler(),boat.position,boat.right,0);
        Log($"scene light tick {weather.Tick} local {weather.Hour} wind E {weather.WindEast} N {weather.WindNorth}");
        string[] labels = {"00","25","50","75","100"};
        Vector3 from = new Vector3(-2.5f,3.5f,8.9f), to = new Vector3(-.55f,2.92f,0f);
        for (int i=0; i<labels.Length; i++)
        {
            float area = i*.25f;
            if ((i&1) == 0)
            {
                cloth.enabled=false;
                original.gameObject.SetActive(true);
                original.localScale=new Vector3(1f,Mathf.Lerp(.045f,1f,area),1f);
                Shot("old-"+labels[i],from,to,43);
            }
            original.gameObject.SetActive(false);
            cloth.enabled=true;
            rig.Render(area, 5f, 11250);
            Shot("hoist-"+labels[i],from,to,43);
            if ((i&1)==0)
            {
                Shot("detail-"+labels[i],new Vector3(-2.8f,4.06f,-4.4f),new Vector3(-1f,4.06f,0f),42);
                Shot("helm-"+labels[i],new Vector3(-1.1f,2.10f,0),new Vector3(.7f,2.58f,0),70);
            }
        }
        var side = new Vector3(-5.8f,4.45f,-1.55f);
        var mid = new Vector3(-.91f,4.09f,0);
        foreach (int flow in new[]{-6,0,6})
        {
            rig.Render(1,flow,11250);
            Shot("wind-"+flow,side,mid,44);
        }
        rig.Render(1,6,11259);
        Shot("flutter",side,mid,44);
        Validate();
        Log("PASS");
    }

    private static void Validate()
    {
        var baked = new Mesh();
        var csv = new List<string>{"step,area,reef,arc,boundsX,boundsY,boundsZ,deck_gap_m"};
        Bounds envelope=cloth.localBounds;
        float min=100f;
        for (int i=0;i<=50;i++)
        {
            float area=i/50f;
            rig.Render(area, 6, 11250+i);
            cloth.BakeMesh(baked);
            var bounds=baked.bounds;
            Require(envelope.Contains(bounds.min) && envelope.Contains(bounds.max),"Visibility bounds too small");
            float clearance=2.62f+bounds.min.y-.489f;
            min=Mathf.Min(min,clearance);
            csv.Add(FormattableString.Invariant($"{i},{area:F3},{cloth.GetBlendShapeWeight(0):F4},{cloth.GetBlendShapeWeight(1):F4},{bounds.size.x:F5},{bounds.size.y:F5},{bounds.size.z:F5},{clearance:F6}"));
        }
        File.WriteAllLines(Path.Combine(Out,"sweep.csv"),csv);
        Vector3[] Sample(int wind, long tick)
        {
            rig.Render(1,wind,tick);
            cloth.BakeMesh(baked);
            return baked.vertices;
        }
        var up=Sample(6,11250);
        var down=Sample(-6,11250);
        var later=Sample(6,11259);
        var again=Sample(6,11250);
        float diff=0, jitter=0, replay=0;
        for (int i=0; i<up.Length; i++)
        {
            diff=Mathf.Max(diff,up[i].z-down[i].z);
            jitter=Mathf.Max(jitter,(later[i]-up[i]).magnitude);
            replay=Mathf.Max(replay,(again[i]-up[i]).magnitude);
        }
        Log($"51 poses minimum deck clearance {min:F6} m, wind reversal {diff:F6} m, flutter {jitter:F6} m, replay delta {replay:F9} m");
        Require(min>2.1f && diff>.47f && jitter>.012f && replay==0,"Geometry response outside expected range");
        UnityEngine.Object.DestroyImmediate(baked);
    }

    private static void Shot(string name, Vector3 position, Vector3 target,float fov)
    {
        const int w=1280,h=720;
        eye.transform.position=boat.TransformPoint(position);
        eye.transform.LookAt(boat.TransformPoint(target));
        eye.fieldOfView=fov;
        var rt=RenderTexture.GetTemporary(w,h,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
        var previous=RenderTexture.active;
        eye.targetTexture=rt;
        if (cloth.enabled) { cloth.enabled=false; cloth.enabled=true; }
        eye.Render();
        eye.Render();
        RenderTexture.active=rt;
        var image=new Texture2D(w,h,TextureFormat.RGB24,false);
        image.ReadPixels(new Rect(0,0,w,h),0,0);
        image.Apply();
        File.WriteAllBytes(Path.Combine(Out,name+".png"),image.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(image);
        eye.targetTexture=null;
        RenderTexture.active=previous;
        RenderTexture.ReleaseTemporary(rt);
    }
}
#endif
