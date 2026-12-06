using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>Plan 8, fix round C and the final wave: what the app and the README say about custom rules and the alert
/// history agrees with the code. The wording is the owner's to change, so no sentence is pinned. What is held: the
/// facts a text states (a number, a file's name, a folder: each taken from the code's own constant, so a text can't
/// fall behind the code unnoticed), what a text must never say, and the one list that is a promise, word for word
/// (where MultiPreview goes online). Every language is held to the facts that can be read off it.</summary>
public class CustomAlertTextsTests
{
    private static readonly string[] Languages = { "en", "zh", "ru", "de", "fr", "es", "ja", "ko", "it" };
    private static readonly Dictionary<string, IReadOnlyDictionary<string, string>> Catalog = Languages.ToDictionary(l => l, TestStrings.Load);
    private static IReadOnlyDictionary<string, string> En => Catalog["en"];

    /// <summary>C-B1: the bounds on what a regular expression may cost were one when these texts were written
    /// ("50 ms for a line, three times"). There are four now, and the texts say so in words: none holds a number of
    /// its own that the code could leave behind, and none promises how fast a pattern is matched.</summary>
    [Fact]
    public void TheTextsAboutSlowRules_HoldNoNumberOfTheirOwn_AndPromiseNoSpeed()
    {
        Assert.DoesNotContain("three times", En["L.Help.alerts.custom.match.Body"]);   // the old rule, which is no longer the whole of it
        // M-8: "tried again" was drafted in Chinese as "used on trial". None of the texts about a rule that comes back says that.
        foreach (var key in new[] { "L.S.Rules.Off.timeout", "L.S.Rules.Off.average", "L.S.Rules.Off.peaks", "L.Help.alerts.custom.match.Body" })
            Assert.False(Catalog["zh"][key].Contains("试用", StringComparison.Ordinal), $"zh:{key} speaks of a trial");

        // No text holds a number of milliseconds of its own. The two that show one take it from the reader's own
        // constants when they are shown ({0}), so a text can't fall behind the code again as "1 ms" did.
        var typedNumber = new Regex(@"\d\s*(ms|мс|毫秒|ミリ秒|밀리초)", RegexOptions.IgnoreCase);
        var aboutSpeed = new[]
        {
            "L.Help.alerts.custom.match.Body", "L.Help.alerts.custom.test.Body", "L.S.Rules.Test.TimedOut", "L.S.Rules.Test.Slow",
            "L.S.Rules.Off.timeout", "L.S.Rules.Off.average", "L.S.Rules.Off.peaks",
        };
        foreach (var lang in Languages)
        {
            foreach (var key in aboutSpeed)
            {
                Assert.False(typedNumber.IsMatch(Catalog[lang][key]), $"{lang}:{key} holds a number of milliseconds of its own");
                Assert.DoesNotMatch("(?i)linear|NonBacktracking", Catalog[lang][key]);
            }
            Assert.Contains("{0}", Catalog[lang]["L.S.Rules.Test.TimedOut"]);
            Assert.Contains("{0}", Catalog[lang]["L.S.Rules.Test.Slow"]);
            Assert.Contains("error_log.txt", Catalog[lang]["L.Help.alerts.custom.match.Body"]);
            Assert.Contains("MultiPreview", Catalog[lang]["L.Help.alerts.custom.match.Body"]);
            Assert.Contains("(combat) 123 from Guristas Despoiler - Hits", Catalog[lang]["L.Help.alerts.custom.match.Body"]);   // what stayed, stayed
            // The three notices of a rule that was switched off: MultiPreview did it, and each language says three different things.
            var notices = new[] { "L.S.Rules.Off.timeout", "L.S.Rules.Off.average", "L.S.Rules.Off.peaks" }.Select(k => Catalog[lang][k]).ToList();
            Assert.All(notices, n => Assert.StartsWith("MultiPreview", n));
            Assert.Equal(3, notices.Distinct().Count());
            Assert.All(notices, n => Assert.DoesNotMatch(@"\d", n));
        }
        // No English text of the rules page or its help promises a match in time in proportion to the line.
        foreach (var (key, text) in En.Where(kv => kv.Key.StartsWith("L.S.Rules.", StringComparison.Ordinal) || kv.Key.StartsWith("L.Help.alerts.custom.", StringComparison.Ordinal)))
            Assert.False(Regex.IsMatch(text, "(?i)linear|in proportion|can't stall|can't hold up"), key);   // what is done is said; nothing is promised
    }

