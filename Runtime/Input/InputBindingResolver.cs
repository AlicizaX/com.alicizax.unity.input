#if INPUTSYSTEM_SUPPORT
using System;
using System.Collections.Generic;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Utilities;

namespace AlicizaX.Input
{
    /// <summary>
    /// 输入包唯一的绑定选择实现。显示图标、重绑定、组合部分控制解析共用同一套候选枚举与匹配规则。
    /// </summary>
    internal static class InputBindingResolver
    {
        /// <summary>
        /// 为重绑定选择绑定：先按组合部分过滤（未指定部分时跳过所有组合绑定），再按设备匹配，最后取第 <paramref name="slot"/> 条。
        /// 设备匹配见 <see cref="RebindRequest"/>：绑定声明了分组且给了 <paramref name="bindingGroup"/> 时只看分组，
        /// 否则看默认路径是否以 <paramref name="controlPaths"/> 中任一前缀开头；两者都没给时接受任何绑定。
        /// </summary>
        internal static int SelectForRebind(
            InputAction action,
            string compositePartName,
            string bindingGroup,
            IReadOnlyList<string> controlPaths,
            int slot)
        {
            if (action == null || slot < 0)
            {
                return -1;
            }

            bool searchingForCompositePart = !string.IsNullOrEmpty(compositePartName);
            ReadOnlyArray<InputBinding> bindings = action.bindings;
            for (int i = 0; i < bindings.Count; i++)
            {
                InputBinding binding = bindings[i];
                if (binding.isComposite)
                {
                    continue;
                }

                if (searchingForCompositePart)
                {
                    if (!binding.isPartOfComposite
                        || !string.Equals(binding.name, compositePartName, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                }
                else if (binding.isPartOfComposite)
                {
                    continue;
                }

                if (MatchesRebindTarget(binding, bindingGroup, controlPaths) && slot-- == 0)
                {
                    return i;
                }
            }

            return -1;
        }

        /// <summary>
        /// 为图标/显示文本选择当前 Profile 下最匹配的绑定。
        /// </summary>
        internal static int SelectForDisplay(
            InputAction action,
            string compositePartName,
            InputWatch.InputProfile profile,
            string[] bindingGroupHints)
        {
            if (action == null)
            {
                return -1;
            }

            bool requireCompositePart = !string.IsNullOrEmpty(compositePartName);
            int bestScore = int.MinValue;
            int bestBindingIndex = -1;

            for (int i = 0; i < action.bindings.Count; i++)
            {
                InputBinding candidate = action.bindings[i];
                if (candidate.isComposite)
                {
                    continue;
                }

                if (requireCompositePart)
                {
                    if (!candidate.isPartOfComposite
                        || !string.Equals(candidate.name, compositePartName, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                }
                else if (candidate.isPartOfComposite)
                {
                    continue;
                }

                string path = candidate.effectivePath;
                if (string.IsNullOrWhiteSpace(path))
                {
                    continue;
                }

                int score = Score(candidate, path, profile, bindingGroupHints);
                if (score > bestScore)
                {
                    bestScore = score;
                    bestBindingIndex = i;
                }
            }

            return bestScore > int.MinValue ? bestBindingIndex : -1;
        }

        /// <summary>
        /// 查找组合绑定部分的绑定索引。返回 -1 表示不存在该部分。
        /// </summary>
        internal static int FindCompositePartBindingIndex(InputAction action, string compositePartName)
        {
            if (action == null || string.IsNullOrWhiteSpace(compositePartName))
            {
                return -1;
            }

            for (int i = 0; i < action.bindings.Count; i++)
            {
                InputBinding binding = action.bindings[i];
                if (binding.isPartOfComposite
                    && string.Equals(binding.name, compositePartName, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }

            return -1;
        }

        private static int Score(
            in InputBinding binding,
            string path,
            InputWatch.InputProfile profile,
            string[] bindingGroupHints)
        {
            int score = 0;
            if (MatchesBindingGroups(binding.groups, bindingGroupHints))
            {
                score += 100;
            }
            else if (!string.IsNullOrWhiteSpace(binding.groups))
            {
                score -= 20;
            }

            if (MatchesProfilePath(path, profile))
            {
                score += 60;
            }

            if (!binding.isPartOfComposite)
            {
                score += 5;
            }

            return score;
        }

        private static bool MatchesBindingGroups(string groups, string[] hints)
        {
            if (string.IsNullOrWhiteSpace(groups) || hints == null)
            {
                return false;
            }

            for (int i = 0; i < hints.Length; i++)
            {
                if (InputStringUtility.ContainsGroup(groups, hints[i]))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool MatchesProfilePath(string path, InputWatch.InputProfile profile)
        {
            switch (profile)
            {
                case InputWatch.InputProfile.KeyboardMouse:
                    return InputStringUtility.StartsWith(path, "<Keyboard>")
                           || InputStringUtility.StartsWith(path, "<Mouse>");
                case InputWatch.InputProfile.Touch:
                    return InputStringUtility.StartsWith(path, "<Touchscreen>")
                           || InputStringUtility.StartsWith(path, "<Pen>");
                default:
                    return InputStringUtility.StartsWith(path, "<Gamepad>")
                           || InputStringUtility.StartsWith(path, "<Joystick>");
            }
        }

        private static bool MatchesRebindTarget(
            in InputBinding binding,
            string bindingGroup,
            IReadOnlyList<string> controlPaths)
        {
            if (!string.IsNullOrEmpty(bindingGroup) && !string.IsNullOrWhiteSpace(binding.groups))
            {
                return InputStringUtility.ContainsGroup(binding.groups, bindingGroup);
            }

            if (controlPaths == null || controlPaths.Count == 0)
            {
                return string.IsNullOrEmpty(bindingGroup);
            }

            // 按默认路径判断设备：重绑定到别的设备前缀（例如键盘键改成鼠标侧键）后仍属于原来的设备绑定集。
            // 默认路径为空的占位绑定只能按已生效路径判断；从未绑定过的占位绑定要靠绑定分组才能选中。
            string path = string.IsNullOrEmpty(binding.path) ? binding.effectivePath : binding.path;
            for (int i = 0; i < controlPaths.Count; i++)
            {
                if (InputPathOverlap.MatchesPrefix(path, controlPaths[i]))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
#endif
