#if INPUTSYSTEM_SUPPORT
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;

namespace AlicizaX.Input.Tests
{
    [TestFixture]
    public sealed class GlyphTests : InputDeviceTestBase
    {
        private const InputWatch.InputProfile KeyboardMouse = InputWatch.InputProfile.KeyboardMouse;

        private GlyphDatabaseBuilder _builder;
        private InputGlyphDatabase _database;

        [TearDown]
        public void TearDownDatabase()
        {
            UXInput.Glyph.SetDatabase(null);
            _builder?.Dispose();
            _builder = null;
            _database = null;
        }

        [Test]
        public void DatabaseFlattensFallbackChainAtBuildTime()
        {
            _builder = new GlyphDatabaseBuilder();
            Sprite south = _builder.CreateSprite("SouthButton");
            _database = _builder.Build(
                null,
                new GlyphProfileSpec
                {
                    Id = "Xbox",
                    Entries = new[]
                    {
                        new GlyphEntrySpec { ControlPaths = new[] { "<Gamepad>/buttonSouth" }, Sprite = south }
                    }
                },
                new GlyphProfileSpec
                {
                    Id = "SteamController",
                    Fallbacks = new[] { "Xbox" }
                },
                new GlyphProfileSpec { Id = "GenericGamepad" });

            Assert.That(_database.TryGetSprite("Xbox", "gamepad/buttonsouth", out Sprite direct), Is.True);
            Assert.That(direct, Is.SameAs(south));

            Assert.That(
                _database.TryGetSprite("SteamController", "gamepad/buttonsouth", out Sprite viaFallback),
                Is.True,
                "a profile must resolve entries through its fallback chain");
            Assert.That(viaFallback, Is.SameAs(south));

            Assert.That(_database.TryGetSprite("GenericGamepad", "gamepad/buttonsouth", out _), Is.False);
        }

        [Test]
        public void MissingGlyphDoesNotPretendToBeAHitButExposesPlaceholder()
        {
            _builder = new GlyphDatabaseBuilder();
            Sprite placeholder = _builder.CreateSprite("Placeholder");
            _database = _builder.Build(placeholder, new GlyphProfileSpec { Id = "Xbox" });

            Assert.That(_database.TryGetSprite("Xbox", "gamepad/buttonsouth", out Sprite sprite), Is.False);
            Assert.That(sprite, Is.Null);
            Assert.That(_database.Placeholder, Is.SameAs(placeholder));

            Assert.That(
                _database.TryGetGlyph("Xbox", "gamepad/buttonsouth", out _, out string tmpName),
                Is.False);
            Assert.That(tmpName, Is.Null);
        }

        [Test]
        public void ProfilesOutsideTheCatalogOnlyServeAsFallbackTargets()
        {
            _builder = new GlyphDatabaseBuilder();
            Sprite shared = _builder.CreateSprite("SharedButton");
            _database = _builder.Build(
                null,
                new GlyphProfileSpec
                {
                    Id = "SharedPad",
                    Entries = new[]
                    {
                        new GlyphEntrySpec { ControlPaths = new[] { "<Gamepad>/buttonSouth" }, Sprite = shared }
                    }
                },
                new GlyphProfileSpec { Id = "Xbox", Fallbacks = new[] { "SharedPad" } });

            Assert.That(_database.TryGetSprite("Xbox", "gamepad/buttonsouth", out Sprite viaShared), Is.True);
            Assert.That(viaShared, Is.SameAs(shared));
            Assert.That(_database.TryGetSprite("SharedPad", "gamepad/buttonsouth", out _), Is.False);
        }

