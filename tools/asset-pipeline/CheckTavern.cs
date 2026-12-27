using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using Whalebone.Gameplay;
using Whalebone.Systems.Navigation;
using Object=UnityEngine.Object;
using static ImportTavern;

/// <summary>只检查独立副本。采用真实脚底探测、碰撞规则、角色骨架与现场天气；不保存场景。</summary>
public static class CheckTavern
{
    const BindingFlags Members=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
    static readonly MethodInfo Step=typeof(HarborWalker).GetMethod("TryStep",Members);
    static readonly MethodInfo Atmosphere=typeof(HarborAtmosphere).GetMethod("RenderFrame",Members);
    static readonly MethodInfo Dress=typeof(HarborWalker).GetMethod("Dress",BindingFlags.Static|BindingFlags.NonPublic);
    static T Get<T>(HarborWalker w,string field) => (T)typeof(HarborWalker).GetField(field,Members).GetValue(w);
    static Vector3 Local(float x,float z,float y=0)=>Site+Yaw*new Vector3(x,y,z);

    static void SetMembers(HarborWalker w,Transform house)
    {
        var floors=house.Find("Walkable").GetComponentsInChildren<BoxCollider>();
        Need(floors.Length==5 && floors.All(x=>x.enabled && !x.isTrigger),"walkable surface");
        var old=Get<Collider[]>(w,"walkable");
        Need(old.Length>3,"walkable unbound");
        var result=old.Concat(floors).Distinct().ToArray();
        typeof(HarborWalker).GetField("walkable",Members).SetValue(w,result);
    }

    static Vector3 Ground(MeshCollider sand,float x,float z)
    {
        Need(sand.Raycast(new Ray(new Vector3(x,8,z),Vector3.down),out var floor,10),"ground "+x+" "+z);
        return floor.point;
    }

    static void Walk(HarborWalker actor,MeshCollider sand,Transform house)
    {
        var rows=new StringBuilder("path,sample,worldX,worldY,worldZ,localX,localZ,verticalDelta\n");
        int total=0,services=0;
        float largest=0;
        var anchors=house.Find("Anchors");
        Vector3 bar=anchors.Find("BarService").position;
        string where="";
        void Line(Vector3 goal,string area)
        {
            where=area;
            var start=actor.transform.position;
            int divisions=Mathf.Max(1,Mathf.CeilToInt(Vector3.Distance(start,goal)/.045f));
            for (int i=1;i<=divisions;++i)
            {
                Vector3 next=Vector3.Lerp(start,goal,i/(float)divisions);
                float current=actor.transform.position.y;
                next.y=current;
                if (!(bool)Step.Invoke(actor,new object[]{next}))
                {
                    string ouch=string.Join(",",Physics.OverlapCapsule(next+Vector3.up*.32f,next+Vector3.up*1.5f,.23f)
                        .Select(c=>c.name));
                    throw new InvalidOperationException("Blocked on "+where+" "+next.ToString("F4")+" hits "+ouch);
                }
                var at=actor.transform.position;
                var local=house.InverseTransformPoint(at);
                float rise=at.y-current;
                largest=Mathf.Max(largest,Mathf.Abs(rise));
                ++total;
                rows.AppendLine(FormattableString.Invariant($"{where},{total},{at.x:F5},{at.y:F5},{at.z:F5},{local.x:F5},{local.z:F5},{rise:F5}"));
                Need(Mathf.Abs(rise)<.34f,"Unsupported step size");
            }
        }
        var entrance=new[] {Ground(sand,.5f,-10.85f),Ground(sand,2.86f,-14.18f),Local(0,-4.55f,-.879f),Local(0,-1.76f),bar};
        foreach (var zone in new[]{"market","landing"})
        {
            var start=zone=="market"?Ground(sand,.4f,-4.85f):
                Ground(sand,(float)IslandChart.Town.LandingX,(float)IslandChart.Town.LandingZ);
            actor.transform.position=start;
            foreach(var to in entrance) Line(to,zone+"-to-bar");
            Need(Vector3.Distance(actor.transform.position,bar)<.002f,"wrong landing");
            foreach(var to in entrance.Reverse()) Line(to,zone+"-return");
            Line(start,zone+"-return");
        }
        // 横向多个角色起点分别上下四级台阶，附带对准柜面服务点的视线检查。
        for (int col=-8; col<=8; ++col)
        {
            float x=col*.1f;
            var p=Local(x,-4.6f);
            actor.transform.position=Ground(sand,p.x,p.z);
            Line(Local(x,.15f),"step-up");
            foreach (float z in new[]{-.65f,-.3f,0f,.22f,.43f})
            {
                Line(Local(x,z),"counter");
                var eye=actor.transform.position+Vector3.up*1.45f;
                var end=house.TransformPoint(new Vector3(0,1.44f,1.51f));
                Need(!Physics.Linecast(eye,end,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore),"sight "+eye);
                ++services;
            }
            Line(p,"step-down");
        }
        actor.transform.position=bar;
        int checks=0;
        foreach(string id in new[]{"WallLeft","WallRight","Rear","Bar","TableLeft","TableRight",
            "GreeterSpace","KeeperSpace","EntryLeft","EntryRight"})
        {
            var at=house.Find("Barriers/"+id).position;
            at.y=Site.y;
            Need(!(bool)Step.Invoke(actor,new object[]{at}),"crossed solid "+id);
            ++checks;
        }
        File.WriteAllText(Path.Combine(Out,"walk.csv"),rows.ToString());
        var summary=FormattableString.Invariant($"samples={total} maxStep={largest:F5} clearSight={services} impassable={checks}");
        File.WriteAllText(Path.Combine(Out,"walk.txt"),summary+Environment.NewLine);
        Debug.Log("[Tavern] "+summary);
    }

