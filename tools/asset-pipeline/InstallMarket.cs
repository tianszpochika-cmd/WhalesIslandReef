using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Whalebone.Gameplay;

/// <summary>只供隔离的场景制作副本显式运行。拒绝重复放置，不在打开工程时自动修改场景。</summary>
public static class InstallMarket
{
    private const string Asset = "prop_market_stall_v1";
    public static void Build()
    {
        var dir = Directory.GetParent(Application.dataPath).Parent.FullName;
        if (!File.Exists(Path.Combine(dir, ".market-install"))) throw new InvalidOperationException("No staging marker");
        const string geom = "Assets/Art/Models/Harbor/" + Asset + ".fbx";
        const string tex = "Assets/Art/Textures/Harbor/" + Asset + "_albedo.png";
        const string mat = "Assets/Art/Materials/Harbor/" + Asset + ".mat";
        var scene = EditorSceneManager.OpenScene("Assets/Scenes/InitialHarbor.unity");
        var boat = UnityEngine.Object.FindFirstObjectByType<HarborVoyage>();
        if (!boat || UnityEngine.Object.FindFirstObjectByType<MarketCounter>() || File.Exists(mat))
            throw new InvalidOperationException("Missing boat or market already present");
        var importer = (ModelImporter)AssetImporter.GetAtPath(geom);
        importer.importAnimation = false;
        importer.materialImportMode = ModelImporterMaterialImportMode.None;
        importer.importNormals = ModelImporterNormals.Import;
        importer.SaveAndReimport();
        var atlas = (TextureImporter)AssetImporter.GetAtPath(tex);
        atlas.textureType = TextureImporterType.Default;
        atlas.sRGBTexture = true;
        atlas.mipmapEnabled = true;
        atlas.alphaSource = TextureImporterAlphaSource.None;
        atlas.maxTextureSize = 2048;
        atlas.anisoLevel = 4;
        atlas.SaveAndReimport();
        var albedo = AssetDatabase.LoadAssetAtPath<Texture2D>(tex);
        var color = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        color.SetTexture("_BaseMap", albedo);
        color.SetColor("_BaseColor", Color.white);
        color.SetFloat("_Smoothness", .27f);
        color.SetFloat("_Metallic", 0);
        var root = new GameObject("PortMarket");
        var booth = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(geom), root.transform);
        var meshes = booth.GetComponentsInChildren<MeshFilter>();
        if (meshes.Length != 1 || !albedo || albedo.width != 2048) throw new InvalidOperationException("Unexpected mesh/texture");
        var renderer = meshes[0].GetComponent<MeshRenderer>();
        var b = renderer.bounds;
        Debug.Log($"[Market] local min={b.min:F4} max={b.max:F4} vertices={meshes[0].sharedMesh.vertexCount}");
        if ((b.min - new Vector3(-1.6f,-.04f,-.944f)).magnitude > .03f ||
            (b.max - new Vector3(1.6f,2.5946f,.95453f)).magnitude > .03f)
            throw new InvalidOperationException("Market scale or orientation differs from Blender spec");
        AssetDatabase.CreateAsset(color, mat);
        renderer.sharedMaterial = color;
        PrefabUtility.RecordPrefabInstancePropertyModifications(renderer);
        root.transform.SetPositionAndRotation(new Vector3(2.1f,.28f,-4.85f),Quaternion.Euler(0,90,0));
        var barrier = root.AddComponent<BoxCollider>();
        barrier.size = new Vector3(3.08f, 2.32f, 1.72f);
        barrier.center = new Vector3(0, 1.14f, .01f);
        var counter = root.AddComponent<MarketCounter>();
        var bound = new SerializedObject(boat);
        bound.FindProperty("market").objectReferenceValue = counter;
        bound.ApplyModifiedPropertiesWithoutUndo();
        EditorSceneManager.MarkSceneDirty(scene);
        if (!EditorSceneManager.SaveScene(scene)) throw new IOException("Market scene could not be saved");
        AssetDatabase.SaveAssets();
        EditorSceneManager.OpenScene(scene.path);
        var check = GameObject.Find("PortMarket");
        if (!check || check.GetComponentInChildren<MeshRenderer>().sharedMaterial != color ||
            new SerializedObject(UnityEngine.Object.FindFirstObjectByType<HarborVoyage>())
                .FindProperty("market").objectReferenceValue != check.GetComponent<MarketCounter>())
            throw new InvalidOperationException("Missing serialized stall references");
        Debug.Log("[Market] reload binding ok");
    }
}
