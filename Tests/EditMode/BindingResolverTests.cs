#if INPUTSYSTEM_SUPPORT
using NUnit.Framework;
using UnityEngine.InputSystem;

namespace AlicizaX.Input.Tests
{
    [TestFixture]
    public sealed class BindingResolverTests : InputDeviceTestBase
    {
        private InputAction _fire;
        private InputAction _move;

        protected override void ConfigureAsset(InputActionAsset asset)
        {
            InputActionMap map = asset.AddActionMap("Bindings");
            _fire = map.AddAction("Fire", InputActionType.Button);
            _fire.AddBinding("<Keyboard>/f", groups: "KeyboardMouse");
            _fire.AddBinding("<Gamepad>/rightTrigger", groups: "Gamepad;Xbox");

            _move = asset.FindAction("Gameplay/Move");
            asset.Enable();
        }

        [Test]
        public void ExplicitGroupDecidesForGroupedBindings()
        {
            Assert.That(Select(_fire, InputWatch.InputType.KeyboardMouse, "KeyboardMouse"), Is.EqualTo(0));
            Assert.That(Select(_fire, InputWatch.InputType.Gamepad, "Gamepad"), Is.EqualTo(1));
            Assert.That(Select(_fire, InputWatch.InputType.Gamepad, "Xbox"), Is.EqualTo(1), "multi-token groups must match a single token");
            Assert.That(
                Select(_fire, InputWatch.InputType.Gamepad, "UnmatchedGroup"),
                Is.EqualTo(-1),
                "an explicit group must not select an unrelated binding");
        }

        [Test]
        public void AutomaticGroupUsesConventionalNamesWithoutControlSchemes()
        {
            Assert.That(SelectDefault(_fire, InputWatch.InputType.KeyboardMouse), Is.EqualTo(0));
            Assert.That(SelectDefault(_fire, InputWatch.InputType.Gamepad), Is.EqualTo(1));
            Assert.That(SelectDefault(_fire, InputWatch.InputType.Touch), Is.EqualTo(-1));
        }

        [Test]
        public void EmptyGroupSelectsByDevicePathOnly()
        {
            Assert.That(Select(_fire, InputWatch.InputType.Gamepad, string.Empty, "<Gamepad>"), Is.EqualTo(1));
            Assert.That(Select(_fire, InputWatch.InputType.KeyboardMouse, string.Empty, "<Keyboard>"), Is.EqualTo(0));
            Assert.That(Select(_fire, InputWatch.InputType.Touch, string.Empty, "<Touchscreen>"), Is.EqualTo(-1));
        }

        [Test]
        public void UngroupedBindingsMatchByLayoutAwarePath()
        {
            InputAction jump = Action("Jump");
            Assert.That(SelectDefault(jump, InputWatch.InputType.KeyboardMouse), Is.Zero);
            Assert.That(SelectDefault(jump, InputWatch.InputType.Gamepad), Is.EqualTo(-1));
        }

        [Test]
        public void CompositePartSelectionReturnsNamedPart()
        {
            int up = InputBindingResolver.Select(_move, "Up", InputBindingSet.For(InputWatch.InputType.KeyboardMouse), 0);
            Assert.That(up, Is.GreaterThanOrEqualTo(0));
            Assert.That(_move.bindings[up].name, Is.EqualTo("Up"));

            int down = InputBindingResolver.Select(_move, "down", InputBindingSet.For(InputWatch.InputType.KeyboardMouse), 0);
            Assert.That(_move.bindings[down].name, Is.EqualTo("Down"));
            Assert.That(SelectDefault(_move, InputWatch.InputType.KeyboardMouse), Is.EqualTo(-1), "parts are not plain bindings");
        }

        [Test]
        public void CompositePartBindingIndexResolvesNamedPart()
        {
            AddKeyboard();

            Assert.That(InputBindingResolver.FindCompositePartBindingIndex(_move, "Up"), Is.EqualTo(1));
            Assert.That(InputBindingResolver.FindCompositePartBindingIndex(_move, "Missing"), Is.EqualTo(-1));
            Assert.That(InputBindingResolver.FindCompositePartBindingIndex(null, "Up"), Is.EqualTo(-1));
        }

        private static int SelectDefault(InputAction action, InputWatch.InputType type) =>
            InputBindingResolver.Select(action, null, InputBindingSet.For(type), 0);

        private static int Select(InputAction action, InputWatch.InputType type, string group, params string[] paths) =>
            InputBindingResolver.Select(action, null, new InputBindingSet(type, group, paths), 0);
    }

    /// <summary>
    /// 资产声明了控制方案时，自动分组按方案归属：方案的设备类型由它要求的设备路径决定，混合设备的方案不算任何一类。
    /// </summary>
    [TestFixture]
    public sealed class ControlSchemeBindingTests : InputDeviceTestBase
    {
        private InputActionAsset _asset;
        private InputAction _jab;

