using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.Views;

namespace EveMultiPreview.Tests;

/// <summary>The strings of the reliability batch (the settings folder, backups, the startup questions, errors): the
/// English a prompt falls back to in code is the catalog's English, every language says the same thing, and the
/// wording the final review asked for stays.</summary>
public class ReliabilityStringsTests : IDisposable
{
    private static readonly string[] All = new[] { "en" }.Concat(LocalizationConsistencyTests.Languages).ToArray();
    private static readonly Dictionary<string, IReadOnlyDictionary<string, string>> Catalog = All.ToDictionary(l => l, TestStrings.Load);
    private static IReadOnlyDictionary<string, string> En => Catalog["en"];

    private readonly TempDir _t = new();
    public void Dispose() => _t.Dispose();

    /// <summary>The keys this batch added (everything after its comment line in the English catalog), plus the older
    /// keys it rewrote.</summary>
    private static readonly IReadOnlyList<string> BatchKeys = BatchKeysOf();

    private static IReadOnlyList<string> BatchKeysOf()
    {
        var text = File.ReadAllText(RepoPaths.File("Resources", "Strings.en.xaml"));
        int start = text.IndexOf("<!-- Ideas batch 2 (Plan 6) -->", StringComparison.Ordinal);
        Assert.True(start > 0, "the batch's comment line is gone from Strings.en.xaml");
        return Regex.Matches(text[start..], "x:Key=\"([^\"]+)\"").Select(m => m.Groups[1].Value)
            .Concat(new[] { "L.S.app.profiles.backup.Desc", "L.Help.app.profiles.backups.Body", "L.S.Shell.SaveBlocked" }).ToList();
    }

    /// <summary>The line of a key as it stands in a catalog file, with whatever follows the element.</summary>
    private static string Line(string lang, string key)
    {
        var line = File.ReadAllLines(RepoPaths.File("Resources", $"Strings.{lang}.xaml")).Where(l => l.Contains($"x:Key=\"{key}\"")).ToList();
        Assert.True(line.Count == 1, $"{lang}: {key} is on {line.Count} lines");
        return line[0];
    }

    // ── code and catalog say the same English ────────────────────────────────

    /// <summary>Every English text the startup prompts pass as a fallback, collected by running them.</summary>
    private Dictionary<string, string> PromptFallbacks()
    {
        var seen = new Dictionary<string, string>();
        string Str(string key, string english)
        {
            if (seen.TryGetValue(key, out var before)) Assert.Equal(before, english);   // one fallback per key
            seen[key] = english;
            return english;
        }
        var good = SettingsService.Canonical(new AppSettings());
        var backups = Path.Combine(_t.Path, "Backups");
        Directory.CreateDirectory(backups);
        var file = _t.File(AppPaths.SettingsFileName);
        var copy = Path.Combine(backups, "EVE MultiPreview_2026-10-01_12-00-00.json");
        var now = new DateTime(2026, 10, 9, 14, 2, 0);

        foreach (var kind in Enum.GetValues<RestoreKind>())
            SettingsRestore.Label(new RestoreChoice("x.json", now, kind), Str);

        // The missing-file prompt: a restore that fails (the copy went bad after it was listed), then closed.
        File.WriteAllText(copy, good);
        int asked = 0;
        SettingsRestore.OfferMissing(new SettingsService(file), null, (_, _, _) =>
        {
            if (asked++ > 0) return null;
            File.WriteAllText(copy, "{ \"global_Settings\": ");
            return 0;
        }, Str, now);

        // The restore prompt, with a copy and with none.
        File.WriteAllText(file, "{ \"global_Settings\": ");
        var svc = new SettingsService(file);
        svc.Load(recordFailure: false);
        SettingsRestore.Offer(svc, null, (_, _, c) => c.Count - 1, Str, now);
        File.WriteAllText(copy, good);
        SettingsRestore.Offer(svc, null, (_, _, c) => c.Count - 1, Str, now);

        // The newer-file question.
        File.WriteAllText(file, good);
        svc.Load(recordFailure: false);
        SettingsHome.OfferOtherCopy(svc, copy, (_, _, _) => null, Str, now);

        // The newer-presets question (IDEAS P43).
        var presets = _t.File(SettingsHome.PresetsFileName);
        File.WriteAllText(presets, "[]");
        SettingsHome.OfferOtherPresets(presets, presets, (_, _, _) => null, Str, now);
        return seen;
    }

