using System;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
using Whalebone.Gameplay;
using Whalebone.Systems.Navigation;
using Object = UnityEngine.Object;

/// <summary>A07-05 的静态测量入口。仅在标记过的隔离工程，禁止进入运行模式。</summary>
public static class ForageCheck
{
    internal const string ScenePath = "Assets/Scenes/InitialHarbor.unity";
    internal static string Repo => Directory.GetParent(Application.dataPath).Parent.FullName;
    internal static string Report => Path.Combine(Repo,"report");
    internal static void Need(bool ok,string why)
    {
        if (!ok) throw new InvalidOperationException(why);
    }

    internal static Scene Open()
    {
        Need(Application.isBatchMode && !Application.isPlaying && !EditorApplication.isPlayingOrWillChangePlaymode &&
             File.Exists(Path.Combine(Repo,".forage-install")), "Only a marked offline editor copy is supported");
        Directory.CreateDirectory(Report);
        return EditorSceneManager.OpenScene(ScenePath);
    }

    internal static Transform Anchor(Scene scene)
    {
        var root = scene.GetRootGameObjects().Single(o=>o.name=="ReefIsland");
        var t = root.transform.Find("ReefGatherPoint");
        Need(t && Vector3.Distance(t.position,new Vector3(255.9f,.628132f,446.4f))<.001f, "Anchor moved");
        return t;
    }

    /// <summary>只读记录原锚点、周围的实体与地形。</summary>
    public static void Survey()
    {
        var t = Anchor(Open());
        Physics.SyncTransforms();
        var lines = new StringBuilder();
        lines.AppendLine($"gather={t.position:F6}, fileID={GlobalObjectId.GetGlobalObjectIdSlow(t).targetObjectId}");
        foreach (var c in Physics.OverlapSphere(t.position,4)) lines.AppendLine($"{c.name} {c.bounds}");
        File.WriteAllText(Path.Combine(Report,"survey.txt"),lines.ToString());
    }


    /// <summary>重新打开已制作的场景，不开局，复验几何和交互净空。</summary>
    public static void Verify() => Check(Open(),true);

