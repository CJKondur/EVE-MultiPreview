using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using EveMultiPreview.Models;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>Coming back from an older version. v2.3.42 saves when it exits and drops the settings it doesn't know, so
/// its file beside the exe is newer and different although the player changed nothing there. The pairs in
/// Fixtures/configs are a release's file and what the real v2.3.42 wrote after loading it (ConfigCompatibilityTests
/// uses the same pairs); the real-configs folder is never read here. Every file is a copy in a temp folder.</summary>
public class OlderVersionRoundTripTests : IDisposable
{
    private const string Synthetic = "synthetic-multichar";
    private static readonly DateTime Now = new(2026, 10, 9, 14, 2, 0);

    private readonly TempDir _t = new();
    public void Dispose() => _t.Dispose();

    /// <summary>The active settings file (the settings folder's), and the older version's file beside the exe.</summary>
    private string Active => _t.File(AppPaths.SettingsFileName);
    private string Other => Path.Combine(_t.Path, "exe", AppPaths.SettingsFileName);

    private static string Configs => Path.Combine(ConfigCompatibilityTests.FixturesDir, "configs");

    /// <summary>The name of every committed pair: ‹name›.json with ‹name›.v2.3.42-saved.json next to it.</summary>
    public static IEnumerable<object[]> Pairs() =>
        Directory.GetFiles(Configs, "*" + ConfigCompatibilityTests.SavedSuffix)
            .Select(f => Path.GetFileName(f)[..^ConfigCompatibilityTests.SavedSuffix.Length])
            .Where(name => File.Exists(Path.Combine(Configs, name + ".json")))
            .OrderBy(name => name, StringComparer.Ordinal)
            .Select(name => new object[] { name });

    /// <summary>The active file is this build's own save of the release's file (after <paramref name="changeActive"/>);
    /// the other file is what v2.3.42 saved (after <paramref name="changeOther"/>), dated later.</summary>
    private void Arrange(string name, Action<JsonObject>? changeOther = null, Action<AppSettings>? changeActive = null)
    {
        File.Copy(Path.Combine(Configs, name + ".json"), Active);
        var svc = new SettingsService(Active);
        svc.Load();
        Assert.True(svc.LoadedSuccessfully, name + " didn't load");
        changeActive?.Invoke(svc.Settings);
        svc.Save();
        File.SetLastWriteTimeUtc(Active, new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc));

        Directory.CreateDirectory(Path.GetDirectoryName(Other)!);
        var saved = File.ReadAllBytes(Path.Combine(Configs, name + ConfigCompatibilityTests.SavedSuffix));
        if (changeOther == null) File.WriteAllBytes(Other, saved);
        else
        {
            var root = JsonNode.Parse(saved)!.AsObject();
            changeOther(root);
            File.WriteAllText(Other, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        }
        File.SetLastWriteTimeUtc(Other, new DateTime(2026, 10, 5, 0, 0, 0, DateTimeKind.Utc));
    }

    private static JsonObject Global(JsonObject root) => root["global_Settings"]!.AsObject();
    private static JsonObject Profile(JsonObject root, string name = "Default") => root["_Profiles"]![name]!.AsObject();

    /// <summary>Switches a 0/1 setting the other way: a change the player made in the older version.</summary>
    private static void Flip(JsonObject obj, string key) => obj[key] = obj[key]!.GetValue<int>() == 0 ? 1 : 0;

    [Theory]
    [MemberData(nameof(Pairs))]
    public void NothingChangedInTheOlderVersion_IsNotAsked(string name)
    {
        Arrange(name);

        // A really different, newer file: only the structural compare can call it unchanged.
        Assert.False(File.ReadAllBytes(Other).AsSpan().SequenceEqual(File.ReadAllBytes(Active)));
        Assert.True(File.GetLastWriteTimeUtc(Other) > File.GetLastWriteTimeUtc(Active));
        Assert.True(SettingsHome.OnlyLacksNewerSettings(File.ReadAllText(Active), File.ReadAllText(Other)));
        Assert.Null(SettingsHome.NewerOther(Active, Other));
    }

    [Theory]
    [MemberData(nameof(Pairs))]
    public void AValueChangedInTheOlderVersion_IsAsked(string name)
    {
        Arrange(name, other => Flip(Global(other), "ThumbnailSnap"));

        Assert.Equal(Other, SettingsHome.NewerOther(Active, Other));
    }

