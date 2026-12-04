#if INPUTSYSTEM_SUPPORT
using System;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Utilities;

namespace AlicizaX.Input
{
    /// <summary>
    /// 输入包唯一的绑定选择实现。重绑定和图标显示都用 <see cref="Select"/>，按同一个 <see cref="InputBindingSet"/> 选出同一条绑定。
    /// </summary>
    internal static class InputBindingResolver
    {
        /// <summary>
        /// 先按组合部分过滤（未指定部分时跳过所有组合绑定），再留下属于 <paramref name="set"/> 的绑定，最后按声明顺序取第 <paramref name="slot"/> 条。
        /// 找不到返回 -1。
        /// </summary>
        internal static int Select(InputAction action, string compositePartName, in InputBindingSet set, int slot)
        {
            if (action == null || slot < 0)
            {
                return -1;
            }

            InputActionAsset asset = action.actionMap != null ? action.actionMap.asset : null;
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

                if (set.Contains(asset, binding) && slot-- == 0)
                {
                    return i;
                }
            }

            return -1;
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
    }
}
#endif
