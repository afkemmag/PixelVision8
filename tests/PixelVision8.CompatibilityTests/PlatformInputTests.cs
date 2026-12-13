using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using PixelVision8.Player;
using Xunit;
using PvButtons = PixelVision8.Player.Buttons;
using XnaButtons = Microsoft.Xna.Framework.Input.Buttons;

namespace PixelVision8.CompatibilityTests;

/// <summary>
///     Pins how MonoGame input structs map onto Pixel Vision 8's Button()/Key()/mouse APIs. The tests
///     construct KeyboardState/GamePadState/MouseState values directly and never call Configure()/Update(),
///     which would poll SDL for real devices. Real device polling, SDL controller databases, dead zones and
///     text-input events are not covered.
/// </summary>
public class PlatformInputTests
{
    private static readonly FieldInfo CurrentKeys =
        typeof(ControllerChip).GetField("_currentKeyboardState", BindingFlags.Instance | BindingFlags.NonPublic)!;

    private static readonly FieldInfo PreviousKeys =
        typeof(ControllerChip).GetField("_previousKeyboardState", BindingFlags.Instance | BindingFlags.NonPublic)!;

    private static readonly PvButtons[] AllButtons = Enum.GetValues<PvButtons>();

    [Fact]
    public void EngineInputEnumsKeepTheirScriptFacingValues()
    {
        // Lua scripts and data.json store these as integers.
        Assert.Equal(new[] { "Up=0", "Down=1", "Left=2", "Right=3", "A=4", "B=5", "Select=6", "Start=7" },
            AllButtons.Select(b => $"{b}={(int)b}"));
        Assert.Equal(new[] { "Down=0", "Released=1" },
            Enum.GetValues<InputState>().Select(s => $"{s}={(int)s}"));

        // Keys is MonoGame's enum, exposed to Lua as the global Keys table and persisted as ints in bios/data.
        var keys = Enum.GetNames<Keys>().Zip(Enum.GetValues<Keys>(), (n, v) => $"{n}={(int)v}").ToArray();
        Assert.Equal(160, keys.Length);
        Assert.Equal(new[] { "Up=38", "Down=40", "Left=37", "Right=39", "A=65", "S=83", "X=88", "C=67" },
            new[] { Keys.Up, Keys.Down, Keys.Left, Keys.Right, Keys.A, Keys.S, Keys.X, Keys.C }.Select(k => $"{k}={(int)k}"));
        Assert.Equal(new[] { "I=73", "K=75", "J=74", "L=76", "OemSemicolon=186", "OemComma=188", "Enter=13", "RightShift=161" },
            new[] { Keys.I, Keys.K, Keys.J, Keys.L, Keys.OemSemicolon, Keys.OemComma, Keys.Enter, Keys.RightShift }
                .Select(k => $"{k}={(int)k}"));
        var actual = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", keys))));
        Assert.True(KeysTableHash == actual, $"Keys enum changed: expected {KeysTableHash}, got {actual}");
    }

    private const string KeysTableHash = "DB709D06588C2346D4CF0351322B385B61854E4123C436DAC39C85650E7AE89A";

    [Fact]
    public void DefaultKeyboardMapsArePinned()
    {
        var chip = new ControllerChip();

        Assert.Equal(new[] { "Up=Up", "Down=Down", "Right=Right", "Left=Left", "Select=A", "Start=S", "A=X", "B=C" },
            chip.GetController(0).KeyboardMap.Select(p => $"{p.Key}={p.Value}"));
        // Player 2 uses I/J/K/L as up/left/down/right, matching DesktopRunner.defaultKeys and the Settings tool.
        // The chip used to have Right=J and Left=L (swapped), and the Desktop runner did not apply the bios map
        // to player 2, so player 2's left/right were reversed in games.
        Assert.Equal(new[]
            {
                "Up=I", "Down=K", "Right=L", "Left=J", "Select=OemSemicolon", "Start=OemComma", "A=Enter",
                "B=RightShift"
            },
            chip.GetController(1).KeyboardMap.Select(p => $"{p.Key}={p.Value}"));
        Assert.Null(chip.GetController(-1));
        Assert.Null(chip.GetController(2));
        Assert.False(chip.GetController(0).IsConnected());
    }

