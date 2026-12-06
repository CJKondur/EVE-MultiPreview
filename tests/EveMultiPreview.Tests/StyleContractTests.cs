using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using EveMultiPreview.SettingsUi;
using Xunit.Abstractions;
using Color = System.Windows.Media.Color;
using ControlTemplate = System.Windows.Controls.ControlTemplate;

namespace EveMultiPreview.Tests;

/// <summary>Spec §6.4: every look against the contract. Three lists may only shrink: a task that builds, uses or
/// retires a name takes it off the list, and a listed name that is built, used or still there fails here by name.</summary>
public class StyleContractTests
{
    private readonly ITestOutputHelper _out;
    public StyleContractTests(ITestOutputHelper output) => _out = output;

    public static IEnumerable<object[]> Styles => UiStyles.All.Select(s => new object[] { s.Id });

    /// <summary>Names a later task of S1 builds (or S2, for Fx.Preview). A listed name that resolves fails.</summary>
    public static readonly HashSet<string> NotYetBuilt = new(StringComparer.Ordinal)
    {
    };

    private static bool Pending(string name) => NotYetBuilt.Contains(name);

    /// <summary>Names a later task of S2 builds for one look: Classic's windows take the kit, which Tasks 3 and 4 fill. A
    /// listed name that resolves in a window of that look fails; the list may only shrink.</summary>
    public static readonly Dictionary<string, HashSet<string>> NotYetBuiltIn = new(StringComparer.Ordinal)
    {
    };

    [Fact]
    public void NotYetBuiltIn_NamesRegisteredLooksAndContractNames()
    {
        foreach (var (id, names) in NotYetBuiltIn)
        {
            Assert.Contains(UiStyles.All, s => s.Id == id);
            Assert.All(names, n => Assert.Contains(StyleContract.Templates, t => t.Name == n));
        }
    }

    /// <summary>Names that are built and that no source uses yet (plan S1, ruling 11). A listed name that is used fails.</summary>
    public static readonly HashSet<string> NotYetUsed = new(StringComparer.Ordinal)
    {


    };

    /// <summary>Names in use that are not in the contract, each removed by a task of S1. A listed name no longer in use fails.</summary>
    public static readonly HashSet<string> Retiring = new(StringComparer.Ordinal)
    {
    };

    private static bool Own(ResourceDictionary dictionary, object key) => dictionary.Keys.Cast<object>().Any(k => Equals(k, key));

    [Theory]
    [MemberData(nameof(Styles))]
    public void EveryToken_IsInTheStylesOwnDictionary_WithItsType(string id) => Sta.Run(() =>
    {
        var own = UiStyles.Find(id).Dictionary;
        var problems = new List<string>();
        foreach (var name in StyleContract.Colours.Where(n => !Pending(n)))
        {
            if (!Own(own, name)) problems.Add($"`{id}` has no {name}");
            else if (own[name] is not Color) problems.Add($"`{id}`: {name} is a {own[name]?.GetType().Name}, not a Color");
        }
        foreach (var (name, type) in StyleContract.Values.Where(v => !Pending(v.Key)))
        {
            if (!Own(own, name)) problems.Add($"`{id}` has no {name}");
            else if (own[name]?.GetType() != type) problems.Add($"`{id}`: {name} is a {own[name]?.GetType().Name}, not a {type.Name}");
        }
        foreach (var name in NotYetBuilt.Where(StyleContract.IsToken).Where(n => Own(own, n)))
            problems.Add($"`{id}` has {name}: take it off NotYetBuilt");
        Assert.True(problems.Count == 0, string.Join(" | ", problems));
    });

    [Theory]
    [MemberData(nameof(Styles))]
    public void EveryColour_HasAFrozenBrushOfTheSameColour(string id) => Sta.Run(() =>
    {
        var own = UiStyles.Find(id).Dictionary;
        var problems = new List<string>();
        foreach (var name in StyleContract.Colours.Where(n => !Pending(n)))
        {
            var key = StyleContract.BrushKey(name);
            if (!Own(own, key) || own[key] is not SolidColorBrush brush) problems.Add($"`{id}` has no brush {key}");
            else if (!brush.IsFrozen) problems.Add($"`{id}`: {key} is not frozen");
            else if (own[name] is Color colour && brush.Color != colour) problems.Add($"`{id}`: {key} is not the colour of {name}");
        }
        Assert.True(problems.Count == 0, string.Join(" | ", problems));
    });