    /// <summary>Each change on its own, in the file with characters, hotkeys, groups and two profiles. A key missing
    /// from global_Settings or a profile's "Thumbnail Settings" is the only difference that isn't a change.</summary>
    [Theory]
    [InlineData("a value in a profile's Thumbnail Settings")]
    [InlineData("a value inside a dictionary of global_Settings")]
    [InlineData("a character's thumbnail position removed")]
    [InlineData("a hotkey entry removed")]
    [InlineData("a hotkey group removed")]
    [InlineData("a profile removed")]
    [InlineData("a profile added")]
    [InlineData("a key of Client Settings removed")]
    [InlineData("a whole section of a profile removed")]
    [InlineData("an entry of a dictionary in global_Settings removed")]
    [InlineData("a key added to Thumbnail Settings")]
    [InlineData("global_Settings is not an object")]
    public void ARealChangeInTheOlderVersion_IsAsked(string change)
    {
        Arrange(Synthetic, other =>
        {
            switch (change)
            {
                case "a value in a profile's Thumbnail Settings": Profile(other, "Fake Mining Fleet")["Thumbnail Settings"]!["ThumbnailOpacity"] = 55; break;
                case "a value inside a dictionary of global_Settings": Global(other)["SeverityCooldowns"]!["warning"] = 16; break;
                case "a character's thumbnail position removed": Assert.True(Profile(other)["Thumbnail Positions"]!.AsObject().Remove("Test Pilot One")); break;
                case "a hotkey entry removed": Profile(other)["Hotkeys"]!.AsArray().RemoveAt(0); break;
                case "a hotkey group removed": Assert.True(Profile(other)["Hotkey Groups"]!.AsObject().Remove("Fake Wing Keys")); break;
                case "a profile removed": Assert.True(other["_Profiles"]!.AsObject().Remove("Fake Mining Fleet")); break;
                case "a profile added": other["_Profiles"]!["Made In The Older Version"] = Profile(other).DeepClone(); break;
                case "a key of Client Settings removed": Assert.True(Profile(other)["Client Settings"]!.AsObject().Remove("AlwaysMaximize")); break;
                case "a whole section of a profile removed": Assert.True(Profile(other).Remove("Thumbnail Settings")); break;
                case "an entry of a dictionary in global_Settings removed": Assert.True(Global(other)["ThumbnailAnnotations"]!.AsObject().Remove("Pilot O'Brien")); break;
                case "a key added to Thumbnail Settings": Profile(other)["Thumbnail Settings"]!["NotInTheActiveFile"] = 1; break;
                case "global_Settings is not an object": other["global_Settings"] = new JsonArray(); break;
                default: throw new ArgumentOutOfRangeException(nameof(change), change, null);
            }
        });

        Assert.False(SettingsHome.OnlyLacksNewerSettings(File.ReadAllText(Active), File.ReadAllText(Other)));
        // The last case doesn't load, so it is never offered; every other one is a settings file with a real change.
        Assert.Equal(change == "global_Settings is not an object" ? null : Other, SettingsHome.NewerOther(Active, Other));
    }

    /// <summary>What another release writes beside everything this build writes: a key no version of this app maps at
    /// all. (The seven held-key settings Plan 35 removed are mapped again since Plan 41.)</summary>
    private static void AddKeysThisBuildDoesNotMap(JsonObject root)
    {
        var global = Global(root);
        Assert.False(global.ContainsKey("NotInTheActiveFile"));
        global["NotInTheActiveFile"] = "x";
    }

    [Theory]
    [MemberData(nameof(Pairs))]
    public void KeysThisBuildDoesNotMap_AreNoChange_AndNotAsked(string name)
    {
        Arrange(name, AddKeysThisBuildDoesNotMap);

        Assert.True(SettingsHome.OnlyLacksNewerSettings(File.ReadAllText(Active), File.ReadAllText(Other)));
        Assert.Null(SettingsHome.NewerOther(Active, Other));
    }

