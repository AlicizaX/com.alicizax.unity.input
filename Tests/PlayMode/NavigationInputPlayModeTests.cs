using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using AlicizaX.UI.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.UI;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace AlicizaX.Input.Tests
{
    public sealed class NavigationInputPlayModeTests : InputTestFixture
    {
        private sealed class TestHolder : UIHolderObjectBase { }
        private sealed class ClickCounter : MonoBehaviour, IPointerClickHandler
        {
            public int Count { get; private set; }
            public void OnPointerClick(PointerEventData eventData) => Count++;
        }
        private readonly List<GameObject> _roots = new();
        private readonly List<InputActionReference> _references = new();
        private EventSystem _previousEventSystem;
        private EventSystem _eventSystem;
        private InputActionAsset _actions;
        private Gamepad _gamepad;
        private Mouse _mouse;
        private Keyboard _keyboard;

        public override void Setup()
        {
            Assert.That(UXInput.Navigation, Is.Null);
            base.Setup();
            InputSystem.settings.updateMode = InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
            _gamepad = InputSystem.AddDevice<Gamepad>();
            _mouse = InputSystem.AddDevice<Mouse>();
            _keyboard = InputSystem.AddDevice<Keyboard>();
            _previousEventSystem = EventSystem.current;

            var root = new GameObject("navigation-input-events");
            _roots.Add(root);
            root.SetActive(false);
            _eventSystem = root.AddComponent<EventSystem>();
            var module = root.AddComponent<InputSystemUIInputModule>();
            _actions = ScriptableObject.CreateInstance<InputActionAsset>();
            var map = _actions.AddActionMap("UI");
            var move = map.AddAction("Navigate", InputActionType.PassThrough, "<Gamepad>/dpad");
            move.AddBinding("<Gamepad>/leftStick");
            move.AddCompositeBinding("2DVector")
                .With("Up", "<Keyboard>/upArrow")
                .With("Down", "<Keyboard>/downArrow")
                .With("Left", "<Keyboard>/leftArrow")
                .With("Right", "<Keyboard>/rightArrow");
            var submit = map.AddAction("Submit", InputActionType.Button, "<Gamepad>/buttonSouth");
            submit.AddBinding("<Keyboard>/enter");
            var point = map.AddAction("Point", InputActionType.PassThrough, "<Mouse>/position");
            var click = map.AddAction("Click", InputActionType.PassThrough, "<Mouse>/leftButton");
            module.actionsAsset = _actions;
            module.move = Reference(move);
            module.submit = Reference(submit);
            module.point = Reference(point);
            module.leftClick = Reference(click);
            module.moveRepeatDelay = 100;
            root.SetActive(true);
            EventSystem.current = _eventSystem;
            UXInput.Initialize(_actions, null);
        }

        public override void TearDown()
        {
            try
            {
                UXInput.Shutdown();
                InputTestViews.UnbindAll();
                for (int i = _roots.Count - 1; i >= 0; i--)
                    if (_roots[i] != null) Object.DestroyImmediate(_roots[i]);
                _roots.Clear();
                foreach (var reference in _references) Object.DestroyImmediate(reference);
                _references.Clear();
                if (_actions != null) Object.DestroyImmediate(_actions);
                if (_previousEventSystem != null) EventSystem.current = _previousEventSystem;
                Assert.That(UXInput.Navigation, Is.Null);
            }
            finally { base.TearDown(); }
        }

        private InputActionReference Reference(InputAction action)
        {
            var reference = InputActionReference.Create(action);
            _references.Add(reference);
            return reference;
        }

        private NavigationScope CreateScope(int order, bool remember, out Button first, out Button second,
            UIHolderObjectBase holder = null)
        {
            var root = new GameObject("navigation-input-scope", typeof(RectTransform), typeof(Canvas));
            _roots.Add(root);
            root.SetActive(false);
            if (holder != null) root.transform.SetParent(holder.transform, false);
            else holder = InputTestViews.Bind(root).GetHolder();
            root.layer = UIComponent.UIShowLayer;
            root.GetComponent<Canvas>().sortingOrder = order;
            var scope = root.AddComponent<NavigationScope>();
            Set(scope, "_holder", holder);
            first = CreateButton(root, "first");
            second = CreateButton(root, "second");
            first.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnRight = second };
            second.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnLeft = first };
            Set(scope, "_bakedSelectables", new Selectable[] { first, second });
            Set(scope, "_defaultSelectable", first);
            Set(scope, "_rememberLastSelection", remember);
            root.SetActive(true);
            return scope;
        }

        private static Button CreateButton(GameObject parent, string name)
        {
            var root = new GameObject(name, typeof(RectTransform), typeof(Button));
            root.transform.SetParent(parent.transform, false);
            return root.GetComponent<Button>();
        }

        private static void Set(object target, string field, object value) =>
            target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(target, value);

        private IEnumerator MoveToSecond(Selectable second)
        {
            yield return null;
            InputSystem.QueueStateEvent(_gamepad, new GamepadState().WithButton(GamepadButton.DpadRight));
            yield return null;
            InputSystem.QueueStateEvent(_gamepad, new GamepadState());
            yield return null;
            Assert.That(_eventSystem.currentSelectedGameObject, Is.SameAs(second.gameObject));
        }

        [UnityTest]
        public IEnumerator WidgetSwitchAndReopenUseDefaultWithoutRemember() => WidgetSwitchAndReopen(false);

        [UnityTest]
        public IEnumerator WidgetSwitchAndReopenRestoreWithRemember() => WidgetSwitchAndReopen(true);

        private IEnumerator WidgetSwitchAndReopen(bool remember)
        {
            var windowRoot = new GameObject("logical-window", typeof(RectTransform), typeof(Canvas), typeof(TestHolder));
            _roots.Add(windowRoot);
            UIBase window = InputTestViews.Bind(windowRoot.GetComponent<TestHolder>());
            UIBase a = Widget(window, UIState.Opened);
            UIBase b = Widget(window, UIState.Closed);
            CreateScope(0, remember, out _, out var aSecond, a.GetHolder());
            CreateScope(0, remember, out var bFirst, out var bSecond, b.GetHolder());
            yield return MoveToSecond(aSecond);

            InputTestViews.SetState(a, UIState.Closing);
            InputTestViews.Raise(a.GetHolder(), nameof(UIHolderObjectBase.OnCloseEvent));
            InputTestViews.SetState(b, UIState.Opening);
            InputTestViews.Raise(b.GetHolder(), nameof(UIHolderObjectBase.OnShowEvent));
            yield return null;
            Assert.That(a.GetHolder().gameObject.activeInHierarchy, Is.True);
            Assert.That(b.GetHolder().gameObject.activeInHierarchy, Is.True);
            Assert.That(_eventSystem.currentSelectedGameObject, Is.SameAs(bFirst.gameObject));
            yield return MoveToSecond(bSecond);

            InputTestViews.SetState(b, UIState.Closing);
            InputTestViews.Raise(b.GetHolder(), nameof(UIHolderObjectBase.OnCloseEvent));
            Assert.That(_eventSystem.currentSelectedGameObject, Is.Null);
            InputTestViews.SetState(b, UIState.Opening);
            InputTestViews.Raise(b.GetHolder(), nameof(UIHolderObjectBase.OnShowEvent));
            yield return null;
            Assert.That(_eventSystem.currentSelectedGameObject, Is.SameAs((remember ? bSecond : bFirst).gameObject));

            InputTestViews.SetState(window, UIState.Closing);
            InputTestViews.Raise(window.GetHolder(), nameof(UIHolderObjectBase.OnCloseEvent));
            yield return null;
            Assert.That(_eventSystem.currentSelectedGameObject, Is.Null);
        }

        private UIBase Widget(UIBase parent, UIState state)
        {
            var root = new GameObject("logical-widget", typeof(RectTransform), typeof(CanvasGroup), typeof(TestHolder));
            root.transform.SetParent(parent.GetHolder().transform, false);
            return InputTestViews.Bind(root.GetComponent<TestHolder>(), parent, state);
        }

        [UnityTest]
        public IEnumerator MouseMotionPreservesSelectionWithoutRemember()
        {
            CreateScope(0, false, out _, out var second);
            yield return MoveToSecond(second);
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = new Vector2(100, 100), delta = Vector2.right * 20 });
            yield return null;
            Assert.That(UXInput.Watch.CurrentInputType, Is.EqualTo(InputWatch.InputType.KeyboardMouse));
            Assert.That(_eventSystem.currentSelectedGameObject, Is.SameAs(second.gameObject));
            InputSystem.QueueStateEvent(_gamepad, new GamepadState().WithButton(GamepadButton.North));
            yield return null;
            Assert.That(_eventSystem.currentSelectedGameObject, Is.SameAs(second.gameObject));
        }

        [UnityTest]
        public IEnumerator BackgroundClickRestoresRecentSelectionWithoutRemember() => BackgroundClick(false);

        [UnityTest]
        public IEnumerator BackgroundClickRestoresRecentSelectionWithRemember() => BackgroundClick(true);

        private IEnumerator BackgroundClick(bool remember)
        {
            CreateScope(0, remember, out _, out var second);
            yield return MoveToSecond(second);
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = new Vector2(100, 100) }.WithButton(MouseButton.Left));
            yield return null;
            Assert.That(_eventSystem.currentSelectedGameObject, Is.Null);
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = new Vector2(100, 100) });
            yield return null;
            InputSystem.QueueStateEvent(_gamepad, new GamepadState().WithButton(GamepadButton.North));
            yield return null;
            Assert.That(_eventSystem.currentSelectedGameObject, Is.SameAs(second.gameObject));
        }

        [UnityTest]
        public IEnumerator InteractableChangesRestoreFocusWithoutExplicitNotification()
        {
            CreateScope(0, false, out var first, out var second);
            yield return MoveToSecond(second);
            second.interactable = false;
            yield return null;
            Assert.That(_eventSystem.currentSelectedGameObject, Is.SameAs(first.gameObject));
            first.interactable = false;
            yield return null;
            Assert.That(_eventSystem.currentSelectedGameObject, Is.Null);
            second.interactable = true;
            yield return null;
            Assert.That(_eventSystem.currentSelectedGameObject, Is.SameAs(second.gameObject));
        }

        [UnityTest]
        public IEnumerator ReopenWaitsForChildrenBeforeRestoringRememberedSelection() => Reopen(true);

        [UnityTest]
        public IEnumerator ReopenUsesDefaultWhenRememberIsDisabled() => Reopen(false);

        private IEnumerator Reopen(bool remember)
        {
            var scope = CreateScope(0, remember, out var first, out var second);
            yield return MoveToSecond(second);
            scope.gameObject.SetActive(false);
            yield return null;
            Assert.That(_eventSystem.currentSelectedGameObject, Is.Null);
            scope.gameObject.SetActive(true);
            yield return null;
            Assert.That(_eventSystem.currentSelectedGameObject,
                Is.SameAs((remember ? second : first).gameObject));
        }

        [UnityTest]
        public IEnumerator KeyboardSubmitCannotReachCoveredOrHiddenScope()
        {
            var lower = CreateScope(0, false, out var first, out _);
            int clicks = 0;
            first.onClick.AddListener(() => clicks++);
            yield return null;
            InputSystem.QueueStateEvent(_mouse, new MouseState { delta = Vector2.right * 20 });
            yield return null;
            var higher = CreateScope(10, false, out _, out _);
            Assert.That(_eventSystem.currentSelectedGameObject, Is.Null);
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(Key.Enter));
            yield return null;
            Assert.That(clicks, Is.Zero);
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState());
            higher.gameObject.SetActive(false);
            yield return null;
            _eventSystem.SetSelectedGameObject(first.gameObject);
            InputTestViews.SetState(lower.Holder, UIState.Closing);
            InputTestViews.Raise(lower.Holder, nameof(UIHolderObjectBase.OnCloseEvent));
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(Key.Enter));
            yield return null;
            Assert.That(_eventSystem.currentSelectedGameObject, Is.Null);
            Assert.That(clicks, Is.Zero);
        }

        [UnityTest]
        public IEnumerator UserSelectionCallbackCanCloseScopeWithoutReentrantSelection()
        {
            CreateScope(0, false, out var fallback, out _);
            var higher = CreateScope(10, false, out _, out var second);
            var trigger = second.gameObject.AddComponent<EventTrigger>();
            var entry = new EventTrigger.Entry { eventID = EventTriggerType.Select };
            entry.callback.AddListener(_ => higher.gameObject.SetActive(false));
            trigger.triggers.Add(entry);
            yield return null;
            InputSystem.QueueStateEvent(_gamepad, new GamepadState().WithButton(GamepadButton.DpadRight));
            yield return null;
            InputSystem.QueueStateEvent(_gamepad, new GamepadState());
            yield return null;
            Assert.That(higher.gameObject.activeSelf, Is.False);
            Assert.That(_eventSystem.currentSelectedGameObject, Is.SameAs(fallback.gameObject));
        }

        [UnityTest]
        public IEnumerator KeyboardNavigationRecoversFocusAfterBackgroundClick()
        {
            CreateScope(0, false, out var first, out var second);
            yield return MoveToSecond(second);

            InputSystem.QueueStateEvent(_mouse, new MouseState { position = new Vector2(100, 100), delta = Vector2.right * 20 }.WithButton(MouseButton.Left));
            yield return null;
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = new Vector2(100, 100) });
            yield return null;
            Assert.That(UXInput.Watch.CurrentInputType, Is.EqualTo(InputWatch.InputType.KeyboardMouse));
            Assert.That(_eventSystem.currentSelectedGameObject, Is.Null);

            // 按右键：恢复最近的 second，同帧 Move 向右无邻接项，停在 second。
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(Key.RightArrow));
            yield return null;
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState());
            yield return null;
            Assert.That(_eventSystem.currentSelectedGameObject, Is.SameAs(second.gameObject));

            // 再次点背景失焦后直接按左键：同帧恢复 second 并顺势向左移到 first。
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = new Vector2(100, 100) }.WithButton(MouseButton.Left));
            yield return null;
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = new Vector2(100, 100) });
            yield return null;
            Assert.That(_eventSystem.currentSelectedGameObject, Is.Null);

            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(Key.LeftArrow));
            yield return null;
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState());
            yield return null;
            Assert.That(_eventSystem.currentSelectedGameObject, Is.SameAs(first.gameObject));
        }

        [UnityTest]
        public IEnumerator KeyboardNavigationRecoversFocusAfterClickingNonNavigableToggle()
        {
            var module = (InputSystemUIInputModule)_eventSystem.GetComponent<InputSystemUIInputModule>();
            module.deselectOnBackgroundClick = false;
            var scope = CreateScope(0, false, out var first, out var second);
            var canvas = scope.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            scope.gameObject.AddComponent<GraphicRaycaster>();

            // 模拟不参与方向导航的辅助控件（如 Navigation.Mode.None 的单选页签或按钮）：
            // 即使关掉 deselectOnBackgroundClick，点击它时 InputSystemUIInputModule 见到 ISelectHandler
            // 仍会把原焦点清成 null，而 Selectable.OnPointerDown 因 Navigation.Mode.None 不会接手焦点。
            var groupObj = new GameObject("tab-group", typeof(RectTransform), typeof(ToggleGroup));
            groupObj.transform.SetParent(scope.transform, false);
            var groupRect = groupObj.GetComponent<RectTransform>();
            groupRect.anchorMin = Vector2.zero;
            groupRect.anchorMax = Vector2.one;
            groupRect.sizeDelta = Vector2.zero;
            var group = groupObj.GetComponent<ToggleGroup>();
            group.allowSwitchOff = false;

            var tabObj = new GameObject("tab-item", typeof(RectTransform), typeof(Image), typeof(Toggle), typeof(ClickCounter));
            tabObj.transform.SetParent(groupObj.transform, false);
            var tabRect = tabObj.GetComponent<RectTransform>();
            tabRect.anchorMin = Vector2.zero;
            tabRect.anchorMax = Vector2.one;
            tabRect.sizeDelta = Vector2.zero;
            var tab = tabObj.GetComponent<Toggle>();
            tab.navigation = new Navigation { mode = Navigation.Mode.None };
            tab.group = group;
            tab.SetIsOnWithoutNotify(true);
            var clicks = tabObj.GetComponent<ClickCounter>();

            var center = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
            yield return null;
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = center, delta = Vector2.right * 20 });
            yield return null;
            _eventSystem.SetSelectedGameObject(first.gameObject);
            yield return null;

            InputSystem.QueueStateEvent(_mouse, new MouseState { position = center }.WithButton(MouseButton.Left));
            yield return null;
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = center });
            yield return null;
            Assert.That(clicks.Count, Is.EqualTo(1), "mouse click must hit the non-navigable toggle");
            Assert.That(tab.isOn, Is.True);
            Assert.That(_eventSystem.currentSelectedGameObject, Is.Null);

            // 紧接着按键盘方向键：自动补回焦点并立刻响应本次移动。
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(Key.RightArrow));
            yield return null;
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState());
            yield return null;
            Assert.That(_eventSystem.currentSelectedGameObject, Is.SameAs(second.gameObject));
        }

        [UnityTest]
        public IEnumerator KeyboardNavigationRespectsGuardsAndUnownedSelection()
        {
            CreateScope(0, false, out var first, out _);
            yield return null;
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = new Vector2(100, 100), delta = Vector2.right * 20 }.WithButton(MouseButton.Left));
            yield return null;
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = new Vector2(100, 100) });
            yield return null;
            Assert.That(_eventSystem.currentSelectedGameObject, Is.Null);

            // 非导航按键与松键都不会补选焦点。
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(Key.Space));
            yield return null;
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState());
            yield return null;
            Assert.That(_eventSystem.currentSelectedGameObject, Is.Null);

            // 禁用 sendNavigationEvents 时，按方向键不补选。
            _eventSystem.sendNavigationEvents = false;
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(Key.RightArrow));
            yield return null;
            Assert.That(_eventSystem.currentSelectedGameObject, Is.Null);
            _eventSystem.sendNavigationEvents = true;
            // 松开方向键时 PassThrough 发出零向量，不应误触发补选。
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState());
            yield return null;
            Assert.That(_eventSystem.currentSelectedGameObject, Is.Null);

            // 顶层存在阻挡型空 Scope 时，按方向键不会穿透选到下层。
            var blockerRoot = new GameObject("empty-blocker", typeof(RectTransform), typeof(Canvas));
            _roots.Add(blockerRoot);
            blockerRoot.SetActive(false);
            blockerRoot.layer = UIComponent.UIShowLayer;
            blockerRoot.GetComponent<Canvas>().sortingOrder = 10;
            var blocker = blockerRoot.AddComponent<NavigationScope>();
            Set(blocker, "_holder", InputTestViews.Bind(blockerRoot).GetHolder());
            Set(blocker, "_blockLowerScopes", true);
            blockerRoot.SetActive(true);
            yield return null;

            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(Key.RightArrow));
            yield return null;
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState());
            yield return null;
            Assert.That(_eventSystem.currentSelectedGameObject, Is.Null);
            blockerRoot.SetActive(false);
            yield return null;

            // 未归属任何 NavigationScope 的自由控件在键鼠下按方向键时，即使同帧触发 Refresh，焦点也不会被强抢。
            var freeCanvas = new GameObject("free-canvas", typeof(RectTransform), typeof(Canvas));
            _roots.Add(freeCanvas);
            var freeButton = CreateButton(freeCanvas, "free-button");
            freeButton.navigation = new Navigation { mode = Navigation.Mode.None };
            _eventSystem.SetSelectedGameObject(freeButton.gameObject);

            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(Key.RightArrow));
            yield return null;
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState());
            yield return null;
            Assert.That(_eventSystem.currentSelectedGameObject, Is.SameAs(freeButton.gameObject));
            Assert.That(first.gameObject, Is.Not.SameAs(_eventSystem.currentSelectedGameObject));
        }

        [UnityTest]
        public IEnumerator GamepadDriftBelowWatchThresholdDoesNotTriggerKeyboardRecovery()
        {
            CreateScope(0, false, out _, out _);
            yield return null;
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = new Vector2(100, 100), delta = Vector2.right * 20 }.WithButton(MouseButton.Left));
            yield return null;
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = new Vector2(100, 100) });
            yield return null;
            Assert.That(UXInput.Watch.CurrentInputType, Is.EqualTo(InputWatch.InputType.KeyboardMouse));
            Assert.That(_eventSystem.currentSelectedGameObject, Is.Null);

            // 摇杆漂移幅值低于 InputWatch 的 0.25 切换阈值，但仍可能触发 Move 动作；不得误当作键盘导航恢复焦点。
            InputSystem.QueueStateEvent(_gamepad, new GamepadState { leftStick = new Vector2(0.15f, 0f) });
            yield return null;
            Assert.That(UXInput.Watch.CurrentInputType, Is.EqualTo(InputWatch.InputType.KeyboardMouse));
            Assert.That(_eventSystem.currentSelectedGameObject, Is.Null);
        }
    }
}
