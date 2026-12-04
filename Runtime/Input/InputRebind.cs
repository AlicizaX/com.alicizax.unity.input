#if INPUTSYSTEM_SUPPORT
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.Utilities;

namespace AlicizaX.Input
{
    /// <summary>
    /// 运行时按键重绑定：选出要改的绑定、交互式监听新按键、暂存改动并处理撞键，确认后统一生效并写入绑定覆盖文件。
    /// <para>
    /// 所有修改都先暂存：<see cref="Prepare(in InputBindingRef, string, in RebindRequest)"/>、<see cref="PrepareReset"/>、
    /// <see cref="PrepareResetAll"/> 和交互式 <see cref="Begin(InputAction, in RebindRequest)"/> 只记录改动，
    /// <see cref="GetPath"/> 和撞键查询已经能看到暂存值；<see cref="ApplyPrepared"/> 让改动生效并保存，<see cref="DiscardPrepared"/> 放弃。
    /// 设置界面据此实现“编辑 → 保存 / 不保存离开”。
    /// </para>
    /// “默认路径”指接管资产时的绑定：资产里配置的路径，加上接管前已经应用的绑定覆盖（例如启动代码设置的平台键位）；
    /// 重置回到这里，<see cref="Shutdown"/> 时资产也恢复成这样。
    /// 动作资产由 <see cref="InputReader"/> 唯一持有；已生效的绑定变化时推进 <see cref="InputBindingVersion"/>，通知各解析缓存。
    /// 查询方法稳态不产生分配。
    /// </summary>
    public sealed class InputRebind
    {
        private const string DefaultBindingFileName = "input_bindings.json";
        private const string CorruptFileSuffix = ".corrupt";
        private const string TempFileSuffix = ".tmp";

        private readonly InputReader _reader;
        private readonly InputBindingVersion _bindingVersion;
        private readonly List<PendingChange> _pending = new List<PendingChange>(8);
        private readonly List<InputBindingRef> _conflictBuffer = new List<InputBindingRef>(4);
        private readonly Dictionary<InputBindingRef, string> _entryPaths = new Dictionary<InputBindingRef, string>();
        private readonly Action<InputActionRebindingExtensions.RebindingOperation, string> _applyBinding;
        private readonly Action<InputActionRebindingExtensions.RebindingOperation> _completed;
        private readonly Action<InputActionRebindingExtensions.RebindingOperation> _canceled;
        private readonly Action<InputEventPtr, InputDevice> _maskHeldControl;

        private string _bindingFilePath;
        private string _entryBindingsJson;
        private bool _unsaved;
        private InputControl _heldControl;

        private InputActionRebindingExtensions.RebindingOperation _operation;
        private InputBindingRef _rebindTarget;
        private bool _restoreAction;
        private RebindConflictPolicy _rebindPolicy;
        private RebindConflictScope _rebindScope;
        private string _capturedPath;

        internal InputRebind(InputReader reader, InputBindingVersion bindingVersion, string bindingFilePath)
        {
            _reader = reader;
            _bindingVersion = bindingVersion;
            _bindingFilePath = bindingFilePath;
            _applyBinding = HandleApplyBinding;
            _completed = HandleCompleted;
            _canceled = HandleCanceled;
            _maskHeldControl = MaskHeldControl;
        }

        /// <summary>交互式重绑定开始监听后触发，参数是正在修改的绑定。</summary>
        public event Action<InputBindingRef> OnRebindStarted;

        /// <summary>交互式重绑定结束后触发：捕获到输入（已按撞键策略暂存或被拒绝），或被取消、超时。</summary>
        public event Action<RebindResult> OnRebindEnded;

        /// <summary>暂存的改动发生变化：暂存、放弃、应用或导入。</summary>
        public event Action OnPendingChanged;

        /// <summary>已生效的绑定发生变化：应用、导入或读取存档。</summary>
        public event Action OnBindingsChanged;

        /// <summary>是否持有输入动作资产。</summary>
        public bool IsInitialized => Asset != null;

        /// <summary>是否有交互式重绑定正在监听输入。</summary>
        public bool IsRebinding => _operation != null;

