#if INPUTSYSTEM_SUPPORT
using UnityEngine.InputSystem;

namespace AlicizaX.Input
{
    /// <summary>
    /// 业务层的手柄 Profile 识别适配器，用 <see cref="InputWatch.AddProfileResolver"/> 注册。
    /// 输入包自带的识别规则只能看设备类型、厂商 ID 和名字；接入 Steam Input 等平台 SDK 后，适配器可以给出更准的答案，
    /// 例如 Steam Deck 外接的 Xbox 手柄、经 Steam Input 转成 XInput 的 PS 手柄。
    /// <para>
    /// 只会收到手柄类设备（<see cref="InputWatch.InputType.Gamepad"/>）。每台设备只问一次，结果缓存到设备变化或
    /// <see cref="InputWatch.RefreshProfiles"/>；平台映射变了（例如 Steam Input 槽位变化）时由适配器调用它重新识别。
    /// </para>
    /// </summary>
    public interface IInputProfileResolver
    {
        /// <summary>
        /// 识别设备的 Profile。不确定时返回 false，交给优先级更低的适配器和内置规则；
        /// 只接受手柄类 Profile，返回键鼠或触屏会被忽略。异常会被记录并视为 false。
        /// </summary>
        bool TryResolve(InputDevice device, out InputWatch.InputProfile profile);
    }
}
#endif
