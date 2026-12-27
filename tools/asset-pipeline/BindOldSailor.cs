using System;
using System.IO;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using Whalebone.Gameplay;

/// <summary>在独立场景副本中绑定材质、蒙皮和动态姓名牌。现有动作及默认人物不动。</summary>
public static class BindOldSailor
{
    private const string Scene = "Assets/Scenes/InitialHarbor.unity";
    public static void Bind() => Attach("crew_old_sailor_v1","veteran","Linen");
    public static void BindCaptain() => Attach("crew_captain_v1","captain","Coat");
    public static void BindTrader() => Attach("crew_trader_v1","trader","Apron");

    private static void Attach(string Name, string prefix, string cloth)
    {
        string root = Directory.GetParent(Application.dataPath).Parent.FullName;
        if (!Application.isBatchMode || !File.Exists(Path.Combine(root, ".sailor-binding")) ||
            Application.isPlaying) throw new InvalidOperationException("Expected an isolated editor copy");
        var scene = EditorSceneManager.OpenScene(Scene);
        var walker = UnityEngine.Object.FindFirstObjectByType<HarborWalker>();
        var edit = new SerializedObject(walker);
        var animated = ((Transform)edit.FindProperty("sailor").objectReferenceValue)
            .Find("Human_Mesh").GetComponent<SkinnedMeshRenderer>();
        var mesh = AssetDatabase.LoadAssetAtPath<Mesh>("Assets/Art/Models/Crew/"+Name+".asset");
        var linen = AssetDatabase.LoadAssetAtPath<Material>("Assets/Art/Materials/Harbor/"+Name+"_"+cloth.ToLowerInvariant()+".mat");
        var detail = AssetDatabase.LoadAssetAtPath<Material>("Assets/Art/Materials/Harbor/"+Name+"_detail.mat");
        var portrait = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Art/Textures/Crew/"+Name+"_portrait.png");
        if (!animated || !mesh || !linen || !detail || !portrait || mesh.subMeshCount != 2 ||
            mesh.vertexCount < 1000 || animated.bones.Length != mesh.bindposes.Length ||
            !linen.GetTexture("_BaseMap") || detail.GetTexture("_BaseMap") != linen.GetTexture("_BaseMap"))
            throw new InvalidOperationException("Sailor mesh or material mismatch");
        var old = animated.sharedMesh.bindposes;
        var next = mesh.bindposes;
        for (int i=0; i<old.Length; i++)
            if (old[i] != next[i]) throw new InvalidOperationException("Bind pose differs " + i);
        void Assign(string field, UnityEngine.Object value)
        {
            var slot = edit.FindProperty(field);
            if (slot.objectReferenceValue) throw new InvalidOperationException("Already bound " + field);
            slot.objectReferenceValue = value;
        }
        Assign(prefix+"Mesh", mesh);
        Assign(prefix+cloth, linen);
        Assign(prefix+"Detail", detail);
        Assign(prefix+"Portrait", portrait);
        edit.ApplyModifiedPropertiesWithoutUndo();
        EditorSceneManager.MarkSceneDirty(scene);
        if (!EditorSceneManager.SaveScene(scene)) throw new IOException("Save failed");
        EditorSceneManager.OpenScene(Scene);
        var check = new SerializedObject(UnityEngine.Object.FindFirstObjectByType<HarborWalker>());
        foreach (var field in new[]{prefix+"Mesh",prefix+cloth,prefix+"Detail",prefix+"Portrait"})
            if (!check.FindProperty(field).objectReferenceValue) throw new InvalidDataException(field);
        Debug.Log($"[{prefix}] bind ok {mesh.vertexCount} vertices, {old.Length} bones, sprite={portrait.name}");
    }
}
