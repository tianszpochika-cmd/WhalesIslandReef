#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.Media;
using UnityEditor.SceneManagement;
using UnityEngine;
using Whalebone.Gameplay;
using Whalebone.Gameplay.UI;
using Whalebone.Systems.Navigation;
using Object = UnityEngine.Object;

/// <summary>只在独立项目的编辑器进程运行，用两艘临时船逐步对照实际的 FixedUpdate 和纯系统结果。</summary>
public static class ReefMotion
{
    private const int Width = 1280, Height = 720, Count = 150;
    private static readonly List<string> Records = new List<string>
    { "tick,video_frame,sail,trim,wind_e,wind_n,reef,arc,reverse,sin,cos,differing_fields" };
    private static readonly BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly SeaSampler Sea = new SeaSampler();
    private static WeatherClock clock;
    private static FishingBoat ship, reference;
    private static HarborVoyage voyage;
    private static SkinnedMeshRenderer cloth;
    private static Transform sail;
    private static Action step;
    private static Camera view;
    private static Texture2D image;
    private static RenderTexture frame;
    private static MediaEncoder encoder;
    private static int index;
    private static string output;
    private static Light sun;
    private static HarborWater water;
    private static HarborAtmosphere sky;
    private static string phase;
    private static object Get(string name) => typeof(HarborVoyage).GetField(name,Private).GetValue(voyage);
    private static void Set(string name, object value) => typeof(HarborVoyage).GetField(name,Private).SetValue(voyage,value);

