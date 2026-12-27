using System;
using System.IO;
using System.Linq;
using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Whalebone.Gameplay;
using Whalebone.Gameplay.UI;
using State=Whalebone.Systems.Save.GameState;

public sealed partial class VoyageProbe
{
    private static void MealLayout()
    {
        Canvas.ForceUpdateCanvases();
        foreach(var text in G("ShipStores").GetComponentsInChildren<Text>())
        {
            if (!string.IsNullOrEmpty(text.text) &&
                (text.cachedTextGenerator.characterCountVisible==0 || text.preferredHeight>text.rectTransform.rect.height+2))
                throw new InvalidOperationException("Bad label "+text.name+" "+text.preferredHeight);
        }
        Check(!GameObject.Find("FieldBook") && GameObject.Find("MealLog"),"exclusive ration panel and fitted labels");
    }

    private static IEnumerator Meals()
    {
        bool fresh=mode=="meals-first";
        bool imported=mode=="meals-start";
        yield return SelectTrialLocale(mode=="meals-reload");
        if (fresh)
        {
            yield return Click("BtnNewGame");
            G("CaptainInput").GetComponent<InputField>().text="青柠";
            yield return Click("BtnConfirm");
        }
        else yield return Click("BtnContinue");
        yield return Scene("InitialHarbor");
        voyage=UnityEngine.Object.FindFirstObjectByType<HarborVoyage>();
        walker=UnityEngine.Object.FindFirstObjectByType<HarborWalker>();
        var path=Path.Combine(root,"save.db");
        var copy=File.ReadAllBytes(path);
        yield return Press(Key.B);
        yield return Click("RationTab");
        MealLayout();
        if (fresh)
        {
            Check(LabelOf("Meal0Field0")=="—" && LabelOf("MealSummary")=="","empty meals stay unknown");
            yield return Shot("before");
        }
        else if (imported)
        {
            Check(!Localization.IsEnglish && LabelOf("Meal0Field0")=="2" && LabelOf("Meal1Field0")=="1" &&
                LabelOf("Meal2Field0")=="—" && LabelOf("Meal1Field2")=="2" && LabelOf("Meal0Field2")=="1",
                "two meals and three fresh portions from voyage");
            yield return Shot("voyage");
        }
        else
        {
            Check(Localization.IsEnglish && LabelOf("Meal0Field0")=="3" && LabelOf("Meal2Field0")=="1",
                  "three meals from real prior voyage");
            Check(LabelOf("Meal0Field1")=="2" && LabelOf("Meal2Field1")=="2" &&
                  LabelOf("Meal2Field2")=="2","fruit given to two on first meal");
            yield return Shot("restored");
        }
        yield return Click("UpdateMeals");
        Check(copy.SequenceEqual(File.ReadAllBytes(path)), "view and refresh do not write");
        yield return Esc();
        Check(G("FieldBook") && !GameObject.Find("MealLog") && !GameObject.Find("PausePanel"),
            "escape returns to stores without pausing");
        yield return Click("RationTab");
        long target=fresh ? 60100 : imported ? 180100 : 240100;
        yield return WaitTick(target);
        yield return Wait(20);
        MealLayout();
        Check(LabelOf("Meal0Field0")== (fresh ? "1" : imported ? "3" : "4") && LabelOf("Meal0Field1")=="2" &&
            LabelOf("Meal0Field2")=="0" && LabelOf("Meal0Field3")=="0","scheduled meal refreshes in place");
        Check(LabelOf("Meal2Field0")== (fresh ? "—" : imported ? "1" : "2"),"only the three most recent meals");
        yield return Shot("next");
        var after=File.ReadAllBytes(path);
        yield return Press(Key.B);
        Check(!GameObject.Find("ShipStores"),"B closes stores from history");
        yield return Press(Key.B);
        Check(G("FieldBook") && !GameObject.Find("MealLog"),"B reopens at stores");
        yield return Click("StoresClose");
        Check(after.SequenceEqual(File.ReadAllBytes(path)) && State.CrewAgents.Count==1,"no duplicate meal or charge");
    }
}
