using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Whalebone.Gameplay;

/// <summary>只读枚举独立工程静态场景的地形、碰撞和材质资源。</summary>
public static class CoastInventory
{
    public static void Scan()
    {
        var dir = Directory.GetParent(Application.dataPath).Parent.FullName;
        if (!Application.isBatchMode || Application.isPlaying || !File.Exists(Path.Combine(dir, ".coast-install")))
            throw new InvalidOperationException("Requires marked isolated editor copy");
        var scene = EditorSceneManager.OpenScene("Assets/Scenes/InitialHarbor.unity");
        Physics.SyncTransforms();
        var beach = GameObject.Find("Beach").GetComponent<MeshCollider>();
        var output = new System.Text.StringBuilder();
        foreach (var root in scene.GetRootGameObjects())
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
        {
            if (t.IsChildOf(GameObject.Find("FishingBoat").transform) || t.GetComponentInParent<Canvas>()) continue;
            var id = t.parent ? t.parent.name + "/" + t.name : t.name;
            var rend = t.GetComponent<Renderer>();
            var col = t.GetComponent<Collider>();
            var surfaces = t.GetComponents<MonoBehaviour>();
            output.AppendLine($"{id} pos={t.position:F3} rot={t.eulerAngles:F2} scale={t.lossyScale:F3} " +
                (col ? $"collider={col.GetType().Name} {col.bounds} " : "") +
                (rend ? $"mat={rend.sharedMaterial?.name} {rend.bounds} " : "") + string.Join(",", surfaces.Select(s=>s?.GetType().Name)));
        }
        output.AppendLine($"BEACH {beach.sharedMesh.vertexCount} {beach.sharedMesh.bounds} uv={beach.sharedMesh.uv.Length}");
        for (int z = -3; z >= -26; z -= 1)
        {
            output.Append($"{z}: ");
            for (int x = -11; x <= 11; x++)
                output.Append(beach.Raycast(new Ray(new Vector3(x,20,z),Vector3.down), out var h, 30) ? $"{h.point.y:F2} " : "-- ");
            output.AppendLine();
        }
        var prop = new SerializedObject(UnityEngine.Object.FindFirstObjectByType<HarborWalker>()).FindProperty("walkable");
        for (int i=0;i<prop.arraySize;i++)
            output.AppendLine("walkable " + prop.GetArrayElementAtIndex(i).objectReferenceValue.name);
        File.WriteAllText(Path.Combine(dir, "report", "town.txt"), output.ToString());
    }
}
