using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace EveMultiPreview.Tests;

/// <summary>Spec §6.4, the companion scans of the contract test. Each reads the app's sources; each failure names the
/// file and the line.</summary>
public class LookScanTests
{
    /// <summary>The files a look reaches: the settings window and the windows around it that a style restyles.</summary>
    public static readonly string[] StyledFolders = { "SettingsUi" };

    public static readonly string[] StyledViewFiles =
    {
        "AlertHistoryWindow.xaml", "AlertHistoryWindow.xaml.cs", "QuickSwitchWheel.xaml", "QuickSwitchWheel.xaml.cs",
        "SetupWizard.xaml", "SetupWizard.xaml.cs", "StartupDialog.xaml", "StartupDialog.xaml.cs", "UpdateDialog.xaml", "UpdateDialog.xaml.cs",
        "HotkeySheetWindow.cs", "BugReportWindow.cs", "CommandPaletteWindow.cs", "StatReportWindow.cs", "FleetBoardWindow.cs",
    };

    public static IEnumerable<string> StyledFiles(string pattern) =>
        StyledFolders.SelectMany(folder => Directory.EnumerateFiles(RepoPaths.File(folder), pattern, SearchOption.AllDirectories))
            .Concat(StyledViewFiles.Where(f => f.EndsWith(pattern.TrimStart('*'), StringComparison.Ordinal)).Select(f => RepoPaths.File("Views", f)))
            .Where(File.Exists);

    private static IEnumerable<(string File, int Line, string Text)> Lines(string pattern) =>
        StyledFiles(pattern).SelectMany(f => File.ReadAllLines(f).Select((text, i) => (Path.GetRelativePath(RepoPaths.Root, f), i + 1, text)));

    private static readonly Regex StaticRef = new(@"\{StaticResource Fx\.[A-Za-z0-9.]+\}");
    private static readonly Regex AllowedStatic = new(@"BasedOn=""\{StaticResource Fx\.[A-Za-z0-9.]+\}""|Converter=\{StaticResource Fx\.(BoolToVis|NotNullToVis|ColorBrush)\}");

    /// <summary>Spec §5.2, rule 1: a look resource is read dynamically, so it follows a live switch. Static stays only
    /// where WPF requires it: a style's BasedOn, and a binding's converter.</summary>
    [Fact]
    public void StaticLookReferences_OnlyWhereWpfNeedsThem()
    {
        var found = Lines("*.xaml").Where(l => StaticRef.Matches(AllowedStatic.Replace(l.Text, "")).Count > 0)
            .Select(l => $"{l.File}:{l.Line}").ToList();
        Assert.True(found.Count == 0, "static look references: " + string.Join(", ", found));
    }

    /// <summary>Spec §14: no XAML and no C# file of the app names ThemeMode, comments included. Three ways of setting it
    /// leave a window in the wrong theme (measured); the applier merges Fluent's dictionary by hand.</summary>
    [Fact]
    public void NoThemeModeAnywhere()
    {
        var found = StyleContractTests.AppSources().Where(f => File.ReadAllText(f).Contains("ThemeMode", StringComparison.Ordinal))
            .Select(f => Path.GetRelativePath(RepoPaths.Root, f)).ToList();
        Assert.True(found.Count == 0, "ThemeMode in: " + string.Join(", ", found));
    }


    /// <summary>Spec §5.2, rules 3 and 4: only the applier merges a look dictionary, and only into a window. A copy merged
    /// below the place where a style is applied wins over the style (measured in the prototype).</summary>
    [Fact]
    public void NoXamlMergesALookDictionary()
    {
        var found = StyledFiles("*.xaml")
            .Where(f => Regex.IsMatch(File.ReadAllText(f), @"<\w+:(SettingsTheme|SettingCards|BaseTheme|KitTheme|Windows11Style|Windows11Controls)\s*/>"))
            .Select(f => Path.GetRelativePath(RepoPaths.Root, f)).ToList();
        Assert.True(found.Count == 0, "look dictionaries merged in XAML: " + string.Join(", ", found));
    }

    /// <summary>The editors whose table Task 10 moves. A listed editor without a grid of its own fails: take it off.</summary>
    private static readonly string[] TablesNotMovedYet = { };

