using System;
using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Whalebone.Systems.Navigation;
using State=Whalebone.Systems.Save.GameState;

public sealed partial class VoyageProbe
{
    private static IEnumerator WorkshopShot(string image,string board="RefitWorkshop")
    {
        yield return Wait(6);
        Canvas.ForceUpdateCanvases();
        int labels=0;
        foreach (var text in G(board).GetComponentsInChildren<Text>())
        {
            if (string.IsNullOrWhiteSpace(text.text)) continue;
            var r=text.rectTransform.rect;
            var generated=text.cachedTextGenerator;
            if (generated.characterCountVisible==0 || generated.lineCount>2 || text.preferredHeight>r.height+2 ||
                text.text.Any(c=>!char.IsWhiteSpace(c) && !text.font.HasCharacter(c)))
                Check(false,image+" clipped or unreadable "+text.name+" "+text.text+" height="+text.preferredHeight+" rect="+r);
            var corners=new Vector3[4];
            text.rectTransform.GetWorldCorners(corners);
            foreach (var corner in corners)
            {
                var screen=RectTransformUtility.WorldToScreenPoint(null,corner);
                if (screen.x< -2 || screen.x>Screen.width+2 || screen.y< -2 || screen.y>Screen.height+2)
                    Check(false,"out of bounds "+text.name);
            }
            ++labels;
        }
        Check(labels>=15,"workshop labels fit "+image+" count="+labels);
        if (board=="RefitWorkshop")
        {
            var art=G("RefitDrawing").GetComponent<MaskableGraphic>().canvasRenderer.GetMesh();
            Check(art && art.vertexCount>=120,"illustration "+image);
        }
        yield return Shot(image);
    }

    private static void CheckFitting(TrialRefit upgrade,int amount)
    {
        var node=voyage.transform.Find("HarborRefit");
        Check(State.CurrentPlayer.Money==amount && State.CurrentShip.Installed==upgrade &&
            Damage.Fitted==upgrade,"saved equipment and price match "+upgrade+" "+amount);
        if (upgrade==TrialRefit.None)
        {
            Check(!node,"no old fitting remains");
            return;
        }
        Check(node && node.childCount==1 && node.Find(upgrade.ToString()),"one visible fitting "+upgrade);
        if (upgrade==TrialRefit.Sailcloth)
            foreach(var sail in new[]{"Main","Jib"})
                Check(voyage.transform.Find("SloopRig/Visual/"+sail).GetComponent<SkinnedMeshRenderer>()
                    .sharedMaterials.Count(m=>m && m.name=="RefitCanvas")==1,"matching reinforcement "+sail);
    }

    private static IEnumerator RefitPay(TrialRefit part,int amount,bool deliberate=false)
    {
        int opening=State.CurrentPlayer.Money;
        var before=File.ReadAllBytes(Path.Combine(root,"save.db"));
        var crew=State.CrewAgents.Single().Id;
        string id=State.CurrentShip.Id;
        var scene=voyage.gameObject.scene.handle;
        var initialRect=G("RefitReview").GetComponent<RectTransform>();
        float oldLeft=initialRect.anchoredPosition.x-initialRect.rect.width*.5f;
        yield return Click("RefitReview");
        var submitRect=G("RefitConfirm").GetComponent<RectTransform>();
        Check(submitRect.anchoredPosition.x+submitRect.rect.width*.5f<oldLeft,"review never overlaps payment");
        Check(EventSystem.current.currentSelectedGameObject.name=="RefitCancel" &&
            LabelOf("RefitPurse").Contains(amount.ToString()),"cancel is default, final balance is shown");
        if (deliberate)
        {
            yield return Esc();
            Check(G("RefitReview") && before.SequenceEqual(File.ReadAllBytes(Path.Combine(root,"save.db"))),
                "cancel without save");
            yield return Click("RefitReview");
            long start=voyage.Tick;
            yield return UntilHull(()=>voyage.Tick>=start+760,880,6);
            yield return Wait(12);
            Check(!Available("RefitConfirm") && LabelOf("RefitAdvice").Contains("失效") &&
                before.SequenceEqual(File.ReadAllBytes(Path.Combine(root,"save.db"))),"expired order stays unpaid");
            yield return WorkshopShot("expired");
            yield return Click("RefitCancel");
            yield return Click("RefitReview");
            yield return Click("RefitConfirm");
            Check(G("RefitConfirm") && State.CurrentPlayer.Money==opening,"rapid click did not buy");
        }
        yield return new WaitForSecondsRealtime(.57f);
        Check(Available("RefitConfirm"),"second press enabled");
        yield return WorkshopShot("review-"+part);
        yield return Click("RefitConfirm");
        float limit=Time.realtimeSinceStartup+28;
        while ((UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle==scene ||
               Whalebone.Core.GameManager.Instance.IsLoading) && Time.realtimeSinceStartup<limit) yield return null;
        yield return Scene("InitialHarbor");
        DeliveryScene();
        Check(voyage.gameObject.scene.handle!=scene && walker.Mode=="shore" && voyage.Connected &&
            id==State.CurrentShip.Id && crew==State.CrewAgents.Single().Id,"ship and sailor retained at the counter");
        CheckFitting(part,amount);
    }