        /// <summary>是否有尚未生效的暂存改动。</summary>
        public bool HasPendingChanges => _pending.Count > 0;

        /// <summary>绑定覆盖文件是否已存在（含上次保存中断时留下的完整临时文件）。</summary>
        public bool HasSavedBindings => File.Exists(BindingFilePath) || File.Exists(BindingFilePath + TempFileSuffix);

        /// <summary>
        /// 绑定覆盖 JSON 的路径。编辑器使用工程 Library 目录（不进版本库、不触发导入），运行时使用 Application.persistentDataPath。
        /// </summary>
        public string BindingFilePath =>
            _bindingFilePath ??= Path.Combine(GetDefaultBindingDirectory(), DefaultBindingFileName);

        private InputActionAsset Asset => _reader.Actions;

        internal void Initialize()
        {
            InputActionAsset asset = Asset;
            _entryBindingsJson = asset != null ? asset.SaveBindingOverridesAsJson() : null;
            CaptureEntryPaths(asset);
            LoadBindings();
        }

        /// <summary>取消监听、丢弃暂存改动，并把资产恢复到接管前的绑定覆盖，避免玩家绑定残留在共享资产上。</summary>
        internal void Shutdown()
        {
            OnRebindStarted = null;
            OnRebindEnded = null;
            OnPendingChanged = null;
            OnBindingsChanged = null;
            FinishRebinding(restoreAction: false);
            ReleaseHeldControl();
            if (Asset != null && _entryBindingsJson != null)
                Asset.LoadBindingOverridesFromJson(_entryBindingsJson);
            _pending.Clear();
            _conflictBuffer.Clear();
            _entryPaths.Clear();
            _entryBindingsJson = null;
            _bindingFilePath = null;
            _unsaved = false;
        }

        // 记下接管前已有的绑定覆盖作为重置目标：读档会清掉它们，之后资产本身不再记得。
        private void CaptureEntryPaths(InputActionAsset asset)
        {
            _entryPaths.Clear();
            if (asset == null) return;

            ReadOnlyArray<InputActionMap> maps = asset.actionMaps;
            for (int m = 0; m < maps.Count; m++)
            {
                ReadOnlyArray<InputAction> actions = maps[m].actions;
                for (int a = 0; a < actions.Count; a++)
                {
                    ReadOnlyArray<InputBinding> bindings = actions[a].bindings;
                    for (int i = 0; i < bindings.Count; i++)
                    {
                        string overridePath = bindings[i].overridePath;
                        if (overridePath != null && !bindings[i].isComposite)
                            _entryPaths[new InputBindingRef(actions[a], i)] = overridePath;
                    }
                }
            }
        }

        #region 查询

        /// <summary>按请求选出动作上要修改的绑定（设备、组合部分、第几条），选择规则见 <see cref="RebindRequest"/>。</summary>
        public bool TryResolve(InputAction action, in RebindRequest request, out InputBindingRef binding)
        {
            int index = InputBindingResolver.SelectForRebind(
                action,
                request.CompositePartName,
                request.BindingGroup,
                request.ControlPaths,
                request.Slot);
            binding = index >= 0 ? new InputBindingRef(action, index) : default;
            return index >= 0;
        }

        /// <summary>绑定的当前路径：有暂存改动时是暂存值，否则是已生效路径。空串表示未绑定。</summary>
        public string GetPath(in InputBindingRef binding)
        {
            ThrowIfInvalid(binding);
            return GetPathUnchecked(binding.Action, binding.Index);
        }

        /// <summary>绑定是否有暂存改动。</summary>
        public bool IsPending(in InputBindingRef binding)
        {
            ThrowIfInvalid(binding);
            return FindPending(binding.Action, binding.Index) >= 0;
        }

        /// <summary>
        /// 重置会回到的默认路径：接管资产前已有绑定覆盖时是覆盖路径，否则是资产里配置的路径（<see cref="InputBindingRef.DefaultPath"/>）。
        /// </summary>
        public string GetDefaultPath(in InputBindingRef binding)
        {
            ThrowIfInvalid(binding);
            return GetDefaultPathUnchecked(binding);
        }

