using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Whalebone.Systems.Ecology;

/// <summary>在三岛航行的实际镜头观察海面。只记录，不改航线、不指定动物位置。</summary>
public sealed partial class VoyageProbe
{
    private static readonly Dictionary<string,int> tracks=new Dictionary<string,int>();
    private static readonly HashSet<AnimalKind> recorded=new HashSet<AnimalKind>();
    private static bool photographed, dismissed;
    private static long nextObservation;

    private static IEnumerator ObserveWater()
    {
        // Read the same tick as LateUpdate, even when the test driver accelerated the physics clock.
        yield return new WaitForEndOfFrame();
        long tick=voyage.Tick;
        if (tick<nextObservation) yield break;
        nextObservation=tick+12;
        var school=GameObject.Find("LocalMarineLife");
        if (!school)
        {
            dismissed |= tracks.Count!=0;
            yield break;
        }
        Transform subject=null;
        var path=Path.Combine(root,mode+"-animals.csv");
        if (!File.Exists(path)) File.WriteAllText(path,"tick,track,x,y,z,metres,visible\n");
        var view=Camera.main;
        foreach (Transform body in school.transform)
        {
            if (!body.gameObject.activeInHierarchy) continue;
            string label=body.name;
            if (tracks.TryGetValue(label,out int id) && body.GetInstanceID()!=id)
                throw new InvalidDataException("Duplicate animal "+label);
            tracks[label]=body.GetInstanceID();
            var pieces=label.Split('-');
            var kind=(AnimalKind)Enum.Parse(typeof(AnimalKind),pieces[1]);
            var skin=body.GetComponentInChildren<SkinnedMeshRenderer>();
            int expected=kind switch
            {
                AnimalKind.Humpback or AnimalKind.Bottlenose or AnimalKind.ReefShark => 12,
                AnimalKind.GreenTurtle => 19,
                AnimalKind.Macaw or AnimalKind.Iguana => 14,
                _ => 13
            };
            if (!skin || skin.sharedMesh.blendShapeCount!=expected || body.GetComponentInChildren<Collider>())
                throw new InvalidDataException("Wrong animal mesh or collision");
            float weight=0;
            for(int k=0;k<expected;k++) weight+=skin.GetBlendShapeWeight(k);
            if (Mathf.Abs(100-weight)>.01f) throw new InvalidDataException("Pose weights");
            var p=body.position;
            float distance=Vector3.Distance(p,walker.transform.position);
            var uv=view.WorldToViewportPoint(p);
            bool visible=uv.z>0 && uv.x>.06f && uv.x<.94f && uv.y>.12f && uv.y<.90f;
            File.AppendAllText(path,FormattableString.Invariant($"{tick},{label},{p.x:F4},{p.y:F4},{p.z:F4},{distance:F2},{visible}\n"));
            if (visible && !recorded.Contains(kind) && distance<56 && (kind!=AnimalKind.Bottlenose || p.y>.24f))
            {
                subject=body;
                recorded.Add(kind);
                break;
            }
        }
        if (subject)
        {
            float prior=Time.timeScale;
            Time.timeScale=1;
            yield return Shot(subject.name);
            if (pilot!=null) Time.timeScale=prior;
            photographed=true;
        }
    }

    private static void CheckObservations()
    {
        Check(tracks.Count<=FaunaField.Capacity,"bounded marine population");
        if (mode=="island-out")
        {
            Check(tracks.ContainsKey("Marine-Bottlenose-10") && tracks.ContainsKey("Marine-Bottlenose-11"),
                "same pair of dolphins beside the moving vessel");
            Check(dismissed && photographed,"visible from helm and left after contact");
        }
    }
}
