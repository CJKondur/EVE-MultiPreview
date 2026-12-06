using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace EveMultiPreview.Tests;

/// <summary>The eight machine-drafted languages (Plan 3d): a text that points at another page, card or button uses that
/// language's own title for it, exactly as the window shows it; and each language keeps one form of address.</summary>
public class LocalizationConsistencyTests
{
    public static readonly string[] Languages = { "zh", "ru", "de", "fr", "es", "ja", "ko", "it" };
    public static IEnumerable<object[]> LanguageData => Languages.Select(l => new object[] { l });

    private static readonly IReadOnlyDictionary<string, string> En = TestStrings.LabelsEnglish();
    private static readonly Dictionary<string, IReadOnlyDictionary<string, string>> Tr = Languages.ToDictionary(l => l, TestStrings.LoadLabels);

    /// <summary>Group and page titles ("Clients", "Hotkeys &amp; switching"), by English text.</summary>
    private static readonly ILookup<string, string> Places = En
        .Where(kv => (kv.Key.StartsWith("L.S.Nav.") || kv.Key.StartsWith("L.S.Page.")) && !kv.Key.EndsWith(".Desc"))
        .ToLookup(kv => kv.Value, kv => kv.Key);

    /// <summary>Card, section, button, option, column and event labels, by English text without a trailing "…".</summary>
    private static readonly ILookup<string, string> Labels = En
        .Where(kv => (kv.Key.StartsWith("L.S.") || kv.Key.StartsWith("L.AlertEvt."))
                     && !kv.Key.EndsWith(".Desc") && !kv.Key.EndsWith(".Confirm") && !kv.Key.EndsWith(".Toast")
                     && kv.Value.Length <= 60 && !kv.Value.Contains('\n') && !kv.Value.Contains('{'))
        .ToLookup(kv => Norm(kv.Value), kv => kv.Key);

    private sealed record Reference(string Kind, string English, IReadOnlyList<IReadOnlyList<string>> Keys);

    [Theory]
    [MemberData(nameof(LanguageData))]
    public void CrossReferences_UseThisLanguagesTitles(string lang)
    {
        var tr = Tr[lang];
        var wrong = new List<string>();
        foreach (var key in En.Keys.Where(k => k.StartsWith("L.Help.") || k.StartsWith("L.S.")))
        {
            if (!tr.TryGetValue(key, out var text)) continue;
            foreach (var r in References(En[key]))
                if (!Uses(tr, text, r)) wrong.Add($"{key} ({r.Kind} '{r.English}' → {Wanted(tr, r)})");
        }
        Assert.True(wrong.Count == 0, $"{lang}: these texts don't use the window's own titles: " + string.Join(" | ", wrong));
    }

