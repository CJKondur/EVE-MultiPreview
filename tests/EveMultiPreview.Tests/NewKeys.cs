using System.IO;
using System.Text.RegularExpressions;
using EveMultiPreview.Models;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>Plan 12: what every new settings key of the batch must do, said once.</summary>
public static class NewKeys
{
    /// <summary>A settings file written before the key loads <paramref name="expected"/>, and a change to it is saved
    /// and read back as <paramref name="changed"/>.</summary>
    public static void OlderFileLoads<T>(string key, Func<AppSettings, T> read, T expected, Action<AppSettings> change, T changed)
    {
        LegacyConfigGuard.ThrowIfPresent();
        using var dir = new TempDir();
        var path = dir.File("EVE MultiPreview.json");
        var older = Regex.Replace(SettingsService.Canonical(new AppSettings()), "\\s*\"" + key + "\": [^\\r\\n]*,", "");
        Assert.DoesNotContain("\"" + key + "\"", older);
        File.WriteAllText(path, older);
        var first = new SettingsService(path);
        first.Load();
        Assert.Equal(expected, read(first.Settings));
        change(first.Settings);
        first.Save();
        var second = new SettingsService(path);
        second.Load();
        Assert.Equal(changed, read(second.Settings));
    }

    /// <summary>Each key has a text in all nine catalogs, and the German one of the first key is marked a draft.</summary>
    public static void InNineLanguages(params string[] keys)
    {
        foreach (var language in new[] { "en", "de", "es", "fr", "it", "ja", "ko", "ru", "zh" })
        {
            var strings = TestStrings.Load(language);
            foreach (var key in keys) Assert.False(string.IsNullOrWhiteSpace(strings[key]), language + ": " + key);
        }
        var de = File.ReadAllText(RepoPaths.File("Resources", "Strings.de.xaml"));
        Assert.Matches("x:Key=\"" + Regex.Escape(keys[0]) + "\">[^\\r\\n]*<!-- draft -->", de);
    }
}
