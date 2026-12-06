using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using EveMultiPreview.Models;
using EveMultiPreview.SettingsUi;
using EveMultiPreview.Views;
using Button = System.Windows.Controls.Button;
using ButtonBase = System.Windows.Controls.Primitives.ButtonBase;

namespace EveMultiPreview.Tests;

/// <summary>Spec §8.1 and §8.5: every dialog of the settings window is in the look (O17), the confirmation is the app's
/// own dialog (O16), and the title bar takes the look's colours and corners.</summary>
public class DialogsTests
{
    private static readonly string[] OldLook = { "CharacterPickerDialog.xaml", "CopyLayoutDialog.xaml", "LabelEditorWindow.xaml", "LayoutRemapDialog.cs",
        "CharacterPickerDialog.xaml.cs", "CopyLayoutDialog.xaml.cs", "LabelEditorWindow.xaml.cs" };

    /// <summary>The four dialogs the old window still shares with the new one name none of the old window's brushes.</summary>
    [Fact]
    public void TheFourOldLookDialogs_NameNoneOfTheOldBrushes()
    {
        var old = new Regex(@"\{StaticResource (BgDarkBrush|BgPanelBrush|BgBaseBrush|AccentBrush|Accent2Brush|TextPrimaryBrush|TextSecondaryBrush|BorderBrush)\}|FindResource\(""(Bg|Text|Accent|Border)|#FF1a1a2e|0x1a, 0x1a, 0x2e|Brushes\.White|Foreground=""White""|Foreground=""Gray""");
        var found = OldLook.Where(f => old.IsMatch(File.ReadAllText(RepoPaths.File("Views", f)))).ToList();
        Assert.True(found.Count == 0, "old look in: " + string.Join(", ", found));
    }