    /// <summary>C-B2: the page says this whenever a sound file is refused. A file on another computer is refused,
    /// and so is a path that is no plain file name on a drive (a wildcard, a stream, "..", a device's name): the text
    /// is true for both, where it used to say "on another computer" for all of them.</summary>
    [Fact]
    public void TheTextForASoundFileThatIsRefused_IsTrueForEveryFileThatIsRefused()
    {
        Assert.Equal("That file can't be used. Pick a sound file on one of this PC's drives.", En["L.S.Rules.SoundNotLocal"]);
        foreach (var refused in new[] { @"\\server\share\ping.wav", @"C:\Sounds\..\ping.wav", @"C:\Sounds\ping.wav:hidden", @"C:\Sounds\*.wav", @"C:\Sounds\NUL" })
            Assert.Equal("", CustomRuleCheck.LocalSound(refused));
        Assert.DoesNotContain("another computer", En["L.S.Rules.SoundNotLocal"]);
        Assert.Equal(9, Languages.Select(l => Catalog[l]["L.S.Rules.SoundNotLocal"]).Distinct().Count());
    }

    /// <summary>The help about what the history keeps, and about what a custom rule keeps in it, names the code's
    /// own numbers and names in every language: how long a matched line can be, how many days are kept, the History
    /// folder, the rules file, and that an export is a CSV file. And it never says the list is "never sent
    /// anywhere": a file the player exports goes where the player saves it.</summary>
    [Fact]
    public void TheHelpAboutWhatIsKept_NamesTheCodesOwnNumbersAndFiles()
    {
        Assert.Equal((160, 30, "History", "custom_alerts.json"),
            (AlertHistory.MaxText, AlertHistory.DefaultKeepDays, Path.GetFileName(AppPaths.HistoryDir), CustomAlertStore.FileName));
        string cut = Number(AlertHistory.MaxText), days = Number(AlertHistory.DefaultKeepDays);
        foreach (var lang in Languages)
        {
            var kept = Catalog[lang]["L.Help.alerts.hub.history.Body"];
            foreach (var fact in new[] { "CSV", Path.GetFileName(AppPaths.HistoryDir), "MultiPreview" })
                Assert.True(kept.Contains(fact, StringComparison.Ordinal), $"{lang}: the history's help doesn't say '{fact}'");
            Assert.True(Says(kept, cut), $"{lang}: the history's help doesn't say {cut} (characters of a matched line)");
            Assert.True(Says(kept, days), $"{lang}: the history's help doesn't say {days} (days kept)");
            var file = Catalog[lang]["L.Help.alerts.custom.file.Body"];
            Assert.True(Says(file, cut), $"{lang}: the rules file's help doesn't say {cut}");
            Assert.Contains(CustomAlertStore.FileName, file);
        }
        Assert.DoesNotContain("never sent anywhere", En["L.Help.alerts.hub.history.Body"]);

        // Nor does it promise that the list stays on this PC, in any language's words for that: a settings folder can
        // lie in a roaming profile or in a folder that is synced. The help says where MultiPreview keeps the list,
        // and that MultiPreview sends it nowhere. (P69: nor does the line on the Alerts page that names the folder,
        // which said "stays on this PC", and in four languages "only".)
        var staysOnThisPc = new Dictionary<string, string[]>
        {
            ["en"] = new[] { "stays on this PC", "only on this PC" }, ["zh"] = new[] { "留在这台电脑上", "只保存在这台电脑上" },
            ["ru"] = new[] { "остаётся на этом компьютере", "только на этом компьютере" }, ["de"] = new[] { "bleibt auf diesem PC" },
            ["fr"] = new[] { "reste sur ce PC" }, ["es"] = new[] { "queda en este PC" }, ["ja"] = new[] { "この PC の中だけに残り", "この PC の中だけに保存" },
            ["ko"] = new[] { "이 PC에만 남고", "이 PC에만 남아" }, ["it"] = new[] { "resta su questo PC" },
        };
        foreach (var lang in Languages)
            foreach (var key in new[] { "L.Help.alerts.hub.history.Body", "L.S.alerts.hub.historyFolder" })
                foreach (var phrase in staysOnThisPc[lang])
                    Assert.False(Catalog[lang][key].Contains(phrase, StringComparison.OrdinalIgnoreCase),
                        $"{lang}: {key} says the list stays on this PC");
        foreach (var lang in Languages)
            Assert.Contains("{0}", Catalog[lang]["L.S.alerts.hub.historyFolder"]);   // the folder is the argument
    }

