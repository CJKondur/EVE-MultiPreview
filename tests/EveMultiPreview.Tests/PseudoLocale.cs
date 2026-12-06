using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace EveMultiPreview.Tests;

/// <summary>Spec §11.5's pseudo-locale (tests only): every English string accented, bracketed and padded to at least 140 %
/// of its length, line by line. {0} placeholders, **bold** markers, line breaks and "- " bullets stay as they are, so
/// string.Format and the help markup still work. A clipped "]" shows truncation at a glance.</summary>
public static class PseudoLocale
{
    private static readonly Dictionary<char, char> Accents = new()
    {
        ['a'] = 'á', ['e'] = 'é', ['i'] = 'í', ['o'] = 'ö', ['u'] = 'ü', ['c'] = 'ç', ['n'] = 'ñ', ['y'] = 'ý', ['s'] = 'š', ['z'] = 'ž',
        ['A'] = 'Å', ['E'] = 'É', ['I'] = 'Í', ['O'] = 'Ö', ['U'] = 'Ü', ['C'] = 'Ç', ['N'] = 'Ñ', ['Y'] = 'Ý', ['S'] = 'Š', ['Z'] = 'Ž',
    };

    private static readonly Regex Placeholder = new(@"(\{\d+(?:[,:][^}]*)?\})");

    public static Dictionary<string, string> Catalog() => TestStrings.English().ToDictionary(kv => kv.Key, kv => Pseudo(kv.Value));

    public static string Pseudo(string english) => string.Join("\n", english.Split('\n').Select(Line));

    private static string Line(string line)
    {
        if (line.Trim().Length == 0) return line;
        var prefix = line.StartsWith("- ") ? "- " : "";
        var body = line[prefix.Length..];
        var text = new StringBuilder();
        foreach (var part in Placeholder.Split(body))
        {
            if (Placeholder.IsMatch(part)) { text.Append(part); continue; }
            foreach (var ch in part) text.Append(Accents.TryGetValue(ch, out var accented) ? accented : ch);
        }
        var pad = (int)Math.Ceiling(body.Length * 1.4) - body.Length - 2;   // the two brackets count
        var words = Enumerable.Range(0, Math.Max(0, (pad + 4) / 5)).Select(i => new string('ẍ', Math.Min(5, pad - i * 5)));
        var filler = string.Join(" ", words);
        return prefix + "[" + text + (filler.Length > 0 ? " " + filler : "") + "]";
    }
}
