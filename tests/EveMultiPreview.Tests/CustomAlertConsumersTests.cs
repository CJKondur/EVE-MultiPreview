using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using EveMultiPreview.Views;
using Size = System.Windows.Size;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #8: the alert type of a custom rule ("custom:" + the rule's id) through everything that takes an
/// alert type: one test for each row of the plan's table of consumers. No window is shown, no sound is played and no
/// file outside the temp folder is touched; names are the invented ones of Fixtures/logs/pool.json.</summary>
public class CustomAlertConsumersTests : IDisposable
{
    private const string Type = "custom:ab12cd34";
    private readonly TempDir _t = new();

    public CustomAlertConsumersTests() => CustomAlertTypes.Publish(new[] { Rule() });

    public void Dispose()
    {
        CustomAlertTypes.Publish(Array.Empty<CustomAlertRule>());
        _t.Dispose();
    }

    private static CustomAlertRule Rule(string name = "Cyno watch", string sound = "") => new()
    {
        Id = "ab12cd34", Name = name, Enabled = true, Pattern = "cyno", Severity = "critical", Sound = sound,
    };

    private static IEnumerable<string> Texts(DependencyObject root)
    {
        if (root is TextBlock text) yield return text.Text;
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            foreach (var inner in Texts(child)) yield return inner;
    }

    // ── its name: the toast, the thumbnail text, the settings window ──

    [Fact]
    public void ItsName_IsTheRulesName_AndABuiltInEventKeepsItsOwn()
    {
        Assert.Equal("Cyno watch", AlertHub.EventDisplayName(Type));
        Assert.Equal("Cyno watch", AlertEvents.Name(Type));                  // the settings window asks the same place
        Assert.Equal("Under attack", AlertHub.EventDisplayName("attack"));
        Assert.Equal("no_such_event", AlertHub.EventDisplayName("no_such_event"));   // as before
        // A built-in event whose key merely starts with "custom" is no rule: a rule's type is "custom:" and an id.
        Assert.Equal("customs_scan", AlertHub.EventDisplayName("customs_scan"));
        Assert.Equal("custom", AlertHub.EventDisplayName("custom"));
        Assert.False(CustomAlertTypes.IsCustom("customs_scan") || CustomAlertTypes.IsCustom("custom") || CustomAlertTypes.IsCustom("Custom:ab12cd34"));
        Assert.Null(CustomAlertTypes.Find("customs_scan"));
        // A rule deleted since has no name left; what is still on screen never shows the type itself.
        Assert.Equal("Custom alert", AlertHub.EventDisplayName("custom:00000000"));
        Assert.Equal("Custom alert", AlertHub.EventDisplayName("custom:"));
        CustomAlertTypes.Publish(new[] { Rule(name: "") });
        Assert.Equal("Custom alert", AlertHub.EventDisplayName(Type));
    }

    /// <summary>A rule's name is the player's own text, and it is shown as text: nothing in it is markup, a format
    /// placeholder or a link.</summary>
    [Fact]
    public void TheToast_ShowsTheRulesName_AsPlainText() => Sta.Run(() =>
    {
        const string odd = "<b>{0}</b> & \"ping\" {x";
        CustomAlertTypes.Publish(new[] { Rule(name: odd) });
        var (title, subtitle) = AlertHubVisuals.ToastText("Fixture Alpha", Type, "Jita");
        Assert.EndsWith(odd, title);
        Assert.StartsWith("Fixture Alpha", title);
        Assert.Contains("Jita", subtitle);
        var toast = AlertHubVisuals.BuildToast("Fixture Alpha", Type, Colors.Red, "Jita");
        Assert.Contains(title, Texts(toast));
    });

    // ── its name on a thumbnail (T7-5) ──

    private static readonly string[] Anchors = { "TopLeft", "Top", "TopRight", "Left", "Center", "Right", "BottomLeft", "Bottom", "BottomRight" };