        [Test]
        public void PathWithoutGlyphFallsBackToReadableNameAndLeavesPlaceholderToCaller()
        {
            AddKeyboard();
            _builder = new GlyphDatabaseBuilder();
            Sprite placeholder = _builder.CreateSprite("Placeholder");
            _database = _builder.Build(placeholder, new GlyphProfileSpec { Id = "KeyboardMouse" });
            UXInput.Glyph.SetDatabase(_database);

            InputGlyphInfo info = UXInput.Glyph.Resolve("<Keyboard>/space", KeyboardMouse);
            Assert.That(info.HasGlyph, Is.False);
            Assert.That(info.Sprite, Is.Null, "the placeholder never pretends to be a hit");
            Assert.That(info.SpriteTag, Is.Null);
            Assert.That(info.DisplayName, Is.EqualTo("Space"));
            Assert.That(info.ControlPath, Is.EqualTo("<Keyboard>/space"));
            Assert.That(info.BindingIndex, Is.EqualTo(-1), "path queries have no binding");
            Assert.That(UXInput.Glyph.Placeholder, Is.SameAs(placeholder));
        }

        [Test]
        public void GlyphEntryResolvesToSpriteAndTmpTag()
        {
            _builder = new GlyphDatabaseBuilder();
            Sprite south = _builder.CreateSprite("SouthButton");
            _database = _builder.Build(
                null,
                new GlyphProfileSpec
                {
                    Id = "GenericGamepad",
                    Entries = new[]
                    {
                        new GlyphEntrySpec { ControlPaths = new[] { "<Gamepad>/buttonSouth" }, Sprite = south }
                    }
                });
            UXInput.Glyph.SetDatabase(_database);

            InputGlyphInfo info = UXInput.Glyph.Resolve("<Gamepad>/buttonSouth", InputWatch.InputProfile.GenericGamepad);
            Assert.That(info.HasGlyph, Is.True);
            Assert.That(info.SpriteTag, Is.EqualTo("<sprite name=\"SouthButton\">"));
            Assert.That(info.Sprite, Is.SameAs(south));
        }

        [Test]
        public void ResolveUsesTheRequestedProfileNotTheCurrentDevice()
        {
            AddKeyboard();
            _builder = new GlyphDatabaseBuilder();
            Sprite xbox = _builder.CreateSprite("XboxA");
            Sprite playStation = _builder.CreateSprite("PsCross");
            _database = _builder.Build(
                null,
                new GlyphProfileSpec
                {
                    Id = "Xbox",
                    Entries = new[] { new GlyphEntrySpec { ControlPaths = new[] { "<Gamepad>/buttonSouth" }, Sprite = xbox } }
                },
                new GlyphProfileSpec
                {
                    Id = "PlayStation",
                    Entries = new[] { new GlyphEntrySpec { ControlPaths = new[] { "<Gamepad>/buttonSouth" }, Sprite = playStation } }
                },
                new GlyphProfileSpec { Id = "SteamDeck", Fallbacks = new[] { "Xbox" } });
            UXInput.Glyph.SetDatabase(_database);
            InputAction jump = Action("Jump");
            Asset.Disable();
            jump.AddBinding("<Gamepad>/buttonSouth");
            Asset.Enable();
            Assert.That(UXInput.Watch.CurrentInputType, Is.EqualTo(InputWatch.InputType.KeyboardMouse));

            Assert.That(UXInput.Glyph.Resolve(jump, null, InputWatch.InputProfile.Xbox).Sprite, Is.SameAs(xbox));
            Assert.That(UXInput.Glyph.Resolve(jump, null, InputWatch.InputProfile.PlayStation).Sprite, Is.SameAs(playStation));
            Assert.That(UXInput.Glyph.Resolve(jump, null, InputWatch.InputProfile.SteamDeck).Sprite, Is.SameAs(xbox));
            Assert.That(UXInput.Glyph.Resolve(jump, null, KeyboardMouse).ControlPath, Is.EqualTo("<Keyboard>/space"));
        }