    [Theory]
    [MemberData(nameof(Pairs))]
    public void AValueChangedBesideKeysThisBuildDoesNotMap_IsStillAsked(string name)
    {
        Arrange(name, other => { AddKeysThisBuildDoesNotMap(other); Flip(Global(other), "ThumbnailSnap"); });

        Assert.Equal(Other, SettingsHome.NewerOther(Active, Other));
    }

    /// <summary>Taking the older file never carries a key this build doesn't map back into the settings file, whether
    /// the player changed something there or not.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UseTheNewerFile_NeverWritesKeysThisBuildDoesNotMap(bool alsoChanged)
    {
        Arrange(Synthetic, other => { AddKeysThisBuildDoesNotMap(other); if (alsoChanged) Flip(Global(other), "ThumbnailSnap"); });
        var snapBefore = Load(Active).ThumbnailSnap;

        Assert.True(SettingsHome.UseOtherCopy(Active, Other, Now));

        var written = Global(JsonNode.Parse(File.ReadAllText(Active))!.AsObject());
        Assert.False(written.ContainsKey("NotInTheActiveFile"));
        Assert.Equal(alsoChanged ? !snapBefore : snapBefore, Load(Active).ThumbnailSnap);
        Assert.Empty(Directory.GetFiles(_t.Path, "*.tmp", SearchOption.AllDirectories));
    }

    /// <summary>The compare is by value: another writer's spacing, key order or way of writing a number or a character
    /// is no change, and neither is a comment or a trailing comma (Load reads past both).</summary>
    [Fact]
    public void TheCompare_IgnoresHowTheFileIsWritten()
    {
        // Real global settings: a key this build doesn't map is no change at all (KeysThisBuildDoesNotMap_AreNoChange_AndNotAsked).
        const string active = "{\"global_Settings\":{\"ThumbnailSnap\":1,\"AlertSoundFile\":\"caf\u00e9\",\"HoverScale\":2.50,\"StatsExcludeNpcDamage\":true},\"_Profiles\":{\"Default\":{\"Thumbnail Settings\":{\"X\":1,\"New\":\"\"},\"Hotkeys\":[{\"Pilot\":\"F1\"}]}}}";
        const string other = "{ // written by something else\n \"_Profiles\": { \"Default\": { \"Hotkeys\": [ { \"Pilot\": \"F1\" }, ], \"Thumbnail Settings\": { \"X\": 1.0 } } },\n \"global_Settings\": { \"HoverScale\": 2.5, \"AlertSoundFile\": \"caf\\u00e9\", \"ThumbnailSnap\": 1 } }";

        Assert.True(SettingsHome.OnlyLacksNewerSettings(active, other));
        Assert.False(SettingsHome.OnlyLacksNewerSettings(active, other.Replace("\"ThumbnailSnap\": 1 }", "\"ThumbnailSnap\": 0 }")));
        Assert.False(SettingsHome.OnlyLacksNewerSettings(other, active));           // the other way round the file has MORE keys
        Assert.False(SettingsHome.OnlyLacksNewerSettings(active, "not json"));
        Assert.False(SettingsHome.OnlyLacksNewerSettings("[]", "[]"));              // not settings files at all
    }

    [Fact]
    public void UseTheNewerFile_KeepsTheSettingsTheOlderVersionDropped()
    {
        Arrange(Synthetic,
            other => Flip(Global(other), "ThumbnailSnap"),
            active =>
            {
                // Settings v2.3.42 doesn't know, away from their defaults.
                active.AlertSoundFile = @"C:\Sounds\ping.wav";
                active.HoverScale = 2.25;
                active.StatsExcludeNpcDamage = true;
                active.Profiles["Fake Mining Fleet"].AppliedLayoutPreset = "Fleet";
            });
        var before = File.ReadAllBytes(Active);
        var snapBefore = Load(Active).ThumbnailSnap;
        Assert.Equal(Other, SettingsHome.NewerOther(Active, Other));                 // a real change: asked

        Assert.True(SettingsHome.UseOtherCopy(Active, Other, Now));

        var taken = Load(Active);
        Assert.Equal(!snapBefore, taken.ThumbnailSnap);                              // the change made in the older version is taken
        Assert.Equal(@"C:\Sounds\ping.wav", taken.AlertSoundFile);                   // what it dropped is kept
        Assert.Equal(2.25, taken.HoverScale);
        Assert.True(taken.StatsExcludeNpcDamage);
        Assert.Equal("Fleet", taken.Profiles["Fake Mining Fleet"].AppliedLayoutPreset);
        Assert.Equal("", taken.Profiles["Default"].AppliedLayoutPreset);
        Assert.Equal(before, File.ReadAllBytes(Path.Combine(_t.Path, "Backups", "EVE MultiPreview_replaced_2026-10-09_14-02-00.json")));
        Assert.True(SettingsHome.OnlyLacksNewerSettings(File.ReadAllText(Active), File.ReadAllText(Other)));   // all of the other file, nothing else changed
        Assert.Null(SettingsHome.NewerOther(Active, Other));                         // not asked again
        Assert.Empty(Directory.GetFiles(_t.Path, "*.tmp", SearchOption.AllDirectories));
    }

