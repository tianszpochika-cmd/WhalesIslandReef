using System;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using Whalebone.Gameplay;

/// <summary>只在标记过的隔离副本内绑定一次。保留原有行走表，并重新开场核对。</summary>
public static class BindTavern
{
    private const string Scene = "Assets/Scenes/InitialHarbor.unity";
    private const string House = "Assets/Prefabs/Island/house_port_tavern_v1.prefab";
    private const string Uniform = "Assets/Art/Materials/Harbor/crew_tavern_keeper_v1_detail.mat";
    public static void Attach()
    {
        string root=Directory.GetParent(Application.dataPath).Parent.FullName;
        if (!Application.isBatchMode || Application.isPlaying || !File.Exists(Path.Combine(root,".tavern-binding")))
            throw new InvalidOperationException("Isolated editor only");
        var scene=EditorSceneManager.OpenScene(Scene);
        var world=scene.GetRootGameObjects().Single(o=>o.name=="TownIsland").transform;
        var ship=new SerializedObject(UnityEngine.Object.FindFirstObjectByType<HarborVoyage>());
        var walker=new SerializedObject(UnityEngine.Object.FindFirstObjectByType<HarborWalker>());
        var fabric=AssetDatabase.LoadAssetAtPath<Material>(Uniform);
        var building=AssetDatabase.LoadAssetAtPath<GameObject>(House);
        if (!building || !fabric || world.Find("Tavern") || ship.FindProperty("tavernBuilding").objectReferenceValue)
            throw new InvalidOperationException("Missing assets or occupied site");
        // 保存原来的入沙量并避开门前灯牌。只移动实测碰到门廊的这一株。
        var palm=world.GetComponentsInChildren<Transform>(true).Single(t =>
            (t.name=="palm_coconut" || t.name=="palm_coconut_v1") &&
            Vector3.Distance(t.position,new Vector3(0,2.278844f,-16))<.04f);
        palm.position=new Vector3(-2.139824f,2.040926f,-17.07232f);
        PrefabUtility.RecordPrefabInstancePropertyModifications(palm);
        var house=((GameObject)PrefabUtility.InstantiatePrefab(building,world)).transform;
        house.name="Tavern";
        house.SetPositionAndRotation(new Vector3(6,3.41f,-18.2f),Quaternion.Euler(0,142,0));
        PrefabUtility.RecordPrefabInstancePropertyModifications(house.gameObject);
        PrefabUtility.RecordPrefabInstancePropertyModifications(house);
        var walk=walker.FindProperty("walkable");
        int n=walk.arraySize;
        var tiles=house.Find("Walkable").GetComponentsInChildren<BoxCollider>();
        if (tiles.Length!=5 || !house.Find("Anchors/BarService") || !house.Find("Anchors/Bartender") ||
            !house.Find("Anchors/Greeter") || house.Find("Lights").GetComponentsInChildren<Light>().Length!=3)
            throw new InvalidDataException("Incomplete tavern");
        walk.arraySize=n+tiles.Length;
        for (int i=0;i<tiles.Length;i++) walk.GetArrayElementAtIndex(n+i).objectReferenceValue=tiles[i];
        walker.ApplyModifiedPropertiesWithoutUndo();
        ship.FindProperty("tavernBuilding").objectReferenceValue=house;
        ship.FindProperty("keeperUniform").objectReferenceValue=fabric;
        ship.ApplyModifiedPropertiesWithoutUndo();
        EditorSceneManager.MarkSceneDirty(scene);
        if (!EditorSceneManager.SaveScene(scene)) throw new IOException("Staging scene not saved");
        var check=EditorSceneManager.OpenScene(Scene);
        var assigned=check.GetRootGameObjects().Single(o=>o.name=="TownIsland").transform.Find("Tavern");
        ship=new SerializedObject(UnityEngine.Object.FindFirstObjectByType<HarborVoyage>());
        walker=new SerializedObject(UnityEngine.Object.FindFirstObjectByType<HarborWalker>());
        walk=walker.FindProperty("walkable");
        if (!assigned || ship.FindProperty("tavernBuilding").objectReferenceValue!=assigned ||
            ship.FindProperty("keeperUniform").objectReferenceValue!=fabric || walk.arraySize!=n+5 ||
            Vector3.Distance(assigned.position,new Vector3(6,3.41f,-18.2f))>.0001f)
            throw new InvalidDataException("Tavern linkage lost");
        for (int i=n;i<walk.arraySize;i++)
            if (!(walk.GetArrayElementAtIndex(i).objectReferenceValue is BoxCollider floor) ||
                !floor.transform.IsChildOf(assigned.Find("Walkable"))) throw new InvalidDataException("Lost floor");
        Debug.Log($"[Tavern] Attached once. Floors {n} to {walk.arraySize}");
    }
}
