using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using EveMultiPreview.SettingsUi;
using EveMultiPreview.Views;

namespace EveMultiPreview.Tests;

/// <summary>Spec §17 S5 item 4 and O26 (plan S5): what Windows 10 lacks, proven with the OS faked, never by changing this
/// PC. Windows 10 has Segoe MDL2 Assets but not Segoe Fluent Icons, may lack Cascadia Mono, and colours a caption only
/// dark or light.</summary>
public class Windows10Tests
{
    public static IEnumerable<object[]> Looks => UiStyles.All.Select(s => new object[] { s.Id });

    [Fact]
    public void TheMenusIconFont_IsSegoeMdl2_WhereWindowsHasNoFluentIcons()
    {
        Assert.Equal("Segoe MDL2 Assets", FluentMenu.IconFontFor(_ => false));
        Assert.Equal("Segoe MDL2 Assets", FluentMenu.IconFontFor(name => name == "Segoe MDL2 Assets"));
        Assert.Equal("Segoe Fluent Icons", FluentMenu.IconFontFor(_ => true));
    }

    /// <summary>A code point written in hexadecimal: an XAML entity, a C# escape (\u, \U, \x), a cast or ConvertFromUtf32.</summary>
    private static readonly Regex Hex = new(@"&#x([0-9A-Fa-f]{4});|\\u([0-9A-Fa-f]{4})|\\U0000([0-9A-Fa-f]{4})|\\x([0-9A-Fa-f]{1,4})|\(char\)\s*0x([0-9A-Fa-f]{4})|ConvertFromUtf32\(\s*0x([0-9A-Fa-f]+)\s*\)");

    /// <summary>A code point written in decimal: an XAML entity, a cast or ConvertFromUtf32 (Task 10 review).</summary>
    private static readonly Regex Decimal = new(@"&#([0-9]{5});|\(char\)\s*([0-9]{5})\b|ConvertFromUtf32\(\s*([0-9]{5})\s*\)");

    /// <summary>Folders that are not the app's own code: the tests, build output and notes.</summary>
    private static readonly string[] NotTheApp = { "tests", "bin", "obj", "docs", "publish", ".git", ".claude", ".superpowers", "TestResults", "node_modules" };

