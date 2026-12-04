#if INPUTSYSTEM_SUPPORT
using System;
using System.Collections.Generic;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Layouts;
using UnityEngine.InputSystem.Utilities;

namespace AlicizaX.Input
{
    /// <summary>
    /// 不依赖已连接设备，判断两条绑定路径是否作用在同一个控件上，供撞键检查和设备匹配使用。
    /// <para>
    /// 只理解 "&lt;布局&gt;/控件/子控件" 写法：设备布局有继承关系即视为同一设备（&lt;DualShockGamepad&gt; 属于 &lt;Gamepad&gt;），
    /// 第一段控件名按布局别名归一（a、cross → buttonSouth），父子控件视为部分重叠（dpad 与 dpad/up）。
    /// 带用途、显示名、通配符或按设备名书写的路径无法这样比较，退回为忽略大小写的字符串比较。
    /// </para>
    /// 解析结果按路径缓存，布局注册变化时清空；缓存命中后不分配。
    /// </summary>
    internal static class InputPathOverlap
    {
        internal enum Relation
        {
            None,
            Same,
            Nested
        }

        private sealed class PathKey
        {
            public static readonly PathKey Unparsed = new PathKey(null, Array.Empty<string>());

            /// <summary>小写设备布局名；null 表示路径无法按布局比较。</summary>
            public readonly string Device;

            /// <summary>小写控件名，第一段已按别名归一。</summary>
            public readonly string[] Controls;

            public PathKey(string device, string[] controls)
            {
                Device = device;
                Controls = controls;
            }
        }

        private static readonly Dictionary<string, PathKey> Keys =
            new Dictionary<string, PathKey>(64, StringComparer.OrdinalIgnoreCase);

        private static readonly Dictionary<(string, string), bool> RelatedLayouts =
            new Dictionary<(string, string), bool>(16);

        private static bool _listeningForLayoutChanges;

        /// <summary>两条路径是否命中同一控件或互为父子控件。空路径表示未绑定，不与任何路径重叠。</summary>
        public static bool Overlaps(string a, string b) => Compare(a, b) != Relation.None;

        /// <summary>
        /// 两条路径的关系：<see cref="Relation.Same"/> 指向同一控件，<see cref="Relation.Nested"/> 一条是另一条的父控件，
        /// <see cref="Relation.None"/> 互不相干。
        /// </summary>
        public static Relation Compare(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return Relation.None;
            if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) return Relation.Same;

            PathKey left = Get(a);
            PathKey right = Get(b);
            if (left.Device == null || right.Device == null || !AreRelated(left.Device, right.Device))
                return Relation.None;

            int shared = Math.Min(left.Controls.Length, right.Controls.Length);
            for (int i = 0; i < shared; i++)
            {
                if (!string.Equals(left.Controls[i], right.Controls[i], StringComparison.Ordinal))
                    return Relation.None;
            }

            return left.Controls.Length == right.Controls.Length ? Relation.Same : Relation.Nested;
        }

        /// <summary>
        /// <paramref name="path"/> 是否落在 <paramref name="prefix"/>（如 "&lt;Gamepad&gt;" 或 "&lt;Gamepad&gt;/dpad"）指定的设备和控件之下。
        /// 设备布局任一方向有继承关系都算：捕获时 Input System 生成的是引入该控件的通用布局路径。
        /// </summary>
        public static bool MatchesPrefix(string path, string prefix)
        {
            if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(prefix)) return false;

            PathKey target = Get(path);
            PathKey scope = Get(prefix);
            if (target.Device == null || scope.Device == null)
                return InputStringUtility.StartsWith(path, prefix);

            if (!AreRelated(target.Device, scope.Device) || scope.Controls.Length > target.Controls.Length)
                return false;

            for (int i = 0; i < scope.Controls.Length; i++)
            {
                if (!string.Equals(scope.Controls[i], target.Controls[i], StringComparison.Ordinal))
                    return false;
            }

            return true;
        }

        private static PathKey Get(string path)
        {
            if (Keys.TryGetValue(path, out PathKey key)) return key;

            if (!_listeningForLayoutChanges)
            {
                InputSystem.onLayoutChange += (_, __) => Clear();
                _listeningForLayoutChanges = true;
            }

            key = Parse(path);
            Keys.Add(path, key);
            return key;
        }

        private static PathKey Parse(string path)
        {
            try
            {
                string device = null;
                var controls = new List<string>(2);
                foreach (InputControlPath.ParsedPathComponent component in InputControlPath.Parse(path))
                {
                    if (!string.IsNullOrEmpty(component.displayName)) return PathKey.Unparsed;
                    foreach (string _ in component.usages) return PathKey.Unparsed;

                    string layout = component.layout;
                    string name = component.name;
                    if (device == null)
                    {
                        // 设备段必须是 <布局>；按设备名（/MyGamepad）书写的路径无法与布局比较。
                        if (string.IsNullOrEmpty(layout) || !string.IsNullOrEmpty(name)) return PathKey.Unparsed;
                        device = layout.ToLowerInvariant();
                        continue;
                    }

                    if (!string.IsNullOrEmpty(layout) || string.IsNullOrEmpty(name) || name.IndexOf('*') >= 0)
                        return PathKey.Unparsed;
                    controls.Add(name.ToLowerInvariant());
                }

                if (device == null) return PathKey.Unparsed;
                if (controls.Count > 0) controls[0] = ResolveAlias(device, controls[0]);
                return new PathKey(device, controls.ToArray());
            }
            catch (Exception)
            {
                // 无法解析的路径只能按字符串比较，不能让撞键检查因一条奇怪的绑定而失败。
                return PathKey.Unparsed;
            }
        }

        private static string ResolveAlias(string device, string name)
        {
            InputControlLayout layout = InputSystem.LoadLayout(device);
            if (layout == null) return name;

            ReadOnlyArray<InputControlLayout.ControlItem> items = layout.controls;
            for (int i = 0; i < items.Count; i++)
            {
                if (string.Equals(items[i].name.ToString(), name, StringComparison.OrdinalIgnoreCase)) return name;
            }

            for (int i = 0; i < items.Count; i++)
            {
                ReadOnlyArray<InternedString> aliases = items[i].aliases;
                for (int j = 0; j < aliases.Count; j++)
                {
                    if (string.Equals(aliases[j].ToString(), name, StringComparison.OrdinalIgnoreCase))
                        return items[i].name.ToString().ToLowerInvariant();
                }
            }

            return name;
        }

        private static bool AreRelated(string a, string b)
        {
            if (string.Equals(a, b, StringComparison.Ordinal)) return true;

            (string, string) pair = string.CompareOrdinal(a, b) < 0 ? (a, b) : (b, a);
            if (RelatedLayouts.TryGetValue(pair, out bool related)) return related;

            try
            {
                related = InputSystem.IsFirstLayoutBasedOnSecond(a, b) || InputSystem.IsFirstLayoutBasedOnSecond(b, a);
            }
            catch (Exception)
            {
                related = false;
            }

            RelatedLayouts.Add(pair, related);
            return related;
        }

        private static void Clear()
        {
            Keys.Clear();
            RelatedLayouts.Clear();
        }
    }
}
#endif
