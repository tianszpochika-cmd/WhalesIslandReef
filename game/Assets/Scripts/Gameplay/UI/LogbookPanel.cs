using System;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using static Whalebone.Gameplay.UI.BookStyle;
using static Whalebone.Gameplay.UI.SupplyText;

namespace Whalebone.Gameplay.UI
{
    /// <summary>船长手册。账页在固定时刻翻阅，切页或退回均清除待确认的决定。</summary>
    internal sealed class LogbookPanel : UIPanel
    {
        internal enum Page { Trade, Watch, Hire, Journal }
        private static Color Ivory => MenuTheme.Ivory;
        private static Color Gold => MenuTheme.Brass;
        private static Color Pen => new Color32(25, 59, 59, 255);
        private static Color Ink => new Color32(120, 73, 35, 255);
        private static Color Mist => new Color32(177, 204, 205, 255);
        private static Color Line => new Color32(58, 92, 95, 255);
        private readonly Text[] names = new Text[9], values = new Text[9];
        private readonly Button[] tabs = new Button[4], options = new Button[4];
        private Text sub, heading, subject, amount, details, note, result, foot;
        private Button close, back, next, submit, cancel;
        private RectTransform board, sheet;
        private IncidentSketch art;
        internal void DrawIncident(Whalebone.Systems.Events.VoyageEvent kind) => art.Show(kind);

        internal static LogbookPanel Create(Action<Page> change, Action<int> move, Action<int> select,
            Action apply, Action undo, Action exit, Sprite portrait)
        {
            var root = new GameObject("CaptainsLog", typeof(RectTransform), typeof(Canvas),
                typeof(CanvasScaler), typeof(GraphicRaycaster));
            var canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 78;
            var scale = root.GetComponent<CanvasScaler>();
            scale.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scale.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            scale.referenceResolution = new Vector2(1780,1080);
            var book = root.AddComponent<LogbookPanel>();
            book.Build(change, move, select, apply, undo, exit, portrait);
            return book;
        }

        private static Button Make(Transform parent, string id, string caption, float x, float y,
            float width, Action action)
        {
            var b = Key(parent, id, x, y, width, 65, action);
            Print(b.transform, "Label", caption, 0, 0, width-10, 56, 25, Ivory, TextAnchor.MiddleCenter);
            return b;
        }

        private void Build(Action<Page> change, Action<int> move, Action<int> select, Action apply,
            Action undo, Action exit, Sprite portrait)
        {
            var shade = Paper(transform, "Backdrop", 0,0,0,0, new Color32(0,13,18,177));
            shade.anchorMin = Vector2.zero;
            shade.anchorMax = Vector2.one;
            board = Paper(transform,"Logbook",0,0,1580,938,new Color32(10,34,43,255));
            Paper(board,"Trim",0,467,1580,4,Gold);
            var seal=Element(board,"Seal",-697,385,122,132).gameObject;
            if (portrait)
            {
                var cameo=seal.AddComponent<Image>();
                cameo.sprite=portrait;
                cameo.preserveAspect=true;
                cameo.raycastTarget=false;
            }
            else seal.AddComponent<CompassRose>().raycastTarget=false;
            Print(board,"Title",T("船长手册","Captain's log"),-400,404,458,66,43,Ivory);
            sub = Print(board,"Location","",-371,352,516,51,24,Gold);
            string[] captions = { T("航次账簿  J","Voyage  J"),T("船员值更  R","Watch  R"),T("港口招募","Hiring"),T("见闻  L","Journal  L") };
            for (int i=0; i<tabs.Length; i++)
            {
                Page page=(Page)i;
                tabs[i]=Make(board,"Log"+page,captions[i],-90+i*190,384,178,() => change(page));
            }
            close=Make(board,"LogClose",T("收起  Esc","Close  Esc"),663,384,160,exit);
            Paper(board,"Rule",0,306,1480,2,Line);
            heading=Print(board,"LogHeading","",-535,245,422,70,31,Gold);
            back=Make(board,"LogPrev",T("上一页","Prev"),-250,247,129,() => move(-1));
            next=Make(board,"LogNext",T("下一页","Next"),-107,247,129,() => move(1));
            for (int i=0;i<names.Length;i++)
            {
                float y=167-52*i;
                names[i]=Print(board,"Entry"+i,"",-534,y,422,49,25,Mist);
                values[i]=Print(board,"Value"+i,"",-232,y,377,49,26,Ivory,TextAnchor.MiddleRight);
                Paper(board,"Divider"+i,-393,y-26,700,1,Line);
            }
            result=Print(board,"LogBalance","",-394,-316,706,67,31,Gold);
            foot=Print(board,"LogFoot","",-394,-391,706,80,23,Mist);
            sheet=Paper(board,"CrewLedger",382,-77,726,702,new Color32(241,231,201,255));
            subject=Print(sheet,"LogSubject","",0,294,652,69,32,Pen);
            Paper(sheet,"Line",0,251,652,2,new Color32(173,148,107,255));
            amount=Print(sheet,"LogAmount","",0,206,652,66,26,Ink);
            details=Print(sheet,"LogDetails","",0,91,652,165,25,Pen,TextAnchor.UpperLeft);
            for (int i=0;i<options.Length;i++)
            {
                int index=i;
                options[i]=Make(sheet,"LogOption"+i,"",(i%2==0?-1:1)*166,-37-76*(i/2),320,() => select(index));
            }
            art=Element(sheet,"JournalSketch",0,-47,632,208).gameObject.AddComponent<IncidentSketch>();
            note=Print(sheet,"LogNote","",0,-202,652,99,23,Ink);
            cancel=Make(sheet,"LogCancel",T("取消","Cancel"),-212,-292,224,undo);
            submit=Make(sheet,"LogSubmit","",125,-292,400,apply);
        }