    /// <summary>A thumbnail's text overlay at a thumbnail's size, off the screen and never activated, with the text
    /// style every profile starts with.</summary>
    private static TextOverlayWindow Overlay(double width, double height)
    {
        var s = new AppSettings();
        var overlay = new TextOverlayWindow
        {
            Left = -10000, Top = -10000, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false,
            Width = width, Height = height,
        };
        overlay.SetTextStyle(s.ThumbnailTextFont, double.Parse(s.ThumbnailTextSize, CultureInfo.InvariantCulture), Colors.White);
        overlay.Show();
        overlay.UpdateLayout();
        return overlay;
    }

    /// <summary>The size a text takes when nothing shortens it: the same text block, in its window, measured without
    /// a limit and without trimming (what it asks for, less its margin).</summary>
    private static Size Whole(TextBlock text)
    {
        var trimming = text.TextTrimming;
        text.TextTrimming = TextTrimming.None;
        text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = new Size(text.DesiredSize.Width - text.Margin.Left - text.Margin.Right, text.DesiredSize.Height - text.Margin.Top - text.Margin.Bottom);
        text.TextTrimming = trimming;
        text.InvalidateMeasure();
        ((FrameworkElement)text.Parent).UpdateLayout();
        return size;
    }

    /// <summary>T7-5: a rule's name can be 40 characters, far wider than a small thumbnail. On the smallest
    /// thumbnail a player can drag to (80 x 50, until the resize limit is switched on) the alert text ends in an
    /// ellipsis inside the thumbnail, wherever it is anchored. It used to run on past the thumbnail's edge and was
    /// cut through a letter there.</summary>
    [Fact]
    public void ALongRuleName_EndsInAnEllipsisInsideTheSmallestThumbnail() => Sta.Run(() =>
    {
        var (width, height) = ThumbnailManager.ResizeFloor(new AppSettings());
        Assert.Equal((80, 50), (width, height));
        const string name = "Hostile capital ships on the Jita undock";
        Assert.Equal(CustomRules.MaxName, name.Length);                      // as long as a rule's name can be
        CustomAlertTypes.Publish(new[] { Rule(name: name) });

        var overlay = Overlay(width, height);
        try
        {
            var root = (FrameworkElement)overlay.FindName("OverlayRoot");
            var text = (TextBlock)overlay.FindName("AlertTextOverlay");
            overlay.SetAlertText(AlertHub.EventDisplayName(Type), Colors.Red);   // what ThumbnailManager shows for the alert
            text.Text = "…";
            double ellipsis = Whole(text).Width;                             // the least a shortened text can be
            text.Text = name;
            foreach (var anchor in Anchors)
            {
                overlay.SetAlertTextPosition(anchor);
                overlay.UpdateLayout();
                Assert.Equal(width, root.ActualWidth, 0.5);
                Assert.Equal(name, text.Text);                               // the name is whole; only what is drawn ends early
                Assert.True(Whole(text).Width > width * 2, "the name is not wider than the thumbnail: the test shows nothing");

                double room = root.ActualWidth - text.Margin.Left - text.Margin.Right;   // the thumbnail less the anchor's inset
                var box = text.TransformToAncestor(root).TransformBounds(new Rect(text.RenderSize));
                Assert.True(box.Left >= -0.5 && box.Right <= root.ActualWidth + 0.5,
                    $"{anchor}: the text reaches from {box.Left:F1} to {box.Right:F1} on a thumbnail {root.ActualWidth:F0} wide");
                var clip = System.Windows.Controls.Primitives.LayoutInformation.GetLayoutClip(text);
                Assert.True(clip == null || clip.Bounds.Width + 0.5 >= text.ActualWidth,
                    $"{anchor}: the text is cut through at the thumbnail's edge ({clip?.Bounds.Width:F1} of {text.ActualWidth:F1} px shown)");
                Assert.True(text.ActualWidth <= room + 0.5, $"{anchor}: {text.ActualWidth:F1} px of text in {room:F1} px");
                Assert.True(text.ActualWidth > ellipsis + 5, $"{anchor}: nothing of the name is left beside the ellipsis ({text.ActualWidth:F1} px)");
                Assert.Equal(TextTrimming.CharacterEllipsis, text.TextTrimming);
            }
        }
        finally { overlay.Close(); }
    });