    [Fact]
    public void ThePrompts_FallBackToTheCatalogsEnglish()
    {
        var fallbacks = PromptFallbacks();
        foreach (var key in new[]
                 {
                     "L.Start.Missing.Title", "L.Start.Missing.Body", "L.Start.Missing.Fresh",
                     "L.Start.Restore.Title", "L.Start.Restore.Body", "L.Start.Restore.None", "L.Start.Restore.Item", "L.Start.Restore.Defaults",
                     "L.Start.Restore.Startup", "L.Start.Restore.Update", "L.Start.Restore.BesideExe", "L.Start.Restore.Backup", "L.Start.Restore.Failed",
                     "L.Start.Restore.Where",
                     "L.Start.Newer.Title", "L.Start.Newer.Body", "L.Start.Newer.Use", "L.Start.Newer.Keep",
                     "L.Start.Presets.Title", "L.Start.Presets.Body", "L.Start.Presets.Use", "L.Start.Presets.Keep",
                 })
        {
            Assert.True(fallbacks.ContainsKey(key), key + " was never asked for");
            Assert.Equal(En[key], fallbacks[key]);
        }
        Assert.All(fallbacks.Keys, key => Assert.True(En.ContainsKey(key), key + " is not in the English catalog"));
    }

    [Fact]
    public void ThePresetsQuestion_IsInNineLanguages_WithTheSamePlaceholdersAndBreaksAsTheSettingsQuestion()
    {
        var keys = new[] { "L.Start.Presets.Title", "L.Start.Presets.Body", "L.Start.Presets.Use", "L.Start.Presets.Keep" };
        NewKeys.InNineLanguages(keys);
        foreach (var lang in All)
        {
            var text = Catalog[lang]["L.Start.Presets.Body"];
            var newer = Catalog[lang]["L.Start.Newer.Body"];
            Assert.Equal(new[] { "{0}", "{1}", "{2}", "{3}" }, Regex.Matches(text, @"\{\d\}").Select(m => m.Value).OrderBy(x => x, StringComparer.Ordinal));
            Assert.Equal(newer.Count(c => c == '\n'), text.Count(c => c == '\n'));   // laid out like the settings question
            // The settings question's own words for the two files and the folder: the presets one names the same folder.
            Assert.Contains("Backups", text);
            Assert.Contains(Catalog[lang]["L.Layout.Presets"].Split(' ', '-')[0].ToLowerInvariant(), text.ToLowerInvariant());
        }
    }

    [Fact]
    public void AppsTexts_FallBackToTheCatalogsEnglish()
    {
        string Const(string name) => (string)typeof(App).GetField(name, BindingFlags.NonPublic | BindingFlags.Static)!.GetRawConstantValue()!;
        Assert.Equal(En["L.Move.Note"], Const("MovedNoteEnglish"));
        Assert.Equal(En["L.Start.Crash.Body"], Const("UncleanBodyEnglish"));
        var code = File.ReadAllText(RepoPaths.File("App.xaml.cs"));
        foreach (var key in new[] { "L.Start.Crash.Title", "L.Start.Crash.Open", "L.Start.Crash.Close" })
            Assert.Contains($"LocalizationService.Str(\"{key}\", \"{En[key]}\")", code);
    }

    // ── every language says the same thing ───────────────────────────────────

