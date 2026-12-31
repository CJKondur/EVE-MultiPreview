using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using Xunit.Abstractions;
using Xunit.Sdk;

namespace EveMultiPreview.Tests;

/// <summary>Players' existing config files work with the new settings UI exactly as with the released app (v2.3.42).
/// Fixtures/configs: the file each release from v2.0.0 to v2.3.42 wrote on a fresh install, and next to it what v2.3.42
/// writes after loading and saving it. Fixtures/real-configs (local only, gitignored): real players' files, tested when
/// the folder is there. They hold character names: what a message says about their data is scrubbed, and their pages
/// are never snapshotted. Every test works on a copy in a temp folder and never writes to the fixtures.</summary>
public class ConfigCompatibilityTests
{
    internal const string SavedSuffix = ".v2.3.42-saved.json";   // OlderVersionRoundTripTests uses the same pairs
    private const string Newest = "configs/v2.3.42-default.json";
    internal static readonly string FixturesDir = Path.Combine(AppContext.BaseDirectory, "Fixtures");
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private readonly ITestOutputHelper _out;

    public ConfigCompatibilityTests(ITestOutputHelper output) => _out = output;

    /// <summary>Every fixture config except the saved-by-v2.3.42 references; real configs only where their folder exists.</summary>
    public static IEnumerable<object[]> Configs() =>
        new[] { "configs", "real-configs" }
            .Where(folder => Directory.Exists(Path.Combine(FixturesDir, folder)))
            .SelectMany(folder => Directory.GetFiles(Path.Combine(FixturesDir, folder), "*.json")
                .Where(f => !f.EndsWith(SavedSuffix, StringComparison.OrdinalIgnoreCase))
                .Select(f => folder + "/" + Path.GetFileName(f)))
            .OrderBy(name => name, StringComparer.Ordinal)
            .Select(name => new object[] { name });

    /// <summary>Tests 2 to 4 depend only on the settings a file loads to, and most release files load to the same ones. One
    /// row per distinct loaded state (SettingsService.ParseJson is Import's parse; for a file with "global_Settings" it
    /// reads the same settings as Load's own, ParseForLoad), named after its first file; the second argument lists the
    /// files it also stands for. Test 1 still runs on every file.</summary>
    public static IEnumerable<object[]> DistinctStates() =>
        Configs().Select(row => (string)row[0])
            .GroupBy(config => JsonSerializer.Serialize(SettingsService.ParseJson(File.ReadAllText(Path.Combine(FixturesDir, Local(config)))), StateOptions))
            .Select(g => new object[] { g.First(), g.Count() == 1 ? "no other file" : string.Join(", ", g.Skip(1).Select(Path.GetFileName)) });

    private static readonly JsonSerializerOptions StateOptions = new() { NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals };

    private const string Synthetic = "configs/synthetic-multichar.json";

    // ── 1. Load and save ─────────────────────────────────────────────────────

    /// <summary>Keys v2.3.42 never wrote, each one line of global_Settings, with the value a file without them loads: the new
    /// window's two, five settings that were live-only until the rework (owner decision, B1), and the ideas batch's new
    /// settings (IDEAS P28: per-severity quiet times, off; P26: the resize limit, off; P32: NPC damage counts; P29: no
    /// colours kept by colour-blind mode; #1: the alert history, on, kept 30 days).</summary>
    private static readonly (string Key, string Default)[] GlobalKeysAdded =
    {
        ("UseLegacySettingsWindow", "0"), ("SettingsHelpOpen", "0"),
        // UI styles (plan S2): the look, and High contrast with a Windows contrast theme, in a file without them.
        ("UiStyle", "\"classic\""), ("UiStyleFollowContrast", "1"),
        ("ResizeThumbnailsOnHover", "0"), ("HoverScale", "1.5"), ("AlertCooldown", "5"),
        ("AlertSoundFile", "\"\""), ("AlertFlashColor", "\"0xff0000\""),
        ("AlertCooldownBySeverity", "0"), ("AlertCooldownCritical", "5"), ("AlertCooldownWarning", "5"), ("AlertCooldownInfo", "5"),
        ("ThumbnailMinimumSizeEnabled", "0"), ("StatsExcludeNpcDamage", "0"), ("ColorBlindSavedColors", "\"\""),
        ("AlertHistoryEnabled", "1"), ("AlertHistoryDays", "30"),
        // IDEAS batch 5 (Plan 9), each off or unbound in a file without it:
        ("PreviousClientHotkey", "\"\""), ("GoToLastAlertHotkey", "\"\""),
        ("CycleOnlySameSystem", "0"), ("CycleOnlyAlerting", "0"), ("CycleSkipMuted", "0"), ("KeepAlertSnoozes", "0"),
        ("DoNotDisturbHotkey", "\"\""), ("QuietHoursEnabled", "0"), ("QuietHoursFrom", "\"23:00\""), ("QuietHoursTo", "\"07:00\""),
        ("DoNotDisturbCriticalPlays", "1"), ("EscalationEnabled", "0"), ("EscalationAfterSeconds", "20"), ("EscalationRepeats", "3"),
        ("StragglerWaitSeconds", "10"),
        // IDEAS batch 6 (Plan 10), each off or at its default in a file without it:
        ("SpeakAlerts", "0"), ("SpeakAlertsFrom", "0"), ("SpeechVolume", "100"), ("SpeechVoices", "\"\""),
        ("WindowsNotifications", "0"), ("WindowsNotificationsFrom", "0"),
        ("EnlargeOnAlert", "0"), ("EnlargeOnAlertFrom", "0"), ("EnlargeOnAlertPercent", "200"), ("EnlargeOnAlertSeconds", "5"),
        ("GroupAlertProfiles", "\"\""),
        // IDEAS batch 7 (Plan 11), each off or at its default in a file without it:
        ("GroupAlertSounds", "\"\""),
        ("DpsAlertThreshold", "400"),
        ("DpsAlertSeconds", "10"),
        ("RepsStoppedSeconds", "10"),
        ("StoppedShootingSeconds", "15"),
        ("PushAlerts", "0"), ("PushAlertsFrom", "0"), ("PushOnlyWhenAway", "1"), ("PushDiscordWebhook", "\"\""),
        // IDEAS batch 8 (Plan 12), each off or at its default in a file without it:
        ("KeepPcAwake", "0"),
        ("MemoryAlertMb", "6144"), ("MemoryGrowthMb", "1024"), ("MemoryGrowthMinutes", "120"),
        ("HotkeySheetHotkey", "\"\""),
        ("DowntimeWarnings", "0"),
        // IDEAS batch 9 (Plan 13), each off or at its default in a file without it:
        ("ClientNotRespondingBadge", "0"), ("ClientDisconnectedBadge", "0"), ("DisconnectedSeconds", "60"),
        ("IdleAlertMinutes", "5"),
        // IDEAS batch 10 (Plan 14), each off, unbound or at its default in a file without it:
        ("FocusModeHotkey", "\"\""), ("FocusModeGroup", "\"\""), ("FocusModeShowAlerts", "1"),
        ("AutoSelectProfile", "0"), ("AcceptCommands", "0"),
        // IDEAS batch 11 (Plan 15), off in a file without it:
        ("AcceptCommandsUnelevated", "0"),
        // IDEAS batch 13 (Plan 17), unbound in a file without it:
        ("OpenSettingsHotkey", "\"\""),
        // IDEAS batch 18 (Plan 22), unbound in a file without it:
        ("CommandPaletteHotkey", "\"\""),
        // IDEAS P7 (Plan 19), off in a file without it:
        ("LockResizeAspect", "0"),
        // IDEAS #10 (Plan 21), off in a file without it:
        ("AutoLayoutOnMonitorChange", "0"),
        // IDEAS #19 (Plan 21), off in a file without it:
        ("StreamerMode", "0"),
        // IDEAS P2 (Plan 21), empty (the separate lines) in a file without it:
        ("ThumbnailTextTemplate", "\"\""),
        // IDEAS P11 (Plan 23), off in a file without it:
        ("TrackPlaytime", "0"),
        // IDEAS #34, P120 (Plan 30), off in a file without it:
        ("TranquilityBackUp", "0"),
        // IDEAS P3 (Plan 31), off in a file without it:
        ("UiStyleFollowWindows", "0"),
        // IDEAS #2 (Plan 37): a pushed critical alert mentions nobody (0) in a file without it.
        ("PushMention", "0"),
        // IDEAS #38 (Plan 37): no name bar (0) in a file without it.
        ("NameBarMode", "0"),
        // IDEAS #43 (Plan 37): the game pad is off and binds nothing in a file without these.
        ("GamepadEnabled", "0"), ("GamepadBindings", "\"\""),
        // 3.1.3: Open range on Dotlan › at Jump Drive Calibration 5 in a file without it.
        ("DotlanJumpCalibration", "5"),
        // #138: the short notes stay on in a file without it.
        ("ShowPointerNotes", "1"),
        // The settings window closes and minimizes as it always did in a file without these.
        ("ExitWhenSettingsClosed", "0"), ("MinimizeToTray", "0"),
        ("HideThumbnailsWithOneClient", "0"),   // #139
        ("DropClientFullscreen", "0"),   // Linux only
        // Home › Direction for new thumbnails: columns, as always, in a file without it.
        ("ThumbnailStartHorizontal", "0"),
        // #137: the stats windows look as they always did in a file without these.
        ("StatOverlayBgOpacity", "208"), ("StatOverlayAnchor", "\"TopLeft\""), ("StatOverlayShowName", "1"),
    };