    static void Innkeeper(HarborWalker actor,Transform marker,bool host)
    {
        var source=Get<Transform>(actor,"sailor");
        var clone=Object.Instantiate(source.gameObject,marker).transform;
        clone.SetLocalPositionAndRotation(Vector3.up*.001962f,Quaternion.identity);
        clone.gameObject.SetActive(true);
        var dye = AssetDatabase.LoadAssetAtPath<Material>(Dye);
        var textile=Get<Material>(actor,"traderApron");
        if (host)
        {
            Need((bool)Dress.Invoke(null,new object[]{clone,Get<Mesh>(actor,"traderMesh"),textile,dye,"KeeperDisplay"}),"keeper binding");
            var skin=clone.Find("Human_Mesh/KeeperDisplay").GetComponent<SkinnedMeshRenderer>();
            var colors=new MaterialPropertyBlock();
            colors.SetColor("_BaseColor",new Color(.13f,.34f,.55f));
            skin.SetPropertyBlock(colors,0);
            Need(skin.bones.Length==41 && skin.sharedMaterials[1]==dye,"keeper skin");
            Need(dye.GetTexture("_BaseMap")==AssetDatabase.LoadAssetAtPath<Texture2D>(Atlas),"keeper atlas");
        }
        else
        {
            var skin=clone.Find("Human_Mesh").GetComponent<SkinnedMeshRenderer>();
            var colors=new MaterialPropertyBlock();
            colors.SetColor("_BaseColor",new Color(.51f,.26f,.12f));
            skin.SetPropertyBlock(colors,0);
        }
        Get<AnimationClip>(actor,"idle").SampleAnimation(clone.gameObject,host?1.18f:2.33f);
        foreach(var skin in clone.GetComponentsInChildren<SkinnedMeshRenderer>()) skin.forceMatrixRecalculationPerRender=true;
    }

    static void Shot(Camera camera,string file,Vector3 start,Vector3 target,float fov)
    {
        int w=1440,h=900;
        camera.transform.SetPositionAndRotation(start,Quaternion.LookRotation(target-start));
        camera.fieldOfView=fov;
        camera.nearClipPlane=.05f;
        camera.aspect=(float)w/h;
        camera.cullingMask=-1;
        var prior=RenderTexture.active;
        var texture=RenderTexture.GetTemporary(w,h,24);
        var pixels=new Texture2D(w,h,TextureFormat.RGB24,false);
        try
        {
            camera.targetTexture=texture;
            camera.Render();
            camera.Render();
            RenderTexture.active=texture;
            pixels.ReadPixels(new Rect(0,0,w,h),0,0);
            pixels.Apply();
            File.WriteAllBytes(Path.Combine(Out,file+".png"),pixels.EncodeToPNG());
        }
        finally
        {
            camera.targetTexture=null;
            RenderTexture.active=prior;
            RenderTexture.ReleaseTemporary(texture);
            Object.DestroyImmediate(pixels);
        }
    }

