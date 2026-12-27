using System;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

public static class HullReadability
{
    // 自动回放中打开页，等待布局一帧后调用。在中文和英文下各运行一次。
    // 对照 Advice 与 Result 时保留原字符串，避免因提示本身被截断而误判通过。
    public static string Inspect(string stage, string expectedAdvice = null, string expectedResult = null)
    {
        Canvas.ForceUpdateCanvases();
        var root = GameObject.Find("HullPanel");
        if (!root) throw new InvalidDataException(stage + " missing HullPanel");
        var all = root.GetComponentsInChildren<Text>(false);
        var keys = root.GetComponentsInChildren<Button>(false);
        var art = root.GetComponentsInChildren<MaskableGraphic>(false).Single(g => g.name == "HullDiagram");
        var canvas = root.GetComponentInParent<Canvas>().rootCanvas;
        var eye = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
        var corners = new Vector3[4];
        string Field(string id) => all.Single(t => t.name == id).text;
        void Need(bool ok, string reason)
        {
            if (!ok) throw new InvalidDataException("[Hull] " + stage + " " + reason);
        }

        Need(art.canvasRenderer.GetMesh() && art.canvasRenderer.GetMesh().vertexCount > 300, "empty drawing");
        foreach (string id in new[] { "HullTitle", "HullState", "HullType", "HullIntegrity", "HullFlood", "HullLeak",
            "HullHeel", "HullSide", "HullCargo", "HullDrift", "HullDistance", "HullBearing", "HullAdvice", "HullResult" })
            Need(!string.IsNullOrWhiteSpace(Field(id)), "missing " + id);
        if (expectedAdvice != null) Need(Field("HullAdvice") == expectedAdvice, "advice changed");
        if (expectedResult != null) Need(Field("HullResult") == expectedResult, "result changed");
        Need(keys.Length == 5 && keys.Single(b => b.name == "HullClose").interactable, "no escape");
        var enabled = string.Join(",", keys.Where(b => b.interactable).Select(b => b.name));
        int labels = 0;
        float minimum = float.MaxValue;
        foreach (var label in all)
        {
            if (string.IsNullOrWhiteSpace(label.text)) continue;
            bool multiline = label.name == "HullAdvice" || label.name == "HullResult";
            string note = $"{label.name} {label.rectTransform.rect.size} preferred={label.preferredWidth:F1}x{label.preferredHeight:F1} {label.text}";
            var generated = label.cachedTextGenerator;
            Need(!label.supportRichText && label.font && generated.characterCountVisible > 0, "font " + note);
            Need(generated.lineCount > 0 && generated.lineCount <= (multiline ? 2 : 1), "rows " + note);
            Need(label.preferredHeight <= label.rectTransform.rect.height + 2, "clipped vertically " + note);
            if (!multiline) Need(label.preferredWidth <= label.rectTransform.rect.width + 2, "clipped horizontally " + note);
            foreach (char c in label.text)
                if (!char.IsWhiteSpace(c) && !char.IsControl(c))
                    Need(label.font.HasCharacter(c), $"missing U+{(int)c:X4} " + note);
            label.rectTransform.GetWorldCorners(corners);
            foreach (var corner in corners)
            {
                Vector2 p = RectTransformUtility.WorldToScreenPoint(eye, corner);
                Need(p.x >= -1 && p.y >= -1 && p.x <= Screen.width + 1 && p.y <= Screen.height + 1, "outside " + note);
            }
            float pixels = label.fontSize * Vector2.Distance(RectTransformUtility.WorldToScreenPoint(eye, corners[0]),
                RectTransformUtility.WorldToScreenPoint(eye, corners[1])) / label.rectTransform.rect.height;
            minimum = Mathf.Min(minimum, pixels);
            labels++;
        }
        Need(minimum >= 13.8f * Mathf.Min(1, Screen.height / 720f, Screen.width / 1187f), "text too small " + minimum);
        return $"{stage} {Screen.width}x{Screen.height} labels={labels} minPx={minimum:F1} enabled={enabled} state={Field("HullState")} flood={Field("HullFlood")} work={Field("HullWork")}";
    }
}