    public static void Run()
    {
        var root = Path.GetFullPath(Path.Combine(Application.dataPath,"../.."));
        if (!File.Exists(Path.Combine(root,".sail-lab"))) throw new InvalidOperationException("Missing isolated lab");
        output=Path.Combine(root,"report");
        EditorSceneManager.OpenScene("Assets/Scenes/InitialHarbor.unity");
        voyage = Object.FindFirstObjectByType<HarborVoyage>();
        sail = (Transform)Get("sail");
        cloth = sail.GetComponentInChildren<SkinnedMeshRenderer>();
        water = (HarborWater)Get("water");
        sky = voyage.GetComponent<HarborAtmosphere>();
        sun = (Light)Get("sunlight");
        clock = new WeatherClock(68,11250,WeatherModel.Coastal);
        ship = new FishingBoat(voyage.transform.position.x,voyage.transform.position.z,90);
        reference = FishingBoat.Restore(ship.ExportSnapshot());
        view = new GameObject("Moored sail camera").AddComponent<Camera>();
        view.transform.position = voyage.transform.position + new Vector3(-3.7f,3.45f,-8.25f);
        view.transform.LookAt(voyage.transform.position + new Vector3(-.60f,2.97f,0f));
        view.fieldOfView = 43;
        view.farClipPlane = 500;
        view.enabled = false;
        var routes = new HarborRoutes(voyage,ship,(MarketCounter)Get("market"),view,
            (HarborInstruments)Get("instruments"),clock);
        Set("boat",ship);
        Set("clock",clock);
        Set("clear",(Func<double,double,double,bool>)IslandChart.CanOccupy);
        Set("canvas",new FishingSail(sail));
        Set("sailScale",sail.localScale);
        Set("sailBase",sail.localPosition);
        Set("sailRotation",sail.localRotation);
        Set("tillerRotation",((Transform)Get("tiller")).localRotation);
        Set("routes",routes);
        step = (Action)Delegate.CreateDelegate(typeof(Action),voyage,
            typeof(HarborVoyage).GetMethod("FixedUpdate",Private));
        frame=RenderTexture.GetTemporary(Width,Height,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
        view.targetTexture = frame;
        image = new Texture2D(Width,Height,TextureFormat.RGBA32,false);
        var video = new VideoTrackAttributes {
            frameRate = new MediaRational(25), width=Width, height=Height, includeAlpha=false
        };
        encoder = new MediaEncoder(Path.Combine(output,"sail-motion.mp4"),video);
        phase = "tick";
        EditorApplication.update += Next;
        EditorApplication.QueuePlayerLoopUpdate();
    }

    private static void Tick(int i)
    {
        double area = Math.Min(1,Math.Max(0,Math.Min(i-25,275-i)*.013));
        double trim = Math.Min(64,Math.Max(16, 64 - Math.Abs(i-150)*.9));
        void Input(FishingBoat boat)
        {
            boat.Command(HelmSource.Player,VesselCommand.Sail,area);
            boat.Command(HelmSource.Player,VesselCommand.Trim,trim);
        }
        Input(ship);
        Input(reference);
        var weather = clock.Next;
        reference.Step(weather,Sea,IslandChart.CanOccupy);
        step();
        var actual = ship.ExportSnapshot().ToFields();
        var expected = reference.ExportSnapshot().ToFields();
        int changed = expected.Count(p=>!actual.TryGetValue(p.Key,out object value) || !Equals(value,p.Value));
        if (expected.Count!=21 || changed!=0 || clock.Tick!=weather.Tick ||
            !ship.IsAnchored || sail.localScale!=Vector3.one)
            throw new InvalidOperationException($"Vessel state mismatch at step {i}");
        float W(int key) => cloth.GetBlendShapeWeight(key);
        Records.Add(FormattableString.Invariant($"{clock.Tick},{index},{area:F4},{trim:F3},{weather.WindEast:F4},{weather.WindNorth:F4},{W(0):F3},{W(1):F3},{W(2):F3},{W(3):F3},{W(4):F3},{changed}"));
    }

    private static readonly List<string> Walk = new List<string>{"tick,sail,trim,sample,x,y,z,mode,at_helm"};

    private static void Gangplank()
    {
        var captain=(HarborWalker)Get("captain");
        var actor=captain.transform;
        var prior=actor.parent;
        var pos=actor.position;
        var rot=actor.rotation;
        var walk=(Func<Vector3,bool>)Delegate.CreateDelegate(typeof(Func<Vector3,bool>),captain,
            typeof(HarborWalker).GetMethod("TryStep",Private));
        var helm=(Transform)typeof(HarborWalker).GetField("helm",Private).GetValue(captain);
        Physics.SyncTransforms();
        var town=IslandChart.Town;
        var foot=new Vector3((float)town.FootX,.508f,(float)town.FootZ-.12f);
        var deck=voyage.transform.TransformPoint(-.86f,.518f,-.47f);
        int sample=0;
        void Segment(Vector3 a,Vector3 b)
        {
            int count=Mathf.CeilToInt(Vector3.Distance(a,b)/.065f);
            for (int n=0;n<=count;n++)
            {
                var point=Vector3.Lerp(a,b,n/(float)count);
                if (sample>0) point.y=actor.position.y;
                if (!walk(point)) throw new InvalidOperationException($"Blocked at tick {clock.Tick} step {sample} {point}");
                var p=actor.position;
                Walk.Add(FormattableString.Invariant($"{clock.Tick},{ship.Sail:F4},{ship.TrimDegrees:F3},{sample++},{p.x:F4},{p.y:F4},{p.z:F4},{captain.Mode},{captain.AtHelm}"));
            }
        }
        try
        {
            Segment(foot,deck);
            Segment(deck,helm.position);
            if (!captain.AtHelm) throw new InvalidOperationException("Not at the helm");
            Segment(helm.position,deck);
            Segment(deck,foot);
            if (captain.Mode!="shore") throw new InvalidOperationException("Did not disembark");
            File.WriteAllLines(Path.Combine(output,"walk.csv"),Walk);
        }
        finally
        {
            actor.SetParent(prior,true);
            actor.SetPositionAndRotation(pos,rot);
        }
    }

    private static void UnderWay()
    {
        var csv = new List<string>{"tick,x,z,heading,speed,sail,trim,step,differing_fields"};
        ship.Command(HelmSource.Player,VesselCommand.WeighAnchor);
        reference.Command(HelmSource.Player,VesselCommand.WeighAnchor);
        ship.Command(HelmSource.Player,VesselCommand.AutoTrim);
        reference.Command(HelmSource.Player,VesselCommand.AutoTrim);
        double initial=ship.X;
        for (int i=0;i<900;i++)
        {
            double area=Math.Min(1,Math.Min(i,899-i)*.013);
            double rudder=i>=400 && i<485 ? -.5 : 0;
            void Input(FishingBoat boat)
            {
                boat.Command(HelmSource.Player,VesselCommand.Sail,area);
                boat.Command(HelmSource.Player,VesselCommand.Rudder,rudder);
            }
            Input(ship);
            Input(reference);
            var weather=clock.Next;
            var result=reference.Step(weather,Sea,IslandChart.CanOccupy);
            step();
            var actual=ship.ExportSnapshot().ToFields();
            var expected=reference.ExportSnapshot().ToFields();
            int delta=expected.Count(p=>!actual.TryGetValue(p.Key,out object value) || !Equals(value,p.Value));
            if (expected.Count!=21 || delta!=0 || clock.Tick!=weather.Tick || ship.IsAnchored || sail.localScale!=Vector3.one)
                throw new InvalidOperationException("Sailing regression at "+i);
            csv.Add(FormattableString.Invariant($"{clock.Tick},{ship.X:F6},{ship.Z:F6},{ship.Heading:F6},{ship.Speed:F6},{ship.Sail:F4},{ship.TrimDegrees:F4},{result},{delta}"));
        }
        File.WriteAllLines(Path.Combine(output,"underway.csv"),csv);
        if (ship.X - initial < 1) throw new InvalidOperationException("No departure");
        Debug.Log($"Reef underway PASS {ship.X-initial:F5} east 18900 fields");
    }

    private static void Next()
    {
        try
        {
            if (phase=="tick")
            {
                Tick(index*2);
                Tick(index*2+1);
                if (index==0 || index==31 || index==75) Gangplank();
                var weather = clock.Current;
                sky.RenderFrame(weather,sun,view);
                water.RenderFrame(weather,Sea,voyage.transform.position,voyage.transform.right,0f);
                phase = "capture";
            }
            else
            {
                var last = RenderTexture.active;
                view.Render();
                if (index==0) view.Render();
                RenderTexture.active=frame;
                image.ReadPixels(new Rect(0,0,Width,Height),0,0);
                image.Apply();
                if (!encoder.AddFrame(image)) throw new InvalidOperationException("Failed encoding frame "+index);
                if (index%25==0 || index==Count-1)
                    File.WriteAllBytes(Path.Combine(output,$"dynamic-{index:000}.png"),image.EncodeToPNG());
                RenderTexture.active=last;
                index++;
                phase = "tick";
            }
            if (index<Count) EditorApplication.QueuePlayerLoopUpdate();
            else
            {
                File.WriteAllLines(Path.Combine(output,"dynamic.csv"),Records);
                UnderWay();
                Debug.Log($"Reef motion PASS {index} frames {(Records.Count-1)*21} fields");
                Finish(0);
            }
        }
        catch (Exception error)
        {
            Debug.LogException(error);
            Finish(1);
        }
    }

    private static void Finish(int result)
    {
        EditorApplication.update -= Next;
        encoder.Dispose();
        Object.DestroyImmediate(image);
        view.targetTexture = null;
        RenderTexture.ReleaseTemporary(frame);
        EditorApplication.Exit(result);
    }
}
#endif
