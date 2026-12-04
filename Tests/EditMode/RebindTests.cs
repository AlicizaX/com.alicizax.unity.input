#if INPUTSYSTEM_SUPPORT
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;

namespace AlicizaX.Input.Tests
{
    [TestFixture]
    public sealed class RebindTests : InputDeviceTestBase
    {
        private static readonly RebindRequest Keys = RebindRequest.KeyboardMouse.WithWaitDelay(0f);
        private static readonly RebindRequest Pad = RebindRequest.Gamepad.WithWaitDelay(0f);

        private InputAction _fire;
        private InputAction _use;
        private InputAction _walk;
        private InputAction _grouped;
        private InputAction _menuConfirm;
        private InputAction _menuNext;
        private InputAction _alt;
        private InputAction _zoom;

        private InputBindingRef FireKey => new InputBindingRef(_fire, 0);
        private InputBindingRef FirePad => new InputBindingRef(_fire, 2);
        private InputBindingRef UseKey => new InputBindingRef(_use, 0);
        private InputBindingRef UsePad => new InputBindingRef(_use, 1);
        private InputBindingRef WalkUp => new InputBindingRef(_walk, 1);
        private InputBindingRef WalkStick => new InputBindingRef(_walk, 5);
        private InputBindingRef WalkDpad => new InputBindingRef(_walk, 6);
        private InputBindingRef MenuNext => new InputBindingRef(_menuNext, 0);

        protected override void ConfigureAsset(InputActionAsset asset)
        {
            InputActionMap player = asset.AddActionMap("Player");
            _fire = player.AddAction("Fire", InputActionType.Button);
            _fire.AddBinding("<Keyboard>/f");
            _fire.AddBinding("<Mouse>/leftButton");
            _fire.AddBinding("<Gamepad>/rightTrigger");

            _use = player.AddAction("Use", InputActionType.Button);
            _use.AddBinding("<Keyboard>/e");
            _use.AddBinding("<Gamepad>/buttonWest");

            _walk = player.AddAction("Walk", InputActionType.Value, expectedControlLayout: "Vector2");
            _walk.AddCompositeBinding("2DVector")
                .With("Up", "<Keyboard>/w")
                .With("Down", "<Keyboard>/s")
                .With("Left", "<Keyboard>/a")
                .With("Right", "<Keyboard>/d");
            _walk.AddBinding("<Gamepad>/leftStick");
            _walk.AddBinding("<Gamepad>/dpad");

            _grouped = player.AddAction("Grouped", InputActionType.Button);
            _grouped.AddBinding("<Keyboard>/g", groups: "KeyboardMouse");
            _grouped.AddBinding("<Gamepad>/buttonNorth", groups: "Gamepad;Xbox");

            InputActionMap menu = asset.AddActionMap("Menu");
            _menuConfirm = menu.AddAction("Confirm", InputActionType.Button, "<Keyboard>/enter");
            _menuConfirm.AddBinding("<Gamepad>/buttonSouth");
            _menuNext = menu.AddAction("Next", InputActionType.Button, "<Keyboard>/e");

            // 单独的 Map，不参与 Player 里的撞键检查。
            InputActionMap extra = asset.AddActionMap("Extra");
            _alt = extra.AddAction("Alt", InputActionType.Button);
            _alt.AddBinding("<Keyboard>/z");
            _alt.AddBinding(string.Empty, groups: "KeyboardMouse");
            _alt.AddBinding("<DualShockGamepad>/buttonSouth");
            _alt.AddBinding(string.Empty);

            _zoom = extra.AddAction("Zoom", InputActionType.Value, "<Keyboard>/equals", expectedControlLayout: "Axis");
        }

        #region 请求

        [Test]
        public void PresetsTargetTheirOwnDevices()
        {
            RebindRequest keys = RebindRequest.KeyboardMouse;
            Assert.That(keys.Target, Is.EqualTo(RebindTarget.KeyboardMouse));
            Assert.That(keys.BindingGroup, Is.Null, "binding groups are resolved automatically");
            Assert.That(keys.ControlPaths, Is.EqualTo(new[] { "<Keyboard>", "<Mouse>" }));
            Assert.That(keys.CancelPath, Is.EqualTo("<Keyboard>/escape"));

            RebindRequest pad = RebindRequest.Gamepad;
            Assert.That(pad.Target, Is.EqualTo(RebindTarget.Gamepad));
            Assert.That(pad.BindingGroup, Is.Null);
            Assert.That(pad.ControlPaths, Is.EqualTo(new[] { "<Gamepad>" }));
            Assert.That(pad.CancelPath, Is.EqualTo("<Gamepad>/start"), "a gamepad-only player must be able to cancel");

            foreach (RebindRequest preset in new[] { keys, pad })
            {
                Assert.That(preset.Slot, Is.Zero);
                Assert.That(preset.CompositePartName, Is.Null);
                Assert.That(preset.Timeout, Is.Zero);
                Assert.That(preset.WaitDelay, Is.EqualTo(RebindRequest.DefaultWaitDelay));
                Assert.That(preset.ConflictPolicy, Is.EqualTo(RebindConflictPolicy.Swap));
                Assert.That(preset.ConflictScope, Is.EqualTo(RebindConflictScope.ActionMap));
            }

            Assert.That(RebindRequest.For(RebindTarget.Gamepad).Target, Is.EqualTo(RebindTarget.Gamepad));
            Assert.That(RebindRequest.For(RebindTarget.KeyboardMouse).Target, Is.EqualTo(RebindTarget.KeyboardMouse));
        }

        [Test]
        public void DerivingARequestLeavesTheOriginalUntouched()
        {
            RebindRequest preset = RebindRequest.KeyboardMouse;
            RebindRequest custom = preset
                .WithCompositePart("Up")
                .WithSlot(1)
                .WithTimeout(5f)
                .WithWaitDelay(0f)
                .WithCancelPath(null)
                .WithBindingGroup("Keys")
                .WithControlPaths("<Keyboard>")
                .WithExcludedControls("<Keyboard>/tab")
                .WithConflictPolicy(RebindConflictPolicy.Reject)
                .WithConflictScope(RebindConflictScope.Asset);

            Assert.That(custom.CompositePartName, Is.EqualTo("Up"));
            Assert.That(custom.Slot, Is.EqualTo(1));
            Assert.That(custom.Timeout, Is.EqualTo(5f));
            Assert.That(custom.WaitDelay, Is.Zero);
            Assert.That(custom.CancelPath, Is.Null);
            Assert.That(custom.BindingGroup, Is.EqualTo("Keys"));
            Assert.That(custom.Target, Is.EqualTo(RebindTarget.KeyboardMouse));
            Assert.That(custom.ControlPaths, Is.EqualTo(new[] { "<Keyboard>" }));
            Assert.That(custom.ExcludedControls, Is.EqualTo(new[] { "<Keyboard>/tab" }));
            Assert.That(custom.ConflictPolicy, Is.EqualTo(RebindConflictPolicy.Reject));
            Assert.That(custom.ConflictScope, Is.EqualTo(RebindConflictScope.Asset));

            Assert.That(preset.CompositePartName, Is.Null);
            Assert.That(preset.BindingGroup, Is.Null);
            Assert.That(preset.Slot, Is.Zero);
            Assert.That(preset.CancelPath, Is.EqualTo("<Keyboard>/escape"));
            Assert.That(preset.ControlPaths, Is.EqualTo(new[] { "<Keyboard>", "<Mouse>" }));
            Assert.That(preset.ConflictPolicy, Is.EqualTo(RebindConflictPolicy.Swap));
        }

