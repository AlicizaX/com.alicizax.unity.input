#if INPUTSYSTEM_SUPPORT
using UnityEngine;
using UnityEngine.UI;

namespace AlicizaX.Input
{
    [AddComponentMenu("UI/Input Glyph Image")]
    public sealed class InputGlyphImage : InputGlyphBehaviourBase
    {
        [Header("Output")]
        [SerializeField] private Image targetImage;

        protected override void AssignTargetIfMissing()
        {
            if (targetImage == null)
            {
                targetImage = GetComponent<Image>();
            }
        }

        protected override void RefreshGlyph()
        {
            if (targetImage == null || Glyph == null)
            {
                return;
            }

            // 有绑定路径但数据库没配图标时显示占位图；没有绑定（或绑定被清空）时不显示。
            InputGlyphInfo info = ResolveGlyph();
            Sprite sprite = info.Sprite != null
                ? info.Sprite
                : info.ControlPath.Length > 0 ? Glyph.Placeholder : null;

            if (targetImage.sprite != sprite)
            {
                targetImage.sprite = sprite;
            }
        }
    }
}
#endif
