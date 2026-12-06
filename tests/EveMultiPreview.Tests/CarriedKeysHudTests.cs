using System.IO;
using System.Linq;

namespace EveMultiPreview.Tests;

/// <summary>The README says MultiPreview does not broadcast input. The small display of the keys the carry options are
/// passing on was called the "Broadcast-Key HUD", in its own window title too. It is the Carried-keys HUD now, in
/// every language. (The setting's name in the settings file, ShowBroadcastKeyHud, and the class names stay: a file
/// written by an older version must still load.)</summary>
public class CarriedKeysHudTests
{
    private static readonly string[] Languages = { "en", "zh", "ru", "de", "fr", "es", "ja", "ko", "it" };

    /// <summary>"Broadcast" as each language's strings said it.</summary>
    private static readonly string[] BroadcastWords =
    {
        "broadcast", "difusi", "diffus", "трансляц", "транслир", "广播", "ブロードキャスト", "브로드캐스트",
    };

    /// <summary>The strings that name or describe the display: the old window's check box and tooltip, the new window's
    /// setting and its description, and the old window's help text (where it has a heading of its own).</summary>
    private static readonly string[] Keys =
    {
        "L.General.BroadcastHud", "L.Tt.BroadcastHud", "L.S.clients.hotkeys.broadcastHud", "L.S.clients.hotkeys.broadcastHud.Desc", "L.Wiki.General",
    };

    [Fact]
    public void NothingTheAppShows_CallsItBroadcast()
    {
        var found = (from lang in Languages
                     from pair in TestStrings.Load(lang)
                     where Keys.Contains(pair.Key)
                     from word in BroadcastWords
                     where pair.Value.Contains(word, StringComparison.OrdinalIgnoreCase)
                     select $"{lang}:{pair.Key}").Distinct().ToList();
        Assert.True(found.Count == 0, "These strings still say broadcast: " + string.Join(", ", found));

        var english = TestStrings.Load("en").ToDictionary(p => p.Key, p => p.Value);
        Assert.Equal("Show Carried-Keys HUD", english["L.General.BroadcastHud"]);
        Assert.Equal("Show which held key is carried", english["L.S.clients.hotkeys.broadcastHud"]);
        Assert.All(Languages, lang => Assert.True(TestStrings.Load(lang).ContainsKey("L.General.BroadcastHud"), lang));
    }

    [Fact]
    public void TheWindowItself_IsTitledCarriedKeys()
    {
        var hud = File.ReadAllText(RepoPaths.File("Views", "BroadcastHudWindow.cs"));
        // IDEAS P121: both are catalog texts now, and their English (the fallback) is still the "Carried keys" wording.
        var english = TestStrings.English();
        Assert.Equal("EVE MultiPreview — Carried keys", english["L.Hud.CarriedKeysTitle"]);
        Assert.Equal("Carried keys: the held keys the carry options are passing on to your clients. Drag to move.", english["L.Hud.CarriedKeysTip"]);
        Assert.Contains($"Title = EveMultiPreview.Services.LocalizationService.Str(\"L.Hud.CarriedKeysTitle\", \"{english["L.Hud.CarriedKeysTitle"]}\")", hud);
        Assert.Contains($"ToolTip = EveMultiPreview.Services.LocalizationService.Str(\"L.Hud.CarriedKeysTip\", \"{english["L.Hud.CarriedKeysTip"]}\")", hud);
        var labels = hud.Split('\n').Where(line => line.Contains("Title = ") || line.Contains("ToolTip = "));
        Assert.All(labels, line => Assert.DoesNotContain("roadcast", line));

        var oldWindowHelp = File.ReadAllText(RepoPaths.File("Views", "SettingsWindow.xaml.cs"));
        Assert.Contains("\"Carried-Keys HUD\\n\"", oldWindowHelp);
        Assert.DoesNotContain("Broadcast-Key HUD", oldWindowHelp);
    }
}