        /// <summary>绑定的当前路径（含暂存改动）是否不同于 <see cref="GetDefaultPath"/>。</summary>
        public bool IsModified(in InputBindingRef binding)
        {
            ThrowIfInvalid(binding);
            return !PathEquals(GetPathUnchecked(binding.Action, binding.Index), GetDefaultPathUnchecked(binding));
        }

        /// <summary>
        /// 查找作用域内与 <paramref name="path"/> 撞键的其他绑定（撞键规则见 <see cref="RebindConflictPolicy"/>），
        /// 先清空再写入 <paramref name="results"/>，返回数量。空路径表示未绑定，不与任何绑定撞键。
        /// </summary>
        public int FindConflicts(
            in InputBindingRef binding,
            string path,
            RebindConflictScope scope,
            List<InputBindingRef> results)
        {
            ThrowIfInvalid(binding);
            if (results == null) throw new ArgumentNullException(nameof(results));
            results.Clear();
            return CollectConflicts(binding, path, scope, results, firstOnly: false);
        }

        /// <summary>作用域内是否有其他绑定与 <paramref name="path"/> 撞键。</summary>
        public bool HasConflict(
            in InputBindingRef binding,
            string path,
            RebindConflictScope scope = RebindConflictScope.ActionMap)
        {
            ThrowIfInvalid(binding);
            return CollectConflicts(binding, path, scope, null, firstOnly: true) > 0;
        }

        #endregion

        #region 暂存与应用

        /// <summary>
        /// 按请求里的撞键策略和范围暂存一条绑定的新路径，见 <see cref="Prepare(in InputBindingRef, string, RebindConflictPolicy, RebindConflictScope)"/>。
        /// 非空路径必须属于请求的设备（<see cref="RebindRequest.ControlPaths"/>；请求没有设备前缀时不检查），
        /// 防止把手柄键写进键鼠绑定，或撞键互换时把一台设备的路径换给另一台设备的绑定。
        /// </summary>
        /// <exception cref="ArgumentException"><paramref name="path"/> 不属于请求的设备。</exception>
        public RebindResult Prepare(in InputBindingRef binding, string path, in RebindRequest request)
        {
            ThrowIfInvalid(binding);
            if (path == null) throw new ArgumentNullException(nameof(path));
            if (path.Length > 0 && !MatchesAnyPrefix(path, request.ControlPaths))
                throw new ArgumentException("Path '" + path + "' does not belong to the devices of the rebind request.", nameof(path));
            return Prepare(binding, path, request.ConflictPolicy, request.ConflictScope);
        }

        /// <summary>
        /// 暂存一条绑定的新路径，空串表示清空该绑定；不检查路径属于哪台设备。撞键时按 <paramref name="policy"/> 处理：
        /// Swap 让撞键的绑定换成原路径（只是父子控件部分重叠的无法互换，改为清空），Unbind 清空它们，Reject 不暂存任何改动，
        /// Allow 保留重复。新路径与当前路径相同时不产生改动。
        /// </summary>
        public RebindResult Prepare(
            in InputBindingRef binding,
            string path,
            RebindConflictPolicy policy,
            RebindConflictScope scope = RebindConflictScope.ActionMap)
        {
            ThrowIfInvalid(binding);
            if (path == null) throw new ArgumentNullException(nameof(path));

            string previous = GetPathUnchecked(binding.Action, binding.Index);
            if (PathEquals(path, previous))
                return new RebindResult(RebindStatus.Prepared, binding, path, previous, null);

            InputBindingRef[] conflicts = null;
            if (CollectConflicts(binding, path, scope, _conflictBuffer, firstOnly: false) > 0)
            {
                conflicts = _conflictBuffer.ToArray();
                _conflictBuffer.Clear();
            }

            if (conflicts != null && policy == RebindConflictPolicy.Reject)
                return new RebindResult(RebindStatus.Rejected, binding, path, previous, conflicts);

            Stage(binding, path);
            if (conflicts != null && policy != RebindConflictPolicy.Allow)
            {
                for (int i = 0; i < conflicts.Length; i++)
                {
                    InputBindingRef conflict = conflicts[i];
                    bool swap = policy == RebindConflictPolicy.Swap &&
                                InputPathOverlap.Compare(GetPathUnchecked(conflict.Action, conflict.Index), path) == InputPathOverlap.Relation.Same;
                    Stage(conflict, swap ? previous : string.Empty);
                }
            }

            OnPendingChanged?.Invoke();
            return new RebindResult(RebindStatus.Prepared, binding, path, previous, conflicts);
        }