        protected override void ConfigureAsset(InputActionAsset asset)
        {
            _asset = asset;
            asset.AddControlScheme("Keyboard&Mouse").WithRequiredDevice("<Keyboard>").WithOptionalDevice("<Mouse>");
            asset.AddControlScheme("PlayStation").WithRequiredDevice("<DualShockGamepad>");
            asset.AddControlScheme("Xbox").WithRequiredDevice("<XInputController>");
            asset.AddControlScheme("Mixed").WithRequiredDevice("<Keyboard>").WithRequiredDevice("<Gamepad>");
            asset.AddControlScheme("Joystick").WithRequiredDevice("<Joystick>");
            asset.AddControlScheme("Pad+Stick").WithRequiredDevice("<Gamepad>").WithOptionalDevice("<Joystick>");

            InputActionMap map = asset.AddActionMap("Schemes");
            _jab = map.AddAction("Jab", InputActionType.Button);
            _jab.AddBinding("<Keyboard>/j", groups: "Keyboard&Mouse");     // 0
            _jab.AddBinding("<Gamepad>/buttonWest", groups: "PlayStation"); // 1
            _jab.AddBinding("<Gamepad>/buttonNorth", groups: "Xbox");       // 2
            _jab.AddBinding("<Gamepad>/buttonEast", groups: "Mixed");       // 3
            _jab.AddBinding("<Keyboard>/k", groups: "Mixed");               // 4
            _jab.AddBinding("<Gamepad>/start", groups: "Gamepad");          // 5：有手柄方案时约定名不再生效
            _jab.AddBinding("<Joystick>/trigger", groups: "Joystick");      // 6：摇杆方案不算手柄方案
            _jab.AddBinding("<Gamepad>/select", groups: "Pad+Stick");       // 7
            asset.Enable();
        }

        [Test]
        public void SchemesAreClassifiedByTheirRequiredDevices()
        {
            Assert.That(Classify("Keyboard&Mouse"), Is.EqualTo(InputWatch.InputType.KeyboardMouse));
            Assert.That(Classify("PlayStation"), Is.EqualTo(InputWatch.InputType.Gamepad));
            Assert.That(Classify("Xbox"), Is.EqualTo(InputWatch.InputType.Gamepad));
            Assert.That(Classify("Mixed"), Is.EqualTo(InputWatch.InputType.Unknown));
            Assert.That(Classify("Joystick"), Is.EqualTo(InputWatch.InputType.Unknown), "the gamepad listener only accepts <Gamepad> controls");
            Assert.That(Classify("Pad+Stick"), Is.EqualTo(InputWatch.InputType.Gamepad), "unclassified devices do not make a scheme mixed");
        }

        [Test]
        public void AutomaticGroupFollowsTheAssetsSchemes()
        {
            InputBindingSet keys = InputBindingSet.For(InputWatch.InputType.KeyboardMouse);
            InputBindingSet pads = InputBindingSet.For(InputWatch.InputType.Gamepad);

            Assert.That(InputBindingResolver.Select(_jab, null, keys, 0), Is.EqualTo(0));
            Assert.That(InputBindingResolver.Select(_jab, null, keys, 1), Is.EqualTo(-1), "a mixed scheme belongs to no device type");
            Assert.That(InputBindingResolver.Select(_jab, null, pads, 0), Is.EqualTo(1));
            Assert.That(InputBindingResolver.Select(_jab, null, pads, 1), Is.EqualTo(2));
            Assert.That(InputBindingResolver.Select(_jab, null, pads, 2), Is.EqualTo(7), "schemes replace the conventional group name");
            Assert.That(InputBindingResolver.Select(_jab, null, pads, 3), Is.EqualTo(-1), "joystick-scheme bindings are not gamepad bindings");
        }

        [Test]
        public void RebindAndGlyphShareSchemeOwnership()
        {
            Assert.That(UXInput.Rebind.TryResolve(_jab, RebindRequest.Gamepad, out InputBindingRef pad), Is.True);
            Assert.That(pad.Index, Is.EqualTo(1));
            Assert.That(UXInput.Glyph.Resolve(_jab, null, InputWatch.InputProfile.Xbox).BindingIndex, Is.EqualTo(1));

            Assert.That(UXInput.Rebind.TryResolve(_jab, RebindRequest.Gamepad.WithBindingGroup("Xbox"), out InputBindingRef xbox), Is.True);
            Assert.That(xbox.Index, Is.EqualTo(2), "an explicit group picks that scheme's binding");
            Assert.That(UXInput.Rebind.TryResolve(_jab, RebindRequest.Gamepad.WithBindingGroup("Gamepad"), out InputBindingRef named), Is.True);
            Assert.That(named.Index, Is.EqualTo(5));
        }

        private InputWatch.InputType Classify(string schemeName)
        {
            foreach (InputControlScheme scheme in _asset.controlSchemes)
            {
                if (scheme.name == schemeName)
                {
                    return InputBindingSet.ClassifyScheme(scheme);
                }
            }

            Assert.Fail("missing scheme " + schemeName);
            return InputWatch.InputType.Unknown;
        }
    }
}
#endif
