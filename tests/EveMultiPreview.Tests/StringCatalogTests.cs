using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace EveMultiPreview.Tests;

/// <summary>English (Strings.en.xaml) is the single source for every UI string;
/// every translation carries every key (spec §10).</summary>
public class StringCatalogTests
{
    private static readonly string[] Languages = { "zh", "ru", "de", "fr", "es", "ja", "ko", "it" };

    /// <summary>Old help-sidebar blocks: English lives in code until Plan 2 replaces them with L.Help.*.</summary>
    private static bool IsLegacyWiki(string key) => key.StartsWith("L.Wiki.", StringComparison.Ordinal);

    private static HashSet<string> Keys(string lang) =>
        Regex.Matches(File.ReadAllText(RepoPaths.File("Resources", $"Strings.{lang}.xaml")), "x:Key=\"([^\"]+)\"")
             .Select(m => m.Groups[1].Value).ToHashSet();

    private static readonly Dictionary<string, HashSet<string>> KeysByLang =
        new[] { "en" }.Concat(Languages).ToDictionary(l => l, Keys);

    [Fact]
    public void EveryTranslatedKey_HasEnglish()
    {
        var en = KeysByLang["en"];
        var missing = Languages.SelectMany(l => KeysByLang[l].Where(k => !en.Contains(k) && !IsLegacyWiki(k)).Select(k => $"{l}:{k}"))
                               .Distinct().ToList();
        Assert.True(missing.Count == 0, "Keys with no English in Strings.en.xaml: " + string.Join(", ", missing));
    }

    [Fact]
    public void EveryEnglishKey_IsTranslated()
    {
        var en = KeysByLang["en"];
        var missing = Languages.SelectMany(l => en.Where(k => !KeysByLang[l].Contains(k)).Select(k => $"{l}:{k}")).ToList();
        Assert.True(missing.Count == 0, "Keys missing a translation: " + string.Join(", ", missing));
    }
}