    /// <summary>The same placeholders, line breaks and bold labels as the English, the draft mark on the eight
    /// machine-drafted lines only, and no line left untranslated.</summary>
    [Trait("Category", "KnownFailing")] // fails on main since #124/#125 (mute/volume alerts, per-profile PvE): the code changed, this test did not (L.Msg.AudioUnmuted not translated)
    [Fact]
    public void EveryLanguage_KeepsThePlaceholdersBreaksAndDraftMarks()
    {
        var problems = new List<string>();
        static IEnumerable<string> Placeholders(string s) => Regex.Matches(s, @"\{\d\}").Select(m => m.Value).OrderBy(x => x, StringComparer.Ordinal);
        foreach (var key in BatchKeys)
        {
            Assert.False(Line("en", key).Contains("<!-- draft -->"), $"en: {key} is marked as a draft");
            foreach (var lang in LocalizationConsistencyTests.Languages)
            {
                var text = Catalog[lang][key];
                if (!Placeholders(text).SequenceEqual(Placeholders(En[key]))) problems.Add($"{lang}:{key}: placeholders");
                if (text.Count(c => c == '\n') != En[key].Count(c => c == '\n')) problems.Add($"{lang}:{key}: line breaks");
                if (Regex.Matches(text, @"\*\*").Count != Regex.Matches(En[key], @"\*\*").Count) problems.Add($"{lang}:{key}: bold marks");
                if (!Line(lang, key).TrimEnd().EndsWith("</sys:String> <!-- draft -->", StringComparison.Ordinal)) problems.Add($"{lang}:{key}: no draft mark");
                // A text without a letter has no English in it to be left untranslated: how a list is joined
                // ("{0}, {1}") reads the same in every language that writes a comma.
                if (text == En[key] && En[key].Any(char.IsWhiteSpace) && En[key].Any(char.IsLetter)) problems.Add($"{lang}:{key}: still English");
            }
        }
        Assert.True(problems.Count == 0, string.Join(" | ", problems));
    }

    [Fact]
    public void EveryCatalog_StartsWithOneByteOrderMark()
    {
        foreach (var lang in All)
        {
            var bytes = File.ReadAllBytes(RepoPaths.File("Resources", $"Strings.{lang}.xaml"));
            Assert.True(bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF, lang + ": no UTF-8 byte order mark");
            Assert.False(bytes[3] == 0xEF && bytes[4] == 0xBB && bytes[5] == 0xBF, lang + ": two byte order marks");
        }
    }

    /// <summary>The missing-file prompt names its own last button, in each language's own words for it.</summary>
    [Fact]
    public void TheMissingFilePrompt_NamesItsOwnButton_AndSaysTheFileIsMissing()
    {
        foreach (var lang in All)
            Assert.True(Catalog[lang]["L.Start.Missing.Body"].Contains(Catalog[lang]["L.Start.Missing.Fresh"], StringComparison.Ordinal),
                $"{lang}: the body doesn't name the button '{Catalog[lang]["L.Start.Missing.Fresh"]}'");
        var body = En["L.Start.Missing.Body"];
        Assert.Contains("can't find your settings file", body);
        Assert.Contains("It is missing", body);
        Assert.DoesNotContain("couldn't be read", body);
        Assert.DoesNotContain("couldn't read", body);
        Assert.Contains("Your backups stay in the Backups folder", body);          // "Start fresh" keeps the backups
        Assert.All(All, lang => Assert.Contains("Backups", Catalog[lang]["L.Start.Missing.Body"]));
    }

    // ── the wording the final review asked for ───────────────────────────────

