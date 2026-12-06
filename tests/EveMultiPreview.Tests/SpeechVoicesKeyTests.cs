using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using EveMultiPreview.Models;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>P85: the settings key SpeechVoices holds one line of JSON text, as GroupAlertProfiles does, and reads a
/// hand-written JSON OBJECT as that text (Plan 10 made that so for the group keys). Anything else that is no text
/// (a number, true, an array, null) is "no voice chosen" and does not fail the file; what is saved is the usual
/// string, so the golden files do not change. Settings here are invented and live in a temp folder.</summary>
public class SpeechVoicesKeyTests
{
    private const string Critical = "voice:fixture-one", Warning = "voice:fixture-two";
    private static readonly Regex KeyLine = new("\"SpeechVoices\": [^\r\n]*,");

    private static string Usual => SpeechVoiceChoice.Set(SpeechVoiceChoice.Set("", "critical", Critical), "warning", Warning);

    private static string FileWith(string hand)
    {
        var written = SettingsService.Canonical(new AppSettings { AlertCooldown = 7, SpeechVolume = 55 });
        Assert.Single(KeyLine.Matches(written));
        return KeyLine.Replace(written, _ => "\"SpeechVoices\": " + hand + ",", 1);
    }

    public static TheoryData<string, string, string> Values => new()
    {
        // what stands behind the key, what it is, the text the settings then hold
        { "the text the app writes", JsonSerializer.Serialize(Usual), Usual },
        { "an object", "{\"critical\":\"" + Critical + "\",\"warning\":\"" + Warning + "\"}", Usual },
        { "an object over several lines, with a comment and a comma too many", "{\n      // my voices\n      \"critical\": \"" + Critical + "\", \"warning\": \"" + Warning + "\",\n    }", Usual },
        { "an empty object", "{}", "{}" },
        { "an array", "[\"critical\", 1]", "" },
        { "a number", "5", "" },
        { "true", "true", "" },
        { "null", "null", "" },
    };

    /// <summary>Whatever stands behind the key, the file loads, every other key keeps its value, the voices count
    /// where there are any, and the next save writes the usual string on one line.</summary>
    [Theory]
    [MemberData(nameof(Values))]
    public void WhateverStandsBehindTheKey_TheFileLoads_AndTheNextSaveWritesTheUsualString(string what, string hand, string text)
    {
        LegacyConfigGuard.ThrowIfPresent();
        using var dir = new TempDir();
        var path = dir.File("EVE MultiPreview.json");
        File.WriteAllText(path, FileWith(hand));
        var service = new SettingsService(path);
        service.Load(recordFailure: false);
        Assert.True(service.LoadedSuccessfully, what + ": the settings file did not load (" + service.LastLoadError?.GetType().Name + ")");
        Assert.Equal(text, service.Settings.SpeechVoices);
        Assert.Equal((7, 55), (service.Settings.AlertCooldown, service.Settings.SpeechVolume));
        if (text == Usual) Assert.Equal((Critical, Warning), (SpeechVoiceChoice.Read(service.Settings.SpeechVoices)["critical"], SpeechVoiceChoice.Read(service.Settings.SpeechVoices)["warning"]));

        SaveStatus? saved = null;
        service.SaveCompleted += status => saved = status;
        service.Save();
        Assert.Equal(SaveStatus.Saved, saved);
        var line = File.ReadAllLines(path).Single(l => l.Contains("\"SpeechVoices\""));
        Assert.StartsWith("\"SpeechVoices\": \"", line.TrimStart());        // one line, a JSON string, as every key is one line
        Assert.False(File.Exists(path + ".bak"), what + ": a copy of an unreadable file was made");

        var again = new SettingsService(path);
        again.Load(recordFailure: false);
        Assert.True(again.LoadedSuccessfully);
        Assert.Equal(text, again.Settings.SpeechVoices);
    }

    /// <summary>The older, flat form of the settings file, which the loader still reads: the key sits on AppSettings
    /// itself there, and reads an object the same way.</summary>
    [Fact]
    public void InTheFlatFormOfTheFile_AnObjectIsReadTheSameWay()
    {
        LegacyConfigGuard.ThrowIfPresent();
        using var dir = new TempDir();
        var path = dir.File("EVE MultiPreview.json");
        File.WriteAllText(path, "{\n  \"AlertCooldown\": 7,\n  \"SpeechVoices\": {\"critical\":\"" + Critical + "\",\"warning\":\"" + Warning + "\"},\n  \"LastUsedProfile\": \"Default\"\n}");
        var service = new SettingsService(path);
        service.Load(recordFailure: false);
        Assert.True(service.LoadedSuccessfully, "the settings file did not load (" + service.LastLoadError?.GetType().Name + ")");
        Assert.Equal((Usual, 7), (service.Settings.SpeechVoices, service.Settings.AlertCooldown));
    }
}