    internal static void Check(Scene scene,bool write)
    {
        Physics.SyncTransforms();
        var anchor = Anchor(scene);
        var hub = anchor.position;
        var set = anchor.Find("ForageSet");
        Need(anchor.childCount==1 && set && set.childCount==6 &&
            set.GetComponentsInChildren<MonoBehaviour>(true).Length==0,"Static root invalid");
        Need(set.localPosition.sqrMagnitude<1e-8f && set.rotation==Quaternion.identity,"Forage transform drift");
        var walker = new SerializedObject(Object.FindFirstObjectByType<HarborWalker>());
        var serialized = walker.FindProperty("walkable");
        var floors = Enumerable.Range(0,serialized.arraySize).Select(i=>
            serialized.GetArrayElementAtIndex(i).objectReferenceValue as Collider).ToArray();
        Need(floors.Length==18 && floors.All(c=>c) && floors.Distinct().Count()==18,"Walkable references changed");
        var sand = floors.Single(c=>c.name=="ReefBeach");
        var lines = new StringBuilder();
        lines.AppendLine($"Unity {Application.unityVersion} editor scene={scene.path}");
        lines.AppendLine($"anchor={hub:F6} local={anchor.localPosition:F6} walkable={floors.Length} all unchanged");
        int triangles = 0;
        foreach (var name in new[]{"SpringRocks","SpringWater","FruitTree","RipeFruit","DryBranches","Firepit"})
        {
            var t = set.Find(name);
            Need(t && t.gameObject.activeSelf && t.GetComponent<MeshRenderer>() &&
                t.GetComponent<MeshFilter>().sharedMesh,"Missing mesh "+name);
            var mat = t.GetComponent<MeshRenderer>().sharedMaterial;
            Need(mat && mat.name==InstallForage.Asset && mat.GetTexture("_BaseMap").width==1024,"Material mismatch");
            int count = (int)t.GetComponent<MeshFilter>().sharedMesh.GetIndexCount(0)/3;
            triangles += count;
            var q = t.position;
            Need(sand.Raycast(new Ray(q+Vector3.up,Vector3.down),out var foot,2) &&
                Mathf.Abs(foot.point.y-q.y)<.002f,"Root is off terrain "+t.name+" "+q+" "+foot.point);
            var to = new Vector3(q.x,0,q.z)-new Vector3(hub.x,0,hub.z);
            var v = name=="SpringWater" || name=="SpringRocks" ? .35f :
                name=="RipeFruit" || name=="FruitTree" ? 1.13f : .135f;
            bool clear = !Physics.Linecast(hub+Vector3.up*1.4f,q+Vector3.up*v,out var h,
                Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore) || h.transform.IsChildOf(set);
            Need(clear,"Blocked view "+name);
            var obstacle = t.GetComponent<Collider>();
            string type = obstacle ? obstacle.GetType().Name : "none";
            lines.AppendLine($"{name} center={q:F6} anchorXZ={to.magnitude:F4}m triangles={count} collider={type}");
        }
        var fire = set.Find("Firepit/FireOrigin");
        Need(fire && fire.childCount==0 && Vector3.Distance(fire.position,new Vector3(254.24f,.843f,447.28f))<.002f,
            "Fire effect pivot mismatch");
        Need(set.GetComponentsInChildren<Collider>(true).Length==4,"Missing resource obstruction");
        lines.AppendLine($"triangles={triangles} FireOrigin={fire.position:F6}, empty, no light or fire FX");
        // 按角色现有探地高度、阻挡半径实测。先检全需交互的地面，再测边界与从泊位往返的道路。
        int tested = 0;
        float rise = 0, height = 0;
        Vector3 Probe(Vector3 q,bool contact)
        {
            var candidates = Physics.RaycastAll(q+Vector3.up*.34f,Vector3.down,.72f,
                Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore);
            Need(candidates.Length<=12 && candidates.Any(c=>floors.Contains(c.collider)),"Floor missing "+q);
            var hit = candidates.Where(c=>floors.Contains(c.collider)).OrderBy(c=>c.distance).First();
            rise = Mathf.Max(rise,Mathf.Abs(hit.point.y-q.y));
            q.y = hit.point.y;
            var blocked = Physics.OverlapCapsule(q+Vector3.up*.32f,q+Vector3.up*1.5f,.23f,
                Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore);
            Need(blocked.Length<=16 && blocked.All(floors.Contains),"Path obstructed at "+q.ToString("F5")+" "+
                string.Join(",",blocked.Select(c=>c.name)));
            Need(q.y>=.06f && IslandChart.ShoreAt(q.x,q.z)==IslandChart.Islet,"Off shore "+q);
            if (contact)
            {
                height = Mathf.Max(height,Mathf.Abs(q.y-hub.y));
                Need(height<=.25f && hit.collider==sand && !Physics.Linecast(q+Vector3.up*1.4f,hub+Vector3.up*.71f,
                    Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore),"Interaction reach failed "+q);
            }
            tested++;
            return q;
        }
        for (int x=-20;x<=20;x++)
        for (int z=-20;z<=20;z++)
            if(x*x+z*z<=400) Probe(hub+new Vector3(x*.04f,0,z*.04f),true);
        var interior = tested;
        for (int i=0;i<360;i++)
            Probe(hub+Quaternion.Euler(0,i,0)*Vector3.forward*.8f,true);
        lines.AppendLine($"contact grid={interior} spacing=.04m edge={tested-interior} radius=.8m maxFootDelta={height:F5}m");
        var routeStart = tested;
        var site = IslandChart.Islet;
        var pier = new Vector3((float)site.FootX,(float)site.PierY,(float)site.FootZ);
        var beach = new Vector3((float)site.LandingX,(float)site.LandingY,(float)site.LandingZ);
        Vector3 current = pier;
        foreach (var target in new[]{beach,hub,beach,pier})
        {
            var start = current;
            int n = Mathf.CeilToInt(Vector3.Distance(start,target)/.06f);
            for (int j=0;j<=n;j++)
            {
                var q = Vector3.Lerp(start,target,(float)j/n);
                q.y = current.y;
                current = Probe(q,false);
            }
            Need(Vector3.Distance(current,target)<.005f,"Route end mismatch");
        }
        lines.AppendLine($"pier={pier:F4} landing={beach:F4} hub={hub:F4} roundTrip={tested-routeStart} maxStep={rise:F5}");
        if (write)
        {
            foreach (var name in new[]{"SpringWater","RipeFruit","DryBranches"})
            {
                var node = set.Find(name).gameObject;
                node.SetActive(false);
                Need(set.GetComponentsInChildren<MeshRenderer>().Length==5 &&
                    set.GetComponentsInChildren<Collider>().Length==(name=="DryBranches"?3:4),"Harvest visibility "+name);
                node.SetActive(true);
            }
            lines.AppendLine("hide/restore SpringWater, RipeFruit, DryBranches independently: passed");
            File.WriteAllText(Path.Combine(Report,"forage-check.txt"),lines.ToString());
        }
        Debug.Log("[Forage] verified "+lines);
    }
}