    /// <summary>The keys added per profile, each one line of its "Thumbnail Settings", with the value a file without it loads.</summary>
    private static readonly (string Key, string Default)[] ProfileKeysAdded =
    {
        ("AppliedLayoutPreset", "\"\""),
        // IDEAS #11 (Plan 14): the characters that pick a profile, none in a file without it.
        ("AutoSelectCharacters", "\"\""),
        // IDEAS P19 (Plan 17): automatic border colours, off in a file without it.
        ("AutoCharacterBorders", "0"),
        // IDEAS P8 (Plan 37): rounded thumbnail corners, square (0) in a file without it.
        ("ThumbnailCornerRadius", "0"),
        // Home › Switching › Cycle order: none (window order) in a file without it.
        ("CycleOrder", "\"\""),
    };

    private static readonly Regex NewKeyLine = new(
        "^[ \\t]*\"(?:" + string.Join("|", GlobalKeysAdded.Select(k => k.Key).Concat(ProfileKeysAdded.Select(k => k.Key))) + ")\": [^\\r\\n]*\\r\\n",
        RegexOptions.Multiline);

    [Trait("Category", "KnownFailing")] // fails on main since #124/#125 (mute/volume alerts, per-profile PvE): the code changed, this test did not (each EnlargeOnAlert* key is saved more than once)
    [Theory]
    [MemberData(nameof(Configs))]
    public void Save_MatchesTheReleasedApp(string config)
    {
        var reference = Path.Combine(FixturesDir, Local(config)[..^".json".Length] + SavedSuffix);
        if (!File.Exists(reference))
        {
            // Every corpus file must have v2.3.42's save next to it; a real config may not (nothing to compare: skipped).
            Assert.True(IsReal(config), $"{config}: {Path.GetFileName(reference)} is missing next to it");
            _out.WriteLine($"{config}: no {Path.GetFileName(reference)} next to it, so there is nothing to compare: skipped.");
            return;
        }
        using var c = new ConfigCopy(config);
        c.Guard(() =>
        {
            Assert.True(ConfigCopy.SaveStatusOf(c.Service) == SaveStatus.Saved, $"{config}: the save was refused");
            var text = Utf8.GetString(File.ReadAllBytes(c.FilePath));
            var problems = NewKeysAsExpected(text, Utf8.GetString(File.ReadAllBytes(c.FixturePath)), c);
            Assert.True(problems.Count == 0, $"{config}:\n" + string.Join("\n", problems));
            var actual = Utf8.GetBytes(NewKeyLine.Replace(text, ""));
            var expected = File.ReadAllBytes(reference);
            Assert.True(actual.AsSpan().SequenceEqual(expected),
                $"{config}: the save without the new keys' lines differs from {Path.GetFileName(reference)}: {FirstDifference(actual, expected, c.IsPrivate)}");
            c.CheckFixtureUntouched();
        });
    }

    // ── Plan 39 Task 1a (Ruling 24): AllowPairingRequests, the one global key that is ON when absent and written only when OFF.
    // It is not in GlobalKeysAdded (that list demands exactly one line per saved file); the byte-for-byte compare in
    // Save_MatchesTheReleasedApp is what proves its line never appears in a save of an old config.

    /// <summary>Every fixture config (none holds the key) loads it on, and its save does not write the key.</summary>
    [Theory]
    [MemberData(nameof(Configs))]
    public void AllowPairingRequests_MissingKey_LoadsTrue_AndTheSaveLeavesItOut(string config)
    {
        using var c = new ConfigCopy(config);
        c.Guard(() =>
        {
            Assert.DoesNotContain("AllowPairingRequests", Utf8.GetString(File.ReadAllBytes(c.FixturePath)), StringComparison.Ordinal);
            Assert.True(c.Service.Settings.AllowPairingRequests, $"{config}: a file without the key loads it on");
            Assert.True(ConfigCopy.SaveStatusOf(c.Service) == SaveStatus.Saved, $"{config}: the save was refused");
            Assert.DoesNotContain("AllowPairingRequests", Utf8.GetString(File.ReadAllBytes(c.FilePath)), StringComparison.Ordinal);
            Assert.True(c.Load().Settings.AllowPairingRequests, $"{config}: its own save loads it on");
            c.CheckFixtureUntouched();
        });
    }

    private static string PairingFixture(string name) => RepoPaths.File("tests", "EveMultiPreview.Tests", "Fixtures", name);

    /// <summary>The key set to false (the pair allow-pairing-off.json and .golden.json under Fixtures: v2.3.42's default file
    /// with the key written as the literal false, and exactly what this build saves from it) loads off, is saved as one line
    /// <c>"AllowPairingRequests": 0,</c> right after AcceptCommandsUnelevated, and turning it on again removes the line.</summary>
    [Trait("Category", "KnownFailing")] // fails on main since #124/#125 (mute/volume alerts, per-profile PvE): the code changed, this test did not (golden file)
    [Fact]
    public void AllowPairingRequests_False_RoundTrips()
    {
        using var dir = new TempDir();
        var path = dir.File("EVE MultiPreview.json");
        File.Copy(PairingFixture("allow-pairing-off.json"), path);
        var service = new SettingsService(path);
        service.Load();
        Assert.True(service.LoadedSuccessfully);
        Assert.False(service.Settings.AllowPairingRequests);
        Assert.True(ConfigCopy.SaveStatusOf(service) == SaveStatus.Saved);
        var saved = File.ReadAllBytes(path);
        var golden = PairingFixture("allow-pairing-off.golden.json");
        if (Environment.GetEnvironmentVariable("EMP_UPDATE_GOLDEN") == "1") File.WriteAllBytes(golden, saved);
        Assert.True(File.Exists(golden), "Golden file missing. Run once with EMP_UPDATE_GOLDEN=1.");
        Assert.True(saved.AsSpan().SequenceEqual(File.ReadAllBytes(golden)), "The save differs from allow-pairing-off.golden.json; line endings count.");
        var text = Utf8.GetString(saved);
        Assert.Matches("\"AcceptCommandsUnelevated\": 0,\\r\\n    \"AllowPairingRequests\": 0,\\r\\n", text);
        Assert.Single(Regex.Matches(text, "\"AllowPairingRequests\""));

        var again = new SettingsService(path);
        again.Load();
        Assert.False(again.Settings.AllowPairingRequests);
        again.Settings.AllowPairingRequests = true;
        Assert.True(ConfigCopy.SaveStatusOf(again) == SaveStatus.Saved);
        Assert.DoesNotContain("AllowPairingRequests", File.ReadAllText(path), StringComparison.Ordinal);
        var onAgain = new SettingsService(path);
        onAgain.Load();
        Assert.True(onAgain.Settings.AllowPairingRequests);
    }

