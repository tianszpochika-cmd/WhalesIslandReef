using System;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using Whalebone.Gameplay;

public static class BindYard
{
    public static void Attach()
    {
        var root=Directory.GetParent(Application.dataPath).Parent.FullName;
        if (!File.Exists(Path.Combine(root,".yard-binding")) || !File.Exists(Path.Combine(root,".voyage-lab")))
            throw new InvalidOperationException("Expected an isolated yard copy");
        var scene=EditorSceneManager.OpenScene("Assets/Scenes/InitialHarbor.unity");
        var town=scene.GetRootGameObjects().Single(g=>g.name=="TownIsland");
        var counter=town.GetComponentsInChildren<MarketCounter>(true).Single();
        var asset=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Ships/ship_sloop_v1.prefab");
        if (!asset || asset.GetComponentsInChildren<Renderer>(true).Length!=9 ||
            asset.GetComponentsInChildren<MonoBehaviour>(true).Length!=0)
            throw new InvalidOperationException("Expected a render-only sloop with nine mesh groups");
        var obj=new SerializedObject(counter);
        var slot=obj.FindProperty("shipyardSloop");
        if (slot==null || slot.objectReferenceValue && slot.objectReferenceValue!=asset)
            throw new InvalidOperationException("Shipyard slot conflict");
        if (slot.objectReferenceValue==asset) return;
        slot.objectReferenceValue=asset;
        obj.ApplyModifiedPropertiesWithoutUndo();
        EditorSceneManager.MarkSceneDirty(scene);
        if (!EditorSceneManager.SaveScene(scene)) throw new IOException("Could not save isolated scene");
        Debug.Log("[Shipyard] Bound display model to "+counter.name);
    }
}