    /// <summary>Each of the 73 resolves from a window of the look, as the kind the contract says. The 22 standard
    /// controls of a Fluent look are Fluent's own styles; a look without Fluent must give every one of them a style (WPF's
    /// own default theme is never found as a resource). Writes how many of the 73 the look's own dictionary defines
    /// (spec §4, rule 2: read in review).</summary>
    [Theory]
    [MemberData(nameof(Styles))]
    public void EveryTemplate_ResolvesInAWindowOfTheStyle(string id) => Sta.Run(() =>
    {
        var style = UiStyles.Find(id);
        using var look = style == UiStyles.Current ? null : TestStyles.Use(style);
        var window = TestStyles.Window(style);
        try
        {
            var fluent = style.UsesFluent ? TestStyles.FluentIn(window.Resources) : null;
            Assert.True(!style.UsesFluent || fluent != null, $"`{id}` uses Fluent, and its window has no Fluent dictionary");
            var problems = new List<string>();
            foreach (var t in StyleContract.Templates)
            {
                // The 22 from the window's own dictionaries only: TryFindResource would find WPF's own theme too.
                var found = t.Key != null ? window.Resources[t.Key] : window.TryFindResource(t.Name);
                if (NotYetBuilt.Contains(t.Name))
                {
                    if (found != null) problems.Add($"`{id}` has {t.Name}: take it off NotYetBuilt");
                    continue;
                }
                if (NotYetBuiltIn.TryGetValue(id, out var later) && later.Contains(t.Name))
                {
                    if (found != null) problems.Add($"`{id}` has {t.Name}: take it off NotYetBuiltIn");
                    continue;
                }
                string? wrong = t.Kind switch
                {
                    TemplateKind.ImplicitStyle when found is not Style s || s.TargetType != t.Key => "no style",
                    TemplateKind.ImplicitStyle when fluent != null && !ReferenceEquals(found, fluent[t.Key!]) => "not Fluent's style",
                    TemplateKind.Style when found is not Style s || s.TargetType?.Name != t.Target => $"no style for a {t.Target}",
                    TemplateKind.DataTemplate when found is not DataTemplate => "no data template",
                    TemplateKind.ControlTemplate when found is not ControlTemplate c || c.TargetType?.Name != t.Target => $"no control template for a {t.Target}",
                    _ => null,
                };
                if (wrong != null) problems.Add($"`{id}` {t.Name}: {wrong}");
            }
            var own = style.Dictionary;
            _out.WriteLine($"`{id}` overrides {StyleContract.Templates.Count(t => t.Key == null ? Own(own, t.Name) : Own(own, t.Key))} of the 73 templates in its own dictionary");
            Assert.True(problems.Count == 0, string.Join(" | ", problems));
        }
        finally { window.Close(); }
    });

    /// <summary>One key cannot be two things (a colour and a template): the spec named three colours like three templates
    /// (plan S1, ruling 19), and in one window only one of the two can be found.</summary>
    [Fact]
    public void TheContract_NamesEachKeyOnce()
    {
        var names = StyleContract.Colours.Concat(StyleContract.Colours.Select(StyleContract.BrushKey)).Concat(StyleContract.Values.Keys)
            .Concat(StyleContract.Templates.Where(t => t.Key == null).Select(t => t.Name)).Concat(StyleContract.Extra).ToList();
        var twice = names.GroupBy(n => n).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        Assert.True(twice.Count == 0, "named twice: " + string.Join(", ", twice));
    }

