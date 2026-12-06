using System.Linq;
using System.Windows;
using EveMultiPreview.SettingsUi;
using FontFamily = System.Windows.Media.FontFamily;
using W = System.Windows.Controls;

namespace EveMultiPreview.Tests;

/// <summary>UI styles spec §13 (plan S3, Task 9): the font chain. A family the app carries comes first, then the
/// language's family for Chinese, Japanese and Korean, then Segoe UI; a family of Windows gives way to the language's
/// family whole, as before S3; a look's font tokens follow the language; the title is upright in those three languages;
/// the page's title and the section headings are drawn in the look's title font.</summary>
public class FontChainTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();

    private static FontFamily Bundled(string name) => BundledFonts.FamilyOf(BundledFonts.Find(name)!);

    [Theory]
    [InlineData("en", "./Resources/Fonts/Figtree/#Figtree")]
    [InlineData("ru", "./Resources/Fonts/Figtree/#Figtree")]
    [InlineData("ja", "./Resources/Fonts/Figtree/#Figtree, Yu Gothic UI, Segoe UI")]
    [InlineData("zh", "./Resources/Fonts/Figtree/#Figtree, Microsoft YaHei UI, Segoe UI")]
    [InlineData("ko", "./Resources/Fonts/Figtree/#Figtree, Malgun Gothic, Segoe UI")]
    public void ABundledFamily_ComesFirst_ThenTheLanguages(string lang, string chain)
    {
        var family = Bundled("Figtree");
        var chained = UiFont.Chain(family, lang);
        Assert.Equal(chain, chained.Source);
        Assert.Equal(family.BaseUri, chained.BaseUri);
    }

    [Theory]
    [InlineData("en", "Segoe UI Variable Text, Segoe UI")]
    [InlineData("ja", "Yu Gothic UI")]
    [InlineData("zh", "Microsoft YaHei UI")]
    [InlineData("ko", "Malgun Gothic")]
    public void AWindowsFamily_GivesWayToTheLanguagesFamily_AsBefore(string lang, string chain) =>
        Assert.Equal(chain, UiFont.Chain(new FontFamily("Segoe UI Variable Text, Segoe UI"), lang).Source);

    /// <summary>A look's tokens follow the language, both ways; its slant is off in Japanese.</summary>
    [Fact]
    public void ALooksFontTokens_FollowTheLanguage() => Sta.Run(() =>
    {
        var look = ProbeStyle.Like("t-chain", usesFluent: false, d =>
        {
            d["Fx.Font"] = Bundled("Figtree");
            d["Fx.TitleFont"] = Bundled("Saira Condensed");
            d["Fx.Style.Title"] = FontStyles.Italic;
        });
        var d = look.Dictionary;
        Assert.Equal("./Resources/Fonts/Figtree/#Figtree", ((FontFamily)d["Fx.Font"]).Source);
        UiStyles.UseLanguage("ja");
        Assert.Equal("./Resources/Fonts/Figtree/#Figtree, Yu Gothic UI, Segoe UI", ((FontFamily)d["Fx.Font"]).Source);
        Assert.Equal("./Resources/Fonts/SairaCondensed/#Saira Condensed, Yu Gothic UI, Segoe UI", ((FontFamily)d["Fx.TitleFont"]).Source);
        Assert.Equal(FontStyles.Normal, d["Fx.Style.Title"]);
        UiStyles.UseLanguage("en");
        Assert.Equal("./Resources/Fonts/Figtree/#Figtree", ((FontFamily)d["Fx.Font"]).Source);
        Assert.Equal(FontStyles.Italic, d["Fx.Style.Title"]);
    });

    /// <summary>A window's font follows a change of language through its reference (UiFont.Apply).</summary>
    [Fact]
    public void AWindowsFont_FollowsTheLanguage() => Sta.Run(() =>
    {
        var look = ProbeStyle.Like("t-chain-window", usesFluent: false, d => d["Fx.Font"] = Bundled("Rubik"));
        using var use = TestStyles.Use(look);
        var window = TestStyles.Window(UiStyles.Current);
        try
        {
            UiFont.Apply(window, "en");
            Assert.Equal("./Resources/Fonts/Rubik/#Rubik", window.FontFamily.Source);
            UiFont.Apply(window, "ko");
            Assert.Equal("./Resources/Fonts/Rubik/#Rubik, Malgun Gothic, Segoe UI", window.FontFamily.Source);
            Assert.Equal("./Resources/Fonts/Rubik/#Rubik, Malgun Gothic, Segoe UI", UiFont.Of("ko").Source);
        }
        finally { window.Close(); UiStyles.UseLanguage("en"); }
    });

    /// <summary>The page's title and a section's heading are drawn in the look's title font; the text in its font.</summary>
    [Fact]
    public void TheTitleAndTheHeadings_AreInTheTitleFont() => Sta.Run(() =>
    {
        var look = ProbeStyle.Like("t-chain-title", usesFluent: false, d => d["Fx.TitleFont"] = Bundled("Saira Condensed"));
        using var h = new ShellHarness(_t.Service, ShellHarness.English(), style: look);
        h.Open("alerts.sounds");
        var texts = SurfaceHarness.Descendants(h.Root).OfType<W.TextBlock>().Where(t => t.IsVisible).ToList();
        var title = texts.First(t => t.FontSize == (double)look.Dictionary["Fx.Size.Title"]);
        var heading = texts.First(t => Loc.GetKey(t) == "L.S.Sec.alerts.sounds.main");
        Assert.EndsWith("#Saira Condensed", title.FontFamily.Source);
        Assert.EndsWith("#Saira Condensed", heading.FontFamily.Source);
    });

    /// <summary>A look of Windows' own fonts is what it was before S3 in every language: the key-label font is never the
    /// language's family, the text and the title are the language's family alone.</summary>
    [Theory]
    [InlineData("windows11", "zh", "Microsoft YaHei UI", "Cascadia Mono, Consolas")]
    [InlineData("windows11", "ja", "Yu Gothic UI", "Cascadia Mono, Consolas")]
    [InlineData("windows11", "ko", "Malgun Gothic", "Cascadia Mono, Consolas")]
    [InlineData("classic", "zh", "Microsoft YaHei UI", "Segoe UI")]
    [InlineData("classic", "ja", "Yu Gothic UI", "Segoe UI")]
    [InlineData("classic", "ko", "Malgun Gothic", "Segoe UI")]
    public void AWindowsLooksFonts_AreAsBeforeS3_InEveryLanguage(string id, string lang, string text, string mono) => Sta.Run(() =>
    {
        var d = UiStyles.Find(id).Dictionary;
        try
        {
            UiFont.Localize(d, lang);
            Assert.Equal(text, ((FontFamily)d["Fx.Font"]).Source);
            Assert.Equal(text, ((FontFamily)d["Fx.TitleFont"]).Source);
            Assert.Equal(mono, ((FontFamily)d["Fx.MonoFont"]).Source);
        }
        finally { UiFont.Localize(d, "en"); }
    });

    private static DynamicResourceExtension? FontSetter(Style? style)
    {
        for (; style != null; style = style.BasedOn)
            foreach (var s in style.Setters.OfType<Setter>())
                if (s.Property == W.TextBlock.FontFamilyProperty) return s.Value as DynamicResourceExtension;
        return null;
    }

    /// <summary>The page's title, the breadcrumb and Compact's title take the look's title font (not the text font).</summary>
    [Theory]
    [InlineData("base", "Fx.PageTitle")]
    [InlineData("base", "Fx.Breadcrumb")]
    [InlineData("compact", "Compact.Title")]
    public void TheOtherTitleStyles_AreInTheTitleFont(string where, string key)
    {
        var resources = where == "base" ? UiStyles.Base : UiStyles.Find(where).Dictionary;
        Assert.Equal("Fx.TitleFont", FontSetter((Style)resources[key])?.ResourceKey);
    }
}