        [Test]
        public void ActionResolveReportsBindingAndGlyph()
        {
            AddKeyboard();
            InputAction jump = Action("Jump");
            _builder = new GlyphDatabaseBuilder();
            Sprite space = _builder.CreateSprite("SpaceButton");
            _database = _builder.Build(
                null,
                new GlyphProfileSpec
                {
                    Id = "KeyboardMouse",
                    Entries = new[]
                    {
                        new GlyphEntrySpec { ControlPaths = new[] { "<Keyboard>/space" }, Sprite = space }
                    }
                });
            UXInput.Glyph.SetDatabase(_database);

            InputGlyphInfo info = UXInput.Glyph.Resolve(jump, null, KeyboardMouse);
            Assert.That(info.BindingIndex, Is.Zero);
            Assert.That(info.ControlPath, Is.EqualTo("<Keyboard>/space"));
            Assert.That(info.Sprite, Is.SameAs(space));
            Assert.That(info.SpriteTag, Is.EqualTo("<sprite name=\"SpaceButton\">"));
            Assert.That(info.DisplayName, Is.Not.Empty);
        }

        [Test]
        public void GlyphKeyNormalizationIsStable()
        {
            Assert.That(UXInput.Glyph.GetGlyphKeyFromControlPath("<Gamepad>/buttonSouth"), Is.EqualTo("gamepad/buttonsouth"));
            Assert.That(UXInput.Glyph.GetGlyphKeyFromControlPath("<Keyboard>/LeftShift"), Is.EqualTo("keyboard/leftshift"));
            Assert.That(UXInput.Glyph.GetGlyphKeyFromControlPath("<Mouse>/leftButton"), Is.EqualTo("mouse/leftbutton"));
            Assert.That(UXInput.Glyph.GetGlyphKeyFromControlPath("<XInputController>/buttonSouth"), Is.EqualTo("gamepad/buttonsouth"));
            Assert.That(UXInput.Glyph.GetGlyphKeyFromControlPath(string.Empty), Is.Empty);
            Assert.That(UXInput.Glyph.GetGlyphKeyFromControlPath("not-a-path"), Is.Empty);
            Assert.That(UXInput.Glyph.GetGlyphKeyFromControlPath("<>/space"), Is.Empty);
            Assert.That(UXInput.Glyph.GetGlyphKeyFromControlPath("<Gamepad>/"), Is.Empty);
        }

        [Test]
        public void DisplayNameAndProfileIdQueriesAreStable()
        {
            AddKeyboard();
            string firstProfileId = UXInput.Watch.CurrentProfileId;
            string secondProfileId = UXInput.Watch.CurrentProfileId;
            Assert.That(secondProfileId, Is.SameAs(firstProfileId), "profile id is a cached string");

            string firstDisplay = UXInput.Glyph.Resolve("<Keyboard>/space", KeyboardMouse).DisplayName;
            string secondDisplay = UXInput.Glyph.Resolve("<Keyboard>/space", KeyboardMouse).DisplayName;
            Assert.That(secondDisplay, Is.SameAs(firstDisplay), "display names are cached");

            string firstKey = UXInput.Glyph.GetGlyphKeyFromControlPath("<Keyboard>/space");
            string secondKey = UXInput.Glyph.GetGlyphKeyFromControlPath("<Keyboard>/space");
            Assert.That(secondKey, Is.SameAs(firstKey), "glyph keys are cached");
        }

        [Test]
        public void ActionDisplayNameUsesCachedBinding()
        {
            AddKeyboard();
            InputAction jump = Action("Jump");

            string first = UXInput.Glyph.Resolve(jump, null, KeyboardMouse).DisplayName;
            string second = UXInput.Glyph.Resolve(jump, null, KeyboardMouse).DisplayName;
            Assert.That(first, Is.Not.Empty);
            Assert.That(second, Is.SameAs(first));
        }

        [Test]
        public void FallbackCyclesTerminateAndReturnNoEntry()
        {
            _builder = new GlyphDatabaseBuilder();
            Sprite unrelated = _builder.CreateSprite("Unrelated");
            _database = _builder.Build(
                null,
                new GlyphProfileSpec { Id = "Xbox", Fallbacks = new[] { "PlayStation" } },
                new GlyphProfileSpec { Id = "PlayStation", Fallbacks = new[] { "Xbox" } },
                // 让图标键存在，回退链才会真的被遍历。
                new GlyphProfileSpec
                {
                    Id = "Switch",
                    Entries = new[] { new GlyphEntrySpec { ControlPaths = new[] { "<Gamepad>/buttonSouth" }, Sprite = unrelated } }
                });

            Assert.That(_database.TryGetSprite("Xbox", "gamepad/buttonsouth", out _), Is.False);
            Assert.That(_database.TryGetSprite("PlayStation", "gamepad/buttonsouth", out _), Is.False);
        }