        [Test]
        public void RequestCopiesCallerArraysAndRejectsInvalidValues()
        {
            string[] paths = { "<Keyboard>" };
            RebindRequest request = RebindRequest.KeyboardMouse.WithControlPaths(paths);
            paths[0] = "<Gamepad>";
            Assert.That(request.ControlPaths[0], Is.EqualTo("<Keyboard>"));
            Assert.That(RebindRequest.KeyboardMouse.WithControlPaths(null).ControlPaths, Is.Empty);
            Assert.That(default(RebindRequest).ControlPaths, Is.Empty);
            Assert.That(default(RebindRequest).ExcludedControls, Is.Empty);

            Assert.Throws<ArgumentOutOfRangeException>(() => RebindRequest.KeyboardMouse.WithSlot(-1));
            Assert.Throws<ArgumentOutOfRangeException>(() => RebindRequest.KeyboardMouse.WithWaitDelay(-0.1f));
            Assert.Throws<ArgumentOutOfRangeException>(() => RebindRequest.KeyboardMouse.WithTimeout(float.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(() => RebindRequest.KeyboardMouse.WithTimeout(float.PositiveInfinity));
            Assert.Throws<ArgumentException>(() => RebindRequest.KeyboardMouse.WithControlPaths("<Keyboard>", ""));
            Assert.Throws<ArgumentException>(() => RebindRequest.KeyboardMouse.WithExcludedControls(new string[] { null }));
        }

        #endregion

        #region 选择绑定

        [Test]
        public void ResolveSelectsBindingsByDeviceAndSlot()
        {
            Assert.That(Resolve(_fire, RebindRequest.KeyboardMouse), Is.EqualTo(0));
            Assert.That(Resolve(_fire, RebindRequest.KeyboardMouse.WithSlot(1)), Is.EqualTo(1), "the mouse button is the second keyboard-mouse binding");
            Assert.That(Resolve(_fire, RebindRequest.KeyboardMouse.WithSlot(2)), Is.EqualTo(-1));
            Assert.That(Resolve(_fire, RebindRequest.Gamepad), Is.EqualTo(2));
            Assert.That(Resolve(_fire, RebindRequest.Gamepad.WithSlot(1)), Is.EqualTo(-1));
            Assert.That(Resolve(null, RebindRequest.KeyboardMouse), Is.EqualTo(-1));
        }

        [Test]
        public void ResolvePrefersDeclaredBindingGroups()
        {
            Assert.That(Resolve(_grouped, RebindRequest.KeyboardMouse), Is.EqualTo(0));
            Assert.That(Resolve(_grouped, RebindRequest.Gamepad), Is.EqualTo(1));
            Assert.That(Resolve(_grouped, RebindRequest.Gamepad.WithBindingGroup("Xbox")), Is.EqualTo(1));
            Assert.That(Resolve(_grouped, RebindRequest.Gamepad.WithBindingGroup(string.Empty)), Is.EqualTo(1), "an empty group selects by device path");
            Assert.That(Resolve(_grouped, RebindRequest.Gamepad.WithBindingGroup("Other").WithBindingGroup(null)), Is.EqualTo(1), "null restores the automatic group");
            Assert.That(
                Resolve(_grouped, RebindRequest.KeyboardMouse.WithBindingGroup("Other")),
                Is.EqualTo(-1),
                "declared groups decide; a matching device path must not override them");
        }

        [Test]
        public void ResolveOnlyPicksCompositePartsWhenAPartIsNamed()
        {
            int up = Resolve(_walk, RebindRequest.KeyboardMouse.WithCompositePart("up"));
            Assert.That(up, Is.EqualTo(1));
            Assert.That(_walk.bindings[up].name, Is.EqualTo("Up"));
            Assert.That(Resolve(_walk, RebindRequest.KeyboardMouse), Is.EqualTo(-1), "parts are not plain keyboard bindings");
            Assert.That(Resolve(_walk, RebindRequest.Gamepad), Is.EqualTo(5));
            Assert.That(Resolve(_walk, RebindRequest.Gamepad.WithCompositePart("Up")), Is.EqualTo(-1));
        }

        [Test]
        public void ResolveFollowsTheDefaultPathAfterAnOverride()
        {
            Prepare(FireKey, "<Mouse>/forwardButton");
            Assert.That(UXInput.Rebind.ApplyPrepared(save: false), Is.True);

            Assert.That(Resolve(_fire, RebindRequest.KeyboardMouse), Is.EqualTo(0));
            Assert.That(
                Resolve(_fire, RebindRequest.KeyboardMouse.WithControlPaths("<Keyboard>")),
                Is.EqualTo(0),
                "a key moved to a mouse button still belongs to the keyboard slot");
        }

        [Test]
        public void ResolveFindsDerivedLayoutsAndPlaceholders()
        {
            Assert.That(Resolve(_alt, RebindRequest.Gamepad), Is.EqualTo(2), "a DualShock binding belongs to the gamepad set");
            Assert.That(Resolve(_alt, RebindRequest.KeyboardMouse.WithSlot(1)), Is.EqualTo(1), "a grouped empty slot is selected by its group");
            Assert.That(Resolve(_alt, RebindRequest.Gamepad.WithSlot(1)), Is.EqualTo(-1), "an ungrouped, never bound slot has no device");

            var placeholder = new InputBindingRef(_alt, 3);
            UXInput.Rebind.Prepare(placeholder, "<Gamepad>/buttonEast", RebindRequest.Gamepad);
            Assert.That(UXInput.Rebind.ApplyPrepared(save: false), Is.True);

            Assert.That(
                Resolve(_alt, RebindRequest.Gamepad.WithSlot(1)),
                Is.EqualTo(3),
                "once bound, an empty slot is found again through its effective path");
        }

        #endregion

        #region 暂存与应用

        [Test]
        public void PrepareStagesWithoutApplyingUntilApplied()
        {
            AddKeyboard();
            RebindResult result = Prepare(FireKey, "<Keyboard>/r");

            Assert.That(result.Status, Is.EqualTo(RebindStatus.Prepared));
            Assert.That(result.Binding, Is.EqualTo(FireKey));
            Assert.That(result.Path, Is.EqualTo("<Keyboard>/r"));
            Assert.That(result.PreviousPath, Is.EqualTo("<Keyboard>/f"));
            Assert.That(result.Conflicts, Is.Empty);
            Assert.That(UXInput.Rebind.HasPendingChanges, Is.True);
            Assert.That(UXInput.Rebind.IsPending(FireKey), Is.True);
            Assert.That(UXInput.Rebind.IsModified(FireKey), Is.True);
            Assert.That(UXInput.Rebind.GetPath(FireKey), Is.EqualTo("<Keyboard>/r"));
            Assert.That(FireKey.EffectivePath, Is.EqualTo("<Keyboard>/f"), "prepare must not apply");

            SetKeys(Key.R);
            Assert.That(_fire.IsPressed(), Is.False);

            Assert.That(UXInput.Rebind.ApplyPrepared(save: false), Is.True);
            Assert.That(UXInput.Rebind.HasPendingChanges, Is.False);
            Assert.That(UXInput.Rebind.IsPending(FireKey), Is.False);
            Assert.That(UXInput.Rebind.IsModified(FireKey), Is.True);
            Assert.That(FireKey.EffectivePath, Is.EqualTo("<Keyboard>/r"));
            SetKeys();
            SetKeys(Key.R);
            Assert.That(_fire.IsPressed(), Is.True);
        }

        [Test]
        public void ChangingBackToTheAppliedPathLeavesNothingPending()
        {
            Prepare(FireKey, "<Keyboard>/r");
            RebindResult back = Prepare(FireKey, "<Keyboard>/F");

            Assert.That(back.IsPrepared, Is.True);
            Assert.That(UXInput.Rebind.HasPendingChanges, Is.False, "paths compare case-insensitively");
            Assert.That(UXInput.Rebind.IsModified(FireKey), Is.False);
        }

        [Test]
        public void DiscardKeepsTheAppliedBindings()
        {
            Prepare(FireKey, "<Keyboard>/r");
            UXInput.Rebind.DiscardPrepared();

            Assert.That(UXInput.Rebind.HasPendingChanges, Is.False);
            Assert.That(UXInput.Rebind.GetPath(FireKey), Is.EqualTo("<Keyboard>/f"));
            Assert.That(FireKey.EffectivePath, Is.EqualTo("<Keyboard>/f"));
        }

        [Test]
        public void EventsSeparatePendingFromAppliedChanges()
        {
            int pending = 0;
            int applied = 0;
            UXInput.Rebind.OnPendingChanged += () => pending++;
            UXInput.Rebind.OnBindingsChanged += () => applied++;

            UXInput.Rebind.DiscardPrepared();
            Assert.That(UXInput.Rebind.ApplyPrepared(save: false), Is.True, "applying nothing succeeds");
            Prepare(FireKey, "<Keyboard>/f");
            Assert.That((pending, applied), Is.EqualTo((0, 0)), "no-op calls raise nothing");

            Prepare(FireKey, "<Keyboard>/r");
            Assert.That((pending, applied), Is.EqualTo((1, 0)));
            UXInput.Rebind.DiscardPrepared();
            Assert.That((pending, applied), Is.EqualTo((2, 0)));
            Prepare(FireKey, "<Keyboard>/r");
            UXInput.Rebind.ApplyPrepared(save: false);
            Assert.That((pending, applied), Is.EqualTo((4, 1)));
        }

        [Test]
        public void ApplyingTheDefaultPathRemovesTheOverride()
        {
            Prepare(FireKey, "<Keyboard>/r");
            UXInput.Rebind.ApplyPrepared(save: false);
            Assert.That(_fire.bindings[0].overridePath, Is.EqualTo("<Keyboard>/r"));

            Prepare(FireKey, "<Keyboard>/f");
            UXInput.Rebind.ApplyPrepared(save: false);

            Assert.That(_fire.bindings[0].overridePath, Is.Null, "a binding back on its default must not keep a redundant override");
            Assert.That(UXInput.Rebind.ExportBindingsJson(), Does.Not.Contain("Fire"));
        }

        [Test]
        public void PreparingAnEmptyPathUnbindsAfterApply()
        {
            AddKeyboard();
            Prepare(FireKey, string.Empty);
            Assert.That(UXInput.Rebind.GetPath(FireKey), Is.Empty);
            UXInput.Rebind.ApplyPrepared(save: false);

            Assert.That(FireKey.EffectivePath, Is.Empty);
            SetKeys(Key.F);
            Assert.That(_fire.IsPressed(), Is.False);
        }

        [Test]
        public void InvalidBindingReferencesThrow()
        {
            Assert.Throws<ArgumentException>(() => UXInput.Rebind.GetPath(default));
            Assert.Throws<ArgumentOutOfRangeException>(() => UXInput.Rebind.GetPath(new InputBindingRef(_fire, 9)));
            Assert.Throws<ArgumentException>(
                () => UXInput.Rebind.Prepare(new InputBindingRef(_walk, 0), "<Keyboard>/i", RebindRequest.KeyboardMouse),
                "the composite itself is not rebindable");
            Assert.Throws<ArgumentNullException>(() => UXInput.Rebind.Prepare(FireKey, null, RebindRequest.KeyboardMouse));
            Assert.Throws<ArgumentNullException>(
                () => UXInput.Rebind.FindConflicts(FireKey, "<Keyboard>/e", RebindConflictScope.ActionMap, null));
            Assert.That(new InputBindingRef(_walk, 0).IsValid, Is.False);
            Assert.That(default(InputBindingRef).IsValid, Is.False);
            Assert.That(WalkUp.IsValid, Is.True);
            Assert.That(UXInput.Rebind.HasPendingChanges, Is.False);
        }

        [Test]
        public void PrepareWithARequestOnlyAcceptsThatRequestsDevices()
        {
            Assert.Throws<ArgumentException>(
                () => UXInput.Rebind.Prepare(FireKey, "<Gamepad>/buttonWest", RebindRequest.KeyboardMouse),
                "a gamepad button must not land in the keyboard slot, nor swap a keyboard key into the gamepad slot");
            Assert.Throws<ArgumentException>(() => UXInput.Rebind.Prepare(FirePad, "<Keyboard>/e", RebindRequest.Gamepad));
            Assert.That(UXInput.Rebind.HasPendingChanges, Is.False);
            Assert.That(UXInput.Rebind.GetPath(UsePad), Is.EqualTo("<Gamepad>/buttonWest"));

            Assert.That(UXInput.Rebind.Prepare(FirePad, "<DualShockGamepad>/leftShoulder", RebindRequest.Gamepad).IsPrepared, Is.True,
                "derived gamepad layouts belong to the gamepad set");
            Assert.That(UXInput.Rebind.Prepare(FireKey, string.Empty, RebindRequest.KeyboardMouse).IsPrepared, Is.True, "unbinding is always allowed");
            Assert.That(
                UXInput.Rebind.Prepare(UseKey, "<Gamepad>/buttonEast", RebindRequest.KeyboardMouse.WithControlPaths()).IsPrepared,
                Is.True,
                "a request without device prefixes does not restrict paths");
            Assert.That(
                UXInput.Rebind.Prepare(WalkUp, "<Gamepad>/buttonEast", RebindConflictPolicy.Allow).IsPrepared,
                Is.True,
                "the policy overload leaves device checks to the caller");
        }

        #endregion

        #region 撞键

        [Test]
        public void ConflictsStayInTheActionMapUnlessTheAssetIsRequested()
        {
            var conflicts = new List<InputBindingRef> { FirePad };

            Assert.That(UXInput.Rebind.FindConflicts(FireKey, "<Keyboard>/e", RebindConflictScope.ActionMap, conflicts), Is.EqualTo(1));
            Assert.That(conflicts, Is.EqualTo(new[] { UseKey }), "results are cleared before filling");
            Assert.That(UXInput.Rebind.HasConflict(FireKey, "<Keyboard>/e"), Is.True);

            Assert.That(UXInput.Rebind.FindConflicts(FireKey, "<Keyboard>/e", RebindConflictScope.Asset, conflicts), Is.EqualTo(2));
            Assert.That(conflicts, Is.EquivalentTo(new[] { UseKey, MenuNext }));

            Assert.That(UXInput.Rebind.HasConflict(FireKey, "<Keyboard>/enter"), Is.False, "menu keys do not block gameplay keys");
            Assert.That(UXInput.Rebind.HasConflict(FireKey, "<Keyboard>/enter", RebindConflictScope.Asset), Is.True);
            Assert.That(UXInput.Rebind.HasConflict(FireKey, "<Keyboard>/f"), Is.False, "a binding never conflicts with itself");
            Assert.That(UXInput.Rebind.HasConflict(FireKey, string.Empty), Is.False, "unbound is never a conflict");
        }

        [Test]
        public void ConflictsSeePendingPaths()
        {
            Prepare(UseKey, "<Keyboard>/q");

            Assert.That(UXInput.Rebind.HasConflict(FireKey, "<Keyboard>/e"), Is.False);
            Assert.That(UXInput.Rebind.HasConflict(FireKey, "<Keyboard>/Q"), Is.True);
        }

        [Test]
        public void SwapGivesTheConflictingBindingThePreviousPath()
        {
            RebindResult result = Prepare(FireKey, "<Keyboard>/e");

            Assert.That(result.IsPrepared, Is.True);
            Assert.That(result.Conflicts, Is.EqualTo(new[] { UseKey }));
            Assert.That(UXInput.Rebind.GetPath(UseKey), Is.EqualTo("<Keyboard>/f"));

            Assert.That(UXInput.Rebind.ApplyPrepared(save: false), Is.True);
            Assert.That(FireKey.EffectivePath, Is.EqualTo("<Keyboard>/e"));
            Assert.That(UseKey.EffectivePath, Is.EqualTo("<Keyboard>/f"));
            Assert.That(MenuNext.EffectivePath, Is.EqualTo("<Keyboard>/e"), "other action maps are never touched");
            Assert.That(UsePad.EffectivePath, Is.EqualTo("<Gamepad>/buttonWest"));
        }

        [Test]
        public void SwapStaysOnTheSameDevice()
        {
            UXInput.Rebind.Prepare(FirePad, "<Gamepad>/buttonWest", RebindRequest.Gamepad);
            UXInput.Rebind.ApplyPrepared(save: false);

            Assert.That(FirePad.EffectivePath, Is.EqualTo("<Gamepad>/buttonWest"));
            Assert.That(UsePad.EffectivePath, Is.EqualTo("<Gamepad>/rightTrigger"));
            Assert.That(FireKey.EffectivePath, Is.EqualTo("<Keyboard>/f"));
            Assert.That(UseKey.EffectivePath, Is.EqualTo("<Keyboard>/e"));
        }

        [Test]
        public void UnbindClearsTheConflictingBinding()
        {
            AddKeyboard();
            RebindResult result = UXInput.Rebind.Prepare(FireKey, "<Keyboard>/e", RebindConflictPolicy.Unbind);

            Assert.That(result.Conflicts, Is.EqualTo(new[] { UseKey }));
            Assert.That(UXInput.Rebind.GetPath(UseKey), Is.Empty);
            UXInput.Rebind.ApplyPrepared(save: false);

            SetKeys(Key.E);
            Assert.That(_fire.IsPressed(), Is.True);
            Assert.That(_use.IsPressed(), Is.False);
            Assert.That(UseKey.EffectivePath, Is.Empty);
        }

        [Test]
        public void RejectStagesNothing()
        {
            RebindResult result = UXInput.Rebind.Prepare(FireKey, "<Keyboard>/e", RebindConflictPolicy.Reject);

            Assert.That(result.Status, Is.EqualTo(RebindStatus.Rejected));
            Assert.That(result.HasConflicts, Is.True);
            Assert.That(result.Conflicts, Is.EqualTo(new[] { UseKey }));
            Assert.That(UXInput.Rebind.HasPendingChanges, Is.False);
            Assert.That(UXInput.Rebind.GetPath(FireKey), Is.EqualTo("<Keyboard>/f"));
            Assert.That(
                UXInput.Rebind.Prepare(FireKey, "<Keyboard>/e", RebindConflictPolicy.Swap).IsPrepared,
                Is.True,
                "the caller can confirm with the player and retry with another policy");
        }

        [Test]
        public void AllowKeepsDuplicates()
        {
            RebindResult result = UXInput.Rebind.Prepare(FireKey, "<Keyboard>/e", RebindConflictPolicy.Allow);
            UXInput.Rebind.ApplyPrepared(save: false);

            Assert.That(result.Conflicts, Is.EqualTo(new[] { UseKey }), "conflicts are still reported");
            Assert.That(FireKey.EffectivePath, Is.EqualTo("<Keyboard>/e"));
            Assert.That(UseKey.EffectivePath, Is.EqualTo("<Keyboard>/e"));
        }

        [Test]
        public void ConflictsMatchTheSameControlUnderAnotherLayoutOrAlias()
        {
            var conflicts = new List<InputBindingRef>();
            Assert.That(
                UXInput.Rebind.FindConflicts(FirePad, "<DualShockGamepad>/buttonWest", RebindConflictScope.ActionMap, conflicts),
                Is.EqualTo(1),
                "a DualShock button is the same control as the generic gamepad button");
            Assert.That(conflicts, Is.EqualTo(new[] { UsePad }));
            Assert.That(UXInput.Rebind.HasConflict(FirePad, "<Gamepad>/x"), Is.True, "x is an alias of buttonWest");
            Assert.That(UXInput.Rebind.HasConflict(FirePad, "<DualShockGamepad>/square"), Is.True);
            Assert.That(UXInput.Rebind.HasConflict(FirePad, "<Gamepad>/buttonEast"), Is.False);
            Assert.That(UXInput.Rebind.HasConflict(FirePad, "<Joystick>/trigger"), Is.False, "unrelated layouts never conflict");

            RebindResult result = UXInput.Rebind.Prepare(FirePad, "<DualShockGamepad>/buttonWest", RebindRequest.Gamepad);
            Assert.That(result.Conflicts, Is.EqualTo(new[] { UsePad }));
            Assert.That(UXInput.Rebind.GetPath(UsePad), Is.EqualTo("<Gamepad>/rightTrigger"), "the same control swaps like an exact match");
        }

        [Test]
        public void ParentAndChildControlsConflictAndCannotSwap()
        {
            Assert.That(UXInput.Rebind.HasConflict(FirePad, "<Gamepad>/dpad/up"), Is.True, "dpad already covers dpad/up");
            Assert.That(UXInput.Rebind.HasConflict(WalkStick, "<Gamepad>/dpad"), Is.True);

            UXInput.Rebind.Prepare(UseKey, "<Gamepad>/dpad/left", RebindConflictPolicy.Allow);
            var conflicts = new List<InputBindingRef>();
            Assert.That(UXInput.Rebind.FindConflicts(WalkStick, "<Gamepad>/dpad", RebindConflictScope.ActionMap, conflicts), Is.EqualTo(2));
            Assert.That(conflicts, Is.EquivalentTo(new[] { UseKey, WalkDpad }), "children conflict with their parent");
            UXInput.Rebind.DiscardPrepared();

            RebindResult result = UXInput.Rebind.Prepare(FirePad, "<Gamepad>/dpad/up", RebindRequest.Gamepad);
            Assert.That(result.Conflicts, Is.EqualTo(new[] { WalkDpad }));
            Assert.That(
                UXInput.Rebind.GetPath(WalkDpad),
                Is.Empty,
                "a partial overlap cannot take the trigger path in a swap, so it is unbound instead");
        }

        #endregion

        #region 恢复默认

        [Test]
        public void PrepareResetReturnsToTheDefaultAndSwapsBack()
        {
            Prepare(FireKey, "<Keyboard>/e");
            UXInput.Rebind.ApplyPrepared(save: false);

            RebindResult reset = UXInput.Rebind.PrepareReset(FireKey, RebindRequest.KeyboardMouse);
            Assert.That(reset.Path, Is.EqualTo("<Keyboard>/f"));
            Assert.That(reset.Conflicts, Is.EqualTo(new[] { UseKey }));
            UXInput.Rebind.ApplyPrepared(save: false);

            Assert.That(_fire.bindings[0].overridePath, Is.Null);
            Assert.That(_use.bindings[0].overridePath, Is.Null);
        }

        [Test]
        public void PrepareResetAllStagesEveryOverriddenBinding()
        {
            Prepare(FireKey, "<Keyboard>/e");
            UXInput.Rebind.Prepare(FirePad, "<Gamepad>/buttonNorth", RebindRequest.Gamepad);
            UXInput.Rebind.ApplyPrepared(save: false);
            Prepare(WalkUp, "<Keyboard>/i");

            int pendingEvents = 0;
            UXInput.Rebind.OnPendingChanged += () => pendingEvents++;
            UXInput.Rebind.PrepareResetAll();

            Assert.That(pendingEvents, Is.EqualTo(1));
            Assert.That(UXInput.Rebind.GetPath(FireKey), Is.EqualTo("<Keyboard>/f"));
            Assert.That(UXInput.Rebind.GetPath(UseKey), Is.EqualTo("<Keyboard>/e"));
            Assert.That(UXInput.Rebind.GetPath(WalkUp), Is.EqualTo("<Keyboard>/w"), "earlier pending changes are replaced");
            Assert.That(FireKey.EffectivePath, Is.EqualTo("<Keyboard>/e"), "reset is staged too");

            UXInput.Rebind.ApplyPrepared(save: false);
            Assert.That(UXInput.Rebind.ExportBindingsJson(), Does.Not.Contain("Player"), "no overrides are left");
            Assert.That(pendingEvents, Is.EqualTo(2));

            UXInput.Rebind.PrepareResetAll();
            Assert.That(UXInput.Rebind.HasPendingChanges, Is.False);
            Assert.That(pendingEvents, Is.EqualTo(2), "resetting an asset that is already on its defaults raises nothing");
        }

        [Test]
        public void ResetReturnsToTheOverridesPresentAtStartup()
        {
            UXInput.Shutdown();
            _fire.ApplyBindingOverride(0, "<Keyboard>/t");
            UXInput.Initialize(Asset, null, BindingFilePath);

            Assert.That(FireKey.DefaultPath, Is.EqualTo("<Keyboard>/f"));
            Assert.That(UXInput.Rebind.GetDefaultPath(FireKey), Is.EqualTo("<Keyboard>/t"));
            Assert.That(UXInput.Rebind.GetDefaultPath(UseKey), Is.EqualTo("<Keyboard>/e"));
            Assert.That(UXInput.Rebind.IsModified(FireKey), Is.False, "the startup override is the baseline, not a player change");

            UXInput.Rebind.PrepareResetAll();
            Assert.That(UXInput.Rebind.HasPendingChanges, Is.False, "already on the baseline");

            Prepare(FireKey, "<Keyboard>/r");
            UXInput.Rebind.ApplyPrepared(save: false);
            Assert.That(UXInput.Rebind.IsModified(FireKey), Is.True);
            Assert.That(UXInput.Rebind.PrepareReset(FireKey, RebindRequest.KeyboardMouse).Path, Is.EqualTo("<Keyboard>/t"));
            UXInput.Rebind.DiscardPrepared();

            UXInput.Rebind.PrepareResetAll();
            Assert.That(UXInput.Rebind.GetPath(FireKey), Is.EqualTo("<Keyboard>/t"));
            UXInput.Rebind.ApplyPrepared(save: false);
            Assert.That(FireKey.EffectivePath, Is.EqualTo("<Keyboard>/t"));
            Assert.That(UXInput.Rebind.IsModified(FireKey), Is.False);
        }

        #endregion

        #region 存档

        [Test]
        public void ApplyWithSaveWritesTheFileThatTheNextSessionLoads()
        {
            Assert.That(UXInput.Rebind.BindingFilePath, Is.SameAs(UXInput.Rebind.BindingFilePath));
            Assert.That(UXInput.Rebind.HasSavedBindings, Is.False);

            Prepare(FireKey, "<Keyboard>/r");
            Assert.That(UXInput.Rebind.ApplyPrepared(save: true), Is.True);
            Assert.That(UXInput.Rebind.HasSavedBindings, Is.True);
            Assert.That(File.Exists(BindingFilePath + ".tmp"), Is.False);

            UXInput.Shutdown();
            Assert.That(_fire.bindings[0].overridePath, Is.Null, "shutdown restores the entry overrides");
            UXInput.Initialize(Asset, null, BindingFilePath);

            Assert.That(FireKey.EffectivePath, Is.EqualTo("<Keyboard>/r"));
        }

        [Test]
        public void FailedSaveRollsBackAndKeepsThePendingChanges()
        {
            Directory.CreateDirectory(BindingFilePath);
            Prepare(FireKey, "<Keyboard>/r");
            int applied = 0;
            UXInput.Rebind.OnBindingsChanged += () => applied++;

            LogAssert.Expect(LogType.Error, new Regex("Failed to save binding overrides"));
            Assert.That(UXInput.Rebind.ApplyPrepared(save: true), Is.False);

            Assert.That(FireKey.EffectivePath, Is.EqualTo("<Keyboard>/f"), "memory must match the disk");
            Assert.That(UXInput.Rebind.GetPath(FireKey), Is.EqualTo("<Keyboard>/r"));
            Assert.That(UXInput.Rebind.HasPendingChanges, Is.True);
            Assert.That(applied, Is.Zero);

            Directory.Delete(BindingFilePath);
            Assert.That(UXInput.Rebind.ApplyPrepared(save: true), Is.True);
            Assert.That(FireKey.EffectivePath, Is.EqualTo("<Keyboard>/r"));
            Assert.That(applied, Is.EqualTo(1));
        }

        [Test]
        public void AnInterruptedSaveIsRecoveredFromTheTempFile()
        {
            Prepare(FireKey, "<Keyboard>/r");
            UXInput.Rebind.ApplyPrepared(save: false);
            string json = UXInput.Rebind.ExportBindingsJson();
            UXInput.Shutdown();

            Directory.CreateDirectory(Path.GetDirectoryName(BindingFilePath));
            File.WriteAllText(BindingFilePath + ".tmp", json);
            UXInput.Initialize(Asset, null, BindingFilePath);

            Assert.That(FireKey.EffectivePath, Is.EqualTo("<Keyboard>/r"));
            Assert.That(File.Exists(BindingFilePath), Is.False);
            Assert.That(UXInput.Rebind.HasSavedBindings, Is.True, "the recovered temp file is the save");
        }

        [Test]
        public void ChangesAppliedWithoutSavingAreWrittenByTheNextSave()
        {
            Prepare(FireKey, "<Keyboard>/r");
            UXInput.Rebind.ApplyPrepared(save: false);
            Assert.That(UXInput.Rebind.HasSavedBindings, Is.False);

            Assert.That(UXInput.Rebind.ApplyPrepared(), Is.True);
            Assert.That(File.ReadAllText(BindingFilePath), Does.Contain("<Keyboard>/r"), "nothing pending, but the applied change is still unsaved");

            File.Delete(BindingFilePath);
            Assert.That(UXInput.Rebind.ApplyPrepared(), Is.True);
            Assert.That(File.Exists(BindingFilePath), Is.False, "once written, there is nothing left to save");

            string json = UXInput.Rebind.ExportBindingsJson().Replace("<Keyboard>/r", "<Keyboard>/t");
            Assert.That(UXInput.Rebind.ImportBindingsJson(json, save: false), Is.True);
            Assert.That(File.Exists(BindingFilePath), Is.False);
            Assert.That(UXInput.Rebind.ApplyPrepared(), Is.True);
            Assert.That(File.ReadAllText(BindingFilePath), Does.Contain("<Keyboard>/t"));
        }

        [Test]
        public void MalformedImportKeepsTheCurrentBindings()
        {
            Prepare(FireKey, "<Keyboard>/r");
            UXInput.Rebind.ApplyPrepared(save: false);
            Prepare(UseKey, "<Keyboard>/q");
            int applied = 0;
            UXInput.Rebind.OnBindingsChanged += () => applied++;

            LogAssert.Expect(LogType.Warning, new Regex("Ignored invalid binding JSON"));
            Assert.That(UXInput.Rebind.ImportBindingsJson("{ not json", save: true), Is.False);

            Assert.That(FireKey.EffectivePath, Is.EqualTo("<Keyboard>/r"), "existing overrides survive a failed import");
            Assert.That(UXInput.Rebind.IsPending(UseKey), Is.True);
            Assert.That(applied, Is.Zero);
            Assert.That(UXInput.Rebind.HasSavedBindings, Is.False);
        }

        [Test]
        public void FailuresOutsideIOStillRollBackTheSave()
        {
            UXInput.Shutdown();
            UXInput.Initialize(Asset, null, BindingFilePath + "\0");
            Prepare(FireKey, "<Keyboard>/r");

            LogAssert.Expect(LogType.Error, new Regex("Failed to save binding overrides"));
            Assert.That(UXInput.Rebind.ApplyPrepared(save: true), Is.False, "an invalid path is not an IOException");

            Assert.That(FireKey.EffectivePath, Is.EqualTo("<Keyboard>/f"));
            Assert.That(UXInput.Rebind.IsPending(FireKey), Is.True);
        }

        [Test]
        [UnityPlatform(RuntimePlatform.WindowsEditor)]
        public void AnUnreadableSaveIsKeptForTheNextLaunch()
        {
            Prepare(FireKey, "<Keyboard>/r");
            Assert.That(UXInput.Rebind.ApplyPrepared(save: true), Is.True);
            UXInput.Shutdown();

            // 不允许读但允许改名：模拟杀毒或同步软件暂时占用文件。
            using (new FileStream(BindingFilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.Delete))
            {
                LogAssert.Expect(LogType.Warning, new Regex("Could not read binding file"));
                UXInput.Initialize(Asset, null, BindingFilePath);
                Assert.That(FireKey.EffectivePath, Is.EqualTo("<Keyboard>/f"), "starts on the entry bindings");
            }

            Assert.That(File.Exists(BindingFilePath + ".corrupt"), Is.False, "a locked file is not corrupt");
            UXInput.Shutdown();
            UXInput.Initialize(Asset, null, BindingFilePath);
            Assert.That(FireKey.EffectivePath, Is.EqualTo("<Keyboard>/r"));
        }

        [Test]
        public void ImportReplacesBindingsAndDiscardsPendingChanges()
        {
            Prepare(FireKey, "<Keyboard>/r");
            UXInput.Rebind.ApplyPrepared(save: false);
            string json = UXInput.Rebind.ExportBindingsJson();
            Assert.That(json, Does.Contain("<Keyboard>/r"));

            UXInput.Rebind.PrepareResetAll();
            UXInput.Rebind.ApplyPrepared(save: false);
            Prepare(UseKey, "<Keyboard>/q");

            Assert.That(UXInput.Rebind.ImportBindingsJson(json, save: false), Is.True);
            Assert.That(FireKey.EffectivePath, Is.EqualTo("<Keyboard>/r"));
            Assert.That(UXInput.Rebind.HasPendingChanges, Is.False);
            Assert.That(UXInput.Rebind.ImportBindingsJson(string.Empty), Is.False);
        }

        #endregion

        #region 交互式重绑定

        [Test]
        public void BeginCapturesAKeyAndStagesIt()
        {
            AddKeyboard();
            RebindResult ended = default;
            InputBindingRef started = default;
            UXInput.Rebind.OnRebindStarted += binding => started = binding;
            UXInput.Rebind.OnRebindEnded += result => ended = result;

            Assert.That(UXInput.Rebind.Begin(_fire, Keys), Is.True);
            Assert.That(started, Is.EqualTo(FireKey));
            Assert.That(UXInput.Rebind.IsRebinding, Is.True);
            Assert.That(_fire.enabled, Is.False, "the action is disabled while listening");

            SetKeys(Key.R);

            Assert.That(UXInput.Rebind.IsRebinding, Is.False);
            Assert.That(_fire.enabled, Is.True);
            Assert.That(ended.Status, Is.EqualTo(RebindStatus.Prepared));
            Assert.That(ended.Binding, Is.EqualTo(FireKey));
            Assert.That(ended.Path, Is.EqualTo("<Keyboard>/r"));
            Assert.That(ended.PreviousPath, Is.EqualTo("<Keyboard>/f"));
            Assert.That(UXInput.Rebind.GetPath(FireKey), Is.EqualTo("<Keyboard>/r"));
            Assert.That(FireKey.EffectivePath, Is.EqualTo("<Keyboard>/f"), "captured input is staged, not applied");
        }

        [Test]
        public void KeyboardMouseRebindAcceptsMouseButtonsButNotGamepadButtons()
        {
            Mouse mouse = Track(InputSystem.AddDevice<Mouse>("TestMouse"));
            Gamepad gamepad = AddGamepad();
            RebindResult ended = default;
            UXInput.Rebind.OnRebindEnded += result => ended = result;

            Assert.That(UXInput.Rebind.Begin(_fire, Keys), Is.True);
            InputSystem.QueueStateEvent(gamepad, new GamepadState().WithButton(GamepadButton.South));
            InputSystem.Update();
            Assert.That(UXInput.Rebind.IsRebinding, Is.True, "gamepad input is ignored by a keyboard-mouse rebind");

            InputSystem.QueueStateEvent(mouse, new MouseState().WithButton(MouseButton.Forward));
            InputSystem.Update();

            Assert.That(UXInput.Rebind.IsRebinding, Is.False);
            Assert.That(ended.Path, Is.EqualTo("<Mouse>/forwardButton"));
        }

        [Test]
        public void GamepadRebindCapturesButtonsAndIgnoresSticksAndKeys()
        {
            Gamepad gamepad = AddGamepad();
            AddKeyboard();
            RebindResult ended = default;
            UXInput.Rebind.OnRebindEnded += result => ended = result;

            Assert.That(UXInput.Rebind.Begin(_fire, Pad), Is.True);
            InputSystem.QueueStateEvent(gamepad, new GamepadState { leftStick = new Vector2(1f, 0f) });
            InputSystem.Update();
            SetKeys(Key.R);
            Assert.That(UXInput.Rebind.IsRebinding, Is.True, "sticks and keys are not gamepad button candidates");

            InputSystem.QueueStateEvent(gamepad, new GamepadState().WithButton(GamepadButton.North));
            InputSystem.Update();

            Assert.That(UXInput.Rebind.IsRebinding, Is.False);
            Assert.That(ended.Binding, Is.EqualTo(FirePad));
            Assert.That(ended.Path, Is.EqualTo("<Gamepad>/buttonNorth"));
        }

        [Test]
        public void EachDeviceCancelsWithItsOwnKey()
        {
            Gamepad gamepad = AddGamepad();
            AddKeyboard();
            var statuses = new List<RebindStatus>();
            UXInput.Rebind.OnRebindEnded += result => statuses.Add(result.Status);

            UXInput.Rebind.Begin(_fire, Pad);
            InputSystem.QueueStateEvent(gamepad, new GamepadState().WithButton(GamepadButton.Start));
            InputSystem.Update();
            Assert.That(UXInput.Rebind.IsRebinding, Is.False);

            UXInput.Rebind.Begin(_fire, Keys);
            SetKeys(Key.Escape);
            Assert.That(UXInput.Rebind.IsRebinding, Is.False);

            Assert.That(statuses, Is.EqualTo(new[] { RebindStatus.Cancelled, RebindStatus.Cancelled }));
            Assert.That(UXInput.Rebind.HasPendingChanges, Is.False);
            Assert.That(_fire.enabled, Is.True);
        }

        [Test]
        public void WithoutACancelPathEscapeIsCapturedEvenOnValueActions()
        {
            AddKeyboard();
            Assert.That(_walk.expectedControlType, Is.EqualTo("Vector2"), "Input System adds an Escape cancel to non-button actions by default");

            UXInput.Rebind.Begin(_walk, Keys.WithCompositePart("Up").WithCancelPath(null));
            SetKeys(Key.Escape);

            Assert.That(UXInput.Rebind.IsRebinding, Is.False);
            Assert.That(UXInput.Rebind.GetPath(WalkUp), Is.EqualTo("<Keyboard>/escape"));
        }

        [Test]
        public void CapturedInputIsNotDeliveredToOtherActions()
        {
            AddKeyboard();
            int confirms = 0;
            _menuConfirm.performed += _ => confirms++;
            SetKeys(Key.Enter);
            SetKeys();
            Assert.That(confirms, Is.EqualTo(1), "precondition: Enter confirms the menu");

            // 用非零等待：捕获后要等下一次更新才完成，这期间按键事件必须已被吞掉。
            UXInput.Rebind.Begin(_fire, Keys.WithWaitDelay(0.01f));
            SetKeys(Key.Enter);
            Thread.Sleep(30);
            InputSystem.Update();

            Assert.That(UXInput.Rebind.IsRebinding, Is.False);
            Assert.That(UXInput.Rebind.GetPath(FireKey), Is.EqualTo("<Keyboard>/enter"));
            Assert.That(confirms, Is.EqualTo(1), "the key that is being bound must not also confirm a menu");
        }

        [Test]
        public void AKeyHeldWhenListeningStartsMustBePressedAgain()
        {
            AddKeyboard();
            SetKeys(Key.Enter);
            UXInput.Rebind.Begin(_fire, Keys);

            SetKeys(Key.Enter);
            Assert.That(UXInput.Rebind.IsRebinding, Is.True, "the confirm key that opened the prompt is not captured");

            SetKeys();
            SetKeys(Key.Enter);
            Assert.That(UXInput.Rebind.IsRebinding, Is.False);
            Assert.That(UXInput.Rebind.GetPath(FireKey), Is.EqualTo("<Keyboard>/enter"));
        }

        [Test]
        public void TheCapturedButtonStaysUnpressedUntilReleased()
        {
            Gamepad gamepad = AddGamepad();
            int confirms = 0;
            _menuConfirm.performed += _ => confirms++;

            UXInput.Rebind.Begin(_fire, Pad);
            QueueGamepad(gamepad, new GamepadState().WithButton(GamepadButton.South));
            Assert.That(UXInput.Rebind.GetPath(FirePad), Is.EqualTo("<Gamepad>/buttonSouth"));

            // 手柄每次轮询都会带着仍按住的键；同一事件里的摇杆照常生效。
            QueueGamepad(gamepad, new GamepadState { leftStick = new Vector2(1f, 0f) }.WithButton(GamepadButton.South));
            Assert.That(confirms, Is.Zero, "holding the captured button must not confirm the menu");
            Assert.That(gamepad.buttonSouth.isPressed, Is.False);
            Assert.That(gamepad.leftStick.ReadValue().x, Is.GreaterThan(0.5f));

            QueueGamepad(gamepad, new GamepadState());
            QueueGamepad(gamepad, new GamepadState().WithButton(GamepadButton.South));
            Assert.That(confirms, Is.EqualTo(1), "after a release the button works normally again");
        }

        [Test]
        public void TheNextRebindDoesNotCaptureTheButtonStillHeldFromTheLastOne()
        {
            Gamepad gamepad = AddGamepad();
            var ended = new List<RebindResult>();
            UXInput.Rebind.OnRebindEnded += result =>
            {
                ended.Add(result);
                if (result.Binding.Action == _fire) UXInput.Rebind.Begin(_use, Pad);
            };

            UXInput.Rebind.Begin(_fire, Pad);
            QueueGamepad(gamepad, new GamepadState().WithButton(GamepadButton.South));
            QueueGamepad(gamepad, new GamepadState().WithButton(GamepadButton.South));
            Assert.That(UXInput.Rebind.IsRebinding, Is.True, "the button that finished the first rebind is still held");
            Assert.That(ended, Has.Count.EqualTo(1));

            QueueGamepad(gamepad, new GamepadState());
            QueueGamepad(gamepad, new GamepadState().WithButton(GamepadButton.South));
            Assert.That(UXInput.Rebind.IsRebinding, Is.False);
            Assert.That(ended[1].Binding, Is.EqualTo(UsePad));
            Assert.That(ended[1].Path, Is.EqualTo("<Gamepad>/buttonSouth"));
        }

        [Test]
        public void TheGuardStepsAsideWhenTheDeviceAlreadyKnowsTheButtonIsHeld()
        {
            Gamepad gamepad = AddGamepad();
            UXInput.Rebind.Begin(_fire, Pad);
            QueueGamepad(gamepad, new GamepadState().WithButton(GamepadButton.South));

            // Input System 1.20 起被吞掉的捕获事件照样写入设备状态。1.14 没有这个行为，直接写设备状态来模拟。
            InputState.Change(gamepad, new GamepadState().WithButton(GamepadButton.South));
            Assert.That(gamepad.buttonSouth.isPressed, Is.True, "precondition: the device knows the button is held");

            QueueGamepad(gamepad, new GamepadState().WithButton(GamepadButton.South));
            Assert.That(gamepad.buttonSouth.isPressed, Is.True, "masking a button the device already knows is held fakes a release");
            Assert.That(gamepad.buttonSouth.wasReleasedThisFrame, Is.False);
        }

        [Test]
        public void GamepadRebindCapturesAWholeStickForVectorActions()
        {
            Gamepad gamepad = AddGamepad();
            UXInput.Rebind.Begin(_walk, Pad);
            QueueGamepad(gamepad, new GamepadState { rightStick = new Vector2(1f, 0f) });

            Assert.That(UXInput.Rebind.IsRebinding, Is.False);
            Assert.That(UXInput.Rebind.GetPath(WalkStick), Is.EqualTo("<Gamepad>/rightStick"));
        }

        [Test]
        public void TheWheelBindsToAxisActionsButNotToButtons()
        {
            Mouse mouse = Track(InputSystem.AddDevice<Mouse>("TestMouse"));
            UXInput.Rebind.Begin(_fire, Keys);
            InputSystem.QueueStateEvent(mouse, new MouseState { scroll = new Vector2(0f, 120f) });
            InputSystem.Update();
            Assert.That(UXInput.Rebind.IsRebinding, Is.True, "the wheel is not a button");
            UXInput.Rebind.Cancel();

            UXInput.Rebind.Begin(_zoom, Keys);
            InputSystem.QueueStateEvent(mouse, new MouseState { scroll = new Vector2(0f, 120f) });
            InputSystem.Update();

            Assert.That(UXInput.Rebind.IsRebinding, Is.False);
            Assert.That(UXInput.Rebind.GetPath(new InputBindingRef(_zoom, 0)), Is.EqualTo("<Mouse>/scroll/y"));
        }

        [Test]
        public void CapturedConflictsFollowTheRequestPolicy()
        {
            AddKeyboard();
            RebindResult ended = default;
            UXInput.Rebind.OnRebindEnded += result => ended = result;

            UXInput.Rebind.Begin(_fire, Keys.WithConflictPolicy(RebindConflictPolicy.Reject));
            SetKeys(Key.E);
            Assert.That(ended.Status, Is.EqualTo(RebindStatus.Rejected));
            Assert.That(ended.Conflicts, Is.EqualTo(new[] { UseKey }));
            Assert.That(UXInput.Rebind.HasPendingChanges, Is.False);

            SetKeys();
            UXInput.Rebind.Begin(_fire, Keys);
            SetKeys(Key.E);
            Assert.That(ended.Status, Is.EqualTo(RebindStatus.Prepared));
            Assert.That(ended.Conflicts, Is.EqualTo(new[] { UseKey }));
            Assert.That(UXInput.Rebind.GetPath(UseKey), Is.EqualTo("<Keyboard>/f"));
        }

        [Test]
        public void BeginRebindsTheRequestedCompositePart()
        {
            AddKeyboard();
            Assert.That(UXInput.Rebind.Begin(_walk, Keys.WithCompositePart("Up")), Is.True);
            SetKeys(Key.I);

            Assert.That(UXInput.Rebind.GetPath(WalkUp), Is.EqualTo("<Keyboard>/i"));
            Assert.That(UXInput.Rebind.GetPath(new InputBindingRef(_walk, 2)), Is.EqualTo("<Keyboard>/s"));
        }

        [Test]
        public void TimeoutCancelsTheRebind()
        {
            AddKeyboard();
            RebindStatus? status = null;
            UXInput.Rebind.OnRebindEnded += result => status = result.Status;

            UXInput.Rebind.Begin(_fire, Keys.WithTimeout(0.01f));
            Thread.Sleep(50);
            InputSystem.Update();

            Assert.That(UXInput.Rebind.IsRebinding, Is.False);
            Assert.That(status, Is.EqualTo(RebindStatus.Cancelled));
        }

        [Test]
        public void BeginReturnsFalseWhenNothingMatches()
        {
            Assert.That(UXInput.Rebind.Begin(null as InputAction, Keys), Is.False);

            LogAssert.Expect(LogType.Warning, new Regex("No binding on action 'Jump' matches"));
            Assert.That(UXInput.Rebind.Begin(Action("Jump"), Pad), Is.False);
            Assert.That(UXInput.Rebind.IsRebinding, Is.False);
            Assert.That(Action("Jump").enabled, Is.True);
        }

        [Test]
        public void BeginWhileRebindingCancelsThePreviousOne()
        {
            var statuses = new List<RebindStatus>();
            UXInput.Rebind.OnRebindEnded += result => statuses.Add(result.Status);

            Assert.That(UXInput.Rebind.Begin(_fire, Keys), Is.True);
            Assert.That(UXInput.Rebind.Begin(_use, Keys), Is.True);

            Assert.That(statuses, Is.EqualTo(new[] { RebindStatus.Cancelled }));
            Assert.That(_fire.enabled, Is.True, "the previous action is enabled again");
            Assert.That(_use.enabled, Is.False);

            UXInput.Rebind.Cancel();
            Assert.That(_use.enabled, Is.True);
            Assert.That(UXInput.Rebind.IsRebinding, Is.False);
        }

        [Test]
        public void StartedListenerCanCancelTheRunningOperation()
        {
            UXInput.Rebind.OnRebindStarted += _ => UXInput.Rebind.Cancel();

            Assert.That(UXInput.Rebind.Begin(_fire, Keys), Is.True);
            Assert.That(UXInput.Rebind.IsRebinding, Is.False);
            Assert.That(_fire.enabled, Is.True);
        }

        [Test]
        public void EndedListenerCanStartTheNextRebind()
        {
            AddKeyboard();
            UXInput.Rebind.OnRebindEnded += result =>
            {
                if (result.IsPrepared && result.Binding.Action == _fire) UXInput.Rebind.Begin(_use, Keys);
            };

            UXInput.Rebind.Begin(_fire, Keys);
            SetKeys(Key.R);

            Assert.That(UXInput.Rebind.IsRebinding, Is.True);
            Assert.That(_fire.enabled, Is.True);
            Assert.That(_use.enabled, Is.False);
            UXInput.Rebind.Cancel();
            Assert.That(_use.enabled, Is.True);
        }

        [Test]
        public void ThrowingEndedListenerCannotKeepTheOperationAlive()
        {
            UXInput.Rebind.Begin(_fire, Keys);
            UXInput.Rebind.OnRebindEnded += _ => throw new InvalidOperationException("listener failure");

            Assert.Throws<InvalidOperationException>(() => UXInput.Rebind.Cancel());
            Assert.That(UXInput.Rebind.IsRebinding, Is.False);
            Assert.That(_fire.enabled, Is.True);
        }

        #endregion

        private static int Resolve(InputAction action, in RebindRequest request)
        {
            return UXInput.Rebind.TryResolve(action, request, out InputBindingRef binding) ? binding.Index : -1;
        }

        private static RebindResult Prepare(in InputBindingRef binding, string path)
        {
            return UXInput.Rebind.Prepare(binding, path, RebindRequest.KeyboardMouse);
        }

        private static void QueueGamepad(Gamepad gamepad, GamepadState state)
        {
            InputSystem.QueueStateEvent(gamepad, state);
            InputSystem.Update();
        }
    }
}
#endif
