using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using Button = System.Windows.Controls.Button;
using ButtonBase = System.Windows.Controls.Primitives.ButtonBase;
using ComboBox = System.Windows.Controls.ComboBox;
using TextBox = System.Windows.Controls.TextBox;

namespace EveMultiPreview.Tests;

/// <summary>Alerts per group, the half a player sees (Plan 10, fix round E2): the card on Alerts › Events where an
/// event is switched on or off for one group. A player reads it to find out why a character was, or was not, told:
/// so it says what the rule does (when a character's groups disagree about an event, the event is on), and where the
/// card and the rule could disagree, the card asks the rule. Nothing here opens a window on the screen: the card is
/// built in no window, or in the off-screen settings window (ShellHarness).</summary>
public class GroupAlertsCardTests
{
    private const string A = "Fixture Alpha", B = "Fixture Bravo Two", C = "Fixture Charlie";
    private const string Rule = "custom:ab12cd34";

    private static void Colour(AppSettings s, string name, params string[] members) =>
        s.ThumbnailGroups.Add(new ThumbnailGroup { Name = name, Color = "#00FF00", Members = members.ToList() });

    private static void Keys(AppSettings s, string name, params string[] members) =>
        s.HotkeyGroups[name] = new HotkeyGroup { Characters = members.ToList() };

    private static string Text(params (string Group, string Event, bool On)[] choices)
    {
        string text = "";
        foreach (var (group, evt, on) in choices) text = GroupAlertChoices.Set(text, group, evt, on);
        return text;
    }

    private static string Str(string key) => SettingsContext.Str(key);