    private static readonly Regex OwnGrid = new(@"\bnew Grid\b|\bGrid _(table|form)\b|ColumnDefinitions\.Add");

    /// <summary>Spec §5.4: a hand-built editor lays its table on EditorTable, whose rows and cells a look can reach, never
    /// on a bare grid. The card frame of EditorCard is not a table, nor is the one-cell grid that gives every look card
    /// the same description height (LookGallery), as long as it has no columns.</summary>
    [Fact]
    public void EditorsLayTheirTablesOnEditorTable()
    {
        var files = Directory.EnumerateFiles(RepoPaths.File("SettingsUi", "Pages"), "*.cs", SearchOption.AllDirectories)
            .Where(f => Path.GetFileName(f) is not ("EditorCard.cs" or "EditorTable.cs" or "LookGallery.cs")).ToList();
        Assert.DoesNotContain("ColumnDefinitions", File.ReadAllText(RepoPaths.File("SettingsUi", "Pages", "LookGallery.cs")));
        var problems = files.Where(f => OwnGrid.IsMatch(File.ReadAllText(f)) && !TablesNotMovedYet.Contains(Path.GetFileName(f)))
            .Select(f => Path.GetRelativePath(RepoPaths.Root, f) + " lays a table on a grid of its own").ToList();
        problems.AddRange(TablesNotMovedYet.Where(n => files.Any(f => Path.GetFileName(f) == n && !OwnGrid.IsMatch(File.ReadAllText(f))))
            .Select(n => n + " has no grid of its own: take it off TablesNotMovedYet"));
        Assert.True(problems.Count == 0, string.Join(" | ", problems));
    }

