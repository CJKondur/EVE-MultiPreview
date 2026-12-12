using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using EveMultiPreview.Views;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #5: "Left behind" is the thirteenth built-in event. It is listed with the other twelve wherever the
/// settings window lists events, it is off until switched on, and App raises it the way every alert is raised. The
/// twelve the log monitor reads from log lines are as they were.</summary>
public class StragglerEventTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();

    [Fact]
    public void TheThirteenthEvent_IsListedInItsGroup_AndTheLogMonitorsTwelveAreAsTheyWere()
    {
        Assert.Equal(12, AlertEvents.All.Count);
        Assert.DoesNotContain(AlertEvents.All, e => e.Key == StragglerWatch.EventKey);
        // IDEAS #45 added the second derived event, "Client memory high" (the eighteenth).
        // IDEAS #22 added two derived events, Client not responding and Client closed unexpectedly
        // IDEAS #7 added the fifth derived event, Character idle
        Assert.Equal(7, AlertEvents.Derived.Count);                              // batch 13 added Client ready; Stopped shooting added the seventh derived event
        var derived = AlertEvents.Derived[0];
        Assert.Equal(new AlertEventDef("straggler", "warning", "travel"), derived);
        Assert.Equal(new[]
        {
            "attack", "warp_scramble", "decloak", "neutralized", "jammed", "dps_high", "reps_stopped", "drones_returning", "logi_idle", "stopped_shooting", "fleet_invite", "convo_request", "follow_warp", "regroup",
            "system_change", "straggler", "mine_cargo_full", "mine_asteroid_depleted", "mine_crystal_broken", "mine_module_stopped",
            "client_memory", "client_hung", "client_closed",                 // IDEAS #22 added two derived events, Client not responding and Client closed unexpectedly
            "char_idle",                                                      // IDEAS #7 added the fifth derived event, Character idle
            "client_ready",                                                   // batch 13 added the sixth derived event, Client ready
        }, AlertEvents.Listed.Select(e => e.Key));
        Assert.Same(derived, AlertEvents.Find("straggler"));
        Assert.Equal("attack", AlertEvents.Find("attack").Key);
        Assert.Equal(25, AlertEvents.SearchEntries(key => key, key => key).Count);   // batch 13 added Client ready; P13 Drones returning; P109 Logi idle; Stopped shooting added the 25th

        Assert.Equal("Left behind", AlertHub.EventDisplayName("straggler"));
        Assert.Equal("Left behind", TestStrings.English()["L.AlertEvt.straggler"]);
        foreach (var language in new[] { "en", "de", "es", "fr", "it", "ja", "ko", "ru", "zh" })
            Assert.Contains("x:Key=\"L.AlertEvt.straggler\"", File.ReadAllText(RepoPaths.File("Resources", $"Strings.{language}.xaml")));
    }

    [Fact]
    public void ItIsOff_UntilThePlayerSwitchesItOn_AndEveryOtherEventReadsAsBefore()
    {
        var s = new AppSettings();
        Assert.False(AlertFields.IsOn(s, "straggler"));
        Assert.True(AlertFields.IsOn(s, "regroup"));              // no key: on, as the log monitor reads it
        Assert.False(AlertFields.IsOn(s, "mine_cargo_full"));     // its own default
        AlertFields.SetOn(s, "straggler", true);
        Assert.True(AlertFields.IsOn(s, "straggler"));
        Assert.True(StragglerWatch.IsOn(s));
        AlertFields.SetOn(s, "straggler", false);
        Assert.False(AlertFields.IsOn(s, "straggler"));
        Assert.False(StragglerWatch.IsOn(s));
        // The settings file of a new install has no key for it, like every older file.
        Assert.DoesNotContain("straggler", SettingsService.Canonical(new AppSettings()));
    }

    private static IEnumerable<T> Logical<T>(System.Windows.DependencyObject root) where T : System.Windows.DependencyObject
    {
        foreach (var child in System.Windows.LogicalTreeHelper.GetChildren(root).OfType<System.Windows.DependencyObject>())
        {
            if (child is T hit) yield return hit;
            foreach (var deeper in Logical<T>(child)) yield return deeper;
        }
    }

    /// <summary>The event rows a table shows, by the key of each row's label.</summary>
    private static List<string> RowsOf(System.Windows.DependencyObject table) =>
        Logical<System.Windows.Controls.TextBlock>(table).Select(label => Loc.GetKey(label) ?? "")
            .Where(key => key.StartsWith("L.AlertEvt.", StringComparison.Ordinal)).Select(key => key["L.AlertEvt.".Length..]).ToList();

    [Fact]
    public void TheEventTable_AndTheSoundTable_ListIt() => Sta.Run(() =>
    {
        var listed = AlertEvents.Listed.Select(e => e.Key).ToList();
        var table = new EventTableEditor(_t.Ctx);
        var keys = table.Keys.ToList();
        Assert.Equal(25, keys.Count);                                                      // P13 added Drones returning (the 23rd), P109 Logi idle (the 24th), Stopped shooting (the 25th); IDEAS #45: and "Client memory high" under Clients
                                                                                           // IDEAS #22 added two derived events, Client not responding and Client closed unexpectedly
                                                                                           // IDEAS #7 added the fifth derived event, Character idle
                                                                                           // batch 13 added the sixth derived event, Client ready
        Assert.Equal(keys.IndexOf("system_change") + 1, keys.IndexOf("straggler"));      // under Travel, after "System changed"
        Assert.Equal(keys, RowsOf(table));

        // The sound table has a row for each of the eighteen too: its own file, Play and the sound quiet time.
        var sounds = new SoundTableEditor(_t.Ctx);
        Assert.Equal(25, sounds.Keys.Count);                                               // batch 13 added Client ready; P13 Drones returning; P109 Logi idle; Stopped shooting added the 25th
        Assert.Equal(listed, sounds.Keys);
        Assert.Equal(listed, RowsOf(sounds));
        sounds.Refresh();
        Assert.Equal(listed, sounds.Keys);                                                // built again, not added to
        Assert.Equal(listed, RowsOf(sounds));
        Assert.False(_t.Timer.Armed);                                                     // listing writes nothing
        // Its row is a row like the others: the sound quiet time is stored under the event's key.
        Assert.Null(sounds.CommitWait("straggler", "30"));
        Assert.Equal(30, _t.Service.Settings.SoundCooldowns["straggler"]);
        Assert.True(_t.Timer.Armed);
        var editors = File.ReadAllText(RepoPaths.File("SettingsUi", "Pages", "Alerts", "EventTableEditor.cs"))
            + File.ReadAllText(RepoPaths.File("SettingsUi", "Pages", "Alerts", "SoundTableEditor.cs"));
        Assert.DoesNotContain("AlertEvents.All", editors);
    });

    [Fact]
    public void TheWait_HasItsDefault_ItsCard_ItsHelp_AndAnOlderFileLoadsIt()
    {
        Assert.Equal(StragglerWatch.DefaultWaitSeconds, new AppSettings().StragglerWaitSeconds);
        var card = SettingsRegistry.Settings.Single(d => d.Id == "alerts.events.stragglerWait");
        Assert.Equal((SettingKind.Number, "AppSettings.StragglerWaitSeconds"), (card.Kind, card.Binds.Single()));
        Assert.Equal(((double)StragglerWatch.MinWaitSeconds, (double)StragglerWatch.MaxWaitSeconds, "L.S.Unit.Sec"), (card.Min, card.Max, card.UnitKey));
        Assert.Equal(Setting.ErrRange, card.Validate!(4.0));
        Assert.Equal(AlertsPages.EventsId, SettingsRegistry.PageOf(card.Id)!.Id);
        Assert.Equal("straggler", HelpTopics.ForSetting(card.Id)!.Id);

        LegacyConfigGuard.ThrowIfPresent();
        using var dir = new TempDir();
        var path = dir.File("EVE MultiPreview.json");
        var older = Regex.Replace(SettingsService.Canonical(new AppSettings()), "\\s*\"StragglerWaitSeconds\": [^\\r\\n]*,", "");
        Assert.DoesNotContain("StragglerWaitSeconds", older);
        File.WriteAllText(path, older);
        var first = new SettingsService(path);
        first.Load();
        Assert.Equal(10, first.Settings.StragglerWaitSeconds);
        Assert.False(StragglerWatch.IsOn(first.Settings));
        first.Settings.StragglerWaitSeconds = 45;
        first.Settings.EnabledAlertTypes["straggler"] = true;
        first.Save();
        var second = new SettingsService(path);
        second.Load();
        Assert.Equal(45, second.Settings.StragglerWaitSeconds);
        Assert.True(StragglerWatch.IsOn(second.Settings));
    }

    /// <summary>A settings file can hold any number (a hand edit, another build). The card shows the wait that is
    /// used, which is the stored one held to its range, and showing it rewrites nothing.</summary>
    [Theory]
    [InlineData(2, 5)]
    [InlineData(9999, 300)]
    [InlineData(-5, 5)]
    [InlineData(45, 45)]
    public void TheWaitCard_ShowsTheWaitThatIsUsed_AndRewritesNothing(int stored, int shown)
    {
        var card = SettingsRegistry.Settings.Single(d => d.Id == "alerts.events.stragglerWait");
        var s = _t.Service.Settings;
        s.StragglerWaitSeconds = stored;
        Assert.Equal(shown, Convert.ToInt32(card.Get(s), System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(StragglerWatch.Wait(stored), TimeSpan.FromSeconds(shown));

        var vm = new SettingVM(card, _t.Ctx);
        Assert.Equal((double)shown, vm.Number);
        Assert.Equal(shown.ToString(System.Globalization.CultureInfo.CurrentCulture), vm.Text);
        Assert.Equal(stored, s.StragglerWaitSeconds);
        Assert.False(_t.Timer.Armed);

        vm.Number = 120;                                    // what the player types is stored as typed
        Assert.Equal(120, s.StragglerWaitSeconds);
        Assert.True(_t.Timer.Armed);
    }

    /// <summary>The wait card stands under the event table whether the event is on or not: a card cannot follow a
    /// switch inside the table without the page being read again (only a card's own change makes the page ask every
    /// ShowIf again). So its text says when the wait is used, naming the event as each language names it.</summary>
    [Fact]
    public void TheWaitCard_IsAlwaysThere_AndSaysItIsUsedWhileTheEventIsOn()
    {
        var card = SettingsRegistry.Settings.Single(d => d.Id == "alerts.events.stragglerWait");
        Assert.Null(card.ShowIf);
        foreach (var language in new[] { "en", "de", "es", "fr", "it", "ja", "ko", "ru", "zh" })
        {
            var strings = TestStrings.Load(language);
            Assert.True(strings[card.DescKey].Contains(strings["L.AlertEvt.straggler"], StringComparison.Ordinal),
                $"{language}: the card's text does not name the event");
        }
        // French: what is "used only while" is the wait ("attente", "Augmentez-la"), so the word agrees with it.
        Assert.Contains("Utilisée seulement", TestStrings.Load("fr")[card.DescKey]);
    }

    /// <summary>Where the others went is on the toast, and a toast needs toasts for Warning alerts to be on (they are
    /// off on a new install). The help says so in the bullet that shows the line, in every language, with the
    /// severity as the window names it.</summary>
    [Fact]
    public void TheHelp_SaysWhatItTakesToSeeWhereTheOthersWent()
    {
        var topic = HelpTopics.ForSetting("alerts.events.stragglerWait")!;
        foreach (var language in new[] { "en", "de", "es", "fr", "it", "ja", "ko", "ru", "zh" })
        {
            var strings = TestStrings.Load(language);
            var bullet = strings[topic.BodyKey].Split('\n').Single(line => line.Contains("Jita → Perimeter 3/4", StringComparison.Ordinal));
            Assert.True(bullet.Contains("**" + strings["L.S.Sev.warning"] + "**", StringComparison.Ordinal),
                $"{language}: the bullet does not name the Warning severity");
            Assert.True(bullet.Contains(strings["L.S.Page.alerts.look"], StringComparison.Ordinal),
                $"{language}: the bullet does not say where the toasts are switched on");
        }
    }

    /// <summary>A member that follows late and then stays put is told as well. The help says so where it says who is
    /// left behind, and the wait card where it says who gets the alert: each with the number of seconds the rule
    /// has, in every language.</summary>
    [Fact]
    public void TheHelp_AndTheWaitCard_SayHowLongOneThatFollowsLateMayStayPut()
    {
        var card = SettingsRegistry.Settings.Single(d => d.Id == "alerts.events.stragglerWait");
        var topic = HelpTopics.ForSetting(card.Id)!;
        var seconds = ((int)StragglerWatch.LateStay.TotalSeconds).ToString(System.Globalization.CultureInfo.InvariantCulture);
        foreach (var language in new[] { "en", "de", "es", "fr", "it", "ja", "ko", "ru", "zh" })
        {
            var strings = TestStrings.Load(language);
            Assert.True(strings[card.DescKey].Contains(seconds, StringComparison.Ordinal),
                $"{language}: the card's text does not say the {seconds} seconds");
            var whoIsLeftBehind = strings[topic.BodyKey].Split('\n').First(line => line.StartsWith("- ", StringComparison.Ordinal));
            Assert.True(whoIsLeftBehind.Contains(seconds, StringComparison.Ordinal),
                $"{language}: the help does not say the {seconds} seconds where it says who is left behind");
        }
    }

    /// <summary>One that follows late is a member that came within five minutes of the others. The help and the wait
    /// card say so in the same two places: each with the number of minutes the rule has, standing on its own (no
    /// digit before or behind it), in every language.</summary>
    [Fact]
    public void TheHelp_AndTheWaitCard_SayHowSoonOneThatFollowsLateMustHaveCome()
    {
        var card = SettingsRegistry.Settings.Single(d => d.Id == "alerts.events.stragglerWait");
        var topic = HelpTopics.ForSetting(card.Id)!;
        int minutes = (int)StragglerWatch.LateAfter.TotalMinutes;
        Assert.Equal(TimeSpan.FromMinutes(minutes), StragglerWatch.LateAfter);          // whole minutes, so a text can say them
        var saysThem = new System.Text.RegularExpressions.Regex(@"(?<!\d)" + minutes.ToString(System.Globalization.CultureInfo.InvariantCulture) + @"(?!\d)");
        foreach (var language in new[] { "en", "de", "es", "fr", "it", "ja", "ko", "ru", "zh" })
        {
            var strings = TestStrings.Load(language);
            Assert.True(saysThem.IsMatch(strings[card.DescKey]), $"{language}: the card's text does not say the {minutes} minutes");
            var whoIsLeftBehind = strings[topic.BodyKey].Split('\n').First(line => line.StartsWith("- ", StringComparison.Ordinal));
            Assert.True(saysThem.IsMatch(whoIsLeftBehind),
                $"{language}: the help does not say the {minutes} minutes where it says who is left behind");
        }
    }

    [Fact]
    public void ItsToast_SaysWhereTheOthersWent()
    {
        var (title, subtitle) = AlertHubVisuals.ToastText("Fixture Delta", "straggler", "Jita → Perimeter 3/4");
        Assert.Equal("Fixture Delta · Left behind", title);
        Assert.StartsWith("Jita → Perimeter 3/4 · ", subtitle);
        var hub = File.ReadAllText(RepoPaths.File("Views", "AlertHub.cs"));
        Assert.Contains("PlaceLookup?.Invoke(characterName, alertType) ?? SystemLookup?.Invoke(characterName)", hub);
    }

    /// <summary>It is an alert like any other: the dispatcher shows, sounds, mutes and snoozes it by its key.</summary>
    [Fact]
    public void TheDispatcher_TreatsItAsAnyAlert()
    {
        var done = new List<string>();
        bool snoozed = false;
        var targets = new AlertTargets
        {
            ActiveCharacters = () => new[] { "Fixture Delta" },
            IsSnoozed = (who, type) => snoozed && type == StragglerWatch.EventKey,
            Flash = (who, severity, type) => done.Add($"flash:{who}:{severity}:{type}"),
            Badge = (who, severity, type) => done.Add("badge"),
            Unseen = (who, type, severity) => done.Add("unseen"),
            Toast = (who, type, severity, _) => done.Add("toast"),
            Sound = (who, type, severity) => done.Add($"sound:{type}"),
        };
        var s = new AppSettings { AlertHubEnabled = true };
        s.SeverityTrayNotify["warning"] = true;
        Assert.Equal(AlertOutcome.Shown, AlertDispatcher.Dispatch(s, targets, "Fixture Delta", StragglerWatch.EventKey, StragglerWatch.Severity));
        Assert.Equal(new[] { "flash:Fixture Delta:warning:straggler", "unseen", "badge", "toast", "sound:straggler" }, done);
        snoozed = true;
        done.Clear();
        Assert.Equal(AlertOutcome.Snoozed, AlertDispatcher.Dispatch(s, targets, "Fixture Delta", StragglerWatch.EventKey, StragglerWatch.Severity));
        Assert.Empty(done);
    }

    // ── the look and its alert, with recorders in place of App's parts ───────

    private const string A = "Fixture Alpha", B = "Fixture Bravo Two", C = "Fixture Charlie", D = "Fixture Delta", E = "Fixture Echo";
    private static readonly DateTime T0 = new(2026, 10, 11, 12, 0, 0, DateTimeKind.Utc);
    private static DateTime At(double seconds) => T0.AddSeconds(seconds);

    /// <summary>StragglerAlerts with recorders for what App hands it: what was shown, a real history in a temp
    /// folder, and what failed. The toast recorder asks where the others went the way the hub does (PlaceLookup).</summary>
    private sealed class Rig : IDisposable
    {
        private readonly TempDir _dir = new();
        public readonly AppSettings S = new() { AlertHubEnabled = true };
        public readonly StragglerWatch Watch = new();
        public readonly List<string> Shown = new();
        public readonly List<Exception> Failed = new();
        public readonly List<string> Running = new();
        public readonly Dictionary<string, string> Systems = new();
        public readonly AlertHistory History;
        public readonly StragglerAlerts Alerts;
        public int RunningAsked;
        public bool RunningThrows;
        public Func<string, bool> FlashThrows = _ => false;
        /// <summary>The held answer of do-not-disturb (P81), as App's SoundHeld would give it.</summary>
        public bool Held;

        public Rig(params string[] pack)
        {
            S.SeverityTrayNotify["warning"] = true;
            S.EnabledAlertTypes[StragglerWatch.EventKey] = true;
            S.ThumbnailGroups.Add(new ThumbnailGroup { Name = "Pack", Members = pack.ToList() });
            Running.AddRange(pack);
            History = new AlertHistory(_dir.File("History"), new ErrorLog(() => _dir.File("error_log.txt")), () => T0, _ => true);
            var targets = new AlertTargets
            {
                ActiveCharacters = () => Running,
                Flash = (who, severity, type) =>
                {
                    if (FlashThrows(who)) throw new InvalidOperationException("the border");
                    Shown.Add($"flash:{who}:{severity}:{type}");
                },
                Badge = (who, severity, type) => Shown.Add($"badge:{who}"),
                Unseen = (who, type, severity) => Shown.Add($"unseen:{who}"),
                SoundHeld = _ => Held,
                Toast = (who, type, severity, _) => Shown.Add($"toast:{who}:{Alerts!.PlaceOf(who, type)}"),
                Sound = (who, type, severity) => Shown.Add($"sound:{who}:{type}"),
            };
            Alerts = new StragglerAlerts(Watch, () => S, () =>
            {
                RunningAsked++;
                if (RunningThrows) throw new InvalidOperationException("the thumbnails");
                return Running;
            }, who => Systems.TryGetValue(who, out var system) ? system : null, targets, History, Failed.Add);
        }

        /// <summary>The log monitor saw them there: it knows the system, and the watch is told as App tells it.</summary>
        public void Move(double at, string system, params string[] who)
        {
            foreach (var name in who)
            {
                Systems[name] = system;
                Watch.Moved(name, system, At(at));
            }
        }

        public void Dispose()
        {
            History.Dispose();
            _dir.Dispose();
        }
    }

    /// <summary>The look App's timer asks for once a second, from the groups of the settings to the alert: the one
    /// left behind gets border, badge, toast and sound through the dispatcher every alert goes through, and an entry
    /// in the history that says where the others went. Told once.</summary>
    [Fact]
    public void TheLook_RaisesTheAlertOfTheOneLeftBehind_AsAnyAlertIsRaised_AndKeepsIt()
    {
        using var rig = new Rig(A, B, C, D);
        rig.Move(-600, "Jita", A, B, C, D);
        rig.Move(0, "Perimeter", A, B, C);
        for (int t = 0; t < 10; t++) rig.Alerts.Look(At(t));
        Assert.Empty(rig.Shown);
        Assert.Empty(rig.History.Recent());

        rig.Alerts.Look(At(10));
        Assert.Equal(new[]
        {
            "flash:Fixture Delta:warning:straggler", "unseen:Fixture Delta", "badge:Fixture Delta",
            "toast:Fixture Delta:Jita → Perimeter 3/4", "sound:Fixture Delta:straggler",
        }, rig.Shown);
        var kept = Assert.Single(rig.History.Recent());
        Assert.Equal((At(10), D, "straggler", "warning", "Jita", AlertOutcome.Shown, "", "Jita → Perimeter 3/4"),
            (kept.TimeUtc, kept.Character, kept.EventKey, kept.Severity, kept.SolarSystem, kept.Outcome, kept.Source, kept.Text));

        for (int t = 11; t < 120; t++) rig.Alerts.Look(At(t));
        Assert.Equal(5, rig.Shown.Count);
        Assert.Single(rig.History.Recent());
        Assert.Empty(rig.Failed);

        // What the hub asks when it shows a toast: where the others went for this event, nothing for any other.
        Assert.Equal("Jita → Perimeter 3/4", rig.Alerts.PlaceOf(D, StragglerWatch.EventKey));
        Assert.Null(rig.Alerts.PlaceOf(D, "attack"));
        Assert.Null(rig.Alerts.PlaceOf(A, StragglerWatch.EventKey));
    }

    /// <summary>P81: "Left behind" is raised through the same dispatcher, so its history entry says when do-not-disturb
    /// held its sound, as an alert read from a log does.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheHistoryEntryOfTheOneLeftBehind_SaysWhetherItsSoundWasHeld(bool held)
    {
        using var rig = new Rig(A, B, C, D) { Held = held };
        rig.Move(-600, "Jita", A, B, C, D);
        rig.Move(0, "Perimeter", A, B, C);
        for (int t = 0; t <= 10; t++) rig.Alerts.Look(At(t));
        Assert.Equal(held, Assert.Single(rig.History.Recent()).SoundHeld);
    }

    /// <summary>IDEAS P83: a look can tell a straggler and, in the same look, end what it told (the pack arrives where the
    /// straggler waits: a later wave of the same look). The watch has forgotten the line by the time the toast asks, so
    /// the alert remembers the line it raised, and the toast shows where the others went all the same.</summary>
    [Fact]
    public void WhenTheLookThatTellsAlsoEndsWhatItTold_TheToastKeepsTheLineOfTheWave()
    {
        using var rig = new Rig(A, B, C, D, E);
        rig.Move(-600, "Jita", A, B, C, D);
        rig.Move(-600, "Amarr", E);
        rig.Move(0, "Perimeter", A, B, C);      // the pack leaves D behind in Jita
        rig.Move(5, "Jita", E);                 // and a mate arrives where D waits
        rig.Alerts.Look(At(15));                // both waves are judged in this one look

        Assert.Null(rig.Watch.WaveOf(D));       // the rule has let go of it
        Assert.Contains("toast:Fixture Delta:Jita → Perimeter 3/4", rig.Shown);
        Assert.Equal("Jita → Perimeter 3/4", rig.Alerts.PlaceOf(D, StragglerWatch.EventKey));
        Assert.Equal("Jita → Perimeter 3/4", Assert.Single(rig.History.Recent()).Text);
        Assert.Null(rig.Alerts.PlaceOf(D, "attack"));                       // another event: the system, as ever
        Assert.Null(rig.Alerts.PlaceOf(A, StragglerWatch.EventKey));        // nobody told, nothing remembered
        Assert.Null(rig.Alerts.PlaceOf("", StragglerWatch.EventKey));
    }

    /// <summary>A new install shows no toast for Warning alerts, so where the others went would be said nowhere: the
    /// history's entry has it whatever became of the toast. With the history off nothing is kept, and the alert is
    /// shown all the same.</summary>
    [Fact]
    public void WhereTheOthersWent_IsInTheHistory_AlsoWithoutAToast_AndWithTheHistoryOffNothingIsKept()
    {
        using var quiet = new Rig(A, B, C, D);
        quiet.S.SeverityTrayNotify["warning"] = false;
        quiet.Move(-600, "Jita", A, B, C, D);
        quiet.Move(0, "Perimeter", A, B, C);
        quiet.Alerts.Look(At(10));
        Assert.DoesNotContain(quiet.Shown, line => line.StartsWith("toast:", StringComparison.Ordinal));
        var kept = Assert.Single(quiet.History.Recent());
        Assert.Equal((AlertOutcome.NoToast, "Jita → Perimeter 3/4"), (kept.Outcome, kept.Text));
        var csv = AlertHistoryCsv.Text(AlertHistoryCsv.Columns, new[] { kept }, e => e.EventKey, severity => severity, outcome => outcome.ToString(),
            TimeZoneInfo.Utc, ',', ",");
        Assert.Contains(",Jita → Perimeter 3/4,", csv);

        using var off = new Rig(A, B, C, D);
        off.History.Enabled = false;
        off.Move(-600, "Jita", A, B, C, D);
        off.Move(0, "Perimeter", A, B, C);
        off.Alerts.Look(At(10));
        Assert.Equal(5, off.Shown.Count);
        Assert.Empty(off.History.Recent());
        Assert.Empty(off.Failed);

        // And where there is no history at all, an alert is raised without one.
        var shown = new List<string>();
        var bare = new StragglerAlerts(new StragglerWatch(), () => off.S, () => new[] { D }, _ => null,
            new AlertTargets { ActiveCharacters = () => new[] { D }, Sound = (who, type, severity) => shown.Add(who) }, null, off.Failed.Add);
        Assert.Equal(AlertOutcome.Shown, bare.Raise(At(0), D, StragglerWatch.EventKey, StragglerWatch.Severity, "Jita → Perimeter 3/4"));
        Assert.Equal(new[] { D }, shown);
        Assert.Empty(off.Failed);
    }

    /// <summary>While the event is off the look asks nothing of anybody. Switched on later, a wave that is over is too
    /// old to tell anybody about; the next one is told.</summary>
    [Fact]
    public void WhileTheEventIsOff_TheLookAsksNothingOfAnybody()
    {
        using var rig = new Rig(A, B, C, D);
        rig.S.EnabledAlertTypes[StragglerWatch.EventKey] = false;
        rig.Move(-600, "Jita", A, B, C, D);
        rig.Move(0, "Perimeter", A, B, C);
        for (int t = 0; t <= 60; t++) rig.Alerts.Look(At(t));
        Assert.Equal(0, rig.RunningAsked);
        Assert.Empty(rig.Shown);

        rig.S.EnabledAlertTypes[StragglerWatch.EventKey] = true;
        rig.Alerts.Look(At(61));
        Assert.Equal(1, rig.RunningAsked);
        Assert.Empty(rig.Shown);
        for (int t = 62; t <= 210; t++)
        {
            if (t == 100) rig.Move(t, "Jita", A, B, C);
            if (t == 200) rig.Move(t, "Perimeter", A, B, C);
            rig.Alerts.Look(At(t));
            Assert.Equal(t < 210 ? 0 : 1, rig.History.Recent().Count);
        }
        Assert.Equal(D, Assert.Single(rig.History.Recent()).Character);
        Assert.Empty(rig.Failed);
    }

    /// <summary>The wait is the setting's, held to its range whatever the file holds.</summary>
    [Theory]
    [InlineData(60, 60)]
    [InlineData(2, 5)]
    [InlineData(9999, 300)]
    public void TheLook_WaitsAsLongAsTheSettingSays_HeldToItsRange(int stored, int toldAfter)
    {
        using var rig = new Rig(A, B, C, D);
        rig.S.StragglerWaitSeconds = stored;
        rig.Move(-600, "Jita", A, B, C, D);
        rig.Move(0, "Perimeter", A, B, C);
        int? told = null;
        for (int t = 0; t <= toldAfter + 10 && told == null; t++)
        {
            rig.Alerts.Look(At(t));
            if (rig.Shown.Count > 0) told = t;
        }
        Assert.Equal(toldAfter, told);
    }

    /// <summary>One alert that fails while it is raised costs that alert: the others of the same look are raised and
    /// kept, and the failure is told. A look that fails costs that look, and the next one runs.</summary>
    [Fact]
    public void AnAlertThatFails_DoesNotCostTheOthersOfItsLook_AndALookThatFails_CostsOnlyItself()
    {
        using var rig = new Rig(A, B, C, D, E);
        rig.Move(-600, "Jita", A, B, C, D, E);
        rig.Move(0, "Perimeter", A, B, C);
        rig.FlashThrows = who => who == D;                  // the first of the two
        rig.Alerts.Look(At(10));
        Assert.Equal("the border", Assert.Single(rig.Failed).Message);
        Assert.Contains("flash:Fixture Echo:warning:straggler", rig.Shown);
        Assert.Contains("sound:Fixture Echo:straggler", rig.Shown);
        Assert.DoesNotContain(rig.Shown, line => line.Contains(D, StringComparison.Ordinal));
        Assert.Equal(E, Assert.Single(rig.History.Recent()).Character);

        using var broken = new Rig(A, B, C, D);
        broken.Move(-600, "Jita", A, B, C, D);
        broken.Move(0, "Perimeter", A, B, C);
        broken.RunningThrows = true;
        for (int t = 0; t <= 9; t++) broken.Alerts.Look(At(t));
        Assert.Equal(10, broken.Failed.Count);
        Assert.All(broken.Failed, ex => Assert.Equal("the thumbnails", ex.Message));
        Assert.Empty(broken.Shown);
        broken.RunningThrows = false;
        broken.Alerts.Look(At(10));
        Assert.Contains("flash:Fixture Delta:warning:straggler", broken.Shown);
        Assert.Equal(10, broken.Failed.Count);
    }

    /// <summary>The Groups page allows two groups with one name (two colour groups). The watch remembers what it
    /// judged by the group's name, so each group is handed over under a name of its own: both wings jump in the same
    /// instant, each without one member, and both of those are told.</summary>
    [Fact]
    public void TwoGroupsWithOneName_AreEachJudgedOnTheirOwn()
    {
        const string F = "Fixture Foxtrot", G = "Fixture Golf", H = "Fixture Hotel";
        using var rig = new Rig(A, B, C, D);
        rig.S.ThumbnailGroups[0].Name = "Wing";
        rig.S.ThumbnailGroups.Add(new ThumbnailGroup { Name = "Wing", Members = { E, F, G, H } });
        rig.Running.AddRange(new[] { E, F, G, H });

        var groups = StragglerAlerts.Groups(rig.S);
        Assert.Equal(new[] { 4, 4 }, groups.Select(g => g.Members.Count));
        Assert.Equal(2, groups.Select(g => g.Name).Distinct(StringComparer.Ordinal).Count());
        Assert.All(groups, g => Assert.EndsWith("Wing", g.Name));

        rig.Move(-600, "Jita", A, B, C, D, E, F, G, H);
        rig.Move(0, "Perimeter", A, B, C, E, F, G);
        rig.Alerts.Look(At(10));
        Assert.Equal(new[] { D, H }, rig.History.Recent().Select(e => e.Character).OrderBy(name => name, StringComparer.Ordinal));
        Assert.Empty(rig.Failed);
    }

    /// <summary>The name a group is handed over under holds its place in the list, so it changes when a group above it
    /// is added, removed or moved, and the watch then judges that group's waves afresh. Nobody is told a second time
    /// for that, and what the one left behind was told stays.</summary>
    [Fact]
    public void AGroupThatMovesInTheList_TellsNobodyASecondTime()
    {
        using var rig = new Rig(A, B, C, D);
        rig.Move(-600, "Amarr", A, B, C);
        rig.Move(-600, "Jita", D);
        rig.Move(-300, "Jita", A, B, C);                    // they come to where Delta is, long before
        rig.Move(0, "Perimeter", A, B, C);
        rig.Alerts.Look(At(10));
        Assert.Equal(D, Assert.Single(rig.History.Recent()).Character);

        rig.S.ThumbnailGroups.Insert(0, new ThumbnailGroup { Name = "Scouts", Members = { E } });
        Assert.NotEqual("1: Pack", StragglerAlerts.Groups(rig.S)[1].Name);
        for (int t = 11; t < 120; t++) rig.Alerts.Look(At(t));
        Assert.Single(rig.History.Recent());
        Assert.Equal("Jita → Perimeter 3/4", rig.Alerts.PlaceOf(D, StragglerWatch.EventKey));
        Assert.Empty(rig.Failed);
    }

    /// <summary>App.xaml.cs can't run in a test. The watch is told every move, before the line that posts the
    /// label to the window's thread; the look is asked for on the one-second timer, before escalation; and what the look and its
    /// alert do is StragglerAlerts' (the tests above), which App hands its own parts.</summary>
    [Fact]
    public void App_TellsTheWatchEveryMove_AsksForTheLookOnTheTimer_AndHandsItsPartsToTheClassThatLooks()
    {
        var app = File.ReadAllText(RepoPaths.File("App.xaml.cs")).Replace("\r\n", "\n");
        int changed = app.IndexOf("_logMonitor.SystemChanged += (charName, systemName) =>", StringComparison.Ordinal);
        var handler = app[changed..app.IndexOf("\n            };", changed, StringComparison.Ordinal)];
        int told = handler.IndexOf("_stragglers.Moved(charName, systemName, DateTime.UtcNow);", StringComparison.Ordinal);
        Assert.True(told > 0 && told < handler.IndexOf("_thumbnailManager.UpdateCharacterSystem(charName, systemName);", StringComparison.Ordinal),
            "told first: the watch hears every move before the label is posted to the window");

        int follow = app.IndexOf("private void FollowAlertTimer()", StringComparison.Ordinal);
        Assert.Contains("(AlertEscalation.Needed(_settings.Settings) || LeftBehindOn(_settings.Settings))",
            app[follow..app.IndexOf("\n    }", follow, StringComparison.Ordinal)]);

        int tick = app.IndexOf("private void AlertTick()", StringComparison.Ordinal);
        var tickBody = app[tick..app.IndexOf("\n    }", tick, StringComparison.Ordinal)];
        int asked = tickBody.IndexOf("if (LeftBehindOn(s)) LookForStragglers(now);", StringComparison.Ordinal);
        Assert.True(asked > 0 && asked < tickBody.IndexOf("_escalation.Tick(", StringComparison.Ordinal), "asked before escalation, whatever that is set to");

        Assert.Contains("private void LookForStragglers(DateTime now) => _stragglerAlerts?.Look(now);", app);

        // The class is handed App's own parts: the one watch, the settings as they are, the thumbnails' names, the log
        // monitor's systems, the targets every alert is shown with, the history, and LogError for what fails.
        Assert.Contains("_stragglerAlerts = new StragglerAlerts(_stragglers, () => _settings.Settings, () => _thumbnailManager.GetActiveCharacterNames(),\n"
            + "                _logMonitor.GetCharacterSystem, alertTargets, _alertHistory, LogError, LeftBehindOn);", app);
        Assert.Equal(1, app.Split("new StragglerAlerts(").Length - 1);
        Assert.Equal(1, app.Split("new AlertTargets").Length - 1);
        Assert.Contains("private readonly StragglerWatch _stragglers = new();", app);
        // The toast of this event says where the others went: the hub asks the class.
        Assert.Contains("_alertHub.PlaceLookup = _stragglerAlerts.PlaceOf;", app);
        Assert.Equal(1, app.Split("PlaceLookup").Length - 1);
        // Nothing of the look or of the alert is left in App.
        foreach (var moved in new[] { "_stragglers.Check(", "MergedGroups.Build(", "RaiseOwnAlert", "StragglerWaitSeconds", "_stragglers.WaveOf(", "_alertTargets" })
            Assert.DoesNotContain(moved, app);

        // Nothing was added to the log monitor.
        Assert.DoesNotContain("straggler", File.ReadAllText(RepoPaths.File("Services", "LogMonitorService.cs")), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The old settings window (the fallback when the new one fails) has a fixed list of its own. It lists the
    /// thirteenth event too, in both of its tables, and asks the one rule whether an event is on: its old rule,
    /// "no key means on", would show this event as on while it is off.</summary>
    [Fact]
    public void TheOldWindow_ListsItToo_AndAsksTheOneRule()
    {
        var old = File.ReadAllText(RepoPaths.File("Views", "SettingsWindow.Panels2.cs"));
        Assert.Contains("(@straggler@,@Left Behind@,@warning@,char.ConvertFromUtf32(0x1F7E0)),".Replace('@', '"'), old);
        Assert.Contains("var isEnabled = SettingsUi.AlertFields.IsOn(S, evt.id);", old);
        Assert.DoesNotContain("!S.EnabledAlertTypes.TryGetValue(evt.id, out var en) || en", old);
        Assert.Equal(2, old.Split("foreach (var evt in AlertEvents)").Length - 1);       // its event rows and its sound rows
    }
}
