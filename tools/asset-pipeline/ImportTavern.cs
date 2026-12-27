using System;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using Whalebone.Gameplay;

public static class ImportTavern
{
    internal const string Id="house_port_tavern_v1";
    internal const string Model="Assets/Art/Models/Island/"+Id+".fbx";
    internal const string Prefab="Assets/Prefabs/Island/"+Id+".prefab";
    internal const string Reuse="Assets/Art/Materials/Harbor/house_port_warehouse_v1.mat";
    internal const string ScenePath="Assets/Scenes/InitialHarbor.unity";
    internal static readonly Vector3 Site=new Vector3(6,3.41f,-18.2f);
    internal static readonly Quaternion Yaw=Quaternion.Euler(0,142,0);
    internal static string Lab=>Directory.GetParent(Application.dataPath).Parent.FullName;
    internal static string Out=>Path.Combine(Lab,"report");
    internal static void Need(bool ok,string why)
    {
        if(!ok) throw new InvalidOperationException(why);
    }
    internal static void Guard()
    {
        Need(Application.isBatchMode && !Application.isPlaying && !EditorApplication.isPlayingOrWillChangePlaymode &&
            File.Exists(Path.Combine(Lab,".tavern-lab")),"Only a marked staging project is supported");
        Directory.CreateDirectory(Out);
    }

    /// <summary>仅测量原始场景，编辑器退出时不保存。</summary>
    public static void Inspect()
    {
        Guard();
        var scene=EditorSceneManager.OpenScene(ScenePath);
        Physics.SyncTransforms();
        var town=scene.GetRootGameObjects().Single(o=>o.name=="TownIsland");
        var sand=town.transform.Find("Beach").GetComponent<MeshCollider>();
        float lo=99,hi=-99;
        for(int i=-35;i<=35;i++)for(int j=-31;j<=31;j++)
        {
            Vector3 p=Site+Yaw*new Vector3(i*.1f,0,j*.1f);
            Need(sand.Raycast(new Ray(p+Vector3.up*2,Vector3.down),out var hit,6),"No ground");
            lo=Mathf.Min(lo,hit.point.y);
            hi=Mathf.Max(hi,hit.point.y);
        }
        var colliders=Physics.OverlapBox(Site+Vector3.up*2,new Vector3(3.54f,2.34f,3.11f),Yaw);
        var text=$"TownIsland={town.transform.position:F5} ground={lo:F4}–{hi:F4} count={colliders.Length}\n"+
            string.Join("\n",colliders.Select(o=>o.name+" "+o.bounds));
        File.WriteAllText(Path.Combine(Out,"survey.txt"),text);
        Debug.Log("[Tavern] "+text);
    }


    internal const string Keeper="crew_tavern_keeper_v1";
    internal const string MatPath="Assets/Art/Materials/Harbor/";
    internal const string Dye=MatPath+Keeper+"_detail.mat";
    internal const string Atlas="Assets/Art/Textures/Crew/"+Keeper+"_albedo.png";

    internal static Transform Child(Transform parent,string name,float x=0,float y=0,float z=0,float yaw=0)
    {
        Transform t=new GameObject(name).transform;
        t.SetParent(parent,false);
        t.localPosition=new Vector3(x,y,z);
        t.localRotation=Quaternion.Euler(0,yaw,0);
        return t;
    }

    static void Block(Transform parent,string name,float x,float y,float z,float w,float h,float d)
    {
        Child(parent,name,x,y,z).gameObject.AddComponent<BoxCollider>().size=new Vector3(w,h,d);
    }

    static void Round(Transform parent,string name,float x,float z,float radius,float h)
    {
        CapsuleCollider cap=Child(parent,name,x,h/2,z).gameObject.AddComponent<CapsuleCollider>();
        cap.radius=radius;
        cap.height=h;
    }

    static void Lamp(Transform parent,string name,float x,float y,float z,float range,float brightness)
    {
        Light light=Child(parent,name,x,y,z).gameObject.AddComponent<Light>();
        light.type=LightType.Point;
        light.lightmapBakeType=LightmapBakeType.Realtime;
        light.color=new Color(1f,.72f,.39f);
        light.range=range;
        light.intensity=brightness;
        light.shadows=LightShadows.None;
        light.enabled=false;
    }

