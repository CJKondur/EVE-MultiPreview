using System.Collections.Generic;
using System.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using Color = System.Windows.Media.Color;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS P19: automatic border colours. A character without a colour of its own or from a group gets one
/// from a built-in palette, by a stable hash of its name; names that collide among the running characters are moved
/// apart, so a roster gets the same colours every time. Pure: no window is made here.</summary>
public class AutoBorderColorsTests
{
    private static string[] Roster(int count) => Enumerable.Range(1, count).Select(i => $"Fixture Pilot {i}").ToArray();

    private static List<Color> Colours(IReadOnlyCollection<string> running) =>
        running.Select(n => AutoBorderColors.For(n, running)).ToList();

    private static Color Parsed(string hex) => ThumbnailManager.ParseColor(hex);

    private static Func<IReadOnlyCollection<string>> NeverAsked() =>
        () => throw new InvalidOperationException("the running characters were looked at");

    [Fact]
    public void TheSameRoster_GivesTheSameColours_EveryTime()
    {
        var roster = Roster(8);
        var first = Colours(roster);
        Assert.Equal(first, Colours(roster));
        Assert.Equal(first, Colours(roster.Reverse().ToList()).AsEnumerable().Reverse().ToList());   // whatever the order they are listed in
        Assert.All(first, c => Assert.Contains(c, AutoBorderColors.Palette));
        // The hash is FNV-1a 32 of the lower-cased name: pinned on a known value, so a change of hash is a deliberate one.
        Assert.Equal(0xE40C292Cu, AutoBorderColors.Hash("a"));
        Assert.Equal(0xBF9CF968u, AutoBorderColors.Hash("foobar"));
    }

    [Fact]
    public void TwoNamesWithTheSameHash_GetDifferentColours()
    {
        string first = "Fixture Pilot 1", second = null!;
        for (int i = 2; second == null; i++)
        {
            var candidate = $"Fixture Pilot {i}";
            if (AutoBorderColors.Hash(candidate) % 10 == AutoBorderColors.Hash(first) % 10) second = candidate;
        }
        // Each alone has the same colour...
        Assert.Equal(AutoBorderColors.For(first, new[] { first }), AutoBorderColors.For(second, new[] { second }));
        // ...together they differ.
        var both = new[] { first, second };
        Assert.NotEqual(AutoBorderColors.For(first, both), AutoBorderColors.For(second, both));
    }

    [Fact]
    public void OnlyAsManyColoursAsThePalette()
    {
        Assert.Equal(10, AutoBorderColors.Palette.Count);
        Assert.Equal(10, AutoBorderColors.Palette.Distinct().Count());
        Assert.Equal(10, Colours(Roster(10)).Distinct().Count());          // ten running: ten different colours
        Assert.Equal(10, Colours(Roster(14)).Distinct().Count());          // more than ten: the palette is used up, nothing breaks
    }

    [Fact]
    public void ANameNotRunning_GetsItsOwnHashColour_AndIsNotCountedInTheRoster()
    {
        var running = Roster(7);
        for (int i = 100; i < 140; i++)
        {
            var stranger = $"Fixture Stranger {i}";
            Assert.Equal(AutoBorderColors.Palette[(int)(AutoBorderColors.Hash(stranger) % 10)], AutoBorderColors.For(stranger, running));
        }

        // With teeth: a stranger whose hash lands on a running name's colour gets that same colour, which it could not
        // if it were counted into the roster (it would be moved, or move the running one), and the running name keeps it.
        var pilot = new[] { "Fixture Pilot 1" };
        int slot = (int)(AutoBorderColors.Hash(pilot[0]) % 10);
        string stranger2 = Enumerable.Range(200, 1000).Select(i => $"Fixture Stranger {i}")
            .First(n => AutoBorderColors.Hash(n) % 10 == slot);
        Assert.Equal(AutoBorderColors.Palette[slot], AutoBorderColors.For(pilot[0], pilot));
        Assert.Equal(AutoBorderColors.Palette[slot], AutoBorderColors.For(stranger2, pilot));
        // Counted in, the same two names are told apart: that is what "running" means.
        var both = new[] { pilot[0], stranger2 };
        Assert.NotEqual(AutoBorderColors.For(pilot[0], both), AutoBorderColors.For(stranger2, both));
    }