    [Theory]
    [InlineData(false, false, false, false)]
    [InlineData(true, false, false, false)] // pressed this frame: Down is not reported until the next frame
    [InlineData(true, true, true, false)] // held across two frames
    [InlineData(false, true, false, true)] // released this frame
    public void KeyboardDrivesButtonStatesAcrossTwoFrames(bool current, bool previous, bool down, bool released)
    {
        foreach (var (player, map) in new[] { (0, Player1Keys), (1, Player2Keys) })
        foreach (var button in AllButtons)
        {
            var chip = new ControllerChip();
            var key = map[button];
            SetKeyboard(chip, current ? new[] { key } : Array.Empty<Keys>(), previous ? new[] { key } : Array.Empty<Keys>());

            Assert.Equal(down, chip.ButtonDown(button, player));
            Assert.Equal(released, chip.ButtonReleased(button, player));
            // The key only belongs to this player's button.
            foreach (var other in AllButtons.Where(b => b != button))
                Assert.False(chip.ButtonDown(other, player) || chip.ButtonReleased(other, player),
                    $"{key} also triggered {other} for player {player}");
        }
    }

    [Fact]
    public void PlayerMapsDoNotLeakIntoEachOther()
    {
        var chip = new ControllerChip();
        SetKeyboard(chip, new[] { Keys.X, Keys.Enter }, new[] { Keys.X });

        Assert.True(chip.ButtonDown(PvButtons.A, 0));
        Assert.False(chip.ButtonDown(PvButtons.A, 1)); // Enter only pressed this frame
        Assert.False(chip.ButtonDown(PvButtons.A, 2)); // unknown controller ids are ignored
        Assert.False(chip.ButtonReleased(PvButtons.A, -1));
    }

    [Theory]
    [InlineData(XnaButtons.DPadUp, PvButtons.Up)]
    [InlineData(XnaButtons.DPadDown, PvButtons.Down)]
    [InlineData(XnaButtons.DPadLeft, PvButtons.Left)]
    [InlineData(XnaButtons.DPadRight, PvButtons.Right)]
    [InlineData(XnaButtons.A, PvButtons.A)]
    [InlineData(XnaButtons.B, PvButtons.B)]
    [InlineData(XnaButtons.Back, PvButtons.Select)]
    [InlineData(XnaButtons.Start, PvButtons.Start)]
    public void GamePadButtonsMapToEngineButtons(XnaButtons pad, PvButtons expected)
    {
        foreach (var player in new[] { 0, 1 })
        {
            var chip = new ControllerChip();
            SetKeyboard(chip, Array.Empty<Keys>(), Array.Empty<Keys>());
            var controller = chip.GetController(player);

            controller.PreviousState = Pad(pad);
            controller.CurrentState = Pad(pad);
            Assert.True(controller.IsConnected());
            Assert.Equal(AllButtons.Select(b => b == expected), AllButtons.Select(b => chip.ButtonDown(b, player)));
            Assert.All(AllButtons, b => Assert.False(chip.ButtonReleased(b, player)));

            controller.PreviousState = controller.CurrentState;
            controller.CurrentState = Pad();
            Assert.All(AllButtons, b => Assert.False(chip.ButtonDown(b, player)));
            Assert.Equal(AllButtons.Select(b => b == expected), AllButtons.Select(b => chip.ButtonReleased(b, player)));
        }
    }

    [Theory]
    [InlineData(XnaButtons.X)]
    [InlineData(XnaButtons.Y)]
    [InlineData(XnaButtons.LeftShoulder)]
    [InlineData(XnaButtons.RightShoulder)]
    [InlineData(XnaButtons.LeftStick)]
    [InlineData(XnaButtons.BigButton)]
    public void UnmappedGamePadButtonsAndSticksAreIgnored(XnaButtons pad)
    {
        var chip = new ControllerChip();
        SetKeyboard(chip, Array.Empty<Keys>(), Array.Empty<Keys>());
        var controller = chip.GetController(0);
        // Full stick deflection does not emulate the d-pad either.
        controller.PreviousState = controller.CurrentState =
            new GamePadState(new Vector2(-1, 1), new Vector2(1, -1), 1f, 1f, pad);

        Assert.All(AllButtons, b => Assert.False(chip.ButtonDown(b, 0)));
    }

