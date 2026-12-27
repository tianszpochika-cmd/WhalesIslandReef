using System;
using UnityEngine;
using UnityEngine.UI;

namespace Whalebone.Gameplay.UI
{
    /// <summary>补给、签约和值更账页使用同一组控件。动态字段一律关闭富文本。</summary>
    internal static class BookStyle
    {
        internal static RectTransform Element(Transform parent, string name, float x, float y, float w, float h)
        {
            var r = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            r.SetParent(parent, false);
            r.anchoredPosition = new Vector2(x,y);
            r.sizeDelta = new Vector2(w,h);
            return r;
        }

        internal static RectTransform Paper(Transform parent, string name, float x, float y, float w, float h, Color color)
        {
            var rect = Element(parent, name, x, y, w, h);
            rect.gameObject.AddComponent<Image>().color = color;
            return rect;
        }

        internal static Text Print(Transform parent, string name, string text, float x, float y, float width,
            float height, int size, Color color, TextAnchor align = TextAnchor.MiddleLeft)
        {
            var label = Element(parent, name, x, y, width, height).gameObject.AddComponent<Text>();
            label.font = Fonts.Default;
            label.fontSize = size;
            label.color = color;
            label.alignment = align;
            label.supportRichText = false;
            label.raycastTarget = false;
            label.text = text;
            return label;
        }

        internal static Button Key(Transform parent, string name, float x, float y, float w, float h, Action click)
        {
            var panel = Paper(parent, name, x, y, w, h, MenuTheme.Ivory);
            var key = panel.gameObject.AddComponent<Button>();
            key.targetGraphic = panel.GetComponent<Image>();
            MenuTheme.Apply(key);
            key.onClick.AddListener(() => click());
            return key;
        }
    }
}
