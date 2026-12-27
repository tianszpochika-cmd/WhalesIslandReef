#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Playables;
using Whalebone.Gameplay;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Crew;
using Whalebone.Systems.Save;
using Object=UnityEngine.Object;

// 仅在独立工程运行。全部人物和航程状态在编辑器内存中构造，不接 SaveSystem、LLM 或服务。
public static class CheckSloopRig
{
    const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
    const string Model="Assets/Prefabs/Ships/ship_sloop_v1.prefab";
    static string output;
    static Transform ship,sailor,deck,gangway;
    static HarborWalker captain;
    static HarborVoyage controller;
    static SloopRig sloop;
    static Func<Vector3,bool> step;
    static Action<AnimationClip,float> play;
    static List<string> samples=new List<string>{"crew,course,index,x,y,z,mode,supported,at_helm"};
    static List<string> grips=new List<string>{"rudder,hand,palm_x,palm_y,palm_z,target_x,target_y,target_z,distance,shoulder_to_target,chain_length"};
    static int conflicts;
    static T Get<T>(object item,string property)=>(T)item.GetType().GetField(property,Private).GetValue(item);
    static void Log(string text)
    {
        File.AppendAllText(Path.Combine(output,"audit.txt"),text+"\n");
        Debug.Log("[SloopRig] "+text);
    }
    static void Need(bool ok,string text)
    {
        if(!ok)throw new InvalidOperationException(text);
    }

    static void Reset()
    {
        if(captain)
        {
            var graph=Get<PlayableGraph>(captain,"motion");
            if(graph.IsValid())graph.Destroy();
        }
        GameState.Reset();
    }

    static void Open(bool install,VoyageSnapshot saved=null)
    {
        Reset();
        EditorSceneManager.OpenScene("Assets/Scenes/InitialHarbor.unity");
        controller=Object.FindFirstObjectByType<HarborVoyage>();
        captain=Get<HarborWalker>(controller,"captain");
        ship=controller.transform;
        gangway=Get<Transform>(controller,"gangplank");
        sailor=Get<Transform>(captain,"sailor");
        var old=Get<Collider[]>(captain,"walkable");
        var retained=old.Where(c=>!c.transform.IsChildOf(ship)).ToArray();
        var prefab=AssetDatabase.LoadAssetAtPath<GameObject>(Model);
        if(install)
        {
            ship.position=new Vector3(.29f,-.02f,5.52f);
            sloop=SloopRig.Attach(ship,prefab,captain);
            deck=ship.Find("SloopRig");
            sloop.Apply(0,0,0);
            foreach(string name in new[]{"FishingRig","DeckPlanking","MastSupport","WalkableDeck","ForeDeck","Tiller","Helm","Boarding"})
                Need(!ship.Find(name).gameObject.activeInHierarchy,"Stale "+name);
            Need(!Get<Transform>(controller,"sail").gameObject.activeInHierarchy,"Visible old sail");
            Need(!Get<Transform>(controller,"tiller").gameObject.activeInHierarchy,"Visible old tiller");
            bool duplicate=false;
            try{SloopRig.Attach(ship,prefab,captain);}
            catch(InvalidOperationException){duplicate=true;}
            Need(duplicate,"Duplicate install");
            var floors=Get<Collider[]>(captain,"walkable");
            Need(retained.All(c=>floors.Contains(c)) && floors.Length==retained.Length+11,"Walkable list");
            Need(floors.All(c=>!c.transform.IsChildOf(ship) || c.transform.IsChildOf(deck)),"Fishing proxy");
            Need(ship.GetComponentsInChildren<Collider>().Length==26,"Expected 26 proxies");
            Need(gangway && floors.Contains(gangway.GetComponent<Collider>()),"Gangway removed");
            gangway.gameObject.SetActive(true);
            var town=IslandChart.Town;
            var foot=new Vector3((float)town.FootX,.508f,(float)town.FootZ);
            var end=ship.TransformPoint(-1.15f,1.21f,-1.63f);
            var tilt=Quaternion.LookRotation(end-foot);
            gangway.SetPositionAndRotation((foot+end)*.5f-tilt*Vector3.up*.035f,tilt);
            gangway.localScale=new Vector3(1.15f,.07f,(end-foot).magnitude);
        }
        GameState.CurrentShip=ShipState.CreateNew("motion-fixture",ShipTypeSeed.Find(install?"sloop":"small_fishing"),"fixture");
        Physics.SyncTransforms();
        captain.Initialize(saved);
        step=(Func<Vector3,bool>)Delegate.CreateDelegate(typeof(Func<Vector3,bool>),captain,typeof(HarborWalker).GetMethod("TryStep",Private));
        play=(Action<AnimationClip,float>)Delegate.CreateDelegate(typeof(Action<AnimationClip,float>),captain,typeof(HarborWalker).GetMethod("Play",Private));
    }

