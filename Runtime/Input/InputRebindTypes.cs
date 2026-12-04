#if INPUTSYSTEM_SUPPORT
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine.InputSystem;

namespace AlicizaX.Input
{
    /// <summary>
    /// 重绑定针对的设备绑定集。一个动作通常各有一条键鼠绑定和一条手柄绑定，分别用对应的请求修改。
    /// </summary>
    public enum RebindTarget
    {
        /// <summary>键盘与鼠标。</summary>
        KeyboardMouse,

        /// <summary>手柄。</summary>
        Gamepad
    }

    /// <summary>
    /// 新路径与作用域内其他绑定撞键时的处理方式。
    /// 撞键指两条绑定的当前路径（含暂存改动）指向同一控件，或一条是另一条的父控件（&lt;Gamepad&gt;/dpad 与 &lt;Gamepad&gt;/dpad/up）。
    /// 比较时考虑设备布局继承和控件别名：&lt;DualShockGamepad&gt;/cross 与 &lt;Gamepad&gt;/buttonSouth 指向同一控件。
    /// </summary>
    public enum RebindConflictPolicy
    {
        /// <summary>撞键的绑定换成被修改绑定原来的路径，两者互换；只是父子控件部分重叠的绑定无法互换，改为清空。</summary>
        Swap,

        /// <summary>撞键的绑定被清空，应用后不再响应任何输入。</summary>
        Unbind,

        /// <summary>有撞键时什么都不暂存，结果为 <see cref="RebindStatus.Rejected"/>，由调用方决定下一步（例如询问玩家后改用 Swap 再暂存）。</summary>
        Reject,

        /// <summary>允许多条绑定共用同一路径。</summary>
        Allow
    }

    /// <summary>
    /// 撞键检查的范围。
    /// </summary>
    public enum RebindConflictScope
    {
        /// <summary>只检查被修改动作所在的 Action Map：同一 Map 的动作通常同时启用，不同 Map（如菜单与游戏）一般不会同时生效。</summary>
        ActionMap,

        /// <summary>检查整个输入资产。</summary>
        Asset
    }

    /// <summary>
    /// 一次暂存或交互式重绑定的结果。
    /// </summary>
    public enum RebindStatus
    {
        /// <summary>已暂存，调用 <see cref="InputRebind.ApplyPrepared"/> 后生效。新路径与当前路径相同时也是这个状态，只是没有改动。</summary>
        Prepared,

        /// <summary>因撞键被拒绝，没有暂存任何改动。</summary>
        Rejected,

        /// <summary>交互式重绑定被取消或超时。</summary>
        Cancelled
    }