    // 五面只做可走支撑。其余几何一律交给现有阻挡规则，不加入 walker.walkable。
    static void Collisions(Transform root)
    {
        var support=Child(root,"Walkable");
        var solid=Child(root,"Barriers");
        Block(support,"Floor",0,-.08f,-.07f,6.98f,.16f,6.16f);
        Block(solid,"Foundation",0,-.79f,-.011f,6.866f,1.13f,6.034f);
        for(int i=0;i<4;i++)
        {
            float z=-4.27f+i*.32f, y=-.68f+i*.17f;
            Block(support,"Step"+(i+1),0,y-.068f,z,2.442f,.136f,.324f);
            Block(solid,"Riser"+(i+1),0,(y-1.54f)/2,z,2.36f,y+.98f,.299f);
        }
        Block(solid,"Rear",0,1.52f,2.897f,6.91f,3.04f,.244f);
        Block(solid,"Lintel",0,2.91f,-2.45f,7.01f,.406f,2.045f);
        Block(solid,"Ceiling",0,3.04f,.633f,6.875f,.275f,4.76f);
        foreach(int s in new[]{-1,1})
        {
            string side=s<0?"Left":"Right";
            Block(solid,"Wall"+side,s*3.385f,1.51f,.621f,.225f,3.02f,4.734f);
            Block(solid,"Entry"+side,s*2.313f,1.515f,-1.667f,2.357f,3.03f,.445f);
            Block(solid,"Veranda"+side,s*3.36f,.50f,-2.45f,.164f,1f,1.3f);
            Block(solid,"Rail"+side,s*2.381f,.504f,-3.025f,2.128f,1.008f,.132f);
            Block(solid,"Pier"+side,s*1.395f,1.362f,-3.025f,.174f,2.724f,.171f);
            Block(solid,"End"+side,s*3.36f,1.362f,-3.025f,.174f,2.724f,.171f);
            float table=s<0?-.18f:-.352f;
            Block(solid,"Table"+side,s*2.174f,.398f,table,1.098f,.796f,1.1f);
            Block(solid,"Chair"+side,s*2.174f,.467f,table+s*.832f,.481f,.934f,.457f);
            Round(solid,"Stool"+side,s*3.026f,table,.211f,.463f);
            Round(solid,"Barrel"+side,s<0?-2.839f:2.786f,-2.408f,.345f,.881f);
        }
        Block(solid,"Bar",.35f,.52f,1.083f,3.22f,1.04f,.738f);
        Block(solid,"BottleRack",.193f,1.303f,2.665f,3.942f,2.606f,.392f);
        Round(solid,"CaskWest",-2.933f,2.302f,.357f,.963f);
        Round(solid,"CaskWestSmall",-2.252f,2.461f,.31f,.791f);
        Round(solid,"CaskEast",2.858f,2.343f,.385f,.985f);
        Round(solid,"CaskEastSmall",2.826f,1.544f,.316f,.831f);
        Round(solid,"KeeperSpace",.42f,1.91f,.231f,1.67f);
        Round(solid,"GreeterSpace",-1.85f,-2.335f,.234f,1.68f);
    }

    static void Poses(Transform root)
    {
        Transform a=Child(root,"Anchors");
        Child(a,"Door",0,0,-1.76f);
        Child(a,"BarService",0,0,.12f);
        Child(a,"Bartender",.42f,0,1.91f,180);
        Child(a,"Greeter",-1.85f,0,-2.335f,180);
        Child(a,"SeatLeft",-2.174f,.46f,-1.012f);
        Child(a,"SeatRight",2.174f,.46f,.48f,180);
        var lamps=Child(root,"Lights");
        Lamp(lamps,"SignLamp",-1.28f,2.376f,-3.396f,5.5f,4.20f);
        Lamp(lamps,"BarLamp",.86f,2.343f,1.197f,4.72f,3.38f);
        Lamp(lamps,"TableLamp",-1.679f,2.187f,-.47f,4.15f,2.4f);
    }

    // 在隔离工程中生成独立资产，避免改写原仓屋材质或摊主图集。
    public static void Build()
    {
        Guard();
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
        var model=(ModelImporter)AssetImporter.GetAtPath(Model);
        model.importAnimation=false;
        model.importNormals=ModelImporterNormals.Import;
        model.materialImportMode=ModelImporterMaterialImportMode.None;
        model.importLights=model.importCameras=false;
        model.addCollider=false;
        model.SaveAndReimport();
        var tex=(TextureImporter)AssetImporter.GetAtPath(Atlas);
        tex.maxTextureSize=2048;
        tex.sRGBTexture=true;
        tex.mipmapEnabled=true;
        tex.textureCompression=TextureImporterCompression.Compressed;
        tex.SaveAndReimport();
        var dyed=AssetDatabase.LoadAssetAtPath<Material>(Dye);
        if(!dyed)
        {
            dyed=new Material(AssetDatabase.LoadAssetAtPath<Material>(MatPath+"crew_trader_v1_detail.mat"));
            dyed.name=Keeper+"_detail";
            AssetDatabase.CreateAsset(dyed,Dye);
        }
        var atlas=AssetDatabase.LoadAssetAtPath<Texture2D>(Atlas);
        dyed.SetTexture("_BaseMap",atlas);
        dyed.SetTexture("_MainTex",atlas);
        EditorUtility.SetDirty(dyed);
        AssetDatabase.SaveAssetIfDirty(dyed);
        var material=AssetDatabase.LoadAssetAtPath<Material>(Reuse);
        Need(atlas&&material&&dyed,"Missing material or atlas");
        var root=new GameObject(Id);
        var visual=(GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(Model),root.transform);
        visual.name="Visual";
        PrefabUtility.RecordPrefabInstancePropertyModifications(visual);
        var renderer=visual.GetComponentsInChildren<MeshRenderer>().Single();
        renderer.sharedMaterial=material;
        PrefabUtility.RecordPrefabInstancePropertyModifications(renderer);
        var bounds=renderer.bounds;
        Need(Mathf.Abs(bounds.min.z+4.432f)<.001f && Mathf.Abs(bounds.max.y-5.0095f)<.001f,
            "Unexpected FBX orientation or scale "+bounds);
        Collisions(root.transform);
        Poses(root.transform);
        var saved=PrefabUtility.SaveAsPrefabAsset(root,Prefab,out bool ok);
        Need(ok&&saved,"Cannot save prefab");
        UnityEngine.Object.DestroyImmediate(root);
        var asset=AssetDatabase.LoadAssetAtPath<GameObject>(Prefab);
        Need(asset.GetComponentInChildren<MeshRenderer>().sharedMaterial==material,"Missing saved material");
        Need(asset.transform.Find("Walkable").GetComponentsInChildren<BoxCollider>().Length==5,"Fail support");
        Debug.Log("[Tavern] "+bounds+" "+AssetDatabase.AssetPathToGUID(Prefab));
    }
}

