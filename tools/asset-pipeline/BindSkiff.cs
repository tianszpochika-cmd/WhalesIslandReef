using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Whalebone.Gameplay;

/// <summary>只在隔离编辑器副本中将已审查的纯视觉预制件绑定到航行控制器。</summary>
public static class BindSkiff
{
    public static void Attach()
    {
        var lab=Directory.GetParent(Application.dataPath).Parent.FullName;
        if (!Application.isBatchMode || Application.isPlaying || !File.Exists(Path.Combine(lab,".skiff-binding")))
            throw new InvalidOperationException("Not an isolated scene copy");
        const string scene="Assets/Scenes/InitialHarbor.unity";
        const string art="Assets/Prefabs/Ships/ship_skiff_v1.prefab";
        var asset=AssetDatabase.LoadAssetAtPath<GameObject>(art);
        if (!asset || asset.GetComponentsInChildren<Collider>(true).Length!=0 ||
            asset.GetComponentsInChildren<MonoBehaviour>(true).Length!=0) throw new InvalidDataException(art);
        foreach (var part in new[]{"Hull","PortOar","StarboardOar","PortPin","StarboardPin","Seat","Hip","LeftFoot","RightFoot"})
            if (!asset.transform.Find(part)) throw new InvalidDataException(part);
        var source=EditorSceneManager.OpenScene(scene);
        SerializedObject Ship() => new SerializedObject(UnityEngine.Object.FindFirstObjectByType<HarborVoyage>());
        var edit=Ship();
        var prefab=edit.FindProperty("skiffPrefab");
        if (prefab.objectReferenceValue && prefab.objectReferenceValue!=asset)
            throw new InvalidOperationException("Unexpected tender binding");
        prefab.objectReferenceValue=asset;
        var sounds=edit.FindProperty("oarSounds");
        if (sounds.arraySize!=0) throw new InvalidOperationException("Existing oar audio");
        sounds.arraySize=2;
        for (int i=0;i<2;i++)
        {
            var clip=AssetDatabase.LoadAssetAtPath<AudioClip>($"Assets/Audio/SFX/oar_splash_{i+1:00}.wav");
            if (!clip || clip.channels!=1 || clip.frequency!=48000) throw new InvalidDataException("oar clip");
            sounds.GetArrayElementAtIndex(i).objectReferenceValue=clip;
        }
        edit.ApplyModifiedPropertiesWithoutUndo();
        EditorSceneManager.MarkSceneDirty(source);
        if (!EditorSceneManager.SaveScene(source)) throw new IOException("Cannot save the staging scene");
        EditorSceneManager.OpenScene(scene);
        var check=Ship();
        if (check.FindProperty("oarSounds").arraySize!=2) throw new InvalidDataException("Missing audio");
        if (check.FindProperty("skiffPrefab").objectReferenceValue!=asset) throw new InvalidDataException("Binding missing on reload");
        Debug.Log("[Tender] Bound " + AssetDatabase.AssetPathToGUID(art));
    }
}