    static void Hire(int count,bool veteran=true)
    {
        var people=new List<CrewMember>();
        for(int i=GameState.CrewAgents.Count;i<count;i++)
        {
            var actor=CrewMember.Create("rig-test-"+i,"Deck hand "+i);
            people.Add(actor);
            GameState.CurrentShip.CrewIds.Add(actor.Id);
        }
        typeof(GameState).GetMethod("PublishCrew",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{people});
        if(veteran && count>0 && people.Any(p=>p.Id=="rig-test-0"))captain.DressVeteran("rig-test-0");
        captain.RefreshHands();
        captain.RefreshHands();
        play(Get<AnimationClip>(captain,"idle"),.02f);
        int expected=count-(veteran && count>0?1:0);
        int actual=ship.Cast<Transform>().Count(t=>t.name.StartsWith("Deckhand_",StringComparison.Ordinal) && t.gameObject.activeInHierarchy);
        Need(actual==expected,"Hand count "+actual+" expected "+expected);
        Need(sailor.gameObject.activeSelf==(veteran && count>0),"Veteran visibility");
    }

    static void People(bool full)
    {
        var transforms=ship.Cast<Transform>().Where(t=>(t==sailor || t.name.StartsWith("Deckhand_",StringComparison.Ordinal))&&
            t.gameObject.activeInHierarchy).ToArray();
        float nearest=float.MaxValue,worst=0;
        var mesh=new Mesh();
        foreach(var actor in transforms)
        {
            foreach(var other in transforms)if(other!=actor) nearest=Mathf.Min(nearest,Vector3.Distance(actor.position,other.position));
            var skin=actor.GetComponentsInChildren<SkinnedMeshRenderer>().Single(r=>r.enabled);
            skin.BakeMesh(mesh,false);
            var basis=ship.worldToLocalMatrix*Matrix4x4.TRS(skin.transform.position,skin.transform.rotation,Vector3.one);
            var low=mesh.vertices.Min(v=>basis.MultiplyPoint3x4(v).y);
            worst=Mathf.Max(worst,Mathf.Abs(low-1.20f));
            Need(sloop.Deck.Any(c=>c.Raycast(new Ray(actor.position+ship.up*.12f,-ship.up),out var _,.22f)),"No crew support");
        }
        Object.DestroyImmediate(mesh);
        Log($"crew={transforms.Length} nearest={(transforms.Length<2?"n/a":nearest.ToString("F4"))} maxSoleError={worst:F6}");
        Need((!full || transforms.Length==12) && nearest>.85f && worst<.02f,"Crew support");
    }

