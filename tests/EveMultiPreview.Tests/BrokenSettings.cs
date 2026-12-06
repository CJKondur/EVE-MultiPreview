using System.Text.RegularExpressions;
using EveMultiPreview.Models;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS P91: a settings file whose one bad value sits on a known line, under a key that is a character's
/// name (the leak the line number must not bring back: the parser's own message names that key and the value).
/// Built in memory; the test writes it to its own temp folder.</summary>
public static class BrokenSettings
{
    /// <summary>A key the parser's path would carry. Every test character is a "Fixture …".</summary>
    public const string Name = "Fixture Pilot Alpha";

    /// <summary>The wrong-kind value written over a number.</summary>
    public const string BadValue = "Zq9WrongValue";

    /// <summary>A real settings file where the x of <see cref="Name"/>'s thumbnail holds <see cref="BadValue"/>, and the
    /// one-based line that value is on. Lines above it are other settings, so the line is neither 1 nor the last.</summary>
    public static (string Text, int Line) WrongKind()
    {
        var settings = new AppSettings();
        var profile = settings.Profiles.GetValueOrDefault(settings.LastUsedProfile) ?? (settings.Profiles[settings.LastUsedProfile] = new Profile());
        profile.ThumbnailPositions[Name] = new ThumbnailRect { X = 4242, Y = 20, Width = 300, Height = 200 };
        var good = SettingsService.Canonical(settings);
        int key = good.IndexOf("\"" + Name + "\"", StringComparison.Ordinal);
        Assert.True(key > 0, "the character's thumbnail is not in the canonical text");
        var x = Regex.Match(good[key..], "\"x\": 4242");
        Assert.True(x.Success, "the thumbnail's x is not in the canonical text");
        int at = key + x.Index;
        var text = good[..at] + "\"x\": \"" + BadValue + "\"" + good[(at + x.Length)..];
        int line = good[..at].Count(c => c == '\n') + 1;
        Assert.True(line > 5, "the bad value is on line " + line);
        return (text, line);
    }

    /// <summary>The English "The first problem is on line {0}." sentence for a line, from the catalog.</summary>
    public static string Where(int line) => string.Format(TestStrings.English()["L.Start.Restore.Where"], line);
}
