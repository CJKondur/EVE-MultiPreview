using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Media;
using EveMultiPreview.Linux;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.LinuxChecks;

/// <summary>S4: the twelve looks on Linux are read from the Windows look files themselves; these checks hold the Linux
/// reading, the shape table, the fonts and the colour picker to the Windows sources, so neither side can drift.</summary>
public sealed class LinuxLooksTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "evemp-linux-looks-" + Guid.NewGuid().ToString("N"));

    public LinuxLooksTests()
    {
        Directory.CreateDirectory(_dir);
        AppPaths.Use(_dir);
        LocalizationService.SetLanguage("en");
    }

    public void Dispose()
    {
        LinuxLooks.DesktopIsLight = () => false;
        LinuxLooks.FollowDesktop(false);
        LinuxLooks.Set(LinuxLooks.DefaultId);
        LocalizationService.SetLanguage("en");
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private static string Repo([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));
    private static string Source(string relative) => File.ReadAllText(Path.Combine(Repo(), relative));
    private static string StyleFile(string id) => Source(Path.Combine("SettingsUi", "Styles", LinuxLook.FileOf(id) + ".xaml"));

    /// <summary>Every literal token of a Windows look file, read by a pattern independent of the Linux reader.</summary>
    private static Dictionary<string, string> WindowsTokens(string id) =>
        Regex.Matches(StyleFile(id), @"^\s*<(?<type>[\w:]+) x:Key=""(?<key>Fx\.[\w.]+)"">(?<text>[^<]*)</\k<type>>", RegexOptions.Multiline)
            .ToDictionary(m => m.Groups["key"].Value, m => m.Groups["text"].Value.Trim());

    [Fact]
    public void TheLooksAreWindowsTwelve_InWindowsOrder()
    {
        var text = Source(Path.Combine("SettingsUi", "Styles", "UiStyles.cs"));
        var ids = Regex.Matches(text, @"public static UiStyle (\w+) \{ get; \} = new\(""(\w+)""").ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value);
        var all = Regex.Match(text, @"IReadOnlyList<UiStyle> All \{ get; \} = new\[\] \{ ([^}]+) \}").Groups[1].Value;
        var windows = all.Split(',', StringSplitOptions.TrimEntries).Select(n => ids[n]).ToList();
        Assert.Equal(12, windows.Count);
        Assert.Equal(windows, LinuxLooks.Ids);
        Assert.Equal("classic", LinuxLooks.Ids[0]);
        Assert.Equal(AppSettings.DefaultUiStyle, LinuxLooks.DefaultId);
    }

    [Fact]
    public void EveryLookHasTheWindowsTokens_WithTheWindowsText()
    {
        foreach (var id in LinuxLooks.Ids)
        {
            var look = LinuxLooks.Find(id);
            var windows = WindowsTokens(id);
            Assert.Equal(95, windows.Count);   // StyleContract: 47 colours and 48 values
            Assert.Equal(windows.Keys.OrderBy(k => k), look.Keys.OrderBy(k => k));
            foreach (var (key, text) in windows) Assert.True(text == look.Text(key), $"{id} {key}: '{look.Text(key)}' is not the Windows '{text}'");
        }
    }

    [Fact]
    public void EveryTokenOfEveryLookReads_AndFillsAResourceDictionary()
    {
        foreach (var id in LinuxLooks.Ids)
        {
            var look = LinuxLooks.Find(id);
            var into = new ResourceDictionary();
            LinuxLooks.Fill(into, look);
            foreach (var key in look.Keys) Assert.True(into.ContainsKey(key), id + " " + key);
            Assert.Equal(look.Colour("Text"), ((ISolidColorBrush)into["Fx.TextBrush"]!).Color);
            Assert.True(into.ContainsKey("Fx.CardBrush") && !into.ContainsKey("Fx.CardColorBrush"), "the Windows brush key of Fx.CardColor");
            Assert.True(into.ContainsKey("Fx.CaptionBrush"));
            Assert.Equal(look.Colour("Bg"), into["ThemeBackgroundColor"]);   // the Simple theme's controls in the look's colours
            Assert.Equal(look.Colour("Accent"), ((ISolidColorBrush)into["ThemeAccentBrush"]!).Color);
            Assert.IsType<FontWeight>(into["Fx.Weight.Title"]);
            Assert.IsType<double>(into["Fx.Size.Body"]);
        }
        // A value read as its Windows text: Classic's 12 px text, its 4 px group box, its 0,3 row padding.
        var classic = LinuxLooks.Find("classic");
        Assert.Equal(12, classic.Number("Size.Body"));
        Assert.Equal(new Avalonia.CornerRadius(4), classic.Radius("Radius"));
        Assert.Equal(new Avalonia.Thickness(0, 3), classic.Thickness("Row.Padding"));
        Assert.Equal(Color.Parse("#FF1A1A2E"), classic.Colour("Bg"));
        Assert.Throws<KeyNotFoundException>(() => classic.Colour("NoSuchColour"));
    }

    /// <summary>The table of what each look draws its own way, derived from the Windows sources: its row (Fx.Card in its
    /// XAML, or the base part its code-behind picks), its on/off control (Fx.ToggleSwitch's BasedOn), whether the control
    /// stands first (Base.Card.CheckFirst), and its section (its own Fx.Section, or the base part it picks).</summary>
    [Fact]
    public void TheShapeTableFollowsTheWindowsLooks()
    {
        foreach (var (id, shape) in LinuxLooks.Table)
        {
            var xaml = StyleFile(id);
            var code = Source(Path.Combine("SettingsUi", "Styles", LinuxLook.FileOf(id) + ".xaml.cs"));
            var card = xaml.Contains("<Style x:Key=\"Fx.Card\"") ? CardShape.Row
                : code.Contains("\"Base.Card.OnPage\"") ? CardShape.OnPage
                : code.Contains("\"Base.Card.InCard\"") ? CardShape.InCard
                : CardShape.Card;
            Assert.True(card == shape.Card, $"{id}: row {shape.Card}, Windows {card}");

            var tag = Regex.Match(xaml, @"x:Key=""Fx\.ToggleSwitch""[^>]*>").Value;
            var basedOn = Regex.Match(tag, @"BasedOn=""\{StaticResource ([\w.]+)\}""");
            // Windows 11 takes Fluent's switch (no Fx.ToggleSwitch); a style of the look's own (High contrast) is the base's switch.
            var toggle = id == "windows11" || tag.Length > 0 && !basedOn.Success || basedOn.Groups[1].Value == "Kit.Check.Switch" ? ToggleShape.Switch : ToggleShape.Check;
            Assert.True(toggle == shape.Toggle, $"{id}: toggle {shape.Toggle}, Windows {toggle} ({basedOn.Groups[1].Value})");
            Assert.True(code.Contains("\"Base.Card.CheckFirst\"") == shape.CheckFirst, id + ": check first");

            bool own = xaml.Contains("<DataTemplate x:Key=\"Fx.Section\"");
            if (!own)
            {
                var section = code.Contains("\"Base.Section.InCard\"") ? SectionShape.InCard : code.Contains("\"Base.Section.Ruled\"") ? SectionShape.Ruled : SectionShape.Plain;
                Assert.True(section == shape.Section, $"{id}: section {shape.Section}, Windows {section}");
            }
            else
            {
                // A section of the look's own: Linux draws it in the shape named for it (the Windows template's comment says which).
                var expected = new Dictionary<string, SectionShape>
                {
                    ["classic"] = SectionShape.Group, ["terminal"] = SectionShape.Group, ["capsule"] = SectionShape.Panel, ["carbon"] = SectionShape.Slashed,
                    ["contrast"] = SectionShape.InCard, ["blueprint"] = SectionShape.Numbered, ["ink"] = SectionShape.Columns,
                };
                Assert.True(expected.TryGetValue(id, out var section), id + " has a section of its own Linux has no shape for");
                Assert.Equal(section, shape.Section);
            }
        }
    }

    [Fact]
    public void TheCarriedFontsAreWindowsEleven_AndEveryLookFontResolves()
    {
        var text = Source(Path.Combine("SettingsUi", "Styles", "BundledFonts.cs"));
        var windows = Regex.Matches(text, @"new\(""(?<name>[^""]+)"", ""(?<folder>\w+)"", new\[\][^\n]*\n\s*""(?<copy>(?:[^""\\]|\\.)*)""\)")
            .Select(m => (m.Groups["name"].Value, m.Groups["folder"].Value, Regex.Unescape(m.Groups["copy"].Value))).ToList();
        Assert.Equal(11, windows.Count);
        Assert.Equal(windows, LinuxFonts.All.Select(f => (f.Name, f.Folder, f.Copyright)).ToList());
        foreach (var family in LinuxFonts.All)
        {
            var folder = Path.Combine(Repo(), "Resources", "Fonts", family.Folder);
            Assert.NotEmpty(Directory.GetFiles(folder, "*.ttf"));
            Assert.Equal(File.ReadAllText(Path.Combine(folder, "OFL.txt")), LinuxFonts.Licence(family));
        }
        foreach (var id in LinuxLooks.Ids)
            foreach (var key in new[] { "Fx.Font", "Fx.TitleFont", "Fx.MonoFont" })
            {
                var written = LinuxLooks.Find(id).Text(key);
                var resolved = LinuxFonts.Resolve(written);
                if (written.Contains('#'))
                {
                    var family = LinuxFonts.All.Single(f => resolved == LinuxFonts.Uri(f.Folder, f.Name));
                    Assert.EndsWith("/" + family.Folder + "/#" + family.Name, written);
                }
                else Assert.True(resolved == null || resolved == LinuxFonts.Monospace, id + " " + key + ": " + resolved);
            }
        Assert.Null(LinuxFonts.Resolve("Segoe UI Variable Text, Segoe UI"));
        Assert.Equal(LinuxFonts.Monospace, LinuxFonts.Resolve("Cascadia Mono, Consolas"));
        Assert.Equal("avares://" + typeof(LinuxFonts).Assembly.GetName().Name + "/Resources/Fonts/Rubik#Rubik",
            LinuxFonts.Resolve("/EVE MultiPreview;component/Resources/Fonts/Rubik/#Rubik"));
    }

    [Fact]
    public void TheLinuxAppEmbedsEveryFontFile()
    {
        var project = Source(Path.Combine("Linux", "EveMultiPreview.Linux.csproj"));
        Assert.Contains(@"<AvaloniaResource Include=""..\Resources\Fonts\**\*.ttf"" Link=""Resources\Fonts\%(RecursiveDir)%(Filename)%(Extension)"" />", project);
        Assert.Contains(@"LogicalName=""Look.%(Filename)%(Extension)""", project);
    }

    [Fact]
    public void APickAndTheDesktopDecideTheLookDrawn()
    {
        int changes = 0;
        Action count = () => changes++;
        LinuxLooks.Changed += count;
        try
        {
            LinuxLooks.DesktopIsLight = () => false;
            LinuxLooks.FollowDesktop(false);
            LinuxLooks.Set("neon");
            Assert.Equal("neon", LinuxLooks.Effective.Id);
            Assert.Equal(1, changes);
            LinuxLooks.Set("neon");
            Assert.Equal(1, changes);   // the same pick again draws nothing
            LinuxLooks.Set("no such look");
            Assert.Equal("classic", LinuxLooks.Current.Id);   // an unknown id is the default, as UiStyles.Find

            LinuxLooks.DesktopIsLight = () => true;
            LinuxLooks.FollowDesktop(true);
            Assert.Equal("daylight", LinuxLooks.Effective.Id);
            Assert.Equal("classic", LinuxLooks.Current.Id);   // the pick is kept
            Assert.True(LinuxLooks.ShowsDesktopTheme);
            Assert.True(UiStyles.ShowsWindowsTheme);   // the shared page's note reads the Linux state
            LinuxLooks.Set("daylight");
            Assert.False(LinuxLooks.ShowsDesktopTheme);   // a pick of Daylight itself hides nothing
            LinuxLooks.DesktopIsLight = () => false;
            Assert.Equal("daylight", LinuxLooks.Effective.Id);
            UiStyles.FollowWindowsTheme(false);
            Assert.False(LinuxLooks.FollowsDesktop);

            var settings = new AppSettings { UiStyle = "ink", UiStyleFollowWindows = false, SettingsUiFontSize = 18 };
            LinuxLooks.ApplySaved(settings);
            Assert.Equal("ink", LinuxLooks.Effective.Id);
            Assert.Equal(1.5, LinuxLooks.Scale(settings));
            Assert.Equal(20 / 12.0, LinuxLooks.Scale(new AppSettings { SettingsUiFontSize = 40 }));
            Assert.Equal(1.0, LinuxLooks.Scale(new AppSettings()));
        }
        finally { LinuxLooks.Changed -= count; }
    }

    [Fact]
    public void LightLooksTakeTheLightVariant()
    {
        Assert.True(LinuxLooks.IsLight(LinuxLooks.Find("daylight")));
        Assert.True(LinuxLooks.IsLight(LinuxLooks.Find("ink")));
        Assert.False(LinuxLooks.IsLight(LinuxLooks.Find("classic")));
        Assert.False(LinuxLooks.IsLight(LinuxLooks.Find("terminal")));
    }

    [Fact]
    public void ThePickerAnswersAsTheWindowsDialog_AndRemembersThePick()
    {
        Assert.Equal("#00AAFF", ColourPicker.Format(Color.Parse("#FF00AAFF")));
        Assert.Equal(Color.FromRgb(0x12, 0x34, 0x56), ColourPicker.Parse("#123456"));
        Assert.Equal(Color.FromRgb(0x12, 0x34, 0x56), ColourPicker.Parse("0x123456"));
        Assert.Null(ColourPicker.Parse("not a colour"));
        Assert.Null(ColourPicker.Parse(null));

        // Win32 COLORREF, 0x00BBGGRR: the Windows dialog's custom colours.
        var red = Color.FromRgb(0xFF, 0, 0);
        var first = ColourPicker.Remember(null, red);
        Assert.Equal(new[] { 0x0000FF }, first);
        var full = Enumerable.Range(1, 16).Select(i => i * 0x010101).ToArray();
        var after = ColourPicker.Remember(full, red);
        Assert.Equal(16, after.Length);
        Assert.Equal(0x0000FF, after[0]);
        Assert.Equal(full[0], after[1]);
        var again = ColourPicker.Remember(after, red);
        Assert.Equal(after, again);   // a colour already there moves first, never twice
    }

    [Fact]
    public void TheLookCardsAreShown_AndTheContrastSwitchIsNot()
    {
        Assert.True(LinuxSupport.Shows("app.look.gallery"));
        Assert.True(LinuxSupport.Shows("app.look.followTheme"));
        Assert.True(LinuxSupport.Shows("app.look.themeOn"));
        Assert.True(LinuxSupport.Shows("app.general.scale"));
        Assert.True(LinuxSupport.Shows("app.about.fonts"));
        Assert.False(LinuxSupport.Shows("app.look.followContrast"));
        Assert.False(LinuxSupport.Shows("app.look.contrastOn"));
        Assert.Contains(EditorIds.LookGallery, LinuxEditors.Ids);
        Assert.Contains(EditorIds.FontLicencesEditor, LinuxEditors.Ids);
        // The Windows words "every window" and "Windows' app theme" are said the Linux way.
        Assert.NotEqual("L.S.app.look.gallery.Desc", LinuxSupport.Key("L.S.app.look.gallery.Desc"));
        Assert.NotEqual("L.Help.app.look.theme.Body", LinuxSupport.Key("L.Help.app.look.theme.Body"));
        Assert.DoesNotContain("Windows", LocalizationService.Str(LinuxSupport.Key("L.S.app.look.followTheme"), ""));
    }
}
