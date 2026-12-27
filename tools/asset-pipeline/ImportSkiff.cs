using System;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;

/// <summary>A07-04。独立项目创建小艇资源，禁止向现有场景写入。</summary>
public static class ImportSkiff
{
    internal const string Model = "ship_skiff_v1";
    internal const string Port = "ship_skiff_port_v1";
    internal const string Starboard = "ship_skiff_starboard_v1";
    internal const string Ship = "Assets/Art/Models/Ships/";
    internal const string Map = "Assets/Art/Textures/Ships/"+Model+"_albedo.png";
    internal const string Paint = "Assets/Art/Materials/Harbor/"+Model+".mat";
    internal const string Prefab = "Assets/Prefabs/Ships/"+Model+".prefab";
    internal static string Lab => Directory.GetParent(Application.dataPath).Parent.FullName;

    internal static void Check(bool accepted,string why)
    {
        if (!accepted) throw new InvalidOperationException(why);
    }

    /// <summary>检查是否为专用副本和已有船长绑定，打开空白编辑器场景。</summary>
    public static void Inspect()
    {
        Check(Application.isBatchMode && !Application.isPlaying && !EditorApplication.isPlayingOrWillChangePlaymode &&
              File.Exists(Path.Combine(Lab,".skiff-art")),"Only a marked skiff art project is supported");
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
        var body=AssetDatabase.LoadAssetAtPath<Mesh>("Assets/Art/Models/Crew/crew_captain_v1.asset");
        Check(body && body.bindposes.Length==41,"No captain for scale checks");
        Debug.Log("[Skiff] independent staging check "+body.vertexCount);
    }


    /// <summary>创建独立的收桨预制体。不附加行为、相机、视角控制器或碰撞脚本。</summary>
    public static void Build()
    {
        Inspect();
        Check(!File.Exists(Prefab) && !File.Exists(Paint),"Expected empty staging paths");
        var texture=(TextureImporter)AssetImporter.GetAtPath(Map);
        texture.sRGBTexture=true;
        texture.mipmapEnabled=true;
        texture.maxTextureSize=2048;
        texture.anisoLevel=4;
        texture.alphaSource=TextureImporterAlphaSource.None;
        texture.SaveAndReimport();
        var mat=new Material(Shader.Find("Universal Render Pipeline/Lit"));
        mat.SetTexture("_BaseMap",AssetDatabase.LoadAssetAtPath<Texture2D>(Map));
        mat.SetFloat("_Metallic",0);
        mat.SetFloat("_Smoothness",.255f);
        mat.SetColor("_BaseColor",Color.white);
        Check(mat.GetTexture("_BaseMap").width==2048,"Invalid atlas");
        AssetDatabase.CreateAsset(mat,Paint);
        var root=new GameObject(Model);
        Transform Add(string name,float x,float y,float z)
        {
            var child=new GameObject(name).transform;
            child.SetParent(root.transform,false);
            child.localPosition=new Vector3(x,y,z);
            return child;
        }
        foreach(var id in new[]{Model,Port,Starboard})
        {
            var path=Ship+id+".fbx";
            var importer=(ModelImporter)AssetImporter.GetAtPath(path);
            importer.importAnimation=false;
            importer.materialImportMode=ModelImporterMaterialImportMode.None;
            importer.importNormals=ModelImporterNormals.Import;
            importer.SaveAndReimport();
            int s=id==Model?0:id==Port?-1:1;
            var pivot=Add(s==0?"Hull":s<0?"PortOar":"StarboardOar",0,0,0);
            var visual=(GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(path),pivot);
            var renderer=visual.GetComponentsInChildren<MeshRenderer>().Single();
            renderer.sharedMaterial=mat;
            PrefabUtility.RecordPrefabInstancePropertyModifications(renderer);
            Bounds b=renderer.bounds;
            Debug.Log($"[Skiff] {id} {b.min:F5} {b.max:F5}");
            if(s==0)
            {
                Check(Vector3.Distance(b.min,new Vector3(-.48f,-.16f,-1.08f))<.0002f &&
                    Vector3.Distance(b.max,new Vector3(.48f,.373f,1.08f))<.0002f,"Hull units");
                continue;
            }
            Check(Mathf.Abs(b.size.x-1.522f)<.0002f && Mathf.Sign(b.center.x)==s,"Oar axes");
            pivot.localPosition=new Vector3(s*.307f,.31f,-.396f);
            pivot.localRotation=Quaternion.AngleAxis(-s*90,Vector3.up)*Quaternion.AngleAxis(-90,Vector3.right);
            Add(s<0?"PortPin":"StarboardPin",s*.47f,.33f,-.06f);
        }
        Add("Seat",0,.205f,.275f);
        Add("Hip",0,.402f,.2865f);
        Add("LeftFoot",.12f,.09182f,-.458f);
        Add("RightFoot",-.12f,.09182f,-.458f);
        Check(PrefabUtility.SaveAsPrefabAsset(root,Prefab),"Cannot save skiff");
        UnityEngine.Object.DestroyImmediate(root);
        AssetDatabase.SaveAssets();
        var saved=AssetDatabase.LoadAssetAtPath<GameObject>(Prefab);
        Check(saved && saved.GetComponentsInChildren<MeshRenderer>(true).Length==3 &&
            saved.GetComponentsInChildren<MeshRenderer>(true).All(m=>m.sharedMaterial==mat),"Missing resources");
    }
}
