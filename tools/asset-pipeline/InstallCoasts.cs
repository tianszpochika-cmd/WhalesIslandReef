using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Whalebone.Gameplay;
using Whalebone.Systems.Navigation;
using Object = UnityEngine.Object;

/// <summary>A07-04.2。只在有明确标记的隔离工程手动制作三岛，成品场景无需安装器或启动回调。</summary>
public static class InstallCoasts
{
    internal const string ScenePath = "Assets/Scenes/InitialHarbor.unity";
    internal const string House = "house_port_warehouse_v1";
    const string Models = "Assets/Art/Models/Island/";
    const string HousePath = "Assets/Prefabs/Island/" + House + ".prefab";
    internal static string Workspace => Directory.GetParent(Application.dataPath).Parent.FullName;
    internal static string Report => Path.Combine(Workspace, "report");

    internal static void Guard()
    {
        if (!Application.isBatchMode || Application.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode ||
            !File.Exists(Path.Combine(Workspace, ".coast-install")))
            throw new InvalidOperationException("Use an isolated, marked batch-mode project");
        Directory.CreateDirectory(Report);
    }

    /// <summary>以已放置初始镇市场的单港场景为输入，仅保存成功验证的结果。</summary>
    public static void Build()
    {
        Guard();
        var scene = EditorSceneManager.OpenScene(ScenePath);
        if (scene.GetRootGameObjects().Any(o => o.name == "TownIsland" || o.name == "VillageIsland" ||
            o.name == "ReefIsland") || !GameObject.Find("PortMarket") || !GameObject.Find("Dock/Gangplank") ||
            File.Exists(HousePath) || IslandChart.All.Count != 3)
            throw new InvalidOperationException("Expected fresh single-port scene and original chart");
        PrepareWarehouse();
        var added = new List<Collider>();
        var dock = GameObject.Find("Dock").transform;
        var beach = GameObject.Find("Beach").GetComponent<MeshRenderer>();
        var market = GameObject.Find("PortMarket");
        var plank = dock.Find("Gangplank");
        // 跳板只受现有航行控制器控制，切换镇岸可见性时不能一起消失。
        plank.SetParent(null, true);
        var town = Root("TownIsland", IslandChart.Town);
        var landscape = new[] {"Beach", "Dock", "PortMarket", "ph_rock", "ph_grass", "ph_flower", "palm_coconut"};
        foreach (var go in scene.GetRootGameObjects().Where(go => landscape.Contains(go.name)))
        {
            go.transform.SetParent(town, true);
            if (PrefabUtility.IsPartOfPrefabInstance(go)) PrefabUtility.RecordPrefabInstancePropertyModifications(go.transform);
            if (go.name == "ph_rock") StoneCollision(go);
        }
        Warehouse(town, new Vector3(-4.7f,1.87f,-15.1f),180,added);
        foreach (var site in new[]{ IslandChart.Village, IslandChart.Islet })
        {
            var root = Root(site.HasMarket ? "VillageIsland" : "ReefIsland", site);
            var terrain = Beach(site,root,beach.sharedMaterial);
            added.Add(terrain);
            Pier(site,root,dock,added);
            Physics.SyncTransforms();
            if (site.HasMarket)
            {
                // 只复制静态柜台和原 MarketCounter。商户、授权与跳板继续由运行时的唯一控制器绑定。
                if (market.GetComponentsInChildren<MonoBehaviour>(true).Length != 1 ||
                    !market.GetComponent<MarketCounter>()) throw new InvalidOperationException("Unexpected market scripts");
                var booth = Object.Instantiate(market,root,false);
                booth.name = "VillageMarket";
                booth.transform.localPosition = market.transform.localPosition;
                Warehouse(root,root.position + new Vector3(-5,.91f,-14.5f),168,added);
            }
            Vegetation(site,root,terrain);
        }
        var walker = new SerializedObject(Object.FindFirstObjectByType<HarborWalker>());
        var walkable = walker.FindProperty("walkable");
        if (walkable.arraySize != 6 || added.Count != 12) throw new InvalidOperationException("Walkable input drift");
        foreach (var surface in added)
        {
            walkable.arraySize++;
            walkable.GetArrayElementAtIndex(walkable.arraySize-1).objectReferenceValue = surface;
        }
        walker.ApplyModifiedPropertiesWithoutUndo();
        Physics.SyncTransforms();
        CoastAcceptance.Check(scene, false);
        EditorSceneManager.MarkSceneDirty(scene);
        if (!EditorSceneManager.SaveScene(scene)) throw new IOException("Could not save island scene");
        AssetDatabase.SaveAssets();
        CoastAcceptance.Check(EditorSceneManager.OpenScene(ScenePath),true);
    }