    [Fact]
    public void TheCase_OfAName_DoesNotChangeItsColour()
    {
        var running = new[] { "Fixture Alpha", "FIXTURE BETA", "fixture gamma" };
        foreach (var name in running)
        {
            Assert.Equal(AutoBorderColors.For(name, running), AutoBorderColors.For(name.ToUpperInvariant(), running));
            Assert.Equal(AutoBorderColors.For(name, running), AutoBorderColors.For(name.ToLowerInvariant(), running));
        }
        // The roster's own spelling does not matter either.
        Assert.Equal(AutoBorderColors.For("Fixture Alpha", new[] { "Fixture Alpha", "Fixture Beta" }),
            AutoBorderColors.For("fixture alpha", new[] { "FIXTURE ALPHA", "FIXTURE BETA" }));
    }

    /// <summary>The border is painted on the thumbnail window's background (ThumbnailBackgroundColor, "#57504E" unless
    /// the player changed it); WCAG asks 3:1 for a graphical object. The colours Okabe and Ito give that fail it on that
    /// grey (blue, vermillion, bluish green, reddish purple) are used lightened.</summary>
    [Fact]
    public void Palette_HasEnoughContrast_AgainstTheBorderBackground()
    {
        var background = Parsed(new AppSettings().ThumbnailBackgroundColor);
        Assert.Equal(Color.FromRgb(0x57, 0x50, 0x4E), background);
        foreach (var colour in AutoBorderColors.Palette)
            Assert.True(Contrast(colour, background) >= 3.0, $"{colour} on {background}: {Contrast(colour, background):0.00}:1");
    }

    private static double Contrast(Color a, Color b)
    {
        double la = Luminance(a), lb = Luminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    private static double Luminance(Color c)
    {
        static double Lin(byte v) { var x = v / 255.0; return x <= 0.04045 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); }
        return 0.2126 * Lin(c.R) + 0.7152 * Lin(c.G) + 0.0722 * Lin(c.B);
    }

    [Fact]
    public void TheSwitch_IsOff_HasItsCard_AndAnOlderFileLoadsItOff()
    {
        Assert.False(new AppSettings().AutoCharacterBorders);
        var card = SettingsRegistry.Settings.Single(d => d.Id == "thumbs.text.autoBorders");
        Assert.Equal((SettingKind.Toggle, "AppSettings.AutoCharacterBorders"), (card.Kind, card.Binds.Single()));
        Assert.Equal(ThumbnailsPages.TextId, SettingsRegistry.PageOf(card.Id)!.Id);
        var topic = HelpTopics.ForSetting(card.Id);
        Assert.Equal(("thumbs.text", "borders"), (topic!.PageId, topic.Id));
        // An automatic colour is a colour like a group's: the "keep the highlight inside a coloured group" switch is shown for it too.
        var inGroup = SettingsRegistry.Settings.Single(d => d.Id == "thumbs.text.highlightInGroup");
        Assert.True(inGroup.ShowIf!(new AppSettings { ShowClientHighlightBorder = true, AutoCharacterBorders = true }));
        Assert.False(inGroup.ShowIf!(new AppSettings { ShowClientHighlightBorder = false, AutoCharacterBorders = true }));
        NewKeys.OlderFileLoads("AutoCharacterBorders", s => s.AutoCharacterBorders, false, s => s.AutoCharacterBorders = true, true);
    }

    private static AppSettings Configured()
    {
        var s = new AppSettings
        {
            AutoCharacterBorders = true, CustomColorsActive = true, ShowAllColoredBorders = true,
            ClientHighlightColor = "#112233", InactiveClientBorderColor = "#445566",
        };
        s.CustomColors["Fixture Own"] = new CustomColorEntry { Border = "AA0000", InactiveBorder = "BB0000" };
        s.ThumbnailGroups.Add(new ThumbnailGroup { Name = "Fixture group", Color = "#00CC00", Members = { "Fixture Grouped", "Fixture Both" } });
        s.CustomColors["Fixture Both"] = new CustomColorEntry { Border = "CC0000", InactiveBorder = "DD0000" };
        return s;
    }

    private static readonly string[] Running = { "Fixture Own", "Fixture Grouped", "Fixture Both", "Fixture Plain", "Fixture Other" };