    private static IEnumerator RefitOpen()
    {
        yield return Press(Key.F);
        Check(G("MarketRefit") && G("MarketPanel"),"refit counter in town");
        yield return Click("MarketRefit");
        Check(G("RefitWorkshop"),"workshop open");
    }

    private static IEnumerator PumpPurchase()
    {
        yield return MarketAt(IslandChart.Town);
        yield return WorkshopShot("market","MarketPanel");
        yield return Click("MarketRefit");
        Check(Available("RefitBilgePump") && !Available("RefitCargoRacks") &&
            !Available("RefitSailcloth") && LabelOf("RefitCharge").Contains("36") &&
            LabelOf("After0")=="7 kg/s","only the fishing pump fits");
        yield return WorkshopShot("pump");
        yield return RefitPay(TrialRefit.BilgePump,464,true);
        yield return Press(Key.J);
        LogLayout();
        Check(LabelOf("LogFoot").Contains("36") && LabelOf("Value8")=="464" && LabelOf("Value7")=="0",
            "refit outside trade profit");
        yield return Shot("book");
        yield return Esc();
        yield return Press(Key.F);
        yield return Order("sugar",false,10,325);
        yield return Click("MarketClose");
        // 同一时间轴，补给自动结算会更改修订号。复核页应在报价到期前主动失效。
        yield return UntilHull(()=>voyage.Tick>=29560,31000,30);
        yield return RefitOpen();
        yield return Click("RefitReview");
        Check(voyage.Tick<30000,"removal reviewed before the next ration");
        yield return UntilHull(()=>voyage.Tick>30008,500,4);
        yield return Wait(10);
        Check(!Available("RefitConfirm") && LabelOf("RefitAdvice").Contains("航程已更新") &&
            State.CurrentShip.Installed==TrialRefit.BilgePump && State.CurrentPlayer.Money==325,
            "ration settlement cancels unpaid removal immediately");
        yield return WorkshopShot("changed");
        yield return Click("RefitCancel");
        yield return Click("RefitBack");
        yield return Click("MarketClose");
        yield return Board(IslandChart.Town);
        yield return Shot("fitted");
        yield return UntilHull(()=>voyage.Tick>=33000,34000,30);
        yield return Press(Key.F5);
        Check(Damage.AutoPump==7 && Damage.CargoKg==180,"gale checkpoint at original berth");
    }

    private static IEnumerator PumpBreach()
    {
        CheckFitting(TrialRefit.BilgePump,325);
        yield return Press(Key.Space);
        yield return Press(Key.W,1.95f);
        yield return UntilHull(()=>Damage.Hull==0,730,1);
        Check(Damage.Leak==53 && Damage.Breached,"gale impact net inflow 53 kg/s");
        yield return Press(Key.Space);
        yield return Press(Key.S,1.85f);
        var spout=voyage.transform.Find("HarborRefit/BilgePump/Spout/Discharge");
        Check(spout && spout.gameObject.activeInHierarchy && Damage.Water>=53,"visible discharge on the wet boat");
        yield return Shot("draining");
        yield return Press(Key.H);
        Check(LabelOf("HullHint").Contains("7 kg/s") && Available("HullPatch"),"pump rating and breach");
        yield return HullShot("leak");
        yield return Click("HullPatch");
        yield return UntilHull(()=>Damage.Patched,360,4);
        yield return HullShot("sealed");
        Check(Damage.Water>0 && Damage.Job==HullWork.None,"automatic bailing without manual order");
        yield return Esc();
        yield return Press(Key.F5);
    }