    /// <summary>A setting the older file spells in another case is still that file's value. The loader matches names
    /// without regard to case and the last one wins, so adding the active file's spelling beside it would override it.</summary>
    [Fact]
    public void UseTheNewerFile_KeepsASettingTheOlderFileSpellsInAnotherCase()
    {
        Arrange(Synthetic,
            other => { Flip(Global(other), "ThumbnailSnap"); Global(other)["hoverscale"] = 1.5; },
            active => active.HoverScale = 2.25);

        Assert.True(SettingsHome.UseOtherCopy(Active, Other, Now));

        Assert.Equal(1.5, Load(Active).HoverScale);
        Assert.False(Global(JsonNode.Parse(File.ReadAllText(Active))!.AsObject()).ContainsKey("HoverScale"));
    }

    /// <summary>For every pair: after "Use the newer file" the file loads, holds the other file's settings, and every
    /// setting v2.3.42 dropped still has the value the active file had.</summary>
    [Theory]
    [MemberData(nameof(Pairs))]
    public void UseTheNewerFile_CarriesEveryDroppedSetting(string name)
    {
        Arrange(name, other => Flip(Global(other), "ThumbnailSnap"), active => active.HoverScale = 2.25);
        var mine = JsonNode.Parse(File.ReadAllText(Active))!.AsObject();
        var theirs = JsonNode.Parse(File.ReadAllText(Other))!.AsObject();
        var dropped = Global(mine).Select(p => p.Key).Where(k => !Global(theirs).ContainsKey(k)).ToList();
        Assert.Contains("HoverScale", dropped);
        Assert.Contains("AlertSoundFile", dropped);

        Assert.True(SettingsHome.UseOtherCopy(Active, Other, Now));

        var merged = JsonNode.Parse(File.ReadAllText(Active))!.AsObject();
        Assert.All(dropped, key => Assert.True(JsonNode.DeepEquals(Global(mine)[key], Global(merged)[key]), key));
        Assert.Equal(Global(mine).Count, Global(merged).Count);
        foreach (var (profile, _) in theirs["_Profiles"]!.AsObject())
            Assert.True(JsonNode.DeepEquals(Profile(mine, profile)["Thumbnail Settings"]!["AppliedLayoutPreset"],
                Profile(merged, profile)["Thumbnail Settings"]!["AppliedLayoutPreset"]), profile);
        Assert.True(JsonNode.DeepEquals(Global(theirs)["ThumbnailSnap"], Global(merged)["ThumbnailSnap"]));
        Assert.Equal(2.25, Load(Active).HoverScale);
        Assert.Equal(File.GetLastWriteTimeUtc(Other), File.GetLastWriteTimeUtc(Active));   // dated as the file it came from
    }

    private static AppSettings Load(string path)
    {
        var svc = new SettingsService(path);
        svc.Load();
        Assert.True(svc.LoadedSuccessfully, path + " didn't load");
        return svc.Settings;
    }

    // ── IDEAS P43: the layout presets make the same round trip ─────────────────

    private string ExeDir => Path.Combine(_t.Path, "exe");
    private string ActivePresets => _t.File(SettingsHome.PresetsFileName);
    private string OtherPresets => Path.Combine(ExeDir, SettingsHome.PresetsFileName);

