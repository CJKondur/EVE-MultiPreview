using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>Spec §17 S5 item 3 (plan S5): the Look page's help is in all nine languages, drafted in eight, and
/// names the looks and the switch as each language's page does.</summary>
public class LookWordsTests
{
    private static readonly string[] Languages = { "en", "de", "fr", "es", "it", "ru", "zh", "ja", "ko" };
    private static readonly Regex Entry = new(@"<sys:String x:Key=""([^""]+)"">([^<]*)</sys:String>(\s*<!-- draft -->)?");

    private static Dictionary<string, (string Text, bool Draft)> Strings(string lang)
    {
        var map = new Dictionary<string, (string Text, bool Draft)>(StringComparer.Ordinal);
        foreach (var line in File.ReadAllLines(RepoPaths.File("Resources", "Strings." + lang + ".xaml")))
            if (Entry.Match(line) is { Success: true } m) map[m.Groups[1].Value] = (WebUtility.HtmlDecode(m.Groups[2].Value), m.Groups[3].Success);
        return map;
    }

    private static readonly string[] PageKeys =
    {
        "L.Help.app.look.Intro", "L.Help.app.look.look.Title", "L.Help.app.look.look.Body", "L.Help.app.look.contrast.Title",
        "L.Help.app.look.contrast.Body", "L.S.app.look.followContrast", "L.S.app.look.followContrast.Desc", "L.S.app.look.contrastOn",
        "L.S.Section.HasError",
    };

    [Fact]
    public void TheLookPagesHelpAndWords_AreInEveryLanguage_DraftedInTheEightTranslations()
    {
        var problems = new List<string>();
        foreach (var lang in Languages)
        {
            var s = Strings(lang);
            foreach (var key in PageKeys)
            {
                if (!s.TryGetValue(key, out var e) || e.Text.Trim().Length == 0) problems.Add($"{lang}: {key} missing or empty");
                else if (e.Draft != (lang != "en")) problems.Add($"{lang}: {key} " + (e.Draft ? "marked a draft in English" : "not marked a draft"));
            }
        }
        Assert.True(problems.Count == 0, string.Join(" | ", problems));
    }

    [Fact]
    public void TheLookHelp_NamesTheLooksAndTheSwitch_AsItsLanguagesPageDoes()
    {
        var problems = new List<string>();
        foreach (var lang in Languages)
        {
            var s = Strings(lang);
            var looks = s["L.Help.app.look.look.Body"].Text;
            foreach (var id in new[] { "classic", "windows11", "contrast", "capsule", "blueprint", "ink", "terminal" })
                if (!looks.Contains("**" + s["L.S.Style." + id].Text + "**", StringComparison.Ordinal)) problems.Add($"{lang}: the looks help does not name **{s["L.S.Style." + id].Text}**");
            if (!s["L.Help.app.look.contrast.Body"].Text.Contains("**" + s["L.S.app.look.followContrast"].Text + "**", StringComparison.Ordinal))
                problems.Add($"{lang}: the contrast help does not quote its switch, **{s["L.S.app.look.followContrast"].Text}**");
        }
        Assert.True(problems.Count == 0, string.Join(" | ", problems));
    }
}
