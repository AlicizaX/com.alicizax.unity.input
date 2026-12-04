#if INPUTSYSTEM_SUPPORT
using System;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.DualShock;
using UnityEngine.InputSystem.Layouts;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.XInput;
using UnityEngine.TestTools;

namespace AlicizaX.Input.Tests
{
    [TestFixture]
    public sealed class ProfileResolverTests : InputDeviceTestBase
    {
        private sealed class FixedResolver : IInputProfileResolver
        {
            public InputWatch.InputProfile Profile;
            public bool Answer = true;
            public Exception Throw;
            public Action OnResolve;
            public int Calls;

            public bool TryResolve(InputDevice device, out InputWatch.InputProfile profile)
            {
                Calls++;
                OnResolve?.Invoke();
                if (Throw != null) throw Throw;
                profile = Profile;
                return Answer;
            }
        }

        private InputWatch Watch => UXInput.Watch;

        [SetUp]
        public void PinEnvironment()
        {
            Watch.IsSteamDeckEnvironment = false;
        }

        #region 适配器

        [Test]
        public void ResolverOverridesBuiltInRulesAndRefreshesTheCurrentPad()
        {
            Gamepad pad = AddGamepad();
            Assert.That(Watch.CurrentInputProfile, Is.EqualTo(InputWatch.InputProfile.GenericGamepad));
            int profileEvents = 0;
            int latestEvents = 0;
            Watch.OnInputProfileChanged += _ => profileEvents++;
            Watch.OnLatestChanged += _ => latestEvents++;

            var resolver = new FixedResolver { Profile = InputWatch.InputProfile.PlayStation };
            Watch.AddProfileResolver(resolver);

            Assert.That(Watch.CurrentInputProfile, Is.EqualTo(InputWatch.InputProfile.PlayStation), "registering re-identifies at once");
            Assert.That(Watch.GetLatest(InputWatch.InputType.Gamepad).InputProfile, Is.EqualTo(InputWatch.InputProfile.PlayStation));
            Assert.That(profileEvents, Is.EqualTo(1));
            Assert.That(latestEvents, Is.EqualTo(1));

            int calls = resolver.Calls;
            Assert.That(Watch.BuildContext(pad).InputProfile, Is.EqualTo(InputWatch.InputProfile.PlayStation));
            Assert.That(resolver.Calls, Is.EqualTo(calls), "each device is asked once and cached");

            Assert.That(Watch.RemoveProfileResolver(resolver), Is.True);
            Assert.That(Watch.CurrentInputProfile, Is.EqualTo(InputWatch.InputProfile.GenericGamepad));
            Assert.That(profileEvents, Is.EqualTo(2));
            Assert.That(Watch.RemoveProfileResolver(resolver), Is.False);
        }

        [Test]
        public void HigherPriorityIsAskedFirstAndUnsureResolversFallThrough()
        {
            AddGamepad();
            var low = new FixedResolver { Profile = InputWatch.InputProfile.Switch };
            var high = new FixedResolver { Profile = InputWatch.InputProfile.Xbox, Answer = false };
            Watch.AddProfileResolver(low);
            Watch.AddProfileResolver(high, 10);
            Assert.That(Watch.CurrentInputProfile, Is.EqualTo(InputWatch.InputProfile.Switch));

            high.Answer = true;
            Watch.RefreshProfiles();
            Assert.That(Watch.CurrentInputProfile, Is.EqualTo(InputWatch.InputProfile.Xbox));

            Watch.AddProfileResolver(low, 20);
            Assert.That(Watch.CurrentInputProfile, Is.EqualTo(InputWatch.InputProfile.Switch), "re-adding updates the priority");
        }

        [Test]
        public void ResolversAreOnlyAskedAboutGamepads()
        {
            Keyboard keyboard = AddKeyboard();
            var resolver = new FixedResolver { Profile = InputWatch.InputProfile.PlayStation };
            Watch.AddProfileResolver(resolver);
            int calls = resolver.Calls;

            SetKeys(Key.A);
            Assert.That(Watch.BuildContext(keyboard).InputProfile, Is.EqualTo(InputWatch.InputProfile.KeyboardMouse));
            Assert.That(resolver.Calls, Is.EqualTo(calls));
        }

