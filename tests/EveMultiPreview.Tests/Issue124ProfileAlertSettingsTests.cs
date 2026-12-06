using System.IO;
using System.Text.RegularExpressions;
using EveMultiPreview.Models;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>#124: PvE Mode and Enlarge on alert are per-profile, seeded from global_Settings on older files.</summary>
public class Issue124ProfileAlertSettingsTests
{
    [Fact]
    public void OlderGlobalOnlyFile_SeedsEveryProfile_AndProfilesCanDiverge()
    {
        LegacyConfigGuard.ThrowIfPresent();
        using var dir = new TempDir();
        var path = dir.File("EVE MultiPreview.json");

        // Build an older-looking file: PVEMode / Enlarge only under global_Settings, not under each profile.
        var seed = new AppSettings();
        seed.Profiles["Default"] = new Profile();
        seed.Profiles["PvE"] = new Profile();
        seed.LastUsedProfile = "Default";
        var json = SettingsService.Canonical(seed);
        // Strip any profile copies, then put the legacy values only on global_Settings.
        json = Regex.Replace(json, "\\s*\"PVEMode\": [^\\r\\n]*,", "");
        json = Regex.Replace(json, "\\s*\"EnlargeOnAlert(?:From|Percent|Seconds)?\": [^\\r\\n]*,", "");
        json = json.Replace(
            "\"global_Settings\": {",
            "\"global_Settings\": {\n    \"PVEMode\": 1,\n    \"EnlargeOnAlert\": 1,\n    \"EnlargeOnAlertFrom\": 0,\n    \"EnlargeOnAlertPercent\": 150,\n    \"EnlargeOnAlertSeconds\": 5,");
        File.WriteAllText(path, json);

        var loaded = new SettingsService(path);
        loaded.Load();
        Assert.True(loaded.Settings.Profiles["Default"].PveMode);
        Assert.True(loaded.Settings.Profiles["PvE"].PveMode);
        Assert.True(loaded.Settings.Profiles["Default"].EnlargeOnAlert);
        Assert.Equal(150, loaded.Settings.Profiles["Default"].EnlargeOnAlertPercent);

        loaded.Settings.LastUsedProfile = "Default";
        loaded.Settings.PveMode = false;
        loaded.Settings.EnlargeOnAlert = true;
        loaded.Settings.LastUsedProfile = "PvE";
        loaded.Settings.PveMode = true;
        loaded.Settings.EnlargeOnAlert = false;
        loaded.Save();

        var again = new SettingsService(path);
        again.Load();
        Assert.False(again.Settings.Profiles["Default"].PveMode);
        Assert.True(again.Settings.Profiles["Default"].EnlargeOnAlert);
        Assert.True(again.Settings.Profiles["PvE"].PveMode);
        Assert.False(again.Settings.Profiles["PvE"].EnlargeOnAlert);

        again.Settings.LastUsedProfile = "Default";
        Assert.False(again.Settings.PveMode);
        again.Settings.LastUsedProfile = "PvE";
        Assert.True(again.Settings.PveMode);
    }
}