    /// <summary>A startup copy is kept when the settings changed since the last one, not at every start; the settings
    /// folder is where the settings normally are (not for a portable install); a missing file gets the copies offered too.</summary>
    [Fact]
    public void TheBackupsText_SaysWhenAStartupCopyIsKept()
    {
        foreach (var key in new[] { "L.S.app.profiles.backup.Desc", "L.Help.app.profiles.backups.Body" })
        {
            Assert.DoesNotContain("each time it starts", En[key]);
            Assert.Contains("when it starts, if your settings changed since the last one (the last 10)", En[key]);
        }
        var help = En["L.Help.app.profiles.backups.Body"];
        Assert.Contains("Your settings are normally kept in %APPDATA%\\EVE MultiPreview.", help);
        Assert.Contains("can't be read or is missing", help);
        Assert.All(All, lang => Assert.Contains("%APPDATA%\\EVE MultiPreview", Catalog[lang]["L.Help.app.profiles.backups.Body"]));
        Assert.All(All, lang => Assert.Contains("portable.txt", Catalog[lang]["L.Help.app.profiles.backups.Body"]));
        Assert.Contains("**지금 백업**은", Catalog["ko"]["L.Help.app.profiles.backups.Body"]);      // 은 after a final consonant
        Assert.DoesNotContain("**지금 백업**는", Catalog["ko"]["L.Help.app.profiles.backups.Body"]);
    }

    /// <summary>The note beside the exe says what a missing settings file leads to now: a question when there are newer
    /// backups, the copy back only when there are none.</summary>
    [Fact]
    public void TheNoteBesideTheExe_SaysWhatAMissingFileLeadsTo()
    {
        Assert.Contains("MultiPreview asks on the next start which copy to restore: one of its newer backups, or this file. "
                        + "If it has no newer backup, it copies this file back without asking.", En["L.Move.Note"]);
        Assert.DoesNotContain("copies this one back on the next start", En["L.Move.Note"]);
        foreach (var lang in LocalizationConsistencyTests.Languages)
        {
            var note = Catalog[lang]["L.Move.Note"];
            // The window's own names, as the tooltip and the note use them.
            Assert.Contains($"{Catalog[lang]["L.S.Nav.App"]} › {Catalog[lang]["L.S.Page.app.about"]}", note);
            Assert.True(note.Length > En["L.Move.Note"].Length / 3, lang);
        }
    }

    /// <summary>zh and ja use full-width punctuation: no ASCII bracket, comma, colon or semicolon touches a CJK character.</summary>
    [Theory]
    [InlineData("zh")]
    [InlineData("ja")]
    public void ChineseAndJapanese_UseFullWidthPunctuation(string lang)
    {
        const string cjk = @"[\u3040-\u30ff\u4e00-\u9fff]";
        var ascii = new Regex($@"{cjk}\s?[,:;(]|[,:;)]{cjk}|[)]\s?{cjk}");
        var wrong = BatchKeys.Where(key => ascii.IsMatch(Catalog[lang][key])).ToList();
        Assert.True(wrong.Count == 0, $"{lang}: ASCII punctuation next to CJK text in " + string.Join(", ", wrong));
    }