    static Transform Root(string name, IslandSite site)
    {
        var t = new GameObject(name).transform;
        t.position = new Vector3((float)site.BerthX,0,(float)site.BerthZ);
        return t;
    }

    static GameObject Node(Transform parent,string name)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent,false);
        return go;
    }

    static GameObject Instance(string path,Transform parent)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (!prefab) throw new FileNotFoundException(path);
        return (GameObject)PrefabUtility.InstantiatePrefab(prefab,parent);
    }

    static BoxCollider Box(Transform parent,string name,Vector3 center,Vector3 size)
    {
        var col = Node(parent,name).AddComponent<BoxCollider>();
        col.center = center;
        col.size = size;
        return col;
    }

    static void PrepareWarehouse()
    {
        const string model = Models+House+".fbx";
        const string texture = "Assets/Art/Textures/Island/"+House+"_albedo.png";
        const string matPath = "Assets/Art/Materials/Harbor/"+House+".mat";
        if (File.Exists(matPath)) throw new IOException(matPath+" already present");
        var importer = (ModelImporter)AssetImporter.GetAtPath(model);
        importer.importAnimation = false;
        importer.materialImportMode = ModelImporterMaterialImportMode.None;
        importer.importNormals = ModelImporterNormals.Import;
        importer.SaveAndReimport();
        var atlas = (TextureImporter)AssetImporter.GetAtPath(texture);
        atlas.sRGBTexture = true;
        atlas.mipmapEnabled = true;
        atlas.alphaSource = TextureImporterAlphaSource.None;
        atlas.maxTextureSize = 2048;
        atlas.anisoLevel = 4;
        atlas.SaveAndReimport();
        var color = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        color.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(texture));
        color.SetColor("_BaseColor", Color.white);
        color.SetFloat("_Smoothness",.24f);
        color.SetFloat("_Metallic",0);
        AssetDatabase.CreateAsset(color,matPath);
        var root = new GameObject(House);
        var modelRoot = Instance(model,root.transform);
        var parts = modelRoot.GetComponentsInChildren<MeshRenderer>();
        if (parts.Length != 15 || color.GetTexture("_BaseMap").width != 2048)
            throw new InvalidOperationException("Warehouse import is incomplete");
        var bounds = parts[0].bounds;
        foreach (var part in parts)
        {
            bounds.Encapsulate(part.bounds);
            part.sharedMaterial = color;
            PrefabUtility.RecordPrefabInstancePropertyModifications(part);
        }
        var door = parts.Single(p => p.name == "door_east");
        Debug.Log($"[Coast] warehouse min={bounds.min:F4} max={bounds.max:F4} hinge={door.transform.position:F4}");
        if (Vector3.Distance(bounds.min,new Vector3(-3.039f,-.8f,-2.488f)) > .02f ||
            Vector3.Distance(bounds.max,new Vector3(3.039f,5.114f,2.517f)) > .02f ||
            Vector3.Distance(door.transform.position,new Vector3(.866f,.363f,-.918f)) > .002f)
            throw new InvalidOperationException("Warehouse axes or pivots differ from export");
        var parent = root.transform;
        Box(parent,"ClosedStore",new Vector3(0,1.32f,.645f),new Vector3(5.4f,4.24f,3.1f));
        foreach (int s in new[]{-1,1})
            Box(parent,s < 0 ? "CaseBay" : "CaskBay",new Vector3(s*1.86f,1.48f,-1.432f),new Vector3(1.68f,2.24f,1.12f));
        Box(parent,"Porch",new Vector3(0,.25f,-1.43f),new Vector3(5.37f,.22f,1.12f));
        Box(parent,"BottomStep",new Vector3(0,-.34f,-2.356f),new Vector3(2.13f,.92f,.25f));
        Box(parent,"TopStep",new Vector3(0,-.28f,-2.106f),new Vector3(2.13f,1.04f,.25f));
        if (!PrefabUtility.SaveAsPrefabAsset(root,HousePath)) throw new IOException(HousePath);
        Object.DestroyImmediate(root);
    }

    static void Warehouse(Transform root,Vector3 p,float yaw,List<Collider> added)
    {
        var house = Instance(HousePath,root);
        house.name = "Warehouse";
        house.transform.SetPositionAndRotation(p,Quaternion.Euler(0,yaw,0));
        PrefabUtility.RecordPrefabInstancePropertyModifications(house);
        PrefabUtility.RecordPrefabInstancePropertyModifications(house.transform);
        foreach (var step in new[] {"Porch","BottomStep","TopStep"})
            added.Add(house.transform.Find(step).GetComponent<BoxCollider>());
    }

    static float Ease(float a,float b,float v) => Mathf.SmoothStep(0,1,Mathf.InverseLerp(a,b,v));
    static float Hill(float x,float z,float w,float d) => Mathf.Exp(-x*x/(w*w)-z*z/(d*d));

    static float Height(IslandSite site,float x,float z)
    {
        // 海图椭圆决定不可越过的外沿。村庄保留西侧高地，礁岛东侧收成内湾。
        float rx = (float)site.RadiusX, rz = (float)site.RadiusZ;
        float center = (float)(site.CenterZ-site.BerthZ);
        float r = new Vector2(x/rx,(z-center)/rz).magnitude;
        float a = Mathf.Atan2(z-center,x);
        bool village = site.HasMarket;
        float scallop = village ? .031f*(1+Mathf.Cos(4*a+.7f))+.038f*Hill(x-16,z+12,6,7) :
            .049f*(1+Mathf.Cos(5*a-.2f))+.168f*Hill(x-14,z+18,5,4);
        float shore = (1-r-scallop)*rz;
        float peak = village ? 2.13f*Hill(x+9,z+29,11,8)+1.91f*Hill(x-12,z+24,8,9) :
            2.48f*Hill(x-5,z+21,5,4)+1.41f*Hill(x+7,z+18,5,7);
        float noise = Mathf.PerlinNoise(70+x*.238f,50+z*.238f)-.5f;
        float y = Mathf.Lerp(-.62f,.56f+peak+noise*.3f,Ease(-1.38f,3.11f,shore));
        if (village)
        {
            float edge = Mathf.Max(Mathf.Abs(x+5)-3.76f,Mathf.Abs(z+14.5f)-3.25f);
            y = Mathf.Lerp(.91f,y,Ease(0,2.03f,edge));
        }
        // 连接点水平留出柜台、斜坡和脚底探地间距，尽头 1 m 内降到潮线以下。
        float pad = (1-Ease(3.32f,5.27f,Mathf.Abs(x))) * Ease(-12.31f,-10.05f,z);
        float landing = Mathf.Lerp((float)site.LandingY,-.63f,Ease(center+rz,center+rz+.78f,z));
        return Mathf.Lerp(y,landing,pad);
    }

    static MeshCollider Beach(IslandSite site,Transform root,Material sand)
    {
        int nx = (int)(4*site.RadiusX)+5, nz = (int)(4*site.RadiusZ)+5;
        var vertices = new Vector3[nx*nz];
        var uv = new Vector2[nx*nz];
        var tris = new int[(nx-1)*(nz-1)*6];
        int next = 0;
        for (int j=0;j<nz;j++)
        for (int i=0;i<nx;i++)
        {
            float x = .5f*(i-nx/2), z = .5f*(j-nz/2)+(float)(site.CenterZ-site.BerthZ);
            int k = j*nx+i;
            vertices[k] = new Vector3(x,Height(site,x,z),z);
            uv[k] = new Vector2(x,z)/3.77f;
            if (i == nx-1 || j == nz-1) continue;
            tris[next++] = k;
            tris[next++] = k+nx;
            tris[next++] = k+nx+1;
            tris[next++] = k;
            tris[next++] = k+nx+1;
            tris[next++] = k+1;
        }
        var mesh = new Mesh { name="shore_"+site.Id, vertices=vertices, uv=uv, triangles=tris };
        mesh.RecalculateNormals();
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();
        string path = Models+mesh.name+".asset";
        if (File.Exists(path)) throw new IOException(path+" already present");
        AssetDatabase.CreateAsset(mesh,path);
        var land = Node(root,site.HasMarket ? "CoveBeach" : "ReefBeach");
        land.AddComponent<MeshFilter>().sharedMesh = mesh;
        land.AddComponent<MeshRenderer>().sharedMaterial = sand;
        var collider = land.AddComponent<MeshCollider>();
        collider.sharedMesh = mesh;
        return collider;
    }


    static GameObject DockPiece(Transform src,Transform parent,string name,Vector3 p)
    {
        var source = src.Find(name);
        if (!source || source.childCount != 0 || source.GetComponents<MonoBehaviour>().Length > 0 ||
            name == "Gangplank") throw new InvalidOperationException("Only static pier pieces may be reused");
        var piece = Object.Instantiate(source.gameObject,parent,false);
        piece.name = name;
        piece.transform.localPosition = p;
        return piece;
    }

    static void Pier(IslandSite site,Transform root,Transform source,List<Collider> added)
    {
        var pier = Node(root,site.HasMarket ? "VillagePier" : "ReefPier").transform;
        float w = (float)site.PierHalfWidth;
        float front = (float)(site.PierNorth-site.BerthZ), back = (float)(site.PierSouth-site.BerthZ);
        float mid = (front+back)*.5f;
        var deck = DockPiece(source,pier,"DockDeck",new Vector3(0,(float)site.PierY-.09f,mid));
        deck.name = site.HasMarket ? "VillageDeck" : "ReefDeck";
        deck.transform.localScale = new Vector3(2*w,.18f,front-back);
        added.Add(deck.GetComponent<BoxCollider>());
        var ramp = DockPiece(source,pier,"ShoreRamp",new Vector3(0,.326f,(float)(site.RampZ-site.BerthZ)));
        ramp.name = site.HasMarket ? "VillageRamp" : "ReefRamp";
        added.Add(ramp.GetComponent<BoxCollider>());
        foreach (int s in new[]{-1,1})
        {
            for (float x=1.75f;x<w;x+=3.45f)
            foreach (float dz in new[]{-1.11f,1.11f})
                DockPiece(source,pier,"Pile",new Vector3(x*s,-.68f,mid+dz));
            DockPiece(source,pier,"Bollard",new Vector3(s*(w-1),.87f,front-.21f));
            if (!site.HasMarket) continue;
            float railLength = w-2.41f;
            for (int i=0;i<=4;i++)
            {
                var post = DockPiece(source,pier,"RailPost",new Vector3(s*(2.3f+i*railLength/4),.96f,back+.1f));
                post.AddComponent<BoxCollider>().size = new Vector3(1,2,1);
            }
            foreach (float y in new[]{.91f,1.31f})
            {
                var rail = DockPiece(source,pier,"Rail",new Vector3(s*(2.3f+railLength/2),y,back+.1f));
                rail.transform.localScale = new Vector3(railLength,.09f,.11f);
                rail.AddComponent<BoxCollider>();
            }
        }
        if (!site.HasMarket) return;
        DockPiece(source,pier,"Barrel",new Vector3(-5.1f,.93f,mid-.57f));
        DockPiece(source,pier,"Crate2",new Vector3(-4.36f,.78f,mid-.53f));
    }

    static Vector3 Floor(MeshCollider beach,Vector3 p)
    {
        if (!beach.Raycast(new Ray(p+Vector3.up*9,Vector3.down),out var hit,12) || hit.point.y < .065f)
            throw new InvalidOperationException("No dry footing at "+p.ToString("F3"));
        return hit.point;
    }

    static void StoneCollision(GameObject root)
    {
        var body = root.GetComponentInChildren<MeshFilter>();
        if (body && !body.GetComponent<Collider>()) body.gameObject.AddComponent<MeshCollider>().sharedMesh = body.sharedMesh;
    }

    static void Vegetation(IslandSite site,Transform root,MeshCollider sand)
    {
        bool village = site.HasMarket;
        var grove = Node(root,village ? "CoveOrchard" : "ReefGrove").transform;
        var rng = new System.Random(village ? 1675 : 1676);
        // 明确树干位置，避免在柜台前临时生成路障。仅朝向和地被散点使用固定种子。
        var trees = village ? new[] {
            (-13f,-15f,.94f),(-15f,-18f,1.13f),(-17f,-24f,.84f),(-11f,-25f,.86f),
            (-5f,-22f,.97f),(-2f,-30f,.82f),(5f,-14f,.89f),(8f,-13f,.74f),
            (9f,-19f,1.1f),(15f,-21f,.98f),(13f,-25f,.82f),(4f,-30f,1.02f)
        } : new[] {
            (-5f,-11.9f,.75f),(-9f,-15f,1.03f),(-6f,-16f,1.06f),(-5f,-21f,.92f),
            (-2f,-24f,1.14f),(3f,-23f,.82f),(5f,-19f,1.05f),(8f,-16f,.86f),
            (6f,-12f,1.04f),(3.5f,-12.8f,.64f)
        };
        foreach (var (x,z,scale) in trees)
        {
            var p = Floor(sand,root.position+new Vector3(x,0,z));
            var tree = Plant("Island/palm_coconut_v1",p-Vector3.up*.047f,Vector3.one*scale);
            var col = tree.GetComponent<CapsuleCollider>();
            if (!col) col = tree.AddComponent<CapsuleCollider>();
            col.center = Vector3.up;
            col.height = 2.4f;
            col.radius = .26f;
            PrefabUtility.RecordPrefabInstancePropertyModifications(col);
            for (int i=0;i<2;i++)
            {
                float a = (float)rng.NextDouble()*6.28f;
                Vector3 q = Floor(sand,new Vector3(p.x+.72f*Mathf.Sin(a),0,p.z+.72f*Mathf.Cos(a)));
                Plant(village && i==1 ? "Placeholder/ph_flower" : "Placeholder/ph_grass",
                      q-.038f*Vector3.up,Vector3.one*(1+(float)rng.NextDouble()*.72f));
            }
        }
        var stones = village ? new[] {
            (-11f,-12f,1.5f),(-9.2f,-12.1f,.97f),(-11.3f,-13.7f,2.46f),
            (5.76f,-12.4f,1.47f),(8.4f,-15f,2.17f),(10f,-14.6f,1.72f),
            (16f,-20f,2.33f),(-16f,-22f,2.78f)
        } : new[] {
            (-4.9f,-10.7f,2.18f),(-6.7f,-11.8f,1.6f),(-4.1f,-11.5f,1.19f),
            (4.4f,-10.3f,1.9f),(6.2f,-11.1f,2.85f),(5.5f,-11.2f,1.8f),
            (-8.9f,-18f,3.5f),(-10.7f,-17f,2.24f),(-9.2f,-16f,1.33f),
            (4.1f,-19.5f,3.9f),(5.8f,-20.2f,4.03f),(6.2f,-18.3f,1.9f),
            (.7f,-23.7f,2.34f),(-1.1f,-25f,2.88f)
        };
        foreach (var (x,z,scale) in stones)
        {
            var p = Floor(sand,root.position+new Vector3(x,0,z));
            var rock = Plant("Placeholder/ph_rock",p,new Vector3(1.2f,.83f+.52f*(float)rng.NextDouble(),.81f)*scale);
            StoneCollision(rock);
        }
        if (!village)
            Node(root,"ReefGatherPoint").transform.position = Floor(sand,root.position+new Vector3(.9f,0,-13.6f));

        GameObject Plant(string path,Vector3 p,Vector3 scale)
        {
            var go = Instance("Assets/Prefabs/"+path+".prefab",grove);
            go.transform.SetPositionAndRotation(p,Quaternion.Euler(0,rng.Next(360),0));
            go.transform.localScale = scale;
            PrefabUtility.RecordPrefabInstancePropertyModifications(go.transform);
            return go;
        }
    }
}