    /// <summary>P69: Local is not one of the channels a rule's limit counts, and the reason a rule can't run on one
    /// more says so: "{0} chat channels besides Local". Said in every language's words, with the number as the
    /// argument (the page passes CustomRules.MaxChannels).</summary>
    [Fact]
    public void TheTextForTooManyChannels_SaysLocalIsNotCounted_InEveryLanguage()
    {
        var besidesLocal = new Dictionary<string, string>
        {
            ["en"] = "besides Local", ["zh"] = "除 Local 外", ["ru"] = "не считая Local", ["de"] = "außer Local", ["fr"] = "en plus de Local",
            ["es"] = "además de Local", ["ja"] = "Local のほかに", ["ko"] = "Local 외에", ["it"] = "oltre a Local",
        };
        foreach (var lang in Languages)
        {
            var text = Catalog[lang]["L.S.Rules.Err.TooManyChannels"];
            Assert.Single(Regex.Matches(text, Regex.Escape("{0}")));
            Assert.True(text.Contains(besidesLocal[lang], StringComparison.Ordinal), $"{lang}: the channel limit's reason doesn't say Local is not counted");
        }
        Assert.DoesNotContain("in all", En["L.S.Rules.Err.TooManyChannels"]);       // the old count, which was one short for a rule on Local
        Assert.Equal(10, CustomRules.MaxChannels);
    }

    /// <summary>Plan 27 (Task 6): the help about a rule that is switched off for what it costs states the numbers
    /// the reader forgives by (ten stretches of a hundred lines, in a row) and the most rules, each taken from the
    /// code's own constants, in every language. A constant that moves makes this red until the text follows.</summary>
    [Fact]
    public void TheHelpAboutASlowRule_NamesTheCountThatForgivesIt_AndTheMostRules()
    {
        Assert.Equal((10, 100, 50), (CustomRules.CleanWindowsToForgive, CustomRules.WindowLines, CustomRules.MaxRules));
        foreach (var lang in Languages)
        {
            var help = Catalog[lang]["L.Help.alerts.custom.match.Body"];
            foreach (var number in new[] { CustomRules.CleanWindowsToForgive, CustomRules.WindowLines, CustomRules.MaxRules })
                Assert.True(Says(help, Number(number)), $"{lang}: the help about a slow rule doesn't say {number}");
            Assert.Contains("error_log.txt", help);
        }
    }