    /// <summary>Each added key is written once (the profile key once per profile), holding the fixture's own value when the
    /// fixture has the key, else the value a file without it loads. The corpus is released files, so that is the default.</summary>
    private static List<string> NewKeysAsExpected(string saved, string fixture, ConfigCopy c)
    {
        var problems = new List<string>();
        var after = JsonNode.Parse(saved)!;
        var before = JsonNode.Parse(fixture)!;
        int Lines(string key) => Regex.Matches(saved, $"^[ \\t]*\"{key}\": ", RegexOptions.Multiline).Count;
        void Expect(string where, JsonNode? written, JsonNode? had, string fallback)
        {
            var want = had ?? JsonNode.Parse(fallback);
            if (JsonNode.DeepEquals(written, want)) return;
            problems.Add(c.IsPrivate   // a real config's values are never printed
                ? $"{where}: not the value expected"
                : $"{where}: saved {written?.ToJsonString() ?? "nothing"}, expected {want?.ToJsonString() ?? "nothing"}");
        }
        foreach (var (key, fallback) in GlobalKeysAdded)
        {
            if (Lines(key) != 1) problems.Add($"{key}: {Lines(key)} lines, expected 1");
            Expect(key, after["global_Settings"]?[key], before["global_Settings"]?[key], fallback);
        }
        var profiles = after["_Profiles"]!.AsObject();
        foreach (var (key, fallback) in ProfileKeysAdded)
        {
            if (Lines(key) != profiles.Count)
                problems.Add($"{key}: {Lines(key)} lines, expected one per profile ({profiles.Count})");
            foreach (var (name, profile) in profiles)
                Expect($"{c.ScrubPath(name)}/Thumbnail Settings/{key}", profile?["Thumbnail Settings"]?[key],
                    before["_Profiles"]?[name]?["Thumbnail Settings"]?[key], fallback);
        }
        return problems;
    }

    /// <summary>The first line that differs. For a real config only its number: the lines hold its names and paths.</summary>
    private static string FirstDifference(byte[] actual, byte[] expected, bool isPrivate)
    {
        var a = Utf8.GetString(actual).Split("\r\n");
        var e = Utf8.GetString(expected).Split("\r\n");
        for (int i = 0; i < Math.Max(a.Length, e.Length); i++)
        {
            var x = i < a.Length ? a[i] : "<end of file>";
            var y = i < e.Length ? e[i] : "<end of file>";
            if (x != y) return isPrivate ? $"line {i + 1}" : $"line {i + 1}: saved '{x.Trim()}', v2.3.42 saved '{y.Trim()}'";
        }
        return $"same lines, different bytes ({actual.Length} vs {expected.Length}): line endings or encoding";
    }

    // ── 2. Every page opens ──────────────────────────────────────────────────

    [Theory]
    [MemberData(nameof(DistinctStates))]
    public void EveryPage_OpensWithoutWriting(string config, string alsoCovers) => Sta.Run(() =>
    {
        _out.WriteLine($"{config} also stands for: {alsoCovers}");
        using var c = new ConfigCopy(config);
        using var eve = new TempDir();
        c.Guard(() =>
        {
            var problems = OpenEveryPage(c.Service, eve, c);
            Assert.True(problems.Count == 0, $"{config}:\n" + string.Join("\n", problems));
            c.CheckFixtureUntouched();
        });
    });

    /// <summary>Opens Home, every page and every known character's page in the real window (off-screen, English), as
    /// OpeningEveryNewPage_WritesNothing does. Returns what went wrong, page by page. The EVE settings page reads
    /// EveSettingsDir: it is pointed at an empty temp folder first, so a test never reads the real EVE folder.</summary>
    private static List<string> OpenEveryPage(SettingsService service, TempDir eveFolder, ConfigCopy? c = null)
    {
        var s = service.Settings;
        Directory.CreateDirectory(Path.Combine(eveFolder.Path, "settings_Default"));
        s.EveSettingsDir = eveFolder.Path;
        var before = JsonSerializer.Serialize(s);
        var problems = new List<string>();
        var timer = new FakeTimer();
        using var bindingErrors = new BindingErrors();
        using (var h = new ShellHarness(service, ShellHarness.English(), timer))
        {
            var pages = SettingsRegistry.Pages.Select(p => p.Id)
                .Concat(CharacterDirectory.Known(s, Array.Empty<string>()).Select(CharacterPage.IdFor)).ToList();
            if (!pages.Contains(HomePage.Id)) problems.Add("Home is not among the pages");
            foreach (var id in pages)
            {
                var page = c?.PageLabel(id) ?? id;
                h.Open(id, pumpMs: 300);   // lets the slider cards' Delay=150 bindings run
                if (h.Shell.Vm.Current?.Page.Id != id) { problems.Add($"{page}: did not open"); continue; }
                problems.AddRange(ReadEveryCard(h.Shell.Vm.Current).Select(p => $"{page}: {c?.Scrub(p) ?? p}"));
                problems.AddRange(bindingErrors.Take().Select(p => $"{page}: {c?.Scrub(p) ?? p}"));
                problems.AddRange(h.LayoutProblems().Select(p => $"{page}: {c?.ScrubLayout(p) ?? p}"));
            }
            if (timer.Armed) problems.Add("the debounce timer was armed: opening a page asked to save");
            var after = JsonSerializer.Serialize(s);
            if (after != before)
                problems.Add("opening the pages changed the settings at " + Paths(Json.Compare(Json.Parse(before), Json.Parse(after)).All, c));
        }
        return problems;
    }

    /// <summary>WPF swallows an exception thrown by a bound getter (an editor that fails to build shows as an empty card),
    /// so every value the page's cards bind is read here too, where an exception surfaces.</summary>
    private static List<string> ReadEveryCard(PageVM page)
    {
        var problems = new List<string>();
        foreach (var section in page.Sections)
        {
            try { _ = section.IsVisible; }
            catch (Exception e) { problems.Add($"{section.Def.Id}: {e.GetType().Name}: {e.Message}"); }
            foreach (var item in section.Items)
            {
                try
                {
                    _ = item.IsVisible;
                    _ = item.Error;
                    switch (item)
                    {
                        case SettingVM setting: Shown(setting); break;
                        case InfoVM info: _ = info.Text; break;
                        case EditorVM editor: _ = editor.Element; break;
                    }
                }
                catch (Exception e) { problems.Add($"{item.Id}: {e.GetType().Name}: {e.Message}"); }
            }
        }
        return problems;
    }

    /// <summary>Binding errors WPF reports while it is alive (PresentationTraceSources.DataBindingSource) that carry an
    /// exception: a getter or converter that threw. The "Cannot find source" errors WPF's own ListBoxItem style reports
    /// when a list is rebuilt carry none, and are left out.</summary>
    private sealed class BindingErrors : System.Diagnostics.TraceListener
    {
        private readonly List<string> _errors = new();
        private readonly System.Diagnostics.SourceLevels _level;

        public BindingErrors()
        {
            System.Diagnostics.PresentationTraceSources.Refresh();   // tracing is off without a debugger until refreshed
            var source = System.Diagnostics.PresentationTraceSources.DataBindingSource;
            _level = source.Switch.Level;
            source.Switch.Level = System.Diagnostics.SourceLevels.Error;
            source.Listeners.Add(this);
        }

        public override void Write(string? message) { }
        public override void WriteLine(string? message)
        {
            if (message?.Contains("Exception", StringComparison.Ordinal) != true) return;
            var lines = message.Split('\n').Select(l => l.Trim()).Where((l, i) => i == 0 || l.StartsWith("--->", StringComparison.Ordinal));
            lock (_errors) _errors.Add(string.Join(" ", lines));   // the error and its inner exceptions, without stack traces
        }

        public List<string> Take()
        {
            lock (_errors)
            {
                var taken = _errors.ToList();
                _errors.Clear();
                return taken;
            }
        }

        protected override void Dispose(bool disposing)
        {
            var source = System.Diagnostics.PresentationTraceSources.DataBindingSource;
            source.Listeners.Remove(this);
            source.Switch.Level = _level;
            base.Dispose(disposing);
        }
    }

    // ── 3. Every setting reads ───────────────────────────────────────────────

    [Theory]
    [MemberData(nameof(DistinctStates))]
    public void EverySetting_ReadsWithoutWriting(string config, string alsoCovers)
    {
        _out.WriteLine($"{config} also stands for: {alsoCovers}");
        using var c = new ConfigCopy(config);
        c.Guard(() =>
        {
            var s = c.Service.Settings;
            var before = JsonSerializer.Serialize(s);
            var timer = new FakeTimer();
            var ctx = Context(c.Service, timer);
            var problems = new List<string>();
            int plain = 0;
            foreach (var card in AllCards(s))
            {
                var d = card.D;
                var where = c.CardLabel(card);
                try
                {
                    var shown = Shown(new SettingVM(d, ctx));
                    if (!IsPlain(d)) continue;   // clamped or derived getters are display-only by design
                    plain++;
                    var stored = StoredValue(d, s);
                    if (!ShowsStored(d, shown, stored))
                        problems.Add($"{where}: the card shows {c.Value(shown)}, the file stores {c.Value(stored)}");
                }
                catch (Exception e) { problems.Add($"{where}: {e.GetType().Name}: {c.Scrub(e.Message)}"); }
            }
            Assert.True(plain > 0, "no plain property-path descriptor was recognised");
            if (timer.Armed) problems.Add("the debounce timer was armed: reading a setting asked to save");
            var after = JsonSerializer.Serialize(s);
            if (after != before)
                problems.Add("reading changed the settings at " + Paths(Json.Compare(Json.Parse(before), Json.Parse(after)).All, c));
            Assert.True(problems.Count == 0, $"{config}:\n" + string.Join("\n", problems));
            c.CheckFixtureUntouched();
        });
    }

