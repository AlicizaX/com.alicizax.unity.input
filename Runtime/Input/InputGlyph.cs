#if INPUTSYSTEM_SUPPORT
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Utilities;

namespace AlicizaX.Input
{
    /// <summary>
    /// 输入图标查询：给定动作和 Profile，选出该 Profile 所属设备类型的绑定（与 <see cref="RebindRequest"/> 同一归属规则），
    /// 再解析它在该 Profile 下的图标、TMP 标签和显示文本。Profile 由调用方决定：跟随当前设备用 <see cref="InputWatch.CurrentInputProfile"/>，
    /// 按设备类型分栏的界面用 <see cref="InputWatch.GetLatest"/>。
    /// 所有查询结果都按 Profile/绑定版本缓存，稳定运行时不再分配。
    /// </summary>
    public sealed class InputGlyph
    {
        private readonly InputBindingVersion _bindingVersion;
        private readonly InputBindingDisplayCache _displayCache;

        internal InputGlyph(InputGlyphDatabase database, InputBindingVersion bindingVersion)
        {
            _database = database;
            _bindingVersion = bindingVersion;
            _displayCache = new InputBindingDisplayCache(bindingVersion);
        }

        private readonly Dictionary<string, string> DisplayNameCache =
            new Dictionary<string, string>(64, StringComparer.Ordinal);

        private readonly Dictionary<string, string> GlyphKeyCache =
            new Dictionary<string, string>(64, StringComparer.Ordinal);

        private readonly Dictionary<string, string> SpriteTagCache =
            new Dictionary<string, string>(64, StringComparer.Ordinal);

        private readonly Dictionary<BindingKey, int> BindingIndexCache = new Dictionary<BindingKey, int>(32);

        private InputGlyphDatabase _database;
        private int _cacheVersion = -1;

        /// <summary>图标数据库的占位图，供没有明确图标时显示；没有数据库时为 null。</summary>
        public Sprite Placeholder => _database != null ? _database.Placeholder : null;

        /// <summary>
        /// 设置当前全局使用的输入图标数据库，并清空图标查询缓存。
        /// </summary>
        public void SetDatabase(InputGlyphDatabase database)
        {
            _database = database;
            ClearCaches();
        }

        internal void Shutdown()
        {
            _database = null;
            ClearCaches();
        }

        /// <summary>
        /// 选出动作上属于 <paramref name="profile"/> 设备类型的主绑定（组合绑定指定 <paramref name="compositePartName"/>），
        /// 解析它在该 Profile 下的图标。动作为空、或没有属于该设备的绑定时返回 default（<see cref="InputGlyphInfo.BindingIndex"/> 为 -1）。
        /// </summary>
        public InputGlyphInfo Resolve(InputAction action, string compositePartName, InputWatch.InputProfile profile)
        {
            if (action == null)
            {
                return default;
            }

            int bindingIndex = FindBindingIndex(action, compositePartName, InputProfileCatalog.GetInputType(profile));
            ReadOnlyArray<InputBinding> bindings = action.bindings;
            // 绑定被绕过 InputRebind 直接增删时缓存的下标可能越界。
            if ((uint)bindingIndex >= (uint)bindings.Count)
            {
                return default;
            }

            string controlPath = bindings[bindingIndex].effectivePath ?? string.Empty;
            string displayName = _displayCache.Get(action, bindingIndex);
            if (string.IsNullOrEmpty(displayName))
            {
                displayName = GetDisplayName(controlPath);
            }

            LookupGlyph(controlPath, profile, out Sprite sprite, out string spriteTag);
            return new InputGlyphInfo(bindingIndex, controlPath, sprite, spriteTag, displayName);
        }

        /// <summary>
        /// 解析一条控制路径在 <paramref name="profile"/> 下的图标，例如显示固定按键提示或重绑定监听中的候选控件。
        /// </summary>
        public InputGlyphInfo Resolve(string controlPath, InputWatch.InputProfile profile)
        {
            if (string.IsNullOrWhiteSpace(controlPath))
            {
                return default;
            }

            LookupGlyph(controlPath, profile, out Sprite sprite, out string spriteTag);
            return new InputGlyphInfo(-1, controlPath, sprite, spriteTag, GetDisplayName(controlPath));
        }

        /// <summary>
        /// 将 Unity Input System 控制路径转换为图标数据库使用的图标键。
        /// </summary>
        internal string GetGlyphKeyFromControlPath(string controlPath)
        {
            if (string.IsNullOrWhiteSpace(controlPath))
            {
                return string.Empty;
            }

            if (GlyphKeyCache.TryGetValue(controlPath, out string cachedGlyphKey))
            {
                return cachedGlyphKey;
            }

            string glyphKey = InputGlyphPathUtility.GetGlyphKeyFromControlPath(controlPath);
            GlyphKeyCache[controlPath] = glyphKey;
            return glyphKey;
        }