    static void Route(int people,string label,params Vector3[] points)
    {
        int index=0;
        int failed=0;
        captain.transform.SetParent(null,true);
        captain.transform.position=points[0];
        for(int i=0;i<points.Length-1;i++)
        {
            int n=Mathf.Max(1,Mathf.CeilToInt(Vector3.Distance(points[i],points[i+1])/.055f));
            for(int j=i==0?0:1;j<=n;j++)
            {
                var p=Vector3.Lerp(points[i],points[i+1],j/(float)n);
                if(index>0)p.y=captain.transform.position.y;
                bool ok=step(p);
                if(!ok)failed++;
                var q=ship.InverseTransformPoint(p);
                samples.Add(FormattableString.Invariant($"{people},{label},{index++},{q.x:F5},{q.y:F5},{q.z:F5},{captain.Mode},{ok},{captain.AtHelm}"));
            }
        }
        Log($"{people} {label} probes={index} blocked={failed} final={captain.Mode} helm={captain.AtHelm}");
        conflicts+=failed;
    }
    static void Routes(int count)
    {
        Vector3 P(float x,float z)=>ship.TransformPoint(x,1.2f,z);
        var start=new Vector3((float)IslandChart.Town.FootX,.48f,(float)IslandChart.Town.FootZ-.21f);
        foreach(int side in new[]{-1,1})
        {
            var gate=P(-1.15f,side*1.755f);
            Route(count,"fore"+side,gate,P(-1.15f,0),P(.771f,0),P(.771f,side*.745f),P(3.961f,side*.745f),P(3.961f,0));
            var aft=new[]{gate,P(-1.15f,0),P(-2.03f,0),P(-2.03f,side*.81f),P(-3.96f,side*.81f),P(-3.96f,0),P(-4.8f,0)};
            if(side<0)aft=new[]{start}.Concat(aft).ToArray();
            Route(count,"helm"+side,aft);
            Need(captain.AtHelm,"Helm unreachable");
            captain.TakeHelm(true);
            Need(captain.Steering && captain.Mode=="helm","Not at helm");
            captain.TakeHelm(false);
            Route(count,"back"+side,aft.Reverse().ToArray());
            if(side<0)Need(captain.Mode=="shore","Did not return ashore");
        }
        foreach(var obstacle in ship.Find("SloopRig/Obstacles").GetComponentsInChildren<BoxCollider>())
        {
            var point=obstacle.transform.position;
            point.y=ship.position.y+1.20f;
            Need(!step(point),"Can cross "+obstacle.name);
        }
    }

    static VoyageSnapshot Roundtrip(string mode,Vector3 p,float yaw)
    {
        var factory=typeof(FishingBoat).GetMethod("AtBerth",new[]{typeof(IslandSite),typeof(string)});
        var vessel=factory!=null ? (FishingBoat)factory.Invoke(null,new object[]{IslandChart.Town,"sloop"})
            : new FishingBoat(.29,5.52,90);
        vessel.AssignHelm(mode=="helm"?HelmSource.Player:HelmSource.None);
        var source=new VoyageSnapshot(68,0,vessel.ExportSnapshot(),mode,p.x,p.y,p.z,yaw);
        var fields=typeof(VoyageSnapshot).GetMethod("ToFields",Private).Invoke(source,null);
        var json=typeof(VoyageSnapshot).Assembly.GetType("Whalebone.Systems.Save.SaveJson",true);
        var text=(string)json.GetMethod("Stringify",new[]{typeof(object)}).Invoke(null,new[]{fields});
        var parsed=json.GetMethod("Parse").Invoke(null,new object[]{text});
        return (VoyageSnapshot)typeof(VoyageSnapshot).GetMethod("FromFields",BindingFlags.Static|BindingFlags.NonPublic)
            .Invoke(null,new[]{parsed});
    }
    static void Resume(string mode,Vector3 p,float yaw)
    {
        Open(true,Roundtrip(mode,p,yaw));
        Log($"read {mode} -> {captain.Mode} local={captain.transform.localPosition.ToString("F5")} yaw={captain.transform.localEulerAngles.y:F3}");
        Need(captain.Mode==mode && Vector3.Distance(captain.transform.localPosition,p)<.004f &&
             Mathf.Abs(Mathf.DeltaAngle(yaw,captain.transform.localEulerAngles.y))<.01f,"Read "+mode);
    }