        /// <summary>把一条绑定暂存回 <see cref="GetDefaultPath"/>，撞键按请求的策略处理。</summary>
        public RebindResult PrepareReset(in InputBindingRef binding, in RebindRequest request)
        {
            ThrowIfInvalid(binding);
            return Prepare(binding, GetDefaultPathUnchecked(binding), request.ConflictPolicy, request.ConflictScope);
        }

        /// <summary>把资产里所有绑定暂存回 <see cref="GetDefaultPath"/>，替换已有的暂存改动。</summary>
        public void PrepareResetAll()
        {
            InputActionAsset asset = Asset;
            if (asset == null) return;

            bool changed = _pending.Count > 0;
            _pending.Clear();
            ReadOnlyArray<InputActionMap> maps = asset.actionMaps;
            for (int m = 0; m < maps.Count; m++)
            {
                ReadOnlyArray<InputAction> actions = maps[m].actions;
                for (int a = 0; a < actions.Count; a++)
                {
                    InputAction action = actions[a];
                    ReadOnlyArray<InputBinding> bindings = action.bindings;
                    for (int i = 0; i < bindings.Count; i++)
                    {
                        if (bindings[i].isComposite) continue;
                        var binding = new InputBindingRef(action, i);
                        string defaultPath = GetDefaultPathUnchecked(binding);
                        if (!PathEquals(binding.EffectivePath, defaultPath))
                            _pending.Add(new PendingChange(binding, defaultPath));
                    }
                }
            }

            if (changed || _pending.Count > 0)
                OnPendingChanged?.Invoke();
        }

        /// <summary>
        /// 让暂存改动生效；<paramref name="save"/> 为 true 时写入绑定覆盖文件，之前以 save: false 生效、尚未写入的改动一并写入。
        /// 写文件失败时撤回这次应用、保留暂存改动并返回 false，保证内存与磁盘一致。
        /// 没有暂存改动时只补写尚未写入的改动，没有需要写的就直接返回 true。
        /// </summary>
        public bool ApplyPrepared(bool save = true)
        {
            InputActionAsset asset = Asset;
            if (_pending.Count == 0)
                return !save || !_unsaved || asset == null || TryWriteBindings();

            string rollback = save && asset != null ? asset.SaveBindingOverridesAsJson() : null;
            for (int i = 0; i < _pending.Count; i++)
            {
                PendingChange change = _pending[i];
                InputAction action = change.Binding.Action;
                int index = change.Binding.Index;
                if (PathEquals(change.Path, action.bindings[index].path))
                    action.RemoveBindingOverride(index);
                else
                    action.ApplyBindingOverride(index, change.Path);
            }

            if (rollback != null && !TryWriteBindings())
            {
                asset.LoadBindingOverridesFromJson(rollback);
                return false;
            }

            if (!save) _unsaved = true;
            _pending.Clear();
            _bindingVersion.Bump();
            OnBindingsChanged?.Invoke();
            OnPendingChanged?.Invoke();
            return true;
        }

        /// <summary>丢弃全部暂存改动。</summary>
        public void DiscardPrepared()
        {
            if (_pending.Count == 0) return;
            _pending.Clear();
            OnPendingChanged?.Invoke();
        }

        /// <summary>把已生效的绑定覆盖导出为 Input System JSON（不含暂存改动）。</summary>
        public string ExportBindingsJson()
        {
            return Asset != null ? Asset.SaveBindingOverridesAsJson() : string.Empty;
        }

