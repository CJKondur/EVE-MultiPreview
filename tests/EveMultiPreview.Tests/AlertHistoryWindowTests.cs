using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.Views;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using ComboBox = System.Windows.Controls.ComboBox;
using Control = System.Windows.Controls.Control;
using Key = System.Windows.Input.Key;
using Keyboard = System.Windows.Input.Keyboard;
using ListView = System.Windows.Controls.ListView;
using ListViewItem = System.Windows.Controls.ListViewItem;
using TextBox = System.Windows.Controls.TextBox;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #1: the history window. It is shown off-screen and without focus; its file dialog, its question and
/// its switch to a client are recorders; the history is a temp folder. Nothing here reaches a real client.</summary>
public class AlertHistoryWindowTests : IDisposable
{
    /// <summary>Noon on this PC's clock, whatever its time zone, so "today" holds the twelve hours before it everywhere.
    /// (A fixed UTC time put the start of "today" into the middle of the fixture on a PC east of UTC+5.)</summary>
    private static readonly DateTime Now = new DateTime(2026, 10, 10, 12, 0, 0, DateTimeKind.Local).ToUniversalTime();

    private readonly TempDir _t = new();
    private readonly AlertHistory _store;
    private readonly List<string> _switched = new();
    private readonly List<string> _asked = new();
    private string? _saveAs;
    private bool _confirm = true;
    /// <summary>This PC's list separator, as the window is told it: a test never depends on the PC's own.</summary>
    private string _listSeparator = ",";
    /// <summary>The "Keep an alert history" setting, as the window is told it.</summary>
    private bool _historyOn = true;
    /// <summary>Whether the settings file was read at startup, as the window is told it.</summary>
    private bool _settingsLoaded = true;
    private readonly HashSet<string> _running = new() { "Fixture Alpha", "Fixture Bravo Two" };

    public AlertHistoryWindowTests() => _store = new AlertHistory(_t.File("History"), new ErrorLog(() => _t.File("errors.txt")), () => Now);

    public void Dispose()
    {
        _store.Dispose();
        _t.Dispose();
    }

    private AlertHistoryActions Actions() => new()
    {
        SwitchTo = name => { _switched.Add(name); return _running.Contains(name); },
        PickSaveFile = suggested => { _asked.Add("save " + suggested); return _saveAs; },
        Confirm = (title, body) => { _asked.Add("confirm " + title); return _confirm; },
        UtcNow = () => Now,
        ListSeparator = () => _listSeparator,
        HistoryOn = () => _historyOn,
        SettingsLoaded = () => _settingsLoaded,
        Synchronous = true,
    };

    private void Record(int minutesAgo, string character = "Fixture Alpha", string type = "attack", string severity = "critical",
        string system = "Jita", AlertOutcome outcome = AlertOutcome.Shown, string? source = null, string? text = null, bool soundHeld = false) =>
        _store.Record(AlertHistory.Entry(Now.AddMinutes(-minutesAgo), character, type, severity, system, outcome, source, text, soundHeld));

    /// <summary>A busy hour: a fight, a miner, a custom rule's match, and an alert from three days ago.</summary>
    private void Fill()
    {
        Record(60 * 24 * 3, "Fixture Bravo Two", "system_change", "info", "Amarr");
        Record(50, "Fixture Bravo Two", "mine_cargo_full", "warning", "Perimeter", AlertOutcome.Muted);
        Record(30, "golden delta", "custom:ab12cd34", "warning", "HED-GP", AlertOutcome.NoWindow, "Cyno watch", "Fox-Trot Golden > cyno up on the gate");
        Record(12);
        Record(11);
        Record(10);
        Record(0, "Fixture Alpha", "decloak");
    }

    private AlertHistoryWindow Open(SurfaceHarness h, AppSettings? settings = null)
    {
        var window = h.Show(new AlertHistoryWindow(_store, settings ?? new AppSettings(), Actions()));
        window.UpdateLayout();
        return window;
    }

    private static T Find<T>(Window w, string name) where T : class => (T)w.FindName(name);