    static void Pose()
    {
        var bones=captain.Rig.GetComponentsInChildren<Transform>(true);
        Transform B(string name)=>bones.Single(t=>t.name==name);
        Vector3 Local(Vector3 p)=>ship.InverseTransformPoint(p);
        foreach(float angle in new[]{-1f,-.5f,0,.5f,1f})
        {
            sloop.Apply(1,10,angle);
            play(Get<AnimationClip>(captain,"idle"),.02f);
            foreach(string side in new[]{"Left","Right"})
            {
                var upper=B(side+"Arm");
                var elbow=B(side+"ForeArm");
                var wrist=B(side+"Hand");
                var palm=Vector3.Lerp(B(side+"HandIndex1").position,B(side+"HandThumb1").position,.35f);
                var target=sloop.Tiller.TransformPoint(1.358f,.229f,0);
                float length=Vector3.Distance(upper.position,elbow.position)+Vector3.Distance(elbow.position,wrist.position)+Vector3.Distance(palm,wrist.position);
                var a=Local(palm);var b=Local(target);
                grips.Add(FormattableString.Invariant($"{angle},{side},{a.x:F5},{a.y:F5},{a.z:F5},{b.x:F5},{b.y:F5},{b.z:F5},{Vector3.Distance(target,palm):F5},{Vector3.Distance(upper.position,target):F5},{length:F5}"));
            }
        }
    }