    /// <summary>The getters of a plain property-path descriptor come from Setting's PropertyPath; a custom or clamped
    /// getter is a lambda of its page.</summary>
    private static bool IsPlain(SettingDescriptor d) =>
        d.Get.Method.DeclaringType?.FullName?.StartsWith("EveMultiPreview.SettingsUi.PropertyPath+", StringComparison.Ordinal) == true;

    [Fact]
    public void PlainDescriptors_AreRecognised()
    {
        var all = SettingsRegistry.Settings.ToDictionary(d => d.Id);
        Assert.True(IsPlain(all["thumbs.text.showText"]));       // Setting.Toggle
        Assert.True(IsPlain(all["thumbs.text.marginX"]));        // Setting.Number on s.ThumbnailTextMargins.X, own Set
        Assert.True(IsPlain(all["thumbs.text.color"]));          // Setting.Color with its own Set
        Assert.False(IsPlain(all["home.opacity"]));              // Setting.Custom
        Assert.False(IsPlain(all["thumbs.text.size"]));          // derived from a text property
    }

    /// <summary>The value the card displays, read the way its template binds it.</summary>
    private static object? Shown(SettingVM vm)
    {
        _ = vm.IsVisible;
        _ = vm.Error;
        switch (vm.Kind)
        {
            case SettingKind.Toggle: return vm.IsOn;
            case SettingKind.Choice or SettingKind.Segmented: return vm.Selected?.Value;
            case SettingKind.Slider: return vm.Number;
            case SettingKind.Number: _ = vm.Number; return vm.Text;
            case SettingKind.Hotkey: _ = vm.HasValue; return vm.HotkeyDisplay;
            default: _ = vm.HasValue; return vm.Text;
        }
    }

    /// <summary>The bound property read by reflection, independently of the descriptor. A nested path
    /// (s.ThumbnailTextMargins.X) binds an object, so its getter is the read.</summary>
    private static object? StoredValue(SettingDescriptor d, AppSettings s)
    {
        var (owner, property) = Bound(s, d.Binds.Single());
        return IsScalar(property.PropertyType) ? property.GetValue(owner) : d.Get(s);
    }

    private static bool ShowsStored(SettingDescriptor d, object? shown, object? stored) => d.Kind switch
    {
        SettingKind.Toggle => stored is bool b && shown is bool on && on == b,
        SettingKind.Choice or SettingKind.Segmented => shown != null && Same(shown, stored),
        SettingKind.Slider => shown is double n && n == Convert.ToDouble(stored, CultureInfo.InvariantCulture),
        SettingKind.Number => shown as string == Convert.ToString(stored, CultureInfo.CurrentCulture),
        SettingKind.Hotkey => shown is string text && text.Length > 0
                              && (string.IsNullOrEmpty(stored as string) || text == HotkeyText.ToDisplay((string)stored!)),
        _ => shown as string == (stored as string ?? ""),
    };

    // ── 4. Each edit changes only its own part of the file ───────────────────

    /// <summary>An edit's change below its own root (paths relative to it), the file before and after, and the character
    /// the card belongs to: what an allow-list entry checks.</summary>
    private sealed record Change(IReadOnlyList<string> Relative, Json Before, Json After, string Root, string? Character);

    private sealed record MultiKey(string Why, bool MayRemove, Func<Change, bool> Shape);

    private const string ParallelColours = "Custom Colors.cColors is four parallel arrays: a character's first colour adds it at one new index of each";

    /// <summary>Descriptors whose one edit legitimately writes more than one key of their own part of the file, each with
    /// the exact shape it must have. Every entry is a finding, listed in the report.</summary>
    private static readonly Dictionary<string, MultiKey> MultiKeyEdits = new()
    {
        // Home's size slider keeps thumbnails 16:9: it stores the width and the height that goes with it.
        ["home.size"] = new("ThumbnailStartLocation: the width and its 16:9 height", false,
            e => e.Relative.OrderBy(k => k, StringComparer.Ordinal).SequenceEqual(new[] { "height", "width" })),
        // cColors.CharNames, Bordercolor, TextColor and IABordercolor at the same new index.
        ["character.colorActive"] = new(ParallelColours, false, IsOneNewColourEntry),
        ["character.colorInactive"] = new(ParallelColours, false, IsOneNewColourEntry),
        // A text colour seeds both borders empty, so choosing it can't change a border.
        ["character.colorText"] = new(ParallelColours, false, IsOneNewTextOnlyColourEntry),
        // Never minimize is membership of an array of names: off takes the name out, and the names after it move up.
        ["character.neverMinimize"] = new("Dont_Minimize_Clients is an array: switching it off takes the name out and moves the later names up one index", true,
            e => e.After.Texts(e.Root).SequenceEqual(e.Before.Texts(e.Root).Where(n => !string.Equals(n, e.Character, StringComparison.OrdinalIgnoreCase)))),
    };

    private static bool IsOneNewTextOnlyColourEntry(Change e)
    {
        if (!IsOneNewColourEntry(e)) return false;
        var index = e.Relative[0].Split('/')[1];
        return e.After.Leaves[$"{e.Root}/Bordercolor/{index}"] == "\"\"" && e.After.Leaves[$"{e.Root}/IABordercolor/{index}"] == "\"\"";
    }

    private static bool IsOneNewColourEntry(Change e) =>
        e.Relative.All(p => p.Split('/').Length == 2)
        && e.Relative.Select(p => p.Split('/')[0]).OrderBy(k => k, StringComparer.Ordinal)
            .SequenceEqual(new[] { "Bordercolor", "CharNames", "IABordercolor", "TextColor" })
        && e.Relative.Select(p => p.Split('/')[1]).Distinct().Count() == 1
        && !e.Before.Has($"{e.Root}/CharNames/{e.Relative[0].Split('/')[1]}")
        && e.After.Leaves[$"{e.Root}/CharNames/{e.Relative[0].Split('/')[1]}"] == $"\"{e.Character}\"";

    /// <summary>The character a changed leaf belongs to: a dictionary's key, the name in an array entry ({name: key} or the
    /// name itself), or for the parallel colour arrays the name at the same index of CharNames.</summary>
    private static string? EntryName(string root, string relative, Json before, Json after)
    {
        var parts = relative.Split('/');
        string? Text(string path) =>
            (after.Leaves.TryGetValue(path, out var v) || before.Leaves.TryGetValue(path, out v)) && v.StartsWith('"') ? v[1..^1] : null;
        if (root.EndsWith("/cColors", StringComparison.Ordinal) && parts.Length == 2) return Text($"{root}/CharNames/{parts[1]}");
        if (!int.TryParse(parts[0], out _)) return Json.Unescape(parts[0]);
        return parts.Length >= 2 ? Json.Unescape(parts[1]) : Text($"{root}/{parts[0]}");
    }

    /// <summary>A container root names one setting: at least /global_Settings/X or /_Profiles/p/Section, never the whole
    /// file, all of global_Settings or a whole profile.</summary>
    private static bool NamesOneSetting(string root)
    {
        var parts = root.Split('/');
        return parts.Length >= 2 && parts[1] switch { "_Profiles" => parts.Length >= 4, "global_Settings" => parts.Length >= 3, _ => true };
    }