        internal void Begin(Page page, string where, string title, bool previous, bool following)
        {
            for (int i=0;i<tabs.Length;i++)
            {
                bool selected = (int)page==i;
                tabs[i].interactable = !selected;
                var colors=tabs[i].colors;
                colors.disabledColor=new Color32(20,99,95,255);
                tabs[i].colors=colors;
            }
            art.Show(default);
            sub.text=where;
            heading.text=title;
            back.interactable=previous;
            next.interactable=following;
            for (int i=0;i<names.Length;i++) Row(i,"","");
            foreach (var b in options) b.gameObject.SetActive(false);
            result.text=foot.text=subject.text=amount.text=details.text=note.text="";
            cancel.gameObject.SetActive(false);
            submit.gameObject.SetActive(false);
        }

        internal void JournalOnly()
        {
            // 离艇时仍可读见闻，锁定需接触母船及其人员的账簿和任命。
            for (int i=0; i<tabs.Length-1; ++i)
            {
                tabs[i].interactable=false;
                var colors=tabs[i].colors;
                colors.disabledColor=new Color32(37,56,61,255);
                tabs[i].colors=colors;
            }
        }

        internal void Row(int i,string name,object value)
        {
            names[i].text=name;
            values[i].text=value?.ToString() ?? "—";
        }

        internal void Footer(string total,string hint)
        {
            result.text=total;
            foot.text=hint;
        }

        internal void Record(string title,string sum,string lines)
        {
            subject.text=title;
            amount.text=sum;
            details.text=lines;
        }

        internal void Option(int index,string caption,bool available=true,bool selected=false)
        {
            var b=options[index];
            b.gameObject.SetActive(true);
            b.interactable=available;
            var colors=b.colors;
            colors.normalColor=selected ? Ink : new Color32(21,79,78,255);
            colors.disabledColor=new Color32(92,102,97,255);
            b.colors=colors;
            b.GetComponentInChildren<Text>().text=(selected ? "•  " : "")+caption;
        }

        internal void Prompt(string message,string label=null,bool review=false)
        {
            note.text=message;
            if (label==null) return;
            cancel.gameObject.SetActive(review);
            submit.gameObject.SetActive(true);
            submit.GetComponentInChildren<Text>().text=label;
            if (review && EventSystem.current) EventSystem.current.SetSelectedGameObject(cancel.gameObject);
        }

        protected override void OnShow() => EventSystem.current?.SetSelectedGameObject(close.gameObject);
        protected override void OnHide() => EventSystem.current?.SetSelectedGameObject(null);
    }
}