    /// <summary>
    /// 指向动作上的一条绑定：动作加绑定下标。组合绑定的父项不能重绑定，只有它的各个部分可以。
    /// </summary>
    public readonly struct InputBindingRef : IEquatable<InputBindingRef>
    {
        /// <summary>绑定所属的动作。</summary>
        public readonly InputAction Action;

        /// <summary>绑定在 <see cref="InputAction.bindings"/> 中的下标。</summary>
        public readonly int Index;

        public InputBindingRef(InputAction action, int index)
        {
            Action = action;
            Index = index;
        }

        /// <summary>动作非空、下标在范围内，且不是组合绑定的父项。</summary>
        public bool IsValid => Action != null && (uint)Index < (uint)Action.bindings.Count && !Action.bindings[Index].isComposite;

        /// <summary>资产里配置的默认路径。</summary>
        public string DefaultPath => Action.bindings[Index].path ?? string.Empty;

        /// <summary>已生效的路径，不含暂存改动：有覆盖时是覆盖路径（空串表示已清空），否则是默认路径。</summary>
        public string EffectivePath => Action.bindings[Index].effectivePath ?? string.Empty;

        public bool Equals(InputBindingRef other) => ReferenceEquals(Action, other.Action) && Index == other.Index;

        public override bool Equals(object obj) => obj is InputBindingRef other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                return ((Action != null ? RuntimeHelpers.GetHashCode(Action) : 0) * 397) ^ Index;
            }
        }

        public static bool operator ==(InputBindingRef left, InputBindingRef right) => left.Equals(right);

        public static bool operator !=(InputBindingRef left, InputBindingRef right) => !left.Equals(right);

        /// <summary>诊断用文本，会分配字符串。</summary>
        public override string ToString() => Action == null ? "<none>" : string.Concat(Action.name, "[", Index.ToString(), "]");
    }

    /// <summary>
    /// 一次暂存或交互式重绑定的结果。
    /// </summary>
    public readonly struct RebindResult
    {
        private readonly InputBindingRef[] _conflicts;

        /// <summary>结果状态。</summary>
        public readonly RebindStatus Status;

        /// <summary>被修改的绑定。</summary>
        public readonly InputBindingRef Binding;

        /// <summary>新路径；取消时为空串。</summary>
        public readonly string Path;

        /// <summary>修改前的路径，含之前暂存的改动。</summary>
        public readonly string PreviousPath;

        internal RebindResult(
            RebindStatus status,
            in InputBindingRef binding,
            string path,
            string previousPath,
            InputBindingRef[] conflicts)
        {
            Status = status;
            Binding = binding;
            Path = path;
            PreviousPath = previousPath;
            _conflicts = conflicts;
        }

        /// <summary>
        /// 与 <see cref="Path"/> 撞键的其他绑定，从不为 null。含义随策略不同：Swap 时它们换成了 <see cref="PreviousPath"/>，
        /// Unbind 时被清空，Reject 时阻止了这次修改，Allow 时只作提示。
        /// </summary>
        public IReadOnlyList<InputBindingRef> Conflicts => _conflicts ?? Array.Empty<InputBindingRef>();

        /// <summary>改动已暂存。</summary>
        public bool IsPrepared => Status == RebindStatus.Prepared;

        /// <summary>存在撞键的绑定。</summary>
        public bool HasConflicts => _conflicts != null && _conflicts.Length > 0;
    }

    /// <summary>
    /// 一次重绑定的选项：修改哪条绑定（设备绑定集、组合部分、第几条），监听时接受哪些控件、用什么取消，撞键怎么处理。
    /// 从 <see cref="KeyboardMouse"/> 或 <see cref="Gamepad"/> 取默认值，再用 With 方法派生；派生返回新值，不改动原值。
    /// <para>
    /// 绑定选择规则与 <see cref="InputGlyph"/> 显示图标时相同，界面显示的和改动的总是同一条绑定：
    /// 声明了分组的绑定按分组归属——<see cref="BindingGroup"/> 为 null（默认）时自动认资产里属于 <see cref="Target"/> 设备的控制方案的分组，
    /// 资产没有这类方案时认约定名 KeyboardMouse / Gamepad；指定了分组时只认它。
    /// 没声明分组的绑定、或 <see cref="BindingGroup"/> 为空串时，按绑定默认路径（为空时用已生效路径）是否落在 <see cref="ControlPaths"/>
    /// 中任一设备前缀之下匹配，设备布局有继承关系也算（&lt;DualShockGamepad&gt; 属于 &lt;Gamepad&gt;）。
    /// 从未绑定过的空占位绑定只能靠分组选中。<see cref="Slot"/> 在匹配到的绑定里按声明顺序取第几条（0 为主绑定）。
    /// </para>
    /// </summary>
    public struct RebindRequest
    {
        /// <summary>捕获到候选控件后再等待更合适控件的默认秒数。</summary>
        public const float DefaultWaitDelay = 0.1f;

        // Input System 已默认排除指针位置与位移。这里再排除合成的 anyKey，以及摇杆的方向和单轴：
        // 按钮动作不会误把推摇杆当成按键，Vector2 动作仍能绑定整根摇杆。
        // 滚轮不是按钮控件，按钮动作本来就不会捕获它；不排除，轴动作（如缩放）才能绑定滚轮。
        private static readonly string[] KeyboardMouseExcluded = { "<Keyboard>/anyKey" };
        private static readonly string[] GamepadExcluded = { "<Gamepad>/leftStick/*", "<Gamepad>/rightStick/*" };

        private RebindTarget _target;
        private string _bindingGroup;
        private string[] _controlPaths;
        private string _compositePartName;
        private int _slot;
        private string _cancelPath;
        private string[] _excludedControls;
        private float _waitDelay;
        private float _timeout;
        private RebindConflictPolicy _conflictPolicy;
        private RebindConflictScope _conflictScope;

        private RebindRequest(RebindTarget target, string[] controlPaths, string cancelPath, string[] excludedControls)
        {
            _target = target;
            _bindingGroup = null;
            _controlPaths = controlPaths;
            _compositePartName = null;
            _slot = 0;
            _cancelPath = cancelPath;
            _excludedControls = excludedControls;
            _waitDelay = DefaultWaitDelay;
            _timeout = 0f;
            _conflictPolicy = RebindConflictPolicy.Swap;
            _conflictScope = RebindConflictScope.ActionMap;
        }

        /// <summary>键鼠默认值：自动分组，接受键盘和鼠标按键，Esc 取消，撞键互换。</summary>
        public static RebindRequest KeyboardMouse => new RebindRequest(
            RebindTarget.KeyboardMouse,
            InputBindingSet.KeyboardMousePaths,
            "<Keyboard>/escape",
            KeyboardMouseExcluded);

        /// <summary>手柄默认值：自动分组，接受手柄按键和整根摇杆（不含摇杆方向和单轴），Start 取消，撞键互换。</summary>
        public static RebindRequest Gamepad => new RebindRequest(
            RebindTarget.Gamepad,
            InputBindingSet.GamepadPaths,
            "<Gamepad>/start",
            GamepadExcluded);

        /// <summary>取指定设备绑定集的默认值。</summary>
        public static RebindRequest For(RebindTarget target) => target == RebindTarget.Gamepad ? Gamepad : KeyboardMouse;

        /// <summary>要修改的设备绑定集。</summary>
        public readonly RebindTarget Target => _target;

        /// <summary>
        /// 绑定分组：null（默认）自动按资产的控制方案或约定名归属，空串只按 <see cref="ControlPaths"/> 归属，其他值只认这个分组。
        /// </summary>
        public readonly string BindingGroup => _bindingGroup;

        /// <summary>
        /// 设备路径前缀：用于在没有分组的绑定里选出这台设备的绑定，限制监听时接受的控件，
        /// 也是 <see cref="InputRebind.Prepare(in InputBindingRef, string, in RebindRequest)"/> 接受的路径范围。
        /// </summary>
        public readonly IReadOnlyList<string> ControlPaths => _controlPaths ?? Array.Empty<string>();

        /// <summary>组合绑定的部分名（如 Up）；为空表示普通绑定。</summary>
        public readonly string CompositePartName => _compositePartName;

        /// <summary>在匹配的绑定里取第几条，0 为主绑定。</summary>
        public readonly int Slot => _slot;

        /// <summary>监听时按下即取消的控件路径；为空表示没有取消键。</summary>
        public readonly string CancelPath => _cancelPath;

        /// <summary>监听时忽略的控件路径前缀。</summary>
        public readonly IReadOnlyList<string> ExcludedControls => _excludedControls ?? Array.Empty<string>();

        /// <summary>捕获到候选控件后再等待更合适控件的秒数；0 表示立即完成。</summary>
        public readonly float WaitDelay => _waitDelay;

        /// <summary>没有任何输入时自动取消的秒数；0 表示不超时。</summary>
        public readonly float Timeout => _timeout;

        /// <summary>撞键处理方式。</summary>
        public readonly RebindConflictPolicy ConflictPolicy => _conflictPolicy;

        /// <summary>撞键检查范围。</summary>
        public readonly RebindConflictScope ConflictScope => _conflictScope;

        /// <summary>改用指定的绑定分组；传 null 恢复自动，传空串表示只按设备路径前缀选择。</summary>
        public readonly RebindRequest WithBindingGroup(string bindingGroup)
        {
            RebindRequest copy = this;
            copy._bindingGroup = bindingGroup;
            return copy;
        }

        public readonly RebindRequest WithControlPaths(params string[] controlPaths)
        {
            RebindRequest copy = this;
            copy._controlPaths = CopyPaths(controlPaths, nameof(controlPaths));
            return copy;
        }

        public readonly RebindRequest WithCompositePart(string compositePartName)
        {
            RebindRequest copy = this;
            copy._compositePartName = compositePartName;
            return copy;
        }

        public readonly RebindRequest WithSlot(int slot)
        {
            if (slot < 0) throw new ArgumentOutOfRangeException(nameof(slot), slot, "Slot must not be negative.");
            RebindRequest copy = this;
            copy._slot = slot;
            return copy;
        }

        public readonly RebindRequest WithCancelPath(string cancelPath)
        {
            RebindRequest copy = this;
            copy._cancelPath = cancelPath;
            return copy;
        }

        public readonly RebindRequest WithExcludedControls(params string[] excludedControls)
        {
            RebindRequest copy = this;
            copy._excludedControls = CopyPaths(excludedControls, nameof(excludedControls));
            return copy;
        }

        public readonly RebindRequest WithWaitDelay(float seconds)
        {
            RebindRequest copy = this;
            copy._waitDelay = RequireSeconds(seconds, nameof(seconds));
            return copy;
        }

        public readonly RebindRequest WithTimeout(float seconds)
        {
            RebindRequest copy = this;
            copy._timeout = RequireSeconds(seconds, nameof(seconds));
            return copy;
        }

        public readonly RebindRequest WithConflictPolicy(RebindConflictPolicy policy)
        {
            RebindRequest copy = this;
            copy._conflictPolicy = policy;
            return copy;
        }

        public readonly RebindRequest WithConflictScope(RebindConflictScope scope)
        {
            RebindRequest copy = this;
            copy._conflictScope = scope;
            return copy;
        }

        /// <summary>选择绑定用的设备绑定集，与图标显示共用归属规则。</summary>
        internal readonly InputBindingSet BindingSet => new InputBindingSet(
            _target == RebindTarget.Gamepad ? InputWatch.InputType.Gamepad : InputWatch.InputType.KeyboardMouse,
            _bindingGroup,
            ControlPaths);

        // 复制调用方数组，之后调用方再改原数组不会影响请求。
        private static string[] CopyPaths(string[] paths, string parameterName)
        {
            if (paths == null || paths.Length == 0) return Array.Empty<string>();
            for (int i = 0; i < paths.Length; i++)
            {
                if (string.IsNullOrEmpty(paths[i]))
                    throw new ArgumentException("Control paths must not be null or empty.", parameterName);
            }

            return (string[])paths.Clone();
        }

        private static float RequireSeconds(float seconds, string parameterName)
        {
            if (!(seconds >= 0f) || float.IsInfinity(seconds))
                throw new ArgumentOutOfRangeException(parameterName, seconds, "Seconds must be a finite, non-negative number.");
            return seconds;
        }
    }
}
#endif