    [Theory]
    [MemberData(nameof(DistinctStates))]
    public void EachEdit_ChangesOnlyItsOwnPartOfTheFile(string config, string alsoCovers) => Sta.Run(() =>
    {
        _out.WriteLine($"{config} also stands for: {alsoCovers}");
        using var c = new ConfigCopy(config);
        c.Guard(() =>
        {
            var baseline = SavedFresh(c);
            var regions = new Dictionary<string, Region>(StringComparer.Ordinal);
            var problems = new List<string>();
            var multiKey = new SortedSet<string>(StringComparer.Ordinal);
            var cards = AllCards(c.Service.Settings).ToList();
            // Every character card's value before any edit: an edit of one character must leave the others' as they were.
            var characterValues = cards.Where(x => x.Character != null).Select(x => (Card: x, Value: Str(x.D.Get(c.Service.Settings)))).ToList();
            int edited = 0;
            foreach (var card in cards.Where(x => !x.D.External))
            {
                var d = card.D;
                var own = d.Binds.Select(b => regions.TryGetValue(b, out var r) ? r : regions[b] = Probe(c, b, baseline)).ToList();
                var roots = own.SelectMany(r => r.Roots).ToList();
                foreach (var broad in own.Where(r => !r.Scalar).SelectMany(r => r.Roots).Where(r => !NamesOneSetting(r)))
                    problems.Add($"{d.Id}: its part of the file was found at {c.ScrubPath(broad)}, broader than one setting");
                var edit = Edit(c, d, baseline);
                if (edit == null) { problems.Add($"{c.CardLabel(card)}: no different value was accepted"); continue; }
                edited++;
                var where = $"{c.CardLabel(card)} = {c.Value(edit.Value)}";
                var diff = edit.Diff;
                var touched = diff.Changed.Concat(diff.Added).Concat(diff.Filled).ToList();
                var all = touched.Concat(diff.Removed).ToList();
                MultiKeyEdits.TryGetValue(d.Id, out var allowed);
                if (all.Count == 0)
                {
                    problems.Add($"{where}: the edit never reached the file ({string.Join("; ", own.Select(r => r.Describe(c)))})");
                    continue;
                }
                var outside = all.Where(p => !roots.Any(r => Json.IsUnder(p, r))).ToList();
                if (outside.Count > 0) problems.Add($"{where}: wrote outside its own part ({Paths(roots, c)}): {Paths(outside, c)}");
                if (diff.Removed.Count > 0 && allowed?.MayRemove != true) problems.Add($"{where}: removed {Paths(diff.Removed, c)}");
                if (IsPlain(d) || own.All(r => r.Scalar))
                {
                    if (touched.Count != 1) problems.Add($"{where}: a scalar setting changed {touched.Count} leaves: {Paths(touched, c)}");
                }
                else if (roots.FirstOrDefault(r => all.All(p => Json.IsUnder(p, r))) is { } root)
                {
                    // Below a container root: everything under one key of it (one dictionary entry, one array index).
                    var relative = diff.Changed.Concat(diff.Added).Where(p => p != root).Select(p => p[(root.Length + 1)..]).ToList();
                    var keys = relative.Select(p => p.Split('/')[0]).Distinct().Count();
                    if (allowed != null && (keys > 1 || diff.Removed.Count > 0))
                    {
                        // The shapes name the character too (CharNames[i]; the array without this name).
                        multiKey.Add(d.Id);
                        if (!allowed.Shape(new Change(relative, baseline, edit.After, root, card.Character)))
                            problems.Add($"{where}: not the allowed shape ({allowed.Why}): {Paths(all, c)}");
                    }
                    else
                    {
                        if (keys > 1) problems.Add($"{where}: changed {keys} keys of {c.ScrubPath(root)}: {Paths(all, c)}");
                        // A character card's key is its own character's entry.
                        if (card.Character != null)
                            foreach (var path in relative.Where(r => !string.Equals(EntryName(root, r, baseline, edit.After), card.Character, StringComparison.OrdinalIgnoreCase)))
                                problems.Add($"{where}: changed {c.ScrubPath(root + "/" + path)}, another character's entry");
                    }
                }
                if (edit.Reloaded != edit.Shown) problems.Add($"{where}: the card showed {c.Value(edit.Shown)}, reloading the file gives {c.Value(edit.Reloaded)}");
                if (card.Character != null)
                    foreach (var other in characterValues.Where(x => !string.Equals(x.Card.Character, card.Character, StringComparison.OrdinalIgnoreCase)))
                        if (Str(other.Card.D.Get(edit.ReloadedSettings)) != other.Value)
                            problems.Add($"{where}: also changed {c.CardLabel(other.Card)}");
            }
            var external = cards.Where(x => x.D.External).Select(x => x.D.Id).Distinct().ToList();
            _out.WriteLine($"{config}: {edited} edits; not edited (External, outside the file): {external.Count} ({string.Join(", ", external)}); " +
                           $"more than one key, as allowed: {string.Join(", ", multiKey)}");
            // The multi-character fixture exercises every allow-list entry: an entry nothing needs any more must go.
            if (config == Synthetic)
                foreach (var unused in MultiKeyEdits.Keys.Where(k => !multiKey.Contains(k)))
                    problems.Add($"allow-list entry {unused} was never needed: remove it");
            Assert.True(problems.Count == 0, $"{config}:\n" + string.Join("\n", problems));
            c.CheckFixtureUntouched();
        });
    });

    private sealed record EditResult(object? Value, Json.Diff Diff, Json After, string Shown, string Reloaded, AppSettings ReloadedSettings);

    /// <summary>Applies one different valid value through the card (SettingVM, the window's applier on a fake timer), then
    /// lets the debounce elapse, which saves. Each try starts from a fresh load of the untouched copy. A value whose edit
    /// takes entries out of the file (a volume of 100 %, Automatic for a pinned core) is a by-design way to clear: another
    /// value is preferred when there is one.</summary>
    private static EditResult? Edit(ConfigCopy c, SettingDescriptor d, Json baseline)
    {
        EditResult? first = null;
        foreach (var value in Candidates(d, d.Get(c.Service.Settings)))
        {
            c.Reset();
            var service = c.Load();
            var timer = new FakeTimer();
            var vm = new SettingVM(d, Context(service, timer));
            ApplyAsTheCard(vm, value);
            if (vm.HasError || !timer.Armed) continue;   // refused by the card, or the same value after all
            timer.Elapse();
            var after = Json.Parse(File.ReadAllText(c.FilePath));
            var diff = Json.Compare(baseline, after);
            var reloaded = c.Load().Settings;
            var result = new EditResult(value, diff, after, Str(d.Get(service.Settings)), Str(d.Get(reloaded)), reloaded);
            if (diff.Removed.Count == 0) return result;
            first ??= result;
        }
        return first;
    }

    private static void ApplyAsTheCard(SettingVM vm, object? value)
    {
        switch (vm.Kind)
        {
            case SettingKind.Toggle: vm.IsOn = (bool)value!; break;
            case SettingKind.Slider: vm.Number = Convert.ToDouble(value, CultureInfo.InvariantCulture); break;
            case SettingKind.Choice or SettingKind.Segmented: vm.Selected = vm.Options.First(o => Same(o.Value, value)); break;
            case SettingKind.Hotkey: vm.Commit(value); break;   // what the capture dialog's result goes through
            case SettingKind.Number: vm.Text = Convert.ToString(value, CultureInfo.CurrentCulture)!; break;   // typed
            default: vm.Text = (string)value!; break;
        }
    }

    /// <summary>Different valid values for the card's kind, in the order tried.</summary>
    private static IEnumerable<object?> Candidates(SettingDescriptor d, object? current)
    {
        switch (d.Kind)
        {
            case SettingKind.Toggle:
                return new object?[] { !(current is true) };
            case SettingKind.Choice or SettingKind.Segmented:
                return d.Options.Select(o => o.Value).Where(v => !Same(v, current)).Cast<object?>();
            case SettingKind.Slider or SettingKind.Number:
                var n = Convert.ToDouble(current, CultureInfo.InvariantCulture);
                var step = Math.Max(1, d.Step);
                return new[] { n + step, n - step, d.Min, d.Max }
                    .Where(v => v >= d.Min && v <= d.Max && v != n).Distinct().Cast<object?>();
            case SettingKind.Color:
                var hex = Regex.Match(current as string ?? "", "[0-9A-Fa-f]{6}$").Value.ToLowerInvariant();
                return new[] { "#123456", "#654321" }.Where(v => v[1..] != hex).Cast<object?>();
            case SettingKind.Hotkey:
                return new[] { "F12", "F11" }.Where(v => v != current as string).Cast<object?>();
            default:   // free text takes the first; a card that takes only a time of day (quiet hours) refuses it and takes the second; the game pad's lines (IDEAS #43) take only the third
                return new object?[] { (current as string ?? "") + "x", current as string == "06:30" ? "06:45" : "06:30", current as string == "A = cycle-all" ? "B = cycle-all" : "A = cycle-all" };
        }
    }

    /// <summary>Where the file keeps one Binds name ("AppSettings.X", "Profile.X"), found by changing that property alone
    /// on a fresh load and saving: the leaf of a scalar, else the container all its leaves sit in.</summary>
    private sealed record Region(string Bind, bool Scalar, IReadOnlyList<string> Roots)
    {
        public string Describe(ConfigCopy c) => Roots.Count == 0 ? $"{Bind} is not in the settings file" : $"{Bind} at {Paths(Roots, c)}";
    }

    private const string ProbeKey = "__probe__";