    [Fact]
    public void Precedence_CustomThenGroupThenAutoThenDefault()
    {
        var s = Configured();
        Func<IReadOnlyCollection<string>> running = () => Running;
        var auto = AutoBorderColors.For("Fixture Plain", Running);

        Assert.Equal(Parsed("BB0000"), Parsed(BorderColorRule.Resolve(s, "Fixture Own", false, running)));      // its own colour
        Assert.Equal(Parsed("AA0000"), Parsed(BorderColorRule.Resolve(s, "Fixture Own", true, running)));
        Assert.Equal(Parsed("#00CC00"), Parsed(BorderColorRule.Resolve(s, "Fixture Grouped", false, running))); // its group's
        // In a custom entry AND a group: its own colour beats the group's, active or not (custom before group).
        Assert.Equal(Parsed("DD0000"), Parsed(BorderColorRule.Resolve(s, "Fixture Both", false, running)));
        Assert.Equal(Parsed("CC0000"), Parsed(BorderColorRule.Resolve(s, "Fixture Both", true, running)));
        Assert.Equal(auto, Parsed(BorderColorRule.Resolve(s, "Fixture Plain", false, running)));                // automatic
        Assert.Equal(auto, Parsed(BorderColorRule.Resolve(s, "Fixture Plain", true, running)));

        // Without group borders the group colour is not used, and the character falls to automatic.
        s.ShowAllColoredBorders = false;
        Assert.Equal(AutoBorderColors.For("Fixture Grouped", Running), Parsed(BorderColorRule.Resolve(s, "Fixture Grouped", false, running)));
        // Without per-character colours, the same for a character with its own.
        s.CustomColorsActive = false;
        Assert.Equal(AutoBorderColors.For("Fixture Own", Running), Parsed(BorderColorRule.Resolve(s, "Fixture Own", false, running)));
        // Switched off: the default.
        s.AutoCharacterBorders = false;
        Assert.Equal(Parsed("#445566"), Parsed(BorderColorRule.Resolve(s, "Fixture Plain", false, NeverAsked())));
        Assert.Equal(Parsed("#112233"), Parsed(BorderColorRule.Resolve(s, "Fixture Plain", true, NeverAsked())));
    }

    [Fact]
    public void AnAutomaticColour_BehavesAsAGroupColour_ForTheClientYouAreFlying()
    {
        var s = Configured();
        s.HighlightOverridesGroupColor = true;
        Func<IReadOnlyCollection<string>> running = () => Running;
        // The active client keeps the highlight colour, in a group or not; the others keep theirs.
        Assert.Equal(Parsed("#112233"), Parsed(BorderColorRule.Resolve(s, "Fixture Grouped", true, running)));
        Assert.Equal(Parsed("#112233"), Parsed(BorderColorRule.Resolve(s, "Fixture Plain", true, running)));
        Assert.Equal(AutoBorderColors.For("Fixture Plain", Running), Parsed(BorderColorRule.Resolve(s, "Fixture Plain", false, running)));
        // A colour of its own still wins for the active client.
        Assert.Equal(Parsed("AA0000"), Parsed(BorderColorRule.Resolve(s, "Fixture Own", true, running)));
    }

    [Fact]
    public void AnAutomaticColour_CountsAsAColour_WhereAGroupColourDoes()
    {
        var s = new AppSettings { AutoCharacterBorders = true, InactiveClientBorderColor = "" };
        s.ThumbnailGroups.Add(new ThumbnailGroup { Color = "#00CC00", Members = { "Fixture Grouped" } });
        // No default border colour: only a colour of the character's own makes a border.
        Assert.True(BorderColorRule.ShowsInactiveBorder(s, "Fixture Plain"));
        Assert.False(BorderColorRule.ShowsInactiveBorder(s, ""));            // a client at the login screen has no character
        Assert.False(BorderColorRule.ShowsInactiveBorder(s, "  "));
        s.AutoCharacterBorders = false;
        Assert.False(BorderColorRule.ShowsInactiveBorder(s, "Fixture Plain"));
        Assert.False(BorderColorRule.ShowsInactiveBorder(s, "Fixture Grouped"));   // group borders are off
        s.ShowAllColoredBorders = true;
        Assert.True(BorderColorRule.ShowsInactiveBorder(s, "fixture grouped"));
        s.ShowAllColoredBorders = false;
        s.InactiveClientBorderColor = "#445566";
        Assert.True(BorderColorRule.ShowsInactiveBorder(s, "Fixture Plain"));      // the default colour
    }

    [Fact]
    public void WithTheSwitchOff_NothingChanges()
    {
        var s = Configured();
        s.AutoCharacterBorders = false;
        foreach (var active in new[] { false, true })
        {
            // A character with no custom or group colour: the default, and the roster is never even looked at.
            Assert.Equal(Parsed(active ? s.ClientHighlightColor : s.InactiveClientBorderColor),
                Parsed(BorderColorRule.Resolve(s, "Fixture Plain", active, NeverAsked())));
        }
        Assert.Equal(Parsed("BB0000"), Parsed(BorderColorRule.Resolve(s, "Fixture Own", false, NeverAsked())));
        Assert.Equal(Parsed("#00CC00"), Parsed(BorderColorRule.Resolve(s, "Fixture Grouped", false, NeverAsked())));
        Assert.True(BorderColorRule.ShowsInactiveBorder(s, "Fixture Plain"));      // the default colour is set
        s.InactiveClientBorderColor = "";
        Assert.False(BorderColorRule.ShowsInactiveBorder(s, "Fixture Plain"));
    }