    /// <summary>T7-5, the far end: with the resize limit at its lowest a thumbnail is 20 wide, and no letter of a
    /// name fits beside the ellipsis. Nothing fails, and the text keeps to the room it has inside the thumbnail:
    /// what is wider than that is clipped there, as it is for every text on a thumbnail.</summary>
    [Fact]
    public void OnAThumbnailTooSmallForAnyText_TheAlertTextKeepsToItsRoom() => Sta.Run(() =>
    {
        CustomAlertTypes.Publish(new[] { Rule(name: "Hostile capital ships on the Jita undock") });
        var overlay = Overlay(20, 20);   // too small for any text (the floor was 20 px before it became 1)
        try
        {
            var root = (FrameworkElement)overlay.FindName("OverlayRoot");
            var text = (TextBlock)overlay.FindName("AlertTextOverlay");
            overlay.SetAlertText(AlertHub.EventDisplayName(Type), Colors.Red);
            foreach (var anchor in Anchors)
            {
                overlay.SetAlertTextPosition(anchor);
                overlay.UpdateLayout();
                Assert.Equal(20, root.ActualWidth, 0.5);
                var slot = System.Windows.Controls.Primitives.LayoutInformation.GetLayoutSlot(text);
                Assert.True(slot.Left >= -0.5 && slot.Right <= root.ActualWidth + 0.5, $"{anchor}: the text's room is {slot.Left:F1} to {slot.Right:F1}");
                double room = root.ActualWidth - text.Margin.Left - text.Margin.Right;
                if (text.ActualWidth <= room + 0.5) continue;
                var clip = System.Windows.Controls.Primitives.LayoutInformation.GetLayoutClip(text);
                Assert.True(clip != null && clip.Bounds.Width <= room + 0.5, $"{anchor}: {text.ActualWidth:F1} px of text is not held to its {room:F1} px");
            }
        }
        finally { overlay.Close(); }
    });

    /// <summary>T7-5: on a thumbnail of the usual size nothing changes for the alerts MultiPreview always had. Each
    /// built-in alert's text takes exactly the room it takes with nothing shortening it, at every anchor: no
    /// ellipsis, no other size, no other place.</summary>
    [Fact]
    public void ABuiltInAlertsText_IsDrawnAsBefore_OnAThumbnailOfTheUsualSize() => Sta.Run(() =>
    {
        var usual = new AppSettings().ThumbnailStartLocation;
        Assert.Equal((280, 180), ((int)usual.Width, (int)usual.Height));
        var overlay = Overlay(usual.Width, usual.Height);
        try
        {
            var root = (FrameworkElement)overlay.FindName("OverlayRoot");
            var text = (TextBlock)overlay.FindName("AlertTextOverlay");
            Assert.Equal(12, AlertEvents.All.Count);
            foreach (var e in AlertEvents.All)
            {
                string label = AlertHub.EventDisplayName(e.Key);
                Assert.NotEqual(e.Key, label);                               // its English name, not its key
                overlay.SetAlertText(label, Colors.Red);
                foreach (var anchor in Anchors)
                {
                    overlay.SetAlertTextPosition(anchor);
                    overlay.UpdateLayout();
                    var shown = text.RenderSize;
                    var whole = Whole(text);
                    Assert.True(whole.Width > 20 && whole.Width < usual.Width - 8, $"{label}: {whole.Width:F1} px");
                    Assert.Equal(whole.Width, shown.Width, 0.01);
                    Assert.Equal(whole.Height, shown.Height, 0.01);
                    Assert.Null(System.Windows.Controls.Primitives.LayoutInformation.GetLayoutClip(text));
                    // Where it always was: against its edge with the 4 px inset, or in the middle.
                    var box = text.TransformToAncestor(root).TransformBounds(new Rect(shown));
                    double left = anchor.EndsWith("Left", StringComparison.Ordinal) ? 4
                        : anchor.EndsWith("Right", StringComparison.Ordinal) ? root.ActualWidth - 4 - shown.Width
                        : (root.ActualWidth - shown.Width) / 2;
                    Assert.Equal(left, box.Left, 0.51);
                }
            }
        }
        finally { overlay.Close(); }
    });

