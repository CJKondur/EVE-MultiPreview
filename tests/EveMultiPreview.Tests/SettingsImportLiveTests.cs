using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json.Serialization;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>P112: an import is copied into the one settings object every part of the app holds (the log monitor, the
/// hotkeys' guard, the alert hub, the history and HUD windows), so none of them keeps the old settings until a restart.</summary>
public class SettingsImportLiveTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();

    /// <summary>The AppSettings properties a settings file can hold: the public read/write ones that are not [JsonIgnore]
    /// (those forward to the profile in use).</summary>
    private static IEnumerable<PropertyInfo> FileProperties() =>
        typeof(AppSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanRead && p.CanWrite && p.GetIndexParameters().Length == 0
                        && p.GetCustomAttribute<JsonIgnoreAttribute>() == null);

    [Fact]
    public void ReplaceSettings_KeepsTheObjectEveryoneHolds_AndItShowsTheImport()
    {
        var svc = _t.Service;
        var held = svc.Settings;                       // what the log monitor, the hub and the rest were handed at start
        var imported = new AppSettings { ShowSessionTimer = true, AlertCooldown = 42, PushAlerts = true };
        imported.Profiles["Default"].ThumbnailOpacity = 33;

        svc.ReplaceSettings(imported);

        Assert.Same(held, svc.Settings);
        Assert.True(held.ShowSessionTimer);
        Assert.Equal(42, held.AlertCooldown);
        Assert.True(held.PushAlerts);
        Assert.Equal(33, held.ThumbnailOpacity);       // a [JsonIgnore] proxy reads the imported profile
        Assert.Equal(SettingsService.Canonical(imported), SettingsService.Canonical(held));
        Assert.Equal(SettingsService.Canonical(imported), File.ReadAllText(svc.SettingsPath));   // and it is saved
    }

    /// <summary>The [JsonIgnore] proxies forward to the profile in use and are not copied: with two profiles on each side,
    /// a different profile in use on each, and different values in the forwarded fields, every imported profile arrives
    /// exactly as it was in the file.</summary>
    [Fact]
    public void ReplaceSettings_WithTwoProfilesEachSide_BringsEveryImportedProfileUnchanged()
    {
        var svc = _t.Service;
        var live = svc.Settings;
        live.Profiles["PvP"] = new Profile { ThumbnailOpacity = 11, ClientHighlightColor = "#111111" };
        live.Profiles["Default"].ThumbnailOpacity = 22;
        live.Profiles["Default"].ClientHighlightColor = "#222222";
        live.LastUsedProfile = "PvP";

        var imported = new AppSettings();
        imported.Profiles["Default"].ThumbnailOpacity = 33;
        imported.Profiles["Default"].ClientHighlightColor = "#333333";
        imported.Profiles["Mining"] = new Profile { ThumbnailOpacity = 44, ClientHighlightColor = "#444444" };
        imported.LastUsedProfile = "Mining";
        var expected = imported.Profiles.ToDictionary(kv => kv.Key, kv => System.Text.Json.JsonSerializer.Serialize(kv.Value));
        var file = SettingsService.Canonical(imported);

        svc.ReplaceSettings(imported);

        Assert.Same(live, svc.Settings);
        Assert.Equal("Mining", live.LastUsedProfile);
        Assert.Equal(expected.Keys.OrderBy(k => k), live.Profiles.Keys.OrderBy(k => k));
        foreach (var (name, json) in expected)
            Assert.True(json == System.Text.Json.JsonSerializer.Serialize(live.Profiles[name]), name + " changed on the way in");
        Assert.Equal(44, live.ThumbnailOpacity);
        Assert.Equal("#444444", live.ClientHighlightColor);
        Assert.Equal(file, SettingsService.Canonical(live));
    }

    /// <summary>Every key the file stores is copied: each property, changed on its own in the imported settings, is in
    /// the live ones after the import. The copy is the settings file's whole set: AppSettings carries nothing beyond it
    /// (IDEAS P53 deleted the five old mirrors of GlobalStatMetrics and five keys nothing saved or read).</summary>
    [Fact]
    public void ReplaceSettings_CopiesEveryKeyTheFileStores()
    {
        using var dir = new TempDir();
        var baseline = SettingsService.Canonical(new AppSettings());
        var notStored = new List<string>();
        int stored = 0;
        foreach (var property in FileProperties())
        {
            var imported = new AppSettings();
            ConfigCompatibilityTests.Perturb(imported, property);
            var expected = SettingsService.Canonical(imported);
            if (expected == baseline) { notStored.Add(property.Name); continue; }
            stored++;

            var svc = new SettingsService(dir.File(property.Name + ".json"));
            svc.ReplaceSettings(imported);
            Assert.True(expected == SettingsService.Canonical(svc.Settings), property.Name + " is not copied by an import");
        }
        Assert.True(stored > 100, "only " + stored + " stored properties found");
        Assert.True(notStored.Count == 0, "Settings the file does not store (delete them, or save them): " + string.Join(", ", notStored.OrderBy(n => n, System.StringComparer.Ordinal)));
    }

    /// <summary>The new window's import applies everything a settings change applies: the applier's full pass (save,
    /// thumbnails, crops, then Applied, on which App re-registers the hotkeys and hands the log monitor, the alert hub,
    /// the ways and the rest the settings), then the window reloads. The toast no longer asks for a restart.</summary>
    [Fact]
    public void ImportInteractive_AppliesEverything_OnTheSameObject()
    {
        var held = _t.Service.Settings;
        var other = _t.Dir.File("other.json");
        var donor = new SettingsService(other);
        donor.Load();
        donor.Settings.ShowSessionTimer = true;
        donor.Settings.EnabledAlertTypes["attack"] = false;
        donor.Save();

        _t.Host.FileAnswer = other;
        _t.Host.ConfirmAnswer = true;
        SettingsBackup.ImportInteractive(_t.Ctx);

        Assert.Same(held, _t.Service.Settings);
        Assert.True(held.ShowSessionTimer);
        Assert.False(held.EnabledAlertTypes["attack"]);
        Assert.Equal(new[] { "save", "thumbnails", "crops", "applied" }, _t.Calls);
        Assert.Equal(1, _t.Host.Reloads);
        Assert.Single(_t.Host.Toasts);
        Assert.Equal("Settings imported.", TestStrings.English()["L.S.Backup.Imported"]);
    }

    /// <summary>The old window's import applies everything too, as its full profile copy does, instead of waiting for
    /// the window to close.</summary>
    [Fact]
    public void OldWindowImport_RunsTheFullApply()
    {
        var code = File.ReadAllText(RepoPaths.File("Views", "SettingsWindow.Panels2.cs"));
        var import = code[code.IndexOf("private void OnImportSettings", System.StringComparison.Ordinal)..];
        import = import[..import.IndexOf("// ═══ ABOUT ═══", System.StringComparison.Ordinal)];
        var replace = import.IndexOf("_svc.ReplaceSettings(newSettings);", System.StringComparison.Ordinal);
        var apply = import.IndexOf("LoadSettings(); _applier.ApplyNow(ApplyScope.Thumbnails | ApplyScope.Crops);", System.StringComparison.Ordinal);
        Assert.True(replace >= 0 && apply > replace, "the old window's import does not apply everything after it replaces");
    }
}