        private void LookupGlyph(string controlPath, InputWatch.InputProfile profile, out Sprite sprite, out string spriteTag)
        {
            sprite = null;
            spriteTag = null;
            if (_database == null)
            {
                return;
            }

            string glyphKey = GetGlyphKeyFromControlPath(controlPath);
            if (glyphKey.Length == 0
                || !_database.TryGetGlyph(profile, glyphKey, out sprite, out string spriteName)
                || string.IsNullOrEmpty(spriteName))
            {
                return;
            }

            spriteTag = GetSpriteTag(spriteName);
        }

        /// <summary>
        /// 将 Unity Input System 控制路径转换为人类可读的显示文本。
        /// </summary>
        private string GetDisplayName(string controlPath)
        {
            if (string.IsNullOrWhiteSpace(controlPath))
            {
                return string.Empty;
            }

            if (DisplayNameCache.TryGetValue(controlPath, out string cachedDisplayName))
            {
                return cachedDisplayName;
            }

            string humanReadable = InputControlPath.ToHumanReadableString(
                controlPath,
                InputControlPath.HumanReadableStringOptions.OmitDevice);
            if (!string.IsNullOrWhiteSpace(humanReadable))
            {
                DisplayNameCache[controlPath] = humanReadable;
                return humanReadable;
            }

            string fallback = BuildDisplayFallback(controlPath);
            DisplayNameCache[controlPath] = fallback;
            return fallback;
        }

        private int FindBindingIndex(InputAction action, string compositePartName, InputWatch.InputType inputType)
        {
            int version = _bindingVersion.Value;
            if (_cacheVersion != version)
            {
                BindingIndexCache.Clear();
                _cacheVersion = version;
            }

            var key = new BindingKey(action, compositePartName, inputType);
            if (BindingIndexCache.TryGetValue(key, out int cachedIndex))
            {
                return cachedIndex;
            }

            int index = InputBindingResolver.Select(action, compositePartName, InputBindingSet.For(inputType), 0);
            BindingIndexCache[key] = index;
            return index;
        }

        private void ClearCaches()
        {
            DisplayNameCache.Clear();
            GlyphKeyCache.Clear();
            SpriteTagCache.Clear();
            BindingIndexCache.Clear();
            _cacheVersion = -1;
        }

        private string BuildDisplayFallback(string controlPath)
        {
            int start = FindLastControlPathSegmentStart(controlPath);
            int end = controlPath.Length - 1;
            while (start <= end && IsDisplayTrimChar(controlPath[start]))
            {
                start++;
            }

            while (end >= start && IsDisplayTrimChar(controlPath[end]))
            {
                end--;
            }

            if (start > end)
            {
                return string.Empty;
            }

            return controlPath.Substring(start, end - start + 1);
        }

        private int FindLastControlPathSegmentStart(string controlPath)
        {
            for (int i = controlPath.Length - 1; i >= 0; i--)
            {
                if (controlPath[i] == '/')
                {
                    return i + 1;
                }
            }

            return 0;
        }

        private bool IsDisplayTrimChar(char value)
        {
            return value == '{'
                   || value == '}'
                   || value == '<'
                   || value == '>'
                   || value == '\''
                   || value == '"';
        }

        private string GetSpriteTag(string spriteName)
        {
            if (SpriteTagCache.TryGetValue(spriteName, out string cachedSpriteTag))
            {
                return cachedSpriteTag;
            }

            string cachedTag = string.Concat("<sprite name=\"", spriteName, "\">");
            SpriteTagCache[spriteName] = cachedTag;
            return cachedTag;
        }

        private readonly struct BindingKey : IEquatable<BindingKey>
        {
            private readonly InputAction _action;
            private readonly string _compositePartName;
            private readonly InputWatch.InputType _inputType;
            private readonly int _hash;

            internal BindingKey(InputAction action, string compositePartName, InputWatch.InputType inputType)
            {
                _action = action;
                _compositePartName = compositePartName ?? string.Empty;
                _inputType = inputType;
                unchecked
                {
                    int partHash = _compositePartName.Length == 0
                        ? 0
                        : StringComparer.OrdinalIgnoreCase.GetHashCode(_compositePartName);
                    _hash = (RuntimeHelpers.GetHashCode(action) * 397) ^ partHash ^ ((int)inputType << 16);
                }
            }

            public bool Equals(BindingKey other)
            {
                return ReferenceEquals(_action, other._action)
                       && _inputType == other._inputType
                       && string.Equals(_compositePartName, other._compositePartName, StringComparison.OrdinalIgnoreCase);
            }

            public override bool Equals(object obj)
            {
                return obj is BindingKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                return _hash;
            }
        }
    }
}
#endif
