using System.Linq;
using System.Windows;
using System.Windows.Media;
using EveMultiPreview.SettingsUi;
using FontFamily = System.Windows.Media.FontFamily;
using W = System.Windows.Controls;

namespace EveMultiPreview.Tests;

/// <summary>UI styles spec §7.5 and §13 (plan S4, Task 14): Terminal keeps its mono family first in Chinese, Japanese and
/// Korean, the language's family after it; its cell is the first installed family's (Consolas without Cascadia); its
/// columns line up in Japanese.</summary>
public class TerminalFontTests
{
    [Fact]
    public void InJapanese_TerminalKeepsItsMonoFirst_ThenTheLanguagesFamily_Windows11AsBefore() => Sta.Run(() =>
    {
        try
        {
            UiStyles.UseLanguage("ja");
            var terminal = (FontFamily)UiStyles.Terminal.Dictionary["Fx.Font"];
            Assert.Equal("Cascadia Mono, Cascadia Code, Consolas, Yu Gothic UI, Segoe UI", terminal.Source);
            Assert.Equal(terminal.Source, ((FontFamily)UiStyles.Terminal.Dictionary["Fx.MonoFont"]).Source);
            Assert.Equal("Yu Gothic UI", ((FontFamily)UiStyles.Windows11.Dictionary["Fx.Font"]).Source);
            UiStyles.UseLanguage("en");
            Assert.Equal("Cascadia Mono, Cascadia Code, Consolas", ((FontFamily)UiStyles.Terminal.Dictionary["Fx.Font"]).Source);
        }
        finally { UiStyles.UseLanguage("en"); }
    });

    private static double Advance(string family)
    {
        var typeface = new Typeface(new FontFamily(family), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        Assert.True(typeface.TryGetGlyphTypeface(out var glyphs), family + " is installed (Windows ships Consolas)");
        return glyphs.AdvanceWidths[glyphs.CharacterToGlyphMap['0']] * TerminalStyle.TextSize;
    }

    /// <summary>The cell is the first family of the chain that Windows has: Consolas' when Cascadia is missing; 0.6 em when
    /// none is; the metrics follow the cell.</summary>
    [Fact]
    public void TheCell_IsTheFirstInstalledFamilysAdvance_ConsolasWithoutCascadia() => Sta.Run(() =>
    {
        double consolas = Advance("Consolas");
        Assert.Equal(consolas, TerminalStyle.CellOf(new FontFamily("No Such Family Fixture, Consolas")), 3);
        Assert.Equal(consolas, TerminalStyle.CellOf(new FontFamily("Consolas")), 3);
        Assert.Equal(0.6 * TerminalStyle.TextSize, TerminalStyle.CellOf(new FontFamily("No Such Family Fixture")), 3);
        var look = new ResourceDictionary();
        TerminalStyle.Cells(look, consolas);
        Assert.Equal(28 * consolas, (double)look["Fx.Nav.Width"], 3);
        Assert.Equal(50 * consolas, (double)look["Fx.Label.Width"], 3);
        Assert.Equal(4 * consolas, (double)look["Look.BoxColumn"], 3);
        Assert.Equal(20 * consolas, (double)look["Terminal.SliderWidth"], 3);
    });

    /// <summary>In Japanese the look keeps Cascadia Mono as its own family, ahead of Yu Gothic UI (the last check, the one
    /// that fails without Look.OwnFamily); the labels start at their column and the controls at theirs (cell multiples,
    /// which hold in any font).</summary>
    [Fact]
    public void InJapanese_TheTextStaysInCascadiaMono_AndTheColumnsLineUp() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        using var h = new ShellHarness(t.Service, ShellHarness.Language("ja"), style: UiStyles.Terminal, fontLanguage: "ja");
        // The window takes the look's font by reference, as the app's does (SettingsShell: UiFont.Apply); the harness's
        // fontLanguage pins Windows 11's family on it.
        UiFont.Apply(h.Shell, "ja");
        h.Open("alerts.sounds");
        var texts = SurfaceHarness.Descendants(h.Root).OfType<W.TextBlock>().Where(x => x.IsVisible).ToList();
        var enabled = texts.First(x => Loc.GetKey(x) == "L.S.alerts.sounds.enabled");
        var volume = texts.First(x => Loc.GetKey(x) == "L.S.alerts.sounds.volume");
        double Left(FrameworkElement e) => e.TransformToAncestor(h.Root).Transform(new System.Windows.Point()).X;
        Assert.True(Math.Abs(Left(enabled) - Left(volume)) < 2, "the labels stand in one column of cells");
        var slider = SurfaceHarness.Descendants(h.Root).OfType<W.Slider>().First(s => s.IsVisible);
        Assert.Equal((double)UiStyles.Terminal.Dictionary["Fx.Label.Width"], Left(slider) - Left(volume), 1.5);
        Assert.StartsWith("Cascadia Mono", ((FontFamily)UiStyles.Terminal.Dictionary["Fx.Font"]).Source);
    });
}
