using System.Collections.Generic;
using System.IO;
using System.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

public class ProfileAndBackupTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();
    private AppSettings S => _t.Service.Settings;

    [Fact]
    public void New_CreatesTheProfileAndSwitchesSoLiveStateFollows()
    {
        var switched = new List<string>();
        _t.Service.ProfileSwitched += switched.Add;
        Assert.True(ProfileActions.New(_t.Ctx, "  Mining "));
        Assert.True(S.Profiles.ContainsKey("Mining"));
        Assert.Equal("Mining", S.LastUsedProfile);
        Assert.Equal(new[] { "Mining" }, switched);
    }

    [Fact]
    public void New_RejectsBlankAndTakenNames()
    {
        Assert.False(ProfileActions.New(_t.Ctx, "  "));
        Assert.False(ProfileActions.New(_t.Ctx, "Default"));
        Assert.Single(S.Profiles);
    }

    [Fact]
    public void Delete_TheActiveProfileSwitchesFirst_AndNeverDeletesTheLast()
    {
        Assert.False(ProfileActions.Delete(_t.Ctx, "Default"));          // the only profile
        ProfileActions.New(_t.Ctx, "PvP");                                // now active
        var switched = new List<string>();
        _t.Service.ProfileSwitched += switched.Add;
        Assert.True(ProfileActions.Delete(_t.Ctx, "PvP"));
        Assert.Equal("Default", S.LastUsedProfile);
        Assert.Equal(new[] { "Default" }, switched);
        Assert.False(S.Profiles.ContainsKey("PvP"));
    }

    [Fact]
    public void CopyLayout_FullCopiesEverySetting_PositionsOnlyCopiesPositions()
    {
        var src = S.Profiles["Default"];
        src.ThumbnailOpacity = 55;
        src.ThumbnailPositions["Main"] = new ThumbnailRect { X = 7, Y = 8, Width = 300, Height = 170 };
        S.Profiles["A"] = new Profile();
        S.Profiles["B"] = new Profile();
        var targetB = S.Profiles["B"];

        Assert.Equal(1, ProfileActions.CopyLayout(_t.Ctx, "Default", "A", full: false));
        Assert.Equal(7, S.Profiles["A"].ThumbnailPositions["Main"].X);
        Assert.NotEqual(55, S.Profiles["A"].ThumbnailOpacity);

        Assert.Equal(2, ProfileActions.CopyLayout(_t.Ctx, "Default", to: null, full: true));
        Assert.Equal(55, S.Profiles["B"].ThumbnailOpacity);
        Assert.Same(targetB, S.Profiles["B"]);   // CopyFull keeps the target object (AppSettings proxies look it up by name)
    }

    [Fact]
    public void ParseJson_ReadsWhatSaveWrites()
    {
        S.ShowSessionTimer = true;
        _t.Service.Save();
        var parsed = SettingsService.ParseJson(File.ReadAllText(_t.Service.SettingsPath));
        Assert.True(parsed.ShowSessionTimer);
        Assert.Throws<System.Text.Json.JsonException>(() => SettingsService.ParseJson("{ \"global_Settings\": "));
    }

    [Fact]
    public void BackupNow_SavesPendingChangesFirst()
    {
        S.ShowSessionTimer = true;                    // changed in memory, not yet saved
        var path = SettingsBackup.BackupNow(_t.Service, new DateTime(2026, 10, 7, 12, 30, 45));
        Assert.EndsWith(Path.Combine("Backups", "EVE MultiPreview_2026-10-07_12-30-45.json"), path);
        Assert.True(SettingsService.ParseJson(File.ReadAllText(path)).ShowSessionTimer);
    }

    [Fact]
    public void Import_BacksUpBeforeReplacing()
    {
        var other = _t.Dir.File("other.json");
        var donor = new SettingsService(other);
        donor.Load();
        donor.Settings.ShowSessionTimer = true;
        donor.Save();

        _t.Host.FileAnswer = other;
        _t.Host.ConfirmAnswer = true;
        SettingsBackup.ImportInteractive(_t.Ctx);

        Assert.True(S.ShowSessionTimer);
        var backups = Directory.GetFiles(Path.Combine(_t.Service.ConfigDirectory, "Backups"));
        Assert.Single(backups);
        Assert.False(SettingsService.ParseJson(File.ReadAllText(backups[0])).ShowSessionTimer);
        Assert.Equal(1, _t.Host.Reloads);
    }

    [Fact]
    public void Import_Declined_ChangesNothing()
    {
        var other = _t.Dir.File("other.json");
        var donor = new SettingsService(other);
        donor.Load();
        donor.Settings.ShowSessionTimer = true;
        donor.Save();

        _t.Host.FileAnswer = other;
        _t.Host.ConfirmAnswer = false;
        SettingsBackup.ImportInteractive(_t.Ctx);

        Assert.False(S.ShowSessionTimer);
        Assert.False(Directory.Exists(Path.Combine(_t.Service.ConfigDirectory, "Backups")));
    }

    [Fact]
    public void Import_RejectsAFileThatIsNotSettings()
    {
        var junk = _t.Dir.File("junk.json");
        File.WriteAllText(junk, "{ \"global_Settings\": ");
        _t.Host.FileAnswer = junk;
        SettingsBackup.ImportInteractive(_t.Ctx);
        Assert.Empty(_t.Host.Confirms);              // never asked: rejected before the question
        Assert.Single(_t.Host.Toasts);
    }

    [Fact]
    public void ParseJson_RequiresAProfilesProperty()
    {
        Assert.Throws<System.Text.Json.JsonException>(() => SettingsService.ParseJson("{}"));
        Assert.Throws<System.Text.Json.JsonException>(() => SettingsService.ParseJson("{\"Presets\": []}"));
        Assert.Throws<System.Text.Json.JsonException>(() => SettingsService.ParseJson("[]"));
        var flat = System.Text.Json.JsonSerializer.Serialize(new AppSettings());
        Assert.NotNull(SettingsService.ParseJson(flat));
    }

    [Fact]
    public void Import_RejectsValidJsonThatIsNotSettings()
    {
        var other = _t.Dir.File("layout_presets.json");
        File.WriteAllText(other, "{}");
        S.ShowSessionTimer = true;
        _t.Host.FileAnswer = other;
        _t.Host.ConfirmAnswer = true;
        SettingsBackup.ImportInteractive(_t.Ctx);
        Assert.Empty(_t.Host.Confirms);
        Assert.Single(_t.Host.Toasts);
        Assert.True(S.ShowSessionTimer);
        Assert.Equal(0, _t.Host.Reloads);
    }

    [Fact]
    public void NewInteractive_UsesTheTypedName()
    {
        _t.Host.TextAnswer = "Exploration";
        ProfileActions.NewInteractive(_t.Ctx);
        Assert.Equal("Exploration", S.LastUsedProfile);
        _t.Host.TextAnswer = null;                    // cancelled
        ProfileActions.NewInteractive(_t.Ctx);
        Assert.Equal(2, S.Profiles.Count);
    }
}
