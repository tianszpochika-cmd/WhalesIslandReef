#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEditor;

public static class SloopBindings
{
    const string Model="Assets/Art/Models/Ships/ship_sloop_v1.fbx";
    const string Prefab="Assets/Prefabs/Ships/ship_sloop_v1.prefab";
    public static void Inspect()
    {
        var root=Path.GetFullPath(Path.Combine(Application.dataPath,"../.."));
        if(!File.Exists(Path.Combine(root,".sloop-game")))throw new InvalidOperationException("Isolated project only");
        var model=AssetDatabase.LoadAssetAtPath<GameObject>(Model);
        string[] lines=model.GetComponentsInChildren<Renderer>(true).Select(r=>
        {
            if(!AssetDatabase.TryGetGUIDAndLocalFileIdentifier(r,out string guid,out long id))
                throw new InvalidOperationException("Unknown model part "+r.name);
            return $"{r.name},{r.GetType().Name},{guid},{id}";
        }).ToArray();
        bool moving=lines.Any(s=>s.Contains("SkinnedMeshRenderer"));
        string dir=Path.Combine(root,"report");
        File.WriteAllLines(Path.Combine(dir,moving?"rig-ids.csv":"old-ids.csv"),lines);
        if(!moving)return;
        var old=File.ReadAllLines(Path.Combine(dir,"old-ids.csv")).Select(s=>s.Split(',')).ToDictionary(s=>s[0]);
        string text=File.ReadAllText(Prefab);
        foreach(var fields in lines.Select(s=>s.Split(',')))
        {
            var before=old[fields[0]];
            if(before[2]!=fields[2])throw new InvalidOperationException("FBX GUID changed");
            string was="fileID: "+before[3]+", guid: "+fields[2];
            string now="fileID: "+fields[3]+", guid: "+fields[2];
            if(text.Contains(was))text=text.Replace(was,now);
            if(!text.Contains(now))throw new InvalidOperationException("Missing override "+fields[0]);
        }
        if(text!=File.ReadAllText(Prefab))
        {
            File.WriteAllText(Prefab,text,new System.Text.UTF8Encoding(false));
            AssetDatabase.ImportAsset(Prefab,ImportAssetOptions.ForceSynchronousImport);
        }
        var ship=AssetDatabase.LoadAssetAtPath<GameObject>(Prefab);
        foreach(var r in ship.GetComponentsInChildren<Renderer>(true))
            if(!r.sharedMaterial || r.sharedMaterial.name!="ship_sloop_v1")
                throw new InvalidOperationException("Unbound ship atlas "+r.name);
        Debug.Log("[SloopRig] preserved original material and GUID");
    }
}
#endif