        /// <summary>
        /// 用 Input System JSON 替换已生效的绑定覆盖，并丢弃暂存改动；<paramref name="save"/> 为 true 时写入文件。
        /// JSON 无法解析或写文件失败时撤回导入、记录日志并返回 false。
        /// </summary>
        public bool ImportBindingsJson(string json, bool save = true)
        {
            InputActionAsset asset = Asset;
            if (asset == null || string.IsNullOrEmpty(json)) return false;

            // Input System 先清掉现有覆盖再解析 JSON，解析失败时只能靠快照恢复。
            string rollback = asset.SaveBindingOverridesAsJson();
            try
            {
                asset.LoadBindingOverridesFromJson(json);
            }
            catch (Exception exception)
            {
                asset.LoadBindingOverridesFromJson(rollback);
                Log.Warning("[UXInput.Rebind] Ignored invalid binding JSON: " + exception.Message);
                return false;
            }

            if (save && !TryWriteBindings())
            {
                asset.LoadBindingOverridesFromJson(rollback);
                return false;
            }

            if (!save) _unsaved = true;

            bool hadPending = _pending.Count > 0;
            _pending.Clear();
            _bindingVersion.Bump();
            OnBindingsChanged?.Invoke();
            if (hadPending) OnPendingChanged?.Invoke();
            return true;
        }

        #endregion

        #region 交互式重绑定

        /// <summary>按请求选出绑定并开始交互式重绑定；动作上没有匹配的绑定时记警告并返回 false。</summary>
        public bool Begin(InputAction action, in RebindRequest request)
        {
            if (action == null) return false;
            if (!TryResolve(action, request, out InputBindingRef binding))
            {
                Log.Warning("[UXInput.Rebind] No binding on action '" + action.name + "' matches the rebind request.");
                return false;
            }

            return Begin(binding, request);
        }

        /// <summary>
        /// 为指定绑定开始交互式重绑定，请求里的选择字段（分组、设备前缀、组合部分、槽位）不再参与。
        /// 先取消正在进行的重绑定；监听期间禁用该动作，并吞掉被当作候选的输入事件，避免这次按键同时触发界面确认等其他动作。
        /// 开始时已按住的键要松开后再按才会被捕获；捕获到的键松开前对所有动作都视为未按下，不会顺带触发界面确认，
        /// 也不会被紧接着开始的下一次重绑定再次捕获。捕获后按请求的撞键策略暂存，结果通过 <see cref="OnRebindEnded"/> 通知。
        /// </summary>
        /// <returns>开始监听时返回 true；取消上一次重绑定的回调里又开始了新的重绑定时返回 false。</returns>
        public bool Begin(in InputBindingRef binding, in RebindRequest request)
        {
            ThrowIfInvalid(binding);
            Cancel();
            // 取消上一次时的回调可能已经开始了下一次重绑定。
            if (_operation != null) return false;

            InputAction action = binding.Action;
            _rebindTarget = binding;
            _rebindPolicy = request.ConflictPolicy;
            _rebindScope = request.ConflictScope;
            _restoreAction = action.enabled;
            if (_restoreAction) action.Disable();

            try
            {
                // 取消键总是用请求的值覆盖：Input System 会给非 Button 动作默认加上 Esc 取消，请求为空时也要清掉。
                _operation = action.PerformInteractiveRebinding(binding.Index)
                    .WithMatchingEventsBeingSuppressed()
                    .WithCancelingThrough(request.CancelPath)
                    .OnMatchWaitForAnother(request.WaitDelay)
                    .OnApplyBinding(_applyBinding)
                    .OnComplete(_completed)
                    .OnCancel(_canceled);
                if (request.Timeout > 0f)
                    _operation.WithTimeout(request.Timeout);

                IReadOnlyList<string> controlPaths = request.ControlPaths;
                for (int i = 0; i < controlPaths.Count; i++)
                    _operation.WithControlsHavingToMatchPath(controlPaths[i]);

                IReadOnlyList<string> excludedControls = request.ExcludedControls;
                for (int i = 0; i < excludedControls.Count; i++)
                    _operation.WithControlsExcluding(excludedControls[i]);

                _operation.Start();
            }
            catch
            {
                FinishRebinding(restoreAction: true);
                throw;
            }

            OnRebindStarted?.Invoke(binding);
            return true;
        }

