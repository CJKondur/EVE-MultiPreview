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

/// <summary>Spec §2, criterion 2, §7.1 "Around", §8.2 and §8.5: Classic around the settings window.</summary>
public class ClassicAroundTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int val, int size);

    private static int Dwm(Window w, int attribute)
    {
        Assert.Equal(0, DwmGetWindowAttribute(new WindowInteropHelper(w).Handle, attribute, out int value, 4));
        return value;
    }

    private static Window OffScreen() => new()
    {
        Left = -10000, Top = -10000, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false, ShowInTaskbar = false,
    };

    /// <summary>The S1 carry: Classic clears the backdrop itself (a switch away from Fluent left Mica on), and colours the
    /// caption with the old window's dark grey; back in Windows 11, Fluent's backdrop is there again.</summary>
    [Fact]
    public void Classic_HasTheOldCaption_AndNoMica() => Sta.Run(() =>
    {
        var window = OffScreen();
        UiStyles.Attach(window);
        window.Show();
        try
        {
            // DWM's system backdrop (attribute 38) exists from Windows 11 22H2 (build 22621): read only there (S3F-I4).
            bool backdrops = Environment.OSVersion.Version.Build >= 22621;
            if (backdrops) Assert.Equal(2, Dwm(window, TitleBar.Backdrop));   // Windows 11: Fluent's Mica, as before
            using (TestStyles.Use(UiStyles.Classic))
            {
                ShellHarness.Pump(50);
                if (backdrops) Assert.Equal(TitleBar.NoBackdrop, Dwm(window, TitleBar.Backdrop));
                Assert.Equal(1, Dwm(window, TitleBar.DarkMode));
                var set = TitleBar.Attributes(UiPalette.Current).ToDictionary(a => a.Attribute, a => a.Value);
                Assert.Equal(0x202020, set[TitleBar.CaptionColour]);
                Assert.Equal(0xFFFFFF, set[TitleBar.TextColour]);
                Assert.Equal(0x5E4A4A, set[TitleBar.BorderColour]);   // #4A4A5E as COLORREF (0x00BBGGRR)
                Assert.Equal(0, set[TitleBar.CornerPreference]);       // round: the system's own
            }
            ShellHarness.Pump(50);
            if (backdrops) Assert.Equal(2, Dwm(window, TitleBar.Backdrop));
        }
        finally { window.Close(); }
    });

    /// <summary>Spec §7.1: Segoe UI for text, the language's family for Chinese, Japanese and Korean (as Windows 11), and a
    /// switch changes a window's font with its look.</summary>
    [Theory]
    [InlineData("en", "Segoe UI", "Segoe UI Variable Text, Segoe UI")]
    [InlineData("ru", "Segoe UI", "Segoe UI Variable Text, Segoe UI")]
    [InlineData("ja", "Yu Gothic UI", "Yu Gothic UI")]
    [InlineData("zh", "Microsoft YaHei UI", "Microsoft YaHei UI")]
    [InlineData("ko", "Malgun Gothic", "Malgun Gothic")]
    public void TheFont_IsTheLooks_AndTheLanguagesForChineseJapaneseKorean(string lang, string classic, string windows11) => Sta.Run(() =>
    {
        var window = OffScreen();
        try
        {
            UiStyles.Attach(window);
            UiFont.Apply(window, lang);
            Assert.Equal(windows11, window.FontFamily.Source);
            Assert.Equal(windows11, UiFont.Of(lang).Source);
            using (TestStyles.Use(UiStyles.Classic))
            {
                Assert.Equal(classic, window.FontFamily.Source);
                Assert.Equal(classic, UiFont.Of(lang).Source);
            }
            Assert.Equal(windows11, window.FontFamily.Source);
        }
        finally { window.Close(); }
    });

    /// <summary>Spec §16, "every surface follows", into Classic: the dialogs, the hub, a new toast, the wheel and the menus
    /// draw Classic's colours and shapes.</summary>
    [Fact]
    public void EverySurface_FollowsIntoClassic() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(ShellHarness.English(), style: UiStyles.Classic);
        var d = UiStyles.Classic.Dictionary;
        Color Of(string key) => (Color)d[key];
        var dialog = h.Show(new ChoiceDialog("T", "B", "Yes thing", "No thing"));
        Assert.Equal(Of("Fx.Bg"), ((SolidColorBrush)dialog.Background).Color);
        var yes = SurfaceHarness.Descendants(dialog).OfType<W.Button>().First();
        Assert.Same(dialog.FindResource("Kit.Button.Box"), ((Style)dialog.FindResource(typeof(W.Button))).BasedOn);
        Assert.Equal(Of("Fx.Button"), Snapshot.PixelAt((FrameworkElement)dialog.Content, yes, offsetX: 3));
        var wheel = h.Show(new QuickSwitchWheel());
        wheel.Populate(new List<string> { "Fixture Alpha" }, _ => "Jita");
        var card = SurfaceHarness.Descendants(wheel).OfType<W.Border>().First(b => b.Width == QuickSwitchLayout.CardWidth);
        Assert.Equal(Of("Fx.CardColor"), ((SolidColorBrush)card.Background).Color);
        var toast = h.Lay(AlertHubVisuals.BuildToast("Fixture Alpha", "attack", Color.FromRgb(0xFF, 0x55, 0x55), "Jita"));
        Assert.Equal(Of("Fx.Flyout"), ((SolidColorBrush)toast.Background).Color);
        Assert.Equal(new CornerRadius(2), ((W.Border)toast).CornerRadius);
        var hub = new AlertHub(new AppSettings());
        try { Assert.Equal(Of("Fx.Flyout"), ((SolidColorBrush)hub.Parts.Bell.Background).Color); }
        finally { hub.Dispose(); }
        var palette = UiPalette.Current;
        Assert.Equal((24.0, 0.0, MenuCheck.Tick, "Segoe UI", true), (palette.MenuRowHeight, palette.MenuRadius, palette.MenuCheck, palette.MenuFont, palette.HubRound));
        Assert.Equal(Of("Fx.Flyout"), FluentPalette.Color("Fx.Flyout"));
    });

    /// <summary>The setup wizard and the alert history in Classic: nothing of WPF's white shows through (a window of a
    /// look without Fluent gets no surface from Fluent's window style).</summary>
    [Fact]
    public void TheWizardAndTheHistory_StandOnTheLooksSurfaces() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(ShellHarness.English(), style: UiStyles.Classic);
        var wizard = h.Show(new SetupWizard(_t.Service));
        var root = (FrameworkElement)wizard.Content;
        var bitmap = Snapshot.Render(root);
        var px = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
        bitmap.CopyPixels(px, bitmap.PixelWidth * 4, 0);
        int white = Enumerable.Range(0, px.Length / 4).Count(i => px[4 * i] > 0xF5 && px[4 * i + 1] > 0xF5 && px[4 * i + 2] > 0xF5);
        Assert.True(white < px.Length / 4 / 20, $"{white} near-white pixels of {px.Length / 4}: a white surface shows");
        Assert.Equal((Color)UiStyles.Classic.Dictionary["Fx.CardColor"], Snapshot.PixelAt(root, root, offsetX: 4));
    });

    /// <summary>Carry of Task 5: a surface (toast, hub, picker, wheel) of a look without Fluent has no Fluent window style to
    /// give it a text colour, so text without a colour of its own would be WPF's black. The look's colour is the surface's
    /// too, and goes again when Windows 11 comes back.</summary>
    [Fact]
    public void EverySurface_HasTheLooksTextColour_InClassic() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(ShellHarness.English(), style: UiStyles.Classic);
        var text = (Color)UiStyles.Classic.Dictionary["Fx.Text"];
        Color Colour(Window w) => ((SolidColorBrush)w.Foreground).Color;
        var wheel = h.Show(new QuickSwitchWheel());
        Assert.Equal(text, Colour(wheel));
        var toast = new AlertToast("Fixture Alpha", "attack", Color.FromRgb(0xFF, 0x55, 0x55), 5);
        var bare = new Window();
        try
        {
            Assert.Equal(text, Colour(toast.Window));
            UiStyles.Attach(bare, StyledAs.Surface);
            Assert.Equal(text, Colour(bare));
            UiStyles.Set(UiStyles.Windows11);
            Assert.Equal(DependencyProperty.UnsetValue, bare.ReadLocalValue(W.Control.ForegroundProperty));
            Assert.Equal(DependencyProperty.UnsetValue, toast.Window.ReadLocalValue(W.Control.ForegroundProperty));
            UiStyles.Set(UiStyles.Classic);
            Assert.Equal(text, Colour(bare));
            Assert.Equal(text, Colour(toast.Window));
        }
        finally { toast.Dispose(); }
    });
}