    /// <summary>Settings and two presets in the settings folder (the temp folder), handed back to the folder beside the exe
    /// as the updater does before an older version is installed. Both copies keep the time of the file they came from.</summary>
    private void HandedBackToAnOlderVersion()
    {
        var stamp = new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc);
        Directory.CreateDirectory(ExeDir);
        File.WriteAllText(Active, SettingsService.Canonical(new AppSettings()));
        var library = new LayoutPresetService(_t.Path);
        library.AddOrReplace(new LayoutPreset { Name = "Wall", Slots = { new LayoutSlot { Character = "Fixture Alpha", Fx = 0.1, Fy = 0.1, Fw = 0.2, Fh = 0.2 } } });
        library.AddOrReplace(new LayoutPreset { Name = "Fleet", Slots = { new LayoutSlot { Character = "Fixture Beta", Fx = 0.5, Fy = 0.5, Fw = 0.2, Fh = 0.2 } } });
        File.SetLastWriteTimeUtc(Active, stamp);
        File.SetLastWriteTimeUtc(ActivePresets, stamp);

        Assert.Equal(HandBackState.Done, SettingsHome.HandBack(Active, ExeDir, Now).State);
        Assert.Equal(File.ReadAllBytes(ActivePresets), File.ReadAllBytes(OtherPresets));
        var home = SettingsHome.Resolve(ExeDir, _t.Path);                      // back on this version, nothing edited yet
        Assert.Null(home.OtherCopy);
        Assert.Null(home.OtherPresets);
    }

    [Fact]
    public void PresetsEditedInTheOlderVersion_AreOfferedOnReturn_AndUsingThemKeepsTheCurrentOnesInBackups()
    {
        HandedBackToAnOlderVersion();
        var before = File.ReadAllBytes(ActivePresets);
        var edited = JsonNode.Parse(File.ReadAllText(OtherPresets))!.AsArray();
        edited.Add(JsonNode.Parse(JsonSerializer.Serialize(new LayoutPreset { Name = "Mining", Slots = { new LayoutSlot { Character = "Fixture Gamma", Fx = 0.3 } } })));
        File.WriteAllText(OtherPresets, edited.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));   // the older version saves them
        File.SetLastWriteTimeUtc(OtherPresets, new DateTime(2026, 10, 5, 0, 0, 0, DateTimeKind.Utc));

        var home = SettingsHome.Resolve(ExeDir, _t.Path);

        Assert.Equal(OtherPresets, home.OtherPresets);
        Assert.True(SettingsHome.OfferOtherPresets(ActivePresets, OtherPresets, (_, _, buttons) => buttons.ToList().IndexOf("Use the newer layout presets"), (_, english) => english, Now));
        Assert.Equal(new[] { "Wall", "Fleet", "Mining" }, new LayoutPresetService(_t.Path).Names);
        Assert.Equal(before, File.ReadAllBytes(Directory.GetFiles(Path.Combine(_t.Path, "Backups"), "layout_presets_replaced_*.json").Single()));
        Assert.Null(SettingsHome.Resolve(ExeDir, _t.Path).OtherPresets);          // answered
    }

    /// <summary>The older version saves its presets again without having changed one: it drops the fields it doesn't know,
    /// so its file is newer and different but holds the same presets. No question.</summary>
    [Fact]
    public void PresetsTheOlderVersionOnlySavedAgain_AreNotOffered()
    {
        HandedBackToAnOlderVersion();
        var older = JsonNode.Parse(File.ReadAllText(OtherPresets))!.AsArray();
        foreach (var preset in older) preset!.AsObject().Remove("CropsEnabled");   // a field it does not have
        File.WriteAllText(OtherPresets, older.ToJsonString());
        File.SetLastWriteTimeUtc(OtherPresets, new DateTime(2026, 10, 5, 0, 0, 0, DateTimeKind.Utc));
        Assert.NotEqual(File.ReadAllText(ActivePresets), File.ReadAllText(OtherPresets));

        Assert.Null(SettingsHome.Resolve(ExeDir, _t.Path).OtherPresets);

        older[0]!.AsObject()["Slots"]![0]!["Fx"] = 0.9;                            // now it moved a thumbnail
        File.WriteAllText(OtherPresets, older.ToJsonString());
        File.SetLastWriteTimeUtc(OtherPresets, new DateTime(2026, 10, 5, 0, 0, 0, DateTimeKind.Utc));
        Assert.Equal(OtherPresets, SettingsHome.Resolve(ExeDir, _t.Path).OtherPresets);
    }
}