        /// <summary>取消正在进行的交互式重绑定。</summary>
        public void Cancel()
        {
            _operation?.Cancel();
        }

        private void HandleApplyBinding(InputActionRebindingExtensions.RebindingOperation operation, string path)
        {
            if (ReferenceEquals(operation, _operation)) _capturedPath = path;
        }

        // 先结束操作、恢复动作并挡住仍按着的键，再暂存和通知：回调里可以立即开始下一次重绑定。
        private void HandleCompleted(InputActionRebindingExtensions.RebindingOperation operation)
        {
            if (!ReferenceEquals(operation, _operation)) return;
            InputBindingRef target = _rebindTarget;
            string path = _capturedPath ?? string.Empty;
            RebindConflictPolicy policy = _rebindPolicy;
            RebindConflictScope scope = _rebindScope;
            InputControl captured = operation.selectedControl;
            FinishRebinding(restoreAction: true);
            GuardHeldControl(captured);

            RebindResult result = Prepare(target, path, policy, scope);
            OnRebindEnded?.Invoke(result);
        }

        private void HandleCanceled(InputActionRebindingExtensions.RebindingOperation operation)
        {
            if (!ReferenceEquals(operation, _operation)) return;
            InputBindingRef target = _rebindTarget;
            FinishRebinding(restoreAction: true);

            string current = GetPathUnchecked(target.Action, target.Index);
            OnRebindEnded?.Invoke(new RebindResult(RebindStatus.Cancelled, target, string.Empty, current, null));
        }

        private void FinishRebinding(bool restoreAction)
        {
            InputActionRebindingExtensions.RebindingOperation operation = _operation;
            InputAction action = _rebindTarget.Action;
            bool enableAction = restoreAction && _restoreAction;
            _operation = null;
            _rebindTarget = default;
            _restoreAction = false;
            _capturedPath = null;
            operation?.Dispose();

            if (enableAction && action != null)
                action.Enable();
        }

        // 捕获时的按键事件被吞掉了。Input System 1.20 之前被吞掉的事件不写入设备状态，设备里它从未按下；
        // 不挡住的话，下一个仍带着它的事件（手柄每次轮询都会发）会让它在设备上“刚按下”，触发界面确认等动作。挡到它松开为止。
        // 1.20 起（含 Unity 7 内置的 7.x）被吞掉的事件照样写入设备状态、只是不通知动作，没有这个问题，再挡反而造出一次假松开。
        // 两种行为都按设备状态判断，不按版本号：设备已经知道它按着就直接放行。
        // 先于下一次重绑定注册：事件回调按注册顺序执行，下一次重绑定看到的也是未按下。
        private void GuardHeldControl(InputControl control)
        {
            ReleaseHeldControl();
            if (control?.device == null || !(control is InputControl<float> || control is InputControl<Vector2>)) return;

            _heldControl = control;
            InputSystem.onEvent += _maskHeldControl;
        }

        private void ReleaseHeldControl()
        {
            if (_heldControl == null) return;
            _heldControl = null;
            InputSystem.onEvent -= _maskHeldControl;
        }

        // 只把事件里这个控件的值改成未按下，不标记事件已处理：同一事件里的其他控件照常生效。
        private void MaskHeldControl(InputEventPtr eventPtr, InputDevice device)
        {
            InputControl control = _heldControl;
            if (control == null || !ReferenceEquals(device, control.device)) return;
            if (!eventPtr.IsA<StateEvent>() && !eventPtr.IsA<DeltaStateEvent>()) return;

            float pressPoint = control is ButtonControl button
                ? button.pressPointOrDefault
                : InputSystem.settings.defaultButtonPressPoint;
            if (control is InputControl<float> axis)
            {
                // 设备状态里已经按着：捕获事件写入了状态（1.20+），不会再出现“刚按下”。
                if (Mathf.Abs(axis.ReadValue()) < pressPoint)
                {
                    if (!axis.ReadValueFromEvent(eventPtr, out float value)) return;
                    if (Mathf.Abs(value) >= pressPoint)
                    {
                        axis.WriteValueIntoEvent(0f, eventPtr);
                        return;
                    }
                }
            }
            else
            {
                var vector = (InputControl<Vector2>)control;
                float threshold = pressPoint * pressPoint;
                if (vector.ReadValue().sqrMagnitude < threshold)
                {
                    if (!vector.ReadValueFromEvent(eventPtr, out Vector2 value)) return;
                    if (value.sqrMagnitude >= threshold)
                    {
                        vector.WriteValueIntoEvent(Vector2.zero, eventPtr);
                        return;
                    }
                }
            }

            ReleaseHeldControl();
        }