    // ── its colour: the thumbnail border, the toast bar, the history row ──

    [Fact]
    public void ItsColour_IsItsSeveritys()
    {
        var s = new AppSettings { AlertFlashColor = "#010203" };
        s.SeverityColors["critical"] = "#112233";
        s.AlertColors["attack"] = "#445566";
        Assert.Equal("#112233", AlertColours.Resolve(s, Type, "critical"));
        Assert.Equal("#445566", AlertColours.Resolve(s, "attack", "critical"));   // a built-in event's own colour, as before
        s.SeverityColors.Remove("critical");
        Assert.Equal("#010203", AlertColours.Resolve(s, Type, "critical"));
    }

    // ── its sound ──

    /// <summary>No sound is played here: the choice of the file is a function of its own.</summary>
    [Fact]
    public void ItsSound_IsTheRulesOwn_ElseTheDefault_AndABuiltInEventsIsAsBefore()
    {
        var s = new AppSettings { AlertSoundFile = @"C:\Sounds\default.wav" };
        s.AlertSounds["attack"] = @"C:\Sounds\attack.wav";
        s.AlertSounds["decloak"] = " ";
        s.AlertSounds[Type] = @"C:\Sounds\never.wav";                        // no settings window writes this, and it is not read

        Assert.Equal(@"C:\Sounds\default.wav", AlertSoundChoice.FileFor(s, Type));   // the rule has no sound of its own
        CustomAlertTypes.Publish(new[] { Rule(sound: @"C:\Sounds\cyno.wav") });
        Assert.Equal(@"C:\Sounds\cyno.wav", AlertSoundChoice.FileFor(s, Type));
        // The rules file drops such a path as it loads; one that got here another way is still not played.
        foreach (var away in new[] { @"\\server\share\cyno.wav", "//server/share/cyno.wav", @"\\?\UNC\server\share\cyno.wav", "http://example.invalid/cyno.wav" })
        {
            CustomAlertTypes.Publish(new[] { Rule(sound: away) });
            Assert.Equal(@"C:\Sounds\default.wav", AlertSoundChoice.FileFor(s, Type));
        }
        Assert.Equal(@"C:\Sounds\default.wav", AlertSoundChoice.FileFor(s, "custom:00000000"));   // a rule deleted since
        // The settings page asks for a rule it holds, published or not, and gets the same answer.
        Assert.Equal(@"C:\Sounds\cyno.wav", AlertSoundChoice.FileFor(s, Rule(sound: @"C:\Sounds\cyno.wav")));
        Assert.Equal(@"C:\Sounds\default.wav", AlertSoundChoice.FileFor(s, Rule(sound: @"\\server\share\cyno.wav")));
        Assert.Equal(@"C:\Sounds\default.wav", AlertSoundChoice.FileFor(s, (CustomAlertRule?)null));

        // Built-in events, as before custom rules:
        Assert.Equal(@"C:\Sounds\attack.wav", AlertSoundChoice.FileFor(s, "attack"));
        Assert.Equal(" ", AlertSoundChoice.FileFor(s, "decloak"));           // "play nothing": handed back, and never found
        Assert.Equal(@"C:\Sounds\default.wav", AlertSoundChoice.FileFor(s, "fleet_invite"));
        s.AlertSoundFile = "";
        Assert.Null(AlertSoundChoice.FileFor(s, "fleet_invite"));
        Assert.Null(AlertSoundChoice.FileFor(s, "custom:00000000"));
    }

