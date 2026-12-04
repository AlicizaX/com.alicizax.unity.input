#if INPUTSYSTEM_SUPPORT
using UnityEngine;

namespace AlicizaX.Input
{
    /// <summary>
    /// <see cref="InputGlyph.Resolve(UnityEngine.InputSystem.InputAction, string, InputWatch.InputProfile)"/> 的结果：
    /// 选中的绑定、它的控制路径，以及这条路径在指定 Profile 下的图标、TMP 标签和显示文本。default 表示什么都没找到。
    /// </summary>
    public readonly struct InputGlyphInfo
    {
        // 存下标加一，default 的 BindingIndex 才是 -1。
        private readonly int _bindingIndexPlusOne;
        private readonly string _controlPath;
        private readonly string _displayName;

        /// <summary>图标数据库里明确配置的 Sprite；没有时为 null，不会用占位图代替（占位图见 <see cref="InputGlyph.Placeholder"/>）。</summary>
        public readonly Sprite Sprite;

        /// <summary>TMP 文本里使用的 &lt;sprite name="..."&gt; 标签；没有图标时为 null。</summary>
        public readonly string SpriteTag;

        internal InputGlyphInfo(int bindingIndex, string controlPath, Sprite sprite, string spriteTag, string displayName)
        {
            _bindingIndexPlusOne = bindingIndex + 1;
            _controlPath = controlPath;
            Sprite = sprite;
            SpriteTag = spriteTag;
            _displayName = displayName;
        }

        /// <summary>选中的绑定在 InputAction.bindings 中的下标；按控制路径查询或没有属于该设备的绑定时为 -1。</summary>
        public int BindingIndex => _bindingIndexPlusOne - 1;

        /// <summary>已生效的控制路径；绑定被清空或没找到时为空串。</summary>
        public string ControlPath => _controlPath ?? string.Empty;

        /// <summary>人类可读的按键文本，没有图标时用它显示；没找到时为空串。</summary>
        public string DisplayName => _displayName ?? string.Empty;

        /// <summary>图标数据库里有这条路径的明确图标（Sprite 或 TMP 标签）。</summary>
        public bool HasGlyph => Sprite != null || SpriteTag != null;
    }
}
#endif