        #endregion

        #region 暂存表与撞键

        private readonly struct PendingChange
        {
            public readonly InputBindingRef Binding;
            public readonly string Path;

            public PendingChange(in InputBindingRef binding, string path)
            {
                Binding = binding;
                Path = path;
            }
        }

        /// <summary>写入暂存表；与已生效路径相同时移除该条，使“改回原样”不算未保存改动。</summary>
        private void Stage(in InputBindingRef binding, string path)
        {
            int index = FindPending(binding.Action, binding.Index);
            if (PathEquals(path, binding.EffectivePath))
            {
                if (index >= 0) _pending.RemoveAt(index);
            }
            else if (index >= 0)
            {
                _pending[index] = new PendingChange(binding, path);
            }
            else
            {
                _pending.Add(new PendingChange(binding, path));
            }
        }

        private string GetPathUnchecked(InputAction action, int bindingIndex)
        {
            int pending = FindPending(action, bindingIndex);
            return pending >= 0 ? _pending[pending].Path : action.bindings[bindingIndex].effectivePath ?? string.Empty;
        }

        // 暂存表通常只有几条，线性查找比字典更快且不需要额外键类型。
        private int FindPending(InputAction action, int bindingIndex)
        {
            for (int i = 0; i < _pending.Count; i++)
            {
                InputBindingRef binding = _pending[i].Binding;
                if (ReferenceEquals(binding.Action, action) && binding.Index == bindingIndex) return i;
            }

            return -1;
        }

        private int CollectConflicts(
            in InputBindingRef binding,
            string path,
            RebindConflictScope scope,
            List<InputBindingRef> results,
            bool firstOnly)
        {
            if (string.IsNullOrEmpty(path)) return 0;

            InputActionAsset asset = Asset;
            if (scope == RebindConflictScope.Asset && asset != null)
            {
                int count = 0;
                ReadOnlyArray<InputActionMap> maps = asset.actionMaps;
                for (int i = 0; i < maps.Count; i++)
                {
                    count += CollectConflictsInMap(maps[i], binding, path, results, firstOnly);
                    if (firstOnly && count > 0) return count;
                }

                return count;
            }

            InputActionMap map = binding.Action.actionMap;
            return map != null
                ? CollectConflictsInMap(map, binding, path, results, firstOnly)
                : CollectConflictsInAction(binding.Action, binding, path, results, firstOnly);
        }

        private int CollectConflictsInMap(
            InputActionMap map,
            in InputBindingRef binding,
            string path,
            List<InputBindingRef> results,
            bool firstOnly)
        {
            int count = 0;
            ReadOnlyArray<InputAction> actions = map.actions;
            for (int i = 0; i < actions.Count; i++)
            {
                count += CollectConflictsInAction(actions[i], binding, path, results, firstOnly);
                if (firstOnly && count > 0) return count;
            }

            return count;
        }

        private int CollectConflictsInAction(
            InputAction action,
            in InputBindingRef binding,
            string path,
            List<InputBindingRef> results,
            bool firstOnly)
        {
            int count = 0;
            ReadOnlyArray<InputBinding> bindings = action.bindings;
            bool sameAction = ReferenceEquals(action, binding.Action);
            for (int i = 0; i < bindings.Count; i++)
            {
                if ((sameAction && i == binding.Index) || bindings[i].isComposite) continue;
                if (!InputPathOverlap.Overlaps(GetPathUnchecked(action, i), path)) continue;

                results?.Add(new InputBindingRef(action, i));
                count++;
                if (firstOnly) return count;
            }

            return count;
        }