    [Fact]
    public void PlayAlertSound_AsksTheChoice_AndKeepsItsOtherChecks()
    {
        var code = File.ReadAllText(RepoPaths.File("App.xaml.cs")).Replace("\r\n", "\n");
        int start = code.IndexOf("private void PlayAlertSound(string character, string alertType, string severity)", StringComparison.Ordinal);
        var play = code[start..code.IndexOf("\n    }", start, StringComparison.Ordinal)];
        // T7-1: the choice that knows whether a rule's own file is still there (it is handed the way to ask the disk).
        Assert.Equal(1, play.Split("string? soundFile = AlertSoundChoice.FileToPlay(s, alertType, System.IO.File.Exists, _groupSounds.For(character, alertType));").Length - 1);
        // And the event's sound wait, on UTC (FY-I1): the class is asked for these two, and nothing else.
        Assert.Equal(1, play.Split("if (AlertSoundChoice.StillWaits(lastPlay, DateTime.UtcNow, soundCooldown))").Length - 1);
        Assert.Equal(2, play.Split("AlertSoundChoice.").Length - 1);
        Assert.DoesNotContain("out var eventSoundFile", play);
        Assert.Contains("if (s == null || !s.EnableAlertSounds)", play);
        Assert.Contains("string cooldownKey = $\"sound_{character}_{alertType}\";", play);
        Assert.Contains("int soundCooldown = s.SoundCooldowns?.GetValueOrDefault(alertType, 0) ?? 0;", play);
        Assert.Contains("if (string.IsNullOrEmpty(soundFile) || !System.IO.File.Exists(soundFile))", play);
    }

    /// <summary>T7-1: a rule's own sound file can be moved or deleted after it was picked. Its alert then plays the
    /// default alert sound instead of nothing. The disk is asked through what is handed in (File.Exists in the app),
    /// so no file is needed here and none is played. A built-in event's choice is as it always was: its own file,
    /// there or not, and never a look at the disk from here.</summary>
    [Fact]
    public void ARuleWhoseOwnSoundFileIsGone_PlaysTheDefaultSound_AndABuiltInEventsChoiceIsAsBefore()
    {
        const string own = @"C:\Sounds\cyno.wav", standard = @"C:\Sounds\default.wav", attack = @"C:\Sounds\attack.wav";
        var s = new AppSettings { AlertSoundFile = standard };
        s.AlertSounds["attack"] = attack;
        s.AlertSounds["decloak"] = " ";
        CustomAlertTypes.Publish(new[] { Rule(sound: own) });
        var onDisk = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { own, standard, attack };
        var asked = new List<string>();
        bool Exists(string file) { asked.Add(file); return onDisk.Contains(file); }

        Assert.Equal(own, AlertSoundChoice.FileToPlay(s, Type, Exists));     // its own file, while it is there
        onDisk.Remove(own);
        Assert.Equal(standard, AlertSoundChoice.FileToPlay(s, Type, Exists));   // gone: the default sound
        Assert.Equal(own, AlertSoundChoice.FileFor(s, Type));                // the choice itself never looks at the disk
        Assert.Equal(new[] { own, own }, asked);

        // No default sound either: nothing to play, as for every alert without a sound.
        s.AlertSoundFile = "";
        Assert.Null(AlertSoundChoice.FileToPlay(s, Type, Exists));
        s.AlertSoundFile = standard;
        // The default is gone too: its path is handed back, and PlayAlertSound finds it missing as it always did.
        onDisk.Clear();
        Assert.Equal(standard, AlertSoundChoice.FileToPlay(s, Type, Exists));
        // A rule without a sound of its own, and a rule deleted since: the default, as before.
        onDisk.Add(standard);
        CustomAlertTypes.Publish(new[] { Rule() });
        Assert.Equal(standard, AlertSoundChoice.FileToPlay(s, Type, Exists));
        Assert.Equal(standard, AlertSoundChoice.FileToPlay(s, "custom:00000000", Exists));

        // Built-in events: the same answer as FileFor whatever the disk holds, and the disk is not asked.
        asked.Clear();
        onDisk.Clear();
        foreach (var builtIn in new[] { "attack", "decloak", "fleet_invite", "customs_scan" })
            Assert.Equal(AlertSoundChoice.FileFor(s, builtIn), AlertSoundChoice.FileToPlay(s, builtIn, Exists));
        Assert.Equal(attack, AlertSoundChoice.FileToPlay(s, "attack", Exists));   // its own file, gone or not: silent when gone, as before
        Assert.Equal(" ", AlertSoundChoice.FileToPlay(s, "decloak", Exists));     // "play nothing"
        Assert.Empty(asked);
    }

