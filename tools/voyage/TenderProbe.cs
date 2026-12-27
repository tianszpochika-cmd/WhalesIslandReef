using System;
using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Whalebone.Gameplay;
using Whalebone.Gameplay.UI;
using Whalebone.Systems.Navigation;
using State = Whalebone.Systems.Save.GameState;

/// <summary>独立可执行程序验证艇、岸和母船。只发键鼠和调回放倍率，绝不改船位和计时器。</summary>
public sealed partial class VoyageProbe
{
    private static bool Offshore => Environment.GetEnvironmentVariable("WIR_OFFSHORE")=="1";
    private static IEnumerator SkiffBoard(IslandSite site)
    {
        yield return Board(site);
        yield return Press(Key.K);
        Check(!GameObject.Find("Tender") && walker.Steering, "launch blocked while at helm");
        if (Offshore)
        {
            yield return Press(Key.Space);
            yield return Press(Key.W,.83f);
            yield return new WaitForSecondsRealtime(2.8f);
            yield return Press(Key.S,1.20f);
            yield return new WaitForSecondsRealtime(1.2f);
            yield return Press(Key.Space);
            yield return Wait(8);
            Debug.Log("[Tender] offshore "+voyage.transform.position.ToString("F3"));
            Check(!voyage.Connected && voyage.Docked==null, "actual mother left the berth");
            yield return Shot("offshore");
        }
        yield return Press(Key.E);
        yield return Press(Key.K);
        Check(!GameObject.Find("Tender"),"must really stand at rail");
        var anchor=voyage.transform;
        var passage=anchor.TransformPoint(-.86f,.51f,.6f);
        yield return Walk(passage.x,passage.z);
        passage=anchor.TransformPoint(0,.51f,.6f);
        yield return Walk(passage.x,passage.z);
        Debug.Log("[Tender] rail "+walker.transform.localPosition.ToString("F3"));
        yield return Shot("rail");
        yield return Press(Key.K);
        yield return Wait(12);
        Debug.Log("[Tender] launch "+G("HarborControls").GetComponent<Text>().text);
        Check(voyage.TestSkiff.Rowing && walker.OnSkiff && !voyage.Connected &&
            !GameObject.Find("Gangplank") && walker.transform.parent==G("Tender").transform,
            "launched from port side and raised gangway");
        Check(State.Voyage.Mode=="skiff" && State.Voyage.Skiff.Side==SkiffSide.Port &&
            !voyage.TestSkiff.PausedForSave, "first launch saved");
        yield return Shot("launch");
        yield return new WaitForEndOfFrame();
        var tender=G("Tender").transform;
        var first=tender.Find("PortOar").localPosition;
        var second=tender.Find("StarboardOar").localPosition;
        bool bow=State.Voyage.Skiff.TowardBow;
        Check(Mathf.Abs((bow ? first : second).x)>.43f && Mathf.Abs((bow ? second : first).x)<.39f,
            "mother side folded, free side has a short stroke");
    }

    private static IEnumerator TestTenderInputs()
    {
        var actor=State.CrewAgents.First();
        var role=actor.Role;
        foreach (var key in new[] {Key.E,Key.Space,Key.T,Key.G,Key.B,Key.F,Key.R,Key.J}) yield return Press(key);
        Check(!walker.Steering && walker.OnSkiff && actor.Role==role && !GameObject.Find("ShipStores") &&
              !GameObject.Find("MarketPanel") && !GameObject.Find("CaptainsLog") &&
              !GameObject.Find("CrewPanel"),"mother controls unavailable from skiff");
        yield return Press(Key.L);
        Check(G("LogJournal") && !G("LogHire").GetComponent<Button>().interactable,"journal read only away");
        yield return Esc();
        yield return Press(Key.M);
        yield return Wait(14);
        var frozen=voyage.Tick;
        yield return Press(Key.W);
        Check(Time.timeScale==0 && voyage.Tick==frozen && G("SkiffChart").activeInHierarchy,
            "local chart freezes current, no input leak");
        yield return Shot("course");
        yield return Esc();
        Check(Time.timeScale==1 && !GameObject.Find("PausePanel"),"escape consumes local chart only");
        yield return Press(Key.Tab);
        Check(!voyage.TestSkiff.ToPier,"switch to mother");
        yield return Press(Key.Tab);
        Check(voyage.TestSkiff.ToPier,"switch to pier");
    }

