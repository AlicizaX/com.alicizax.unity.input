#if INPUTSYSTEM_SUPPORT
using System.Collections.Generic;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Utilities;

namespace AlicizaX.Input
{
    /// <summary>
    /// 一类设备在动作上拥有哪些绑定。重绑定（<see cref="RebindRequest"/>）和图标显示（<see cref="InputGlyph"/>）共用这一条归属规则，
    /// 键位设置界面里显示的、改动的，永远是同一条绑定。
    /// <para>
    /// 声明了分组的绑定按分组归属：指定了 <see cref="Group"/> 时只认它；自动（null）时认资产里属于这类设备的控制方案的分组，
    /// 资产没有这类方案时认约定名（KeyboardMouse、Gamepad、Touch）。
    /// 没声明分组的绑定、或 <see cref="Group"/> 为空串时，按默认路径（为空时用已生效路径）是否落在 <see cref="Paths"/> 之下判断，
    /// 设备布局有继承关系也算（&lt;DualShockGamepad&gt; 属于 &lt;Gamepad&gt;）。
    /// </para>
    /// </summary>
    internal readonly struct InputBindingSet
    {
        internal static readonly string[] KeyboardMousePaths = { "<Keyboard>", "<Mouse>" };
        internal static readonly string[] GamepadPaths = { "<Gamepad>" };
        internal static readonly string[] TouchPaths = { "<Touchscreen>", "<Pen>" };

        /// <summary>设备类型。</summary>
        internal readonly InputWatch.InputType Type;

        /// <summary>绑定分组：null 自动，空串只按路径，其他为指定分组。</summary>
        internal readonly string Group;

        /// <summary>设备路径前缀，用于没声明分组的绑定。</summary>
        internal readonly IReadOnlyList<string> Paths;

        internal InputBindingSet(InputWatch.InputType type, string group, IReadOnlyList<string> paths)
        {
            Type = type;
            Group = group;
            Paths = paths;
        }

        /// <summary>某类设备的默认绑定集：自动分组、默认设备路径。</summary>
        internal static InputBindingSet For(InputWatch.InputType type) => new InputBindingSet(type, null, DefaultPaths(type));

        internal static string[] DefaultPaths(InputWatch.InputType type)
        {
            switch (type)
            {
                case InputWatch.InputType.KeyboardMouse:
                    return KeyboardMousePaths;
                case InputWatch.InputType.Gamepad:
                    return GamepadPaths;
                case InputWatch.InputType.Touch:
                    return TouchPaths;
                default:
                    return System.Array.Empty<string>();
            }
        }

        /// <summary>资产没有控制方案时，各类设备绑定分组的约定名。</summary>
        internal static string ConventionalGroup(InputWatch.InputType type)
        {
            switch (type)
            {
                case InputWatch.InputType.KeyboardMouse:
                    return "KeyboardMouse";
                case InputWatch.InputType.Gamepad:
                    return "Gamepad";
                case InputWatch.InputType.Touch:
                    return "Touch";
                default:
                    return null;
            }
        }

        /// <summary>绑定是否属于这个集合。<paramref name="asset"/> 为绑定所在资产，可为 null（视为没有控制方案）。</summary>
        internal bool Contains(InputActionAsset asset, in InputBinding binding)
        {
            if (!string.IsNullOrWhiteSpace(binding.groups) && Group != string.Empty)
            {
                return Group == null
                    ? MatchesSchemeGroup(asset, binding.groups)
                    : InputStringUtility.ContainsGroup(binding.groups, Group);
            }

            if (Paths == null || Paths.Count == 0)
            {
                return string.IsNullOrEmpty(Group);
            }

            // 按默认路径判断设备：重绑定到别的设备前缀（例如键盘键改成鼠标侧键）后仍属于原来的设备绑定集。
            // 默认路径为空的占位绑定只能按已生效路径判断；从未绑定过的占位绑定要靠绑定分组才能选中。
            string path = string.IsNullOrEmpty(binding.path) ? binding.effectivePath : binding.path;
            return MatchesAnyPrefix(path, Paths);
        }

        /// <summary>
        /// 控制方案属于哪类设备：看它要求的设备路径，与选绑定用同一套设备前缀，所以摇杆、XR 这类方案不属于任何一类
        /// （手柄重绑定只接受 &lt;Gamepad&gt; 控件，摇杆方案的绑定不能算进手柄栏）。认不出的设备路径忽略，混合了多类设备的返回 Unknown。
        /// </summary>
        internal static InputWatch.InputType ClassifyScheme(in InputControlScheme scheme)
        {
            InputWatch.InputType result = InputWatch.InputType.Unknown;
            ReadOnlyArray<InputControlScheme.DeviceRequirement> requirements = scheme.deviceRequirements;
            for (int i = 0; i < requirements.Count; i++)
            {
                InputWatch.InputType type = ClassifyPath(requirements[i].controlPath);
                if (type == InputWatch.InputType.Unknown)
                {
                    continue;
                }

                if (result != InputWatch.InputType.Unknown && result != type)
                {
                    return InputWatch.InputType.Unknown;
                }

                result = type;
            }

            return result;
        }

        private bool MatchesSchemeGroup(InputActionAsset asset, string groups)
        {
            bool hasSchemes = false;
            if (asset != null)
            {
                ReadOnlyArray<InputControlScheme> schemes = asset.controlSchemes;
                for (int i = 0; i < schemes.Count; i++)
                {
                    InputControlScheme scheme = schemes[i];
                    if (ClassifyScheme(scheme) != Type)
                    {
                        continue;
                    }

                    hasSchemes = true;
                    if (InputStringUtility.ContainsGroup(groups, scheme.bindingGroup))
                    {
                        return true;
                    }
                }
            }

            return !hasSchemes && InputStringUtility.ContainsGroup(groups, ConventionalGroup(Type));
        }

        private static InputWatch.InputType ClassifyPath(string path)
        {
            if (MatchesAnyPrefix(path, KeyboardMousePaths))
            {
                return InputWatch.InputType.KeyboardMouse;
            }

            if (MatchesAnyPrefix(path, GamepadPaths))
            {
                return InputWatch.InputType.Gamepad;
            }

            return MatchesAnyPrefix(path, TouchPaths) ? InputWatch.InputType.Touch : InputWatch.InputType.Unknown;
        }

        private static bool MatchesAnyPrefix(string path, IReadOnlyList<string> prefixes)
        {
            for (int i = 0; i < prefixes.Count; i++)
            {
                if (InputPathOverlap.MatchesPrefix(path, prefixes[i]))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
#endif
