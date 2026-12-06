using System.Collections.Generic;
using System.Linq;
using EveMultiPreview.SettingsUi;
using Xunit.Abstractions;
using Color = System.Windows.Media.Color;

namespace EveMultiPreview.Tests;

/// <summary>UI styles spec §2, criterion 4, and §7.13: every text-on-surface pair the app composes reaches 4.5 to 1 in
/// every look, computed from the look's own colours. Switched-off text is reported, not required.</summary>
public class StyleContrastTests
{
    private readonly ITestOutputHelper _out;
    public StyleContrastTests(ITestOutputHelper output) => _out = output;

    /// <summary>The 35 pairs: text, notes, navigation, title, section, link, value, icon, button, accent, status, badge and
    /// caption, each on every surface it sits on.</summary>
    public static readonly (string Text, string On)[] Pairs =
    {
        ("Fx.Text", "Fx.Bg"), ("Fx.Text", "Fx.CardColor"), ("Fx.Text", "Fx.CardHover"), ("Fx.Text", "Fx.Control"),
        ("Fx.Text", "Fx.Flyout"), ("Fx.Text", "Fx.Header"), ("Fx.Text", "Fx.AccentSoft"),
        ("Fx.TextSecondary", "Fx.Bg"), ("Fx.TextSecondary", "Fx.CardColor"), ("Fx.TextSecondary", "Fx.Flyout"), ("Fx.TextSecondary", "Fx.Header"),
        ("Fx.NavText", "Fx.Nav"), ("Fx.NavText", "Fx.NavHover"), ("Fx.NavTextSecondary", "Fx.Nav"), ("Fx.NavSelectedText", "Fx.NavSelected"),
        ("Fx.Title", "Fx.Bg"), ("Fx.SectionText", "Fx.Bg"), ("Fx.SectionText", "Fx.Header"),
        ("Fx.Link", "Fx.Bg"), ("Fx.Link", "Fx.CardColor"), ("Fx.ValueText", "Fx.Bg"), ("Fx.ValueText", "Fx.CardColor"),
        ("Fx.Icon", "Fx.Bg"), ("Fx.Icon", "Fx.CardColor"),
        ("Fx.ButtonText", "Fx.Button"), ("Fx.ButtonText", "Fx.ButtonHover"), ("Fx.OnAccent", "Fx.Accent"),
        ("Fx.Critical", "Fx.Bg"), ("Fx.Critical", "Fx.CardColor"), ("Fx.Warning", "Fx.Bg"), ("Fx.Warning", "Fx.CardColor"),
        ("Fx.InfoColor", "Fx.Bg"), ("Fx.InfoColor", "Fx.CardColor"), ("Fx.OnAlertBadge", "Fx.AlertBadge"),
        ("Fx.CaptionText", "Fx.CaptionColor"),
    };