    /// <summary>Every icon the app draws (a code point of the Private Use Area, written as an entity, an escape, a cast or the
    /// character itself, anywhere in the app's code) is a glyph of Segoe MDL2 Assets, so Windows 10 draws it too.</summary>
    [Fact]
    public void EveryIconTheAppDraws_IsInSegoeMdl2Assets() => Sta.Run(() =>
    {
        var where = new Dictionary<int, HashSet<string>>();
        void Add(int codePoint, string file)
        {
            if (codePoint < 0xE000 || codePoint > 0xF8FF) return;
            if (!where.TryGetValue(codePoint, out var files)) where[codePoint] = files = new HashSet<string>();
            files.Add(file);
        }
        var files = Directory.EnumerateFiles(RepoPaths.Root, "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".cs", StringComparison.Ordinal) || f.EndsWith(".xaml", StringComparison.Ordinal))
            .Where(f => !Path.GetRelativePath(RepoPaths.Root, f).Split(Path.DirectorySeparatorChar).Any(NotTheApp.Contains));
        foreach (var file in files)
        {
            var text = File.ReadAllText(file);
            var name = Path.GetRelativePath(RepoPaths.Root, file).Replace('\\', '/');
            foreach (Match m in Hex.Matches(text))
                Add(Convert.ToInt32(m.Groups.Cast<Group>().Skip(1).First(g => g.Success).Value, 16), name);
            foreach (Match m in Decimal.Matches(text))
                Add(int.Parse(m.Groups.Cast<Group>().Skip(1).First(g => g.Success).Value), name);
            foreach (var c in text) Add(c, name);
        }
        Assert.True(where.Count >= 10, $"only {where.Count} icons found: the scan is broken");
        Assert.True(new System.Windows.Media.Typeface("Segoe MDL2 Assets").TryGetGlyphTypeface(out var mdl2),
            "Segoe MDL2 Assets is not installed: every Windows 10 and 11 has it");
        // WPF hands back a substitute's glyphs for a family it lacks: name that cause, not "not in MDL2" (Task 10 review).
        Assert.True(mdl2.Win32FamilyNames.Values.Contains("Segoe MDL2 Assets", StringComparer.OrdinalIgnoreCase),
            "Segoe MDL2 Assets is not installed (WPF gave " + string.Join(", ", mdl2.Win32FamilyNames.Values) + "): every Windows 10 and 11 has it");
        var missing = where.Keys.Where(cp => !mdl2.CharacterToGlyphMap.ContainsKey(cp)).OrderBy(cp => cp)
            .Select(cp => $"U+{cp:X4} ({string.Join(", ", where[cp])})").ToList();
        Assert.True(missing.Count == 0, "not in Segoe MDL2 Assets, so no icon on Windows 10: " + string.Join(" | ", missing));
    });

    /// <summary>Text families every Windows 10 ships.</summary>
    private static readonly HashSet<string> OnWindows10 = new(StringComparer.OrdinalIgnoreCase)
    {
        "Segoe UI", "Consolas", "Courier New", "Arial", "Yu Gothic UI", "Microsoft YaHei UI", "Malgun Gothic",
    };

    /// <summary>Each font token of a look (Fx.Font, Fx.MonoFont, Fx.TitleFont, Fx.Menu.Font) holds a family Windows 10
    /// ships or one the app carries: on a PC without Cascadia Mono, Terminal is in Consolas, never in a substitute. Its icon
    /// font (Fx.IconFont) holds Segoe MDL2 Assets, Windows 10's icons (Task 10 review).</summary>
    [Theory]
    [MemberData(nameof(Looks))]
    public void EveryFontOfALook_HasAFamilyWindows10Has_OrOneTheAppCarries(string id) => Sta.Run(() =>
    {
        var d = UiStyles.Find(id).Dictionary;
        var problems = new List<string>();
        foreach (var key in new[] { "Fx.Font", "Fx.MonoFont", "Fx.TitleFont", "Fx.Menu.Font", "Fx.IconFont" })
        {
            // A look without a token of its own takes the base's (Fx.IconFont, in every look but one that overrides it).
            var chain = (d[key] ?? UiStyles.Base[key]) switch { System.Windows.Media.FontFamily f => f.Source, string s => s, var o => o?.ToString() ?? "" };
            var families = chain.Split(',').Select(n => n.Trim()).Select(n => n.Contains('#') ? n[(n.LastIndexOf('#') + 1)..] : n);
            bool ok = key == "Fx.IconFont"
                ? families.Contains("Segoe MDL2 Assets", StringComparer.OrdinalIgnoreCase)
                : families.Any(n => OnWindows10.Contains(n) || BundledFonts.Find(n) != null);
            if (!ok) problems.Add($"{key} = {chain}");
        }
        Assert.True(problems.Count == 0, $"{id}: no family Windows 10 is sure to have: {string.Join(" | ", problems)}");
    });

    [Fact]
    public void OnWindows10_TheCaptionIsOnlyDarkOrLight_AndNoBackdropIsSet() => Sta.Run(() =>
    {
        Assert.Equal(new[] { (TitleBar.DarkMode, 1) }, TitleBar.Attributes(UiPalette.From(UiStyles.Classic.Dictionary), 19045));
        Assert.Equal(new[] { (TitleBar.DarkMode, 0) }, TitleBar.Attributes(UiPalette.From(UiStyles.Daylight.Dictionary), 19045));
        Assert.Equal(5, TitleBar.Attributes(UiPalette.From(UiStyles.Classic.Dictionary), TitleBar.Windows11Build).Count);
        Assert.Single(TitleBar.Attributes(UiPalette.From(UiStyles.Classic.Dictionary), TitleBar.Windows11Build - 1));   // 21999
        Assert.False(TitleBar.SetsBackdrop(19045));
        Assert.False(TitleBar.SetsBackdrop(TitleBar.Windows11Build));
        Assert.True(TitleBar.SetsBackdrop(TitleBar.BackdropBuild));
        // What Apply sets (Task 10 review: the backdrop gate, through the list Apply walks): no backdrop attribute below
        // 22621, "none" from there for a look without Fluent, never for a Fluent look (WPF's Mica).
        var classic = UiPalette.From(UiStyles.Classic.Dictionary);
        Assert.Equal(new[] { (TitleBar.DarkMode, 1) }, TitleBar.ToApply(classic, usesFluent: false, 19045));
        Assert.DoesNotContain(TitleBar.ToApply(classic, usesFluent: false, TitleBar.BackdropBuild - 1), a => a.Attribute == TitleBar.Backdrop);
        Assert.Contains((TitleBar.Backdrop, TitleBar.NoBackdrop), TitleBar.ToApply(classic, usesFluent: false, TitleBar.BackdropBuild));
        Assert.DoesNotContain(TitleBar.ToApply(UiPalette.From(UiStyles.Windows11.Dictionary), usesFluent: true, 26300), a => a.Attribute == TitleBar.Backdrop);
    });

    /// <summary>The menus send their corner and edge attributes (33, 34) only where Windows has them (Task 10 review).</summary>
    [Fact]
    public void OnWindows10_TheMenusSendNoCornerAttributes()
    {
        Assert.False(FluentMenu.RoundsCorners(19045));
        Assert.False(FluentMenu.RoundsCorners(TitleBar.Windows11Build - 1));
        Assert.True(FluentMenu.RoundsCorners(TitleBar.Windows11Build));
    }
}
