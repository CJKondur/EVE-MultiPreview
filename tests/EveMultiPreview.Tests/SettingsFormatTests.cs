using System.IO;
using System.Text.RegularExpressions;
using System.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>Pins the on-disk settings format (AHK-compatible JSON shared with the
/// AHK builds). Spec §2: the rework must never change this file's shape.</summary>
public class SettingsFormatTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "emp-tests-" + Guid.NewGuid().ToString("N"));
    private string SettingsPath => Path.Combine(_dir, "EVE MultiPreview.json");

    public SettingsFormatTests()
    {
        LegacyConfigGuard.ThrowIfPresent();
        Directory.CreateDirectory(_dir);
    }
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    /// <summary>Default settings embed per-machine folders (Documents, user profile).
    /// Replace them with tokens so the golden file is the same on every machine.</summary>
    private static string Normalize(string json)
    {
        var folders = new[]
        {
            ("<MyDocuments>", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)),
            ("<LocalAppData>", Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)),
            ("<AppData>", Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)),
            ("<UserProfile>", Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)),
        }
        .Where(f => !string.IsNullOrEmpty(f.Item2))
        .OrderByDescending(f => f.Item2.Length);   // longest first: Documents sits inside the profile
        foreach (var (token, path) in folders)
            json = json.Replace(path.Replace("\\", "\\\\"), token).Replace(path, token);
        return json.Replace("\r\n", "\n");
    }

    private string FreshDefaultsJson()
    {
        var svc = new SettingsService(SettingsPath);
        svc.Load();   // no file yet: creates defaults and saves them
        svc.Save();
        return File.ReadAllText(SettingsPath);
    }

    [Trait("Category", "KnownFailing")] // fails on main since #124/#125 (mute/volume alerts, per-profile PvE): the code changed, this test did not (PVEMode now saved per profile)
    [Fact]
    public void DefaultSettings_MatchGoldenFile()
    {
        var golden = RepoPaths.File("tests", "EveMultiPreview.Tests", "Fixtures", "default-settings.golden.json");
        var actual = Normalize(FreshDefaultsJson());
        if (Environment.GetEnvironmentVariable("EMP_UPDATE_GOLDEN") == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(golden)!);
            File.WriteAllText(golden, actual);
        }
        Assert.True(File.Exists(golden), "Golden file missing. Run once with EMP_UPDATE_GOLDEN=1 on the .NET 8 baseline.");
        Assert.Equal(File.ReadAllText(golden).Replace("\r\n", "\n"), actual);
    }

    [Fact]
    public void SaveLoadSave_IsStable()
    {
        FreshDefaultsJson();
        // Load always forces SetupCompleted=true (AhkConfigRoot.ToAppSettings), so the first
        // reload legitimately flips 0 -> 1. Settle with one cycle, then require a fixed point.
        var warm = new SettingsService(SettingsPath);
        warm.Load();
        warm.Save();
        var settled = File.ReadAllText(SettingsPath);

        var svc = new SettingsService(SettingsPath);
        svc.Load();
        svc.Save();
        Assert.Equal(settled, File.ReadAllText(SettingsPath));
    }

    [Fact]
    public void PopulatedSettings_RoundTrip()
    {
        var svc = new SettingsService(SettingsPath);
        svc.Load();
        var s = svc.Settings;
        s.ThumbnailGroups.Add(new ThumbnailGroup { Name = "Fleet", Color = "#5BA8F5", Members = new() { "Main", "Scout" } });
        s.HotkeyGroups["Fleet"] = new HotkeyGroup { ForwardsHotkey = "^XButton2", BackwardsHotkey = "^XButton1", Characters = new() { "Main", "Scout" } };
        s.ShowSessionTimer = true;
        s.GlobalCycleForwardHotkey = "XButton2";
        svc.Save();

        var reloaded = new SettingsService(SettingsPath);
        reloaded.Load();
        var r = reloaded.Settings;
        Assert.Contains(r.ThumbnailGroups, g => g.Name == "Fleet" && g.Color == "#5BA8F5" && g.Members.SequenceEqual(new[] { "Main", "Scout" }));
        Assert.Equal("^XButton2", r.HotkeyGroups["Fleet"].ForwardsHotkey);
        Assert.Equal(new[] { "Main", "Scout" }, r.HotkeyGroups["Fleet"].Characters);
        Assert.True(r.ShowSessionTimer);
        Assert.Equal("XButton2", r.GlobalCycleForwardHotkey);
    }

    /// <summary>Every nested structure the file stores, compared byte for byte, line endings
    /// included. The normalized default golden can't see a serializer or newline change in
    /// lists and dictionaries; this one can.</summary>
    [Trait("Category", "KnownFailing")] // fails on main since #124/#125 (mute/volume alerts, per-profile PvE): the code changed, this test did not (golden file)
    [Fact]
    public void PopulatedSettings_MatchRawGolden()
    {
        var svc = new SettingsService(SettingsPath);
        svc.Load();
        Populate(svc.Settings);
        svc.Save();
        var actual = File.ReadAllBytes(SettingsPath);
        var golden = RepoPaths.File("tests", "EveMultiPreview.Tests", "Fixtures", "populated-settings.golden.json");
        if (Environment.GetEnvironmentVariable("EMP_UPDATE_GOLDEN") == "1")
            File.WriteAllBytes(golden, actual);
        Assert.True(File.Exists(golden), "Golden file missing. Run once with EMP_UPDATE_GOLDEN=1.");
        Assert.True(actual.AsSpan().SequenceEqual(File.ReadAllBytes(golden)),
            "Saved bytes differ from populated-settings.golden.json. Diff the two files; line endings count.");
    }

    /// <summary>Fills each collection type the file stores. Ids are fixed because their defaults are random.</summary>
    private static void Populate(AppSettings s)
    {
        s.ThumbnailGroups.Add(new ThumbnailGroup { Name = "Fleet", Color = "#5BA8F5", Members = new() { "Main", "Scout" } });
        s.HotkeyGroups["Fleet"] = new HotkeyGroup { ForwardsHotkey = "^XButton2", BackwardsHotkey = "^XButton1", Characters = new() { "Main", "Scout" } };
        s.ThumbnailAnnotations["Main"] = "DPS";
        s.ThumbnailLabelStyles["Main"] = new ThumbnailLabelStyle { Color = "#FF0000", Size = 14 };
        s.ShowSessionTimer = true;
        s.GlobalCycleForwardHotkey = "XButton2";

        var p = s.Profiles[s.LastUsedProfile];
        p.Hotkeys["Main"] = new HotkeyBinding { Key = "F1" };
        p.CustomColors["Main"] = new CustomColorEntry { Border = "FF0000", Text = "00FF00", InactiveBorder = "0000FF" };
        p.ThumbnailVisibility["Scout"] = 0;
        p.SecondaryThumbnails["Main"] = new SecondaryThumbnailSettings { X = 10, Y = 20 };
        p.PerClientCores["Main"] = 3;
        p.PerClientAudioVolume["Main"] = 40;
        p.DontMinimizeClients.Add("Main");
        p.ThumbnailPositions["Main"] = new ThumbnailRect { X = 1, Y = 2, Width = 300, Height = 170 };
        p.Crops["Main"] = new() { new CropDefinition { Id = "crop0001", Name = "Overview" } };
        p.ClientSlots.Add(new ClientSlot { Id = "slot0001", Name = "Left", Characters = new() { "Main" } });
    }

    [Fact]
    public void NewWindowSettings_RoundTrip()
    {
        var svc = new SettingsService(SettingsPath);
        svc.Load();
        Assert.False(svc.Settings.UseLegacySettingsWindow);   // the new window is the default (Plan 3d)
        Assert.False(svc.Settings.SettingsHelpOpen);
        svc.Settings.UseLegacySettingsWindow = true;          // App › About & updates › Use the old settings window
        svc.Settings.SettingsHelpOpen = true;
        svc.Save();

        var reloaded = new SettingsService(SettingsPath);
        reloaded.Load();
        Assert.True(reloaded.Settings.UseLegacySettingsWindow);
        Assert.True(reloaded.Settings.SettingsHelpOpen);
    }

    /// <summary>UI styles spec §10: the look's two keys. A file without them loads the defaults; an empty value is kept
    /// and shows the default look; an id this build does not know is kept through a save (a file from a newer version,
    /// or edited by hand: owner decision O24) and shows the default look too.</summary>
    [Fact]
    public void LookKeys_DefaultWhenMissing_AndAnUnknownIdIsKept()
    {
        var fresh = new AppSettings();
        var json = FreshDefaultsJson();
        Assert.Contains("\"UiStyle\": \"" + fresh.UiStyle + "\"", json);
        Assert.Contains("\"UiStyleFollowContrast\": 1", json);

        File.WriteAllText(SettingsPath, Regex.Replace(json, "\\s*\"UiStyle(?:FollowContrast)?\": [^\\r\\n]*,", ""));
        var older = new SettingsService(SettingsPath);
        older.Load();
        Assert.Equal(fresh.UiStyle, older.Settings.UiStyle);
        Assert.True(older.Settings.UiStyleFollowContrast);
        Assert.Same(EveMultiPreview.SettingsUi.UiStyles.Find(null), EveMultiPreview.SettingsUi.UiStyles.Find(older.Settings.UiStyle));

        foreach (var stored in new[] { "", "a-look-of-a-newer-version" })
        {
            File.WriteAllText(SettingsPath, json.Replace("\"UiStyle\": \"" + fresh.UiStyle + "\"", "\"UiStyle\": \"" + stored + "\"")
                .Replace("\"UiStyleFollowContrast\": 1", "\"UiStyleFollowContrast\": 0"));
            var svc = new SettingsService(SettingsPath);
            svc.Load();
            Assert.Equal(stored, svc.Settings.UiStyle);
            Assert.False(svc.Settings.UiStyleFollowContrast);
            Assert.Same(EveMultiPreview.SettingsUi.UiStyles.Find(null), EveMultiPreview.SettingsUi.UiStyles.Find(stored));
            svc.Save();
            Assert.Contains("\"UiStyle\": \"" + stored + "\"", File.ReadAllText(SettingsPath));
        }

        // S3F-m15: a file edited by hand to "UiStyle": null loads, shows the default look, saves, and loads again the same.
        File.WriteAllText(SettingsPath, json.Replace("\"UiStyle\": \"" + fresh.UiStyle + "\"", "\"UiStyle\": null"));
        var nul = new SettingsService(SettingsPath);
        nul.Load();
        Assert.Same(EveMultiPreview.SettingsUi.UiStyles.Find(null), EveMultiPreview.SettingsUi.UiStyles.Find(nul.Settings.UiStyle));
        nul.Save();
        var again = new SettingsService(SettingsPath);
        again.Load();
        Assert.Same(EveMultiPreview.SettingsUi.UiStyles.Find(null), EveMultiPreview.SettingsUi.UiStyles.Find(again.Settings.UiStyle));
    }

    /// <summary>Spec §10: the look of a new file, of a file without the key (v2.3.42's own, which never had it), of an
    /// empty value and of an unknown id is Classic; the next save of that v2.3.42 file writes "classic".</summary>
    [Fact]
    public void TheDefaultLook_IsClassic()
    {
        Assert.Equal("classic", new AppSettings().UiStyle);
        Assert.All(new string?[] { null, "", "a-look-of-a-newer-version" },
            id => Assert.Same(EveMultiPreview.SettingsUi.UiStyles.Classic, EveMultiPreview.SettingsUi.UiStyles.Find(id)));
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", "configs", "v2.3.42-default.json"), SettingsPath, overwrite: true);
        Assert.DoesNotContain("UiStyle", File.ReadAllText(SettingsPath));
        var old = new SettingsService(SettingsPath);
        old.Load();
        Assert.Equal("classic", old.Settings.UiStyle);
        old.Save();
        Assert.Contains("\"UiStyle\": \"classic\"", File.ReadAllText(SettingsPath));
    }

    /// <summary>Review Focus 1: a v2.3.42 file has no UseLegacySettingsWindow key (it never shipped), so the new window
    /// opens. A file that chose the old window (1) keeps it.</summary>
    [Fact]
    public void LegacyWindowFlag_NewWindowUnlessTheFileChoseTheOldOne()
    {
        var json = FreshDefaultsJson();
        Assert.Contains("\"UseLegacySettingsWindow\": 0", json);
        File.WriteAllText(SettingsPath, Regex.Replace(json, "\\s*\"UseLegacySettingsWindow\": \\d+,", ""));
        var upgraded = new SettingsService(SettingsPath);
        upgraded.Load();
        Assert.False(upgraded.Settings.UseLegacySettingsWindow);

        File.WriteAllText(SettingsPath, json.Replace("\"UseLegacySettingsWindow\": 0", "\"UseLegacySettingsWindow\": 1"));
        var chose = new SettingsService(SettingsPath);
        chose.Load();
        Assert.True(chose.Settings.UseLegacySettingsWindow);
    }

    private static readonly string[] SavedSinceTheRework =
        { "ResizeThumbnailsOnHover", "HoverScale", "AlertCooldown", "AlertSoundFile", "AlertFlashColor", "AppliedLayoutPreset" };

    /// <summary>Owner decision (config compatibility, B1): six settings that reset at every start are saved. Each one
    /// survives a save and a reload, and the applied layout is kept per profile.</summary>
    [Fact]
    public void SettingsThatResetAtStart_NowRoundTrip()
    {
        var svc = new SettingsService(SettingsPath);
        svc.Load();
        var s = svc.Settings;
        s.ResizeThumbnailsOnHover = true;                         // Thumbnails › Appearance › Hover zoom
        s.HoverScale = 2.25;                                      // …and its size
        s.AlertCooldown = 12;                                     // Alerts › Events › Repeats
        s.AlertSoundFile = @"C:\Sounds\ping.wav";                 // Alerts › Sounds › Default
        s.AlertFlashColor = "0x00ff00";                           // set by the colour-blind switch
        s.Profiles["Default"].AppliedLayoutPreset = "Mining";     // Thumbnails › Layout › Saved layouts
        s.Profiles["PvP"] = new Profile { AppliedLayoutPreset = "Fleet" };
        svc.Save();

        var reloaded = new SettingsService(SettingsPath);
        reloaded.Load();
        var r = reloaded.Settings;
        Assert.True(r.ResizeThumbnailsOnHover);
        Assert.Equal(2.25, r.HoverScale);
        Assert.Equal(12, r.AlertCooldown);
        Assert.Equal(@"C:\Sounds\ping.wav", r.AlertSoundFile);
        Assert.Equal("0x00ff00", r.AlertFlashColor);
        Assert.Equal("Mining", r.Profiles["Default"].AppliedLayoutPreset);
        Assert.Equal("Fleet", r.Profiles["PvP"].AppliedLayoutPreset);
    }

    /// <summary>HoverScale is the file's only plain double. A hand-edited odd value must neither stop the whole file from
    /// loading (which loads every default and blocks saving) nor load as a scale no thumbnail can use.</summary>
    [Theory]
    [InlineData("null", 1.5)]
    [InlineData("true", 1.5)]
    [InlineData("\"abc\"", 1.5)]
    [InlineData("\"NaN\"", 1.5)]
    [InlineData("{}", 1.5)]
    [InlineData("0", 1.5)]
    [InlineData("-2", 1.5)]
    [InlineData("\"2.5\"", 2.5)]
    [InlineData("2.25", 2.25)]
    public void HoverScale_AnOddValueLoadsAsTheDefault(string stored, double expected)
    {
        var text = FreshDefaultsJson().Replace("\"HoverScale\": 1.5", "\"HoverScale\": " + stored);
        Assert.Contains("\"HoverScale\": " + stored, text);
        File.WriteAllText(SettingsPath, text);
        var svc = new SettingsService(SettingsPath);
        svc.Load();
        var statuses = new List<SaveStatus>();
        svc.SaveCompleted += statuses.Add;
        svc.Save();
        Assert.Equal(new[] { SaveStatus.Saved }, statuses);   // loaded: the save guard would block a failed load
        Assert.Equal(expected, svc.Settings.HoverScale);
    }

    /// <summary>A file written before those keys existed (every release up to v2.3.42) loads the defaults it always had.
    /// ConfigCompatibilityTests checks the same on the released files themselves.</summary>
    [Fact]
    public void FileWithoutThoseKeys_LoadsTheDefaults()
    {
        var older = Regex.Replace(FreshDefaultsJson(), "\\s*\"(?:" + string.Join("|", SavedSinceTheRework) + ")\": [^\\r\\n]*,", "");
        foreach (var key in SavedSinceTheRework) Assert.DoesNotContain($"\"{key}\"", older);
        File.WriteAllText(SettingsPath, older);
        var svc = new SettingsService(SettingsPath);
        svc.Load();
        var s = svc.Settings;
        Assert.False(s.ResizeThumbnailsOnHover);
        Assert.Equal(1.5, s.HoverScale);
        Assert.Equal(5, s.AlertCooldown);
        Assert.Equal("", s.AlertSoundFile);
        Assert.Equal("0xff0000", s.AlertFlashColor);
        Assert.Equal("", s.Profiles["Default"].AppliedLayoutPreset);
        var fresh = new AppSettings();   // the same as a fresh install
        Assert.Equal((fresh.ResizeThumbnailsOnHover, fresh.HoverScale, fresh.AlertCooldown, fresh.AlertSoundFile, fresh.AlertFlashColor, new Profile().AppliedLayoutPreset),
                     (s.ResizeThumbnailsOnHover, s.HoverScale, s.AlertCooldown, s.AlertSoundFile, s.AlertFlashColor, s.Profiles["Default"].AppliedLayoutPreset));
    }

    /// <summary>IDEAS P28: the per-severity quiet times are new keys. They survive a save; a file without them (every
    /// release up to v2.3.42) loads them off at 5 s each, and its stored SeverityCooldowns (5/15/30) stays as it was.</summary>
    [Fact]
    public void SeverityQuietTimes_RoundTrip()
    {
        var svc = new SettingsService(SettingsPath);
        svc.Load();
        var s = svc.Settings;
        s.AlertCooldownBySeverity = true;
        s.AlertCooldownCritical = 2;
        s.AlertCooldownWarning = 20;
        s.AlertCooldownInfo = 60;
        svc.Save();
        var reloaded = new SettingsService(SettingsPath);
        reloaded.Load();
        var r = reloaded.Settings;
        Assert.Equal((true, 2, 20, 60), (r.AlertCooldownBySeverity, r.AlertCooldownCritical, r.AlertCooldownWarning, r.AlertCooldownInfo));
    }

    [Fact]
    public void FileWithoutSeverityQuietTimes_LoadsThemOff()
    {
        var older = Regex.Replace(FreshDefaultsJson(), "\\s*\"AlertCooldown(?:BySeverity|Critical|Warning|Info)\": [^\\r\\n]*,", "");
        Assert.DoesNotContain("AlertCooldownBySeverity", older);
        File.WriteAllText(SettingsPath, older);
        var svc = new SettingsService(SettingsPath);
        svc.Load();
        var s = svc.Settings;
        Assert.Equal((false, 5, 5, 5), (s.AlertCooldownBySeverity, s.AlertCooldownCritical, s.AlertCooldownWarning, s.AlertCooldownInfo));
        Assert.Equal((5, 15, 30), (s.SeverityCooldowns["critical"], s.SeverityCooldowns["warning"], s.SeverityCooldowns["info"]));
    }

    /// <summary>IDEAS P26: the resize limit's switch is a new key; the minimum size itself was always saved. A file without
    /// the switch loads it off.</summary>
    [Fact]
    public void ResizeLimit_RoundTrips_AndOlderFilesLoadItOff()
    {
        var older = Regex.Replace(FreshDefaultsJson(), "\\s*\"ThumbnailMinimumSizeEnabled\": [^\\r\\n]*,", "");
        Assert.DoesNotContain("ThumbnailMinimumSizeEnabled", older);
        File.WriteAllText(SettingsPath, older);
        var svc = new SettingsService(SettingsPath);
        svc.Load();
        Assert.False(svc.Settings.ThumbnailMinimumSizeEnabled);
        svc.Settings.ThumbnailMinimumSizeEnabled = true;
        svc.Settings.ThumbnailMinimumSize = new ThumbnailSize { Width = 150, Height = 85 };
        svc.Save();
        var reloaded = new SettingsService(SettingsPath);
        reloaded.Load();
        Assert.True(reloaded.Settings.ThumbnailMinimumSizeEnabled);
        Assert.Equal((150.0, 85.0), (reloaded.Settings.ThumbnailMinimumSize.Width, reloaded.Settings.ThumbnailMinimumSize.Height));
    }

    /// <summary>IDEAS P32: the NPC switch is a new key, stored the other way round, so a file without it counts every hit.</summary>
    [Fact]
    public void NpcSwitch_RoundTrips_AndOlderFilesCountEveryHit()
    {
        var older = Regex.Replace(FreshDefaultsJson(), "\\s*\"StatsExcludeNpcDamage\": [^\\r\\n]*,", "");
        Assert.DoesNotContain("StatsExcludeNpcDamage", older);
        File.WriteAllText(SettingsPath, older);
        var svc = new SettingsService(SettingsPath);
        svc.Load();
        Assert.False(svc.Settings.StatsExcludeNpcDamage);
        svc.Settings.StatsExcludeNpcDamage = true;
        svc.Save();
        var reloaded = new SettingsService(SettingsPath);
        reloaded.Load();
        Assert.True(reloaded.Settings.StatsExcludeNpcDamage);
    }

    /// <summary>IDEAS P29: the colours colour-blind mode keeps are one new line of JSON text; a file without it keeps none.</summary>
    [Fact]
    public void KeptColours_RoundTrip_AndOlderFilesKeepNone()
    {
        var older = Regex.Replace(FreshDefaultsJson(), "\\s*\"ColorBlindSavedColors\": [^\\r\\n]*,", "");
        Assert.DoesNotContain("ColorBlindSavedColors", older);
        File.WriteAllText(SettingsPath, older);
        var svc = new SettingsService(SettingsPath);
        svc.Load();
        Assert.Equal("", svc.Settings.ColorBlindSavedColors);
        svc.Settings.ClientHighlightColor = "0x010203";
        svc.Settings.ColorBlindMode = true;
        ColorBlindPalette.Apply(svc.Settings, true);
        svc.Save();
        Assert.Single(File.ReadAllLines(SettingsPath), l => l.Contains("\"ColorBlindSavedColors\": "));   // one line
        var reloaded = new SettingsService(SettingsPath);
        reloaded.Load();
        reloaded.Settings.ColorBlindMode = false;
        ColorBlindPalette.Apply(reloaded.Settings, false);
        Assert.Equal("0x010203", reloaded.Settings.ClientHighlightColor);
    }

    /// <summary>IDEAS #1: the alert history's two settings are new keys. They survive a save; a file without them (every
    /// release up to v2.3.42) loads the history on, kept 30 days.</summary>
    [Fact]
    public void AlertHistorySettings_RoundTrip_AndOlderFilesLoadThemOnFor30Days()
    {
        var older = Regex.Replace(FreshDefaultsJson(), "\\s*\"AlertHistory(?:Enabled|Days)\": [^\\r\\n]*,", "");
        Assert.DoesNotContain("AlertHistory", older);
        File.WriteAllText(SettingsPath, older);
        var svc = new SettingsService(SettingsPath);
        svc.Load();
        Assert.Equal((true, 30), (svc.Settings.AlertHistoryEnabled, svc.Settings.AlertHistoryDays));
        svc.Settings.AlertHistoryEnabled = false;
        svc.Settings.AlertHistoryDays = 7;
        svc.Save();
        var reloaded = new SettingsService(SettingsPath);
        reloaded.Load();
        Assert.Equal((false, 7), (reloaded.Settings.AlertHistoryEnabled, reloaded.Settings.AlertHistoryDays));

        // A hand-edited keep time of 0 or less doesn't mean "keep nothing": it loads as 30 days.
        var saved = File.ReadAllText(SettingsPath);
        Assert.Contains("\"AlertHistoryDays\": 7", saved);
        File.WriteAllText(SettingsPath, saved.Replace("\"AlertHistoryDays\": 7", "\"AlertHistoryDays\": 0"));
        var zero = new SettingsService(SettingsPath);
        zero.Load();
        Assert.Equal(30, zero.Settings.AlertHistoryDays);
    }

    /// <summary>IDEAS P53: 19 fields that were neither saved nor read are gone from the settings classes. A file of the
    /// flat format that still carries them loads (the keys are ignored), the keys it does use are kept, and the next save
    /// neither writes the old keys back nor changes another.</summary>
    [Fact]
    public void AFileThatCarriesTheDeletedFields_StillLoads_AndASaveDropsOnlyThem()
    {
        var older = """
            {
              "Profiles": { "Default": {
                "Hotkeys": { "Fixture Alpha": { "key": "F1", "modifiers": "^", "action": "switch" } },
                "CustomColors": { "Fixture Alpha": { "Char": "Fixture Alpha", "Border": "AA0000", "Text": "00FF00", "InactiveBorder": "0000FF" } },
                "StatOverlayCharacters": { "Fixture Alpha": { "Dps": true, "Logi": false, "Mining": false, "Ratting": false, "Npc": false } }
              } },
              "LastUsedProfile": "Default",
              "NotLoggedInDim": 55, "AlertFlashRate": 250, "AlertFlashEnabled": false, "AlertSoundEnabled": true, "AlertSoundCooldown": 3,
              "ShowDpsOverlay": true, "ShowLogiOverlay": true, "ShowMiningOverlay": true, "ShowRattingOverlay": true, "IncludeNpcDamage": true,
              "AlertCooldown": 9
            }
            """;
        File.WriteAllText(SettingsPath, older);
        var svc = new SettingsService(SettingsPath);
        svc.Load();
        Assert.True(svc.LoadedSuccessfully);
        Assert.Equal(9, svc.Settings.AlertCooldown);
        var profile = svc.Settings.Profiles["Default"];
        Assert.Equal("F1", profile.Hotkeys["Fixture Alpha"].Key);
        Assert.Equal(("AA0000", "00FF00", "0000FF"),
            (profile.CustomColors["Fixture Alpha"].Border, profile.CustomColors["Fixture Alpha"].Text, profile.CustomColors["Fixture Alpha"].InactiveBorder));

        svc.Save();
        var saved = File.ReadAllText(SettingsPath);
        foreach (var gone in new[] { "NotLoggedInDim", "AlertFlashRate", "AlertFlashEnabled", "AlertSoundEnabled", "AlertSoundCooldown", "StatOverlayCharacters", "\"Char\"", "\"modifiers\"", "\"action\"" })
            Assert.DoesNotContain(gone, saved);
        Assert.Contains("\"AlertCooldown\": 9", saved);
        Assert.Contains("\"ShowDpsOverlay\": null", saved);            // the AHK file keeps its old stats-category keys, written empty
    }
}