    public static void Run()
    {
        Guard();
        CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
        var scene=EditorSceneManager.OpenScene(ScenePath);
        var town=scene.GetRootGameObjects().Single(obj=>obj.name=="TownIsland");
        var sand=town.transform.Find("Beach").GetComponent<MeshCollider>();
        var walker=Object.FindFirstObjectByType<HarborWalker>();
        var camera=Object.FindFirstObjectByType<Camera>();
        var atm=Object.FindFirstObjectByType<HarborAtmosphere>();
        var sun=Object.FindObjectsByType<Light>(FindObjectsSortMode.None).Single(s=>s.type==LightType.Directional);
        Need(walker && camera && atm && sun && sand,"Missing scene dependency");
        var prefab=AssetDatabase.LoadAssetAtPath<GameObject>(Prefab);
        var attached=town.GetComponentsInChildren<Transform>(true)
            .Where(t=>PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(t)==Prefab &&
                PrefabUtility.GetNearestPrefabInstanceRoot(t)==t.gameObject).ToArray();
        Need(attached.Length<=1,"More than one instance of the tavern");
        var house=attached.Length==0 ? Object.Instantiate(prefab,town.transform).transform : attached[0];
        if (attached.Length==0) house.SetPositionAndRotation(Site,Yaw);
        Need(Vector3.Distance(house.position,Site)<.005f && Quaternion.Angle(house.rotation,Yaw)<.05f,"Unexpected site");
        SetMembers(walker,house);
        Innkeeper(walker,house.Find("Anchors/Bartender"),true);
        Innkeeper(walker,house.Find("Anchors/Greeter"),false);
        Physics.SyncTransforms();
        Walk(walker,sand,house);
        var trees=town.GetComponentsInChildren<Transform>(true).Where(t=>t.name=="palm_coconut"||t.name=="palm_coconut_v1");
        Vector3 position=Local(3.374f,-5.428f,-1.131f);
        var goal=Local(5.72f,-5.90f);
        var expected=Ground(sand,goal.x,goal.z)-Vector3.up*.03f;
        var palm=trees.Single(t=>Vector3.Distance(t.position,position)<.04f || Vector3.Distance(t.position,expected)<.04f);
        var oldFoot=palm.position;
        var floor=Ground(sand,oldFoot.x,oldFoot.z);
        palm.position=Ground(sand,goal.x,goal.z)+(oldFoot-floor);
        Need(Vector3.Distance(palm.position,expected)<.002f,"Unexpected sand offset");
        Physics.SyncTransforms();
        string relocation=$"old {oldFoot:F6}  target {palm.position:F6}  floor offset {(oldFoot-floor):F6}";
        File.WriteAllText(Path.Combine(Out,"palm-site.txt"),relocation+Environment.NewLine);
        Debug.Log("[Tavern] "+relocation);
        var inventory=new StringBuilder("name,localX,localY,localZ,meshVertices,roomVertices,entryVertices\n");
        foreach (var tree in trees)
        {
            Vector3 at=house.InverseTransformPoint(tree.position);
            int visible=0, room=0, entry=0;
            foreach (var element in tree.GetComponentsInChildren<MeshFilter>(true))
            {
                if (!element.sharedMesh) continue;
                foreach (Vector3 vertex in element.sharedMesh.vertices)
                {
                    ++visible;
                    Vector3 q=house.InverseTransformPoint(element.transform.TransformPoint(vertex));
                    if (Mathf.Abs(q.x)<3.36f && q.z>-1.9f && q.z<2.8f && q.y>0 && q.y<2.9f) ++room;
                    if (Mathf.Abs(q.x)<1.14f && q.z>-4.5f && q.z<-1.5f && q.y>-.6f && q.y<2.7f) ++entry;
                }
            }
            Need(visible>0 && room==0 && entry==0,"Palm near entry or room");
            inventory.AppendLine(FormattableString.Invariant($"{tree.name},{at.x:F3},{at.y:F3},{at.z:F3},{visible},{room},{entry}"));
        }
        File.WriteAllText(Path.Combine(Out,"palms.csv"),inventory.ToString());
        var lamps=house.Find("Lights").GetComponentsInChildren<Light>();
        Need(lamps.Length==3&&lamps.All(l=>!l.enabled),"Tavern lamp defaults");
        foreach (bool night in new[]{false,true})
        {
            var time=new WeatherClock(68,night?42000:11250,WeatherModel.Coastal).Current;
            Atmosphere.Invoke(atm,new object[]{time,sun,camera});
            foreach(var light in lamps)
            {
                light.intensity=light.name=="SignLamp" ? (night?1.05f:.25f) :
                    light.name=="BarLamp" ? (night?1.65f:.62f) : (night?1.25f:.42f);
                light.enabled=true;
            }
            var tag=night?"night-":"day-";
            Debug.Log($"[Tavern] {tag}hour={time.Hour:F2} condition={time.Kind} lights={lamps.Count(l=>l.enabled)}");
            Shot(camera,tag+"house",Local(.26f,-8.4f,.86f),Local(0,-2.54f,1.78f),65);
            Shot(camera,tag+"side",Local(4.24f,-9.81f,2.1f),Local(0,-1.18f,1.65f),52);
            Shot(camera,tag+"angle",Local(1.6f,-9.1f,1.18f),Local(0,-2.1f,1.72f),54);
            Shot(camera,tag+"approach",Local(0,-8.25f,1.76f),Local(0,-2.2f,1.59f),60);
            Shot(camera,tag+"entrance",Local(.4f,-6.3f,.91f),Local(-.37f,-1.95f,1.22f),58);
            Shot(camera,tag+"interior",Local(0,-2.47f,1.52f),Local(.12f,1.24f,1.23f),68);
            Shot(camera,tag+"counter",Local(-.28f,-.35f,1.52f),Local(.02f,1.92f,1.42f),51);
        }
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
    }
}