    [Fact]
    public void EachOldLookDialog_IsDrawnInTheLook() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        using var h = new SurfaceHarness(ShellHarness.English());
        var bg = UiPalette.Current.Colour("Fx.Bg");
        var dialogs = new Window[]
        {
            h.Show(new CharacterPickerDialog("Fixture title", new[] { "Fixture Alpha", "Fixture Bravo Two" })),
            h.Show(new CopyLayoutDialog(new[] { "Default", "Roam" }, "Default")),
            h.Show(new LayoutRemapDialog(null!, new List<LayoutSlot> { new() { Character = "Fixture Alpha" } }, new[] { "Fixture Alpha" })),
        };
        foreach (var dialog in dialogs)
        {
            Assert.True(UiStyles.IsAttached(dialog), dialog.GetType().Name);
            Assert.Equal(bg, ((SolidColorBrush)dialog.Background).Color);
        }
    });

    [Fact]
    public void TheConfirmation_IsOkAndCancel() => Sta.Run(() =>
    {
        foreach (var (label, expected) in new[] { ("OK", (bool?)true), ("Cancel", null) })
        {
            var dialog = new ChoiceDialog("Delete group", "Delete the group 'Fleet'?", "OK")
            {
                Left = -10000, Top = -10000, ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual,
            };
            dialog.Resources.MergedDictionaries.Add(new ResourceDictionary { ["L.S.Shell.Cancel"] = "Cancel" });
            dialog.Show();
            var shown = SurfaceHarness.Descendants(dialog).OfType<Button>().Where(b => b.IsVisible).ToList();
            Assert.Equal(new[] { "OK", "Cancel" }, shown.Select(b => b.Content as string));
            shown.Single(b => (string?)b.Content == label).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Assert.Equal(expected, dialog.Result);
        }
    });

    [Fact]
    public void TheTitleBar_OfWindows11_IsTheSystemsOwn()
    {
        const int systemDefault = unchecked((int)0xFFFFFFFF);
        var attributes = TitleBar.Attributes(UiPalette.Current);
        Assert.Equal(new (int, int)[] { (20, 1), (33, 0), (34, systemDefault), (35, systemDefault), (36, systemDefault) }, attributes);
    }

    /// <summary>A look says "the system's own" with a title bar colour whose alpha is 0; any other colour is set as it is.</summary>
    [Fact]
    public void TheTitleBar_OfALookWithColours_TakesThem() => Sta.Run(() =>
    {
        var style = new Windows11Style();
        style["Fx.CaptionColor"] = System.Windows.Media.Color.FromRgb(0x10, 0x20, 0x30);
        style["Fx.CaptionText"] = System.Windows.Media.Color.FromRgb(0xE0, 0xE1, 0xE2);
        style["Fx.WindowBorder"] = System.Windows.Media.Color.FromArgb(0, 0, 0, 0);
        var attributes = TitleBar.Attributes(UiPalette.From(style));
        Assert.Equal(new (int, int)[] { (20, 1), (33, 0), (34, unchecked((int)0xFFFFFFFF)), (35, 0x302010), (36, 0xE2E1E0) }, attributes);
    });

    [Fact]
    public void Attach_ColoursTheTitleBar_WhenTheWindowHasAHandle() => Sta.Run(() =>
    {
        var applied = new List<Window>();
        void Note(Window w) => applied.Add(w);
        TitleBar.Applied += Note;
        try
        {
            var window = new Window { Left = -10000, Top = -10000, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false, ShowInTaskbar = false };
            UiStyles.Attach(window);
            Assert.Empty(applied);
            new System.Windows.Interop.WindowInteropHelper(window).EnsureHandle();
            Assert.Equal(new[] { window }, applied);
            var surface = new Window { Left = -10000, Top = -10000, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false, ShowInTaskbar = false };
            UiStyles.Attach(surface, StyledAs.Surface);
            new System.Windows.Interop.WindowInteropHelper(surface).EnsureHandle();
            Assert.Equal(new[] { window }, applied);   // a surface has no title bar
        }
        finally { TitleBar.Applied -= Note; }
    });

    /// <summary>Windows 11's dialog frame draws nothing: the window's background is the frame (ruling 6). The parity pass
    /// renders what the frame holds and leans on this.</summary>
    [Fact]
    public void TheDialogFrame_DrawsNothing_InWindows11() => Sta.Run(() =>
    {
        var frame = Assert.IsType<Style>(TestStyles.Resources()["Fx.Dialog"]);
        Assert.Equal(typeof(System.Windows.Controls.Border), frame.TargetType);
        Assert.Empty(frame.Setters);
        Assert.Empty(frame.Triggers);
    });

    /// <summary>S1F-I1: the label editor's colour button takes Fluent's button padding; its glyph must still fit, whole
    /// (it showed a sliver at 32 x 26).</summary>
    [Fact]
    public void TheLabelEditorsColourButton_ShowsItsGlyphWhole() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(ShellHarness.English());
        var dialog = h.Show(new LabelEditorWindow("Fixture Alpha", new AppSettings(), null));
        var button = SurfaceHarness.Descendants(dialog).OfType<Button>().First(b => Equals(b.Content, "🎨"));
        var glyph = SurfaceHarness.Descendants(button).OfType<System.Windows.Controls.TextBlock>().First();
        glyph.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
        var room = new System.Windows.Size(button.ActualWidth - button.Padding.Left - button.Padding.Right - button.BorderThickness.Left - button.BorderThickness.Right,
            button.ActualHeight - button.Padding.Top - button.Padding.Bottom - button.BorderThickness.Top - button.BorderThickness.Bottom);
        Assert.True(room.Width >= glyph.DesiredSize.Width && room.Height >= glyph.DesiredSize.Height,
            $"the glyph needs {glyph.DesiredSize}, the button has {room} inside its padding");
        Assert.True(glyph.ActualWidth >= glyph.DesiredSize.Width - 0.5, $"the glyph is laid out {glyph.ActualWidth} wide, it needs {glyph.DesiredSize.Width}");
    });
}