    // ── what is done with it ──

    [Fact]
    public void TheDispatcher_TreatsItLikeAnyAlert()
    {
        var calls = new List<string>();
        var targets = new AlertTargets
        {
            ActiveCharacters = () => new[] { "Fixture Alpha" },
            Flash = (_, severity, type) => calls.Add($"flash {severity} {type}"),
            Badge = (_, severity, type) => calls.Add($"badge {severity} {type}"),
            Toast = (_, type, severity, _) => calls.Add($"toast {type} {severity}"),
            Sound = (_, type, severity) => calls.Add($"sound {type} {severity}"),
        };
        var s = new AppSettings { AlertHubEnabled = true };
        Assert.Equal(AlertOutcome.Shown, AlertDispatcher.Dispatch(s, targets, "Fixture Alpha", Type, "critical"));
        Assert.Equal(new[] { $"flash critical {Type}", $"badge critical {Type}", $"toast {Type} critical", $"sound {Type} critical" }, calls);
        Assert.Equal(AlertOutcome.NoWindow, AlertDispatcher.Dispatch(s, targets, "Fixture Bravo Two", Type, "critical"));
    }

    /// <summary>The settings each built-in event has of its own (its switch, its badge, a steady border, how long it
    /// lasts, its colour, its sound's quiet time) are lists by alert type. A rule's type is in none of them, and each
    /// reader takes that as its default. The thumbnails read those lists as they always did and know nothing of rules.</summary>
    [Fact]
    public void ThePerEventSettings_HoldNothingForIt_AndEachReaderTakesItsDefault()
    {
        var s = new AppSettings();
        Assert.True(AlertFields.IsOn(s, Type));                              // on: the rule's own switch decides
        Assert.True(AlertFields.Badge(s, Type));
        Assert.Null(AlertFields.Lasts(s, Type));                             // as long as its severity lasts
        Assert.False(AlertFields.HasOwnColour(s, Type));
        Assert.False(s.AlertSolidBorder.GetValueOrDefault(Type));           // blinks, unless its severity is info
        Assert.Equal(0, AlertSoundFields.Wait(s, Type));
        Assert.Equal(10, LogMonitorService.CooldownFor(Type, "critical", null, new Dictionary<string, int> { ["attack"] = 3 }, 10));

        var thumbnails = File.ReadAllText(RepoPaths.File("Services", "ThumbnailManager.cs"));
        Assert.Contains("&& _settings.Settings.BadgeOnThumbnailAlertTypes.TryGetValue(alertType, out var perEvtBadge)", thumbnails);
        Assert.Contains("|| s.AlertSolidBorder.GetValueOrDefault(info.EventType);", thumbnails);
        Assert.Contains("int expirySec = s.AlertDurations.TryGetValue(info.EventType, out var dur) && dur >= 0", thumbnails);
        Assert.Contains("Views.AlertHub.EventDisplayName(info.EventType)", thumbnails);
        Assert.DoesNotContain("CustomAlert", thumbnails);
    }