        [Test]
        public void NonGamepadAnswersAreIgnored()
        {
            AddGamepad();
            LogAssert.Expect(LogType.Warning, new Regex("non-gamepad profile"));
            Watch.AddProfileResolver(new FixedResolver { Profile = InputWatch.InputProfile.KeyboardMouse });

            Assert.That(Watch.CurrentInputType, Is.EqualTo(InputWatch.InputType.Gamepad));
            Assert.That(Watch.CurrentInputProfile, Is.EqualTo(InputWatch.InputProfile.GenericGamepad));
        }

        [Test]
        public void ThrowingResolverIsLoggedAndSkipped()
        {
            AddGamepad();
            Watch.AddProfileResolver(new FixedResolver { Profile = InputWatch.InputProfile.Switch });
            LogAssert.Expect(LogType.Exception, new Regex("boom"));
            Watch.AddProfileResolver(new FixedResolver { Throw = new InvalidOperationException("boom") }, 5);

            Assert.That(Watch.CurrentInputProfile, Is.EqualTo(InputWatch.InputProfile.Switch));
        }

        [Test]
        public void RefreshRequestedWhileResolvingRunsAfterwards()
        {
            AddGamepad();
            var resolver = new FixedResolver { Profile = InputWatch.InputProfile.PlayStation };
            bool requested = false;
            resolver.OnResolve = () =>
            {
                if (requested) return;
                requested = true;
                Watch.RefreshProfiles();
            };

            Watch.AddProfileResolver(resolver);

            Assert.That(resolver.Calls, Is.EqualTo(2), "the deferred refresh asks once more instead of recursing");
            Assert.That(Watch.CurrentInputProfile, Is.EqualTo(InputWatch.InputProfile.PlayStation));
        }

        [Test]
        public void EndlessRefreshRequestsAreCapped()
        {
            AddGamepad();
            var resolver = new FixedResolver { Profile = InputWatch.InputProfile.PlayStation };
            resolver.OnResolve = () => Watch.RefreshProfiles();
            LogAssert.Expect(LogType.Warning, new Regex("kept requesting RefreshProfiles"));

            Watch.AddProfileResolver(resolver);

            Assert.That(resolver.Calls, Is.EqualTo(4));
            Assert.That(Watch.CurrentInputProfile, Is.EqualTo(InputWatch.InputProfile.PlayStation));
        }

        [Test]
        public void NullResolverIsRejected()
        {
            Assert.Throws<ArgumentNullException>(() => Watch.AddProfileResolver(null));
            Assert.That(Watch.RemoveProfileResolver(null), Is.False);
        }

        #endregion

        #region 各类设备最近的上下文

        [Test]
        public void LatestKeepsTheLastDeviceOfEachType()
        {
            var fresh = new InputWatch();
            Assert.That(fresh.GetLatest(InputWatch.InputType.Gamepad).InputProfile, Is.EqualTo(InputWatch.InputProfile.GenericGamepad));
            Assert.That(fresh.GetLatest(InputWatch.InputType.Gamepad).DeviceId, Is.EqualTo(-1));
            Assert.That(fresh.GetLatest(InputWatch.InputType.KeyboardMouse).InputProfile, Is.EqualTo(InputWatch.InputProfile.KeyboardMouse));
            Assert.That(fresh.GetLatest(InputWatch.InputType.Unknown).IsValid, Is.False);

            AddKeyboard();
            SetKeys(Key.A);
            Gamepad pad = AddGamepad();
            Assert.That(Watch.GetLatest(InputWatch.InputType.Gamepad).DeviceId, Is.EqualTo(pad.deviceId));

            int latestEvents = 0;
            Watch.OnLatestChanged += _ => latestEvents++;
            SetKeys(Key.B);
            Assert.That(Watch.CurrentInputType, Is.EqualTo(InputWatch.InputType.KeyboardMouse));
            Assert.That(Watch.GetLatest(InputWatch.InputType.Gamepad).DeviceId, Is.EqualTo(pad.deviceId), "the pad column keeps its device");

            InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.South));
            InputSystem.Update();
            Assert.That(Watch.CurrentInputType, Is.EqualTo(InputWatch.InputType.Gamepad));
            Assert.That(latestEvents, Is.Zero, "switching back to devices already in use changes no column");

