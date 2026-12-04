#if INPUTSYSTEM_SUPPORT
using NUnit.Framework;
using UnityEngine.InputSystem;

namespace AlicizaX.Input.Tests
{
    [TestFixture]
    public sealed class GlyphBindingSelectionTests : InputDeviceTestBase
    {
        private InputAction _attack;
        private InputAction _stickOnly;

        protected override void ConfigureAsset(InputActionAsset asset)
        {
            InputActionMap map = asset.AddActionMap("Combat");
            _attack = map.AddAction("Attack", InputActionType.Button);
            _attack.AddBinding("<Keyboard>/f", groups: "KeyboardMouse");
            _attack.AddBinding("<Gamepad>/rightTrigger", groups: "Gamepad");

            _stickOnly = map.AddAction("StickOnly", InputActionType.Button);
            _stickOnly.AddBinding("<Joystick>/trigger");
            asset.Enable();
        }

        [Test]
        public void ResolveSelectsTheBindingOfTheProfilesDevice()
        {
            AssertBinding(InputWatch.InputProfile.KeyboardMouse, 0, "<Keyboard>/f");
            AssertBinding(InputWatch.InputProfile.GenericGamepad, 1, "<Gamepad>/rightTrigger");
            AssertBinding(InputWatch.InputProfile.Xbox, 1, "<Gamepad>/rightTrigger");
            AssertBinding(InputWatch.InputProfile.PlayStation, 1, "<Gamepad>/rightTrigger");
            Assert.That(UXInput.Glyph.Resolve(_attack, null, InputWatch.InputProfile.Unknown).BindingIndex, Is.EqualTo(-1));
        }

        [Test]
        public void ResolveIgnoresTheCurrentDevice()
        {
            AddGamepad();
            Assert.That(UXInput.Watch.CurrentInputType, Is.EqualTo(InputWatch.InputType.Gamepad));
            AssertBinding(InputWatch.InputProfile.KeyboardMouse, 0, "<Keyboard>/f");

            SetKeys(Key.A);
            Assert.That(UXInput.Watch.CurrentInputType, Is.EqualTo(InputWatch.InputType.KeyboardMouse));
            AssertBinding(InputWatch.InputProfile.Xbox, 1, "<Gamepad>/rightTrigger");
        }

        [Test]
        public void ActionWithoutABindingForTheDeviceResolvesToNothing()
        {
            InputGlyphInfo info = UXInput.Glyph.Resolve(Action("Jump"), null, InputWatch.InputProfile.Xbox);

            Assert.That(info.BindingIndex, Is.EqualTo(-1), "a keyboard binding must never stand in for a gamepad one");
            Assert.That(info.ControlPath, Is.Empty);
            Assert.That(info.DisplayName, Is.Empty);
        }

        [Test]
        public void JoystickBindingsAreNotGamepadBindings()
        {
            Assert.That(UXInput.Glyph.Resolve(_stickOnly, null, InputWatch.InputProfile.GenericGamepad).BindingIndex, Is.EqualTo(-1));
            Assert.That(UXInput.Rebind.TryResolve(_stickOnly, RebindRequest.Gamepad, out _), Is.False);
        }

        [Test]
        public void ResolveAndRebindAgreeOnTheBinding()
        {
            AssertSameBinding(RebindTarget.KeyboardMouse, InputWatch.InputProfile.KeyboardMouse);
            AssertSameBinding(RebindTarget.Gamepad, InputWatch.InputProfile.PlayStation);
        }

        [Test]
        public void ResolveFollowsAppliedBindingChanges()
        {
            Assert.That(UXInput.Glyph.Resolve(_attack, null, InputWatch.InputProfile.Xbox).ControlPath, Is.EqualTo("<Gamepad>/rightTrigger"));

            UXInput.Rebind.Prepare(new InputBindingRef(_attack, 1), "<Gamepad>/buttonSouth", RebindConflictPolicy.Allow);
            UXInput.Rebind.ApplyPrepared(save: false);

            InputGlyphInfo info = UXInput.Glyph.Resolve(_attack, null, InputWatch.InputProfile.Xbox);
            Assert.That(info.BindingIndex, Is.EqualTo(1));
            Assert.That(info.ControlPath, Is.EqualTo("<Gamepad>/buttonSouth"));
        }

        private void AssertBinding(InputWatch.InputProfile profile, int index, string path)
        {
            InputGlyphInfo info = UXInput.Glyph.Resolve(_attack, null, profile);
            Assert.That(info.BindingIndex, Is.EqualTo(index), profile.ToString());
            Assert.That(info.ControlPath, Is.EqualTo(path), profile.ToString());
            Assert.That(info.DisplayName, Is.Not.Empty, profile.ToString());
        }

        private void AssertSameBinding(RebindTarget target, InputWatch.InputProfile profile)
        {
            Assert.That(UXInput.Rebind.TryResolve(_attack, RebindRequest.For(target), out InputBindingRef binding), Is.True);
            Assert.That(UXInput.Glyph.Resolve(_attack, null, profile).BindingIndex, Is.EqualTo(binding.Index), target.ToString());
        }
    }
}
#endif