    [Fact]
    public void TheEventTablesOfTheSettingsWindow_ListTheBuiltInEvents_AndNoRule()
    {
        Assert.Equal(12, AlertEvents.All.Count);
        Assert.DoesNotContain(AlertEvents.All, e => CustomAlertTypes.IsCustom(e.Key));
        // Find is only ever asked for a key of that list (it throws for any other), so no rule's type may reach it.
        var editors = File.ReadAllText(RepoPaths.File("SettingsUi", "Pages", "Alerts", "EventTableEditor.cs"))
            + File.ReadAllText(RepoPaths.File("SettingsUi", "Pages", "Alerts", "SoundTableEditor.cs"));
        Assert.Equal(1, editors.Split("AlertEvents.Find(").Length - 1);
        Assert.Contains("foreach (var e in AlertEvents.Listed.Where(x => x.Group == group))", editors);
        Assert.Contains("foreach (var e in AlertEvents.Listed) AddRow(", editors);
    }

    // ── the history ──

    /// <summary>From a log line to the history, with App's own lines as the handler: the entry holds the rule's name
    /// and what it matched, a built-in alert holds neither, and the name stays with the entry when the rule is
    /// renamed or deleted. M-2: the entry's time is when the alert was raised, not when the window's thread was done
    /// with it; and while the history is off the alert is dispatched as ever and no entry is made.</summary>
    [Fact]
    public void TheHistory_KeepsTheRulesNameAndWhatItMatched_AndShowsThemWhenTheRuleIsGone()
    {
        var errors = new ErrorLog(() => _t.File("error_log.txt"));
        using var golden = new GoldenLog();
        using var history = new AlertHistory(_t.File("History"), errors);
        // App's handler, line for line (T7-6: the text below pins that these are App's own lines). Dispatch stands
        // for AlertDispatcher.Dispatch, whose toast and sound are posted to the window's thread and show or play
        // later: the player can rename or delete the rule meanwhile. T7-3: so the rule's name is taken before it, beside the matched text.
        // M-2: and so is the time.
        Func<AlertOutcome> dispatch = () => AlertOutcome.Shown;
        golden.Monitor.AlertTriggered += (who, type, severity) =>
        {
            var matched = golden.Monitor.RaisingCustomText;
            var rule = CustomAlertTypes.Find(type)?.Name;
            var raised = DateTime.UtcNow;
            var outcome = dispatch();
            if (!history.Enabled) return;
            history.Record(AlertHistory.Entry(raised, who, type, severity,
                golden.Monitor.GetCharacterSystem(who), outcome, rule, matched));
        };
        var app = File.ReadAllText(RepoPaths.File("App.xaml.cs")).Replace("\r\n", "\n");
        int at = app.IndexOf("_logMonitor.AlertTriggered += (charName, alertType, severity) =>", StringComparison.Ordinal);
        var handler = app[at..app.IndexOf("\n            };", at, StringComparison.Ordinal)];
        var lines = handler.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith("//", StringComparison.Ordinal)).ToArray();
        Assert.Equal(new[]
        {
            "_logMonitor.AlertTriggered += (charName, alertType, severity) =>",
            "{",
            "using var op = StallWatch.Op(\"alert \" + alertType);",
            "var matched = _logMonitor.RaisingCustomText;",
            "var rule = CustomAlertTypes.Find(alertType)?.Name;",
            "var raised = DateTime.UtcNow;",
            "var outcome = AlertDispatcher.Dispatch(_settings.Settings, alertTargets, charName, alertType, severity, raised, out bool soundHeld);",
            "if (outcome == AlertOutcome.Off) return;",
            "if (!_alertHistory.Enabled) return;",
            "_alertHistory.Record(AlertHistory.Entry(raised, charName, alertType, severity,",
            "_logMonitor.GetCharacterSystem(charName), outcome, rule, matched, soundHeld));",
        }, lines);
        golden.Monitor.SetCustomRules(CustomAlertEngine.Build(new[] { Rule() }, errors));
        string stamp = $"[ {LogFixtures.Timestamp} ] ";
        golden.Game(LogFixtures.English.First(l => l.Shape == "combat.hit.in.player").Line, stamp + "(notify) A <b>cyno</b> was lit");