    /// <summary>fr uses vous, ru uses вы, zh uses 你: the informal fr/ru pronouns and unambiguous singular
    /// imperatives, and zh 您, are the drift seen between tasks.</summary>
    [Theory]
    [InlineData("fr", @"(?<![\w'’])(?:(?:tu|te|toi|ton|ta|tes|saisis|mets|remets|fais|prends|reprends|attends)(?!\w)|t['’](?=\w))|(?<![\w'’])(?!\p{L}+(?:ez|tes)-)\p{L}+-(?:le|la|les|moi|toi|lui)(?!\w)")]
    [InlineData("ru", @"(?<!\w)(?:ты|тебя|тебе|тобой|твой|твоя|твоё|твое|твои|твоего|твоей|твоих|твоим|твоими|твою|нажми|выбери|включи|выключи|открой|закрой|проверь|попробуй|перетащи|перетаскивай|добавь|удали|отметь|сними|укажи|введи|оставь|убери|перезапусти|запусти|используй|посмотри|сохрани|скопируй|вставь|подожди|войди|выйди|поставь|наведи|перейди|задай|настрой|верни|начни|кликни|щёлкни|щелкни|отдай|держи|показывай|сдвигай|меняй|применяй|выбирай|нажимай|включай|выключай|вводи|оставляй|задавай|перемещай|смотри|проверяй)(?!\w)|(?<!\w)(?!лишь(?!\w))\p{L}+(?:ешь|ёшь|ишь)(?!\w)")]
    [InlineData("zh", "您")]
    // de/it: the formal pronoun is capitalised, so it is only a hit mid-sentence (after a lowercase letter or , ; not after a colon, where a capital "Sie" is a sentence start: "they"), and case-sensitive:
    // lowercase "sie" (they) and a bare sentence-initial "Sie" stay clear; "Sie haben/können/…" after a full stop is the formal you. es: usted/ustedes.
    [InlineData("de", @"(?-i:(?<=[\p{Ll},;]\s)(?:Sie|Ihnen|Ihr|Ihre|Ihren|Ihrem|Ihrer|Ihres)\b|(?<=[.!?]\s)Sie\s(?:haben|können|müssen|möchten|wollen|sollten|dürfen)\b)")]
    [InlineData("es", @"\b(?:usted|ustedes)\b")]
    [InlineData("it", @"(?-i:(?<=[\p{Ll},;:]\s)(?:Lei|Suo|Sua|Suoi|Sue)\b)")]
    public void OneFormOfAddressPerLanguage(string lang, string otherForm)
    {
        var other = new Regex(otherForm, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var mixed = Tr[lang].Where(kv => !kv.Key.StartsWith("L.Wiki.") && other.IsMatch(kv.Value)).Select(kv => kv.Key).ToList();
        Assert.True(mixed.Count == 0, $"{lang}: these use the other form of address: " + string.Join(", ", mixed));
    }

    [Fact]
    public void KnownTypos_AreGone()
    {
        Assert.DoesNotContain(Tr["ko"], kv => kv.Value.Contains("켜줐"));          // 켜짐 ("on")
        Assert.DoesNotContain(Tr["es"], kv => kv.Value.Contains("Descact"));       // Desactívalo
    }

    private static IEnumerable<Reference> References(string english)
    {
        var placeTitles = Places.Select(g => g.Key).ToList();
        var anyTitle = placeTitles.Concat(Labels.Select(g => g.Key)).ToList();
        for (int i = english.IndexOf('›'); i >= 0; i = english.IndexOf('›', i + 1))
        {
            var left = english[..i].TrimEnd(' ', '*');
            var right = english[(i + 1)..].TrimStart(' ', '*');
            var a = Longest(placeTitles, t => left.EndsWith(t, System.StringComparison.Ordinal));
            var b = Longest(anyTitle, t => right.StartsWith(t, System.StringComparison.Ordinal));
            if (a == null && b == null) continue;                                         // the › button
            if (b == null && right.StartsWith("the character", System.StringComparison.Ordinal)) continue;
            Assert.True(a != null && b != null,
                $"English points at something that isn't a page or label: …{english[System.Math.Max(0, i - 25)..System.Math.Min(english.Length, i + 25)]}…");
            yield return new Reference("path", $"{a} › {b}", new[] { Places[a!].ToList(), Places[b!].Concat(Labels[b!]).ToList() });
        }
        foreach (Match m in Regex.Matches(english, @"\*\*(.+?)\*\*"))
        {
            var label = Norm(m.Groups[1].Value);
            var keys = Labels[label].Concat(Places[label]).ToList();
            if (keys.Count > 0) yield return new Reference("bold", label, new[] { keys });
        }
        foreach (var place in Places)
        {
            var t = place.Key;
            bool marked = t.Contains('&') || english.Contains("(" + t + ")") || english.Contains(t + " page");
            if (!marked || english.Trim() == t || !Regex.IsMatch(english, $@"(?<!\w){Regex.Escape(t)}(?!\w)")) continue;
            if (Regex.IsMatch(english, $@"{Regex.Escape(t)}\s*›|›\s*\**{Regex.Escape(t)}")) continue;   // checked as a path
            yield return new Reference("title", t, new[] { place.ToList() });
        }
    }

    private static bool Uses(IReadOnlyDictionary<string, string> tr, string text, Reference r)
    {
        var low = Low(text);
        switch (r.Kind)
        {
            case "path":
                return Titles(tr, r.Keys[0]).Any(x => Titles(tr, r.Keys[1]).Any(y => low.Contains(Low($"{x} › {y}"))));
            case "bold":
                var bolds = Regex.Matches(text, @"\*\*(.+?)\*\*").Select(m => Low(m.Groups[1].Value)).ToHashSet();
                return Titles(tr, r.Keys[0]).Any(x => bolds.Contains(Low(x)));
            default:
                return Titles(tr, r.Keys[0]).Any(x => low.Contains(Low(x)));
        }
    }

    private static string Wanted(IReadOnlyDictionary<string, string> tr, Reference r) => r.Kind == "path"
        ? $"'{Titles(tr, r.Keys[0]).FirstOrDefault()} › {Titles(tr, r.Keys[1]).FirstOrDefault()}'"
        : $"'{Titles(tr, r.Keys[0]).FirstOrDefault()}'";

    private static IEnumerable<string> Titles(IReadOnlyDictionary<string, string> tr, IEnumerable<string> keys) =>
        keys.Select(k => tr.TryGetValue(k, out var v) ? Norm(v) : "").Where(v => v.Length > 0).Distinct();

    private static string? Longest(IEnumerable<string> candidates, System.Func<string, bool> matches) =>
        candidates.Where(c => c.Length > 0 && matches(c)).OrderByDescending(c => c.Length).FirstOrDefault();

    private static string Norm(string s)
    {
        s = s.Trim();
        if (s.EndsWith("…")) s = s[..^1].TrimEnd();
        else if (s.EndsWith("...")) s = s[..^3].TrimEnd();
        return s;
    }

    private static string Low(string s) => Norm(s).ToLowerInvariant();

    /// <summary>The old window's help sidebar (L.Wiki.*; English in SettingsWindow.GetWikiContentEnglish) now shows only
    /// to players who chose the old window: it names the framework the app runs on and the switch back.</summary>
    [Fact]
    public void OldWindowHelp_SaysDotNet10_AndHowToGoBack()
    {
        var english = File.ReadAllText(RepoPaths.File("Views", "SettingsWindow.xaml.cs"));
        Assert.Contains("C# / .NET 10 WPF Edition", english);
        Assert.DoesNotContain(".NET 8", english);
        Assert.Contains("'Use the new settings window'", english);
        foreach (var lang in Languages)
        {
            var about = Tr[lang]["L.Wiki.About"];
            var label = Tr[lang]["L.S.Old.TryNewWindow"].Split('.', '。')[0].Trim();
            Assert.Contains(".NET 10", about);
            Assert.DoesNotContain(".NET 8", about);
            Assert.True(about.Contains(label), $"{lang}: L.Wiki.About doesn't name the switch '{label}'");
        }
    }
}