    private static IEnumerator StrokeTo(bool pier)
    {
        var tender=voyage.TestSkiff;
        var craft=tender.Session;
        if (tender.ToPier!=pier) yield return Press(Key.Tab);
        yield return Press(Key.C);
        Check(tender.Assisted,"explicit steering assist");
        var limit=voyage.Tick+6800;
        var target=pier?craft.Route.Pier.Water:craft.Route.Mother.Water;
        bool open=false;
        Time.timeScale=5;
        while(tender.Assisted && voyage.Tick<limit)
        {
            if (!open && (craft.Route.Mother.Water.Distance(craft.X,craft.Z)>6 &&
                          craft.Route.Pier.Water.Distance(craft.X,craft.Z)>3))
            {
                open=true;
                Time.timeScale=1;
                yield return Shot(pier ? "oars":"row-home");
                yield return new WaitForEndOfFrame();
                var body=walker.transform.Find("ph_captain/Human_Mesh/CaptainDisplay")
                    .GetComponent<SkinnedMeshRenderer>();
                var seat=G("Tender").transform.Find("Hip");
                Check(Vector3.Distance(body.bones.First(b=>b.name=="Hips").position,seat.position)<.008f,
                    "captain remains seated");
                Time.timeScale=5;
            }
            yield return null;
        }
        Time.timeScale=1;
        Debug.Log($"[Tender] arrival x={craft.X:F3} z={craft.Z:F3} yaw={craft.Heading:F2} gap={target.Distance(craft.X,craft.Z):F3} speed={craft.Speed:F3} tick={voyage.Tick}");
        Check(!tender.Assisted && target.Distance(craft.X,craft.Z)<=.32 && craft.Speed<=.4 &&
            craft.Mode==SkiffMode.Rowing,"aligned, awaiting explicit transfer");
        yield return Press(Key.K);
    }