    private static IEnumerable<DependencyObject> Logical(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var deeper in Logical(child)) yield return deeper;
        }
    }

    /// <summary>Whether an element of the card is shown: neither it nor anything it stands in is collapsed.</summary>
    private static bool Shown(DependencyObject element, DependencyObject card)
    {
        for (var at = element; at != null && !ReferenceEquals(at, card); at = LogicalTreeHelper.GetParent(at))
            if (at is UIElement { Visibility: not Visibility.Visible }) return false;
        return true;
    }

    /// <summary>One row of the card: an event, its name, the mark of its severity (a ContentPresenter whose content is the severity's id, drawn by the look's Look.Severity) and the list with the group's choice.</summary>
    private sealed record Row(string Key, TextBlock Label, ContentPresenter? Severity, ComboBox List)
    {
        public string[] Offers => List.Items.Cast<string>().ToArray();
    }

    /// <summary>The card's rows, in the order of <see cref="GroupAlertsEditor.Keys"/>.</summary>
    private static List<Row> Rows(GroupAlertsEditor editor)
    {
        var lists = Logical(editor).OfType<ComboBox>().Where(list => list.Parent is Grid).ToList();
        Assert.Equal(editor.Keys.Count, lists.Count);
        return lists.Select((list, i) =>
        {
            var grid = (Grid)list.Parent;
            var texts = grid.Children.OfType<TextBlock>().Where(text => Grid.GetRow(text) == Grid.GetRow(list)).ToList();
            return new Row(editor.Keys[i], texts.Single(text => Grid.GetColumn(text) == 0), grid.Children.OfType<ContentPresenter>().SingleOrDefault(mark => Grid.GetRow(mark) == Grid.GetRow(list) && Grid.GetColumn(mark) == 1), list);
        }).ToList();
    }

    private static Row RowOf(GroupAlertsEditor editor, string key) => Rows(editor).Single(row => row.Key == key);

    /// <summary>The list that picks the group.</summary>
    private static ComboBox Picker(GroupAlertsEditor editor) => Logical(editor).OfType<ComboBox>().Single(list => list.Parent is not Grid);

    /// <summary>A button of the card, by the key of its text.</summary>
    private static Button? ButtonOf(DependencyObject card, string key) =>
        Logical(card).OfType<Button>().SingleOrDefault(button => ButtonKeys.Of(button) == key);

    /// <summary>A text of the card that follows a key of the catalog (it has no text of its own outside a window).</summary>
    private static TextBlock? Keyed(DependencyObject card, string key) => Logical(card).OfType<TextBlock>().SingleOrDefault(text => Loc.GetKey(text) == key);

    /// <summary>The one text of the card that reads exactly so.</summary>
    private static TextBlock Line(DependencyObject card, string text) => Logical(card).OfType<TextBlock>().Single(line => line.Text == text);

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    private static IReadOnlyDictionary<string, bool>? Stored(AppSettings s, string group) =>
        GroupAlertChoices.Read(s.GroupAlertProfiles).TryGetValue(group, out var chosen) ? chosen : null;

    // ── T8-I4: the lists a player reads and clicks ───────────────────────────

    /// <summary>T8-I4. No test touched the lists themselves: "Off for this group" could have stored ON, "As
    /// everyone" could have stored off, every list could have shown "As everyone" whatever was stored, and "(on)"
    /// and "(off)" could have been swapped. This drives the lists as a player does (the selected entry), both ways,
    /// on a built-in row whose event is on for everyone, on one whose event is off for everyone, and on a row of a
    /// rule of the player's own; and reads back what is STORED. Then what is stored must be what the lists show when
    /// the card is built again: after another group was picked, after Refresh, after the shown group is gone. Last,
    /// Clear, with the save timer disarmed first: it is saved, and every row is back on "As everyone".</summary>
    [Fact]
    public void TheLists_ShowWhatIsStored_AndStoreWhatIsPicked_OnABuiltInRowAndOnARulesRow() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var s = t.Service.Settings;
        Colour(s, "Miners", A, B);
        Keys(s, "Fleet", A, C);
        AlertFields.SetOn(s, "attack", true);                                        // on for everyone
        AlertFields.SetOn(s, "mine_cargo_full", false);                              // off for everyone
        Assert.True(t.Ctx.CustomAlerts.Save(new[] { new CustomAlertRule { Id = "ab12cd34", Name = "Fixture rule", Enabled = true, Pattern = "cyno" } }));
        var editor = new GroupAlertsEditor(t.Ctx);
        string asOn = Str("L.S.GroupAlerts.AsEveryoneOn"), asOff = Str("L.S.GroupAlerts.AsEveryoneOff"), on = Str("L.S.GroupAlerts.On"), off = Str("L.S.GroupAlerts.Off");
        Assert.Equal(4, new[] { asOn, asOff, on, off }.Distinct().Count());
        var clear = ButtonOf(editor, "L.S.GroupAlerts.Clear")!;
        void Pick(string key, int entry) => RowOf(editor, key).List.SelectedIndex = entry;
        int At(string key) => RowOf(editor, key).List.SelectedIndex;
        bool? Kept(string key) => Stored(s, editor.Selected!) is { } chosen && chosen.TryGetValue(key, out var value) ? value : null;

        // What each list offers; nothing is chosen, there is nothing to clear, and showing the card wrote nothing.
        Assert.Equal("Miners", editor.Selected);
        Assert.Equal(new[] { asOn, on, off }, RowOf(editor, "attack").Offers);
        Assert.Equal(new[] { asOff, on, off }, RowOf(editor, "mine_cargo_full").Offers);
        Assert.Equal(new[] { asOn, off }, RowOf(editor, Rule).Offers);               // a rule can be switched off for a group, not on
        Assert.All(Rows(editor), row => Assert.Equal(0, row.List.SelectedIndex));
        Assert.False(Shown(clear, editor));
        Assert.False(t.Timer.Armed);

        // A built-in row whose event is on for everyone: off, on, and back to as everyone.
        Pick("attack", 2);
        Assert.False(Kept("attack"));
        Assert.True(t.Timer.Armed);
        Assert.True(Shown(clear, editor));
        Pick("attack", 1);
        Assert.True(Kept("attack"));
        Pick("attack", 0);
        Assert.Null(Kept("attack"));
        Assert.Equal("", s.GroupAlertProfiles);
        Assert.False(Shown(clear, editor));

        // A built-in row whose event is off for everyone: on, off, and back.
        Pick("mine_cargo_full", 1);
        Assert.True(Kept("mine_cargo_full"));
        Pick("mine_cargo_full", 2);
        Assert.False(Kept("mine_cargo_full"));
        Pick("mine_cargo_full", 0);
        Assert.Null(Kept("mine_cargo_full"));

        // A rule's row: off (its second entry), and back.
        Pick(Rule, 1);
        Assert.False(Kept(Rule));
        Pick(Rule, 0);
        Assert.Null(Kept(Rule));
        Assert.Equal("", s.GroupAlertProfiles);

        // What is stored is what the lists show when they are built again.
        Pick("attack", 2);
        Pick("mine_cargo_full", 1);
        Pick(Rule, 1);
        var miners = new Dictionary<string, bool> { ["attack"] = false, ["mine_cargo_full"] = true, [Rule] = false };
        Assert.Equal(miners, Stored(s, "Miners"));
        editor.Select("Fleet");                                                      // another group, which chose nothing
        Assert.Equal("Fleet", Picker(editor).SelectedItem);
        Assert.All(Rows(editor), row => Assert.Equal(0, row.List.SelectedIndex));
        Assert.False(Shown(clear, editor));
        editor.Refresh();                                                            // the page is shown again: the same group, the same rows
        Assert.Equal("Fleet", editor.Selected);
        Assert.Equal("Fleet", Picker(editor).SelectedItem);
        Assert.Equal(AlertEvents.Listed.Count + 1, Rows(editor).Count);
        Picker(editor).SelectedItem = "Miners";                                      // the player picks in the list
        Assert.Equal("Miners", editor.Selected);
        Assert.Equal((2, 1, 1), (At("attack"), At("mine_cargo_full"), At(Rule)));
        Assert.True(Shown(clear, editor));
        Assert.Equal(miners, Stored(s, "Miners"));                                   // showing stores nothing

        // The switch for everyone changes: the first entry says so, and the group's choice stays where it is.
        AlertFields.SetOn(s, "attack", false);
        editor.Refresh();
        Assert.Equal(new[] { asOff, on, off }, RowOf(editor, "attack").Offers);
        Assert.Equal(2, At("attack"));

        // The shown group is gone: the first that is left is shown.
        editor.Select("Fleet");
        s.HotkeyGroups.Remove("Fleet");
        editor.Refresh();
        Assert.Equal(new[] { "Miners" }, editor.Groups);
        Assert.Equal("Miners", editor.Selected);
        Assert.Equal("Miners", Picker(editor).SelectedItem);
        Assert.Equal((2, 1, 1), (At("attack"), At("mine_cargo_full"), At(Rule)));

        // Clear, with the save timer disarmed first: it is saved, and every row is on "As everyone" again.
        t.Timer.Stop();
        Assert.False(t.Timer.Armed);
        t.Host.ChoiceAnswer = true;
        Click(clear);
        Assert.True(t.Timer.Armed);
        Assert.Equal("", s.GroupAlertProfiles);
        Assert.All(Rows(editor), row => Assert.Equal(0, row.List.SelectedIndex));
        Assert.False(Shown(clear, editor));
    });

    /// <summary>A screen reader names each list by its event and the group whose choice it holds, and the list that
    /// picks the group by what it picks. In the catalog's English, where a name has its two parts.</summary>
    [Fact]
    public void EveryList_IsNamedForAScreenReader_ByItsEventAndTheGroup() => Sta.Run(() =>
    {
        using var words = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        using var t = new TestSettings();
        var s = t.Service.Settings;
        Colour(s, "Miners", A);
        Keys(s, "Fleet", B);
        Assert.True(t.Ctx.CustomAlerts.Save(new[] { new CustomAlertRule { Id = "ab12cd34", Name = "Fixture rule", Enabled = true, Pattern = "cyno" } }));
        var editor = new GroupAlertsEditor(t.Ctx);
        Assert.Equal(words.Strings["L.S.GroupAlerts.Group"], AutomationProperties.GetName(Picker(editor)));
        foreach (var group in new[] { "Miners", "Fleet" })
        {
            editor.Select(group);
            var rows = Rows(editor);
            Assert.Equal("Fixture rule", rows.Single(row => row.Key == Rule).Label.Text);
            Assert.All(rows, row => Assert.Equal(string.Format(words.Strings["L.S.GroupAlerts.ChoiceFor"], row.Label.Text, group), AutomationProperties.GetName(row.List)));
            Assert.All(rows, row => Assert.Contains(group, AutomationProperties.GetName(row.List)));
            Assert.Equal(rows.Count, rows.Select(row => AutomationProperties.GetName(row.List)).Distinct().Count());        // no two lists share a name
        }
    });

    // ── T8-I1: what a member really gets ─────────────────────────────────────

    /// <summary>T8-I1. Under a group's rows the card says, for each member and event where the member gets something
    /// other than this group's row says, what it gets and which group decides. Here in the catalog's English, so that
    /// what the line names can be seen: the member, the event, and a group that says so. The sentence around them
    /// is the owner's.</summary>
    [Fact]
    public void TheWarning_NamesTheMemberTheEventAndAGroupThatSaysSo() => Sta.Run(() =>
    {
        using var words = new SurfaceHarness(SurfaceHarness.Catalog("en"));          // the catalog behind the card's texts; no window is made
        var en = words.Strings;
        using var t = new TestSettings();
        var s = t.Service.Settings;
        Colour(s, "Miners", A, B);
        Keys(s, "Fleet", A, C);
        Colour(s, "Wing", B, C);
        s.GroupAlertProfiles = Text(("Miners", "attack", false), ("Fleet", "attack", true), ("Wing", "decloak", false));
        string attack = en["L.AlertEvt.attack"], decloak = en["L.AlertEvt.decloak"];
        var editor = new GroupAlertsEditor(t.Ctx);                                   // Miners is shown

        // Alpha is in Fleet too, and Fleet says "on": the miners' "off" does not hold for Alpha. Bravo is in Wing too,
        // and Wing switched "Decloaked" off, which the miners left as everyone (on).
        Assert.Contains(A, editor.WarningLine);
        Assert.Contains(attack, editor.WarningLine);
        Assert.Contains("Fleet", editor.WarningLine);
        Assert.Contains(string.Format(en["L.S.GroupAlerts.GetsOn"], A, attack, "Fleet"), editor.WarningLine);
        Assert.Contains(string.Format(en["L.S.GroupAlerts.GetsOff"], B, decloak, "Wing"), editor.WarningLine);
        Assert.DoesNotContain(C, editor.WarningLine);                                // Charlie is no miner
        Assert.Contains("{0}", en["L.S.GroupAlerts.GetsOn"]);                        // names are arguments, never the format
        Assert.Contains("{2}", en["L.S.GroupAlerts.GetsOff"]);

        // Fleet's "on" holds for all of Fleet (on wins): nothing to say about it. Whether Charlie is told of a decloak is Wing's to decide.
        editor.Select("Fleet");
        Assert.Contains(string.Format(en["L.S.GroupAlerts.GetsOff"], C, decloak, "Wing"), editor.WarningLine);
        Assert.DoesNotContain(attack, editor.WarningLine);
        Assert.DoesNotContain(A, editor.WarningLine);

        // Members that get the same thing from the same group are one line, their names joined as the catalog joins a list.
        s.ThumbnailGroups[0].Members.Add(C);                                         // Charlie is a miner now too
        editor.Select("Miners");
        Assert.Contains(string.Format(en["L.S.GroupAlerts.GetsOn"], string.Format(en["L.S.GroupAlerts.Join"], A, C), attack, "Fleet"), editor.WarningLine);
        Assert.Contains(string.Format(en["L.S.GroupAlerts.GetsOff"], string.Format(en["L.S.GroupAlerts.Join"], B, C), decloak, "Wing"), editor.WarningLine);
    });

    /// <summary>The rule answers for every event some group chose about, also for one the card has no row for: a
    /// rule of the player's own that is switched off, a key from a file edited by hand. The card shows a difference
    /// only for an event it shows a row for. The story: Alpha, a miner, is decided by Fleet for "Under attack" (a
    /// row), for a rule that is switched off and for a key nobody knows (no rows). The card names Alpha once, for
    /// "Under attack". With nothing but the two events without a row it has nothing to say; and when the rule is
    /// switched on, its row is there and Alpha is named for it.</summary>
    [Fact]
    public void AMemberIsNamedOnlyForAnEventTheCardHasARowFor() => Sta.Run(() =>
    {
        using var words = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var en = words.Strings;
        using var t = new TestSettings();
        var s = t.Service.Settings;
        Colour(s, "Miners", A, B);
        Keys(s, "Fleet", A);
        const string off = "custom:ef56ab78", unknown = "no_such_event";
        var rule = new CustomAlertRule { Id = "ef56ab78", Name = "Fixture rule off", Enabled = false, Pattern = "bubble" };
        Assert.True(t.Ctx.CustomAlerts.Save(new[] { rule }));
        s.GroupAlertProfiles = Text(("Miners", "attack", false), ("Fleet", "attack", true), ("Fleet", off, false), ("Fleet", unknown, false));
        var editor = new GroupAlertsEditor(t.Ctx);                                   // Miners is shown

        Assert.Equal(new[] { "attack", off, unknown }, AlertProfiles.Overridden(s, "Miners").Select(o => o.Event));       // the rule answers for all three
        Assert.DoesNotContain(off, editor.Keys);                                     // the card has a row for one of them
        Assert.DoesNotContain(unknown, editor.Keys);
        Assert.Equal(new[] { (A, "attack", true, "Fleet") }, editor.Overridden);
        Assert.Single(Regex.Matches(editor.WarningLine, Regex.Escape(A)));           // Alpha is named once
        Assert.Contains(string.Format(en["L.S.GroupAlerts.GetsOn"], A, en["L.AlertEvt.attack"], "Fleet"), editor.WarningLine);
        Assert.DoesNotContain(rule.Name, editor.WarningLine);
        Assert.DoesNotContain("custom:", editor.WarningLine);
        Assert.DoesNotContain(unknown, editor.WarningLine);
        Assert.Equal(2, editor.WarningLine.Split((char)10).Length);                  // what the rule does, and one line under it

        s.GroupAlertProfiles = Text(("Fleet", off, false), ("Fleet", unknown, false));       // only what has no row
        editor.Refresh();
        Assert.Equal(2, AlertProfiles.Overridden(s, "Miners").Count);
        Assert.Empty(editor.Overridden);
        Assert.Equal("", editor.WarningLine);

        rule.Enabled = true;                                                         // the rule is switched on: it has a row now
        Assert.True(t.Ctx.CustomAlerts.Save(new[] { rule }));
        editor.Look();
        Assert.Contains(off, editor.Keys);
        Assert.Equal(new[] { (A, off, false, "Fleet") }, editor.Overridden);
        Assert.Contains(string.Format(en["L.S.GroupAlerts.GetsOff"], A, rule.Name, "Fleet"), editor.WarningLine);
    });

    /// <summary>When two of a member's groups say "on", the rule names the first of them on the Groups page, and
    /// giving a group a colour moves it there. So WHICH group the card names can change; what the member gets does
    /// not, and either name is true. The card's words say that a group says on, never that it is "the" group that
    /// decides.</summary>
    [Fact]
    public void OfTwoGroupsThatSayOn_TheCardNamesTheFirstOnTheGroupsPage_AndEitherIsTrue() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var s = t.Service.Settings;
        Colour(s, "Miners", A);
        Keys(s, "Fleet", A);
        Keys(s, "Wing", A);
        s.GroupAlertProfiles = Text(("Miners", "attack", false), ("Fleet", "attack", true), ("Wing", "attack", true));
        var editor = new GroupAlertsEditor(t.Ctx);
        Assert.Equal(new[] { (A, "attack", true, "Fleet") }, editor.Overridden);

        MergedGroups.SetColor(s, MergedGroups.Build(s).Single(g => g.Name == "Wing"), "#FF0000");     // Wing now stands before Fleet
        Assert.Equal(new[] { "Miners", "Wing", "Fleet" }, MergedGroups.Build(s).Select(g => g.Name));
        editor.Look();
        Assert.Equal(new[] { (A, "attack", true, "Wing") }, editor.Overridden);
        var gate = new AlertProfiles();
        gate.Publish(s);
        Assert.True(gate.IsOn(A, "attack"));
        foreach (var lang in new[] { "en" }.Concat(LocalizationConsistencyTests.Languages))
            Assert.Contains("{2}", TestStrings.Load(lang)["L.S.GroupAlerts.GetsOn"]);        // the group is named in the line, as an argument
    });

    // ── T8-m7: list punctuation from the catalog ─────────────────────────────

    /// <summary>T8-m7. The names in the members line and in the warning are joined by the catalog, and the brackets
    /// are the catalog's too: a Japanese or Chinese line holds no ASCII comma, bracket or colon between its own
    /// full-width ones (the names themselves hold none).</summary>
    [Theory]
    [InlineData("ja")]
    [InlineData("zh")]
    [InlineData("en")]
    public void NamesInALine_AreJoinedByTheCatalog(string lang) => Sta.Run(() =>
    {
        using var words = new SurfaceHarness(SurfaceHarness.Catalog(lang));
        using var t = new TestSettings();
        var s = t.Service.Settings;
        Colour(s, "Miners", A, B);
        Keys(s, "Fleet", A, B, C);
        s.GroupAlertProfiles = Text(("Miners", "attack", false), ("Fleet", "attack", true));
        var editor = new GroupAlertsEditor(t.Ctx);
        Assert.Contains(A, editor.WarningLine);
        Assert.Contains(B, editor.WarningLine);
        if (lang != "en")
            foreach (var ascii in new[] { ", ", " (", ")", ": " })
            {
                Assert.DoesNotContain(ascii, editor.MembersLine);
                Assert.DoesNotContain(ascii, editor.WarningLine);
            }
        string both = string.Format(words.Strings["L.S.GroupAlerts.Join"], A, B);
        Assert.Contains(both, editor.MembersLine);
        Assert.Contains(both, editor.WarningLine);
    });

    // ── T8-m8: the severity mark ─────────────────────────────────────────────

    /// <summary>T8-m8. A row carries the mark the event table shows for that event: the severity, by its name. A rule
    /// of the player's own carries its own severity. (And a long event name ends in "…" rather than pushing the list
    /// out of the card.)</summary>
    [Fact]
    public void EachRow_CarriesTheSeverityMarkTheEventTableShowsForItsEvent() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        Colour(t.Service.Settings, "Miners", A);
        Assert.True(t.Ctx.CustomAlerts.Save(new[]
        {
            new CustomAlertRule { Id = "ab12cd34", Name = "Fixture rule", Enabled = true, Pattern = "cyno", Severity = AlertEvents.Critical },
            new CustomAlertRule { Id = "ef56ab78", Name = "Fixture rule two", Enabled = true, Pattern = "bubble" },     // a rule is a warning unless it says otherwise
        }));
        var rows = Rows(new GroupAlertsEditor(t.Ctx));
        Assert.Equal(AlertEvents.Listed.Count + 2, rows.Count);

        // The event table's own marks, by the key of the event's name.
        static bool NamesAnEvent(TextBlock text) => Grid.GetColumn(text) == 0 && Loc.GetKey(text)?.StartsWith("L.AlertEvt.", StringComparison.Ordinal) == true;
        var table = Logical(new EventTableEditor(t.Ctx)).OfType<Grid>().First(grid => grid.Children.OfType<TextBlock>().Any(NamesAnEvent));
        var marks = table.Children.OfType<TextBlock>().Where(NamesAnEvent)
            .ToDictionary(text => Loc.GetKey(text)!, text => (string)table.Children.OfType<ContentPresenter>().Single(mark => Grid.GetRow(mark) == Grid.GetRow(text) && Grid.GetColumn(mark) == 1).Content);
        Assert.Equal(AlertEvents.Listed.Count, marks.Count);

        foreach (var e in AlertEvents.Listed)
        {
            var row = rows.Single(r => r.Key == e.Key);
            Assert.True(row.Severity != null, e.Key + ": the row has no severity mark");
            Assert.Equal(marks[e.LabelKey], row.Severity!.Content);
            Assert.Equal(e.Severity, row.Severity!.Content);
            // Final review M-5: the mark is drawn by the look's Look.Severity (the word, not the raw id): a template put under
            // that key beside the presenter is the one it takes.
            var probe = new DataTemplate();
            row.Severity.Resources["Look.Severity"] = probe;
            Assert.True(ReferenceEquals(probe, row.Severity.ContentTemplate), e.Key + ": the mark is not drawn by Look.Severity");
        }
        Assert.Equal(AlertEvents.Critical, rows.Single(r => r.Key == Rule).Severity!.Content);
        Assert.Equal(AlertEvents.Warning, rows.Single(r => r.Key == "custom:ef56ab78").Severity!.Content);
        Assert.All(rows, row => Assert.Equal(TextTrimming.CharacterEllipsis, row.Label.TextTrimming));
    });

    // ── T7-m8: two groups of one name ────────────────────────────────────────

    /// <summary>T7-m8. Two colour groups can go by one name (the old settings window allows it). They are one entry
    /// on the card, with one set of choices and their members together, each once; and the members line says so.</summary>
    [Fact]
    public void TwoGroupsOfOneName_AreOneEntry_AndTheMembersLineSaysSo() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var s = t.Service.Settings;
        Colour(s, "Twins", A, B);
        Colour(s, "Twins", A.ToLowerInvariant(), C);                                 // the same character, spelt in another case
        Colour(s, "Solo", A);
        var editor = new GroupAlertsEditor(t.Ctx);
        Assert.Equal(new[] { "Twins", "Solo" }, editor.Groups);
        Assert.Equal(new[] { "Twins", "Solo" }, Picker(editor).Items.Cast<string>());
        Assert.Equal(new[] { A, B, C }, editor.Members);
        Assert.Contains(Str("L.S.GroupAlerts.SharedName"), editor.MembersLine);

        editor.Select("Solo");
        Assert.DoesNotContain(Str("L.S.GroupAlerts.SharedName"), editor.MembersLine);
        s.ThumbnailGroups[1].Members.Clear();
        s.ThumbnailGroups[0].Members.Clear();
        editor.Select("Twins");                                                      // nobody in either: both things are said
        Assert.Contains(Str("L.S.GroupAlerts.NoMembers"), editor.MembersLine);
        Assert.Contains(Str("L.S.GroupAlerts.SharedName"), editor.MembersLine);
    });

    // ── T8-m2: the row with the group and Clear wraps ────────────────────────

    /// <summary>T8-m2 (and the empty state of T8-m3). At the window's smallest width nothing on the page is cut off
    /// or past the edge in any language, with a group name of 60 characters and the Clear button shown, and with no
    /// group at all; and every control has a name for a screen reader.</summary>
    [Theory]
    [InlineData("en")]
    [InlineData("zh")]
    [InlineData("ru")]
    [InlineData("de")]
    [InlineData("fr")]
    [InlineData("es")]
    [InlineData("ja")]
    [InlineData("ko")]
    [InlineData("it")]
    [InlineData("pseudo")]
    public void AtTheSmallestWidth_NothingIsCutOff_WithALongGroupName_AndWithNoGroup(string lang) => Sta.Run(() =>
    {
        const string longName = "Rorqual support and boosting wing of the second mining fleet";
        Assert.Equal(60, longName.Length);
        string? font = lang is "ja" or "zh" or "ko" ? lang : null;
        var catalog = SurfaceHarness.Catalog(lang);

        using (var t = new TestSettings())
        {
            var s = t.Service.Settings;
            Colour(s, longName, A, B);
            Keys(s, "Fleet", A);
            s.GroupAlertProfiles = Text((longName, "attack", false), ("Fleet", "attack", true));
            using var h = new ShellHarness(t.Service, catalog, width: SettingsShell.ClosedMinWidth, fontLanguage: font);
            h.Open(AlertsPages.EventsId);
            var card = (GroupAlertsEditor)((EditorVM)h.Shell.Vm.Current!.Find(GroupAlertsEditor.ItemId)!).Element;
            Assert.Equal(longName, card.Selected);
            Assert.True(ButtonOf(card, "L.S.GroupAlerts.Clear")!.IsVisible, "the Clear button is not shown");
            Assert.NotEqual("", card.WarningLine);
            Assert.True(h.LayoutProblems().Count == 0, lang + ", a long group name: " + string.Join(" | ", h.LayoutProblems()));
            Assert.True(h.UnnamedControls().Count == 0, lang + ": " + string.Join(" | ", h.UnnamedControls()));
            Assert.True(h.RawKeys().Count == 0, lang + ": " + string.Join(" | ", h.RawKeys()));
        }

        using (var t = new TestSettings())
        {
            using var h = new ShellHarness(t.Service, catalog, width: SettingsShell.ClosedMinWidth, fontLanguage: font);
            h.Open(AlertsPages.EventsId);
            var card = (GroupAlertsEditor)((EditorVM)h.Shell.Vm.Current!.Find(GroupAlertsEditor.ItemId)!).Element;
            Assert.True(card.SaysNoGroups);
            Assert.True(ButtonOf(card, "L.S.GroupAlerts.OpenGroups")?.IsVisible == true, "no button to the Groups page");
            Assert.True(h.LayoutProblems().Count == 0, lang + ", no group: " + string.Join(" | ", h.LayoutProblems()));
            Assert.True(h.UnnamedControls().Count == 0, lang + ": " + string.Join(" | ", h.UnnamedControls()));
            Assert.True(h.RawKeys().Count == 0, lang + ": " + string.Join(" | ", h.RawKeys()));
        }
    });

    // ── T8-m6: Clear asks first ──────────────────────────────────────────────

    /// <summary>T8-m6. One click on Clear dropped every choice of the group. It asks first now, through the app's
    /// own choice dialog (the host's ConfirmChoice; never the Windows message box behind Confirm), and the question
    /// names the group. Only the first button clears. With nothing to clear nothing is asked.</summary>
    [Fact]
    public void Clear_AsksFirst_ThroughTheAppsOwnDialog_AndTheQuestionNamesTheGroup() => Sta.Run(() =>
    {
        using var words = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        using var t = new TestSettings();
        var s = t.Service.Settings;
        const string name = "Miners {0} {1}";                                        // a name is an argument of the question, never its format
        Colour(s, name, A);
        var editor = new GroupAlertsEditor(t.Ctx);
        var clear = ButtonOf(editor, "L.S.GroupAlerts.Clear")!;
        Click(clear);                                                                // nothing chosen: nothing to clear, nothing asked
        Assert.Empty(t.Host.Confirms);

        editor.Choose("attack", false);
        editor.Choose("decloak", false);
        string chosen = s.GroupAlertProfiles;
        t.Timer.Stop();

        foreach (bool? answer in new bool?[] { null, false })                        // Cancel (or the dialog closed), and the second button
        {
            t.Host.ChoiceAnswer = answer;
            Click(clear);
            Assert.Equal(chosen, s.GroupAlertProfiles);
            Assert.False(t.Timer.Armed);
        }
        Assert.Equal(2, t.Host.Confirms.Count);
        Assert.Equal(2, t.Host.ChoiceButtons.Count);                                 // both through the dialog whose buttons say what they do
        Assert.All(t.Host.ChoiceSafe, safe => Assert.Equal(SafeAnswer.Second, safe));   // P92: "Keep the choices" is the default
        Assert.Contains(name, t.Host.ConfirmBodies[0]);
        var (yes, no) = t.Host.ChoiceButtons[0];
        Assert.False(string.IsNullOrWhiteSpace(yes) || string.IsNullOrWhiteSpace(no) || yes == no, "the two buttons need a text each");

        t.Host.ChoiceAnswer = true;
        Click(clear);
        Assert.Equal("", s.GroupAlertProfiles);
        Assert.True(t.Timer.Armed);
        Assert.Equal(3, t.Host.ChoiceButtons.Count);
        editor.ClearGroup();                                                         // cleared already: not asked again
        Assert.Equal(3, t.Host.Confirms.Count);

        var code = File.ReadAllText(RepoPaths.File("SettingsUi", "Pages", "Alerts", "GroupAlertsEditor.cs"));
        Assert.DoesNotContain("Host.Confirm(", code);
        Assert.DoesNotContain("MessageBox", code);
    });

    /// <summary>T8-m6: the question as the card asks it, put into the app's own dialog off the screen (never modal):
    /// in every language it names the group, the two buttons and Cancel are there, and nothing is cut off or outside
    /// the dialog, also with a group name of 60 characters.</summary>
    [Theory]
    [InlineData("en")]
    [InlineData("zh")]
    [InlineData("ru")]
    [InlineData("de")]
    [InlineData("fr")]
    [InlineData("es")]
    [InlineData("ja")]
    [InlineData("ko")]
    [InlineData("it")]
    [InlineData("pseudo")]
    public void TheClearQuestion_FitsTheAppsOwnDialog(string lang) => Sta.Run(() =>
    {
        const string name = "Rorqual support and boosting wing of the second mining fleet";
        using var h = new SurfaceHarness(SurfaceHarness.Catalog(lang), lang is "ja" or "zh" or "ko" ? lang : null);
        using var t = new TestSettings();
        Colour(t.Service.Settings, name, A);
        var editor = new GroupAlertsEditor(t.Ctx);
        editor.Choose("attack", false);
        editor.ClearGroup();                                                         // asked, and not answered
        var (yes, no) = t.Host.ChoiceButtons.Single();
        Assert.Contains(name, t.Host.ConfirmBodies.Single());

        var dialog = h.Show(new ChoiceDialog(t.Host.Confirms.Single(), t.Host.ConfirmBodies.Single(), yes, no));
        var content = (FrameworkElement)dialog.Content;
        Assert.Empty(SurfaceHarness.CutOff(dialog));
        Assert.Empty(SurfaceHarness.RawKeys(dialog));
        var buttons = SurfaceHarness.Descendants(dialog).OfType<Button>().ToList();
        Assert.Equal(3, buttons.Count);
        Assert.Equal(new[] { yes, no }, buttons.Take(2).Select(button => button.Content as string));
        Assert.All(buttons, button => Assert.InRange(button.TranslatePoint(new System.Windows.Point(button.ActualWidth, 0), content).X, 0, content.ActualWidth + 0.5));
        Assert.All(SurfaceHarness.Texts(dialog), text => Assert.InRange(text.TranslatePoint(new System.Windows.Point(text.ActualWidth, 0), content).X, 0, content.ActualWidth + 0.5));
    });

    // ── T8-m3: the empty state ───────────────────────────────────────────────

    /// <summary>T8-m3. Without a group the card says so and offers the way to the page where one is made; it shows
    /// no group list, no Clear and no rows. With a group it is the other way round.</summary>
    [Fact]
    public void WithoutGroups_TheCardOffersTheWayToTheGroupsPage() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var empty = new GroupAlertsEditor(t.Ctx);
        Assert.True(empty.SaysNoGroups);
        Assert.Empty(empty.Keys);
        Assert.Empty(Rows(empty));
        Assert.True(Shown(Keyed(empty, "L.S.GroupAlerts.NoGroups")!, empty));
        Assert.False(Shown(Picker(empty), empty));
        Assert.False(Shown(ButtonOf(empty, "L.S.GroupAlerts.Clear")!, empty));
        var open = ButtonOf(empty, "L.S.GroupAlerts.OpenGroups");
        Assert.True(open != null && Shown(open, empty), "no button to the Groups page");
        Assert.Empty(t.Host.Navigations);
        Click(open!);
        Assert.Equal(new[] { (ClientsPages.GroupsId, (string?)null) }, t.Host.Navigations);

        Colour(t.Service.Settings, "Miners", A);
        empty.Refresh();                                                             // back from the Groups page, with a group
        Assert.False(empty.SaysNoGroups);
        Assert.NotEmpty(Rows(empty));
        Assert.False(Shown(Keyed(empty, "L.S.GroupAlerts.NoGroups")!, empty));
        Assert.False(Shown(ButtonOf(empty, "L.S.GroupAlerts.OpenGroups")!, empty));
        Assert.True(Shown(Picker(empty), empty));
    });

    // ── ruling D: a choice that can't be kept ────────────────────────────────

    /// <summary>Ruling D on the screen. The choices text has limits (GroupAlertChoices), and a choice that would cross
    /// one is not stored. The row then shows what IS stored again, and the card says in one line that no more
    /// choices fit; nothing is saved. A later choice that sticks, or another group, takes the line away.</summary>
    [Fact]
    public void AChoiceThatCantBeKept_LeavesTheRowOnWhatIsStored_AndTheCardSaysSo() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var s = t.Service.Settings;
        Colour(s, "Miners", A);
        Keys(s, "Fleet", B);
        Colour(s, new string('n', GroupAlertChoices.MaxName + 1), C);                // a name too long to hold any choice
        string full = "";
        for (int i = 0; i < GroupAlertChoices.MaxGroups - 1; i++) full = GroupAlertChoices.Set(full, "Ghost " + i, "attack", false);
        full = GroupAlertChoices.Set(full, "Fleet", "decloak", false);
        Assert.Equal(GroupAlertChoices.MaxGroups, GroupAlertChoices.Read(full).Count);        // as many groups as are read: no further group fits
        s.GroupAlertProfiles = full;
        var editor = new GroupAlertsEditor(t.Ctx);
        var notKept = Keyed(editor, "L.S.GroupAlerts.NotKept")!;
        bool Says() => Shown(notKept, editor) && notKept.Visibility == Visibility.Visible;
        Assert.False(Says());
        // RE2-m3: the line is a live region, and it is told to a screen reader when it comes (the card stands in no
        // window, so nobody but the card can have asked for the line's peer).
        Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(notKept));
        Assert.Null(UIElementAutomationPeer.FromElement(notKept));

        RowOf(editor, "attack").List.SelectedIndex = 2;                              // Miners: "Off for this group"
        Assert.Equal(full, s.GroupAlertProfiles);
        Assert.Equal(0, RowOf(editor, "attack").List.SelectedIndex);                 // the row is back on what is stored: as everyone
        Assert.True(Says(), "the card does not say that the choice was not kept");
        Assert.NotNull(UIElementAutomationPeer.FromElement(notKept));                // and it was told
        Assert.False(t.Timer.Armed);

        editor.Select("Fleet");                                                      // another group: the line is gone, and Fleet can still change its own
        Assert.False(Says());
        RowOf(editor, "attack").List.SelectedIndex = 1;
        Assert.True(Stored(s, "Fleet")!["attack"]);
        Assert.False(Says());
        // RE2-m3: a choice that is made already is kept. The same text comes back for it as for a choice that was
        // refused, so "kept" is what is read back, never "the text is another one".
        string same = s.GroupAlertProfiles;
        editor.Choose("attack", true);
        editor.Choose("decloak", false);                                             // stored before the test began
        Assert.Equal(same, s.GroupAlertProfiles);
        Assert.False(Says(), "a choice that was made already is taken for one that was not kept");

        editor.Select(s.ThumbnailGroups[1].Name);                                    // the name that holds none
        RowOf(editor, "attack").List.SelectedIndex = 2;
        Assert.Equal(0, RowOf(editor, "attack").List.SelectedIndex);
        Assert.True(Says());

        s.GroupAlertProfiles = GroupAlertChoices.Forget(s.GroupAlertProfiles, "Ghost 0");       // room for one more group
        editor.Select("Miners");
        RowOf(editor, "attack").List.SelectedIndex = 2;
        Assert.False(Stored(s, "Miners")!["attack"]);
        Assert.Equal(2, RowOf(editor, "attack").List.SelectedIndex);
        Assert.False(Says());
    });

    // ── T8-I2: the card follows what it shows ────────────────────────────────

    /// <summary>T8-I2. "As everyone (on)" went stale on its own page: the switch for everyone is in the table above
    /// the card. The card now looks every two seconds while it is shown (LiveRefresh calls Look), and is built again
    /// when what it shows is not what it was: a switch for everyone, a rule, a group, a member, a choice made
    /// elsewhere. While nothing changed nothing is built (the lists stay the same objects), and a choice made on the
    /// card itself is no change either. The timer is the window's; here the card is told to look.</summary>
    [Fact]
    public void TheCard_FollowsTheSwitchesTheRulesTheGroupsAndTheChoices_AndIsBuiltAgainOnlyWhenTheyChanged() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var s = t.Service.Settings;
        Colour(s, "Miners", A);
        Keys(s, "Fleet", B);
        var editor = new GroupAlertsEditor(t.Ctx);
        editor.Select("Fleet");
        string on = Str("L.S.GroupAlerts.AsEveryoneOn"), off = Str("L.S.GroupAlerts.AsEveryoneOff");
        var first = RowOf(editor, "attack").List;
        Assert.Equal(on, first.Items[0]);

        editor.Look();                                                               // nothing changed: nothing is built
        Assert.Same(first, RowOf(editor, "attack").List);

        AlertFields.SetOn(s, "attack", false);                                       // the switch in the table above the card
        Assert.Equal(on, RowOf(editor, "attack").List.Items[0]);                     // what the card says until it looks
        editor.Look();
        Assert.NotSame(first, RowOf(editor, "attack").List);
        Assert.Equal(off, RowOf(editor, "attack").List.Items[0]);
        Assert.Equal("Fleet", editor.Selected);                                      // and it still shows the group it showed

        var own = RowOf(editor, "decloak").List;                                     // a choice made on the card: the row is right already
        own.SelectedIndex = 2;
        editor.Look();
        Assert.Same(own, RowOf(editor, "decloak").List);

        Assert.True(t.Ctx.CustomAlerts.Save(new[] { new CustomAlertRule { Id = "ab12cd34", Name = "Fixture rule", Enabled = true, Pattern = "cyno" } }));
        Assert.DoesNotContain(Rule, editor.Keys);
        editor.Look();                                                               // a rule was switched on (Alerts › Custom rules)
        Assert.Contains(Rule, editor.Keys);

        Keys(s, "Wing", C);                                                          // a group was made (Clients › Groups)
        editor.Look();
        Assert.Equal(new[] { "Miners", "Fleet", "Wing" }, editor.Groups);
        s.HotkeyGroups["Fleet"].Characters.Add(C);                                   // a member was added
        editor.Look();
        Assert.Equal(new[] { B, C }, editor.Members);
        s.GroupAlertProfiles = Text(("Fleet", "attack", true));                      // the choices changed elsewhere (a profile was restored)
        editor.Look();
        Assert.Equal(1, RowOf(editor, "attack").List.SelectedIndex);
        Assert.Equal(0, RowOf(editor, "decloak").List.SelectedIndex);

        var code = File.ReadAllText(RepoPaths.File("SettingsUi", "Pages", "Alerts", "GroupAlertsEditor.cs"));
        Assert.Contains("LiveRefresh.Attach(this, Look);", code);                    // every two seconds while the card is shown, as the cards beside it
    });

    /// <summary>T8-I2: the card is never built again while one of its lists is open (the list would close under the
    /// player's pointer). The lists here are given a template without a drop-down, so that "open" shows nothing
    /// anywhere; the window is off the screen.</summary>
    [Fact]
    public void WhileOneOfItsListsIsOpen_TheCardIsNotBuiltAgain() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var s = t.Service.Settings;
        Colour(s, "Miners", A);
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var editor = new GroupAlertsEditor(t.Ctx);
        var window = h.Show(new Window { Content = editor, Width = 900, Height = 700 });
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);          // the window is loaded: a list opens only then

        foreach (var open in new Func<ComboBox>[] { () => RowOf(editor, "decloak").List, () => Picker(editor) })
        {
            var list = open();
            list.Template = new ControlTemplate(typeof(ComboBox));                   // no drop-down part: nothing is shown when it "opens"
            window.UpdateLayout();
            var row = RowOf(editor, "attack").List;
            bool wasOn = AlertFields.IsOn(s, "attack");
            list.IsDropDownOpen = true;
            Assert.True(list.IsDropDownOpen);

            AlertFields.SetOn(s, "attack", !wasOn);
            editor.Look();
            Assert.Same(row, RowOf(editor, "attack").List);                          // not while the list is open

            list.IsDropDownOpen = false;
            editor.Look();
            Assert.NotSame(row, RowOf(editor, "attack").List);                       // it follows once the list has closed
            Assert.Equal(h.Strings[wasOn ? "L.S.GroupAlerts.AsEveryoneOff" : "L.S.GroupAlerts.AsEveryoneOn"], RowOf(editor, "attack").List.Items[0]);
        }
    });

    // ── T8-m4: a warning, and heard ──────────────────────────────────────────

    /// <summary>T8-m4, what a screen reader gets. The members line and the warning are live regions and are announced
    /// when a group is picked (by the list, or from code); the list that picks the group carries both as its help
    /// text, so they are read to a player who tabs to it. The announcement itself can't be seen from inside the
    /// process: the peer it is raised on can, on a card that stands in no window.</summary>
    [Fact]
    public void WhenAGroupIsPicked_AScreenReaderHearsTheMembersLineAndTheWarning() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var s = t.Service.Settings;
        Colour(s, "Miners", A, B);
        Keys(s, "Fleet", A, C);
        s.GroupAlertProfiles = Text(("Miners", "attack", false), ("Fleet", "attack", true));
        var editor = new GroupAlertsEditor(t.Ctx);
        var members = Line(editor, editor.MembersLine);
        var warning = Line(editor, editor.WarningLine);
        Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(members));
        Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(warning));
        Assert.Null(UIElementAutomationPeer.FromElement(members));                   // in no window, and nobody picked a group yet
        Assert.Null(UIElementAutomationPeer.FromElement(warning));
        Assert.Contains(editor.MembersLine, AutomationProperties.GetHelpText(Picker(editor)));
        Assert.Contains(editor.WarningLine, AutomationProperties.GetHelpText(Picker(editor)));

        Picker(editor).SelectedItem = "Fleet";                                       // the player picks in the list
        Assert.Equal("Fleet", editor.Selected);
        Assert.Equal("", editor.WarningLine);                                        // Fleet's "on" holds
        Assert.NotNull(UIElementAutomationPeer.FromElement(members));
        Assert.Null(UIElementAutomationPeer.FromElement(warning));                   // nothing to warn of: nothing said
        Assert.Equal(editor.MembersLine, AutomationProperties.GetHelpText(Picker(editor)));

        var again = new GroupAlertsEditor(t.Ctx);
        again.Select("Fleet");
        again.Select("Miners");                                                      // from code (a search result)
        Assert.NotNull(UIElementAutomationPeer.FromElement(Line(again, again.MembersLine)));
        Assert.NotNull(UIElementAutomationPeer.FromElement(Line(again, again.WarningLine)));

        // A warning that comes with a choice is said as well.
        var third = new GroupAlertsEditor(t.Ctx);
        third.Select("Fleet");
        third.Choose("attack", null);                                                // Fleet says nothing now: Alpha gets the miners' "off"
        Assert.NotEqual("", third.WarningLine);
        Assert.NotNull(UIElementAutomationPeer.FromElement(Line(third, third.WarningLine)));
    });

    /// <summary>T8-m4, what a player sees: the warning has the theme's warning look (the coloured bar and the warning
    /// mark of an info line of that severity, which a screen reader reads as "Warning"), and its text is no grey
    /// caption. In the off-screen settings window, where the theme is.</summary>
    [Fact]
    public void TheWarning_HasTheThemesWarningLook() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var s = t.Service.Settings;
        Colour(s, "Miners", A, B);
        Keys(s, "Fleet", A, C);
        s.GroupAlertProfiles = Text(("Miners", "attack", false), ("Fleet", "attack", true));
        using var h = new ShellHarness(t.Service, ShellHarness.English());
        h.Open(AlertsPages.EventsId);
        var card = (GroupAlertsEditor)((EditorVM)h.Shell.Vm.Current!.Find(GroupAlertsEditor.ItemId)!).Element;
        var text = SurfaceHarness.Descendants(card).OfType<TextBlock>().Single(line => line.Text == card.WarningLine);
        Assert.True(text.IsVisible);
        System.Windows.Media.Color Theme(string key) => ((SolidColorBrush)h.Shell.FindResource(key)).Color;
        static System.Windows.Media.Color? Of(System.Windows.Media.Brush? brush) => (brush as SolidColorBrush)?.Color;
        Assert.NotEqual(Theme("Fx.TextBrush"), Theme("Fx.TextSecondaryBrush"));
        Assert.NotEqual(Theme("Fx.TextSecondaryBrush"), Of(text.Foreground));        // no grey caption
        Assert.Equal(Theme("Fx.TextBrush"), Of(text.Foreground));

        Border? bar = null;
        for (DependencyObject? at = text; at != null && !ReferenceEquals(at, card) && bar == null; at = VisualTreeHelper.GetParent(at))
            if (at is Border { BorderThickness.Left: > 0 } border && Of(border.BorderBrush) == Theme("Fx.WarningBrush")) bar = border;
        Assert.True(bar != null, "the warning stands in no bar of the warning colour");
        var mark = SurfaceHarness.Descendants(bar!).OfType<TextBlock>().Single(glyph => glyph.Text == ((char)0xE7BA).ToString());
        Assert.Equal(Theme("Fx.WarningBrush"), Of(mark.Foreground));
        Assert.Equal(TestStrings.English()["L.S.Info.Warning"], AutomationProperties.GetName(mark));

        // The rows come first: the warning is about them, and stands under them.
        var rows = SurfaceHarness.Descendants(card).OfType<ComboBox>().Where(list => list.Parent is Grid).ToList();
        Assert.True(text.TranslatePoint(new System.Windows.Point(0, 0), card).Y > rows[^1].TranslatePoint(new System.Windows.Point(0, 0), card).Y, "the warning is not under the rows");
    });

    /// <summary>IDEAS P88, what a player sees: a group name of 100 to 200 characters is not clipped without a sign. The
    /// group list of this card ends the name in an ellipsis (closed and open), stays within its own width limit, and
    /// has the whole name as its tooltip. Also run by the sound card's test (<see cref="GroupSoundsCardTests"/>).
    /// In the off-screen settings window, where the theme is.</summary>
    [Fact]
    public void TheGroupList_EndsALongNameInAnEllipsis_AndHasTheWholeNameAsItsTooltip() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        string name = "Fixture " + new string('W', 150);
        Colour(t.Service.Settings, name, A, B);
        Colour(t.Service.Settings, "Miners", C);
        using var h = new ShellHarness(t.Service, ShellHarness.English());
        h.Open(AlertsPages.EventsId);
        var card = (GroupAlertsEditor)((EditorVM)h.Shell.Vm.Current!.Find(GroupAlertsEditor.ItemId)!).Element;
        Assert.Equal(name, card.Selected);
        ClipsALongName(card, name);
    });

    /// <summary>A name's tooltip is a tooltip whose text is the whole name and wraps within a width: a name of 200
    /// characters is not one line across the screen (a plain string tooltip is).</summary>
    private static void TheWholeNameWraps(string name, object? tip)
    {
        var text = Assert.IsType<System.Windows.Controls.TextBlock>(Assert.IsType<System.Windows.Controls.ToolTip>(tip).Content);
        Assert.Equal(name, text.Text);
        Assert.Equal(System.Windows.TextWrapping.Wrap, text.TextWrapping);
        Assert.Equal(EditorCard.TipWidth, text.MaxWidth);
        text.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
        Assert.True(text.DesiredSize.Width <= EditorCard.TipWidth + 0.5, $"the tooltip text is {text.DesiredSize.Width} wide");
        Assert.True(text.DesiredSize.Height > text.FontSize * 1.5, "a long name did not wrap onto a second line");
    }

    /// <summary>The group list on a card, after the card is shown with <paramref name="name"/> as its selected group.</summary>
    internal static void ClipsALongName(FrameworkElement card, string name)
    {
        var list = SurfaceHarness.Descendants(card).OfType<ComboBox>().Single(box => box.Items.Contains(name));
        Assert.True(list.MaxWidth < 500, "the list has no width limit");
        Assert.True(list.ActualWidth <= list.MaxWidth + 0.5, $"the list is {list.ActualWidth} wide, its limit is {list.MaxWidth}");

        // The closed list: the name in the selection box ends in an ellipsis, is shorter than the name is, and says it all in a tooltip.
        var shown = SurfaceHarness.Descendants(list).OfType<TextBlock>().Single(text => text.Text == name && text.IsVisible);
        Assert.Equal(TextTrimming.CharacterEllipsis, shown.TextTrimming);
        TheWholeNameWraps(name, shown.ToolTip);
        var whole = new TextBlock { Text = name, FontFamily = shown.FontFamily, FontSize = shown.FontSize, FontWeight = shown.FontWeight };
        whole.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
        Assert.True(shown.ActualWidth > 0 && shown.ActualWidth < whole.DesiredSize.Width, "the name is not cut short in the closed list");

        // The open list: each item is the same, within the same limit.
        var slot = new ContentPresenter { Content = name, ContentTemplate = list.ItemTemplate };
        slot.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
        var item = SurfaceHarness.Descendants(slot).OfType<TextBlock>().Single();
        Assert.Equal(name, item.Text);
        Assert.Equal(TextTrimming.CharacterEllipsis, item.TextTrimming);
        TheWholeNameWraps(name, item.ToolTip);
        Assert.True(item.MaxWidth <= list.MaxWidth, "an open item may be wider than the list's limit");
    }

    // ── T8-I5: outside the card ──────────────────────────────────────────────

    /// <summary>The cards of Clients › Groups, one for each of the page's groups, in their order.</summary>
    private static List<Border> GroupCards(GroupsEditor page) => ((StackPanel)((StackPanel)page.Content).Children[1]).Children.OfType<Border>().ToList();

    /// <summary>The texts that are shown in a part of a page.</summary>
    private static List<string> ShownTexts(DependencyObject part) =>
        Logical(part).OfType<TextBlock>().Where(text => text.Text.Length > 0 && Shown(text, part)).Select(text => text.Text).ToList();

    /// <summary>T8-I5 (owner decision). Putting a character into a group can switch an alert off for it, and nothing
    /// on the Groups page said so. A group that has alert choices of its own now says so on its card there, by its
    /// name and with the place where they are made. The note follows a rename in place, and goes with the choices.</summary>
    [Fact]
    public void OnTheGroupsPage_AGroupThatHasAlertChoices_SaysSoOnItsCard() => Sta.Run(() =>
    {
        using var words = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var en = words.Strings;
        using var t = new TestSettings();
        var s = t.Service.Settings;
        Colour(s, "Miners", A);
        Keys(s, "Fleet", B);
        s.GroupAlertProfiles = Text(("Fleet", "attack", false));
        var page = new GroupsEditor(t.Ctx);
        Assert.Equal(new[] { "Miners", "Fleet" }, page.Groups.Select(group => group.Name));
        Assert.False(t.Timer.Armed);                                                 // showing a note writes nothing
        var cards = GroupCards(page);
        string Note(string name) => string.Format(en["L.S.GroupAlerts.Note"], name);
        Assert.Contains("{0}", en["L.S.GroupAlerts.Note"]);                          // a group's name is an argument, never the format
        Assert.Contains(en["L.S.Nav.Alerts"] + " › " + en["L.S.Page.alerts.events"], Note("x"));       // where the choices are made, by the window's own titles

        Assert.Contains(Note("Fleet"), ShownTexts(cards[1]));
        Assert.DoesNotContain(Note("Miners"), ShownTexts(cards[0]));
        Assert.DoesNotContain(Note("Fleet"), ShownTexts(cards[0]));

        var name = Logical(cards[1]).OfType<TextBox>().First();                      // the group is renamed in place: the card is not built again
        name.Text = "Wing {0}";
        name.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));
        Assert.Equal(new[] { "Wing {0}" }, GroupAlertChoices.Read(s.GroupAlertProfiles).Keys);
        Assert.Contains(Note("Wing {0}"), ShownTexts(cards[1]));
        Assert.DoesNotContain(Note("Fleet"), ShownTexts(cards[1]));

        s.GroupAlertProfiles = Text(("Miners", "decloak", true));                    // changed on the alerts page; the Groups page is shown again
        page.Refresh();
        cards = GroupCards(page);
        Assert.Contains(Note("Miners"), ShownTexts(cards[0]));
        Assert.DoesNotContain(Note("Wing {0}"), ShownTexts(cards[1]));
    });

    /// <summary>T8-I5: the same line stands under the event table when any group has choices, with the names of
    /// those groups (the groups of the Groups page, in its order; what is left of a group that is gone is no group).
    /// The switches in that table are for everyone, and a player who flips one must see that a group has its own.</summary>
    [Fact]
    public void UnderTheEventTable_ALineNamesTheGroupsThatHaveChoices() => Sta.Run(() =>
    {
        using var words = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var en = words.Strings;
        using var t = new TestSettings();
        var s = t.Service.Settings;
        Colour(s, "Miners", A);
        Keys(s, "Fleet", B);
        Keys(s, "Scouts", C);
        string Note(params string[] names) => string.Format(en["L.S.GroupAlerts.Note"], names.Aggregate((list, next) => string.Format(en["L.S.GroupAlerts.Join"], list, next)));
        var table = new EventTableEditor(t.Ctx);
        Assert.Equal("", table.GroupsNote);
        Assert.DoesNotContain(ShownTexts(table), text => text.Contains("Fleet") || text.Contains("Miners"));

        s.GroupAlertProfiles = Text(("Fleet", "attack", false), ("Miners", "decloak", true), ("Gone", "attack", false));
        table.Refresh();                                                             // the page is shown again
        Assert.Contains(Note("Miners", "Fleet"), ShownTexts(table));                // the page's order; "Scouts" chose nothing, "Gone" is no group
        Assert.Equal(Note("Miners", "Fleet"), table.GroupsNote);

        // A choice is made on the card further down while the page stays open: the table looks every two seconds
        // (LiveRefresh), at the line only. The table's switches are not built again.
        var switches = Logical(table).OfType<System.Windows.Controls.CheckBox>().ToList();
        s.GroupAlertProfiles = GroupAlertChoices.Set(s.GroupAlertProfiles, "Scouts", "attack", true);
        Assert.Equal(Note("Miners", "Fleet"), table.GroupsNote);
        table.ShowGroupsNote();
        Assert.Equal(Note("Miners", "Fleet", "Scouts"), table.GroupsNote);
        s.GroupAlertProfiles = "";                                                   // the last choice was cleared
        table.ShowGroupsNote();
        Assert.Equal("", table.GroupsNote);
        Assert.DoesNotContain(ShownTexts(table), text => text.Contains("Fleet") || text.Contains("Miners"));
        Assert.Equal(switches, Logical(table).OfType<System.Windows.Controls.CheckBox>());
        Assert.Contains("LiveRefresh.Attach(this, ShowGroupsNote);", File.ReadAllText(RepoPaths.File("SettingsUi", "Pages", "Alerts", "EventTableEditor.cs")));
        Assert.False(t.Timer.Armed);                                                 // showing a line writes nothing
    });

    // ── fix round G2: what the re-review of round E2 left over ───────────────

    /// <summary>RE2-I1 (the rest of T8-I2). A choice made on the card HID a change made elsewhere: the card noted
    /// "what I show is what the settings hold" after every choice, also when it had not looked since the switch for
    /// everyone was flipped. That is the feature's own way of use: "Under attack" off for everyone in the table, then
    /// on for one group on the card. The row went on saying "As everyone (on)" until the page was left, while the
    /// gate answered off. Now a choice made while the card is behind leaves it behind, and the next look builds it
    /// again: the row says what the gate answers.</summary>
    [Fact]
    public void AChoiceOnTheCard_DoesNotHideAChangeMadeElsewhere() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var s = t.Service.Settings;
        Colour(s, "Miners", A);
        Keys(s, "Fleet", B);
        var editor = new GroupAlertsEditor(t.Ctx);
        editor.Select("Fleet");
        string on = Str("L.S.GroupAlerts.AsEveryoneOn"), off = Str("L.S.GroupAlerts.AsEveryoneOff");
        Assert.Equal(on, RowOf(editor, "attack").List.Items[0]);

        AlertFields.SetOn(s, "attack", false);                                       // off for everyone, in the table above the card …
        RowOf(editor, "decloak").List.SelectedIndex = 2;                             // … and a choice on the card before its next look
        editor.Look();
        Assert.Equal(off, RowOf(editor, "attack").List.Items[0]);                    // the row follows
        var gate = new AlertProfiles();
        gate.Publish(s);
        Assert.False(gate.IsOn(B, "attack"));                                        // and says what the gate answers
        Assert.Equal(2, RowOf(editor, "decloak").List.SelectedIndex);                // the choice is kept, and shown
        Assert.False(Stored(s, "Fleet")!["decloak"]);
        Assert.Equal("Fleet", editor.Selected);

        // The other way round, with the choice made by code (a search result's action): on for everyone again.
        AlertFields.SetOn(s, "attack", true);
        editor.Choose("decloak", null);
        editor.Look();
        Assert.Equal(on, RowOf(editor, "attack").List.Items[0]);

        // While nothing changed elsewhere, a choice still builds nothing: the lists stay the same objects.
        var same = RowOf(editor, "attack").List;
        RowOf(editor, "decloak").List.SelectedIndex = 2;
        editor.Look();
        Assert.Same(same, RowOf(editor, "attack").List);
    });

    /// <summary>FX-m5, as RE2-I1 for a choice: picking a group, and clearing one, noted "what I show is what the
    /// settings hold" also when the card was behind, so a group made elsewhere stayed out of the picker until the page
    /// was left. Now each leaves a card that is behind still behind, and the next look builds it again.</summary>
    [Fact]
    public void PickingOrClearingAGroup_DoesNotHideAGroupMadeElsewhere() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var s = t.Service.Settings;
        Colour(s, "Miners", A);
        Keys(s, "Fleet", B);
        s.GroupAlertProfiles = Text(("Fleet", "decloak", false));
        var editor = new GroupAlertsEditor(t.Ctx);
        Assert.DoesNotContain("Roam", editor.Groups);

        Keys(s, "Roam", "Fixture Delta");                                            // a group made elsewhere, on Clients › Groups …
        editor.Select("Fleet");                                                      // … and a pick before the card's next look
        editor.Look();
        Assert.Contains("Roam", editor.Groups);                                      // the picker offers it
        Assert.Equal("Fleet", editor.Selected);

        Keys(s, "Haulers", "Fixture Echo");                                          // another one, and a clear before the next look
        t.Host.ChoiceAnswer = true;
        editor.ClearGroup();
        Assert.Empty(GroupAlertChoices.Read(s.GroupAlertProfiles));
        editor.Look();
        Assert.Contains("Haulers", editor.Groups);
    });

    /// <summary>RE2-m1. A look that builds the card again makes new lists; the keyboard, which was on a row's list,
    /// fell back to the window, and a player who works the card by keyboard had to tab back down to the row every
    /// two seconds in which something changed. Now the list of that row has the keyboard again after the look. A
    /// keyboard that was somewhere else stays where it was.</summary>
    [KeyboardFact]
    public void ALookThatBuildsTheCardAgain_LeavesTheKeyboardOnTheRowItWasOn() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var s = t.Service.Settings;
        Colour(s, "Miners", A);
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var editor = new GroupAlertsEditor(t.Ctx);
        var window = h.Show(new Window { Content = editor, Width = 900, Height = 700 });
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);

        var before = RowOf(editor, "decloak").List;
        before.Focus();
        Assert.True(before.IsKeyboardFocusWithin, "This test needs keyboard focus in its own off-screen window, and this session gave it none " +
            "(is the session locked, or without a desktop?). Nothing could be checked.");
        AlertFields.SetOn(s, "attack", !AlertFields.IsOn(s, "attack"));              // something changes elsewhere
        editor.Look();
        window.UpdateLayout();
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
        var after = RowOf(editor, "decloak").List;
        Assert.NotSame(before, after);                                               // the card was built again
        Assert.True(after.IsKeyboardFocusWithin, "the keyboard left the row's list");
        Assert.False(RowOf(editor, "attack").List.IsKeyboardFocusWithin);

        Picker(editor).Focus();                                                      // the keyboard is on the list that picks the group
        Assert.True(Picker(editor).IsKeyboardFocusWithin);
        AlertFields.SetOn(s, "attack", !AlertFields.IsOn(s, "attack"));
        editor.Look();
        window.UpdateLayout();
        Assert.True(Picker(editor).IsKeyboardFocusWithin);                           // it stays there
        Assert.DoesNotContain(Rows(editor), row => row.List.IsKeyboardFocusWithin);
    });

    /// <summary>RE2-m6. The warning is the rule in three sentences and a line for each case. It was told to a screen
    /// reader at EVERY pick of a group, also when it said what it had said before; and a warning that the card's own
    /// look brought (a choice changed elsewhere) was not told at all. Now it is told when its TEXT is not what it
    /// was: after a pick of a group, after a choice, and after a look; and not otherwise.</summary>
    [Fact]
    public void TheWarning_IsToldWhenItsTextChanged_AlsoAfterALook_AndNotAtEveryPick() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var s = t.Service.Settings;
        Colour(s, "Miners", A, B);
        Keys(s, "Fleet", A, C);
        s.GroupAlertProfiles = Text(("Miners", "attack", false), ("Fleet", "attack", true));
        var editor = new GroupAlertsEditor(t.Ctx);                                   // Miners: Alpha gets "on" from Fleet
        Assert.NotEqual("", editor.WarningLine);
        Assert.Equal(0, editor.WarningsSaid);                                        // built, not told: nobody picked anything yet

        editor.Select("Miners");                                                     // the group that is shown is picked again
        Assert.Equal(0, editor.WarningsSaid);                                        // the same text: not told again
        editor.Select("Fleet");                                                      // nothing to warn of
        Assert.Equal("", editor.WarningLine);
        Assert.Equal(0, editor.WarningsSaid);
        Picker(editor).SelectedItem = "Miners";                                      // the player picks in the list: the warning is there again
        Assert.Equal(1, editor.WarningsSaid);
        editor.Select("Miners");
        Assert.Equal(1, editor.WarningsSaid);

        editor.Look();                                                               // nothing changed: nothing built, nothing told
        Assert.Equal(1, editor.WarningsSaid);
        AlertFields.SetOn(s, "mine_cargo_full", !AlertFields.IsOn(s, "mine_cargo_full"));   // a change elsewhere that leaves the warning as it is
        string warned = editor.WarningLine;
        editor.Look();
        Assert.Equal(warned, editor.WarningLine);
        Assert.Equal(1, editor.WarningsSaid);

        s.GroupAlertProfiles = Text(("Miners", "attack", false), ("Fleet", "attack", true), ("Fleet", "decloak", false));   // changed elsewhere: Fleet now also …
        editor.Look();                                                               // … switches "Decloaked" off for Alpha
        Assert.NotEqual(warned, editor.WarningLine);
        Assert.Equal(2, editor.WarningsSaid);                                        // the look brought another warning: told
        s.GroupAlertProfiles = Text(("Miners", "attack", false));                    // and now nothing differs any more
        editor.Look();
        Assert.Equal("", editor.WarningLine);
        Assert.Equal(2, editor.WarningsSaid);                                        // a warning that is gone is not "told"

        editor.Select("Fleet");                                                      // Fleet says nothing: Alpha gets the miners' "off"
        Assert.NotEqual("", editor.WarningLine);
        Assert.Equal(3, editor.WarningsSaid);
        editor.Choose("decloak", false);                                             // a choice that leaves the warning as it is
        Assert.Equal(3, editor.WarningsSaid);
        editor.Choose("attack", true);                                               // a choice that takes it away
        Assert.Equal("", editor.WarningLine);
        Assert.Equal(3, editor.WarningsSaid);
        editor.Choose("attack", null);                                               // and one that brings it back
        Assert.Equal(4, editor.WarningsSaid);
    });

    /// <summary>RE2-m7. The note "Own alert choices for …" (on a group's card on Clients › Groups, and under the event
    /// table) named every group that had choices, also one WITHOUT members, whose choices count for nobody. It names
    /// only a group whose choices count now: one of the Groups page that has a member. RE2-m8: a member whose name is
    /// empty (a file edited by hand) is no member: it is not listed on the card, not counted, and makes no group count.</summary>
    [Fact]
    public void TheNote_NamesOnlyAGroupWhoseChoicesCount_AndAnEmptyNameIsNoMember() => Sta.Run(() =>
    {
        using var words = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var en = words.Strings;
        using var t = new TestSettings();
        var s = t.Service.Settings;
        Colour(s, "Miners", A);
        Colour(s, "Nobody");                                                         // a group without members
        Keys(s, "Ghosts", "");                                                       // a group whose only member has no name
        Keys(s, "Fleet", "", B);
        s.GroupAlertProfiles = Text(("Miners", "attack", false), ("Nobody", "attack", false), ("Ghosts", "attack", false), ("Fleet", "decloak", false));
        string Note(params string[] names) => string.Format(en["L.S.GroupAlerts.Note"], names.Aggregate((list, next) => string.Format(en["L.S.GroupAlerts.Join"], list, next)));

        Assert.Equal(Note("Miners", "Fleet"), new EventTableEditor(t.Ctx).GroupsNote);
        Assert.Equal(Note("Miners"), GroupAlertsEditor.Note(s, "Miners"));
        Assert.Equal("", GroupAlertsEditor.Note(s, "Nobody"));
        Assert.Equal("", GroupAlertsEditor.Note(s, "Ghosts"));
        Assert.Equal("", GroupAlertsEditor.Note(s, "No such group"));
        var page = new GroupsEditor(t.Ctx);
        var cards = GroupCards(page);
        Assert.Equal(new[] { "Miners", "Nobody", "Ghosts", "Fleet" }, page.Groups.Select(group => group.Name));
        Assert.Contains(Note("Miners"), ShownTexts(cards[0]));
        Assert.DoesNotContain(Note("Nobody"), ShownTexts(cards[1]));
        Assert.DoesNotContain(Note("Ghosts"), ShownTexts(cards[2]));
        Assert.Contains(Note("Fleet"), ShownTexts(cards[3]));

        // The card of the alerts page: an empty name is not listed and not counted.
        var editor = new GroupAlertsEditor(t.Ctx);
        editor.Select("Fleet");
        Assert.Equal(new[] { B }, editor.Members);
        Assert.Equal(string.Format(en["L.S.GroupAlerts.Members"], B), editor.MembersLine);
        editor.Select("Ghosts");
        Assert.Empty(editor.Members);
        Assert.Equal(en["L.S.GroupAlerts.NoMembers"], editor.MembersLine);

        s.ThumbnailGroups[1].Members.Add(C);                                         // "Nobody" gets a member: its choices count now
        Assert.Equal(Note("Nobody"), GroupAlertsEditor.Note(s, "Nobody"));
        Assert.Equal(Note("Miners", "Nobody", "Fleet"), GroupAlertsEditor.Note(s));
    });

    /// <summary>RE2-m7, the second half: the line under the event table looks every two seconds. After Clear on the
    /// card, on the same page, it named for up to two seconds a group that had no choices left. Now Clear tells the
    /// table at once. Both stand in one window here, off the screen, as they stand on one page.</summary>
    [Fact]
    public void AfterClear_TheLineUnderTheEventTable_FollowsAtOnce() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        using var t = new TestSettings();
        var s = t.Service.Settings;
        Colour(s, "Miners", A);
        Keys(s, "Fleet", B);
        s.GroupAlertProfiles = Text(("Miners", "attack", false), ("Fleet", "decloak", false));
        var table = new EventTableEditor(t.Ctx);
        var editor = new GroupAlertsEditor(t.Ctx);
        var both = new StackPanel();
        both.Children.Add(table);
        both.Children.Add(editor);
        h.Show(new Window { Content = new ScrollViewer { Content = both }, Width = 1000, Height = 700 });
        Assert.Contains("Miners", table.GroupsNote);
        Assert.Contains("Fleet", table.GroupsNote);

        t.Host.ChoiceAnswer = true;
        editor.ClearGroup();                                                         // Miners
        Assert.Equal(new[] { "Fleet" }, GroupAlertChoices.Read(s.GroupAlertProfiles).Keys);
        Assert.DoesNotContain("Miners", table.GroupsNote);                           // at once: nobody told the table to look
        Assert.Contains("Fleet", table.GroupsNote);
        editor.Select("Fleet");
        editor.ClearGroup();
        Assert.Equal("", table.GroupsNote);

        // A card that stands in no window clears all the same, and tells nobody.
        var alone = new GroupAlertsEditor(t.Ctx);
        alone.Choose("attack", false);
        alone.ClearGroup();
        Assert.Equal("", s.GroupAlertProfiles);
    });

    /// <summary>RE2-m2. Clear asks first, and the question is open for a while: the card can come to show another
    /// group meanwhile (its own look, when the shown group is deleted elsewhere), and the choices can change. Clear
    /// forgets the group it ASKED about, in the choices as they are when the answer comes. The fake host does here,
    /// while the question is open, what happens elsewhere meanwhile.</summary>
    [Fact]
    public void Clear_ForgetsTheGroupItAskedAbout_AlsoWhenTheCardShowsAnotherOneByTheTimeTheAnswerComes() => Sta.Run(() =>
    {
        using var words = new SurfaceHarness(SurfaceHarness.Catalog("en"));          // the catalog behind the question's text; no window is made
        using var t = new TestSettings();
        var s = t.Service.Settings;
        Colour(s, "Miners", A);
        Keys(s, "Fleet", B);
        s.GroupAlertProfiles = Text(("Miners", "attack", false), ("Fleet", "decloak", false));
        var editor = new GroupAlertsEditor(t.Ctx);
        Assert.Equal("Miners", editor.Selected);

        t.Host.ChoiceAnswer = true;
        t.Host.WhileAsked = () =>
        {
            editor.Select("Fleet");                                                  // the card shows Fleet by the time the answer comes
            s.GroupAlertProfiles = GroupAlertChoices.Set(s.GroupAlertProfiles, "Fleet", "attack", true);   // and Fleet got a choice meanwhile
        };
        editor.ClearGroup();
        Assert.Contains("Miners", t.Host.ConfirmBodies.Single());                    // the question was about the miners
        var left = GroupAlertChoices.Read(s.GroupAlertProfiles);
        Assert.Equal(new[] { "Fleet" }, left.Keys);                                  // the miners' choices are gone …
        Assert.Equal(new Dictionary<string, bool> { ["attack"] = true, ["decloak"] = false }, left["Fleet"]);   // … Fleet's are all there, the new one too
    });

    // ── the strings ──────────────────────────────────────────────────────────

    private static readonly string[] Added =
    {
        "L.S.GroupAlerts.GetsOn", "L.S.GroupAlerts.GetsOff", "L.S.GroupAlerts.Join", "L.S.GroupAlerts.SharedName", "L.S.GroupAlerts.ClearAsk",
        "L.S.GroupAlerts.ClearYes", "L.S.GroupAlerts.ClearNo", "L.S.GroupAlerts.OpenGroups", "L.S.GroupAlerts.NotKept", "L.S.GroupAlerts.Note",
    };

    private static readonly string[] Changed = { "L.S.GroupAlerts.Overridden", "L.Help.alerts.events.groups.Body" };

    /// <summary>What this round added to or changed in the catalog is in all nine languages with the placeholders,
    /// line breaks and bold marks of the English, the eight translations are marked as machine drafts, and a Chinese
    /// or Japanese text has no ASCII punctuation next to its own characters.</summary>
    [Fact]
    public void TheCardsTexts_AreInEveryLanguage_WithTheEnglishPlaceholders_AndTheTranslationsAreDrafts()
    {
        var english = TestStrings.English();
        var problems = new List<string>();
        static IEnumerable<string> Holes(string text) => Regex.Matches(text, @"\{\d\}").Select(m => m.Value).OrderBy(x => x, StringComparer.Ordinal);
        var cjkWithAscii = new Regex("[\\p{IsHiragana}\\p{IsKatakana}\\p{IsCJKUnifiedIdeographs}]\\s?[,:;(]|[,:;)][\\p{IsHiragana}\\p{IsKatakana}\\p{IsCJKUnifiedIdeographs}]|[)]\\s?[\\p{IsHiragana}\\p{IsKatakana}\\p{IsCJKUnifiedIdeographs}]");
        foreach (var key in Added.Concat(Changed))
        {
            Assert.True(english.ContainsKey(key), key + " is not in the English catalog");
            foreach (var lang in new[] { "en" }.Concat(LocalizationConsistencyTests.Languages))
            {
                var strings = TestStrings.Load(lang);
                if (!strings.TryGetValue(key, out var text)) { problems.Add($"{lang}:{key}: missing"); continue; }
                if (!Holes(text).SequenceEqual(Holes(english[key]))) problems.Add($"{lang}:{key}: placeholders");
                if (text.Count(c => c == '\n') != english[key].Count(c => c == '\n')) problems.Add($"{lang}:{key}: line breaks");
                if (Regex.Matches(text, @"\*\*").Count != Regex.Matches(english[key], @"\*\*").Count) problems.Add($"{lang}:{key}: bold marks");
                var line = File.ReadLines(RepoPaths.File("Resources", $"Strings.{lang}.xaml")).Single(l => l.Contains("x:Key=\"" + key + "\"", StringComparison.Ordinal));
                if (line.TrimEnd().EndsWith("</sys:String> <!-- draft -->", StringComparison.Ordinal) != (lang != "en")) problems.Add($"{lang}:{key}: the draft mark");
                if (lang != "en" && text == english[key] && english[key].Any(char.IsLetter)) problems.Add($"{lang}:{key}: still English");
                if (lang is "zh" or "ja" && cjkWithAscii.IsMatch(text)) problems.Add($"{lang}:{key}: ASCII punctuation next to its own characters");
            }
        }
        Assert.True(problems.Count == 0, string.Join(" | ", problems));

        // The rule in the help's words is "on wins": the fourth point no longer speaks of a first group.
        var points = english["L.Help.alerts.events.groups.Body"].Split('\n').Where(l => l.StartsWith("- ", StringComparison.Ordinal)).ToList();
        Assert.Equal(8, points.Count);                                   // P109 added the Logi idle point, last
        Assert.DoesNotContain("first", points[3], StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("first", english["L.S.GroupAlerts.Overridden"], StringComparison.OrdinalIgnoreCase);
    }
}