        [Test]
        public void NearestProfileEntryWinsOverFallback()
        {
            _builder = new GlyphDatabaseBuilder();
            Sprite near = _builder.CreateSprite("NearButton");
            Sprite far = _builder.CreateSprite("FarButton");
            _database = _builder.Build(
                null,
                new GlyphProfileSpec
                {
                    Id = "SteamDeck",
                    Fallbacks = new[] { "Xbox" },
                    Entries = new[]
                    {
                        new GlyphEntrySpec { ControlPaths = new[] { "<Gamepad>/buttonSouth" }, Sprite = near }
                    }
                },
                new GlyphProfileSpec
                {
                    Id = "Xbox",
                    Entries = new[]
                    {
                        new GlyphEntrySpec { ControlPaths = new[] { "<Gamepad>/buttonSouth" }, Sprite = far }
                    }
                });

            Assert.That(_database.TryGetSprite("SteamDeck", "gamepad/buttonsouth", out Sprite specific), Is.True);
            Assert.That(specific, Is.SameAs(near));
            Assert.That(_database.TryGetSprite("Xbox", "gamepad/buttonsouth", out Sprite fallback), Is.True);
            Assert.That(fallback, Is.SameAs(far));
        }

        [Test]
        public void DatabaseLookupIsCaseInsensitive()
        {
            _builder = new GlyphDatabaseBuilder();
            Sprite south = _builder.CreateSprite("SouthButton");
            _database = _builder.Build(
                null,
                new GlyphProfileSpec
                {
                    Id = "Xbox",
                    Entries = new[]
                    {
                        new GlyphEntrySpec { ControlPaths = new[] { "<Gamepad>/buttonSouth" }, Sprite = south }
                    }
                });

            Assert.That(_database.TryGetSprite("xbox", "GAMEPAD/BUTTONSOUTH", out Sprite sprite), Is.True);
            Assert.That(sprite, Is.SameAs(south));
        }

        [Test]
        public void PlaceholderIsOnlyReturnedWhenConfigured()
        {
            _builder = new GlyphDatabaseBuilder();
            _database = _builder.Build(null, new GlyphProfileSpec { Id = "KeyboardMouse" });
            UXInput.Glyph.SetDatabase(_database);

            Assert.That(UXInput.Glyph.Resolve("<Keyboard>/space", KeyboardMouse).Sprite, Is.Null);
            Assert.That(UXInput.Glyph.Placeholder, Is.Null);
            Assert.That(_database.Placeholder, Is.Null);

            UXInput.Glyph.SetDatabase(null);
            Assert.That(UXInput.Glyph.Placeholder, Is.Null, "no database means no placeholder");
        }

        [Test]
        public void NullAndEmptyGlyphQueriesAreSafe()
        {
            AssertEmpty(UXInput.Glyph.Resolve((InputAction)null, null, KeyboardMouse));
            AssertEmpty(UXInput.Glyph.Resolve((string)null, KeyboardMouse));
            AssertEmpty(UXInput.Glyph.Resolve(string.Empty, KeyboardMouse));
            AssertEmpty(default);
            Assert.That(UXInput.Glyph.GetGlyphKeyFromControlPath(null), Is.Empty);
        }

        private static void AssertEmpty(in InputGlyphInfo info)
        {
            Assert.That(info.BindingIndex, Is.EqualTo(-1));
            Assert.That(info.ControlPath, Is.Empty);
            Assert.That(info.DisplayName, Is.Empty);
            Assert.That(info.Sprite, Is.Null);
            Assert.That(info.SpriteTag, Is.Null);
            Assert.That(info.HasGlyph, Is.False);
        }
    }
}
#endif