    private static IEnumerator TenderStage()
    {
        bool first=mode=="skiff-launch";
        string island=Environment.GetEnvironmentVariable("WIR_TENDER_PORT");
        var site=string.IsNullOrEmpty(island)? IslandChart.Town : IslandChart.Find(island);
        if (first && string.IsNullOrEmpty(island))
        {
            yield return Click("BtnNewGame");
            G("CaptainInput").GetComponent<InputField>().text="桨声";
            yield return Click("BtnConfirm");
        }
        else yield return Click("BtnContinue");
        yield return Scene("InitialHarbor");
        voyage=UnityEngine.Object.FindFirstObjectByType<HarborVoyage>();
        walker=UnityEngine.Object.FindFirstObjectByType<HarborWalker>();
        var tender=voyage.TestSkiff;
        var craft=tender.Session;
        Check((Offshore && !first ? voyage.Docked==null : voyage.Docked==site) && State.CrewAgents.Count==1 &&
              State.CurrentPlayer.Money==(site==IslandChart.Town?500:site==IslandChart.Islet?361:IslandTerms.AtVillage) &&
              UnityEngine.Object.FindObjectsByType<HarborVoyage>(FindObjectsSortMode.None).Length==1,
              "one ship, correct purse and roster");
        if(first)
        {
            yield return SkiffBoard(site);
            yield return TestTenderInputs();
            double oldX=craft.X;
            yield return Press(Key.W,1.15f);
            Check(Math.Abs(craft.X-oldX)>.15 && craft.Speed>.25,"real manual rowing");
            var blade=G("Tender").transform.Find(State.Voyage.Skiff.TowardBow ? "PortBlade" : "StarboardBlade")
                .GetComponent<AudioSource>();
            Check(blade && blade.clip && blade.clip.name.StartsWith("oar_splash_") && blade.volume>0,
                "free oar produces spatial splash");
            yield return Press(Key.C);
            Check(tender.Assisted,"player requested assist");
            yield return Press(Key.W,.16f);
            Check(!tender.Assisted,"manual oars cancel assist");
            yield return Press(Key.F5);
            Check(State.Voyage.Mode=="skiff" && Math.Abs(State.Voyage.Skiff.VelocityEast)>.1,
                "saved in motion");
            yield break;
        }
        if(mode=="skiff-land")
        {
            Check(tender.Rowing && !tender.Assisted && State.Voyage.Mode=="skiff" &&
                 craft.Speed>.05 && !voyage.Connected,"cold row with velocity, no assist");
            yield return Press(Key.L);
            Check(G("CaptainsLog") && !G("LogTrade").GetComponent<Button>().interactable,
                "journal stays readable after cold row without ledger access");
            yield return Esc();
            yield return Shot("continue");
            yield return StrokeTo(true);
            Check(craft.Mode==SkiffMode.Ashore && walker.Mode=="shore" &&
                !voyage.Connected && State.Voyage.Skiff.Mode==SkiffMode.Ashore,
                "moored tender and ashore save");
            yield return Shot("shore");
            var foot=craft.Route.Pier.Foot;
            yield return Walk((float)foot.X+(craft.Route.EastPier?-1.5f:1.5f),(float)foot.Z);
            if (Offshore)
            {
                // 栈桥南缘有货箱，沿中央偏北的空道绕行。
                yield return Walk(walker.transform.position.x,(float)foot.Z+.62f);
                yield return Walk((float)site.LandingX,(float)foot.Z+.62f);
                yield return Walk((float)site.LandingX,(float)site.LandingZ);
                yield return Walk((float)site.BerthX+.4f,(float)site.BerthZ-8.3f);
                yield return Press(Key.F);
                Check(!GameObject.Find("MarketPanel"),"counter cannot move goods to offshore mother");
                yield return Shot("counter");
                yield return Walk((float)site.LandingX,(float)site.LandingZ);
                yield return Walk((float)site.LandingX,(float)foot.Z+.62f);
                yield return Walk((float)foot.X+(craft.Route.EastPier?-1.5f:1.5f),(float)foot.Z+.62f);
                yield return Walk((float)foot.X+(craft.Route.EastPier?-1.5f:1.5f),(float)foot.Z);
            }
            yield return Press(Key.K);
            Check(craft.Mode==SkiffMode.Ashore,"cannot board from distance");
            yield return Press(Key.F5);
            Check(State.Voyage.Mode=="shore" && State.Voyage.Skiff.ShoreFoot.HasValue,
                "saved ashore without abandoning skiff");
            yield break;
        }
        if(mode=="skiff-home" || mode=="skiff-retry")
        {
            Check(craft.Mode==SkiffMode.Ashore && !voyage.Connected && G("Tender") &&
                  !GameObject.Find("Gangplank"),"tender waits at pier after restart");
            var foot=craft.Route.Pier.Foot;
            yield return Shot("tied");
            yield return Walk((float)foot.X,(float)foot.Z);
            yield return Press(Key.K);
            Check(tender.Rowing && !tender.ToPier,"back aboard from the original spot");
            yield return StrokeTo(false);
            if (mode=="skiff-retry")
            {
                var stopped=voyage.Tick;
                Check(tender.PausedForSave && State.Voyage.Mode=="skiff" && !tender.Away,
                    "disk fault left active receipt and uncommitted deck");
                yield return Press(Key.E);
                yield return Press(Key.W);
                yield return Press(Key.K);
                yield return Wait(12);
                Check(voyage.Tick==stopped && !walker.Steering && !tender.Away,
                    "uncommitted transfer cannot move or launch");
                yield return Shot("retry");
                File.WriteAllText(Path.Combine(root,"retry-ready"),stopped.ToString());
                float until=Time.realtimeSinceStartup+15;
                while(!File.Exists(Path.Combine(root,"retry-permitted")) && Time.realtimeSinceStartup<until)
                    yield return null;
                yield return Press(Key.F5);
                Check(!tender.PausedForSave && State.Voyage.Tick==stopped,
                    "F5 committed the exact transfer tick");
            }
            Check(!tender.Away && !walker.OnSkiff && walker.Mode=="deck" && voyage.Connected==!Offshore &&
                State.Voyage.Mode=="deck" && State.Voyage.Skiff==null,"returned to mother and stowed");
            yield return Press(Key.J);
            Check(G("LogTrade") && G("Value8").GetComponent<Text>().text==State.CurrentPlayer.Money.ToString(),
                "settled mother ledger available after recovery");
            yield return Esc();
            yield return Shot("stowed");
            yield break;
        }
        Check(!craft.HoldsMother && !GameObject.Find("Tender") && walker.Mode=="deck" &&
            State.Voyage.Skiff==null,"cold deck, no duplicate tender");
        yield return Walk(voyage.transform.position.x-.86f,voyage.transform.position.z+.32f);
        yield return Walk(voyage.transform.position.x-1.12f,voyage.transform.position.z);
        yield return Press(Key.E);
        Check(walker.Steering,"mother helm available after recovery");
    }
}