    /// <summary>The files the literal scan reads: the settings window and the windows around it of Task 4.</summary>
    private static IEnumerable<string> LiteralFiles() =>
        Directory.EnumerateFiles(RepoPaths.File("SettingsUi"), "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".xaml", StringComparison.Ordinal) || f.EndsWith(".cs", StringComparison.Ordinal))
            .Concat(StyledViewFiles.Select(f => RepoPaths.File("Views", f)));

    private static readonly (string Kind, Regex Pattern)[] LiteralKinds =
    {
        ("colour", new Regex(@"""#[0-9A-Fa-f]{6,8}""|Color\.From(?:Rgb|Argb)\(")),
        ("named colour", new Regex(@"\bBrushes\.\w+|\bColors\.\w+|=""(?:Transparent|White|Black|Gray)""")),
        ("font size", new Regex(@"FontSize\s*=\s*""?\d|""FontSize"" Value=""\d")),
        ("radius", new Regex(@"CornerRadius\s*=\s*""\d|new CornerRadius\(|""CornerRadius"" Value=""\d")),
        ("line", new Regex(@"BorderThickness\s*=\s*""\d|BorderThickness = new Thickness\(|""BorderThickness"" Value=""\d")),
    };

    /// <summary>Spec §6.4: the look's literals that are left, by file and kind, each with its reason. The list may only
    /// shrink: a new literal fails, and so does a count that went down without the list (take it down).</summary>
    public static readonly Dictionary<(string File, string Kind), (int Count, string Why)> Literals = new()
    {
        [("SettingsUi/ChoiceDialog.xaml", "font size")] = (1, "the dialog's title (20): no token is a dialog title's size"),
        [("SettingsUi/Controls/Converters.cs", "named colour")] = (1, "no colour typed yet shows nothing (data, not a look)"),
        [("SettingsUi/Help/HelpPane.xaml", "font size")] = (1, "the pane's title (20): no token is a pane title's size"),
        [("SettingsUi/Help/HelpPane.xaml", "line")] = (1, "the pane's edge on its left only"),
        [("SettingsUi/Hotkeys/HotkeyCaptureDialog.xaml", "font size")] = (2, "the dialog's title and the key it shows (20)"),
        [("SettingsUi/Pages/Alerts/AlertEvents.cs", "colour")] = (1, "the player's default alert colour (data, not a look)"),
        [("SettingsUi/Pages/Alerts/DoNotDisturbStateEditor.cs", "line")] = (1, "an info line's 3 px bar (a shape)"),
        [("SettingsUi/Pages/Alerts/GroupAlertsEditor.cs", "line")] = (1, "a warning line's 3 px bar (a shape)"),
        [("SettingsUi/Pages/Alerts/NotificationCheckEditor.cs", "line")] = (1, "a warning line's 3 px bar (a shape)"),
        [("SettingsUi/Pages/Clients/GroupsEditor.cs", "named colour")] = (1, "a transparent surface that takes a drop (hit testing)"),
        [("SettingsUi/Pages/CycleOrderEditor.cs", "named colour")] = (1, "a transparent surface that takes a drop (hit testing)"),
        [("SettingsUi/Pages/EditorCard.cs", "line")] = (1, "a chip's remove button has no edge"),
        [("SettingsUi/Pages/EditorCard.cs", "named colour")] = (2, "a swatch with no colour, and a chip's remove button, are empty (hit testing)"),
        [("SettingsUi/Registry/Setting.cs", "named colour")] = (2, "an empty colour (data)"),
        [("SettingsUi/Search/SearchBox.xaml", "line")] = (1, "the result list inside the popup's frame has no edge of its own"),
        [("SettingsUi/Search/SearchBox.xaml", "named colour")] = (1, "the result list inside the popup's frame has no surface of its own"),
        [("SettingsUi/SettingsShell.xaml.cs", "colour")] = (2, "the colour dialog's starting colour, and the colour handed to WinForms (data)"),
        [("SettingsUi/Theme/Base/BaseTheme.xaml", "colour")] = (1, "the avatar's letter, #000000 (plan S1, ruling 14)"),
        [("SettingsUi/Styles/Classic.xaml", "colour")] = (1, "the old window's splitter strip, #1A1A3E: no token is a splitter"),
        [("SettingsUi/Styles/Classic.xaml", "named colour")] = (1, "a navigation entry's resting surface takes the mouse (transparent)"),
        [("SettingsUi/Theme/Kit/KitTheme.xaml", "colour")] = (2, "the plain slider's two edges, WPF's own #D6D6D6 and #ACACAC: no token is a slider's edge"),
        [("SettingsUi/Theme/Kit/KitTheme.xaml", "named colour")] = (36, "transparent surfaces that take the mouse (Classic's: a check box, a radio button, the slider's track, a dropdown's item, a list's and a table's rows, a menu's row, a column's grip; the flat shapes': a check box and its empty box, the round check and its empty circle, the switch, a radio button and its empty circle, the round slider and its fill, a dropdown's toggle, a joined button, a scroll bar's track; plan S4's: the filled-square check, the bar slider and its fill, the ring slider and its fill, the crossed check, the crossed radio button, the ruler, the inset check, the line slider and its fill, the block slider); the editable dropdown's box, Classic's and the flat one; the ruler's tick mask and the block slider's hatch (black: an alpha, not a colour)"),
        [("SettingsUi/Styles/Neon.xaml", "named colour")] = (2, "transparent surfaces that take the mouse (the key caps' frame, a joined button)"),
        [("SettingsUi/Styles/Capsule.xaml", "colour")] = (1, "the table's inset, #12161A, between the page and the input (spec §7.3): no token is an inset"),
        [("SettingsUi/Styles/Dusk.xaml", "colour")] = (1, "the warning pill's tint, #554720 (spec §7.11): no token is a warning's tint"),
        [("SettingsUi/Styles/WindowsContrast.cs", "colour")] = (1, "a Windows colour as GetSysColor gives it, made a WPF colour (data, not a look; final wave M-2)"),
        [("SettingsUi/Styles/Capsule.xaml", "line")] = (2, "a table row's line above it and the header's line between columns: no token is a table's line"),
        [("SettingsUi/Styles/Blueprint.xaml", "line")] = (4, "the drawn table: a row's line above it, a cell's and a head cell's line on its left (no token is a table's line); inside it a number with only an underline (its dropdown's outline is the cell's colour, fix round C)"),
        [("SettingsUi/Styles/Neon.xaml", "line")] = (2, "a key cap's 3 px bottom edge (a shape); a destructive button's 2 px critical edge (owner's decision, no token is a mark's width)"),
        [("SettingsUi/Styles/Neon.xaml", "radius")] = (1, "a key cap's corner, 5: no token is a key cap's corner"),
        [("SettingsUi/Theme/Kit/KitTheme.xaml", "radius")] = (8, "a radio button is a circle; the old window's button corner, 3 (its boxes had 2), on the button and the toggle button: no token is a button's corner; the round and the ring slider's tracks and fills are pills (2); the thin scroll bar's thumb (3)"),
        [("SettingsUi/Styles/Contrast.xaml", "named colour")] = (1, "the switch's surface takes the mouse (transparent), as the base's switch it copies"),
        [("SettingsUi/Theme/Kit/KitTheme.xaml", "line")] = (10, "the editable dropdown's text box has no edge of its own, Classic's, the flat one, the underlined one and the text one; the inset check's 1.5 px edge and the underlines' 3 px while focused: no token is a check's edge or a focused underline; the underlined dropdown's list, 1 px all round (its looks' control line is an underline, fix round D); the link help's hover edge and focus ring, 1 px all round (its looks' control line is an underline, final wave)"),
        [("SettingsUi/Styles/Ink.xaml", "font size")] = (1, "the slider's value at 20 (spec §7.12): no token is a value's size"),
        [("SettingsUi/Styles/Ink.xaml", "line")] = (2, "the header's 2 px rule and the rule over Simple and All settings (spec §7.12): no token is a page's rule"),
        [("SettingsUi/Theme/Base/BaseTheme.xaml", "line")] = (3, "an info line's and the save error's 3 px bars (shapes); a navigation entry has no edge"),
        [("SettingsUi/Theme/Base/BaseTheme.xaml", "named colour")] = (4, "transparent surfaces that take the mouse (the switch, a navigation entry, a flat look's navigation entry)"),
        [("SettingsUi/Theme/Base/BaseTheme.xaml", "radius")] = (6, "the dialog buttons' 5 (Fluent's controls have 4), pills (the chip, the switch), the open page's bar, the avatar (a circle, half its size)"),
        [("Views/AlertHistoryWindow.xaml", "font size")] = (3, "a window around the settings window, as Plan 4 drew it: sizes and colours of its own that no token holds at the same value in both Windows 11 and Classic, which stay pixel for pixel (final, plan S5)"),
        [("Views/AlertHistoryWindow.xaml", "line")] = (3, "a window around the settings window, as Plan 4 drew it: sizes and colours of its own that no token holds at the same value in both Windows 11 and Classic, which stay pixel for pixel (final, plan S5)"),
        [("Views/AlertHistoryWindow.xaml.cs", "radius")] = (1, "a window around the settings window, as Plan 4 drew it: sizes and colours of its own that no token holds at the same value in both Windows 11 and Classic, which stay pixel for pixel (final, plan S5)"),
        [("Views/QuickSwitchWheel.xaml", "colour")] = (1, "a window around the settings window, as Plan 4 drew it: sizes and colours of its own that no token holds at the same value in both Windows 11 and Classic, which stay pixel for pixel (final, plan S5)"),
        [("Views/QuickSwitchWheel.xaml", "font size")] = (3, "a window around the settings window, as Plan 4 drew it: sizes and colours of its own that no token holds at the same value in both Windows 11 and Classic, which stay pixel for pixel (final, plan S5)"),
        [("Views/QuickSwitchWheel.xaml", "line")] = (1, "a window around the settings window, as Plan 4 drew it: sizes and colours of its own that no token holds at the same value in both Windows 11 and Classic, which stay pixel for pixel (final, plan S5)"),
        [("Views/QuickSwitchWheel.xaml", "named colour")] = (1, "a window around the settings window, as Plan 4 drew it: sizes and colours of its own that no token holds at the same value in both Windows 11 and Classic, which stay pixel for pixel (final, plan S5)"),
        [("Views/QuickSwitchWheel.xaml.cs", "named colour")] = (2, "the alert badge's ink, black or white against a player-chosen severity colour: a contrast pair, not a look token"),
        [("Views/QuickSwitchWheel.xaml.cs", "font size")] = (3, "a window around the settings window, as Plan 4 drew it: sizes and colours of its own that no token holds at the same value in both Windows 11 and Classic, which stay pixel for pixel (final, plan S5)"),
        [("Views/QuickSwitchWheel.xaml.cs", "line")] = (2, "a window around the settings window, as Plan 4 drew it: sizes and colours of its own that no token holds at the same value in both Windows 11 and Classic, which stay pixel for pixel (final, plan S5)"),
        [("Views/QuickSwitchWheel.xaml.cs", "radius")] = (3, "a window around the settings window, as Plan 4 drew it: sizes and colours of its own that no token holds at the same value in both Windows 11 and Classic, which stay pixel for pixel (final, plan S5)"),
        [("Views/SetupWizard.xaml", "font size")] = (3, "the wizard's title (22) and its text (13, twice), as Plan 4 drew them: no token holds 22 or 13 in both Windows 11 and Classic, which stay pixel for pixel; its hints take Fx.Size.Caption (plan S5)"),
        [("Views/SetupWizard.xaml", "line")] = (5, "a window around the settings window, as Plan 4 drew it: sizes and colours of its own that no token holds at the same value in both Windows 11 and Classic, which stay pixel for pixel (final, plan S5)"),
        [("Views/SetupWizard.xaml", "radius")] = (2, "a window around the settings window, as Plan 4 drew it: sizes and colours of its own that no token holds at the same value in both Windows 11 and Classic, which stay pixel for pixel (final, plan S5)"),
        [("Views/StartupDialog.xaml", "font size")] = (1, "a window around the settings window, as Plan 4 drew it: sizes and colours of its own that no token holds at the same value in both Windows 11 and Classic, which stay pixel for pixel (final, plan S5)"),
        [("Views/UpdateDialog.xaml", "font size")] = (4, "a window around the settings window, as Plan 4 drew it: sizes and colours of its own that no token holds at the same value in both Windows 11 and Classic, which stay pixel for pixel (final, plan S5)"),
        [("Views/UpdateDialog.xaml", "line")] = (2, "a window around the settings window, as Plan 4 drew it: sizes and colours of its own that no token holds at the same value in both Windows 11 and Classic, which stay pixel for pixel (final, plan S5)"),
        [("Views/UpdateDialog.xaml.cs", "font size")] = (2, "a window around the settings window, as Plan 4 drew it: sizes and colours of its own that no token holds at the same value in both Windows 11 and Classic, which stay pixel for pixel (final, plan S5)"),
    };

    [Fact]
    public void NoNewLiteralOfTheLook()
    {
        var counts = new Dictionary<(string, string), int>();
        foreach (var file in LiteralFiles().Where(File.Exists))
        {
            var name = Path.GetRelativePath(RepoPaths.Root, file).Replace('\\', '/');
            foreach (var line in File.ReadAllLines(file))
            {
                var code = line.TrimStart();
                if (code.StartsWith("//", StringComparison.Ordinal) || code.StartsWith("<!--", StringComparison.Ordinal)) continue;
                foreach (var (kind, pattern) in LiteralKinds)
                {
                    int n = pattern.Matches(line).Count;
                    if (n > 0) counts[(name, kind)] = counts.GetValueOrDefault((name, kind)) + n;
                }
            }
        }
        var problems = new List<string>();
        foreach (var (key, n) in counts)
        {
            int allowed = Literals.TryGetValue(key, out var a) ? a.Count : 0;
            if (n != allowed) problems.Add($"{key.Item1}: {n} {key.Item2} literal(s), the list says {allowed}");
        }
        foreach (var key in Literals.Keys.Where(k => !counts.ContainsKey(k)))
            problems.Add($"{key.File}: no {key.Kind} literal left: take it off the list");
        Assert.True(problems.Count == 0, string.Join(" | ", problems));
    }

    private static readonly Regex OneLookUp = new(@"\b(Try)?FindResource\(""Fx\.");

    /// <summary>A look resource looked up once in code does not follow a live switch either: code uses
    /// SetResourceReference.</summary>
    [Fact]
    public void NoCodeLooksUpALookResourceOnce()
    {
        var found = Lines("*.cs").Where(l => OneLookUp.IsMatch(l.Text))
            .Select(l => $"{l.File}:{l.Line}").ToList();
        Assert.True(found.Count == 0, "look resources looked up once: " + string.Join(", ", found));
    }
}