    /// <summary>WCAG's contrast ratio of two opaque colours.</summary>
    public static double Ratio(Color a, Color b)
    {
        double la = Luminance(a), lb = Luminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    /// <summary>WCAG's relative luminance of an opaque colour (0 black, 1 white).</summary>
    public static double Luminance(Color c)
    {
        static double Channel(byte v)
        {
            double x = v / 255.0;
            return x <= 0.04045 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
    }

    [Fact]
    public void ThePairs_AreThirtyFive_OfContractColours()
    {
        Assert.Equal(35, Pairs.Distinct().Count());
        Assert.All(Pairs, p => Assert.True(StyleContract.Colours.Contains(p.Text) && StyleContract.Colours.Contains(p.On), p.ToString()));
        Assert.Equal(21.0, Ratio(Color.FromRgb(0, 0, 0), Color.FromRgb(255, 255, 255)), 3);
    }

    /// <summary>A colour whose alpha is 0 is "the system's own" (Windows 11's title bar, S1-4): Windows picks it, and its
    /// pair is not the look's to check.</summary>
    [Theory]
    [MemberData(nameof(StyleContractTests.Styles), MemberType = typeof(StyleContractTests))]
    public void EveryPair_ReachesFourAndAHalfToOne(string id) => Sta.Run(() =>
    {
        var look = UiStyles.Find(id).Dictionary;
        Color Of(string key) => (Color)look[key];
        var (checkedPairs, low) = Check(Of, Pairs);
        _out.WriteLine($"`{id}`: {checkedPairs.Count} pairs, lowest {checkedPairs[0].Text} on {checkedPairs[0].On} {checkedPairs[0].Ratio:F2}; "
                       + $"switched-off text on the page {Ratio(Of("Fx.TextDisabled"), Of("Fx.Bg")):F2} (reported only)");
        Assert.True(low.Count == 0, $"`{id}` below 4.5 to 1: " + string.Join(", ", low));
    });

    /// <summary>The pairs a look's colours are checked on (alpha 0, the system's own, is not the look's), lowest first, and
    /// those below 4.5 to 1, by name.</summary>
    private static (List<(string Text, string On, double Ratio)> Checked, List<string> Low) Check(Func<string, Color> of, IEnumerable<(string Text, string On)> pairs)
    {
        var checkedPairs = pairs.Where(p => of(p.Text).A != 0 && of(p.On).A != 0)
            .Select(p => (p.Text, p.On, Ratio: Ratio(of(p.Text), of(p.On)))).OrderBy(p => p.Ratio).ToList();
        return (checkedPairs, checkedPairs.Where(p => p.Ratio < 4.5).Select(p => $"{p.Text} on {p.On}: {p.Ratio:F2}").ToList());
    }

    /// <summary>Text under the pointer (plan S3, the S2 carry): a hovered row's notes, link, value and status words, and a
    /// hovered navigation page's name; and the critical word on a hovered button (a destructive button's label) and on a
    /// pointed dropdown or menu item (fix round D of plan S4: Ink's hover drew it at 3.70 to 1). None of the 35: those hold
    /// the resting colours.</summary>
    public static readonly (string Text, string On)[] HoverPairs =
    {
        ("Fx.TextSecondary", "Fx.CardHover"), ("Fx.Link", "Fx.CardHover"), ("Fx.ValueText", "Fx.CardHover"),
        ("Fx.Critical", "Fx.CardHover"), ("Fx.Warning", "Fx.CardHover"), ("Fx.NavTextSecondary", "Fx.NavHover"),
        ("Fx.Critical", "Fx.ButtonHover"), ("Fx.Critical", "Fx.AccentSoft"),
    };

    /// <summary>A look's pair under the pointer that is below 4.5 to 1 in the look's mock-up itself, with why it is
    /// accepted for now ("look|text on surface"). Anything not listed must reach 4.5 to 1. Classic's (IDEAS P100): its
    /// side-bar and card hover shades stay recognisably the old window's, so these reach 3 to 1 (checked in
    /// <see cref="Classic_HoverAndSelected_ReachThreeToOne"/>), not 4.5.</summary>
    public static readonly Dictionary<string, string> HoverGaps = new(StringComparer.Ordinal)
    {
        ["classic|Fx.NavTextSecondary on Fx.NavHover"] = "a hover lighter than the navy, 3 to 1; 4.5 would leave no visible hover",
        ["classic|Fx.Critical on Fx.CardHover"] = "a hover lighter than the card, 3 to 1; 4.5 would leave no visible hover",
        ["classic|Fx.Critical on Fx.AccentSoft"] = "the soft accent is the hover colour in Classic",
        ["classic|Fx.Critical on Fx.ButtonHover"] = "a destructive label on Classic's light grey button: 2.76 on hover, 2.38 at rest; Fx.Critical is not a hover token (owner decision owed)",
    };

    /// <summary>The Classic pairs below 3 to 1 that are not the hover and selected shades' to fix (see <see cref="HoverGaps"/>).</summary>
    private static readonly HashSet<string> ClassicBelowThree = new(StringComparer.Ordinal) { "Fx.Critical on Fx.ButtonHover" };

    /// <summary>Looks that draw a destructive button's label in the button's own text colour and mark it with a Fx.Critical
    /// edge (owner's decision 2026-10-17: Neon): look id -> the colour the label has instead of Fx.Critical on a button
    /// surface. The edge is checked in <see cref="Neon_TheRedEdge_IsSeenAgainstThePage"/>.</summary>
    public static readonly Dictionary<string, string> DestructiveLabel = new(StringComparer.Ordinal)
    {
        ["neon"] = "Fx.ButtonText",
    };

    [Fact]
    public void TheHoverPairs_AreEight_NoneOfTheThirtyFive() =>
        Assert.True(HoverPairs.Distinct().Count() == 8 && !HoverPairs.Any(Pairs.Contains));

    /// <summary>Every look reaches 4.5 to 1 under the pointer too, except the pairs listed in <see cref="HoverGaps"/>
    /// (Classic's, which reach 3 to 1: IDEAS P100).</summary>
    [Theory]
    [MemberData(nameof(StyleContractTests.Styles), MemberType = typeof(StyleContractTests))]
    public void EveryHoverPair_ReachesFourAndAHalfToOne(string id) => Sta.Run(() =>
    {
        var look = UiStyles.Find(id).Dictionary;
        Color Of(string key) => (Color)look[key];
        string LabelOf(string text, string on) =>
            text == "Fx.Critical" && on == "Fx.ButtonHover" && DestructiveLabel.TryGetValue(id, out var own) ? own : text;
        var pairs = HoverPairs.Where(p => Of(p.Text).A != 0 && Of(p.On).A != 0)
            .Select(p => (Text: LabelOf(p.Text, p.On), p.On, Ratio: Ratio(Of(LabelOf(p.Text, p.On)), Of(p.On)))).OrderBy(p => p.Ratio).ToList();
        var low = pairs.Where(p => p.Ratio < 4.5 && !HoverGaps.ContainsKey($"{id}|{p.Text} on {p.On}"))
            .Select(p => $"{p.Text} on {p.On}: {p.Ratio:F2}").ToList();
        _out.WriteLine($"`{id}` under the pointer: lowest {pairs[0].Text} on {pairs[0].On} {pairs[0].Ratio:F2}"
                       + (low.Count > 0 ? "; below 4.5: " + string.Join(", ", low) : ""));
        Assert.True(low.Count == 0, $"`{id}` below 4.5 to 1 under the pointer: " + string.Join(", ", low));
    });

    /// <summary>IDEAS P100: Classic's hovered and selected rows are readable. Every hover pair, and the side bar's notes on
    /// the selected page, reach 3 to 1 (each ratio is written to the output). The destructive label on the light button is
    /// the one pair left out (<see cref="ClassicBelowThree"/>).</summary>
    [Fact]
    public void Classic_HoverAndSelected_ReachThreeToOne() => Sta.Run(() =>
    {
        var look = UiStyles.Classic.Dictionary;
        Color Of(string key) => (Color)look[key];
        var rows = HoverPairs.Concat(new[] { (Text: "Fx.NavTextSecondary", On: "Fx.NavSelected") })
            .Select(p => (Name: $"{p.Text} on {p.On}", Ratio: Ratio(Of(p.Text), Of(p.On)))).OrderBy(p => p.Ratio).ToList();
        foreach (var r in rows) _out.WriteLine($"classic {r.Name}: {r.Ratio:F2}{(ClassicBelowThree.Contains(r.Name) ? " (left out)" : "")}");
        var low = rows.Where(r => r.Ratio < 3.0 && !ClassicBelowThree.Contains(r.Name)).Select(r => $"{r.Name}: {r.Ratio:F2}").ToList();
        Assert.True(low.Count == 0, "Classic below 3 to 1: " + string.Join(", ", low));
    });

    /// <summary>IDEAS P100: Classic's hovered and selected pages are SEEN against the side bar: each is lighter than the bar
    /// itself by at least 1.3 to 1, and the selected page is lighter than the hovered one (so the two are told apart too).
    /// The pairs above only read the text; this reads the shades.</summary>
    [Fact]
    public void Classic_NavHoverAndSelected_AreLighterThanTheBar() => Sta.Run(() =>
    {
        var look = UiStyles.Classic.Dictionary;
        Color Of(string key) => (Color)look[key];
        Color nav = Of("Fx.Nav"), hover = Of("Fx.NavHover"), selected = Of("Fx.NavSelected");
        _out.WriteLine($"classic nav {Luminance(nav):F3}, hover {Luminance(hover):F3} ({Ratio(hover, nav):F2} to 1), selected {Luminance(selected):F3} ({Ratio(selected, nav):F2} to 1)");
        Assert.True(Luminance(hover) > Luminance(nav) && Ratio(hover, nav) >= 1.3, $"hover on the bar {Ratio(hover, nav):F2}");
        Assert.True(Luminance(selected) > Luminance(nav) && Ratio(selected, nav) >= 1.3, $"selected on the bar {Ratio(selected, nav):F2}");
        Assert.True(Luminance(selected) > Luminance(hover), "the selected page is lighter than the hovered one");
    });

    /// <summary>IDEAS P100: the side bar's white page names stay at 4.5 to 1 on the hovered and the selected page.</summary>
    [Fact]
    public void Classic_WhiteNavText_ReachesFourAndAHalfOnHoverAndSelected() => Sta.Run(() =>
    {
        var look = UiStyles.Classic.Dictionary;
        Color Of(string key) => (Color)look[key];
        var rows = new[] { ("Fx.NavText", "Fx.NavHover"), ("Fx.NavText", "Fx.NavSelected"), ("Fx.NavSelectedText", "Fx.NavSelected") }
            .Select(p => (Name: $"{p.Item1} on {p.Item2}", Ratio: Ratio(Of(p.Item1), Of(p.Item2)))).ToList();
        foreach (var r in rows) _out.WriteLine($"classic {r.Name}: {r.Ratio:F2}");
        Assert.All(rows, r => Assert.True(r.Ratio >= 4.5, $"{r.Name}: {r.Ratio:F2}"));
    });

    /// <summary>Neon's destructive button: its label (the button's text colour) reads on the rest and the hover fill, 4.5 to 1.</summary>
    [Fact]
    public void Neon_TheDestructiveLabel_ReadsOnTheRestAndHoverFill() => Sta.Run(() =>
    {
        var look = UiStyles.Neon.Dictionary;
        Color Of(string key) => (Color)look[key];
        var label = Of(DestructiveLabel["neon"]);
        var rest = Ratio(label, Of("Fx.Button"));
        var hover = Ratio(label, Of("Fx.ButtonHover"));
        _out.WriteLine($"neon destructive label {DestructiveLabel["neon"]}: {rest:F2} on the rest fill, {hover:F2} on the hover fill");
        Assert.True(rest >= 4.5, $"label on the rest fill {rest:F2}");
        Assert.True(hover >= 4.5, $"label on the hover fill {hover:F2}");
    });

    /// <summary>Neon's red edge is a graphical object: 3 to 1 against what lies beside it (WCAG 1.4.11), the page and the card.</summary>
    [Fact]
    public void Neon_TheRedEdge_IsSeenAgainstThePage() => Sta.Run(() =>
    {
        var look = UiStyles.Neon.Dictionary;
        Color Of(string key) => (Color)look[key];
        var edge = Of("Fx.Critical");
        var onBg = Ratio(edge, Of("Fx.Bg"));
        var onCard = Ratio(edge, Of("Fx.CardColor"));
        _out.WriteLine($"neon red edge: {onBg:F2} on the page, {onCard:F2} on the card");
        Assert.True(onBg >= 3 && onCard >= 3, $"edge on the page {onBg:F2}, on the card {onCard:F2}");
    });

    /// <summary>Capsule's error sign on a section's header bar (plan S5 Task 7): Fx.Critical on Fx.Header, and on Fx.NavHover,
    /// which the bar takes under the pointer, reaches 4.5 to 1 (a 12 px glyph).</summary>
    [Fact]
    public void Capsule_TheErrorSign_IsSeenOnTheHeaderBar() => Sta.Run(() =>
    {
        var look = UiStyles.Capsule.Dictionary;
        Color Of(string key) => (Color)look[key];
        var (checkedPairs, low) = Check(Of, new[] { ("Fx.Critical", "Fx.Header"), ("Fx.Critical", "Fx.NavHover") });
        Assert.Equal(2, checkedPairs.Count);
        Assert.True(low.Count == 0, "capsule's error sign below 4.5 to 1: " + string.Join(", ", low));
    });

    /// <summary>The guard can fail: Classic with notes in the old window's grey (O11) fails the pair check, by the same
    /// check every look goes through, and the pair named is the notes' (S3F-m11: this test never ran the check).</summary>
    [Fact]
    public void ADarkNote_FailsThePair() => Sta.Run(() =>
    {
        var classic = UiStyles.Classic.Dictionary;
        Color Of(string key) => (Color)classic[key];
        Assert.Empty(Check(Of, Pairs).Low);
        Color Grey(string key) => key == "Fx.TextSecondary" ? Color.FromRgb(0x88, 0x88, 0x88) : Of(key);
        var low = Check(Grey, Pairs).Low;
        Assert.NotEmpty(low);
        Assert.All(low, pair => Assert.StartsWith("Fx.TextSecondary on ", pair));
    });

    /// <summary>Spec §9.2 and D11: Classic is the first look and is found by its id.</summary>
    [Fact]
    public void Classic_IsTheFirstLook()
    {
        Assert.Equal(new[] { "classic", "windows11", "daylight", "dusk", "compact", "neon", "carbon", "capsule", "contrast", "blueprint", "ink", "terminal" }, UiStyles.All.Select(s => s.Id));
        Assert.Same(UiStyles.Classic, UiStyles.Find("classic"));
        Assert.False(UiStyles.Classic.UsesFluent);
    }
}