    /// <summary>The manager asks the rule, with the characters that have a thumbnail, and does not repeat it.</summary>
    [Fact]
    public void TheManager_AsksTheRule()
    {
        var code = SourceText.Code("Services", "ThumbnailManager.cs");
        int get = code.IndexOf("private Color GetBorderColor(", StringComparison.Ordinal);
        var getBody = code[get..code.IndexOf("\n    }", get, StringComparison.Ordinal)];
        Assert.Contains("BorderColorRule.Resolve(s, charName, isActive,", getBody);
        Assert.DoesNotContain("ThumbnailGroups", getBody);
        int show = code.IndexOf("private bool ShouldShowInactiveBorder(", StringComparison.Ordinal);
        var showBody = code[show..code.IndexOf("\n    }", show, StringComparison.Ordinal)];
        Assert.Contains("BorderColorRule.ShowsInactiveBorder(s, charName)", showBody);
        Assert.DoesNotContain("ThumbnailGroups", showBody);
    }

    /// <summary>A thumbnail is painted before it is counted, and the focus sweep repaints the borders only when the
    /// foreground changes: so a thumbnail added or removed, or a new name on a window, makes the sweep run again
    /// (and only while the switch is on). The manager is made without windows.</summary>
    [Fact]
    public void ARosterChange_MakesTheNextSweepRepaint_OnlyWithTheSwitchOn()
    {
        using var t = new TestSettings();
        var m = (ThumbnailManager)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(ThumbnailManager));
        const System.Reflection.BindingFlags Hidden = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        typeof(ThumbnailManager).GetField("_settings", Hidden)!.SetValue(m, t.Service);
        var swept = typeof(ThumbnailManager).GetField("_lastSweptHwnd", Hidden)!;
        var note = typeof(ThumbnailManager).GetMethod("NoteRosterChanged", Hidden)!;

        t.Service.Settings.AutoCharacterBorders = false;
        swept.SetValue(m, (IntPtr)77);
        note.Invoke(m, null);
        Assert.Equal((IntPtr)77, (IntPtr)swept.GetValue(m)!);            // off: nothing is forced
        t.Service.Settings.AutoCharacterBorders = true;
        note.Invoke(m, null);
        Assert.Equal(IntPtr.Zero, (IntPtr)swept.GetValue(m)!);           // on: the sweep re-checks
    }

    /// <summary>The three places the roster changes ask for it: a thumbnail stored (after the line the client-history
    /// pin reads), a thumbnail taken out, and a name changed.</summary>
    [Fact]
    public void TheManager_NotesARosterChange_WhenAThumbnailIsAdded_Removed_OrRenamed()
    {
        var code = SourceText.Code("Services", "ThumbnailManager.cs");
        string Body(string start)
        {
            int at = code.IndexOf(start, StringComparison.Ordinal);
            Assert.True(at >= 0, start);
            return code[at..code.IndexOf("\n    }", at, StringComparison.Ordinal)];
        }

        var create = Body("private void CreateThumbnailForWindow(");
        Assert.True(create.IndexOf("_thumbnails[window.Hwnd] = thumbWindow;", StringComparison.Ordinal) < create.IndexOf("NoteRosterChanged();", StringComparison.Ordinal), "after it is counted");
        var lost = Body("private void OnWindowLost(");
        Assert.True(lost.IndexOf("_thumbnails.TryRemove(window.Hwnd, out var thumbWindow)", StringComparison.Ordinal) < lost.IndexOf("NoteRosterChanged();", StringComparison.Ordinal), "after it is taken out");
        var title = Body("private void OnWindowTitleChanged(");
        Assert.True(title.IndexOf("thumbWindow.UpdateCharacterName(", StringComparison.Ordinal) < title.IndexOf("NoteRosterChanged();", StringComparison.Ordinal), "after the new name");
        Assert.Contains("if (_settings.Settings.AutoCharacterBorders) _lastSweptHwnd = IntPtr.Zero;", Body("private void NoteRosterChanged("));
        Assert.Equal(4, code.Split("NoteRosterChanged(").Length - 1);      // the method and the three callers
    }

    [Fact]
    public void TheWordsAreInNineLanguages() => NewKeys.InNineLanguages(
        "L.S.thumbs.text.autoBorders", "L.S.thumbs.text.autoBorders.Desc");
}
