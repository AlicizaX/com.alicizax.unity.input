#if INPUTSYSTEM_SUPPORT
using System;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.DualShock;
using UnityEngine.InputSystem.XInput;

namespace AlicizaX.Input
{
    /// <summary>
    /// 内置的手柄 Profile 识别规则，排在所有 <see cref="IInputProfileResolver"/> 之后，总能给出结果。
    /// 从可靠到不可靠依次是：设备类型、USB 厂商/产品 ID、Steam Deck 环境变量、XInput 类型、设备名，最后是通用手柄。
    /// </summary>
    internal static class InputProfileRules
    {
        internal const int SonyVendorId = 0x054C;
        internal const int NintendoVendorId = 0x057E;
        internal const int MicrosoftVendorId = 0x045E;
        internal const int ValveVendorId = 0x28DE;
        internal const int SteamDeckProductId = 0x1205;
        internal const int SteamControllerWiredProductId = 0x1102;
        internal const int SteamControllerWirelessProductId = 0x1142;

        private const string SteamDeckVariable = "SteamDeck";

        /// <summary>Steam 在 Steam Deck 上给所有游戏设置环境变量 SteamDeck=1。进程内不会变，只读一次。</summary>
        internal static readonly bool IsSteamDeckEnvironment = ReadSteamDeckEnvironment();

        internal static InputWatch.InputProfile Resolve(InputDevice device, bool onSteamDeck)
        {
            // DualSense 的布局也派生自 DualShockGamepad。
            if (device is DualShockGamepad)
            {
                return InputWatch.InputProfile.PlayStation;
            }

            if (TryResolveByVendor(device, out InputWatch.InputProfile profile))
            {
                return profile;
            }

            // Steam Deck 上 Steam Input 把内置手柄（默认也包括外接手柄）转成 XInput 虚拟手柄，设备本身认不出来。
            // 外接手柄要分清时注册 IInputProfileResolver，用 Steam Input API 识别。
            if (onSteamDeck)
            {
                return InputWatch.InputProfile.SteamDeck;
            }

            if (device is XInputController)
            {
                return InputWatch.InputProfile.Xbox;
            }

            return ResolveByName(device);
        }

        /// <summary>
        /// 按 HID 厂商 ID 识别。Steam Input 生成的虚拟手柄也挂在 Valve 名下，但产品 ID 说明不了实体设备，交给后面的规则。
        /// </summary>
        private static bool TryResolveByVendor(InputDevice device, out InputWatch.InputProfile profile)
        {
            profile = InputWatch.InputProfile.Unknown;
            if (!InputDeviceIdentity.TryGetHidIds(device, out int vendorId, out int productId))
            {
                return false;
            }

            switch (vendorId)
            {
                case SonyVendorId:
                    profile = InputWatch.InputProfile.PlayStation;
                    return true;
                case NintendoVendorId:
                    profile = InputWatch.InputProfile.Switch;
                    return true;
                case MicrosoftVendorId:
                    profile = InputWatch.InputProfile.Xbox;
                    return true;
                case ValveVendorId when productId == SteamDeckProductId:
                    profile = InputWatch.InputProfile.SteamDeck;
                    return true;
                case ValveVendorId when productId == SteamControllerWiredProductId
                                        || productId == SteamControllerWirelessProductId:
                    profile = InputWatch.InputProfile.SteamController;
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// 最后按设备名猜。只认完整的 "Steam Deck"、"Steam Controller"，单独的 "Steam" 多半是 Steam Input 虚拟手柄，说明不了实体设备。
        /// </summary>
        private static InputWatch.InputProfile ResolveByName(InputDevice device)
        {
            if (DeviceTextContains(device, "Steam Deck"))
            {
                return InputWatch.InputProfile.SteamDeck;
            }

            if (DeviceTextContains(device, "Steam Controller"))
            {
                return InputWatch.InputProfile.SteamController;
            }

            if (DeviceTextContains(device, "DualShock")
                || DeviceTextContains(device, "DualSense")
                || DeviceTextContains(device, "PlayStation"))
            {
                return InputWatch.InputProfile.PlayStation;
            }

            if (DeviceTextContains(device, "Xbox"))
            {
                return InputWatch.InputProfile.Xbox;
            }

            if (DeviceTextContains(device, "Switch")
                || DeviceTextContains(device, "Joy-Con")
                || DeviceTextContains(device, "JoyCon")
                || DeviceTextContains(device, "Nintendo")
                || DeviceTextContains(device, "Pro Controller"))
            {
                return InputWatch.InputProfile.Switch;
            }

            return InputWatch.InputProfile.GenericGamepad;
        }

        private static bool DeviceTextContains(InputDevice device, string token)
        {
            return InputStringUtility.ContainsIgnoreCase(device.layout, token)
                   || InputStringUtility.ContainsIgnoreCase(device.displayName, token)
                   || InputStringUtility.ContainsIgnoreCase(device.name, token)
                   || InputStringUtility.ContainsIgnoreCase(device.description.manufacturer, token)
                   || InputStringUtility.ContainsIgnoreCase(device.description.product, token);
        }

        private static bool ReadSteamDeckEnvironment()
        {
            try
            {
                return string.Equals(Environment.GetEnvironmentVariable(SteamDeckVariable), "1", StringComparison.Ordinal);
            }
            catch (Exception)
            {
                // 部分平台禁止读取环境变量，视为不在 Steam Deck 上。
                return false;
            }
        }
    }
}
#endif
