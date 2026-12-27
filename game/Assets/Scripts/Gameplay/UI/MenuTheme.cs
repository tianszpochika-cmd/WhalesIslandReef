using UnityEngine;
using UnityEngine.UI;

namespace Whalebone.Gameplay.UI
{
    /// <summary>主菜单与游戏内模态层共用的控件颜色。</summary>
    internal static class MenuTheme
    {
        internal static Color Ivory => new Color32(251, 242, 212, 255);
        internal static Color Brass => new Color32(228, 193, 127, 255);

        internal static void Apply(Button button)
        {
            button.targetGraphic.color = Color.white;
            var colors = button.colors;
            colors.normalColor = new Color32(23, 59, 70, 255);
            colors.selectedColor = new Color32(119, 80, 39, 255);
            colors.highlightedColor = new Color32(60, 93, 91, 255);
            colors.pressedColor = new Color32(73, 48, 25, 255);
            colors.disabledColor = new Color32(44, 54, 57, 168);
            button.colors = colors;
            button.onClick.AddListener(() => HarborAudio.Active()?.Click());
        }
    }
}