    /// <summary>Plan 27 (Task 6): every sound file goes through CustomRuleCheck.LocalSound, which refuses a name that
    /// Windows keeps for a device, as the file's name or a folder's, with or without an extension (IDEAS P71). The
    /// two helps about sound files name those devices in every language, and the code refuses what they name.</summary>
    [Fact]
    public void TheHelpAboutSoundFiles_NamesTheDevicesTheCodeRefuses_InEveryLanguage()
    {
        var names = new[] { "CON", "PRN", "AUX", "NUL", "COM1", "COM9", "LPT1", "LPT9" };
        foreach (var name in names)
        {
            Assert.Equal("", CustomRuleCheck.LocalSound($@"C:\Sounds\{name}.wav"));          // with an extension
            Assert.Equal("", CustomRuleCheck.LocalSound($@"C:\Sounds\{name}\ping.wav"));     // as a folder of the path
        }
        Assert.Equal(@"C:\Sounds\console.wav", CustomRuleCheck.LocalSound(@"C:\Sounds\console.wav"));   // a name that only starts like one
        foreach (var lang in Languages)
            foreach (var key in new[] { "L.Help.alerts.custom.file.Body", "L.Help.alerts.sounds.sounds.Body" })
                foreach (var name in names.Append("con.wav"))
                    Assert.True(Catalog[lang][key].Contains(name, StringComparison.Ordinal), $"{lang}: {key} doesn't name {name}");
    }

    /// <summary>Plan 27 (Task 6): the help about a chat rule says how many channels the Channel list offers (it is
    /// typed in as well), in every language, and the twelve newest logs of a channel it speaks of are the code's
    /// (ChannelLogsTaken; the help writes the number in words in most languages). The word for it in each language is
    /// held here beside the constant: when the constant moves, the tuple goes red, and the words with it until the text
    /// and this table follow.</summary>
    [Fact]
    public void TheHelpAboutAChatRule_NamesHowManyChannelsTheListOffers()
    {
        Assert.Equal((200, 12), (EveMultiPreview.SettingsUi.CustomRulesModel.MaxChannelsOffered, LogMonitorService.ChannelLogsTaken));
        var twelve = new Dictionary<string, string>
        {
            ["en"] = "twelve", ["de"] = "zwölf", ["fr"] = "douze", ["es"] = "doce", ["it"] = "dodici",
            ["ru"] = "двенадцат", ["zh"] = "十二", ["ja"] = "12", ["ko"] = "열두",
        };
        foreach (var lang in Languages)
        {
            var help = Catalog[lang]["L.Help.alerts.custom.chat.Body"];
            Assert.True(Says(help, "200"), $"{lang}: the chat rule's help doesn't say 200");
            Assert.True(help.Contains(twelve[lang], StringComparison.Ordinal), $"{lang}: the chat rule's help doesn't say twelve");
        }
    }

    /// <summary>Plan 27 (Task 6, IDEAS P91): the help about the backups says the unreadable-file prompt, the save bar
    /// and the error log name the line of the first problem, in every language; the file it points at is the code's.</summary>
    [Fact]
    public void TheHelpAboutAnUnreadableSettingsFile_NamesTheErrorLog_InEveryLanguage()
    {
        Assert.Equal("error_log.txt", Path.GetFileName(AppPaths.ErrorLogPath));
        // The word for "line" in each language (the claim is the line, not a column or a value; the number itself is
        // pinned by the Task 5 tests).
        var line = new Dictionary<string, string>
        {
            ["en"] = "which line", ["de"] = "Zeile", ["fr"] = "ligne", ["es"] = "línea", ["it"] = "riga",
            ["ru"] = "строк", ["zh"] = "行", ["ja"] = "行", ["ko"] = "줄",
        };
        foreach (var lang in Languages)
        {
            var help = Catalog[lang]["L.Help.app.profiles.backups.Body"];
            Assert.Contains("error_log.txt", help);
            Assert.True(help.Contains(line[lang], StringComparison.Ordinal), $"{lang}: the backups help doesn't say the line");
        }
    }

    private static string Number(int value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Whether a text states this number: the digits, with no digit before or behind them.</summary>
    private static bool Says(string text, string number) => Regex.IsMatch(text, $@"(?<!\d){Regex.Escape(number)}(?!\d)");
}
