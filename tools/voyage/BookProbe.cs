using System;
using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Whalebone.Gameplay;
using Whalebone.Gameplay.UI;
using Whalebone.Systems.Navigation;
using State = Whalebone.Systems.Save.GameState;

/// <summary>只向外部验证包注入。四种薪酬从同一未付航次开始，正式包不含任何测试入口。</summary>
public sealed partial class VoyageProbe
{
    private static string LabelOf(string key) => G(key).GetComponent<Text>().text;

    private static void LogLayout()
    {
        Canvas.ForceUpdateCanvases();
        foreach (var t in G("CaptainsLog").GetComponentsInChildren<Text>())
        {
            if (string.IsNullOrWhiteSpace(t.text)) continue;
            if (t.cachedTextGenerator.characterCountVisible == 0 || t.preferredHeight > t.rectTransform.rect.height + 2)
                throw new InvalidOperationException("log clipped: " + t.name + " / " + t.text + " height=" + t.preferredHeight);
        }
        Check(Time.timeScale == 0, "log labels fit, clock paused");
    }

    private static IEnumerator BookStage()
    {
        if (mode == "book-reward" && !Localization.IsEnglish)
        {
            yield return Click("BtnSettings");
            var menu = G("SettingsPanel").GetComponentsInChildren<Dropdown>()[1];
            menu.name = "BookLanguage";
            yield return Click("BookLanguage");
            yield return new WaitForSecondsRealtime(.32f);
            menu.GetComponentsInChildren<Toggle>()[1].name = "BookEnglish";
            yield return Click("BookEnglish");
            yield return new WaitForSecondsRealtime(.32f);
            yield return Click("BtnClose");
            Check(Localization.IsEnglish,"log language changed from menu");
        }
        yield return Click("BtnContinue");
        yield return Scene("InitialHarbor");
        voyage = UnityEngine.Object.FindFirstObjectByType<HarborVoyage>();
        walker = UnityEngine.Object.FindFirstObjectByType<HarborWalker>();
        Check(voyage.Docked == IslandChart.Town, "town mooring restored");
        var hand = State.CrewAgents.Single(x => x.DisplayName == "老水手");
        int amount = State.CurrentPlayer.Money;
        var mesh = walker.transform.Find("ph_captain/Human_Mesh");
        var display = mesh.Find("CaptainDisplay").GetComponent<SkinnedMeshRenderer>();
        Check(!mesh.GetComponent<SkinnedMeshRenderer>().enabled && display.enabled &&
            display.bones.Length == 41 && display.sharedMaterials.Length == 2 && !display.HasPropertyBlock() &&
            display.sharedMesh.name.Contains("captain"),"captain has independent skin and palette");
        var merchant = G("ph_harbor_merchant").transform.Find("Human_Mesh");
        var stall = merchant.Find("TraderDisplay").GetComponent<SkinnedMeshRenderer>();
        Check(!merchant.GetComponent<SkinnedMeshRenderer>().enabled && !merchant.Find("CaptainDisplay") &&
            !merchant.Find("VeteranDisplay") && stall.enabled && stall.bones.Length==41 &&
            stall.sharedMesh.name=="crew_trader_v1", "merchant remains distinct");
        if (mode == "book-loss" || mode == "book-sail")
        {
            bool loss = mode == "book-loss";
            int paidBalance = loss ? IslandTerms.LossAfterPay : IslandTerms.AfterPay(1);
            string result = loss ? IslandTerms.LossText : IslandTerms.ProfitText;
            Check(walker.Mode=="shore" && amount==paidBalance && hand.Memory.ExportSnapshot().Events
                .Count(e=>e.Kind.StartsWith("payroll:"))==1, "paid voyage survives process restart");
            yield return Press(Key.J);
            yield return Click("LogPrev");
            LogLayout();
            Check(LabelOf("Value7")==result && LabelOf("Value8")==paidBalance.ToString() && !GameObject.Find("LogSubmit"),
                "closed voyage cannot be paid twice");
            yield return Esc();
            yield return Board(IslandChart.Town);
            yield return Press(Key.Space);
            yield return Press(Key.W,1.45f);
            double clearOfPier=IslandChart.Town.BerthX+IslandChart.Town.PierHalfWidth+4;
            float deadline=Time.realtimeSinceStartup+45;
            while (voyage.transform.position.x < clearOfPier && Time.realtimeSinceStartup<deadline)
                yield return null;
            Check(voyage.Docked==null && voyage.transform.position.x>=clearOfPier &&
                State.Voyage.Mode=="helm" && State.Voyage.Tick>0,"second departure registered outside the pier");
            yield return Press(Key.F5);
            Check(State.Voyage.Mode=="helm" && !(bool)State.Voyage.Boat.ToFields()["anchored"], "saved second departure");
            yield return Shot("again");
            yield break;
        }
        if (mode == "book-watch")
        {
            Check(walker.Steering && amount == IslandTerms.AfterPay(1) && State.CrewAgents.Count == 2 &&
                hand.Role=="lookout" && State.CrewAgents.Single(c=>c.DisplayName=="Mateo").Role=="helmsman",
                "both posts after process restart");
            yield return Press(Key.R);
            LogLayout();
            Check(LabelOf("LogDetails").Contains("Mateo") && LabelOf("LogDetails").Contains(
                Localization.IsEnglish ? Localization.Get("crew_sailor") : "老水手"), "actual watch displayed");
            yield return Shot("on-duty");
            yield return Esc();
            var start = voyage.Tick;
            yield return WaitTick(start+11000);
            yield return Press(Key.R);
            LogLayout();
            Check(hand.Stats.Fatigue > 0 && LabelOf("LogDetails").Contains(Localization.IsEnglish ?
                "Relief due" : "需换班"), "relief warning after four hours");
            yield return Shot("relief");
            yield return Esc();
            yield return WaitTick(start+62500);
            Check(hand.Role=="deckhand" && State.CrewAgents.All(c=>c.Role!="helmsman"),"both tired hands relieved");
            yield return Press(Key.F5);
            Check(State.Voyage.Mode == "helm" && State.Voyage.Tick > start+60000,"still at helm after relief");
            yield return Press(Key.Space);
            yield return Press(Key.W,.55f);
            Check(voyage.Docked == null && !voyage.Connected,"after payroll captain can depart again");
            yield break;
        }

        Check(walker.Mode=="shore" && State.CrewAgents.Count == 1,"single sailor at return");
        string file = Path.Combine(root,"save.db");
        var original = File.ReadAllBytes(file);
        yield return Press(Key.J);
        LogLayout();
        Check(G("Seal").GetComponent<Image>().sprite != null,"captain portrait");
        long stopped = voyage.Tick;
        yield return Press(Key.W);
        yield return Press(Key.M);
        yield return Press(Key.F5);
        Check(stopped == voyage.Tick && original.SequenceEqual(File.ReadAllBytes(file)) &&
            !GameObject.Find("HarborChartPanel"), "log prevents movement, chart and writes");
        if (mode == "book-resume")
        {
            Check(amount==IslandTerms.AfterPay(1) && hand.Memory.ExportSnapshot().Events.Count(e=>e.Kind.StartsWith("payroll:"))==1,
                "payroll and reaction survived restart");
            yield return Click("LogPrev");
            LogLayout();
            Check(LabelOf("Value7")==IslandTerms.ProfitText && LabelOf("Value8")==IslandTerms.AfterPay(1).ToString() && !GameObject.Find("LogSubmit"),
                "historical receipt cannot be paid again");
            yield return Shot("receipt");
            yield return Click("LogHire");
            LogLayout();
            yield return Shot("applicant");
            yield return Click("LogSubmit");
            yield return Esc();
            Check(State.CrewAgents.Count == 1 && original.SequenceEqual(File.ReadAllBytes(file)),
                "cancel contract is read only");
            yield return Click("LogSubmit");
            yield return new WaitForSecondsRealtime(.44f);
            yield return Click("LogSubmit");
            Check(State.CrewAgents.Count==2 && State.CrewAgents.Contains(hand) &&
                !GameObject.Find("LogSubmit") && State.CurrentPlayer.Money==IslandTerms.AfterPay(1), "one new hire, no advance");
            yield return Click("LogWatch");
            yield return Click("LogNext");
            Check(LabelOf("LogBalance").Contains("Mateo") && !G("LogOption0").GetComponent<Button>().interactable,
                "ashore cannot grant watch");
            yield return Esc();
            yield return Board(IslandChart.Town);
            yield return Press(Key.T);
            yield return Click("CrewNext");
            Check(LabelOf("CrewSpeaker").Contains("Mateo"),"new hire reachable through conversation");
            yield return Click("CrewClose");
            yield return Press(Key.R);
            yield return Click("LogOption0");
            Check(hand.Role=="lookout" && !G("LogOption1").GetComponent<Button>().interactable,
                "lookout cannot hold both positions");
            yield return Click("LogNext");
            Check(State.CrewAgents.Single(c=>c.DisplayName=="Mateo").Role=="deckhand",
                "recommendation alone does not transfer helm");
            yield return Click("LogOption1");
            Check(State.CrewAgents.Single(c=>c.DisplayName=="Mateo").Role=="helmsman" && hand.Role=="lookout",
                "explicit handoff and lookout");
            yield return Shot("watch");
            yield return Esc();
            yield return new WaitForSecondsRealtime(2.6f);
            Check(LabelOf("HarborControls").Contains("Mateo"), "HUD names the confirmed helmsman");
            yield return Shot("crew");
            yield return Press(Key.F5);
            Check(State.Voyage.Mode=="helm" && State.Voyage.Tick > stopped,"save both assignments");
            yield break;
        }
        int index = mode switch { "book-wages"=>0, "book-share"=>1, "book-reward"=>2, "book-refuse"=>3,
            _=>throw new InvalidOperationException("bad payroll branch") };
        int balance = IslandTerms.AfterPay(index);
        Check(amount==IslandTerms.AtReturn && LabelOf("Value1")==IslandTerms.Purchases.ToString() &&
            LabelOf("Value2")==IslandTerms.Sales.ToString() && LabelOf("Value5")==IslandTerms.Tax.ToString() &&
            LabelOf("Value7")==IslandTerms.ProfitText, "live trading costs and tax");
        yield return Click("LogHire");
        Check(!GameObject.Find("LogSubmit"), "cannot add a payee before settlement");
        yield return Click("LogTrade");
        yield return Click("LogOption"+index);
        LogLayout();
        yield return Shot("draft");
        yield return Click("LogSubmit");
        Check(EventSystem.current.currentSelectedGameObject.name=="LogCancel","safe focus at review");
        yield return Esc();
        Check(original.SequenceEqual(File.ReadAllBytes(file)) && State.CurrentPlayer.Money==IslandTerms.AtReturn &&
            Time.timeScale==0,"review escape leaves save untouched");
        yield return Click("LogSubmit");
        yield return new WaitForSecondsRealtime(.42f);
        yield return Shot("review");
        yield return Click("LogSubmit");
        Check(!GameObject.Find("LogSubmit") && State.CurrentPlayer.Money==balance &&
            hand.Memory.ExportSnapshot().Events.Count(e=>e.Kind.StartsWith("payroll:"))==1, "single settlement "+balance);
        LogLayout();
        yield return Shot("receipt");
        yield return Esc();
        Check(Time.timeScale==1 && !GameObject.Find("CaptainsLog"),"close log unpauses once");
    }
}