        var entries = history.Recent();
        Assert.Equal(2, entries.Count);
        var (custom, builtIn) = (entries[0], entries[1]);                    // newest first
        Assert.Equal((Type, "critical", "Cyno watch", "(notify) A cyno was lit"), (custom.EventKey, custom.Severity, custom.Source, custom.Text));
        Assert.Equal(("attack", "", ""), (builtIn.EventKey, builtIn.Source, builtIn.Text));

        Assert.Equal("Cyno watch", AlertHistoryView.EventName(custom));
        CustomAlertTypes.Publish(Array.Empty<CustomAlertRule>());           // the rule is deleted
        Assert.Equal("Cyno watch", AlertHistoryView.EventName(custom));
        Assert.Equal("Custom alert", AlertHistoryView.EventName(custom with { Source = "" }));
        Assert.Equal("Under attack", AlertHistoryView.EventName(builtIn));

        // The export names the alert as the window does, and holds the type as a column of its own.
        var row = AlertHistoryCsv.Values(custom, AlertHistoryView.EventName, s => s, o => o.ToString(), TimeZoneInfo.Utc);
        Assert.Equal(("Cyno watch", "(notify) A cyno was lit", Type), (row[3], row[7], row[8]));
        // What it was written as reads back the same.
        var again = AlertHistory.Parse(AlertHistory.Line(custom))!;
        Assert.Equal((Type, "Cyno watch", "(notify) A cyno was lit"), (again.EventKey, again.Source, again.Text));

        // T7-3: the rule is renamed while its alert is being shown. The entry keeps the name the alert was raised
        // under; and when the rule is deleted meanwhile, the entry still has a name.
        CustomAlertTypes.Publish(new[] { Rule() });
        dispatch = () => { CustomAlertTypes.Publish(new[] { Rule(name: "Renamed while the toast was up") }); return AlertOutcome.Shown; };
        golden.Game(stamp + "(notify) Another cyno");
        Assert.Equal(("Cyno watch", "(notify) Another cyno"), (history.Recent()[0].Source, history.Recent()[0].Text));
        dispatch = () => { CustomAlertTypes.Publish(Array.Empty<CustomAlertRule>()); return AlertOutcome.Shown; };
        golden.Game(stamp + "(notify) A third cyno");
        Assert.Equal(("Renamed while the toast was up", "(notify) A third cyno"), (history.Recent()[0].Source, history.Recent()[0].Text));

        // M-2: the entry's time is the alert's. A dispatch takes time (here: until the clock has moved on, however
        // little; in the app the toast and the sound are only posted, but the gates and the ways run first), and the
        // entry is not late by that.
        var dispatchedAt = DateTime.MaxValue;
        dispatch = () =>
        {
            dispatchedAt = DateTime.UtcNow;
            SpinWait.SpinUntil(() => DateTime.UtcNow > dispatchedAt);
            return AlertOutcome.Shown;
        };
        golden.Game(stamp + "(notify) A fourth cyno");
        Assert.Equal("(notify) A fourth cyno", history.Recent()[0].Text);
        Assert.True(history.Recent()[0].TimeUtc <= dispatchedAt, "the entry's time was taken after the alert was dispatched");

        // With the history switched off the alert is dispatched as ever, and nothing is kept.
        int kept = history.Recent().Count, dispatched = 0;
        dispatch = () => { dispatched++; return AlertOutcome.Shown; };
        history.Enabled = false;
        golden.Game(stamp + "(notify) A fifth cyno");
        Assert.Equal((1, kept), (dispatched, history.Recent().Count));
    }
}