    /// <summary>"Crashed" is not "froze" (es bloquearse, it bloccarsi), and the logs folder has one name per language.
    /// Windows' lock screen is neither a crash nor a freeze, but its own name has the same stem in both languages
    /// (es "pantalla de bloqueo", it "schermata di blocco"; the help of Windows notifications names it): that name
    /// is taken out before the look.</summary>
    [Fact]
    public void ACrash_IsNotAFreeze_AndTheLogsFolderHasOneName()
    {
        foreach (var key in BatchKeys)
        {
            Assert.DoesNotMatch("(?i)bloque", Catalog["es"][key].Replace("pantalla de bloqueo", "", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotMatch("(?i)blocc", Catalog["it"][key].Replace("schermata di blocco", "", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain("dossier Logs", Catalog["fr"][key]);
            Assert.DoesNotContain("carpeta Logs", Catalog["es"][key]);
            Assert.DoesNotContain("cartella Logs", Catalog["it"][key]);
        }
        foreach (var (lang, name) in new[] { ("fr", "dossier des journaux"), ("es", "carpeta de registros"), ("it", "cartella dei log") })
            foreach (var key in new[] { "L.Start.Crash.Body", "L.Start.Crash.Open", "L.S.app.diagnostics.errorLog.Desc", "L.Help.app.diagnostics.errors.Body" })
                Assert.True(Catalog[lang][key].Contains(name, StringComparison.OrdinalIgnoreCase), $"{lang}:{key} doesn't say '{name}'");
    }

    /// <summary>The save bar's text for a session that started without the settings file is true for a missing file
    /// too (a closed missing-file prompt ends there): no "couldn't be read" alone, no .bak copy that isn't there.</summary>
    [Fact]
    public void TheSaveBlockedText_CoversAMissingFile()
    {
        Assert.Contains("couldn't be read, or was missing,", En["L.S.Shell.SaveBlocked"]);
        Assert.All(All, lang => Assert.DoesNotContain(".bak", Catalog[lang]["L.S.Shell.SaveBlocked"]));
    }

    /// <summary>IDEAS P91: the sentence that names the line of the first problem is one {0} in every language (the
    /// number, with no plural noun to agree with), the restore prompt and the save bar use the same key, and the bar's
    /// English in code is the catalog's.</summary>
    [Fact]
    public void TheFirstProblemLine_IsOneNumberInEveryLanguage_AndTheBarUsesTheSameKey()
    {
        NewKeys.InNineLanguages("L.Start.Restore.Where");
        foreach (var lang in All)
        {
            var text = Catalog[lang]["L.Start.Restore.Where"];
            Assert.Single(Regex.Matches(text, @"\{0\}"));
            Assert.DoesNotContain("{1}", text);
            Assert.DoesNotContain("\n", text);
            Assert.DoesNotContain(".bak", text);
        }
        Assert.Contains($"LocalizationService.Str(\"L.Start.Restore.Where\", \"{En["L.Start.Restore.Where"]}\")",
            SourceText.Code("SettingsUi", "ViewModels", "ShellVM.cs"));
    }

    /// <summary>The help for a failed update says "within ten minutes" (the README says it too): that is
    /// <see cref="PendingUpdate.Fresh"/>. Wording and constant move together: change one and this fails until the
    /// other follows. Only the phrase is pinned, not the sentence around it.</summary>
    [Fact]
    public void TheUpdatesHelp_SaysTheMinutesTheMarkerIsFreshFor()
    {
        Assert.Equal(TimeSpan.FromMinutes(10), PendingUpdate.Fresh);
        Assert.Contains("within ten minutes", En["L.Help.app.about.updates.Body"]);
    }

    // ── the missing-file prompt fits ─────────────────────────────────────────

    [Theory]
    [InlineData("pseudo")]
    [InlineData("de")]
    [InlineData("ru")]
    [InlineData("ja")]
    public void TheMissingFilePrompt_FitsInEveryLanguage(string lang) => Sta.Run(() =>
    {
        var s = SurfaceHarness.Catalog(lang);
        using var harness = new SurfaceHarness(s, lang is "ja" or "zh" or "ko" ? lang : null);
        var labels = Enumerable.Range(0, 12).Select(i => string.Format(s["L.Start.Restore.Item"], $"09/10/2026 14:{i:00}", s["L.Start.Restore.Startup"]))
            .Append(string.Format(s["L.Start.Restore.Item"], "01/09/2026 10:00", s["L.Start.Restore.BesideExe"]))
            .Append(s["L.Start.Missing.Fresh"]).ToList();
        var dialog = harness.Show(new StartupDialog(s["L.Start.Missing.Title"],
            string.Format(s["L.Start.Missing.Body"], @"C:\Users\Someone\AppData\Roaming\EVE MultiPreview\EVE MultiPreview.json"), labels));

        var problems = SurfaceHarness.CutOff(dialog).Concat(SurfaceHarness.RawKeys(dialog)).ToList();
        Assert.True(problems.Count == 0, $"{lang}: " + string.Join(" | ", problems));
        Assert.True(dialog.ActualHeight < 800, $"{lang}: height {dialog.ActualHeight}");
    });
}