    [Fact]
    public void GameChipButtonRoutesInputStateToTheControllerChip()
    {
        var controllers = new ControllerChip();
        SetKeyboard(controllers, new[] { Keys.S }, new[] { Keys.S, Keys.C });
        var game = new GameChip();
        typeof(AbstractChip).GetField("Player", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(game, new PixelVision { ControllerChip = controllers });

        Assert.True(game.Button(PvButtons.Start));
        Assert.False(game.Button(PvButtons.Start, InputState.Released));
        Assert.True(game.Button(PvButtons.B, InputState.Released));
        Assert.False(game.Button(PvButtons.B));
        Assert.False(game.Button(PvButtons.Start, InputState.Down, 1));
    }

    [Fact]
    public void KeyboardChipReportsHeldReleasedAndJustPressedKeys()
    {
        var chip = new KeyboardInputChip
        {
            currentKeyboardState = new KeyboardState(Keys.Space, Keys.LeftControl),
            previousKeyboardState = new KeyboardState(Keys.Space, Keys.Escape)
        };

        Assert.True(chip.GetKeyDown(Keys.Space));
        Assert.False(chip.GetKeyUp(Keys.Space));
        Assert.False(chip.JustPressed(Keys.Space));

        Assert.False(chip.GetKeyDown(Keys.LeftControl)); // Key() only reports keys held for two frames
        Assert.True(chip.JustPressed(Keys.LeftControl));

        Assert.True(chip.GetKeyUp(Keys.Escape));
        Assert.False(chip.GetKeyDown(Keys.Escape));
        Assert.False(chip.GetKeyDown(Keys.Enter) || chip.GetKeyUp(Keys.Enter) || chip.JustPressed(Keys.Enter));
    }

    [Fact]
    public void KeyboardChipFiltersTextInputCharacters()
    {
        var chip = new KeyboardInputChip();
        foreach (var c in "Az 9~\u001f\u007f\u00a8\u00a9\u00e9\t\n")
            chip.SetInputText(c, Keys.None);

        // Accepts 32..168 except DEL; drops control characters and anything from U+00A9 up.
        Assert.Equal("Az 9~\u00a8", chip.ReadInputString());
        Assert.Equal("", chip.ReadInputString());
    }

    [Fact]
    public void MouseChipMapsButtonsWheelAndScaledPosition()
    {
        var chip = new MouseInputChip
        {
            previousMouseState = new MouseState(0, 0, 120, ButtonState.Pressed, ButtonState.Released,
                ButtonState.Pressed, ButtonState.Released, ButtonState.Released, 10),
            currentMouseState = new MouseState(513, 241, 360, ButtonState.Pressed, ButtonState.Pressed,
                ButtonState.Released, ButtonState.Pressed, ButtonState.Pressed, 4)
        };

        Assert.True(chip.GetMouseButtonDown(0)); // left held
        Assert.False(chip.GetMouseButtonUp(0));
        Assert.False(chip.GetMouseButtonDown(1)); // right released
        Assert.True(chip.GetMouseButtonUp(1));
        Assert.False(chip.GetMouseButtonDown(2)); // middle/X buttons are not exposed
        Assert.False(chip.GetMouseButtonUp(2));

        var wheel = chip.ReadMouseWheel();
        Assert.Equal((-6, 240), (wheel.X, wheel.Y));

        Assert.Equal((513, 241), Xy(chip.ReadMousePosition()));
        chip.MouseScale(2f, 3f);
        Assert.Equal((256, 80), Xy(chip.ReadMousePosition())); // inverse scale, truncated toward zero
        Assert.Equal((-1, 0), Xy(chip.PointToScreen(-3, -2)));
        chip.MouseScale(0.5f, 0.25f);
        Assert.Equal((1026, 964), Xy(chip.ReadMousePosition()));
    }

    private static readonly Dictionary<PvButtons, Keys> Player1Keys = new ControllerChip().GetController(0).KeyboardMap;
    private static readonly Dictionary<PvButtons, Keys> Player2Keys = new ControllerChip().GetController(1).KeyboardMap;

    private static (int, int) Xy(PixelVision8.Player.Point p) => (p.X, p.Y);

    private static GamePadState Pad(params XnaButtons[] buttons) =>
        new(Vector2.Zero, Vector2.Zero, 0f, 0f, buttons);

    private static void SetKeyboard(ControllerChip chip, Keys[] current, Keys[] previous)
    {
        CurrentKeys.SetValue(chip, new KeyboardState(current));
        PreviousKeys.SetValue(chip, new KeyboardState(previous));
    }
}
