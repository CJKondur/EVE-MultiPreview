using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using EveMultiPreview.Models;
using EveMultiPreview.SettingsUi;
using EveMultiPreview.Views;
using Color = System.Windows.Media.Color;
using W = System.Windows.Controls;

namespace EveMultiPreview.Tests;

/// <summary>UI styles spec §8 and §16, "every surface follows" (plan S3, Task 15): around the settings window, each of the
/// five looks of S3 is drawn as it says, as ClassicAroundTests proves for Classic.</summary>
public class LookAroundTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();

    public static IEnumerable<object[]> Looks => FlatLooksTests.Looks;

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int val, int size);

    private static int Dwm(Window w, int attribute)
    {
        Assert.Equal(0, DwmGetWindowAttribute(new WindowInteropHelper(w).Handle, attribute, out int value, 4));
        return value;
    }

    /// <summary>Spec §8.5: the caption, its text, the edge and the corners are the look's; the caption buttons are dark on a
    /// light caption (Daylight) and light on a dark one; no Mica.</summary>
    [Theory]
    [MemberData(nameof(Looks))]
    public void TheTitleBar_IsTheLooks(string id) => Sta.Run(() =>
    {
        var style = UiStyles.Find(id);
        var d = style.Dictionary;
        using var look = TestStyles.Use(style);
        var window = new Window
        {
            Left = -10000, Top = -10000, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false, ShowInTaskbar = false,
        };
        UiStyles.Attach(window);
        window.Show();
        try
        {
            ShellHarness.Pump(50);
            int ColorRef(string key) { var c = (Color)d[key]; return c.R | (c.G << 8) | (c.B << 16); }
            var set = TitleBar.Attributes(UiPalette.Current).ToDictionary(a => a.Attribute, a => a.Value);
            Assert.Equal(ColorRef("Fx.CaptionColor"), set[TitleBar.CaptionColour]);
            Assert.Equal(ColorRef("Fx.CaptionText"), set[TitleBar.TextColour]);
            Assert.Equal(ColorRef("Fx.WindowBorder"), set[TitleBar.BorderColour]);
            var corners = (WindowCorners)d["Fx.Window.Corners"];
            Assert.Equal(corners == WindowCorners.Round ? 0 : FluentMenu.CornerPreference(corners), set[TitleBar.CornerPreference]);
            Assert.Equal(id == "daylight" ? 0 : 1, Dwm(window, TitleBar.DarkMode));
            if (Environment.OSVersion.Version.Build >= 22621) Assert.Equal(TitleBar.NoBackdrop, Dwm(window, TitleBar.Backdrop));
        }
        finally { window.Close(); }
    });

    /// <summary>What each look's menus and hub are (spec §8.3 and the looks' mocks): row height, corner, check, family,
    /// a round bell. Written out, not read from the look: a guard that compared the palette with the dictionary it is made
    /// from could not fail (S3F-I2a).</summary>
    private static readonly Dictionary<string, (double Row, double Radius, MenuCheck Check, string Font, bool HubRound)> Menus = new()
    {
        ["compact"] = (24, 3, MenuCheck.Tick, "IBM Plex Sans", true),
        ["carbon"] = (30, 0, MenuCheck.Bar, "Saira", false),
        ["daylight"] = (30, 4, MenuCheck.Tick, "Figtree", true),
        ["dusk"] = (32, 8, MenuCheck.Tick, "DM Sans", true),
        ["neon"] = (32, 6, MenuCheck.Tick, "Rubik", true),
    };

    /// <summary>Spec §8.2 and §8.3: the dialogs, the wheel, a new toast, the hub and the menus take the look's colours and
    /// shapes, and the surfaces its text colour.</summary>
    [Theory]
    [MemberData(nameof(Looks))]
    public void EverySurface_FollowsIntoTheLook(string id) => Sta.Run(() =>
    {
        var style = UiStyles.Find(id);
        var d = style.Dictionary;
        Color Of(string key) => (Color)d[key];
        using var h = new SurfaceHarness(ShellHarness.English(), style: style);
        var dialog = h.Show(new ChoiceDialog("T", "B", "Yes thing", "No thing"));
        Assert.Equal(Of("Fx.Bg"), ((SolidColorBrush)dialog.Background).Color);
        Assert.Same(dialog.FindResource("Kit.Button.Round"), ((Style)dialog.FindResource(typeof(W.Button))).BasedOn);
        var wheel = h.Show(new QuickSwitchWheel());
        wheel.Populate(new List<string> { "Fixture Alpha" }, _ => "Jita");
        var card = SurfaceHarness.Descendants(wheel).OfType<W.Border>().First(b => b.Width == QuickSwitchLayout.CardWidth);
        Assert.Equal(Of("Fx.CardColor"), ((SolidColorBrush)card.Background).Color);
        Assert.Equal(Of("Fx.Text"), ((SolidColorBrush)wheel.Foreground).Color);
        var toast = h.Lay(AlertHubVisuals.BuildToast("Fixture Alpha", "attack", Color.FromRgb(0xFF, 0x55, 0x55), "Jita"));
        Assert.Equal(Of("Fx.Flyout"), ((SolidColorBrush)toast.Background).Color);
        Assert.Equal((CornerRadius)d["Fx.FlyoutRadius"], ((W.Border)toast).CornerRadius);
        var expected = Menus[id];
        var hub = new AlertHub(new AppSettings());
        try
        {
            Assert.Equal(Of("Fx.Flyout"), ((SolidColorBrush)hub.Parts.Bell.Background).Color);
            Assert.Equal(new CornerRadius(expected.HubRound ? AlertHubVisuals.BellSize / 2 : 0), hub.Parts.Bell.CornerRadius);
        }
        finally { hub.Dispose(); }
        var palette = UiPalette.Current;
        Assert.Equal(expected, (palette.MenuRowHeight, palette.MenuRadius, palette.MenuCheck, palette.MenuFont, palette.HubRound));
        Assert.Equal(Of("Fx.Flyout"), FluentPalette.Color("Fx.Flyout"));
    });
}