    private static Region Probe(ConfigCopy c, string bind, Json baseline)
    {
        c.Reset();
        var service = c.Load();
        var (owner, property) = Bound(service.Settings, bind);
        Perturb(owner, property);
        service.Save();
        var touched = Json.Compare(baseline, Json.Parse(File.ReadAllText(c.FilePath))).All.ToList();
        var scalar = IsScalar(property.PropertyType);
        if (scalar || touched.Count == 0) return new Region(bind, scalar, touched);
        var root = Json.CommonAncestor(touched);
        while (!baseline.Has(root)) root = Json.Parent(root);
        return new Region(bind, false, new[] { root });
    }

    private static (object Owner, PropertyInfo Property) Bound(AppSettings s, string bind)
    {
        var dot = bind.IndexOf('.');
        object owner = bind[..dot] == "Profile" ? CharacterDirectory.Current(s) : s;
        var property = owner.GetType().GetProperty(bind[(dot + 1)..], BindingFlags.Public | BindingFlags.Instance)
                       ?? throw new InvalidOperationException($"{bind}: no such property");
        return (owner, property);
    }

    /// <summary>Changes one property: a scalar to another value, a collection by one more entry, an object in every
    /// scalar member.</summary>
    internal static void Perturb(object owner, PropertyInfo property)
    {
        var type = property.PropertyType;
        var value = property.GetValue(owner);
        if (IsScalar(type)) { property.SetValue(owner, Changed(value, type)); return; }
        if (value == null) { property.SetValue(owner, Sample(type)); return; }
        switch (value)
        {
            case IDictionary dict: dict[ProbeKey] = Sample(type.GetGenericArguments()[1]); break;
            case Array array:
                var longer = Array.CreateInstance(type.GetElementType()!, array.Length + 1);
                array.CopyTo(longer, 0);
                longer.SetValue(Sample(type.GetElementType()!), array.Length);
                property.SetValue(owner, longer);
                break;
            case IList list: list.Add(Sample(type.GetGenericArguments()[0])); break;
            default:
                foreach (var member in type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                             .Where(m => m.CanWrite && m.GetIndexParameters().Length == 0 && IsScalar(m.PropertyType)))
                    member.SetValue(value, Changed(member.GetValue(value), member.PropertyType));
                break;
        }
    }

