#if INPUTSYSTEM_SUPPORT
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace AlicizaX.Input
{
    public sealed class InputWatch
    {
        private const float AxisActivationThreshold = 0.5f;
        private const float StickActivationThreshold = 0.25f;
        private const float DefaultMouseDeltaThreshold = 4f;
        private const string DefaultKeyboardMouseName = "Keyboard&Mouse";
        private const string DefaultTouchName = "Touchscreen";
        private const string DefaultGamepadName = "Gamepad";
        private const int InputTypeCount = 4;
        private const int MaxRefreshPasses = 4;

        private static readonly InputContext DefaultGamepadContext =
            new InputContext(InputType.Gamepad, InputProfile.GenericGamepad, -1, DefaultGamepadName);

        private InputAction _anyInputAction;
        private readonly Dictionary<InputDevice, InputContext> _contexts = new Dictionary<InputDevice, InputContext>(8);
        private readonly InputContext _defaultContext;
        // 按 InputType 下标保存每类设备最近一次的上下文。
        private readonly InputContext[] _latest = new InputContext[InputTypeCount];
        // 按优先级从高到低排好；增删时整体替换，遍历中途增删不影响正在进行的识别。
        private ResolverEntry[] _resolvers = Array.Empty<ResolverEntry>();
        private InputDevice _currentDevice;
        private float _mouseTravel;
        private float _mouseDeltaThreshold = DefaultMouseDeltaThreshold;
        private int _resolveDepth;
        private bool _refreshing;
        private bool _refreshPending;

        internal InputWatch()
        {
            _defaultContext = IsMobilePlatform() ? InputContext.Touch() : InputContext.KeyboardMouse();
            Current = _defaultContext;
        }

        public InputContext Current { get; private set; }

        public InputType CurrentInputType => Current.InputType;
        public InputProfile CurrentInputProfile => Current.InputProfile;
        public string CurrentProfileId => InputProfileCatalog.GetId(Current.InputProfile);

        /// <summary>
        /// 鼠标累计位移达到该像素数才算一次有效活动，避免手柄游玩中鼠标轻微抖动把输入类型切回键鼠。
        /// </summary>
        public float MouseDeltaThreshold
        {
            get => _mouseDeltaThreshold;
            set => _mouseDeltaThreshold = Mathf.Max(0f, value);
        }
        public bool IsNavigationInput => Current.InputType == InputType.Gamepad;
        public bool IsTouchInput => Current.InputType == InputType.Touch;
        public bool IsKeyboardMouseInput => Current.InputType == InputType.KeyboardMouse;

        public event Action<InputContext> OnContextChanged;
        public event Action<InputContext> OnInputActivity;
        public event Action<InputType> OnInputTypeChanged;
        public event Action<InputProfile> OnInputProfileChanged;

        /// <summary>
        /// 某类设备最近的上下文（<see cref="GetLatest"/> 的结果）变化时触发，参数是新的上下文。
        /// 按设备类型分栏的界面（例如键位设置的键鼠栏和手柄栏）订阅它：切回已用过的设备不会触发，换了手柄或识别结果变了才触发。
        /// </summary>
        public event Action<InputContext> OnLatestChanged;

        /// <summary>
        /// 是否运行在 Steam Deck 上，决定内置规则把认不出的手柄当成 Steam Deck。默认读环境变量 SteamDeck，测试可以改写。
        /// </summary>
        internal bool IsSteamDeckEnvironment { get; set; } = InputProfileRules.IsSteamDeckEnvironment;

        internal void Initialize()
        {
            CreateAnyInputAction();
            _anyInputAction.Enable();
            InputSystem.onDeviceChange += OnDeviceChange;
            SetCurrentContext(ResolveInitialContext(), null, true);
            FlushPendingRefresh();
        }

        internal void Shutdown()
        {
            InputSystem.onDeviceChange -= OnDeviceChange;
            if (_anyInputAction != null)
            {
                _anyInputAction.performed -= OnAnyInputPerformed;
                _anyInputAction.Disable();
                _anyInputAction.Dispose();
                _anyInputAction = null;
            }
            _contexts.Clear();
            Array.Clear(_latest, 0, _latest.Length);
            _resolvers = Array.Empty<ResolverEntry>();
            _refreshPending = false;
            _currentDevice = null;
            _mouseTravel = 0f;
            Current = _defaultContext;
            OnContextChanged = null;
            OnInputActivity = null;
            OnInputTypeChanged = null;
            OnInputProfileChanged = null;
            OnLatestChanged = null;
        }

        /// <summary>
        /// 获取设备的输入上下文。已加入输入系统的设备按设备缓存，Profile 适配器每台设备只问一次；
        /// 未加入的设备每次现算、不缓存。缓存命中后不分配。
        /// </summary>
        public InputContext BuildContext(InputDevice device)
        {
            if (device == null)
            {
                return _defaultContext;
            }

            InputContext context = device.added ? ResolveContext(device) : BuildContextCore(device);
            if (!_refreshPending)
            {
                return context;
            }

            // 识别途中有适配器要求重新识别：做完后按新结果返回。
            FlushPendingRefresh();
            return device.added ? ResolveContext(device) : context;
        }

        /// <summary>
        /// 某类设备最近的上下文：当前设备是这一类时就是 <see cref="Current"/>，否则是这一类最后用过的设备，
        /// 从没用过时是这一类的默认上下文（手柄为 <see cref="InputProfile.GenericGamepad"/>）。
        /// 设备拔掉后仍保留它的上下文，界面不会因为断线闪回通用图标。<see cref="InputType.Unknown"/> 返回 default。
        /// </summary>
        public InputContext GetLatest(InputType inputType)
        {
            int index = (int)inputType;
            if (index > 0 && index < _latest.Length && _latest[index].IsValid)
            {
                return _latest[index];
            }

            switch (inputType)
            {
                case InputType.KeyboardMouse:
                    return InputContext.KeyboardMouse();
                case InputType.Touch:
                    return InputContext.Touch();
                case InputType.Gamepad:
                    return DefaultGamepadContext;
                default:
                    return default;
            }
        }

        /// <summary>
        /// 注册手柄 Profile 适配器，<paramref name="priority"/> 越大越先问，同优先级按注册顺序。
        /// 同一实例再次注册只更新优先级。注册后立即重新识别。
        /// </summary>
        public void AddProfileResolver(IInputProfileResolver resolver, int priority = 0)
        {
            if (resolver == null)
            {
                throw new ArgumentNullException(nameof(resolver));
            }

            ResolverEntry[] current = _resolvers;
            int existing = IndexOfResolver(current, resolver);
            var next = new ResolverEntry[existing >= 0 ? current.Length : current.Length + 1];
            var entry = new ResolverEntry(resolver, priority);
            int write = 0;
            bool inserted = false;
            for (int i = 0; i < current.Length; i++)
            {
                if (i == existing)
                {
                    continue;
                }

                if (!inserted && current[i].Priority < priority)
                {
                    next[write++] = entry;
                    inserted = true;
                }

                next[write++] = current[i];
            }

            if (!inserted)
            {
                next[write] = entry;
            }

            _resolvers = next;
            RefreshProfiles();
        }

        /// <summary>
        /// 移除手柄 Profile 适配器。移除后立即重新识别；没注册过时返回 false。
        /// </summary>
        public bool RemoveProfileResolver(IInputProfileResolver resolver)
        {
            ResolverEntry[] current = _resolvers;
            int index = IndexOfResolver(current, resolver);
            if (index < 0)
            {
                return false;
            }

            var next = new ResolverEntry[current.Length - 1];
            Array.Copy(current, 0, next, 0, index);
            Array.Copy(current, index + 1, next, index, next.Length - index);
            _resolvers = next;
            RefreshProfiles();
            return true;
        }

        /// <summary>
        /// 丢弃所有设备的识别结果并重新识别当前和最近的手柄，结果变化时照常触发上下文、Profile 和 <see cref="OnLatestChanged"/> 事件。
        /// 平台映射变化（例如 Steam Input 槽位变化）时由适配器调用。适配器识别途中调用会推迟到这次识别结束后。
        /// </summary>
        public void RefreshProfiles()
        {
            if (_resolveDepth > 0 || _refreshing)
            {
                _refreshPending = true;
                return;
            }

            _refreshing = true;
            try
            {
                int pass = 0;
                do
                {
                    _refreshPending = false;
                    RefreshProfilesCore();
                }
                while (_refreshPending && ++pass < MaxRefreshPasses);
            }
            finally
            {
                _refreshing = false;
            }

            if (_refreshPending)
            {
                _refreshPending = false;
                Debug.LogWarning("InputWatch: profile resolvers kept requesting RefreshProfiles; stopped after "
                                 + MaxRefreshPasses + " passes.");
            }
        }

        /// <summary>
        /// 获取设备上下文，首次访问后按设备缓存。设备变化时仅使该设备的缓存失效。
        /// </summary>
        internal InputContext ResolveContext(InputDevice device)
        {
            if (device == null)
            {
                return _defaultContext;
            }

            if (ReferenceEquals(device, _currentDevice)) return Current;
            if (_contexts.TryGetValue(device, out InputContext context)) return context;
            context = BuildContextCore(device);
            _contexts[device] = context;
            return context;
        }

        private InputContext BuildContextCore(InputDevice device)
        {
            InputType inputType = ResolveInputType(device);
            if (inputType == InputType.KeyboardMouse)
            {
                return InputContext.KeyboardMouse(device);
            }

            if (inputType == InputType.Touch)
            {
                return InputContext.Touch(device);
            }

            return new InputContext(
                inputType,
                inputType == InputType.Gamepad ? ResolveGamepadProfile(device) : InputProfile.Unknown,
                device.deviceId,
                GetDeviceName(device));
        }

        /// <summary>
        /// 按优先级问适配器，都不确定时用内置规则。
        /// </summary>
        private InputProfile ResolveGamepadProfile(InputDevice device)
        {
            ResolverEntry[] resolvers = _resolvers;
            _resolveDepth++;
            try
            {
                for (int i = 0; i < resolvers.Length; i++)
                {
                    if (TryAskResolver(resolvers[i].Resolver, device, out InputProfile profile))
                    {
                        return profile;
                    }
                }

                return InputProfileRules.Resolve(device, IsSteamDeckEnvironment);
            }
            finally
            {
                _resolveDepth--;
            }
        }

        private static bool TryAskResolver(IInputProfileResolver resolver, InputDevice device, out InputProfile profile)
        {
            try
            {
                if (!resolver.TryResolve(device, out profile))
                {
                    return false;
                }
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                profile = InputProfile.Unknown;
                return false;
            }

            if (InputProfileCatalog.GetInputType(profile) == InputType.Gamepad)
            {
                return true;
            }

            Debug.LogWarning(string.Concat(
                resolver.GetType().Name, " resolved ", device.name, " to non-gamepad profile ", profile.ToString(), "; ignored."));
            return false;
        }

        /// <summary>
        /// 只有手柄的识别结果依赖适配器：清空缓存后重新识别最近的手柄，它若是当前设备就一并更新当前上下文。
        /// 其他手柄下次有输入时再识别。
        /// </summary>
        private void RefreshProfilesCore()
        {
            _contexts.Clear();
            InputContext latestPad = _latest[(int)InputType.Gamepad];
            InputDevice device = latestPad.IsValid ? InputSystem.GetDeviceById(latestPad.DeviceId) : null;
            if (device == null)
            {
                return;
            }

            InputContext rebuilt = BuildContextCore(device);
            _contexts[device] = rebuilt;
            if (Current.InputType == InputType.Gamepad && Current.DeviceId == latestPad.DeviceId)
            {
                SetCurrentContext(rebuilt, device);
            }
            else if (StoreLatest(rebuilt))
            {
                OnLatestChanged?.Invoke(rebuilt);
            }
        }

        private void FlushPendingRefresh()
        {
            if (_refreshPending)
            {
                RefreshProfiles();
            }
        }

        private static int IndexOfResolver(ResolverEntry[] resolvers, IInputProfileResolver resolver)
        {
            for (int i = 0; i < resolvers.Length; i++)
            {
                if (ReferenceEquals(resolvers[i].Resolver, resolver))
                {
                    return i;
                }
            }

            return -1;
        }

        private void CreateAnyInputAction()
        {
            _anyInputAction = new InputAction("UXInput.Watch.AnyInput", InputActionType.PassThrough);
            _anyInputAction.AddBinding("<Keyboard>/anyKey");
            _anyInputAction.AddBinding("<Mouse>/delta");
            _anyInputAction.AddBinding("<Mouse>/scroll");
            _anyInputAction.AddBinding("<Mouse>/leftButton");
            _anyInputAction.AddBinding("<Mouse>/rightButton");
            _anyInputAction.AddBinding("<Mouse>/middleButton");
            _anyInputAction.AddBinding("<Touchscreen>/primaryTouch/press");
            _anyInputAction.AddBinding("<Touchscreen>/primaryTouch/delta");
            _anyInputAction.AddBinding("<Pen>/tip");
            _anyInputAction.AddBinding("<Gamepad>/buttonSouth");
            _anyInputAction.AddBinding("<Gamepad>/buttonNorth");
            _anyInputAction.AddBinding("<Gamepad>/buttonEast");
            _anyInputAction.AddBinding("<Gamepad>/buttonWest");
            _anyInputAction.AddBinding("<Gamepad>/startButton");
            _anyInputAction.AddBinding("<Gamepad>/selectButton");
            _anyInputAction.AddBinding("<Gamepad>/leftShoulder");
            _anyInputAction.AddBinding("<Gamepad>/rightShoulder");
            _anyInputAction.AddBinding("<Gamepad>/leftTrigger");
            _anyInputAction.AddBinding("<Gamepad>/rightTrigger");
            _anyInputAction.AddBinding("<Gamepad>/leftStick");
            _anyInputAction.AddBinding("<Gamepad>/rightStick");
            _anyInputAction.AddBinding("<Gamepad>/dpad");
            _anyInputAction.AddBinding("<Joystick>/trigger");
            _anyInputAction.AddBinding("<Joystick>/stick");
            _anyInputAction.performed += OnAnyInputPerformed;
        }

        private void OnAnyInputPerformed(InputAction.CallbackContext context)
        {
            InputControl control = context.control;
            if (!IsMeaningfulControl(control))
            {
                return;
            }

            InputDevice device = control.device;
            if (ReferenceEquals(device, _currentDevice))
                _mouseTravel = 0f; // 当前设备仍在使用，丢弃此前累计的鼠标抖动
            else
                SetCurrentContext(ResolveContext(device), device);
            OnInputActivity?.Invoke(Current);
            FlushPendingRefresh();
        }

        private void OnDeviceChange(InputDevice device, InputDeviceChange change)
        {
            if (device == null)
            {
                return;
            }

            _contexts.Remove(device);
            if (ReferenceEquals(device, _currentDevice)) _currentDevice = null;

            switch (change)
            {
                case InputDeviceChange.Added:
                case InputDeviceChange.Reconnected:
                    if (ShouldPromoteAddedDevice(device))
                    {
                        SetCurrentContext(ResolveContext(device), device);
                    }

                    break;
                case InputDeviceChange.Removed:
                case InputDeviceChange.Disconnected:
                    if (device.deviceId == Current.DeviceId)
                    {
                        SetCurrentContext(ResolveInitialContext());
                    }

                    break;
            }

            FlushPendingRefresh();
        }

        private void SetCurrentContext(InputContext context, InputDevice device = null, bool forceEmit = false)
        {
            _currentDevice = device;
            _mouseTravel = 0f;
            InputContext previousContext = Current;
            if (!forceEmit && previousContext.Equals(context))
            {
                return;
            }

            // 先更新全部状态再发事件，监听者在任一事件里读到的 Current 和 GetLatest 都已是新值。
            Current = context;
            bool latestChanged = StoreLatest(context);
            OnContextChanged?.Invoke(context);

            if (forceEmit || previousContext.InputType != context.InputType)
            {
                OnInputTypeChanged?.Invoke(context.InputType);
            }

            if (forceEmit || previousContext.InputProfile != context.InputProfile)
            {
                OnInputProfileChanged?.Invoke(context.InputProfile);
            }

            if (latestChanged)
            {
                OnLatestChanged?.Invoke(context);
            }
        }

        private bool StoreLatest(in InputContext context)
        {
            int index = (int)context.InputType;
            if (index <= 0 || index >= _latest.Length || _latest[index].Equals(context))
            {
                return false;
            }

            _latest[index] = context;
            return true;
        }

        private InputContext ResolveInitialContext()
        {
            if (TryFindPreferredDevice(out InputDevice device))
            {
                return ResolveContext(device);
            }

            if (_defaultContext.InputType == InputType.Touch)
            {
                if (Touchscreen.current != null && Touchscreen.current.added)
                {
                    return ResolveContext(Touchscreen.current);
                }

                return _defaultContext;
            }

            if (Keyboard.current != null && Keyboard.current.added)
            {
                return ResolveContext(Keyboard.current);
            }

            if (Mouse.current != null && Mouse.current.added)
            {
                return ResolveContext(Mouse.current);
            }

            if (Touchscreen.current != null && Touchscreen.current.added)
            {
                return ResolveContext(Touchscreen.current);
            }

            return _defaultContext;
        }

        private bool TryFindPreferredDevice(out InputDevice device)
        {
            var devices = InputSystem.devices;
            for (int i = 0; i < devices.Count; i++)
            {
                InputDevice candidate = devices[i];
                if (IsGamepadLike(candidate))
                {
                    device = candidate;
                    return true;
                }
            }

            device = null;
            return false;
        }

        private bool ShouldPromoteAddedDevice(InputDevice device)
        {
            if (ResolveInputType(device) == InputType.Unknown)
            {
                return false;
            }

            if (Current.InputType == InputType.Unknown)
            {
                return true;
            }

            return IsGamepadLike(device) &&
                   (Current.InputType == InputType.KeyboardMouse || Current.InputType == InputType.Touch);
        }

        private InputType ResolveInputType(InputDevice device)
        {
            if (device is Keyboard || device is Mouse)
            {
                return InputType.KeyboardMouse;
            }

            if (device is Touchscreen || device is Pen)
            {
                return InputType.Touch;
            }

            if (IsGamepadLike(device))
            {
                return InputType.Gamepad;
            }

            return InputType.Unknown;
        }

        private bool IsMeaningfulControl(InputControl control)
        {
            if (control == null)
            {
                return false;
            }

            InputDevice device = control.device;
            if (device == null)
            {
                return false;
            }

            if (control.synthetic && !(device is Keyboard keyboard && control == keyboard.anyKey))
            {
                return false;
            }

            switch (control)
            {
                case ButtonControl button:
                    return button.IsPressed();
                case Vector2Control vector2 when device is Mouse mouse && vector2 == mouse.delta:
                    return IsMeaningfulMouseDelta(vector2);
                case Vector2Control vector2:
                    return vector2.ReadValue().sqrMagnitude >= StickActivationThreshold * StickActivationThreshold;
                case AxisControl axis:
                    return Mathf.Abs(axis.ReadValue()) >= AxisActivationThreshold;
                default:
                    return !control.noisy;
            }
        }

        /// <summary>
        /// 当前设备已经是该鼠标时每次移动都算活动；从其他设备切过来需要累计位移超过阈值。
        /// </summary>
        private bool IsMeaningfulMouseDelta(Vector2Control delta)
        {
            if (ReferenceEquals(delta.device, _currentDevice)) return true;
            _mouseTravel += delta.ReadValue().magnitude;
            return _mouseTravel >= _mouseDeltaThreshold;
        }

        private bool IsGamepadLike(InputDevice device)
        {
            if (device is Gamepad || device is Joystick)
            {
                return true;
            }

            string layout = device.layout;
            if (string.IsNullOrWhiteSpace(layout)
                || InputStringUtility.ContainsIgnoreCase(layout, "Mouse")
                || InputStringUtility.ContainsIgnoreCase(layout, "Touch")
                || InputStringUtility.ContainsIgnoreCase(layout, "Pen"))
            {
                return false;
            }

            return InputStringUtility.ContainsIgnoreCase(layout, "Gamepad")
                   || InputStringUtility.ContainsIgnoreCase(layout, "Controller")
                   || InputStringUtility.ContainsIgnoreCase(layout, "JoyCon")
                   || InputStringUtility.ContainsIgnoreCase(layout, "DualShock")
                   || InputStringUtility.ContainsIgnoreCase(layout, "DualSense");
        }

        private string GetDeviceName(InputDevice device)
        {
            return !string.IsNullOrWhiteSpace(device.displayName) ? device.displayName : device.name;
        }

        private bool IsMobilePlatform()
        {
#if UNITY_ANDROID || UNITY_IOS
            return true;
#else
            return Application.isMobilePlatform;
#endif
        }

        private readonly struct ResolverEntry
        {
            internal readonly IInputProfileResolver Resolver;
            internal readonly int Priority;

            internal ResolverEntry(IInputProfileResolver resolver, int priority)
            {
                Resolver = resolver;
                Priority = priority;
            }
        }

        public enum InputType : byte
        {
            Unknown = 0,
            Touch = 1,
            KeyboardMouse = 2,
            Gamepad = 3
        }

        public enum InputProfile : byte
        {
            Unknown = 0,
            Touch = 1,
            KeyboardMouse = 2,
            GenericGamepad = 3,
            Xbox = 4,
            PlayStation = 5,
            Switch = 6,
            SteamDeck = 7,
            SteamController = 8
        }

        /// <summary>
        /// 当前输入上下文。设备连接期间由 <see cref="InputWatch"/> 缓存，事件只传引用与稳定字符串。
        /// </summary>
        public readonly struct InputContext : IEquatable<InputContext>
        {
            public readonly InputType InputType;
            public readonly InputProfile InputProfile;
            public readonly int DeviceId;
            public readonly string DeviceName;

            public bool IsValid => InputType != InputType.Unknown;

            public InputContext(
                InputType inputType,
                InputProfile inputProfile,
                int deviceId,
                string deviceName)
            {
                InputType = inputType;
                InputProfile = inputProfile;
                DeviceId = deviceId;
                DeviceName = deviceName ?? string.Empty;
            }

            public static InputContext KeyboardMouse(InputDevice device = null)
            {
                string deviceName = device == null || string.IsNullOrWhiteSpace(device.displayName)
                    ? DefaultKeyboardMouseName
                    : device.displayName;

                return new InputContext(
                    InputType.KeyboardMouse,
                    InputProfile.KeyboardMouse,
                    device != null ? device.deviceId : -1,
                    deviceName);
            }

            public static InputContext Touch(InputDevice device = null)
            {
                string deviceName = device == null || string.IsNullOrWhiteSpace(device.displayName)
                    ? DefaultTouchName
                    : device.displayName;

                return new InputContext(
                    InputType.Touch,
                    InputProfile.Touch,
                    device != null ? device.deviceId : -1,
                    deviceName);
            }

            public bool Equals(InputContext other)
            {
                return InputType == other.InputType
                       && InputProfile == other.InputProfile
                       && DeviceId == other.DeviceId
                       && string.Equals(DeviceName, other.DeviceName, StringComparison.Ordinal);
            }

            public override bool Equals(object obj)
            {
                return obj is InputContext other && Equals(other);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    int hash = (int)InputType;
                    hash = (hash * 397) ^ (int)InputProfile;
                    hash = (hash * 397) ^ DeviceId;
                    hash = (hash * 397) ^ (DeviceName != null ? DeviceName.GetHashCode() : 0);
                    return hash;
                }
            }
        }
    }
}
#endif
