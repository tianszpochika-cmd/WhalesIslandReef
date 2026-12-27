using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEditor;
using UnityEditor.SceneManagement;
using Whalebone.Gameplay;
using Whalebone.Systems.Navigation;
using Object = UnityEngine.Object;

/// <summary>仅编辑器静态验收。不进入 Play，也不调用航行启动、交易或存档接口。</summary>
public static class CoastAcceptance
{
    static void Require(bool valid,string message)
    {
        if (!valid) throw new InvalidOperationException(message);
    }

    internal static void Check(Scene scene,bool write)
    {
        Physics.SyncTransforms();
        var roots = scene.GetRootGameObjects();
        var all = roots.SelectMany(o => o.GetComponentsInChildren<Transform>(true)).ToArray();
        Require(all.Count(t=>t.GetComponent<HarborVoyage>()) == 1 && all.Count(t=>t.GetComponent<Camera>()) == 1 &&
            all.Count(t=>t.GetComponent<HarborWater>()) == 1 && all.Count(t=>t.GetComponent<HarborWalker>()) == 1 &&
            all.Count(t=>t.name == "Gangplank") == 1 && all.Count(t=>t.GetComponent<MarketCounter>()) == 2,
            "Duplicated dynamic objects");
        var ship = new SerializedObject(Object.FindFirstObjectByType<HarborVoyage>());
        var walker = new SerializedObject(Object.FindFirstObjectByType<HarborWalker>());
        var walks = walker.FindProperty("walkable");
        var floors = new HashSet<Collider>();
        for (int i=0;i<walks.arraySize;i++)
        {
            var col = walks.GetArrayElementAtIndex(i).objectReferenceValue as Collider;
            Require(col && floors.Add(col),"Broken or duplicate walkable");
        }
        var plank = GameObject.Find("Gangplank");
        Require(floors.Count == 18 && !plank.transform.parent && floors.Contains(plank.GetComponent<Collider>()) &&
            ship.FindProperty("gangplank").objectReferenceValue == plank.transform, "Gangplank or walkable drift");
        Require(ship.FindProperty("market").objectReferenceValue == GameObject.Find("PortMarket").GetComponent<MarketCounter>(),
            "Original market reference changed");
        Require(all.All(t=>GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject)==0),"Missing script");
        var report = new StringBuilder();
        report.AppendLine($"scene={scene.path} unity={Application.unityVersion} walkable={floors.Count} boat=1 camera=1 controller=1 sea=1 plank=1 markets=2");
        report.AppendLine("plank collider = "+plank.GetComponent<Collider>().GetInstanceID()+" same reference in walkable, outside islands");
        foreach (var site in IslandChart.All)
        {
            string name = site==IslandChart.Town ? "TownIsland" : site.HasMarket ? "VillageIsland" : "ReefIsland";
            var root = roots.Single(o=>o.name==name);
            var transforms = root.GetComponentsInChildren<Transform>();
            var surface = root.GetComponentsInChildren<Collider>().Where(c => floors.Contains(c)).ToArray();
            Require(surface.Length == (site.HasMarket ? 6 : 3) &&
                    surface.Count(c=>c is MeshCollider)==1, site.Id+" missing floors");
            var land = (MeshCollider)surface.Single(c=>c is MeshCollider);
            var deck = surface.Single(c=>c.name.EndsWith("Deck",StringComparison.Ordinal));
            var ramp = surface.Single(c=>c.name.EndsWith("Ramp",StringComparison.Ordinal));
            var bounds = deck.bounds;
            Require(Math.Abs(bounds.min.z-site.PierSouth)<.001 && Math.Abs(bounds.max.z-site.PierNorth)<.001 &&
                    Math.Abs(bounds.max.y-site.PierY)<.001 && Math.Abs(bounds.extents.x-site.PierHalfWidth)<.001 &&
                    Math.Abs(bounds.center.x-site.BerthX)<.001 && Math.Abs(ramp.bounds.center.z-site.RampZ)<.001,
                    site.Id+" dock bounds "+bounds);
            Require(Math.Abs(land.bounds.center.x-site.CenterX)<.001 && Math.Abs(land.bounds.center.z-site.CenterZ)<.001 &&
                    Math.Abs(land.bounds.extents.x-site.RadiusX-1)<.001 && Math.Abs(land.bounds.extents.z-site.RadiusZ-1)<.001,
                    site.Id+" terrain bounds "+land.bounds);
            Require(transforms.All(t=>!t.GetComponent<Camera>() && !t.GetComponent<HarborVoyage>() &&
                    !t.GetComponent<HarborWalker>() && t.name!="Gangplank"),"Dynamic reference inside "+name);
            var obstacles = transforms.Where(t=>t.name=="ph_rock_body" || t.name=="Pile" || t.name=="Bollard" ||
                t.name=="palm_coconut" || t.name=="palm_coconut_v1").ToArray();
            foreach (var t in obstacles) Require(t.GetComponent<Collider>() && t.GetComponent<Collider>().enabled,
                "Missing obstacle "+t.name+" "+t.position);
            var parts = root.GetComponentsInChildren<MeshRenderer>();
            Require(parts.All(m=>m.sharedMaterials.Length>0 && m.sharedMaterials.All(x=>x && x.shader && !x.shader.name.Contains("Error"))),
                site.Id+" material missing");
            int triangles = root.GetComponentsInChildren<MeshFilter>().Sum(f=>checked((int)f.sharedMesh.GetIndexCount(0)/3));
            report.AppendLine($"{site.Id} root={name} pivot={root.transform.position:F3} deck={bounds} ramp={ramp.bounds} terrain={land.bounds}");
            report.AppendLine($"renders={parts.Length} meshTriangles={triangles} trunk/stone/pile/bollard={obstacles.Length} floors={string.Join(",",surface.Select(c=>c.name))}");
            var foot = new Vector3((float)site.FootX,(float)site.PierY,(float)site.FootZ);
            var shore = new Vector3((float)site.LandingX,(float)site.LandingY,(float)site.LandingZ);
            var market = root.GetComponentInChildren<MarketCounter>();
            var house = root.transform.Find("Warehouse");
            Require((bool)market==site.HasMarket && (bool)house==site.HasMarket,"Unexpected market or warehouse");
            Walk(new[] { foot,shore },"pier");
            if (site.HasMarket)
            {
                var service = market.transform.TransformPoint(new Vector3(0,0,-1.7f));
                var origin = root.transform.position;
                Require(Vector3.Distance(market.transform.position,origin+new Vector3(2.1f,.28f,-8.3f)) < .001 &&
                        Quaternion.Angle(market.transform.rotation,Quaternion.Euler(0,90,0))<.01f,"Market drift");
                var target = market.transform.TransformPoint(new Vector3(0,1.3f,-.94f));
                Require(!Physics.Linecast(service+Vector3.up*1.4f,target,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore),
                        "Counter sight blocked");
                Walk(new[] { shore,service },"market");
                var approach = house.TransformPoint(new Vector3(0,0,-3.11f));
                var porch = house.TransformPoint(new Vector3(0,.36f,-1.47f));
                var bend = site==IslandChart.Town ? new Vector3(-.86f,0,-11.56f) : origin+new Vector3(-1f,0,-10.5f);
                Walk(new[] { shore,bend,approach,porch },"warehouse");
                var renderers = house.GetComponentsInChildren<MeshRenderer>();
                Require(renderers.Length==15 && renderers.All(r=>r.sharedMaterial.name==InstallCoasts.House),"Warehouse materials");
                report.AppendLine($"counter={market.name} objectFileId={GlobalObjectId.GetGlobalObjectIdSlow(market).targetObjectId} origin={market.transform.position:F3} service={service:F3} porch={porch:F3}");
            }
            else
            {
                var gathering = root.transform.Find("ReefGatherPoint").position;
                Walk(new[] { shore,gathering },"gather");
                report.AppendLine($"ReefGatherPoint={gathering:F3}");
            }

            // 按现有角色每次最多 7 cm 的步幅采样；探测范围、封路半径、最低干地高度均与 HarborWalker 对齐。
            void Walk(Vector3[] path,string id)
            {
                int samples = 0;
                float largest = 0;
                var p = path[0];
                foreach (int direction in new[] { 1,-1 })
                {
                    for (int seg=1;seg<path.Length;seg++)
                    {
                        var a = p;
                        var edge = path[direction>0 ? seg : path.Length-1-seg];
                        int n = Mathf.CeilToInt(Vector3.ProjectOnPlane(edge-p,Vector3.up).magnitude/.065f);
                        for (int j=0;j<=n;j++)
                        {
                            var q = Vector3.Lerp(a,edge,(float)j/n);
                            q.y = p.y;
                            var hits = Physics.RaycastAll(q+Vector3.up*.34f,Vector3.down,.72f,
                                Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore);
                            Require(hits.Length<=12 && hits.Any(h=>floors.Contains(h.collider)), $"{id} no support {q:F4}");
                            var hit = hits.Where(h=>floors.Contains(h.collider)).OrderBy(h=>h.distance).First();
                            q.y = hit.point.y;
                            Require(q.y>=.06f && IslandChart.ShoreAt(q.x,q.z)==site, $"Off chart {q:F4}");
                            var blocked = Physics.OverlapCapsule(q+Vector3.up*.32f,q+Vector3.up*1.5f,.23f,
                                Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore);
                            Require(blocked.Length<=16 && blocked.All(floors.Contains),
                                    $"{id} blocked {q:F4}: "+string.Join(",",blocked.Select(c=>c.name)));
                            largest = Mathf.Max(largest,Mathf.Abs(q.y-p.y));
                            samples++;
                            p = q;
                        }
                    }
                    if (direction==1) Require(Mathf.Abs(p.y-path.Last().y)<.012f,$"{id} end height {p:F4}");
                }
                report.AppendLine($"{id} start={path.First():F3} end={path.Last():F3} roundTripSamples={samples} maxStep={largest:F4}");
            }
        }
        if (write) File.WriteAllText(Path.Combine(InstallCoasts.Report,"coast-check.txt"),report.ToString());
        Debug.Log("[Coast] verified "+report);
    }
}