    static void Shot(Camera view,string name,Vector3 p,Vector3 aim,float fov)
    {
        var rt=RenderTexture.GetTemporary(1280,720,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
        var prev=RenderTexture.active;
        view.transform.position=ship.TransformPoint(p);
        view.transform.LookAt(ship.TransformPoint(aim));
        view.fieldOfView=fov;
        view.targetTexture=rt;
        foreach(var r in ship.GetComponentsInChildren<SkinnedMeshRenderer>())if(r.enabled){r.enabled=false;r.enabled=true;}
        view.Render();
        view.Render();
        RenderTexture.active=rt;
        var image=new Texture2D(1280,720,TextureFormat.RGB24,false);
        image.ReadPixels(new Rect(0,0,1280,720),0,0);
        image.Apply();
        File.WriteAllBytes(Path.Combine(output,name+".png"),image.EncodeToPNG());
        Object.DestroyImmediate(image);
        view.targetTexture=null;
        RenderTexture.active=prev;
        RenderTexture.ReleaseTemporary(rt);
    }

    static void Sweep()
    {
        var towels=deck.Find("Visual").GetComponentsInChildren<SkinnedMeshRenderer>();
        Need(towels.Length==3,"Expected moving main, jib and lines");
        var support=towels.Select(skin=>
        {
            var helper=new GameObject("Check_"+skin.name);
            helper.layer=29;
            helper.transform.SetParent(skin.transform,false);
            return helper.AddComponent<MeshCollider>();
        }).ToArray();
        var compiled=towels.Select(item=>new Mesh()).ToArray();
        var cases=new List<string>{"sail,trim,points,body_contacts,clearance_contacts,first_contact,main_bottom,jib_bottom"};
        var positions=samples.Where(t=>t.StartsWith("12,",StringComparison.Ordinal)).Select(t=>
        {
            var a=t.Split(',');
            return new Vector3(float.Parse(a[3],System.Globalization.CultureInfo.InvariantCulture),
                1.20f,float.Parse(a[5],System.Globalization.CultureInfo.InvariantCulture));
        }).Where(v=>Mathf.Abs(v.z)<1.8f).Distinct().ToList();
        for(int i=0;i<12;i++)positions.Add(ship.InverseTransformPoint(sloop.Station(i).position));
        int events=0,clearances=0;
        try
        {
            foreach(float area in new[]{0,.25f,.5f,.75f,1f})
            foreach(float trim in new[]{0,18,36,54,90})
            {
                sloop.Apply(area,trim,0);
                float main=10,jib=10;
                for(int n=0;n<towels.Length;n++)
                {
                    var skin=towels[n];
                    support[n].sharedMesh=null;
                    skin.BakeMesh(compiled[n],false);
                    compiled[n].RecalculateBounds();
                    var bound=skin.localBounds;
                    Need(bound.Contains(compiled[n].bounds.min) && bound.Contains(compiled[n].bounds.max),
                        "Culling envelope "+skin.name+" "+bound+" actual "+compiled[n].bounds);
                    var toVessel=ship.worldToLocalMatrix*skin.transform.localToWorldMatrix;
                    float low=compiled[n].vertices.Min(p=>toVessel.MultiplyPoint3x4(p).y)-1.2f;
                    if(skin.name=="Main") main=low;
                    if(skin.name=="Jib") jib=low;
                    support[n].sharedMesh=compiled[n];
                }
                Physics.SyncTransforms();
                int body=0,clearance=0;
                string first="";
                foreach(var v in positions)
                {
                    var p=ship.TransformPoint(v);
                    if(Physics.CheckCapsule(p+ship.up*.32f,p+ship.up*1.5f,.23f,1<<29))body++;
                    var hits=Physics.OverlapCapsule(p+ship.up*.319f,p+ship.up*1.75f,.30f,1<<29);
                    if(hits.Length==0)continue;
                    clearance++;
                    if(first=="")first=$"{hits[0].name}_{v.x:F3}_{v.z:F3}";
                }
                cases.Add(FormattableString.Invariant($"{area},{trim},{positions.Count},{body},{clearance},{first},{main:F5},{jib:F5}"));
                events+=body;
                clearances+=clearance;
            }
            Log($"rig sweep cases={cases.Count-1} points={positions.Count} body={events} reserve={clearances}");
            Need(events==0 && clearances==0,"Active line swept a player or crew clearance");
        }
        finally
        {
            foreach(var helper in support)Object.DestroyImmediate(helper.gameObject);
            foreach(var baked in compiled)Object.DestroyImmediate(baked);
            File.WriteAllLines(Path.Combine(output,"sweep.csv"),cases);
        }
    }

    static void FollowTiller()
    {
        var bones=captain.Rig.GetComponentsInChildren<Transform>(true);
        var index=bones.Single(b=>b.name=="LeftHandIndex1");
        var thumb=bones.Single(b=>b.name=="LeftHandThumb1");
        var torch=new GameObject("ProbeTorch");
        var points=new List<string>{"frame,helm,target_error,root_error,grip_to_axis,torch_distance"};
        float worst=0;
        for(int i=0;i<=100;i++)
        {
            float rudder=Mathf.Sin(i*Mathf.PI/25);
            ship.rotation=Quaternion.Euler(5*Mathf.Sin(i*.05f),i*1.73f,8*Mathf.Sin(i*.085f));
            ship.position=new Vector3(.29f,.17f*Mathf.Sin(.13f*i),5.52f);
            sloop.Apply(i/100f,54,rudder);
            play(Get<AnimationClip>(captain,"idle"),.02f);
            captain.HoldTorch(torch.transform);
            var palm=Vector3.Lerp(index.position,thumb.position,.35f);
            var handle=sloop.Tiller.TransformPoint(1.358f,.229f,0);
            float error=Vector3.Distance(handle+ship.up*.041f,palm);
            float rootError=Vector3.Distance(captain.transform.position,sloop.Helm.position);
            float gap=Vector3.Distance(palm,handle);
            float separation=Vector3.Distance(torch.transform.position,palm);
            points.Add(FormattableString.Invariant($"{i},{rudder:F5},{error:F8},{rootError:F7},{gap:F6},{separation:F6}"));
            Need(error<.005f && rootError<.001f && separation>.30f,"Tiller follow "+i);
            worst=Mathf.Max(worst,error);
        }
        File.WriteAllLines(Path.Combine(output,"tilt.csv"),points);
        Log($"101 poses grip maxError={worst:F7} m with torch");
        Object.DestroyImmediate(torch);
        ship.rotation=Quaternion.identity;
        ship.position=new Vector3(.29f,-.02f,5.52f);
        Physics.SyncTransforms();
        captain.ReleaseGrip();
        captain.TakeHelm(false);
        Need(captain.Mode=="deck" && Mathf.Abs(captain.Rig.localPosition.x)<.001f &&
            Mathf.Abs(captain.Rig.localPosition.z)<.001f,"Dismount reset");
        captain.TakeHelm(true);
        play(Get<AnimationClip>(captain,"idle"),.02f);
    }

    static void Views()
    {
        var cam=new GameObject("Rig camera").AddComponent<Camera>();
        cam.nearClipPlane=.035f;
        cam.farClipPlane=700;
        ship.position=new Vector3(46,-.02f,52);
        var weather=new WeatherClock(68,9800,WeatherModel.Coastal).Current;
        ship.GetComponent<HarborAtmosphere>().RenderFrame(weather,Get<Light>(controller,"sunlight"),cam);
        Get<HarborWater>(controller,"water").RenderFrame(weather,new SeaSampler(),ship.position,ship.right,0);
        foreach(float area in new[]{0,.5f,1})
        {
            sloop.Apply(area,24,0);
            play(Get<AnimationClip>(captain,"idle"),.02f);
            Shot(cam,"sail-"+area*100,new Vector3(8,9,-23),new Vector3(.95f,6.89f,0),37);
        }
        sloop.Apply(1,22,0);
        play(Get<AnimationClip>(captain,"idle"),.02f);
        Shot(cam,"helm",new Vector3(-5.271f,2.83f,1.42f),new Vector3(-4.97f,2.26f,0),55);
        Shot(cam,"helm-front",new Vector3(-4.56f,2.43f,1.347f),new Vector3(-4.997f,2.27f,0),61);
        Shot(cam,"deck",new Vector3(-8.51f,5.32f,-3.412f),new Vector3(-.34f,1.63f,0),48);
    }

    public static void Run()
    {
        string root=Path.GetFullPath(Path.Combine(Application.dataPath,"../.."));
        Need(File.Exists(Path.Combine(root,".sloop-game")),"Disposable project only");
        output=Path.Combine(root,"report",File.ReadAllText(Path.Combine(root,"check-case.txt")).Trim());
        Directory.CreateDirectory(output);
        File.WriteAllText(Path.Combine(output,"audit.txt"),"");
        try
        {
            Open(false);
            Need(step(ship.TransformPoint(-1.12f,.51f,0)) && captain.AtHelm,"Original fishing regression");
            Log("original fishing helm pass");
            Open(true);
            Hire(0);
            Routes(0);
            Open(true);
            Hire(1);
            People(false);
            Routes(1);
            Hire(4);
            People(false);
            Routes(4);
            Hire(12);
            People(true);
            Routes(12);
            Open(true);
            Hire(12,false);
            People(true);
            Routes(-12);
            Resume("deck",new Vector3(-1.15f,1.2f,0),37);
            Resume("helm",new Vector3(-4.8f,1.2f,0),90);
            Hire(4);
            Pose();
            FollowTiller();
            Sweep();
            Hire(12);
            Views();
            Need(conflicts==0,"Blocked route samples "+conflicts);
            Log("SLOOP RIG PASS");
        }
        finally
        {
            File.WriteAllLines(Path.Combine(output,"walk.csv"),samples);
            File.WriteAllLines(Path.Combine(output,"grip.csv"),grips);
            Reset();
        }
    }
}
#endif