            InputSystem.RemoveDevice(pad);
            Assert.That(Watch.CurrentInputType, Is.EqualTo(InputWatch.InputType.KeyboardMouse));
            Assert.That(Watch.GetLatest(InputWatch.InputType.Gamepad).DeviceId, Is.EqualTo(pad.deviceId), "unplugging keeps the last pad's glyphs");
        }

        [Test]
        public void ANewPadChangesTheLatestGamepad()
        {
            AddKeyboard();
            SetKeys(Key.A);
            Gamepad first = AddGamepad();
            InputWatch.InputContext changed = default;
            Watch.OnLatestChanged += context => changed = context;

            Gamepad second = Track(InputSystem.AddDevice<DualShockGamepad>());
            InputSystem.QueueStateEvent(second, new GamepadState().WithButton(GamepadButton.East));
            InputSystem.Update();

            Assert.That(changed.DeviceId, Is.EqualTo(second.deviceId));
            Assert.That(changed.InputProfile, Is.EqualTo(InputWatch.InputProfile.PlayStation));
            Assert.That(Watch.GetLatest(InputWatch.InputType.Gamepad).DeviceId, Is.Not.EqualTo(first.deviceId));
        }

        #endregion

        #region 内置规则与设备身份

        [TestCase(0x054C, 0x0001, InputWatch.InputProfile.PlayStation)]
        [TestCase(0x057E, 0x0001, InputWatch.InputProfile.Switch)]
        [TestCase(0x045E, 0x0001, InputWatch.InputProfile.Xbox)]
        [TestCase(0x28DE, 0x1205, InputWatch.InputProfile.SteamDeck)]
        [TestCase(0x28DE, 0x1102, InputWatch.InputProfile.SteamController)]
        [TestCase(0x28DE, 0x1142, InputWatch.InputProfile.SteamController)]
        [TestCase(0x28DE, 0x11FF, InputWatch.InputProfile.GenericGamepad)]
        public void HidVendorIdsIdentifyTheBrand(int vendorId, int productId, InputWatch.InputProfile expected)
        {
            InputDevice device = AddHidPad(vendorId, productId);

            Assert.That(InputDeviceIdentity.TryGetHidIds(device, out int vendor, out int product), Is.True);
            Assert.That(vendor, Is.EqualTo(vendorId));
            Assert.That(product, Is.EqualTo(productId));
            Assert.That(Watch.BuildContext(device).InputProfile, Is.EqualTo(expected));
        }

        [Test]
        public void SteamDeckEnvironmentClaimsPadsNothingElseIdentifies()
        {
            Watch.IsSteamDeckEnvironment = true;

            Assert.That(Watch.BuildContext(AddGamepad()).InputProfile, Is.EqualTo(InputWatch.InputProfile.SteamDeck));
            Assert.That(Watch.BuildContext(Track(InputSystem.AddDevice<XInputController>())).InputProfile,
                Is.EqualTo(InputWatch.InputProfile.SteamDeck), "Steam Input turns the Deck's own pad into XInput");
            Assert.That(Watch.BuildContext(Track(InputSystem.AddDevice<DualShockGamepad>())).InputProfile,
                Is.EqualTo(InputWatch.InputProfile.PlayStation));
            Assert.That(Watch.BuildContext(AddHidPad(0x045E, 0x0001)).InputProfile, Is.EqualTo(InputWatch.InputProfile.Xbox));
        }

        [Test]
        public void DeviceTypesComeBeforeNames()
        {
            Assert.That(Watch.BuildContext(Track(InputSystem.AddDevice<XInputController>())).InputProfile,
                Is.EqualTo(InputWatch.InputProfile.Xbox));
            Assert.That(Watch.BuildContext(Track(InputSystem.AddDevice<DualShockGamepad>())).InputProfile,
                Is.EqualTo(InputWatch.InputProfile.PlayStation));
        }

        [Test]
        public void XInputSlotComesFromCapabilities()
        {
            InputDevice xinput = Track(InputSystem.AddDevice(new InputDeviceDescription
            {
                interfaceName = InputDeviceIdentity.XInputInterface,
                capabilities = "{\"userIndex\":2,\"type\":1,\"subType\":1}"
            }));

            Assert.That(InputDeviceIdentity.TryGetXInputSlot(xinput, out int slot), Is.True);
            Assert.That(slot, Is.EqualTo(2));
            Assert.That(InputDeviceIdentity.TryGetHidIds(xinput, out _, out _), Is.False);
            Assert.That(InputDeviceIdentity.TryGetXInputSlot(AddHidPad(0x045E, 0x0001), out slot), Is.False);
            Assert.That(slot, Is.EqualTo(-1));
            Assert.That(InputDeviceIdentity.TryGetXInputSlot(null, out _), Is.False);
            Assert.That(InputDeviceIdentity.TryGetHidIds(null, out _, out _), Is.False);
        }

        [Test]
        public void JsonIntegerReaderHandlesTheFormatsDescriptionsUse()
        {
            Assert.That(InputDeviceIdentity.TryReadJsonInt("{\"vendorId\" : 1356, \"productId\":3302}", "\"productId\"", out int value), Is.True);
            Assert.That(value, Is.EqualTo(3302));
            Assert.That(InputDeviceIdentity.TryReadJsonInt("{\"vendorIdX\":5,\"vendorId\":7}", "\"vendorId\"", out value), Is.True);
            Assert.That(value, Is.EqualTo(7), "a longer key with the same prefix is not a match");
            Assert.That(InputDeviceIdentity.TryReadJsonInt("{\"userIndex\":-1}", "\"userIndex\"", out value), Is.True);
            Assert.That(value, Is.EqualTo(-1));
            Assert.That(InputDeviceIdentity.TryReadJsonInt("{\"vendorId\":\"x\"}", "\"vendorId\"", out _), Is.False);
            Assert.That(InputDeviceIdentity.TryReadJsonInt("{\"vendorId\":99999999999}", "\"vendorId\"", out _), Is.False);
            Assert.That(InputDeviceIdentity.TryReadJsonInt("{}", "\"vendorId\"", out _), Is.False);
            Assert.That(InputDeviceIdentity.TryReadJsonInt(null, "\"vendorId\"", out _), Is.False);
        }

        [Test]
        public void CatalogMapsProfilesToDeviceTypes()
        {
            Assert.That(InputProfileCatalog.GetInputType(InputWatch.InputProfile.KeyboardMouse), Is.EqualTo(InputWatch.InputType.KeyboardMouse));
            Assert.That(InputProfileCatalog.GetInputType(InputWatch.InputProfile.Touch), Is.EqualTo(InputWatch.InputType.Touch));
            Assert.That(InputProfileCatalog.GetInputType(InputWatch.InputProfile.SteamDeck), Is.EqualTo(InputWatch.InputType.Gamepad));
            Assert.That(InputProfileCatalog.GetInputType(InputWatch.InputProfile.Unknown), Is.EqualTo(InputWatch.InputType.Unknown));
            Assert.That(InputProfileCatalog.GetInputType((InputWatch.InputProfile)200), Is.EqualTo(InputWatch.InputType.Unknown));
        }

        private InputDevice AddHidPad(int vendorId, int productId)
        {
            return Track(InputSystem.AddDevice(new InputDeviceDescription
            {
                deviceClass = "Gamepad",
                interfaceName = InputDeviceIdentity.HidInterface,
                product = "Test Pad",
                capabilities = "{\"vendorId\":" + vendorId + ",\"productId\":" + productId + "}"
            }));
        }

        #endregion
    }
}
#endif