    [Theory]
    [MemberData(nameof(Styles))]
    public void TheStyle_DefinesNoFxNameOutsideTheContract(string id) => Sta.Run(() =>
    {
        var strays = UiStyles.Find(id).Dictionary.Keys.OfType<string>()
            .Where(k => k.StartsWith("Fx.", StringComparison.Ordinal) && !StyleContract.AllNames.Contains(k)).ToList();
        Assert.True(strays.Count == 0, $"`{id}` defines names that are not in the contract: " + string.Join(", ", strays));
    });

    private static readonly Regex FxName = new(@"Fx\.[A-Z][A-Za-z0-9]*(?:\.[A-Z][A-Za-z0-9]*)*");
    private static readonly Regex Definition = new(@"x:Key=""Fx\.[^""]*""");
    private static readonly Regex XamlComment = new(@"<!--.*?-->", RegexOptions.Singleline);

    /// <summary>A file's code without its comments: a name in a comment is no use of it.</summary>
    private static string Code(string file)
    {
        var text = File.ReadAllText(file);
        if (file.EndsWith(".xaml", StringComparison.Ordinal)) return XamlComment.Replace(text, "");
        return string.Join("\n", text.Split('\n').Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal)));
    }

    /// <summary>The app's own XAML and C#: not the tests, docs and tools, not the build output. The contract's file names
    /// every name and is left out.</summary>
    public static IEnumerable<string> AppSources()
    {
        // Linux: the Linux app is its own project (Avalonia, X11), not this exe's windows or imports.
        var skip = new[] { "tests", "docs", "tools", "bin", "obj", ".git", ".superpowers", ".claude", "publish", "TestResults", "Linux" };
        return Directory.EnumerateFiles(RepoPaths.Root, "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".xaml", StringComparison.Ordinal) || f.EndsWith(".cs", StringComparison.Ordinal))
            .Where(f => !Path.GetRelativePath(RepoPaths.Root, f).Split(Path.DirectorySeparatorChar).Any(skip.Contains))
            .Where(f => Path.GetFileName(f) != "StyleContract.cs");
    }

    /// <summary>Spec §6.4, checks 5: every Fx name used in the app is in the contract, and every built contract name is
    /// used somewhere (a colour counts as used when its brush is). A definition (x:Key) is not a use.</summary>
    [Fact]
    public void EveryFxNameInTheSources_IsInTheContract_AndEveryContractNameIsUsed()
    {
        var used = new HashSet<string>(StringComparer.Ordinal);
        var where = new Dictionary<string, string>(StringComparer.Ordinal);
        bool cardsByKind = false;
        foreach (var file in AppSources())
        {
            var text = Definition.Replace(Code(file), "");
            cardsByKind |= text.Contains("\"Fx.Card.\" +", StringComparison.Ordinal);
            foreach (Match m in FxName.Matches(text))
                if (used.Add(m.Value)) where[m.Value] = Path.GetRelativePath(RepoPaths.Root, file);
        }
        if (cardsByKind)
            foreach (var t in StyleContract.Templates.Where(t => t.Name.StartsWith("Fx.Card.", StringComparison.Ordinal))) used.Add(t.Name);
        var problems = new List<string>();
        foreach (var name in used.Where(n => !StyleContract.AllNames.Contains(n) && !Retiring.Contains(n)).OrderBy(n => n))
            problems.Add($"{name} is used in {where[name]} and is not in the contract");
        foreach (var name in Retiring.Where(n => !used.Contains(n)))
            problems.Add($"{name} is no longer used: take it off Retiring");
        var contract = StyleContract.Colours.Concat(StyleContract.Values.Keys)
            .Concat(StyleContract.Templates.Where(t => t.Key == null).Select(t => t.Name)).Where(n => !Pending(n));
        foreach (var name in contract)
        {
            bool isUsed = used.Contains(name) || (StyleContract.Colours.Contains(name) && used.Contains(StyleContract.BrushKey(name)));
            if (!isUsed && !NotYetUsed.Contains(name)) problems.Add($"{name} is in the contract and no source uses it");
            if (isUsed && NotYetUsed.Contains(name)) problems.Add($"{name} is used: take it off NotYetUsed");
        }
        Assert.True(problems.Count == 0, string.Join(" | ", problems));
    }
}