    private static void Click(Window w, string button) =>
        Find<Button>(w, button).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));

    /// <summary>What a filter list shows for one of its entries.</summary>
    private static string TextOf(object item) => (string)item.GetType().GetProperty("Text")!.GetValue(item)!;

    private static void Pick(Window w, string combo, string text)
    {
        var box = Find<ComboBox>(w, combo);
        box.SelectedItem = box.Items.Cast<object>().Single(i => TextOf(i) == text);
    }

    private static string[] Texts(Window w, string combo) => Find<ComboBox>(w, combo).Items.Cast<object>().Select(TextOf).ToArray();

    [Fact]
    public void TheWindow_ListsTodaysAlerts_NewestFirst_WithRepeatsAsOneRow() => Sta.Run(() =>
    {
        Fill();
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var w = Open(h);

        Assert.Equal(new[] { "Decloaked", "Under attack", "Cyno watch", "Cargo full" }, w.Rows.Select(r => r.Event));
        Assert.Equal(new[] { "", "×3", "", "" }, w.Rows.Select(r => r.Count));
        Assert.Equal(new[] { "now", "10 min", "30 min", "50 min" }, w.Rows.Select(r => r.Age));
        Assert.Equal(new[] { "Jita", "Jita", "HED-GP", "Perimeter" }, w.Rows.Select(r => r.SystemName));
        Assert.Equal(new[] { "", "", "No client window", "Muted" }, w.Rows.Select(r => r.Note));
        Assert.Equal("Fox-Trot Golden > cyno up on the gate", w.Rows[2].Text);
        Assert.Equal("", w.Rows[1].Text);                                    // a built-in alert keeps no log text
        Assert.Equal(Now.AddMinutes(-10).ToLocalTime().ToString("T"), w.Rows[1].Time);   // the run's newest
        Assert.Equal("Alerts: 6 in 4 rows", Find<TextBlock>(w, "TxtStatus").Text);       // T3-13: both numbers, since rows are folded
        Assert.Equal(6, w.Shown.Count);
        Assert.Equal(Visibility.Collapsed, Find<TextBlock>(w, "TxtEmpty").Visibility);
        Assert.Equal(Visibility.Collapsed, Find<Border>(w, "OffNotice").Visibility);     // the history is on: nothing to say
        Assert.Equal("Alert history", w.Title);
    });

    /// <summary>T3-13: the footer counts alerts. It names the rows too only when they are fewer, so a player who sees
    /// four rows under "Alerts: 6" is told why; with nothing folded it reads as it always did.</summary>
    [Fact]
    public void TheFooter_NamesTheRowsOnlyWhenAlertsAreFolded() => Sta.Run(() =>
    {
        Record(40, "Fixture Bravo Two", "mine_cargo_full", "warning", "Perimeter");
        Record(30);
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var w = Open(h);
        var status = Find<TextBlock>(w, "TxtStatus");
        Assert.Equal("Alerts: 2", status.Text);

        Record(29);                                                          // the same alert again: one row of two
        w.Reload();
        Assert.Equal("Alerts: 3 in 2 rows", status.Text);
        Assert.Equal(new[] { "×2", "" }, w.Rows.Select(r => r.Count));

        Pick(w, "CmbCharacter", "Fixture Bravo Two");                        // what is shown is what is counted
        Assert.Equal("Alerts: 1", status.Text);
    });

    /// <summary>T3-2: a row shows one matched text, one system and one outcome. Matches of one rule with different lines,
    /// the same alert in two systems, and the same alert muted and not, are rows of their own; so is the same alert
    /// after more than ten quiet minutes. A folded row's time says, as its tooltip, when its run began.</summary>
    [Fact]
    public void ARun_IsWhatARowCanShow() => Sta.Run(() =>
    {
        Record(45, system: "Perimeter");                                     // an hour's alerts for one character, oldest first
        Record(33);                                                          // twelve minutes later, another system
        Record(21);                                                          // twelve minutes on: too long a pause for one run
        Record(20, outcome: AlertOutcome.Muted);
        Record(19, outcome: AlertOutcome.Muted);
        Record(9, type: "custom:ab12cd34", source: "Cyno watch", text: "golden delta > cyno up");
        Record(8, type: "custom:ab12cd34", source: "Cyno watch", text: "golden delta > cyno on the gate");
        Record(7, type: "custom:ab12cd34", source: "Cyno watch", text: "golden delta > cyno on the gate");
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var w = Open(h);

        Assert.Equal(new[] { "×2", "", "×2", "", "", "" }, w.Rows.Select(r => r.Count));
        Assert.Equal(new[] { "golden delta > cyno on the gate", "golden delta > cyno up", "", "", "", "" }, w.Rows.Select(r => r.Text));
        Assert.Equal(new[] { "", "", "Muted", "", "", "" }, w.Rows.Select(r => r.Note));
        Assert.Equal(new[] { "Jita", "Jita", "Jita", "Jita", "Jita", "Perimeter" }, w.Rows.Select(r => r.SystemName));
        Assert.Equal("Alerts: 8 in 6 rows", Find<TextBlock>(w, "TxtStatus").Text);

        string At(int minutesAgo) => Now.AddMinutes(-minutesAgo).ToLocalTime().ToString("T");
        Assert.Equal(At(8) + " – " + At(7), w.Rows[0].TimeTip);              // the run, from its first to its last
        Assert.Equal(At(7), w.Rows[0].Time);
        Assert.Equal(At(9), w.Rows[1].TimeTip);                              // one alert: its time
        w.UpdateLayout();
        var list = Find<ListView>(w, "AlertList");
        string? TipOfTheTimeCell(int row) => SurfaceHarness.Descendants((ListViewItem)list.ItemContainerGenerator.ContainerFromIndex(row))
            .OfType<TextBlock>().First().ToolTip as string;
        Assert.Equal(w.Rows[0].TimeTip, TipOfTheTimeCell(0));
        Assert.Equal(w.Rows[1].Time, TipOfTheTimeCell(1));
    });

    /// <summary>A2-2: what folds is what a row shows. For every two outcomes an alert can have, two alerts that differ
    /// in nothing else are one row exactly when a row would show the same note for both: an alert that had its toast
    /// and one that had none show no note, so they fold; "Muted" and "No client window" each stand apart. "Off" is no
    /// outcome an alert in the history can have: an event that is off for its character was no alert, and the
    /// history keeps none (IDEAS #31), so it has no row and no note.</summary>
    [Fact]
    public void TwoAlertsAreOneRow_ExactlyWhenTheirRowsShowTheSameNote() => Sta.Run(() =>
    {
        var outcomes = Enum.GetValues<AlertOutcome>().Where(o => o != AlertOutcome.Off).ToArray();
        Assert.Equal(Enum.GetValues<AlertOutcome>().Length - 1, outcomes.Length);
        Record(190, "Alone " + AlertOutcome.Off, outcome: AlertOutcome.Off);
        var pairs = (from older in outcomes from newer in outcomes select (Older: older, Newer: newer)).ToList();
        // Each outcome alone, then each pair a minute apart, every one for a character of its own.
        for (int i = 0; i < outcomes.Length; i++) Record(200 + (20 * i), "Alone " + outcomes[i], outcome: outcomes[i]);
        for (int i = 0; i < pairs.Count; i++)
        {
            Record((2 * i) + 2, "Pair " + i, outcome: pairs[i].Older);
            Record((2 * i) + 1, "Pair " + i, outcome: pairs[i].Newer);
        }
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var w = Open(h);

        Assert.DoesNotContain(w.Rows, r => r.Character == "Alone " + AlertOutcome.Off);
        var note = outcomes.ToDictionary(o => o, o => w.Rows.Single(r => r.Character == "Alone " + o).Note);
        Assert.Equal(new[] { "", "", "Muted", "No client window", "Snoozed" },
            new[] { AlertOutcome.Shown, AlertOutcome.NoToast, AlertOutcome.Muted, AlertOutcome.NoWindow, AlertOutcome.Snoozed }.Select(o => note[o]));
        for (int i = 0; i < pairs.Count; i++)
        {
            var rows = w.Rows.Where(r => r.Character == "Pair " + i).ToList();
            bool alike = note[pairs[i].Older] == note[pairs[i].Newer];
            Assert.True(rows.Count == (alike ? 1 : 2), $"{pairs[i].Older} then {pairs[i].Newer}: {rows.Count} rows, their notes are \"{note[pairs[i].Older]}\" and \"{note[pairs[i].Newer]}\"");
            Assert.Equal(note[pairs[i].Newer], rows[0].Note);                // a row says what its newest alert came to
            Assert.Equal(alike ? "×2" : "", rows[0].Count);
        }
        Assert.True(pairs.Count >= 16);
    });

    /// <summary>T3-13 and T4-x: with "Keep an alert history" off the window shows what was kept before, and nothing new
    /// arrives. It says so in a line above the list, and stops saying it when the setting is switched on again.</summary>
    [Fact]
    public void WhileTheHistoryIsSwitchedOff_TheWindowSaysSo() => Sta.Run(() =>
    {
        Fill();
        _historyOn = false;
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var w = Open(h);
        var notice = Find<Border>(w, "OffNotice");
        var text = Find<TextBlock>(w, "TxtOff");

        Assert.Equal(Visibility.Visible, notice.Visibility);
        Assert.Equal("The alert history is switched off, so new alerts are not kept. Switch it on under Alerts › Alert hub.", text.Text);
        Assert.True(text.ActualHeight > 0 && notice.IsVisible, "the notice is not on screen");
        Assert.Equal(4, w.Rows.Count);                                       // what was kept is still listed
        Assert.Equal(System.Windows.Automation.AutomationLiveSetting.Polite, System.Windows.Automation.AutomationProperties.GetLiveSetting(text));
        // It stands above the list, below the filters.
        var list = Find<ListView>(w, "AlertList");
        double noticeBottom = notice.TransformToAncestor(w).Transform(new System.Windows.Point(0, notice.ActualHeight)).Y;
        double listTop = list.TransformToAncestor(w).Transform(new System.Windows.Point(0, 0)).Y;
        double filtersTop = Find<ComboBox>(w, "CmbRange").TransformToAncestor(w).Transform(new System.Windows.Point(0, 0)).Y;
        Assert.True(filtersTop < noticeBottom && noticeBottom <= listTop, "the notice is not between the filters and the list");

        _historyOn = true;                                                   // switched on in the settings window
        w.Reload();                                                          // any refresh looks again
        Assert.Equal(Visibility.Collapsed, notice.Visibility);

        _historyOn = false;
        Find<TextBox>(w, "TxtSearch").Text = "attack";                       // a filter change is a refresh too
        Assert.Equal(Visibility.Visible, notice.Visibility);

        _historyOn = true;                                                   // and so is the ten-second tick that ages the rows
        typeof(AlertHistoryWindow).GetMethod("TickAges", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(w, null);
        Assert.Equal(Visibility.Collapsed, notice.Visibility);
    });

    /// <summary>App tells the window whether the history is on by reading the setting each time it is asked.</summary>
    [Fact]
    public void App_TellsTheWindowWhetherTheHistoryIsOn()
    {
        Assert.True(new AlertHistoryActions().HistoryOn());                  // nothing said: nothing to warn about
        var code = File.ReadAllText(RepoPaths.File("App.xaml.cs"));
        Assert.Contains("HistoryOn = () => _settings.Settings.AlertHistoryEnabled,", code);
    }

    /// <summary>P70: a session whose settings file could not be read runs on defaults and records nothing, whatever the
    /// default for "Keep an alert history" is. The window says that, and not "switched off" (which sends the player to
    /// a switch that is not the cause). The notice follows the state at every refresh, and a notice that is already
    /// standing is announced again when its words change.</summary>
    [Fact]
    public void WhenTheSettingsCouldNotBeRead_TheWindowSaysNothingIsRecorded_NotThatTheHistoryIsOff() => Sta.Run(() =>
    {
        Fill();
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        _settingsLoaded = false;                                             // the setting itself reads "on": these are the defaults
        var w = Open(h);
        var notice = Find<Border>(w, "OffNotice");
        var text = Find<TextBlock>(w, "TxtOff");
        Assert.Equal(Visibility.Visible, notice.Visibility);
        Assert.Equal(h.Strings["L.Hist.NotLoaded"], text.Text);
        Assert.NotEqual(h.Strings["L.Hist.Off"], text.Text);
        Assert.Equal(4, w.Rows.Count);                                       // what was kept is still listed

        _historyOn = false;                                                  // off as well: the cause is the file, and the window says that
        w.Reload();
        Assert.Equal(h.Strings["L.Hist.NotLoaded"], text.Text);

        _settingsLoaded = true;                                              // (a later restore) the history is simply off
        w.Reload();
        Assert.Equal(h.Strings["L.Hist.Off"], text.Text);
        _settingsLoaded = false;
        w.Reload();
        Assert.Equal(h.Strings["L.Hist.NotLoaded"], text.Text);

        var line = InPlaceOf(w, "TxtOff");                                   // a line nothing was asked of yet
        w.Reload();                                                          // the same words again: not said again
        Assert.Equal((Visibility.Visible, 0), (notice.Visibility, line.PeersMade));
        _settingsLoaded = true;
        w.Reload();                                                          // other words in a line that stands: said again
        Assert.Equal((Visibility.Visible, 1), (notice.Visibility, line.PeersMade));
        w.Reload();
        Assert.Equal(1, line.PeersMade);

        _historyOn = true;
        w.Reload();
        Assert.Equal(Visibility.Collapsed, notice.Visibility);
    });

    /// <summary>App tells the window whether the settings file was read: its own answer, not the history setting.</summary>
    [Fact]
    public void App_TellsTheWindowWhetherTheSettingsWereRead()
    {
        Assert.True(new AlertHistoryActions().SettingsLoaded());             // nothing said: nothing to warn about
        var code = File.ReadAllText(RepoPaths.File("App.xaml.cs"));
        Assert.Contains("SettingsLoaded = () => _settings.LoadedSuccessfully,", code);
    }

    /// <summary>P70: a day file that could not be read used to be left out with the error log as the only word of it,
    /// so a list with a hole in it looked complete. The status says how many days were left out, and says nothing
    /// when none were.</summary>
    [Fact]
    public void TheStatus_SaysHowManyDaysCouldNotBeRead() => Sta.Run(() =>
    {
        Fill();
        Assert.True(_store.Flush(TimeSpan.FromSeconds(10)));
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var w = Open(h);
        var status = Find<TextBlock>(w, "TxtStatus");
        Assert.DoesNotContain(string.Format(h.Strings["L.Hist.UnreadDays"], 1), status.Text);
        Assert.Equal(string.Format(h.Strings["L.Hist.CountRows"], 6, 4), status.Text);

        var days = Directory.GetFiles(_t.File("History"), "alerts-*.jsonl");
        Assert.NotEmpty(days);
        var held = days.Select(d => new FileStream(d, FileMode.Open, FileAccess.ReadWrite, FileShare.None)).ToList();
        try
        {
            w.Reload();                                                      // every day is another program's for now
            // Only the days the range reaches are opened, so the number is however many of them there are.
            Assert.True(Enumerable.Range(1, days.Length).Any(n => status.Text.Contains(string.Format(h.Strings["L.Hist.UnreadDays"], n))), status.Text);
            Assert.StartsWith(string.Format(h.Strings["L.Hist.Count"], 0), status.Text);       // the count itself is still first
        }
        finally { foreach (var stream in held) stream.Dispose(); }

        w.Reload();                                                          // let go: the days are back, and so is the plain count
        Assert.Equal(string.Format(h.Strings["L.Hist.CountRows"], 6, 4), status.Text);
    });

    /// <summary>The count in every language: one {0}, the number, and a form that needs no plural noun (Russian puts
    /// the count after a colon).</summary>
    [Fact]
    public void TheTwoNewLines_AreInNineLanguages()
    {
        NewKeys.InNineLanguages("L.Hist.UnreadDays", "L.Hist.NotLoaded");
        foreach (var lang in new[] { "en", "de", "fr", "es", "it", "ru", "zh", "ja", "ko" })
        {
            var catalog = SurfaceHarness.Catalog(lang);
            var unread = catalog["L.Hist.UnreadDays"];
            Assert.Single(System.Text.RegularExpressions.Regex.Matches(unread, @"\{0\}"));
            Assert.DoesNotContain("{1}", unread);
            Assert.DoesNotContain("{0", catalog["L.Hist.NotLoaded"]);
            Assert.DoesNotContain("switched off", catalog["L.Hist.NotLoaded"]);
        }
        Assert.EndsWith(": {0}.", SurfaceHarness.Catalog("ru")["L.Hist.UnreadDays"]);
    }

    /// <summary>The bar has the colour the thumbnail flashed in: the event's own, else its severity's (AlertColours).</summary>
    [Fact]
    public void ARowsBar_HasTheAlertsColour() => Sta.Run(() =>
    {
        Fill();
        var s = new AppSettings();
        s.SeverityColors["warning"] = "#112233";
        s.AlertColors["decloak"] = "0xaabbcc";
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var w = Open(h, s);
        Assert.Equal(Color.FromRgb(0xAA, 0xBB, 0xCC), ((SolidColorBrush)w.Rows[0].Bar).Color);
        Assert.Equal(Color.FromRgb(0xFF, 0, 0), ((SolidColorBrush)w.Rows[1].Bar).Color);            // critical, the default red
        Assert.Equal(Color.FromRgb(0x11, 0x22, 0x33), ((SolidColorBrush)w.Rows[2].Bar).Color);      // a custom rule: its severity's
        Assert.Equal("Warning", w.Rows[2].SeverityName);
        Assert.Contains("Critical", w.Rows[1].ReadOut);                      // the colour never stands alone: a screen reader hears the severity
    });

    [Fact]
    public void RangeAndFilters_ChooseWhatIsListed() => Sta.Run(() =>
    {
        Fill();
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var w = Open(h);
        Assert.Equal(new[] { "Today", "Last 7 days", "Everything kept" }, Texts(w, "CmbRange"));
        Assert.Equal(new[] { "All characters", "Fixture Alpha", "Fixture Bravo Two", "golden delta" }, Texts(w, "CmbCharacter"));
        Assert.Equal(new[] { "All alerts", "Cargo full", "Cyno watch", "Decloaked", "Under attack" }, Texts(w, "CmbEvent"));
        Assert.Equal(new[] { "All severities", "Critical", "Warning", "Info" }, Texts(w, "CmbSeverity"));

        Pick(w, "CmbRange", "Last 7 days");
        Assert.Equal(5, w.Rows.Count);                                       // the alert of three days ago too
        Assert.Contains("System changed", Texts(w, "CmbEvent"));

        Pick(w, "CmbCharacter", "Fixture Bravo Two");
        Assert.Equal(new[] { "Cargo full", "System changed" }, w.Rows.Select(r => r.Event));
        Pick(w, "CmbSeverity", "Info");
        Assert.Equal(new[] { "System changed" }, w.Rows.Select(r => r.Event));
        Pick(w, "CmbRange", "Today");                                        // a re-read keeps the choices that are still there
        Assert.Empty(w.Rows);
        Assert.Equal(Visibility.Visible, Find<TextBlock>(w, "TxtEmpty").Visibility);
        Assert.Equal("Fixture Bravo Two", TextOf(Find<ComboBox>(w, "CmbCharacter").SelectedItem));

        Pick(w, "CmbCharacter", "All characters");
        Pick(w, "CmbSeverity", "All severities");
        Find<TextBox>(w, "TxtSearch").Text = "GATE";                         // only the matched text has it, in small letters
        Assert.Equal(new[] { "Cyno watch" }, w.Rows.Select(r => r.Event));
        Find<TextBox>(w, "TxtSearch").Text = "";
        Pick(w, "CmbEvent", "Under attack");
        Assert.Equal("×3", Assert.Single(w.Rows).Count);
    });

    /// <summary>Switch, Enter on a row and a double-click all go the way a toast click goes; a client that is gone is
    /// said so, plainly.</summary>
    [Fact]
    public void Switch_BringsTheRowsClientToTheFront_OrSaysItIsNotRunning() => Sta.Run(() =>
    {
        Fill();
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var w = Open(h);
        var list = Find<ListView>(w, "AlertList");
        var button = Find<Button>(w, "BtnSwitch");
        Assert.False(button.IsEnabled);                                      // nothing selected yet
        Assert.False(button.IsDefault);                                      // T3-6: Enter belongs to the list, not to the whole window
        Click(w, "BtnSwitch");
        Assert.Empty(_switched);

        list.SelectedIndex = 1;
        Assert.True(button.IsEnabled);
        Click(w, "BtnSwitch");
        Assert.Equal(new[] { "Fixture Alpha" }, _switched);
        Assert.Equal("", w.Message);

        list.SelectedIndex = 2;                                              // golden delta has no client
        w.SwitchSelected();
        Assert.Equal(new[] { "Fixture Alpha", "golden delta" }, _switched);
        Assert.Equal("golden delta's client isn't running.", w.Message);
        Assert.Equal(Visibility.Visible, Find<TextBlock>(w, "TxtMessage").Visibility);
        list.SelectedIndex = 0;                                              // another row: the message goes
        Assert.Equal("", w.Message);

        // A double-click counts only on a row: not on a column header, the scroll bar or the list's empty part.
        w.UpdateLayout();
        var item = (ListViewItem)list.ItemContainerGenerator.ContainerFromIndex(0);
        var cell = SurfaceHarness.Descendants(item).OfType<TextBlock>().First();
        var header = SurfaceHarness.Descendants(list).OfType<GridViewColumnHeader>().First();
        Assert.True(AlertHistoryWindow.IsInsideARow(cell, list));
        Assert.True(AlertHistoryWindow.IsInsideARow(item, list));
        Assert.False(AlertHistoryWindow.IsInsideARow(header, list));
        Assert.False(AlertHistoryWindow.IsInsideARow(list, list));
        Assert.False(AlertHistoryWindow.IsInsideARow(null, list));
    });

    /// <summary>A key on <paramref name="on"/>, from a keyboard that holds no modifier (TestKeyboard).</summary>
    private static void Press(UIElement on, System.Windows.Input.Key key) =>
        on.RaiseEvent(new System.Windows.Input.KeyEventArgs(TestKeyboard.Device, PresentationSource.FromVisual(on)!, 0, key)
        {
            RoutedEvent = System.Windows.Input.Keyboard.KeyDownEvent,
        });

    /// <summary>A double-click as the list gets it: on <paramref name="on"/>, with that button.</summary>
    private static void DoubleClick(ListView list, object on, System.Windows.Input.MouseButton button) =>
        list.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, button)
        {
            RoutedEvent = Control.MouseDoubleClickEvent,
            Source = on,
        });

    /// <summary>T3-6: Enter switches only when it is pressed in the list. As the default button's key it also fired from
    /// the search box and the filter lists, where Enter is no wish to change clients.</summary>
    [Fact]
    public void Enter_SwitchesOnlyFromTheList() => Sta.Run(() =>
    {
        Fill();
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var w = Open(h);
        var list = Find<ListView>(w, "AlertList");
        list.SelectedIndex = 1;
        w.UpdateLayout();
        var row = (ListViewItem)list.ItemContainerGenerator.ContainerFromIndex(1);

        Press(Find<TextBox>(w, "TxtSearch"), System.Windows.Input.Key.Enter);
        Press(Find<ComboBox>(w, "CmbCharacter"), System.Windows.Input.Key.Enter);
        Press(Find<ComboBox>(w, "CmbRange"), System.Windows.Input.Key.Enter);
        Assert.Empty(_switched);                                             // not from the search box or a filter list

        Press(row, System.Windows.Input.Key.F2);                             // another key in the list is not Enter
        Assert.Empty(_switched);
        Press(row, System.Windows.Input.Key.Enter);
        Assert.Equal(new[] { "Fixture Alpha" }, _switched);

        list.SelectedItem = null;                                            // Enter with no row chosen does nothing
        Press(list, System.Windows.Input.Key.Enter);
        Assert.Single(_switched);
        Assert.DoesNotContain("IsDefault", File.ReadAllText(RepoPaths.File("Views", "AlertHistoryWindow.xaml")));
    });

    /// <summary>T3-6: only a double-click with the left button switches, and only on a row.</summary>
    [Fact]
    public void OnlyALeftDoubleClickOnARow_Switches() => Sta.Run(() =>
    {
        Fill();
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var w = Open(h);
        var list = Find<ListView>(w, "AlertList");
        list.SelectedIndex = 1;
        w.UpdateLayout();
        var cell = SurfaceHarness.Descendants((ListViewItem)list.ItemContainerGenerator.ContainerFromIndex(1)).OfType<TextBlock>().First();
        var header = SurfaceHarness.Descendants(list).OfType<GridViewColumnHeader>().First();

        DoubleClick(list, cell, System.Windows.Input.MouseButton.Right);
        DoubleClick(list, cell, System.Windows.Input.MouseButton.Middle);
        DoubleClick(list, cell, System.Windows.Input.MouseButton.XButton1);
        Assert.Empty(_switched);
        DoubleClick(list, header, System.Windows.Input.MouseButton.Left);    // a column header is no row
        DoubleClick(list, list, System.Windows.Input.MouseButton.Left);      // nor is the empty part of the list
        Assert.Empty(_switched);

        DoubleClick(list, cell, System.Windows.Input.MouseButton.Left);
        Assert.Equal(new[] { "Fixture Alpha" }, _switched);
    });

    /// <summary>P81: an alert whose sound do-not-disturb held says so in its row's note (the catalog's words), a screen
    /// reader reads it, and it is not folded into a run with the same alert whose sound played: the row would show
    /// two different things.</summary>
    [Fact]
    public void AnAlertWhoseSoundWasHeld_SaysSo_AndIsNotFoldedWithOneWhoseSoundPlayed() => Sta.Run(() =>
    {
        Record(5, soundHeld: true);
        Record(4);
        Record(3, soundHeld: true);
        Record(2, soundHeld: true);
        Record(1, "Fixture Bravo Two", "mine_cargo_full", "warning", "Perimeter", AlertOutcome.Muted);
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var w = Open(h);
        string held = TestStrings.English()["L.Hist.SoundHeld"];

        Assert.Equal(new[] { "Muted", held, "", held }, w.Rows.Select(r => r.Note));
        Assert.Equal(new[] { "", "×2", "", "" }, w.Rows.Select(r => r.Count));       // the two held alerts of 3 and 2 minutes ago are one run
        Assert.Contains(held, w.Rows[1].ReadOut);
        Assert.DoesNotContain(held, w.Rows[2].ReadOut);
        Assert.Equal(new[] { false, true, false, true }, w.Rows.Select(r => r.Row.Newest.SoundHeld));
    });

    /// <summary>P81: the CSV gets its new column at the end. A held alert has the catalog's "Yes" there, any other an
    /// empty cell, and every column before it is where it always was.</summary>
    [Fact]
    public void Export_HasASoundHeldColumnAtTheEnd() => Sta.Run(() =>
    {
        Record(2, soundHeld: true);
        Record(1, "Fixture Bravo Two", "decloak");
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var w = Open(h);
        _saveAs = _t.File("held.csv");
        Click(w, "BtnExport");
        var strings = TestStrings.English();
        var lines = File.ReadAllLines(_saveAs);
        Assert.EndsWith(",Alert key," + strings["L.Hist.Csv.SoundHeld"], lines[0]);
        Assert.EndsWith(",attack," + strings["L.Hist.Csv.Yes"], lines[2]);               // the older alert is below the newer one
        Assert.EndsWith(",decloak,", lines[1]);
        Assert.Equal(AlertHistoryCsv.Columns.Count, lines[0].Split(',').Length);          // a field of the header for every column
        Assert.Equal(AlertHistoryCsv.Columns.Count, lines[1].Split(',').Length);
    });

    [Fact]
    public void Export_WritesTheAlertsBehindTheRowsShown_AsCsv() => Sta.Run(() =>
    {
        Fill();
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var w = Open(h);
        Click(w, "BtnExport");                                               // cancelled in the file dialog: nothing happens
        Assert.Equal(new[] { "save alert-history-" + Now.ToLocalTime().ToString("yyyy-MM-dd") + ".csv" }, _asked);
        Assert.Equal("", w.Message);

        Pick(w, "CmbCharacter", "Fixture Alpha");
        _saveAs = _t.File("out.csv");
        Click(w, "BtnExport");
        var lines = File.ReadAllLines(_saveAs);
        Assert.Equal("Time (UTC),Local time,Character,Alert,Severity,System,Outcome,Text,Alert key,Sound held", lines[0].TrimStart((char)0xFEFF));
        Assert.Equal(5, lines.Length);                                       // the header and four alerts: every one of the run of three
        Assert.EndsWith(",Fixture Alpha,Decloaked,Critical,Jita,Shown,,decloak,", lines[1]);
        Assert.Equal("4 alerts written to out.csv", w.Message);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, File.ReadAllBytes(_saveAs).Take(3));

        _saveAs = Path.Combine(_t.Path, "no such folder", "out.csv");
        w.ExportShown();
        Assert.Equal("The file couldn't be written. Is it open in another program?", w.Message);
    });

    /// <summary>T3-1: on a PC that lists with a semicolon (German, French, Spanish, Italian, Russian Windows) Excel opens
    /// a comma file as one column. The window asks for the PC's list separator and writes a semicolon file there; any
    /// other separator gives a comma file. A formula another player typed behind a semicolon stays text either way.</summary>
    [Theory]
    [InlineData(";", ';')]
    [InlineData(",", ',')]
    [InlineData("\t", ',')]
    [InlineData("", ',')]
    public void Export_UsesASemicolonWhereThePcListsWithOne(string listSeparator, char separator) => Sta.Run(() =>
    {
        Record(0, "Fixture Alpha", "custom:ab12cd34", "warning", "HED-GP", AlertOutcome.Shown, "Cyno watch", "x;=cmd|' /C calc'!A0;");
        _listSeparator = listSeparator;
        _saveAs = _t.File("out.csv");
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var w = Open(h);

        w.ExportShown();

        var lines = File.ReadAllLines(_saveAs);
        Assert.Equal("Time (UTC),Local time,Character,Alert,Severity,System,Outcome,Text,Alert key,Sound held".Replace(',', separator),
            lines[0].TrimStart((char)0xFEFF));
        Assert.EndsWith(",Fixture Alpha,Cyno watch,Warning,HED-GP,Shown,".Replace(',', separator) + "\"x;'=cmd|' /C calc'!A0;\"" + separator + "custom:ab12cd34" + separator, lines[1]);
        Assert.Equal("1 alerts written to out.csv", w.Message);
    });

    /// <summary>A2-4: a PC can list with something that is neither a comma nor a semicolon (an Arabic or Persian Windows
    /// lists with the Arabic semicolon or the Arabic comma). The file is written with commas all the same, and the
    /// window hands the PC's own separator to the writer as one more place where a spreadsheet on that PC could begin
    /// a cell: a formula another player typed behind it stays text. On a PC that lists with a comma, that character
    /// is a letter like any other.</summary>
    [Theory]
    [InlineData(0x061B)]                                                     // the Arabic semicolon
    [InlineData(0x060C)]                                                     // the Arabic comma
    public void Export_TakesThePcsOwnListSeparatorForAPlaceACellCanBegin(int codePoint) => Sta.Run(() =>
    {
        string own = ((char)codePoint).ToString();
        Record(0, "Fixture Alpha", "custom:ab12cd34", "warning", "HED-GP", AlertOutcome.Shown, "Cyno watch", "x" + own + "=cmd|' /C calc'!A0");
        _listSeparator = own;
        _saveAs = _t.File("out.csv");
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var w = Open(h);
        Assert.Equal("x" + own + "=cmd|' /C calc'!A0", w.Rows[0].Text);       // the history keeps what was typed

        w.ExportShown();

        var lines = File.ReadAllLines(_saveAs);
        Assert.Equal("Time (UTC),Local time,Character,Alert,Severity,System,Outcome,Text,Alert key,Sound held", lines[0].TrimStart((char)0xFEFF));
        Assert.EndsWith(",Fixture Alpha,Cyno watch,Warning,HED-GP,Shown,x" + own + "'=cmd|' /C calc'!A0,custom:ab12cd34,", lines[1]);

        _listSeparator = ",";
        w.ExportShown();
        Assert.EndsWith(",Fixture Alpha,Cyno watch,Warning,HED-GP,Shown,x" + own + "=cmd|' /C calc'!A0,custom:ab12cd34,", File.ReadAllLines(_saveAs)[1]);
    });

    /// <summary>The last column holds the line a rule of the player's own matched and, for "Left behind", where the
    /// others went. So it is headed "Text", in the window and in the CSV file, and in no language does the header
    /// still say that the text was matched or found.</summary>
    [Fact]
    public void TheLastColumn_IsHeadedText_InTheWindowAndInTheFile_InEveryLanguage()
    {
        Assert.Equal("Text", TestStrings.English()["L.Hist.Col.Text"]);
        Assert.Equal("Text", AlertHistoryCsv.Columns[7]);
        foreach (var (lang, matched) in new[]
                 {
                     ("zh", "匹配"), ("ru", "Найден"), ("de", "Gefunden"), ("fr", "trouvé"),
                     ("es", "encontrado"), ("ja", "一致"), ("ko", "일치"), ("it", "trovato"),
                 })
        {
            var header = TestStrings.Load(lang)["L.Hist.Col.Text"];
            Assert.False(string.IsNullOrWhiteSpace(header), lang);
            Assert.False(header.Contains(matched, StringComparison.OrdinalIgnoreCase), lang);
        }
        // The window's own English, for a catalog that lacks the key, is the same word; the file's header is the same key.
        var window = File.ReadAllText(RepoPaths.File("Views", "AlertHistoryWindow.xaml.cs"));
        Assert.Contains("TextColumn(\"L.Hist.Col.Text\", \"Text\", nameof(HistoryRowVM.TextShown), TextColumnMin);", window);
        Assert.Contains("Str(\"L.Hist.Col.Text\", AlertHistoryCsv.Columns[7])", window);
    }

    /// <summary>App leaves the list separator to the window's default, which asks Windows.</summary>
    [Fact]
    public void TheListSeparator_IsThisPcs_UnlessATestHandsOneIn()
    {
        Assert.Equal(System.Globalization.CultureInfo.CurrentCulture.TextInfo.ListSeparator, new AlertHistoryActions().ListSeparator());
        var previous = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("de-DE");
            Assert.Equal(";", new AlertHistoryActions().ListSeparator());
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("en-US");
            Assert.Equal(",", new AlertHistoryActions().ListSeparator());
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = previous; }
        Assert.DoesNotContain("ListSeparator", File.ReadAllText(RepoPaths.File("App.xaml.cs")));
    }

    [Fact]
    public void Clear_AsksFirst_ThenEmptiesTheHistory() => Sta.Run(() =>
    {
        Fill();
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var w = Open(h);
        _confirm = false;
        Click(w, "BtnClear");
        Assert.Equal(new[] { "confirm Clear the alert history?" }, _asked);
        Assert.Equal(4, w.Rows.Count);                                       // "No": nothing is deleted
        Assert.NotEmpty(Directory.GetFiles(_store.Folder));

        _confirm = true;
        Click(w, "BtnClear");
        Assert.Empty(w.Rows);
        Assert.Empty(Directory.GetFiles(_store.Folder));
        Assert.Equal("The alert history was cleared.", w.Message);
        Assert.Equal("Alerts: 0", Find<TextBlock>(w, "TxtStatus").Text);
    });

    /// <summary>T3-4 (with T2-1): a day file that is open in another program can't be deleted. The window must not say
    /// "cleared" then: it says the history couldn't be cleared, and lists what is left.</summary>
    [Fact]
    public void Clear_SaysSoWhenADayCouldNotBeDeleted_AndListsWhatIsLeft() => Sta.Run(() =>
    {
        Fill();
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var w = Open(h);
        Pick(w, "CmbRange", "Everything kept");
        Assert.Equal(5, w.Rows.Count);
        var threeDaysAgo = Path.Combine(_store.Folder, $"alerts-{Now.AddDays(-3):yyyy-MM-dd}.jsonl");
        Assert.True(File.Exists(threeDaysAgo));

        using (new FileStream(threeDaysAgo, FileMode.Open, FileAccess.Read, FileShare.Read))   // open elsewhere
            Click(w, "BtnClear");

        Assert.Equal("The history couldn't be cleared just now. Try again.", w.Message);
        Assert.Equal(new[] { "System changed" }, w.Rows.Select(r => r.Event));       // the day that stayed is still listed
        Assert.Equal("Alerts: 1", Find<TextBlock>(w, "TxtStatus").Text);
        Assert.Equal(new[] { threeDaysAgo }, Directory.GetFiles(_store.Folder));

        Click(w, "BtnClear");                                                // let go: now it clears
        Assert.Equal("The alert history was cleared.", w.Message);
        Assert.Empty(w.Rows);
    });

    [Fact]
    public void AnAlertThatArrivesWhileTheWindowIsOpen_IsListedAtTheNextReRead() => Sta.Run(() =>
    {
        Fill();
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var w = Open(h);
        var list = Find<ListView>(w, "AlertList");
        list.SelectedIndex = 2;
        Record(0, "Fixture Bravo Two", "fleet_invite", "warning", "Perimeter");
        w.Reload();                                                          // what the two-second timer does
        Assert.Equal("Fleet invite", w.Rows[0].Event);
        Assert.Equal("Cyno watch", ((HistoryRowVM)list.SelectedItem).Event); // the selection stays on its alert
    });

    /// <summary>T3-3: during a fight the selected alert keeps firing, so its run grows with every re-read. The selection
    /// stays on that run (Switch must not go dead), and a re-read doesn't wipe what the window last said.</summary>
    [Fact]
    public void AReRead_KeepsTheSelectedRunSelected_AndTheMessageShown() => Sta.Run(() =>
    {
        _running.Clear();                                                    // no client runs: Switch has something to say
        Fill();
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var w = Open(h);
        var list = Find<ListView>(w, "AlertList");
        var button = Find<Button>(w, "BtnSwitch");
        list.SelectedIndex = 1;                                              // the run of three attacks
        Assert.Equal("×3", ((HistoryRowVM)list.SelectedItem).Count);
        w.SwitchSelected();
        Assert.Equal("Fixture Alpha's client isn't running.", w.Message);

        Record(9);                                                           // the attack goes on: the run has a new newest alert
        Record(8);
        w.Reload();

        var selected = Assert.IsType<HistoryRowVM>(list.SelectedItem);
        Assert.Equal(("Under attack", "×5"), (selected.Event, selected.Count));
        Assert.Same(w.Rows[1], selected);
        Assert.True(button.IsEnabled);
        Assert.Equal("Fixture Alpha's client isn't running.", w.Message);    // putting the selection back is not the player choosing a row
        Assert.Equal(Visibility.Visible, Find<TextBlock>(w, "TxtMessage").Visibility);

        Find<TextBox>(w, "TxtSearch").Text = "attack";                       // a filter that keeps the run keeps the selection too
        Assert.Equal("×5", ((HistoryRowVM)list.SelectedItem).Count);
        Assert.Equal("Fixture Alpha's client isn't running.", w.Message);

        Find<TextBox>(w, "TxtSearch").Text = "";
        Assert.Equal("×5", ((HistoryRowVM)list.SelectedItem).Count);

        list.SelectedIndex = 0;                                              // the player picks another row: now the message goes
        Assert.Equal("", w.Message);
        Find<TextBox>(w, "TxtSearch").Text = "cargo";                        // a filter that drops the selected row drops the selection
        Assert.Null(list.SelectedItem);
        Assert.False(button.IsEnabled);
    });

    private static int Posts(Window w, Action act)
    {
        int posted = 0;
        System.Windows.Threading.DispatcherHookEventHandler count = (_, _) => posted++;
        w.Dispatcher.Hooks.OperationPosted += count;
        try { act(); }
        finally { w.Dispatcher.Hooks.OperationPosted -= count; }
        return posted;
    }

    /// <summary>Lets everything that waits on the window's dispatcher run, without waiting for a timer.</summary>
    private static void RunPosted(Window w) => w.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);

    private static System.Windows.Threading.DispatcherTimer ReloadTimer(AlertHistoryWindow w) =>
        (System.Windows.Threading.DispatcherTimer)typeof(AlertHistoryWindow)
            .GetField("_reloadTimer", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(w)!;

    /// <summary>T3-9: an alert is recorded on the log monitor's thread, and the window is told there. A hundred alerts
    /// before the window gets to look are one message to its thread, not a hundred; and the next burst is told again.</summary>
    [Fact]
    public void ABurstOfAlerts_IsOneMessageToTheWindowsThread() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var w = Open(h);
        RunPosted(w);
        Assert.False(ReloadTimer(w).IsEnabled);

        Assert.Equal(1, Posts(w, () => { for (int i = 0; i < 100; i++) Record(i % 50); }));
        RunPosted(w);
        Assert.True(ReloadTimer(w).IsEnabled);                               // the re-read is on its way: two seconds, however many alerts

        Assert.Equal(1, Posts(w, () => { for (int i = 0; i < 100; i++) Record(i % 50); }));   // the next burst is told again
        RunPosted(w);
        w.Reload();                                                          // what the timer does when it fires
        Assert.Equal(200, w.Shown.Count);
    });

    /// <summary>T3-12: a closed window is gone from the history's listeners and reads nothing more.</summary>
    [Fact]
    public void AClosedWindow_HearsOfNoMoreAlerts_AndReadsNothing() => Sta.Run(() =>
    {
        Fill();
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var w = Open(h);
        RunPosted(w);
        var before = w.Rows.Select(r => r.Event).ToArray();
        w.Close();

        Assert.Equal(0, Posts(w, () => Record(0, "Fixture Bravo Two", "fleet_invite", "warning", "Perimeter")));   // not told of the alert
        Assert.Equal(0, Posts(w, () => Assert.True(_store.Clear(TimeSpan.FromSeconds(10)))));                      // nor of a Clear
        w.Reload();                                                          // and asked to read, it doesn't
        Assert.Equal(before, w.Rows.Select(r => r.Event));
        Assert.False(ReloadTimer(w).IsEnabled);
    });

    /// <summary>IDEAS P70: the parsed days belong to the window: closing it lets go of them (AlertHistoryTests has the store's side).</summary>
    [Fact]
    public void AClosedWindow_LetsTheStoreForgetItsReads()
    {
        var code = SourceText.Code("Views", "AlertHistoryWindow.xaml.cs");
        int closed = code.IndexOf("Closed += (_, _) =>", StringComparison.Ordinal);
        Assert.True(closed >= 0);
        Assert.Contains("_store.ForgetReads();", code[closed..code.IndexOf("};", closed, StringComparison.Ordinal)]);
    }

    /// <summary>Text another player typed, and a rule name, are shown as plain text: markup in them is not read, and an
    /// underscore is an underscore (a label would take the first one for an access key and swallow it).</summary>
    [Fact]
    public void NamesAndMatchedText_AreShownAsTheyAre() => Sta.Run(() =>
    {
        Record(0, "Fixture_Alpha _x", "custom:ab12cd34", "info", "J_ita", AlertOutcome.Shown, "_<Run Text=\"x\"/> {Binding} a_b", "_<b>bold</b> {0} &amp; c_d __e");
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var w = Open(h);
        w.UpdateLayout();
        var list = Find<ListView>(w, "AlertList");
        var item = (ListViewItem)list.ItemContainerGenerator.ContainerFromIndex(0);
        var shown = SurfaceHarness.Descendants(item).OfType<TextBlock>().Select(t => t.Text).ToList();
        Assert.Contains("_<Run Text=\"x\"/> {Binding} a_b", shown);
        Assert.Contains("_<b>bold</b> {0} &amp; c_d __e", shown);
        Assert.Contains("Fixture_Alpha _x", shown);
        Assert.Contains("J_ita", shown);
        Assert.All(SurfaceHarness.Descendants(item).OfType<TextBlock>(), t => Assert.Empty(t.Inlines.OfType<System.Windows.Documents.Bold>()));
        Assert.Empty(SurfaceHarness.Descendants(item).OfType<AccessText>());
        // The tooltips are the same plain strings.
        var tips = SurfaceHarness.Descendants(item).OfType<TextBlock>().Select(t => t.ToolTip).ToList();
        Assert.All(tips, tip => Assert.True(tip is null or string, "a tooltip that is not plain text"));
        Assert.Contains("_<b>bold</b> {0} &amp; c_d __e", tips);
    });

    /// <summary>T3-8: a cell with nothing in it has no tooltip. An empty string for one still opens a tooltip: an empty
    /// box that follows the mouse across the Outcome and Matched-text columns of most rows.</summary>
    [Fact]
    public void AnEmptyCell_HasNoTooltip() => Sta.Run(() =>
    {
        Record(1, system: "");                                               // a built-in alert, shown, system not known
        Record(0, "golden delta", "custom:ab12cd34", "warning", "HED-GP", AlertOutcome.Muted, "Cyno watch", "Fox-Trot Golden > cyno up");
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var w = Open(h);
        w.UpdateLayout();
        var list = Find<ListView>(w, "AlertList");
        List<TextBlock> Cells(int row) =>
            SurfaceHarness.Descendants((ListViewItem)list.ItemContainerGenerator.ContainerFromIndex(row)).OfType<TextBlock>().ToList();

        var full = Cells(0);                                                 // time, age, character, alert, system, outcome, matched text
        Assert.Equal(7, full.Count);
        Assert.Equal(new[] { "golden delta", "Cyno watch", "HED-GP", "Muted", "Fox-Trot Golden > cyno up" }, full.Skip(2).Select(c => c.Text));
        Assert.All(full, cell => Assert.Equal(cell.Text, cell.ToolTip));     // a cell that is cut short shows the whole text

        var sparse = Cells(1);
        Assert.Equal(new[] { "Fixture Alpha", "Under attack", "", "", "" }, sparse.Skip(2).Select(c => c.Text));
        Assert.All(sparse.Skip(4), cell => Assert.Null(cell.ToolTip));       // system, outcome, matched text: empty, so none
        Assert.All(sparse.Take(4), cell => Assert.Equal(cell.Text, cell.ToolTip));
    });

    /// <summary>T3-7: a re-read replaces every row of the list. When the keyboard was in the list it is put back on the
    /// selected row, or the arrow keys would start from the top after every alert. A list that didn't have the keyboard
    /// doesn't take it.</summary>
    [KeyboardFact]
    public void AReRead_PutsTheKeyboardBackOnTheSelectedRow_WhenTheListHadIt() => Sta.Run(() =>
    {
        Fill();
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var w = Open(h);
        var list = Find<ListView>(w, "AlertList");
        var search = Find<TextBox>(w, "TxtSearch");
        list.SelectedIndex = 2;
        w.UpdateLayout();

        // The keyboard is somewhere else (the search box): a re-read leaves it there.
        search.Focus();
        Record(0, "Fixture Bravo Two", "fleet_invite", "warning", "Perimeter");
        w.Reload();
        Assert.False(list.IsKeyboardFocusWithin);
        Assert.Equal("Cyno watch", ((HistoryRowVM)list.SelectedItem).Event);

        // The keyboard is on the selected row.
        w.UpdateLayout();
        var row = (ListViewItem)list.ItemContainerGenerator.ContainerFromItem(list.SelectedItem);
        TakeKeyboard(row);
        Record(0, "Fixture Bravo Two", "fleet_invite", "warning", "Perimeter");
        w.Reload();

        w.UpdateLayout();
        var again = (ListViewItem)list.ItemContainerGenerator.ContainerFromItem(list.SelectedItem);
        Assert.NotSame(row, again);                                          // the rows are new
        Assert.Equal("Cyno watch", ((HistoryRowVM)list.SelectedItem).Event);
        Assert.True(again.IsKeyboardFocused, "the keyboard is not on the selected row after the re-read");
        Assert.True(list.IsKeyboardFocusWithin);
    });

    /// <summary>Puts the keyboard on an element of a test's window. The window is off-screen and was never activated,
    /// so the focus is this thread's own: nothing on the real desktop loses the keyboard. A session that gives a
    /// test no keyboard focus at all skips the tests that need it, with the reason ([KeyboardFact]). A test that
    /// runs still says so when it did not get the keyboard: it must not pass without having shown anything (A2-5:
    /// it used to return early there).</summary>
    private static void TakeKeyboard(UIElement element)
    {
        element.Focus();
        Assert.True(element.IsKeyboardFocused, "This test needs keyboard focus in its own off-screen window, and this session gave it none " +
            "(is the session locked, or without a desktop?). Nothing could be checked.");
    }

    /// <summary>Alerts that are a row each (each in another system), a minute apart, the newest "System 1": many more
    /// than the list shows at once.</summary>
    private void FillRows(int rows)
    {
        for (int i = rows; i >= 1; i--) Record(i, system: "System " + i);
    }

    /// <summary>The list's own scroll viewer (the first in it: the column headers have one of their own further in).</summary>
    private static ScrollViewer ScrollOf(ListView list) => SurfaceHarness.Descendants(list).OfType<ScrollViewer>().First();

    /// <summary>Scrolls the list so that the row with this index is its first, the way the mouse wheel does: the list
    /// moves, the keyboard stays where it is.</summary>
    private static void ScrollTo(Window w, ListView list, int row)
    {
        var scroll = ScrollOf(list);
        scroll.ScrollToVerticalOffset(row * scroll.ExtentHeight / list.Items.Count);
        Settle(w);
    }

    /// <summary>Lays the window out and lets everything that waits on its dispatcher run: a scroll that was asked for,
    /// rows the list makes in the background, a focus WPF moves a moment later.</summary>
    private static void Settle(Window w)
    {
        w.UpdateLayout();
        w.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
        w.UpdateLayout();
    }

    /// <summary>An alert arrives and the window reads again, as its two-second timer makes it.</summary>
    private void AnAlertArrives(AlertHistoryWindow w, int number)
    {
        Record(0, "Fixture Bravo Two", "fleet_invite", "warning", "Arrival " + number);
        w.Reload();
        Settle(w);
    }

    /// <summary>A2-1: with the keyboard in the list, a re-read used to scroll the list back to the selected row. While
    /// alerts arrive that is every two seconds, so a player with a row selected (a click on a row puts the keyboard on
    /// it) could not read older alerts during a fight. A re-read leaves the list where the player scrolled it. The
    /// selection stays on its row, and the keyboard stays in the list: on the list itself while the row is out of
    /// view, and on the row again at the first re-read that finds it in view.</summary>
    [KeyboardFact]
    public void AReRead_LeavesTheListWhereThePlayerScrolledIt_AlsoWithTheKeyboardInTheList() => Sta.Run(() =>
    {
        FillRows(200);
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var w = Open(h);
        var list = Find<ListView>(w, "AlertList");
        var scroll = ScrollOf(list);
        list.SelectedIndex = 3;
        w.UpdateLayout();
        TakeKeyboard((ListViewItem)list.ItemContainerGenerator.ContainerFromIndex(3));
        string Selected() => ((HistoryRowVM)list.SelectedItem).SystemName;
        ListViewItem? SelectedRow() => list.ItemContainerGenerator.ContainerFromItem(list.SelectedItem) as ListViewItem;

        ScrollTo(w, list, 100);                                              // the player reads older alerts
        double readingAt = scroll.VerticalOffset;
        Assert.True(readingAt > 50 && readingAt < scroll.ScrollableHeight, $"the list did not scroll: it is at {readingAt}");
        Assert.True(list.IsKeyboardFocusWithin, "the keyboard left the list when the list was scrolled");

        for (int alert = 1; alert <= 3; alert++)                             // and alerts keep arriving
        {
            AnAlertArrives(w, alert);
            Assert.True(readingAt == scroll.VerticalOffset, $"alert {alert}: the list went from {readingAt} to {scroll.VerticalOffset}");
            Assert.Equal("System 4", Selected());                            // the selection is where it was
            Assert.Equal(3 + alert, list.SelectedIndex);
            Assert.True(list.IsKeyboardFocusWithin, $"alert {alert}: the keyboard left the list");
        }
        Assert.Equal(203, w.Rows.Count);
        Assert.True(Find<Button>(w, "BtnSwitch").IsEnabled);

        ScrollTo(w, list, 0);                                                // back at the top: the selected row is in view again
        Assert.Equal(0, scroll.VerticalOffset);
        AnAlertArrives(w, 4);
        Assert.Equal(0, scroll.VerticalOffset);
        Assert.Equal("System 4", Selected());
        Assert.True(SelectedRow()?.IsKeyboardFocused == true, "the keyboard is not back on the selected row, which is in view");
    });

    /// <summary>A2-1: a re-read never scrolls the list, also not by a row. Every alert that arrives moves the selected
    /// row one row down. When it reaches the list's lower edge and is cut off there, putting the keyboard on it must
    /// not bring it into view (WPF does that for an element that takes the keyboard): the list would then follow the
    /// selected row down, a row per alert, and the newest alerts would leave at the top. The keyboard is on the row as
    /// long as any of it shows, and on the list from then on.</summary>
    [KeyboardFact]
    public void AReRead_NeverScrollsTheList_AlsoWhenArrivingAlertsPushTheSelectedRowToItsEdge() => Sta.Run(() =>
    {
        FillRows(200);
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var w = Open(h);
        var list = Find<ListView>(w, "AlertList");
        var scroll = ScrollOf(list);
        Settle(w);
        // The last row the list shows, whole or cut off, and the one before it: a row of that kind exists in a
        // window of any height.
        int shown = Enumerable.Range(0, list.Items.Count).TakeWhile(i => list.ItemContainerGenerator.ContainerFromIndex(i) is ListViewItem { IsVisible: true } row
            && row.TransformToAncestor(scroll).Transform(new System.Windows.Point(0, 0)).Y < scroll.ActualHeight).Count();
        Assert.True(shown >= 4 && shown < 50, $"the list shows {shown} rows");
        list.SelectedIndex = shown - 3;
        w.UpdateLayout();
        TakeKeyboard((ListViewItem)list.ItemContainerGenerator.ContainerFromIndex(shown - 3));
        string selected = ((HistoryRowVM)list.SelectedItem).SystemName;

        var keyboardOn = new List<string>();
        for (int alert = 1; alert <= 6; alert++)                             // the row goes down, to the edge and past it
        {
            AnAlertArrives(w, alert);
            Assert.True(scroll.VerticalOffset == 0, $"alert {alert}: the list scrolled to {scroll.VerticalOffset}");
            Assert.Equal(selected, ((HistoryRowVM)list.SelectedItem).SystemName);
            Assert.Equal(shown - 3 + alert, list.SelectedIndex);
            Assert.True(list.IsKeyboardFocusWithin, $"alert {alert}: the keyboard left the list");
            var row = list.ItemContainerGenerator.ContainerFromItem(list.SelectedItem) as ListViewItem;
            keyboardOn.Add(row?.IsKeyboardFocused == true ? "row" : list.IsKeyboardFocused ? "list" : "?");
        }
        Assert.Equal("Arrival 6", w.Rows[0].SystemName);                     // the newest alert is the first row, and the list still shows it
        Assert.True(list.ItemContainerGenerator.ContainerFromIndex(0) is ListViewItem { IsVisible: true });
        // On the row while it shows (two alerts at least: it started two rows above the last), on the list at the end.
        Assert.Equal(new[] { "row", "row" }, keyboardOn.Take(2));
        Assert.Equal(new[] { "list", "list" }, keyboardOn.Skip(4));
        Assert.DoesNotContain("?", keyboardOn);

        // W-2: what keeps a row from pulling the list along belongs to the one moment a re-read puts the keyboard on
        // it. It is taken off the row again: afterwards the row is brought into view like any other when it is asked
        // for (WPF asks for the row an arrow key lands on, and for the one a screen reader moves to). A row that
        // kept it would never be shown again, and neither would the rows the list later shows in its place.
        list.SelectedIndex = 2;
        w.UpdateLayout();
        TakeKeyboard((ListViewItem)list.ItemContainerGenerator.ContainerFromIndex(2));
        AnAlertArrives(w, 7);                                                // a re-read: the keyboard is put back on the row, without a scroll
        Assert.Equal((0.0, 3), (scroll.VerticalOffset, list.SelectedIndex));
        var kept = (ListViewItem)list.ItemContainerGenerator.ContainerFromItem(list.SelectedItem);
        Assert.True(kept.IsKeyboardFocused, "the keyboard is not on the selected row after the re-read");
        ScrollTo(w, list, 4);                                                // the player scrolls on: the row is just above what the list shows
        double scrolledOn = scroll.VerticalOffset, whereTheRowBegins = 3 * scroll.ExtentHeight / list.Items.Count;
        Assert.True(scrolledOn > whereTheRowBegins, $"the row did not leave the view: the list is at {scrolledOn}");
        Assert.Same(kept, list.ItemContainerGenerator.ContainerFromItem(list.SelectedItem));   // still the row the re-read put the keyboard on
        kept.BringIntoView();
        Settle(w);
        Assert.True(scroll.VerticalOffset <= whereTheRowBegins, $"the row was asked into view and the list stayed at {scroll.VerticalOffset}");

        // A re-read never takes the list to a row: neither what shows the rows nor what puts the keyboard back holds
        // such a call. The one in the window is for the player's own arrow or page key (W-1), while the list itself
        // has the keyboard.
        Assert.DoesNotContain("ScrollIntoView", MethodOfTheWindow("    private void Apply()"));
        Assert.DoesNotContain("ScrollIntoView", MethodOfTheWindow("    private void FocusRow("));
        var key = MethodOfTheWindow("    private void OnListPreviewKeyDown(");
        Assert.Contains("AlertList.ScrollIntoView(chosen);", key);
        Assert.Contains("if (!AlertList.IsKeyboardFocused || ", key);
        var code = File.ReadAllText(RepoPaths.File("Views", "AlertHistoryWindow.xaml.cs"));
        Assert.Equal(1, code.Split(".ScrollIntoView(").Length - 1);
    });

    /// <summary>A key as the keyboard sends it: down to whatever has the keyboard (PreviewKeyDown), then rising from
    /// whatever has the keyboard by then (KeyDown), without the real keyboard's modifiers (TestKeyboard.Send).</summary>
    private static void KeyFromTheKeyboard(Window w, Key key)
    {
        TestKeyboard.Send(key);
        Settle(w);
    }

    /// <summary>W-1: while the chosen row is out of view, a re-read leaves the keyboard on the list itself (it never
    /// scrolls the list: A2-1). An arrow key pressed then used to start from the top: the first row was chosen and
    /// the list jumped to it, away from the row the player had chosen. The key goes on from the chosen row now: that
    /// row is brought into view and takes the keyboard, and the key moves on from there. The same for Page Up and
    /// Page Down, and (P70) for Left and Right, which move no row: the chosen one stays chosen. Any other key is not for this, and leaves the list where it is.</summary>
    [KeyboardFact]
    public void AnArrowOrPageKey_WithTheChosenRowOutOfView_GoesOnFromThatRow_NotFromTheTop() => Sta.Run(() =>
    {
        FillRows(200);
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var w = Open(h);
        var list = Find<ListView>(w, "AlertList");
        var scroll = ScrollOf(list);
        Settle(w);
        // How many rows the list shows, whole or cut off: a page key moves by no more than that.
        int page = Enumerable.Range(0, list.Items.Count).TakeWhile(i => list.ItemContainerGenerator.ContainerFromIndex(i) is ListViewItem { IsVisible: true } row
            && row.TransformToAncestor(scroll).Transform(new System.Windows.Point(0, 0)).Y < scroll.ActualHeight).Count();
        Assert.True(page >= 4 && page < 50, $"the list shows {page} rows");
        double aRow = scroll.ExtentHeight / list.Items.Count;                // in what the list scrolls by, rows or pixels
        int arrivals = 0;

        // The player chooses a row, scrolls on to read older alerts, and an alert arrives: the chosen row is out of
        // view and has no container, and the keyboard is on the list itself. Returns where the chosen row is now.
        int TheChosenRowIsOutOfView()
        {
            ScrollTo(w, list, 58);
            list.SelectedIndex = 60;
            w.UpdateLayout();
            TakeKeyboard((ListViewItem)list.ItemContainerGenerator.ContainerFromIndex(60));
            ScrollTo(w, list, 150);
            AnAlertArrives(w, ++arrivals);                                   // every row is one further down
            Assert.Equal(61, list.SelectedIndex);
            Assert.Null(list.ItemContainerGenerator.ContainerFromIndex(61));
            Assert.True(list.IsKeyboardFocused, "the keyboard is not on the list itself");
            return 61;
        }

        foreach (var (key, least, most) in new[] { (Key.Down, 1, 1), (Key.Up, -1, -1), (Key.PageDown, 1, page + 1), (Key.PageUp, -(page + 1), -1),
                     (Key.Left, 0, 0), (Key.Right, 0, 0) })   // P70: these started from the top as well; they move no row, so the chosen one stays
        {
            int chosen = TheChosenRowIsOutOfView();
            double readingAt = scroll.VerticalOffset;
            KeyFromTheKeyboard(w, key);

            var on = Keyboard.FocusedElement as ListViewItem;
            int at = on == null ? -1 : list.ItemContainerGenerator.IndexFromContainer(on);
            Assert.True(at >= chosen + least && at <= chosen + most, $"{key}: from row {chosen} the keyboard went to row {at}");
            Assert.Equal(at, list.SelectedIndex);   // no Ctrl (Send raises it only while no real modifier is down): the row it lands on is chosen
            // The list went to where the chosen row is, and shows the row the keyboard is on.
            double top = scroll.VerticalOffset / aRow;
            Assert.True(top < readingAt / aRow && top <= at && at <= top + page + 1, $"{key}: the keyboard is on row {at} and the list shows the rows from {top}");
        }

        // Another key is not for this. Enter switches to the chosen row's client (T3-6); the list stays where it is.
        TheChosenRowIsOutOfView();
        double before = scroll.VerticalOffset;
        KeyFromTheKeyboard(w, Key.Enter);
        Assert.Equal(new[] { "Fixture Alpha" }, _switched);
        Assert.True(before == scroll.VerticalOffset, $"Enter moved the list from {before} to {scroll.VerticalOffset}");
        Assert.True(list.IsKeyboardFocused);
    });

    /// <summary>Review of spec §7: every control can be reached by keyboard and has a name a screen reader can say.</summary>
    [Fact]
    public void EveryControl_HasAScreenReaderName_AndTakesTheKeyboard() => Sta.Run(() =>
    {
        Fill();
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var w = Open(h);
        var controls = SurfaceHarness.Descendants(w).OfType<Control>()
            .Where(c => c is System.Windows.Controls.Primitives.ButtonBase or ComboBox or TextBox or ListView or ListViewItem)
            .Where(c => c.TemplatedParent is not Control)
            .Where(c => c is not GridViewColumnHeader { Role: not GridViewColumnHeaderRole.Normal })   // the header row's empty end piece
            .ToList();
        Assert.True(controls.Count >= 10, $"only {controls.Count} controls found");
        var unnamed = controls.Where(c => string.IsNullOrWhiteSpace(UIElementAutomationPeer.CreatePeerForElement(c)?.GetName()))
            .Select(c => c.GetType().Name + " " + c.Name).ToList();
        Assert.True(unnamed.Count == 0, "No screen-reader name: " + string.Join(", ", unnamed));
        // Tab stops at every button, list box and the search box. The list itself is no stop: Tab lands on a row in
        // it, and the arrow keys move between rows. The column headers do nothing here (no sorting, no reordering).
        Assert.All(controls.Where(c => c is not ListView and not ListViewItem and not GridViewColumnHeader),
            c => Assert.True(c.IsTabStop && c.Focusable, c.Name));
        var item = (ListViewItem)Find<ListView>(w, "AlertList").ItemContainerGenerator.ContainerFromIndex(1);
        Assert.True(item.Focusable && item.IsTabStop);
        Assert.NotEqual(System.Windows.Input.KeyboardNavigationMode.None, System.Windows.Input.KeyboardNavigation.GetTabNavigation(Find<ListView>(w, "AlertList")));
        var name = UIElementAutomationPeer.CreatePeerForElement(item).GetName();
        Assert.Contains("Fixture Alpha", name);
        Assert.Contains("Under attack", name);
        Assert.Contains("×3", name);
        Assert.Contains("Jita", name);
        Assert.True(Find<Button>(w, "BtnClose").IsCancel);                   // Esc
    });

    [Theory]
    [InlineData("en")]
    [InlineData("pseudo")]
    [InlineData("de")]
    [InlineData("ru")]
    [InlineData("fr")]
    [InlineData("es")]
    [InlineData("it")]
    [InlineData("ja")]
    [InlineData("zh")]
    [InlineData("ko")]
    public void TheWindow_FitsInEveryLanguage(string lang) => Sta.Run(() =>
    {
        Fill();
        _historyOn = false;                                                  // the line above the list shows too
        using var h = new SurfaceHarness(SurfaceHarness.Catalog(lang), lang is "ja" or "zh" or "ko" ? lang : null);
        var w = Open(h);
        Find<ListView>(w, "AlertList").SelectedIndex = 2;
        w.SwitchSelected();                                                  // the longest message
        w.UpdateLayout();
        Assert.True(Find<TextBlock>(w, "TxtOff").IsVisible && Find<TextBlock>(w, "TxtOff").ActualHeight > 0, "the notice is not shown");
        Assert.Equal(string.Format(h.Strings["L.Hist.CountRows"], 6, 4), Find<TextBlock>(w, "TxtStatus").Text);   // the folded form of the count
        // The list's cells end in "…" on purpose (a long name or text); everything else must show whole.
        var cut = SurfaceHarness.CutOff(w).Concat(SurfaceHarness.RawKeys(w)).ToList();
        Assert.True(cut.Count == 0, $"{lang}: " + string.Join(" | ", cut));
        if (lang is "en" or "pseudo" or "ja") Snapshot.Save((FrameworkElement)w.Content, "alert-history-" + lang);
    });

    private const System.Reflection.BindingFlags Private = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;

    /// <summary>The window with everything it can say at once: the line for a history that is off, a message, and a
    /// status of three sentences (the count with its rows, "only the newest are loaded", "lines could not be read").</summary>
    private AlertHistoryWindow OpenSayingEverything(SurfaceHarness h)
    {
        Fill();
        _historyOn = false;
        var w = Open(h);
        Find<ListView>(w, "AlertList").SelectedIndex = 2;
        w.SwitchSelected();
        typeof(AlertHistoryWindow).GetField("_more", Private)!.SetValue(w, true);
        typeof(AlertHistoryWindow).GetField("_badLines", Private)!.SetValue(w, 3);
        typeof(AlertHistoryWindow).GetField("_unreadableDays", Private)!.SetValue(w, 12);   // P70: and the days left out
        typeof(AlertHistoryWindow).GetMethod("ShowStatus", Private)!.Invoke(w, null);
        return w;
    }

    /// <summary>How much of an element the window shows: its height, less what the layout cut off.</summary>
    private static double ShownHeight(FrameworkElement e) =>
        System.Windows.Controls.Primitives.LayoutInformation.GetLayoutClip(e) is { } clip ? Math.Min(clip.Bounds.Height, e.ActualHeight) : e.ActualHeight;

    /// <summary>Makes the window as small as it lets itself be made, the way dragging its corner does.</summary>
    private static void MakeSmallest(Window w)
    {
        for (int pass = 0; pass < 4; pass++)                                 // the smallest height can follow the width: let it settle
        {
            w.Width = w.MinWidth;
            w.Height = w.MinHeight;
            w.UpdateLayout();
        }
        Assert.True(Math.Abs(w.ActualHeight - w.MinHeight) < 1.5 && Math.Abs(w.ActualWidth - w.MinWidth) < 1.5,
            $"the window did not settle at its smallest size: {w.ActualWidth:F0}x{w.ActualHeight:F0}, smallest {w.MinWidth:F0}x{w.MinHeight:F0}");
        // What the window holds is no higher than the room the window gives it: nothing is pushed out at the bottom.
        // (Content that asks for more is laid out at the size it asks for and cut off at the window's edge.)
        var content = (FrameworkElement)w.Content;
        var room = System.Windows.Controls.Primitives.LayoutInformation.GetLayoutSlot(content);
        Assert.True(content.ActualHeight <= room.Height + 0.5 && content.ActualWidth <= room.Width + 0.5,
            $"the window's content is {content.ActualWidth:F0}x{content.ActualHeight:F0}, the window has room for {room.Width:F0}x{room.Height:F0}");
    }

    /// <summary>T3-10: at the window's smallest size, in every language and with everything said at once, the list still
    /// has room for its header and three rows (in Russian it was 13 px high), every button is whole and inside the
    /// window, and the Switch button is as high as it is made (it stretched to the footer's height when the status
    /// wrapped). The window's smallest height follows what its texts need; on an everyday day it is the 420 it was.</summary>
    [Theory]
    [InlineData("en")]
    [InlineData("pseudo")]
    [InlineData("de")]
    [InlineData("ru")]
    [InlineData("fr")]
    [InlineData("es")]
    [InlineData("it")]
    [InlineData("ja")]
    [InlineData("zh")]
    [InlineData("ko")]
    public void AtItsSmallestSize_TheListKeepsRoom_AndTheButtonsKeepTheirShape(string lang) => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog(lang), lang is "ja" or "zh" or "ko" ? lang : null);
        var w = OpenSayingEverything(h);
        MakeSmallest(w);
        var content = (FrameworkElement)w.Content;
        var list = Find<ListView>(w, "AlertList");
        var status = Find<TextBlock>(w, "TxtStatus");
        Assert.Contains(string.Format(h.Strings["L.Hist.BadLines"], 3), status.Text);
        Assert.Contains(string.Format(h.Strings["L.Hist.UnreadDays"], 12), status.Text);
        Assert.True(Find<TextBlock>(w, "TxtOff").IsVisible && Find<TextBlock>(w, "TxtMessage").IsVisible);

        string size = $"{w.ActualWidth:F0}x{w.ActualHeight:F0}";
        Assert.True(ShownHeight(list) >= 119.5, $"{lang}: the list is {ShownHeight(list):F0} px high at {size}");
        // And the smallest window is no higher than that takes: the 420 px it is made with, or grown just far enough
        // for the list to have its smallest height (its row's, less the margins around the list) and no further.
        // Said this way it holds with any fonts. How high the texts are depends on the fonts a PC has, and so did
        // the bound in pixels that stood here (600).
        var around = ((FrameworkElement)list.Parent).Margin;
        double smallestList = Find<RowDefinition>(w, "ListRow").MinHeight - around.Top - around.Bottom;
        Assert.Equal(120.0, smallestList);
        Assert.True(w.ActualHeight <= 421 || ShownHeight(list) <= smallestList + 2,
            $"{lang}: the smallest window is {size}, higher than its texts need: the list is {ShownHeight(list):F0} px high there, and {smallestList:F0} would do");

        var buttons = new[] { "BtnExport", "BtnClear", "BtnSwitch", "BtnClose" }.Select(n => Find<Button>(w, n)).ToList();
        foreach (var button in buttons)
        {
            var box = button.TransformToAncestor(content).TransformBounds(new Rect(button.RenderSize));
            Assert.True(box.Left >= 0 && box.Right <= content.ActualWidth + 0.5 && box.Top >= 0 && box.Bottom <= content.ActualHeight + 0.5,
                $"{lang}: {button.Name} reaches outside the window at {size} ({box})");
        }
        // The primary button is made 32 px high, its neighbours 29 or 30: no button is as high as the footer.
        Assert.True(buttons.Max(b => b.ActualHeight) - buttons.Min(b => b.ActualHeight) <= 4 && buttons.Max(b => b.ActualHeight) <= 34,
            $"{lang}: the buttons differ in height: " + string.Join(", ", buttons.Select(b => $"{b.Name} {b.ActualHeight:F0}")));

        var cut = SurfaceHarness.CutOff(w).Concat(SurfaceHarness.RawKeys(w)).ToList();
        Assert.True(cut.Count == 0, $"{lang}: " + string.Join(" | ", cut));
        if (lang is "ru" or "pseudo") Snapshot.Save(content, "alert-history-smallest-" + lang);
    });

    /// <summary>T3-10: a window at its smallest size that then has more to say (here in Russian: the line for a history
    /// that is off, a message, a status of three sentences) grows by what that needs, instead of pushing its footer
    /// out at the bottom or squeezing the list to nothing.</summary>
    [Fact]
    public void TheWindowGrows_WhenWhatItSaysNeedsMoreRoomThanItHas() => Sta.Run(() =>
    {
        Fill();
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("ru"));
        var w = Open(h);
        MakeSmallest(w);
        Assert.Equal(420.0, w.ActualHeight, 1.0);
        var content = (FrameworkElement)w.Content;
        var list = Find<ListView>(w, "AlertList");
        double roomBefore = ShownHeight(list);

        _historyOn = false;
        w.Reload();                                                          // the line above the list appears
        list.SelectedIndex = 2;
        w.SwitchSelected();                                                  // a message
        typeof(AlertHistoryWindow).GetField("_more", Private)!.SetValue(w, true);
        typeof(AlertHistoryWindow).GetField("_badLines", Private)!.SetValue(w, 3);
        typeof(AlertHistoryWindow).GetField("_unreadableDays", Private)!.SetValue(w, 12);
        typeof(AlertHistoryWindow).GetMethod("ShowStatus", Private)!.Invoke(w, null);   // and a status of four sentences
        for (int pass = 0; pass < 4; pass++) w.UpdateLayout();

        Assert.True(w.ActualHeight > 480, $"the window is still {w.ActualHeight:F0} px high");
        Assert.Equal(w.MinHeight, w.ActualHeight, 1.0);                      // grown to its new smallest height, no further
        var room = System.Windows.Controls.Primitives.LayoutInformation.GetLayoutSlot(content);
        Assert.True(content.ActualHeight <= room.Height + 0.5, $"the content is {content.ActualHeight:F0} px high in {room.Height:F0}");
        Assert.True(ShownHeight(list) >= 119.5, $"the list is {ShownHeight(list):F0} px high (it was {roomBefore:F0})");
        Assert.Equal(760.0, w.ActualWidth, 1.0);                             // only the height followed
    });

    /// <summary>T3-10: with nothing special to say (the history on, no message, a plain count) the window can still be
    /// made 760 by 420 in every language, and the list has room there too.</summary>
    [Theory]
    [InlineData("en")]
    [InlineData("pseudo")]
    [InlineData("de")]
    [InlineData("ru")]
    [InlineData("fr")]
    [InlineData("es")]
    [InlineData("it")]
    [InlineData("ja")]
    [InlineData("zh")]
    [InlineData("ko")]
    public void OnAnEverydayDay_TheWindowsSmallestSizeIsWhatItWas(string lang) => Sta.Run(() =>
    {
        Fill();
        using var h = new SurfaceHarness(SurfaceHarness.Catalog(lang), lang is "ja" or "zh" or "ko" ? lang : null);
        var w = Open(h);
        MakeSmallest(w);
        Assert.Equal((760.0, 420.0), (w.MinWidth, w.MinHeight));
        Assert.True(ShownHeight(Find<ListView>(w, "AlertList")) >= 119.5, $"{lang}: the list is {ShownHeight(Find<ListView>(w, "AlertList")):F0} px high");
        var cut = SurfaceHarness.CutOff(w).Concat(SurfaceHarness.RawKeys(w)).ToList();
        Assert.True(cut.Count == 0, $"{lang}: " + string.Join(" | ", cut));
    });

    /// <summary>T3-13: the two new texts in all nine languages. The line for a history that is off names the page the
    /// switch is on by that language's own titles; the folded count keeps both numbers; and the help says what a run
    /// is now and where Enter switches.</summary>
    [Fact]
    public void TheNewTexts_AreInEveryLanguage_AndNameTheWindowsOwnTitles()
    {
        foreach (var lang in new[] { "en" }.Concat(LocalizationConsistencyTests.Languages))
        {
            var strings = TestStrings.Load(lang);
            Assert.Contains($"{strings["L.S.Nav.Alerts"]} › {strings["L.S.Page.alerts.hub"]}", strings["L.Hist.Off"]);
            Assert.Contains("{0}", strings["L.Hist.CountRows"]);
            Assert.Contains("{1}", strings["L.Hist.CountRows"]);
            Assert.True(strings["L.Hist.CountRows"].IndexOf("{0}", StringComparison.Ordinal) < strings["L.Hist.CountRows"].IndexOf("{1}", StringComparison.Ordinal),
                lang + ": the alerts come before the rows");
            Assert.DoesNotContain("{1}", strings["L.Hist.Count"]);           // the plain count is as it was
        }
        var en = TestStrings.English();
        Assert.Equal("The alert history is switched off, so new alerts are not kept. Switch it on under Alerts › Alert hub.", en["L.Hist.Off"]);
        Assert.Equal("Alerts: {0} in {1} rows", en["L.Hist.CountRows"]);
        Assert.Equal("Alerts: {0}", en["L.Hist.Count"]);
        var help = en["L.Help.alerts.hub.historyWindow.Body"];
        Assert.Contains("within ten minutes, with the same text, system and outcome, shows as a single row with a count", help);
        Assert.Contains("Enter on a row and a double-click do the same.", help);
        Assert.DoesNotContain("Repeats of one alert for one character show as a single row", help);
    }

    /// <summary>A text line that counts how often its automation peer was made. WPF makes an element's peer once, when
    /// it is first asked for. Announce.Changed asks for it (the change is raised on the peer). WPF asks too, by
    /// itself, for every element of a window on screen once a UI Automation client looks at the process (a screen
    /// reader, or whatever on this PC starts listening when a test opens a real drop-down). A line of this kind that
    /// stands in no window can't be reached by such a client: its count is what the window's own code asked for,
    /// whoever else listens.</summary>
    private sealed class CountedLine : TextBlock
    {
        public int PeersMade { get; private set; }

        protected override AutomationPeer OnCreateAutomationPeer()
        {
            PeersMade++;
            return base.OnCreateAutomationPeer();
        }
    }

    /// <summary>Gives the window a line of the test's own in the place of one of its text lines: the field its code
    /// writes to and announces. The new line stands in no window.</summary>
    private static CountedLine InPlaceOf(AlertHistoryWindow w, string line)
    {
        var field = typeof(AlertHistoryWindow).GetField(line, Private)!;
        Assert.IsAssignableFrom<TextBlock>(field.GetValue(w));
        var mine = new CountedLine();
        field.SetValue(w, mine);
        return mine;
    }

    /// <summary>The text of one of the window's methods, from its first line to the brace that ends it.</summary>
    private static string MethodOfTheWindow(string firstLine)
    {
        var code = File.ReadAllText(RepoPaths.File("Views", "AlertHistoryWindow.xaml.cs")).Replace("\r\n", "\n");
        int start = code.IndexOf(firstLine, StringComparison.Ordinal);
        Assert.True(start >= 0, "the window has no " + firstLine);
        return code[start..code.IndexOf("\n    }", start, StringComparison.Ordinal)];
    }

    /// <summary>T3-5: the message line is a live region, and a live region is only read out when the window says that it
    /// changed. Saying something tells a screen reader, each time; clearing the line does not.
    ///
    /// A2-9: this test used to take "the line has no automation peer yet" for "nothing was announced yet". That holds
    /// only while no UI Automation client looks at the test process. Once one does, WPF makes the peers of a window on
    /// screen by itself, and the test failed in about half of the whole-suite runs. So nothing is asked of the
    /// line's peer before the window speaks: what is asked of the window's own line holds with or without such a
    /// client, and what the window itself announces is counted on a line no client can reach.</summary>
    [Fact]
    public void WhatTheWindowSays_IsAnnouncedToAScreenReader() => Sta.Run(() =>
    {
        Fill();
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var w = Open(h);
        var list = Find<ListView>(w, "AlertList");
        var message = Find<TextBlock>(w, "TxtMessage");
        Assert.Equal(System.Windows.Automation.AutomationLiveSetting.Polite, System.Windows.Automation.AutomationProperties.GetLiveSetting(message));

        // The window's own line. Once the window has said something, the line has a peer (the change is raised on it),
        // and the peer is a live region. This holds whoever made the peer, and whenever.
        list.SelectedIndex = 2;                                              // golden delta has no client
        w.SwitchSelected();
        Assert.Equal("golden delta's client isn't running.", message.Text);
        var peer = UIElementAutomationPeer.FromElement(message);
        Assert.NotNull(peer);
        Assert.Equal(System.Windows.Automation.AutomationLiveSetting.Polite, peer!.GetLiveSetting());

        // What the window itself announces, counted on a line that nobody else can have asked for.
        var line = InPlaceOf(w, "TxtMessage");
        list.SelectedIndex = 1;                                              // another row: the line is cleared, and that is not announced
        Assert.Equal("", w.Message);
        Assert.Equal(0, line.PeersMade);

        list.SelectedIndex = 2;
        w.SwitchSelected();                                                  // said: the change is raised on the line's peer, which is made for it
        Assert.Equal("golden delta's client isn't running.", line.Text);
        Assert.Equal(1, line.PeersMade);
        var made = UIElementAutomationPeer.FromElement(line);
        Assert.NotNull(made);

        w.SwitchSelected();                                                  // said again, the peer already there: the same one is used
        Assert.Equal("golden delta's client isn't running.", line.Text);
        Assert.Equal(1, line.PeersMade);
        Assert.Same(made, UIElementAutomationPeer.FromElement(line));

        Assert.Contains("Announce.Changed(TxtMessage);", MethodOfTheWindow("private void Say(string? message)"));
    });

    /// <summary>A2-5: the line that says the history is switched off is a live region as well. It is announced when it
    /// appears, and only then: not at a refresh that leaves it standing, and not when it goes away. Counted on a line
    /// no UI Automation client can reach, as above.</summary>
    [Fact]
    public void TheLineForAHistoryThatIsOff_IsAnnouncedWhenItAppears_AndOnlyThen() => Sta.Run(() =>
    {
        Fill();
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var w = Open(h);                                                     // the history is on
        var notice = Find<Border>(w, "OffNotice");
        Assert.Equal(System.Windows.Automation.AutomationLiveSetting.Polite,
            System.Windows.Automation.AutomationProperties.GetLiveSetting(Find<TextBlock>(w, "TxtOff")));

        var line = InPlaceOf(w, "TxtOff");
        w.Reload();                                                          // still on: nothing to say
        Assert.Equal((Visibility.Collapsed, 0), (notice.Visibility, line.PeersMade));

        _historyOn = false;
        w.Reload();                                                          // the line appears, and is announced
        Assert.Equal((Visibility.Visible, 1), (notice.Visibility, line.PeersMade));
        Assert.NotNull(UIElementAutomationPeer.FromElement(line));

        line = InPlaceOf(w, "TxtOff");                                       // a line nothing was asked of yet
        w.Reload();                                                          // a refresh while it stands: not said again
        Find<TextBox>(w, "TxtSearch").Text = "attack";
        Assert.Equal((Visibility.Visible, 0), (notice.Visibility, line.PeersMade));

        _historyOn = true;
        w.Reload();                                                          // it goes away: nothing to announce
        Assert.Equal((Visibility.Collapsed, 0), (notice.Visibility, line.PeersMade));

        _historyOn = false;                                                  // and when it appears again, also at the ten-second tick
        typeof(AlertHistoryWindow).GetMethod("TickAges", Private)!.Invoke(w, null);
        Assert.Equal((Visibility.Visible, 1), (notice.Visibility, line.PeersMade));

        Assert.Contains("if (off) Announce.Changed(TxtOff);", MethodOfTheWindow("private void ShowWhetherTheHistoryIsOn()"));
    });

    /// <summary>The window's code falls back to the catalog's own English where it passes one.</summary>
    [Fact]
    public void TheCountsEnglishInCode_IsTheCatalogsEnglish()
    {
        var code = File.ReadAllText(RepoPaths.File("Views", "AlertHistoryWindow.xaml.cs"));
        var en = TestStrings.English();
        Assert.Contains($"Str(\"L.Hist.CountRows\", \"{en["L.Hist.CountRows"]}\")", code);
        Assert.Contains($"Str(\"L.Hist.Count\", \"{en["L.Hist.Count"]}\")", code);
    }

    /// <summary>The window only reads the history: it holds no call that writes a day file.</summary>
    [Fact]
    public void TheWindow_NeverWritesTheHistoryItself()
    {
        var code = File.ReadAllText(RepoPaths.File("Views", "AlertHistoryWindow.xaml.cs"));
        Assert.DoesNotContain("_store.Record(", code);
        Assert.DoesNotContain("Dispatcher.Invoke(", code);                   // a listener on the log monitor's thread must never wait for the UI
        Assert.Contains("Dispatcher.BeginInvoke(", code);
    }
}