    private static IEnumerator PumpDry()
    {
        CheckFitting(TrialRefit.BilgePump,325);
        Check(Damage.Water>0 && Damage.Patched && Damage.Job==HullWork.None,"resumed after sealing");
        yield return UntilHull(()=>Damage.Water==0,9000,16);
        yield return Wait(8);
        Check(!voyage.transform.Find("HarborRefit/BilgePump/Spout/Discharge").gameObject.activeInHierarchy &&
            Damage.CargoKg==180 && Damage.Hull==0,"automatic pump stopped with hold dry");
        yield return Press(Key.H);
        yield return HullShot("dry");
        yield return Esc();
        yield return Press(Key.F5);
    }

    private static IEnumerator RackPurchase()
    {
        CheckFitting(TrialRefit.None,2086);
        yield return LeaveSloop(IslandChart.Town);
        yield return MarketAt(IslandChart.Town);
        Check(!GameObject.Find("MarketYard") && G("MarketRefit"),"sloop workshop without another trade-in");
        yield return Click("MarketRefit");
        Check(LabelOf("After0")=="18 kg/s","larger bilge pump");
        yield return Click("RefitCargoRacks");
        Check(LabelOf("Before2")=="120" && LabelOf("After2")=="132" &&
            LabelOf("RefitLoad").Contains("9000") && LabelOf("RefitCharge").Contains("360"),"real cargo limits");
        yield return WorkshopShot("racks");
        yield return RefitPay(TrialRefit.CargoRacks,1726);
        yield return Press(Key.F);
        Check(LabelOf("MarketHold").Contains("132"),"market uses storage capacity");
        yield return Shot("capacity");
        yield return Click("MarketClose");
        yield return Press(Key.F5);
    }

    private static IEnumerator ReplaceRacks()
    {
        CheckFitting(TrialRefit.CargoRacks,1726);
        yield return RefitOpen();
        yield return Click("RefitSailcloth");
        Check(!Available("RefitReview"),"no stacking two items");
        yield return WorkshopShot("occupied");
        yield return Click("RefitCargoRacks");
        Check(LabelOf("After2")=="120" && LabelOf("RefitCharge").Contains("0"),"free removal resets slots");
        yield return RefitPay(TrialRefit.None,1726);
        yield return RefitOpen();
        yield return Click("RefitSailcloth");
        Check(LabelOf("Before1").Contains("100") && LabelOf("After1").Contains("108"),"sail area preview");
        yield return WorkshopShot("sail");
        yield return RefitPay(TrialRefit.Sailcloth,1366);
        yield return Press(Key.J);
        LogLayout();
        Check(LabelOf("LogFoot").Contains("720") && LabelOf("LogFoot").Contains("2775") &&
            LabelOf("Value8")=="1366","both refits and exchange recorded independently");
        yield return Shot("capital");
        yield return Esc();
        yield return BoardSloop(IslandChart.Town);
        yield return Press(Key.F5);
    }

    private static IEnumerator WorkshopStage()
    {
        bool first=mode=="refit-pump";
        yield return SelectTrialLocale(mode=="refit-breach" || mode=="refit-racks");
        if (first)
        {
            yield return Click("BtnNewGame");
            G("CaptainInput").GetComponent<InputField>().text="船匠";
            yield return Click("BtnConfirm");
        }
        else yield return Click("BtnContinue");
        yield return Scene("InitialHarbor");
        DeliveryScene();
        switch (mode)
        {
            case "refit-pump": yield return PumpPurchase(); break;
            case "refit-breach": yield return PumpBreach(); break;
            case "refit-dry": yield return PumpDry(); break;
            case "refit-racks": yield return RackPurchase(); break;
            case "refit-sail": yield return ReplaceRacks(); break;
            case "refit-launch":
                CheckFitting(TrialRefit.Sailcloth,1366);
                Check(walker.Steering && Damage.CargoKg==180,"sloop cold helm with original cargo");
                yield return Press(Key.Space);
                yield return Press(Key.W,1.9f);
                yield return UntilHull(()=>voyage.transform.position.x>=33,10000,8);
                yield return Shot("underway");
                yield return Press(Key.F5);
                break;
            default: throw new InvalidDataException(mode);
        }
    }
}