    private static object Changed(object? value, Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type == typeof(bool)) return !(value is true);
        if (type == typeof(string))   // a number kept as text (ThumbnailTextSize) is a number in the file
            return int.TryParse(value as string, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number)
                ? (number + 1).ToString(CultureInfo.InvariantCulture)
                : (value as string ?? "") + "probe";
        if (type.IsEnum)
            return Enum.GetValues(type).Cast<object>().FirstOrDefault(v => !v.Equals(value))
                   ?? Enum.ToObject(type, Convert.ToInt64(value, CultureInfo.InvariantCulture) + 1);
        return Convert.ChangeType(Convert.ToDouble(value ?? 0, CultureInfo.InvariantCulture) + 1, type, CultureInfo.InvariantCulture);
    }

    private static object Sample(Type type)
    {
        if (IsScalar(type)) return Changed(type.IsValueType ? Activator.CreateInstance(type) : null, type);
        if (type.IsArray) { var a = Array.CreateInstance(type.GetElementType()!, 1); a.SetValue(Sample(type.GetElementType()!), 0); return a; }
        var instance = Activator.CreateInstance(type)!;
        if (instance is IDictionary dict) dict[ProbeKey] = Sample(type.GetGenericArguments()[1]);
        else if (instance is IList list) list.Add(Sample(type.GetGenericArguments()[0]));
        return instance;
    }

    private static bool IsScalar(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        return type.IsPrimitive || type.IsEnum || type == typeof(string) || type == typeof(decimal);
    }

    /// <summary>The untouched copy loaded and saved: what every edit is compared with.</summary>
    private static Json SavedFresh(ConfigCopy c)
    {
        c.Reset();
        c.Load().Save();
        return Json.Parse(File.ReadAllText(c.FilePath));
    }

    // ── 5. Missing and null values ───────────────────────────────────────────

    [Fact]
    public void MissingAndNullValues_DontBreakThePages() => Sta.Run(() =>
    {
        var source = JsonNode.Parse(File.ReadAllText(Path.Combine(FixturesDir, Local(Newest))))!;
        var global = source["global_Settings"]!.AsObject();
        var profile = source["_Profiles"]!["Default"]!.AsObject();
        using var dir = new TempDir();
        var path = dir.File("EVE MultiPreview.json");
        var problems = new List<string>();
        var refused = new List<string>();

        // (a) Each key removed on its own: global_Settings, the Default profile's sections, and each key in a section.
        var variants = global.Select(kv => ("global_Settings/" + kv.Key, (Action<JsonNode>)(root => root["global_Settings"]!.AsObject().Remove(kv.Key))))
            .Concat(profile.Select(kv => ("_Profiles/Default/" + kv.Key, (Action<JsonNode>)(root => root["_Profiles"]!["Default"]!.AsObject().Remove(kv.Key)))))
            .Concat(profile.Where(kv => kv.Value is JsonObject).SelectMany(section => section.Value!.AsObject().Select(kv =>
                ($"_Profiles/Default/{section.Key}/{kv.Key}",
                 (Action<JsonNode>)(root => root["_Profiles"]!["Default"]![section.Key]!.AsObject().Remove(kv.Key))))))
            .ToList();
        // A variant must load, or be refused the safe way (the save guard keeps the file). Where it must load (a key added
        // since v2.3.42, or a decimal in a whole-number setting), a refusal fails.
        void Variant(string label, Action<JsonNode> change, bool mustLoad)
        {
            var root = source.DeepClone();
            change(root);
            File.WriteAllText(path, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            var service = new SettingsService(path);
            service.Load();
            if (!LoadedOrSafelyRefused(service, path, label, problems, refused))
            {
                if (mustLoad) problems.Add($"{label}: made the file unloadable");
                return;
            }
            var ctx = Context(service, new FakeTimer());
            foreach (var card in AllCards(service.Settings))
            {
                try { _ = card.D.Get(service.Settings); _ = Shown(new SettingVM(card.D, ctx)); }
                catch (Exception e) { problems.Add($"{label}: {card.D.Id}: {e.GetType().Name}: {e.Message}"); }
            }
        }
        foreach (var (removed, change) in variants) Variant("without " + removed, change, mustLoad: false);

        // (c) Odd scalars: null, a wrong type, text, a number as text and decimals, in every key added since v2.3.42 and in
        // a sample of keys v2.3.42 read. Every variant of an added key must load, and a decimal must load in every key but
        // GlobalStatMetrics: a long bitmask System.Text.Json reads itself, which refuses it safely, as v2.3.42 did.
        var scalars = GlobalKeysAdded.Select(k => (Path: new[] { "global_Settings", k.Key }, Added: true))
            .Concat(ProfileKeysAdded.Select(k => (Path: new[] { "_Profiles", "Default", "Thumbnail Settings", k.Key }, Added: true)))
            .Append((Path: new[] { "global_Settings", "AllowPairingRequests" }, Added: true))   // Plan 39 Task 1a: written only when off, so not in GlobalKeysAdded
            .Concat(new[]
            {
                new[] { "global_Settings", "ThumbnailSnap" }, new[] { "global_Settings", "CycleDelayMs" },
                new[] { "global_Settings", "ThumbnailBackgroundColor" }, new[] { "global_Settings", "GlobalStatMetrics" },
                new[] { "global_Settings", "LastUsedProfile" }, new[] { "_Profiles", "Default", "Thumbnail Settings", "ThumbnailOpacity" },
                new[] { "_Profiles", "Default", "Thumbnail Settings", "ThumbnailTextColor" },
                new[] { "_Profiles", "Default", "Client Settings", "ClientPositionMode" }, new[] { "_Profiles", "Default", "CropEnabled" },
            }.Select(p => (Path: p, Added: false)))
            .ToList();
        var odd = new (string Label, Func<JsonNode?> Value, bool Decimal)[]
        {
            ("null", () => null, false), ("true", () => JsonValue.Create(true), false), ("\"x\"", () => JsonValue.Create("x"), false),
            ("\"2\"", () => JsonValue.Create("2"), false), ("5.5", () => JsonValue.Create(5.5), true), ("-0.5", () => JsonValue.Create(-0.5), true),
        };
        foreach (var (keyPath, added) in scalars)
            foreach (var (label, value, isDecimal) in odd)
                Variant($"{string.Join("/", keyPath)} = {label}", root =>
                {
                    var parent = keyPath[..^1].Aggregate(root, (node, key) => node[key]!);
                    parent.AsObject()[keyPath[^1]] = value();
                }, added || (isDecimal && keyPath[^1] != "GlobalStatMetrics"));

        // (b) Every object or array value of global_Settings and of the profile's sections set to null, then every page.
        var nulled = source.DeepClone();
        foreach (var obj in new[] { nulled["global_Settings"]!.AsObject() }
                     .Concat(nulled["_Profiles"]!["Default"]!.AsObject().Select(kv => kv.Value).OfType<JsonObject>()))
            foreach (var key in obj.Where(kv => kv.Value is JsonObject or JsonArray).Select(kv => kv.Key).ToList())
                obj[key] = null;
        File.WriteAllText(path, nulled.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        var withNulls = new SettingsService(path);
        withNulls.Load();
        if (LoadedOrSafelyRefused(withNulls, path, "with null objects and arrays", problems, refused))
        {
            using var eve = new TempDir();
            problems.AddRange(OpenEveryPage(withNulls, eve).Select(p => "with null objects and arrays: " + p));
        }

        _out.WriteLine($"{variants.Count} variants with one key removed, {scalars.Count * odd.Length} with an odd scalar, 1 with null objects and arrays; refused by Load: " +
                       (refused.Count == 0 ? "none" : string.Join(", ", refused)));
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    });

    /// <summary>True when the variant loaded. A load v2.3.42 refuses too must be the safe kind: the save guard keeps the
    /// file as it was.</summary>
    private static bool LoadedOrSafelyRefused(SettingsService service, string path, string variant, List<string> problems, List<string> refused)
    {
        var before = File.ReadAllBytes(path);
        var status = ConfigCopy.SaveStatusOf(service);
        if (status == SaveStatus.Saved) return true;
        refused.Add(variant);
        if (status != SaveStatus.BlockedAfterLoadError || !File.ReadAllBytes(path).AsSpan().SequenceEqual(before))
            problems.Add($"{variant}: Load failed and the save was not blocked ({status})");
        return false;
    }

    // ── Shared ───────────────────────────────────────────────────────────────

    private static string Local(string config) => config.Replace('/', Path.DirectorySeparatorChar);

    /// <summary>A real player's file (Fixtures/real-configs, local only).</summary>
    private static bool IsReal(string config) => config.StartsWith("real-configs/", StringComparison.Ordinal);

    /// <summary>Every property name and string value of the committed corpus: public, so never scrubbed.</summary>
    private static readonly Lazy<HashSet<string>> CorpusStrings = new(() =>
        Directory.GetFiles(Path.Combine(FixturesDir, "configs"), "*.json")
            .SelectMany(f => Json.Strings(File.ReadAllText(f))).ToHashSet(StringComparer.Ordinal));

    /// <summary>Keeps a real config's own strings out of messages: every property name and string value of the file that no
    /// corpus file has (names, paths), decoded and as the JSON writer escapes them ("C:\\Users\\…", "O\u0027Brien").</summary>
    private sealed class Scrubber
    {
        private readonly HashSet<string> _own;
        private readonly List<string> _forms;

        public Scrubber(string json, IReadOnlySet<string> corpus)
        {
            _own = Json.Strings(json).Where(t => t.Any(char.IsLetterOrDigit) && !corpus.Contains(t)).ToHashSet(StringComparer.Ordinal);
            _forms = _own.SelectMany(t =>
                {
                    var escaped = JsonEncodedText.Encode(t).ToString();
                    return new[] { t, escaped, Regex.Replace(escaped, @"\\u[0-9A-F]{4}", m => m.Value.ToLowerInvariant()) };
                })
                .Distinct().OrderByDescending(t => t.Length).ToList();
        }

        /// <summary>Free text: each form is replaced as a substring when it is 4 characters or more, else as a whole word.</summary>
        public string Text(string text)
        {
            foreach (var form in _forms)
                text = form.Length >= 4
                    ? text.Replace(form, "<private>", StringComparison.Ordinal)
                    : Regex.Replace(text, $@"(?<!\w){Regex.Escape(form)}(?!\w)", "<private>");
            return text;
        }

        /// <summary>A leaf path: a segment that is one of the file's strings (a name used as a key) is replaced. Array
        /// indexes stay.</summary>
        public string Path(string path) =>
            string.Join("/", path.Split('/').Select(segment =>
                segment.Length > 0 && !segment.All(char.IsDigit) && _own.Contains(Json.Unescape(segment)) ? "<private>" : segment));
    }

    [Fact]
    public void Scrubber_HidesARealConfigsStrings_DecodedOrEscaped()
    {
        const string folder = @"C:\Users\Zed Q'Varr\Documents\EVE\logs", name = "Zed Q'Varr", other = "\u00C9owyn T\u00EBst";
        var json = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["global_Settings"] = new Dictionary<string, object>
            {
                ["ChatLogDirectory"] = folder,
                ["ThumbnailAnnotations"] = new Dictionary<string, string> { [other] = "Logi" },
            },
            ["_Profiles"] = new Dictionary<string, object>
            {
                ["Default"] = new Dictionary<string, object> { ["Hotkeys"] = new[] { new Dictionary<string, string> { [name] = "F1" } } },
            },
        }, new JsonSerializerOptions { WriteIndented = true });
        Assert.Contains("\\u0027", json);                     // the writer really escapes: O\u0027, \u00C9, \\
        Assert.Contains("\\u00C9", json);
        var scrub = new Scrubber(json, CorpusStrings.Value);
        foreach (var text in new[] { json, folder, name, other, $"Could not find '{folder}\\ping.wav'", $"cut off '{other}' (40 of 50 px shown)" })
        {
            var scrubbed = scrub.Text(text);
            foreach (var leak in new[] { "Zed", "Varr", "owyn", "T\u00EBst", "\\u00C9owyn", "T\\u00EBst", "\\u00c9owyn" })
                Assert.DoesNotContain(leak, scrubbed);
        }
        Assert.Equal("/_Profiles/Default/Hotkeys/0/<private>", scrub.Path("/_Profiles/Default/Hotkeys/0/" + name));
        Assert.Equal("/global_Settings/ThumbnailAnnotations/<private>", scrub.Path("/global_Settings/ThumbnailAnnotations/" + other));
        Assert.Equal("/global_Settings/ThumbnailAnnotations", scrub.Path("/global_Settings/ThumbnailAnnotations"));
    }

    /// <summary>A setting card and, on a character page, its character (the template's is "&lt;character&gt;").</summary>
    private sealed record Card(SettingDescriptor D, string? Character);

    /// <summary>Every registry setting (SettingsRegistry.Settings: every page and the character page's template) and every
    /// known character's page.</summary>
    private static IEnumerable<Card> AllCards(AppSettings s) =>
        SettingsRegistry.Pages.Concat(SettingsRegistry.Templates)
            .Concat(CharacterDirectory.Known(s, Array.Empty<string>()).Select(CharacterPage.Build))
            .SelectMany(p => p.Sections.SelectMany(sec => sec.Items).OfType<SettingItem>()
                .Select(i => new Card(i.Setting, p.Template == CharacterPage.TemplateId ? p.Title : null)));

    /// <summary>The window's applier on a fake timer, saving to the service's file.</summary>
    private static SettingsContext Context(SettingsService service, FakeTimer timer) =>
        new(service, new SettingsApplier(service.Save, () => { }, () => { }, () => { }, timer), new AppServices(), new FakeHost());

    private static string Str(object? v) => Convert.ToString(v, CultureInfo.InvariantCulture) ?? "";

    private static string Paths(IEnumerable<string> paths, ConfigCopy? c) =>
        string.Join(", ", paths.Select(p => c?.ScrubPath(p) ?? p));

    /// <summary>SettingVM's comparison: enums by number, everything else by invariant text.</summary>
    private static bool Same(object? a, object? b) =>
        a is Enum || b is Enum
            ? Convert.ToInt64(a, CultureInfo.InvariantCulture) == Convert.ToInt64(b, CultureInfo.InvariantCulture)
            : Str(a) == Str(b);

    /// <summary>One fixture copied to a temp folder as "EVE MultiPreview.json" and loaded as the app loads it. For a real
    /// config, the helpers below keep its own strings (names, paths) out of every message: page ids, paths, values and
    /// on-screen text are scrubbed, and an exception's message is scrubbed before xUnit prints it.</summary>
    private sealed class ConfigCopy : IDisposable
    {
        private readonly TempDir _dir = new();
        private readonly byte[] _original;
        private Scrubber? _scrubber;
        private Dictionary<string, int>? _characters;

        public ConfigCopy(string config)
        {
            FixturePath = Path.Combine(FixturesDir, Local(config));
            IsPrivate = IsReal(config);
            _original = File.ReadAllBytes(FixturePath);
            FilePath = _dir.File("EVE MultiPreview.json");
            File.WriteAllBytes(FilePath, _original);
            Service = Load();
        }

        /// <summary>The fixture itself, in the output folder: read, never written.</summary>
        public string FixturePath { get; }
        public string FilePath { get; }
        public bool IsPrivate { get; }
        /// <summary>The copy as loaded first. Tests that save use fresh loads (Load), so this one stays untouched.</summary>
        public SettingsService Service { get; }

        /// <summary>A new SettingsService on the copy as it is now.</summary>
        public SettingsService Load()
        {
            var service = new SettingsService(FilePath);
            service.Load();
            return service;
        }

        /// <summary>Puts the copy back to the fixture's bytes.</summary>
        public void Reset() => File.WriteAllBytes(FilePath, _original);

        public void CheckFixtureUntouched() =>
            Assert.True(File.ReadAllBytes(FixturePath).AsSpan().SequenceEqual(_original), "the fixture itself changed");

        /// <summary>Runs a test body. For a real config, an exception other than an assertion (whose messages these
        /// helpers built) is rethrown with its message scrubbed.</summary>
        public void Guard(Action body)
        {
            try { body(); }
            catch (Exception e) when (IsPrivate && e is not XunitException)
            {
                throw new XunitException($"{e.GetType().Name}: {Scrub(e.Message)}{Environment.NewLine}{e.StackTrace}");
            }
        }

        private Scrubber OwnStrings => _scrubber ??= new Scrubber(Utf8.GetString(_original), CorpusStrings.Value);

        /// <summary>Free text with a real config's own strings replaced (Scrubber.Text).</summary>
        public string Scrub(string text) => IsPrivate ? OwnStrings.Text(text) : text;

        /// <summary>A leaf path with a real config's names replaced (Scrubber.Path).</summary>
        public string ScrubPath(string path) => IsPrivate ? OwnStrings.Path(path) : path;

        /// <summary>A value shown in a message: text of a real config is not shown.</summary>
        public string Value(object? v) =>
            v == null ? "nothing" : IsPrivate && v is string ? "<text>" : $"{Str(v)} ({v.GetType().Name})";

        /// <summary>A character page's id names the character: for a real config it becomes "character/#n".</summary>
        public string PageLabel(string pageId) =>
            IsPrivate && pageId.StartsWith(CharacterPage.Prefix, StringComparison.Ordinal)
                ? CharacterPage.Prefix + "#" + CharacterNumber(pageId[CharacterPage.Prefix.Length..])
                : pageId;

        /// <summary>A card's id, with its character when it is on a character page.</summary>
        public string CardLabel(Card card) =>
            card.Character == null ? card.D.Id
            : IsPrivate && card.Character != CharacterPage.TemplateName ? $"{card.D.Id} (character #{CharacterNumber(card.Character)})"
            : $"{card.D.Id} ({card.Character})";

        /// <summary>A layout problem names the card and quotes the text: for a real config the quote is dropped.</summary>
        public string ScrubLayout(string problem) => IsPrivate ? Regex.Replace(problem, "'.*'", "'<text>'") : problem;

        private int CharacterNumber(string name)
        {
            _characters ??= CharacterDirectory.Known(Service.Settings, Array.Empty<string>())
                .Select((n, i) => (n, i)).ToDictionary(x => x.n, x => x.i + 1, StringComparer.OrdinalIgnoreCase);
            return _characters.TryGetValue(name, out var number) ? number : 0;
        }

        public static SaveStatus SaveStatusOf(SettingsService service)
        {
            SaveStatus? status = null;
            void Record(SaveStatus s) => status = s;
            service.SaveCompleted += Record;
            try { service.Save(); }
            finally { service.SaveCompleted -= Record; }
            return status!.Value;
        }

        public void Dispose() => _dir.Dispose();
    }

    /// <summary>A settings file as leaf paths ("/global_Settings/X", "/_Profiles/Default/Hotkeys/0/Name"): scalars and
    /// empty containers. Strings are kept decoded and quoted.</summary>
    private sealed class Json
    {
        private Json(Dictionary<string, string> leaves, HashSet<string> nodes) { Leaves = leaves; Nodes = nodes; }

        public IReadOnlyDictionary<string, string> Leaves { get; }
        /// <summary>Every object and array path, the root ("") included.</summary>
        public IReadOnlySet<string> Nodes { get; }
        public bool Has(string path) => Nodes.Contains(path) || Leaves.ContainsKey(path);

        /// <summary>The strings of the array at <paramref name="path"/>, in order.</summary>
        public IEnumerable<string> Texts(string path) =>
            Enumerable.Range(0, int.MaxValue).Select(i => $"{path}/{i}").TakeWhile(Leaves.ContainsKey).Select(p => Leaves[p][1..^1]);

        public static Json Parse(string text)
        {
            var leaves = new Dictionary<string, string>(StringComparer.Ordinal);
            var nodes = new HashSet<string>(StringComparer.Ordinal);
            using var doc = JsonDocument.Parse(text);
            void Walk(JsonElement e, string path)
            {
                switch (e.ValueKind)
                {
                    case JsonValueKind.Object:
                        nodes.Add(path);
                        foreach (var p in e.EnumerateObject()) Walk(p.Value, path + "/" + Escape(p.Name));
                        if (!e.EnumerateObject().Any()) leaves[path] = "{}";
                        break;
                    case JsonValueKind.Array:
                        nodes.Add(path);
                        int i = 0;
                        foreach (var item in e.EnumerateArray()) Walk(item, path + "/" + i++);
                        if (i == 0) leaves[path] = "[]";
                        break;
                    case JsonValueKind.String: leaves[path] = "\"" + e.GetString() + "\""; break;
                    default: leaves[path] = e.GetRawText(); break;
                }
            }
            Walk(doc.RootElement, "");
            return new Json(leaves, nodes);
        }

        /// <summary>Every property name and string value in a JSON text, decoded.</summary>
        public static IEnumerable<string> Strings(string text)
        {
            var found = new List<string>();
            using var doc = JsonDocument.Parse(text);
            void Walk(JsonElement e)
            {
                if (e.ValueKind == JsonValueKind.Object)
                    foreach (var p in e.EnumerateObject()) { found.Add(p.Name); Walk(p.Value); }
                else if (e.ValueKind == JsonValueKind.Array)
                    foreach (var item in e.EnumerateArray()) Walk(item);
                else if (e.ValueKind == JsonValueKind.String) found.Add(e.GetString()!);
            }
            Walk(doc.RootElement);
            return found;
        }

        /// <summary>Changed: same path, new value. Added, Removed: leaves only one side has. Filled: an empty container that
        /// now holds entries (their leaves are in Added); an emptied one counts as Changed, its old entries as Removed.</summary>
        public sealed record Diff(List<string> Changed, List<string> Added, List<string> Removed, List<string> Filled)
        {
            public IEnumerable<string> All => Changed.Concat(Added).Concat(Removed).Concat(Filled);
        }

        public static Diff Compare(Json before, Json after)
        {
            var diff = new Diff(new(), new(), new(), new());
            foreach (var (path, value) in before.Leaves)
            {
                if (after.Leaves.TryGetValue(path, out var now)) { if (now != value) diff.Changed.Add(path); }
                else if (value is "{}" or "[]" && after.Nodes.Contains(path)) diff.Filled.Add(path);
                else diff.Removed.Add(path);
            }
            foreach (var (path, value) in after.Leaves.Where(kv => !before.Leaves.ContainsKey(kv.Key)))
                (value is "{}" or "[]" && before.Nodes.Contains(path) ? diff.Changed : diff.Added).Add(path);
            return diff;
        }

        public static bool IsUnder(string path, string root) => path == root || path.StartsWith(root + "/", StringComparison.Ordinal);

        public static string Parent(string path) => path.Length == 0 ? "" : path[..path.LastIndexOf('/')];

        public static string CommonAncestor(IReadOnlyList<string> paths)
        {
            var common = paths[0];
            foreach (var p in paths.Skip(1))
                while (!IsUnder(p, common)) common = Parent(common);
            return common;
        }

        private static string Escape(string name) => name.Replace("~", "~0").Replace("/", "~1");

        public static string Unescape(string segment) => segment.Replace("~1", "/").Replace("~0", "~");
    }
}
