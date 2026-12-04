#if INPUTSYSTEM_SUPPORT
using System;
using UnityEngine.InputSystem;

namespace AlicizaX.Input
{
    /// <summary>
    /// 从设备描述里读出平台给的身份信息，供 <see cref="IInputProfileResolver"/> 适配器和内置识别规则使用。
    /// 直接扫描 <see cref="UnityEngine.InputSystem.Layouts.InputDeviceDescription.capabilities"/> 的 JSON 文本，不分配。
    /// </summary>
    public static class InputDeviceIdentity
    {
        /// <summary>HID 设备的接口名。</summary>
        public const string HidInterface = "HID";

        /// <summary>Windows XInput 设备的接口名。</summary>
        public const string XInputInterface = "XInput";

        private const string VendorIdKey = "\"vendorId\"";
        private const string ProductIdKey = "\"productId\"";
        private const string UserIndexKey = "\"userIndex\"";

        /// <summary>
        /// 读取 HID 设备的 USB 厂商 ID 和产品 ID。不是 HID 设备或描述里没有时返回 false。
        /// </summary>
        public static bool TryGetHidIds(InputDevice device, out int vendorId, out int productId)
        {
            vendorId = 0;
            productId = 0;
            if (device == null
                || !string.Equals(device.description.interfaceName, HidInterface, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            string capabilities = device.description.capabilities;
            return TryReadJsonInt(capabilities, VendorIdKey, out vendorId)
                   && TryReadJsonInt(capabilities, ProductIdKey, out productId);
        }

        /// <summary>
        /// 读取 Windows XInput 手柄的用户槽位（0～3，与 XInput API 的 dwUserIndex 一致）。
        /// Steam Input 等转发层按这个槽位对应自己的手柄，适配器可据此认出真实设备。不是 XInput 设备时返回 false。
        /// </summary>
        public static bool TryGetXInputSlot(InputDevice device, out int slot)
        {
            slot = -1;
            return device != null
                   && string.Equals(device.description.interfaceName, XInputInterface, StringComparison.OrdinalIgnoreCase)
                   && TryReadJsonInt(device.description.capabilities, UserIndexKey, out slot)
                   && slot >= 0;
        }

        /// <summary>
        /// 在 JSON 文本里找 <paramref name="quotedKey"/>（含引号）后面的整数值。只认 "key": 数字 这种写法，不解析嵌套结构，
        /// 平台描述里这几个键都在顶层且唯一。
        /// </summary>
        internal static bool TryReadJsonInt(string json, string quotedKey, out int value)
        {
            value = 0;
            if (string.IsNullOrEmpty(json))
            {
                return false;
            }

            for (int keyIndex = json.IndexOf(quotedKey, StringComparison.Ordinal);
                 keyIndex >= 0;
                 keyIndex = json.IndexOf(quotedKey, keyIndex + quotedKey.Length, StringComparison.Ordinal))
            {
                int i = SkipWhitespace(json, keyIndex + quotedKey.Length);
                if (i >= json.Length || json[i] != ':')
                {
                    continue;
                }

                i = SkipWhitespace(json, i + 1);
                bool negative = i < json.Length && json[i] == '-';
                if (negative)
                {
                    i++;
                }

                int start = i;
                long number = 0;
                while (i < json.Length && json[i] >= '0' && json[i] <= '9' && number <= int.MaxValue)
                {
                    number = number * 10 + (json[i] - '0');
                    i++;
                }

                if (i == start || number > int.MaxValue)
                {
                    continue;
                }

                value = negative ? (int)-number : (int)number;
                return true;
            }

            return false;
        }

        private static int SkipWhitespace(string text, int index)
        {
            while (index < text.Length && char.IsWhiteSpace(text[index]))
            {
                index++;
            }

            return index;
        }
    }
}
#endif
