using System;
using System.IO;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using Object = UnityEngine.Object;

/// <summary>A07-05 静态制作入口。在已有三岛初始场景的预留锚点下挂一个组合 Prefab。</summary>
public static class InstallForage
{
    internal const string Asset = "island_reef_forage_v1";
    const string Model = "Assets/Art/Models/Island/"+Asset+".fbx";
    const string Map = "Assets/Art/Textures/Island/"+Asset+"_albedo.png";
    const string Paint = "Assets/Art/Materials/Harbor/"+Asset+".mat";
    const string Prefab = "Assets/Prefabs/Island/"+Asset+".prefab";

    /// <summary>固定门禁只允许隔离副本显式导入，二次运行不会覆盖资产或添加重复采集点。</summary>
    public static void Build()
    {
        var scene = ForageCheck.Open();
        var anchor = ForageCheck.Anchor(scene);
        ForageCheck.Need(anchor.childCount==0 && !File.Exists(Prefab) && !File.Exists(Paint),
            "Requires empty ReefGatherPoint and unused output names");
        var model = (ModelImporter)AssetImporter.GetAtPath(Model);
        model.importAnimation = false;
        model.materialImportMode = ModelImporterMaterialImportMode.None;
        model.importNormals = ModelImporterNormals.Import;
        model.SaveAndReimport();
        var texture = (TextureImporter)AssetImporter.GetAtPath(Map);
        texture.sRGBTexture = true;
        texture.mipmapEnabled = true;
        texture.alphaSource = TextureImporterAlphaSource.None;
        texture.maxTextureSize = 1024;
        texture.anisoLevel = 4;
        texture.SaveAndReimport();
        var material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        material.SetTexture("_BaseMap",AssetDatabase.LoadAssetAtPath<Texture2D>(Map));
        material.SetColor("_BaseColor",Color.white);
        material.SetFloat("_Smoothness",.23f);
        material.SetFloat("_Metallic",0);
        AssetDatabase.CreateAsset(material,Paint);
        var source = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(Model));
        var root = new GameObject("ForageSet");
        // 仅保存对六个子网格的引用，保证锚点下的子节点路径不受 FBX 根名称变化影响。
        foreach (var filter in source.GetComponentsInChildren<MeshFilter>())
        {
            var t = filter.transform;
            ForageCheck.Need(Quaternion.Angle(t.rotation,Quaternion.identity)<.001f &&
                Vector3.Distance(t.lossyScale,Vector3.one)<.001f,"Unexpected FBX axes "+t.name+" "+t.eulerAngles);
            var node = new GameObject(t.name);
            node.transform.SetParent(root.transform,false);
            node.transform.localPosition = t.position;
            node.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
            node.AddComponent<MeshRenderer>().sharedMaterial = material;
            switch (t.name)
            {
                case "Firepit":
                    Circle(node,.504f,.063f,1.01f);
                    var marker = new GameObject("FireOrigin");
                    marker.transform.SetParent(node.transform,false);
                    marker.transform.localPosition = Vector3.up*.12f;
                    break;
                case "SpringRocks":
                    Circle(node,.672f,.21f,1.36f);
                    break;
                case "FruitTree":
                    Circle(node,.38f,.712f,1.64f);
                    break;
                case "DryBranches":
                    var box = node.AddComponent<BoxCollider>();
                    box.center = Vector3.up*.068f;
                    box.size = new Vector3(.397f,.142f,.24f);
                    break;
            }
        }
        Object.DestroyImmediate(source);
        var prefab = PrefabUtility.SaveAsPrefabAsset(root,Prefab);
        Object.DestroyImmediate(root);
        ForageCheck.Need(prefab,"Prefab creation failed");
        var patch = (GameObject)PrefabUtility.InstantiatePrefab(prefab,anchor);
        patch.name = "ForageSet";
        patch.transform.localPosition = Vector3.zero;
        patch.transform.localRotation = Quaternion.identity;
        PrefabUtility.RecordPrefabInstancePropertyModifications(patch);
        PrefabUtility.RecordPrefabInstancePropertyModifications(patch.transform);
        ForageCheck.Check(scene,false);
        EditorSceneManager.MarkSceneDirty(scene);
        if (!EditorSceneManager.SaveScene(scene)) throw new IOException("Scene save failed");
        AssetDatabase.SaveAssets();
        ForageCheck.Check(ForageCheck.Open(),true);
    }

    static void Circle(GameObject node,float radius,float middle,float height)
    {
        var c = node.AddComponent<CapsuleCollider>();
        c.center = Vector3.up*middle;
        c.height = height;
        c.radius = radius;
    }
}