        private string GetDefaultPathUnchecked(in InputBindingRef binding)
        {
            return _entryPaths.Count > 0 && _entryPaths.TryGetValue(binding, out string entryPath)
                ? entryPath
                : binding.DefaultPath;
        }

        private static bool MatchesAnyPrefix(string path, IReadOnlyList<string> prefixes)
        {
            if (prefixes.Count == 0) return true;
            for (int i = 0; i < prefixes.Count; i++)
            {
                if (InputPathOverlap.MatchesPrefix(path, prefixes[i])) return true;
            }

            return false;
        }

        private static bool PathEquals(string left, string right)
        {
            return string.Equals(left ?? string.Empty, right ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        }

        private static void ThrowIfInvalid(in InputBindingRef binding)
        {
            if (binding.Action == null)
                throw new ArgumentException("The binding reference has no action.", nameof(binding));
            if ((uint)binding.Index >= (uint)binding.Action.bindings.Count)
                throw new ArgumentOutOfRangeException(nameof(binding), binding.Index, "Binding index is out of range for action '" + binding.Action.name + "'.");
            if (binding.Action.bindings[binding.Index].isComposite)
                throw new ArgumentException("Composite binding '" + binding.Action.name + "[" + binding.Index + "]' cannot be rebound; rebind its parts instead.", nameof(binding));
        }

        #endregion

        #region 存档

        /// <summary>
        /// 先写临时文件再替换目标文件。替换中途崩溃时临时文件是完整的，读档会用它恢复。
        /// 任何失败都只记录错误并返回 false，由调用方撤回内存里的改动。
        /// </summary>
        private bool TryWriteBindings()
        {
            string path = BindingFilePath;
            string tempPath = path + TempFileSuffix;
            try
            {
                string directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory))
                    Directory.CreateDirectory(directory);

                File.WriteAllText(tempPath, Asset.SaveBindingOverridesAsJson());
                if (File.Exists(path))
                    File.Delete(path);
                File.Move(tempPath, path);
                _unsaved = false;
                return true;
            }
            catch (Exception exception)
            {
                Log.Error("[UXInput.Rebind] Failed to save binding overrides to '" + path + "': " + exception.Message);
                return false;
            }
        }

        /// <summary>
        /// 读取绑定覆盖文件；目标文件不在但临时文件在时说明上次保存在替换途中中断，改读临时文件。
        /// 文件内容损坏时恢复入口绑定、把文件改名为 .corrupt 留作排查，然后继续启动：输入层不因玩家存档而整体失效。
        /// 文件暂时读不到（被占用、无权限）时只记警告并保留文件，本次以入口绑定启动。
        /// </summary>
        private void LoadBindings()
        {
            InputActionAsset asset = Asset;
            if (asset == null) return;

            string path = BindingFilePath;
            string source = File.Exists(path) ? path : path + TempFileSuffix;
            if (!File.Exists(source)) return;

            string json;
            try
            {
                json = File.ReadAllText(source);
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                Log.Warning("[UXInput.Rebind] Could not read binding file '" + source + "': " + exception.Message);
                return;
            }

            if (string.IsNullOrWhiteSpace(json)) return;
            try
            {
                asset.LoadBindingOverridesFromJson(json);
            }
            catch (Exception exception)
            {
                asset.LoadBindingOverridesFromJson(_entryBindingsJson);
                QuarantineCorruptFile(source, path + CorruptFileSuffix);
                Log.Warning("[UXInput.Rebind] Ignored unreadable binding file '" + source + "': " + exception.Message);
                return;
            }

            _bindingVersion.Bump();
            OnBindingsChanged?.Invoke();
        }

        private static void QuarantineCorruptFile(string path, string corruptPath)
        {
            try
            {
                if (File.Exists(corruptPath))
                    File.Delete(corruptPath);
                File.Move(path, corruptPath);
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                Log.Warning("[UXInput.Rebind] Failed to move corrupt binding file aside: " + exception.Message);
            }
        }

        private static string GetDefaultBindingDirectory()
        {
#if UNITY_EDITOR
            return Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? string.Empty, "Library", "AlicizaXInput");
#else
            return Application.persistentDataPath;
#endif
        }

        #endregion
    }
}
#endif
