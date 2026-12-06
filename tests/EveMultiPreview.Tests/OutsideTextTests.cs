using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS P121 (Plan 20, Task 2): the text a player sees outside the settings window (the hotkeys' notes near the
/// cursor, the second start's box, the thumbnail's own words, the carried-keys HUD, the label editor's header) is a
/// catalog key in nine languages. The code passes the catalog's English as its fallback, and what a player named is
/// only ever an argument of string.Format.</summary>
public class OutsideTextTests
{
    private static readonly string[] Languages = { "en", "de", "es", "fr", "it", "ja", "ko", "ru", "zh" };

    /// <summary>Where each key is asked for in code: the file (as path parts) and the key. L.Tray.ProfileFmt is older; the rest are new.</summary>
    private static readonly (string[] File, string Key)[] Sites =
    {
        (new[] { "App.xaml.cs" }, "L.Msg.AlreadyRunning"),
        (new[] { "App.xaml.cs" }, "L.Msg.MigrateEveX"),
        (new[] { "App.xaml.cs" }, "L.Msg.MigrateEveXTitle"),
        (new[] { "App.xaml.cs" }, "L.Tray.ProfileFmt"),
        (new[] { "Services", "ThumbnailManager.cs" }, "L.Msg.NothingToUndo"),
        (new[] { "Services", "ThumbnailManager.cs" }, "L.Msg.LayoutUndone"),
        (new[] { "Services", "ThumbnailManager.cs" }, "L.Msg.NothingToRedo"),
        (new[] { "Services", "ThumbnailManager.cs" }, "L.Msg.LayoutRedone"),
        (new[] { "Services", "ThumbnailManager.cs" }, "L.Msg.LayoutApplied"),
        (new[] { "Services", "ThumbnailManager.cs" }, "L.Msg.LayoutAppliedSaved"),
        (new[] { "Services", "ThumbnailManager.cs" }, "L.Msg.LayoutAppliedRemapped"),
        (new[] { "Services", "ThumbnailManager.cs" }, "L.Msg.HotkeysSuspended"),
        (new[] { "Services", "ThumbnailManager.cs" }, "L.Msg.HotkeysActive"),
        (new[] { "Services", "ThumbnailManager.cs" }, "L.Msg.ThumbsHidden"),
        (new[] { "Services", "ThumbnailManager.cs" }, "L.Msg.ThumbsVisible"),
        (new[] { "Services", "ThumbnailManager.cs" }, "L.Msg.PrimaryHidden"),
        (new[] { "Services", "ThumbnailManager.cs" }, "L.Msg.PrimaryVisible"),
        (new[] { "Services", "ThumbnailManager.cs" }, "L.Msg.PipHidden"),
        (new[] { "Services", "ThumbnailManager.cs" }, "L.Msg.PipVisible"),
        (new[] { "Services", "ThumbnailManager.cs" }, "L.Msg.ClickThroughOn"),
        (new[] { "Services", "ThumbnailManager.cs" }, "L.Msg.ClickThroughOff"),
        (new[] { "Services", "ThumbnailManager.cs" }, "L.Msg.PositionsLocked"),
        (new[] { "Services", "ThumbnailManager.cs" }, "L.Msg.PositionsUnlocked"),
        (new[] { "Services", "ThumbnailManager.cs" }, "L.Msg.CycleExcluded"),
        (new[] { "Services", "ThumbnailManager.cs" }, "L.Msg.CycleIncluded"),
        (new[] { "Services", "ThumbnailManager.cs" }, "L.Msg.AlertsUnmuted"),
        (new[] { "Services", "ThumbnailManager.cs" }, "L.Msg.AlertsMuted"),
        (new[] { "Services", "ThumbnailManager.cs" }, "L.Msg.AlertsMutedMins"),
        (new[] { "Services", "ThumbnailManager.cs" }, "L.Msg.AudioMuted"),
        (new[] { "Services", "ThumbnailManager.cs" }, "L.Msg.AudioUnmuted"),
        (new[] { "Services", "ThumbnailManager.cs" }, "L.Msg.AudioMutedAll"),
        (new[] { "Services", "ThumbnailManager.cs" }, "L.Msg.AudioUnmutedAll"),
        (new[] { "Services", "ThumbnailManager.cs" }, "L.Stats.Waiting"),
        (new[] { "Services", "CropManager.cs" }, "L.Msg.CropsHidden"),
        (new[] { "Services", "CropManager.cs" }, "L.Msg.CropsVisible"),
        (new[] { "Views", "ThumbnailWindow.cs" }, "L.Thumb.NotLoggedIn"),
        (new[] { "Views", "BroadcastHudWindow.cs" }, "L.Hud.CarriedKeysTip"),
        (new[] { "Views", "BroadcastHudWindow.cs" }, "L.Hud.CarriedKeysTitle"),
        (new[] { "Views", "LabelEditorWindow.xaml.cs" }, "L.Lbl.Header"),
        (new[] { "Views", "TrayMenu.cs" }, "L.Tray.TipSuspended"),
        (new[] { "Views", "CopyLayoutDialog.xaml.cs" }, "L.Copy.AllProfiles"),
    };

    /// <summary>The conditional notes: (file, condition, key when true, key when false). Swapping the two keys of a pair must fail.</summary>
    private static readonly (string[] File, string Condition, string WhenTrue, string WhenFalse)[] Ternaries =
    {
        (new[] { "Services", "ThumbnailManager.cs" }, "isSuspended", "L.Msg.HotkeysSuspended", "L.Msg.HotkeysActive"),
        (new[] { "Services", "ThumbnailManager.cs" }, "_thumbnailsHidden", "L.Msg.ThumbsHidden", "L.Msg.ThumbsVisible"),
        (new[] { "Services", "ThumbnailManager.cs" }, "_primaryHidden", "L.Msg.PrimaryHidden", "L.Msg.PrimaryVisible"),
        (new[] { "Services", "ThumbnailManager.cs" }, "_secondaryHidden", "L.Msg.PipHidden", "L.Msg.PipVisible"),
        (new[] { "Services", "ThumbnailManager.cs" }, "_clickThroughActive", "L.Msg.ClickThroughOn", "L.Msg.ClickThroughOff"),
        (new[] { "Services", "ThumbnailManager.cs" }, "s.LockPositions", "L.Msg.PositionsLocked", "L.Msg.PositionsUnlocked"),
        (new[] { "Services", "ThumbnailManager.cs" }, "nowExcluded", "L.Msg.CycleExcluded", "L.Msg.CycleIncluded"),
        (new[] { "Services", "ThumbnailManager.cs" }, "preStaged > 0", "L.Msg.LayoutAppliedSaved", "L.Msg.LayoutApplied"),
        (new[] { "Services", "CropManager.cs" }, "_cropsHidden", "L.Msg.CropsHidden", "L.Msg.CropsVisible"),
    };

    [Fact]
    public void EachConditionalNote_PicksItsOwnKeyForEachArm()
    {
        foreach (var (file, condition, whenTrue, whenFalse) in Ternaries)
        {
            var code = SourceText.Code(file);
            var arm = @"\s*(?:string\.Format\()?(?:EveMultiPreview\.Services\.)?LocalizationService\.Str\(""";
            var pattern = Regex.Escape(condition) + @"\s*\?" + arm + Regex.Escape(whenTrue) + @"""[^;]*?" +
                          (whenFalse.Length == 0 ? "" : ":" + arm + Regex.Escape(whenFalse) + @"""");
            Assert.True(Regex.IsMatch(code, pattern), $"{string.Join('/', file)}: '{condition} ? {whenTrue} : {whenFalse}' is not as written");
        }
    }

    /// <summary>The "all profiles" item of the copy dialog is told by its place in the list, not by its words, so it
    /// still means "all profiles" in a language whose words differ (and a profile may be named like those words).</summary>
    [Fact]
    public void TheCopyDialogsAllProfilesItem_IsToldByItsPlace_InAnotherLanguage() => Sta.Run(() =>
    {
        var german = SurfaceHarness.Catalog("de");
        var english = TestStrings.English();
        Assert.NotEqual(english["L.Copy.AllProfiles"], german["L.Copy.AllProfiles"]);
        using var h = new SurfaceHarness(german);
        var dialog = h.Show(new EveMultiPreview.Views.CopyLayoutDialog(new[] { "Default", "Roam" }, "Default"));
        var to = (System.Windows.Controls.ComboBox)dialog.FindName("CmbTo");
        Assert.Equal(german["L.Copy.AllProfiles"], (string)to.Items[0]!);                      // shown in German
        Assert.Equal(EveMultiPreview.Views.CopyLayoutDialog.AllProfilesTag, EveMultiPreview.Views.CopyLayoutDialog.ChosenTo(to.SelectedIndex, (string?)to.SelectedItem));
        Assert.Equal("Roam", EveMultiPreview.Views.CopyLayoutDialog.ChosenTo(2, "Roam"));
        // A profile named like the item's words is a profile, not "all".
        Assert.Equal(german["L.Copy.AllProfiles"], EveMultiPreview.Views.CopyLayoutDialog.ChosenTo(1, german["L.Copy.AllProfiles"]));
        var code = SourceText.Code("Views", "CopyLayoutDialog.xaml.cs");
        Assert.Contains("ChosenTo(CmbTo.SelectedIndex, CmbTo.SelectedItem as string)", code);
        Assert.DoesNotContain("toItem ==", code);
    });

    private static string[] AddedKeys() => Sites.Select(s => s.Key).Where(k => k != "L.Tray.ProfileFmt").ToArray();

    [Fact]
    public void EveryNewKey_IsInNineLanguages()
    {
        NewKeys.InNineLanguages(AddedKeys());
        Assert.Equal(AddedKeys().Length, AddedKeys().Distinct().Count());
    }

    /// <summary>The English the code falls back on is the catalog's English, character for character (it shows when the
    /// catalog is not loaded), and each key is asked for in the file that shows it.</summary>
    [Fact]
    public void EachCallSite_FallsBackToTheCatalogsEnglish()
    {
        var en = TestStrings.English();
        foreach (var (file, key) in Sites)
        {
            var code = SourceText.Code(file);
            Assert.True(code.Contains($"LocalizationService.Str(\"{key}\", \"{en[key]}\")", StringComparison.Ordinal),
                $"{string.Join('/', file)} does not ask for {key} with the catalog's English");
        }
    }

    /// <summary>Review Focus 3: a text with a name in it is a format string of the catalog, and the name only an argument.
    /// A name that looks like a placeholder comes out as typed, in every language.</summary>
    [Fact]
    public void ANameIsOnlyAnArgument_InTheCodeAndInEveryLanguage()
    {
        var en = TestStrings.English();
        foreach (var (file, key) in Sites.Where(s => en[s.Key].Contains('{')))
        {
            var code = SourceText.Code(file);
            Assert.True(code.Contains($"string.Format(LocalizationService.Str(\"{key}\", \"{en[key]}\"),", StringComparison.Ordinal),
                $"{string.Join('/', file)}: {key} is not a string.Format of the catalog's text");
        }
        foreach (var lang in Languages)
        {
            var strings = TestStrings.Load(lang);
            foreach (var key in Sites.Select(s => s.Key).Where(k => en[k].Contains('{')).Distinct())
            {
                var text = strings[key];
                var shown = string.Format(text, "Fixture {0}{1}", "7", "8");
                Assert.True(shown.Contains("Fixture {0}{1}", StringComparison.Ordinal), $"{lang}: {key} drops or reshapes the name");
            }
        }
    }

    /// <summary>The literals are gone from the call sites: nothing near the cursor, in a box or on a thumbnail is built from
    /// English written in the code. (The old settings window keeps its own English.)</summary>
    [Fact]
    public void TheEnglishLiterals_AreGoneFromTheCallSites()
    {
        var gone = new (string[] File, string[] Literals)[]
        {
            (new[] { "Services", "ThumbnailManager.cs" }, new[]
            {
                "Nothing to undo", "Layout: undone", "Nothing to redo", "Layout: redone", "Layout: applied", "Hotkeys: SUSPENDED",
                "Hotkeys: ACTIVE", "Thumbnails: Hidden", "Thumbnails: Visible", "Primary: Hidden", "Primary: Visible", "PiP: Hidden", "PiP: Visible",
                "Click-Through", "Positions: Locked", "Positions: Unlocked", "excluded from cycle", "re-included in cycle",
                "Alerts unmuted", "Alerts muted", "audio muted", "Waiting for data",
            }),
            (new[] { "Services", "CropManager.cs" }, new[] { "Crops: Hidden", "Crops: Visible" }),
            (new[] { "App.xaml.cs" }, new[]
            {
                "is already running.\"", "Found settings from EVE-X-Preview", "Settings Migration", "\"Profile: ",
            }),
            (new[] { "Views", "ThumbnailWindow.cs" }, new[] { "Not Logged In" }),
            (new[] { "Views", "BroadcastHudWindow.cs" }, new[] { "Carried keys" }),
            (new[] { "Views", "LabelEditorWindow.xaml.cs" }, new[] { "Label for" }),
            (new[] { "Views", "TrayMenu.cs" }, new[] { "(SUSPENDED)" }),
            (new[] { "Views", "CopyLayoutDialog.xaml.cs" }, new[] { "All Profiles" }),
        };
        // What stays is the fallback inside a catalog lookup (EachCallSite_FallsBackToTheCatalogsEnglish holds it to the catalog's
        // English); with every lookup taken out, no English of these texts is left in the file.
        var lookup = new Regex(@"LocalizationService\.Str\(""[^""]+"",\s*""[^""]*""\)");
        foreach (var (file, literals) in gone)
        {
            var code = lookup.Replace(SourceText.Code(file), "STR");
            foreach (var literal in literals) Assert.DoesNotContain(literal, code);
        }
    }

    /// <summary>Words a text may hold that are not English prose: the app's name and a unit. Nothing else.</summary>
    private static readonly string[] NotProse = { "EVE MultiPreview", "EVE", "fps" };

    private static readonly Regex CallSink = new(@"\b(ShowTooltipFeedback|MessageBox\.Show|ShowBalloonTip|ShowBalloon)\s*\(", RegexOptions.Compiled);
    private static readonly Regex AssignSink = new(@"\b(Text|ToolTip|Title|Header|Content)\s*=(?![=>])", RegexOptions.Compiled);

    /// <summary>The text from <paramref name="at"/> to the end of an expression: for a call (<paramref name="wholeCall"/>, at is just
    /// after its '(') to its own ')', every argument; for an assigned value to the ',' ';' or closing bracket that ends it.</summary>
    private static string Expression(string code, int at, bool wholeCall)
    {
        int depth = 0, i = at;
        for (; i < code.Length; i++)
        {
            char c = code[i];
            if (c == '"') { i = EndOfString(code, i); continue; }
            if (c is '(' or '[' or '{') depth++;
            else if (c is ')' or ']' or '}') { if (depth == 0) break; depth--; }
            else if (depth == 0 && (c == ';' || (c == ',' && !wholeCall))) break;
        }
        return code[at..Math.Min(i, code.Length)];
    }

    /// <summary>The index of the quote that closes the string literal whose opening quote is at <paramref name="open"/>
    /// (plain, verbatim or interpolated: the holes of an interpolated one may hold strings of their own).</summary>
    private static int EndOfString(string code, int open)
    {
        bool interpolated = open > 0 && (code[open - 1] == '$' || (open > 1 && code[open - 1] == '@' && code[open - 2] == '$'));
        int holes = 0;
        for (int i = open + 1; i < code.Length; i++)
        {
            char c = code[i];
            if (holes == 0)
            {
                if (c == '\\') { i++; continue; }
                if (c == '"') return i;
                if (interpolated && c == '{') { if (i + 1 < code.Length && code[i + 1] == '{') i++; else holes++; }
            }
            else
            {
                if (c == '"') { i = EndOfString(code, i); continue; }
                if (c == '{') holes++;
                else if (c == '}') holes--;
            }
        }
        return code.Length - 1;
    }

    /// <summary>The string literals of an expression that are not inside a catalog lookup (Str, Say, SlotStr...) and not a
    /// hole of an interpolated string: the English the code itself holds.</summary>
    private static IEnumerable<string> Literals(string expr)
    {
        for (int i = 0; i < expr.Length; i++)
        {
            char c = expr[i];
            if (c == '(')
            {
                int s = i; while (s > 0 && (char.IsLetterOrDigit(expr[s - 1]) || expr[s - 1] == '_')) s--;
                var name = expr[s..i];
                if (name.EndsWith("Str", StringComparison.Ordinal) || name == "Say")
                {
                    int depth = 0, j = i;
                    for (; j < expr.Length; j++)
                    {
                        if (expr[j] == '"') { j = EndOfString(expr, j); continue; }
                        if (expr[j] == '(') depth++;
                        else if (expr[j] == ')' && --depth == 0) break;
                    }
                    i = j;
                }
            }
            else if (c == '"')
            {
                int end = EndOfString(expr, i);
                var body = expr[(i + 1)..end];
                bool interpolated = i > 0 && (expr[i - 1] == '$' || (i > 1 && expr[i - 1] == '@' && expr[i - 2] == '$'));
                yield return interpolated ? Regex.Replace(body, @"\{[^{}]*\}", " ") : body;
                i = end;
            }
        }
    }

    /// <summary>No file outside the old settings window gives the cursor note, a message box, a balloon, a tooltip, a title,
    /// a header, a content or a text a string written in the code. Wherever the expression runs (a ternary's arms, a
    /// string.Format's first argument, a '(' in the middle) every string in it is inside a catalog lookup; what is left
    /// may name the app or a unit, nothing else.</summary>
    [Fact]
    public void NoCursorNote_BoxBalloonTipOrText_IsGivenALiteral()
    {
        var root = RepoPaths.File("App.xaml.cs");
        var repo = Path.GetDirectoryName(root)!;
        var files = new[] { "Services", "Views", "SettingsUi" }
            .SelectMany(d => Directory.EnumerateFiles(Path.Combine(repo, d), "*.cs", SearchOption.AllDirectories))
            .Append(root)
            .Where(f => !Path.GetFileName(f).StartsWith("SettingsWindow", StringComparison.Ordinal)        // the old settings window keeps its English
                        && Path.GetFileName(f) != "CharacterStatEditorWindow.xaml.cs"
                        && !f.Contains(Path.DirectorySeparatorChar + "Pages" + Path.DirectorySeparatorChar))   // the new window's pages are all catalog keys already
            .ToList();
        var found = new List<string>();
        foreach (var file in files)
        {
            var code = SourceText.WithoutCommentLines(File.ReadAllText(file));
            foreach (var (sink, start) in CallSink.Matches(code).Select(m => ("call", m.Index + m.Length))
                         .Concat(AssignSink.Matches(code).Select(m => ("assign", m.Index + m.Length))))
            {
                // A call's argument list runs to its own ')'; an assignment's value to the ',' ';' or bracket that ends it.
                var expr = Expression(code, start, wholeCall: sink == "call");
                foreach (var literal in Literals(expr))
                {
                    var rest = NotProse.Aggregate(literal, (s, word) => s.Replace(word, ""));
                    if (Regex.IsMatch(literal, @"^[a-z0-9._/+-]+$")) continue;     // an id or a media type ("thumb.header", "application/json"), not prose
                    if (Regex.IsMatch(rest, "[A-Za-z]{3,}"))
                        found.Add($"{Path.GetFileName(file)} {sink}: {code.Substring(start, Math.Min(80, code.Length - start)).Replace("\n", " ").Trim()}");
                }
            }
        }
        Assert.True(found.Count == 0, "English written in the code: " + string.Join(" | ", found.Distinct()));
    }

    /// <summary>The scan has teeth: it finds a literal in a ternary arm and in a later argument, and lets a lookup, the app's name
    /// and a unit through.</summary>
    [Fact]
    public void TheScanItself_SeesALiteralWhereverItIs()
    {
        static List<string> Of(string code) => Literals(Expression(code, 0, wholeCall: true)).ToList();
        Assert.Single(Of("cond ? Str(\"k\", \"Hidden\") : \"Visible\")"));
        Assert.Single(Of("string.Format(\"Layout {0}\", Str(\"k\", \"x\")))"));
        Assert.Single(Of("string.Format(Str(\"k\", \"x\"), name) + \" fully\")"));
        Assert.Empty(Of("cond ? LocalizationService.Str(\"a\", \"A b\") : EveMultiPreview.Services.LocalizationService.Str(\"b\", \"B c\"))"));
        Assert.Equal("EVE MultiPreview", Of("\"EVE MultiPreview\")")[0]);
    }
}
