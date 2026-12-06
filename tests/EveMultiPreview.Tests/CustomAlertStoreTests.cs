using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using EveMultiPreview.Models;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #8: the file of custom rules. Whatever is in it, MultiPreview starts: a file it can't use is moved
/// aside, kept, and reported, and what it does read is held to limits. Every file here is in a temp folder.</summary>
public class CustomAlertStoreTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 10, 10, 14, 2, 0);
    private readonly TempDir _t = new();
    public void Dispose() => _t.Dispose();

    private string Folder => _t.File("settings");
    private string RulesFile => Path.Combine(Folder, CustomAlertStore.FileName);
    private string ErrorFile => _t.File("error_log.txt");
    private ErrorLog? _errors;
    private ErrorLog Errors => _errors ??= new ErrorLog(() => ErrorFile);

    private CustomAlertStore Store() => new(Folder, Errors, () => Now);

    private CustomAlertStore Loaded(string fileText)
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(RulesFile, fileText, new UTF8Encoding(false));
        var store = Store();
        store.Load();
        return store;
    }

    private static CustomAlertRule Full() => new()
    {
        Id = "ab12cd34", Name = "Cyno watch", Enabled = true, Kind = CustomRules.KindRegex, Pattern = @"cyno\s+(up|lit)", CaseSensitive = true,
        Source = CustomRules.SourceChat, Channel = "Fleet", Characters = new List<string> { "Fixture Alpha", "golden delta" },
        Severity = "critical", Sound = @"C:\sounds\cyno.wav", QuietSeconds = 30, IgnoreOwn = false, Once = true,
    };

    private string[] SetAside() => Directory.Exists(Folder)
        ? Directory.GetFiles(Folder, "custom_alerts_unreadable_*.json").Select(f => Path.GetFileName(f)!).OrderBy(n => n, StringComparer.Ordinal).ToArray()
        : Array.Empty<string>();

    [Fact]
    public void WithNoFile_ThereAreNoRules_AndNothingIsWrong()
    {
        var store = Store();
        store.Load();
        Assert.Empty(store.Rules);
        Assert.Equal(0, Errors.Count);
        Assert.False(Directory.Exists(Folder));                               // reading makes no folder and no file
    }

    [Fact]
    public void EveryField_SurvivesASaveAndALoad()
    {
        var store = Store();
        int changed = 0;
        store.Changed += () => changed++;
        var plain = new CustomAlertRule { Id = "ef56ab78", Name = "Ping", Pattern = "ping" };
        Assert.True(store.Save(new[] { Full(), plain }));
        Assert.Equal(1, changed);

        var again = Store();
        again.Load();
        var rule = again.Rules[0];
        Assert.Equal(("ab12cd34", "Cyno watch", true, "regex", @"cyno\s+(up|lit)", true, "chat", "Fleet", "critical", @"C:\sounds\cyno.wav", 30, false),
            (rule.Id, rule.Name, rule.Enabled, rule.Kind, rule.Pattern, rule.CaseSensitive, rule.Source, rule.Channel, rule.Severity, rule.Sound, rule.QuietSeconds, rule.IgnoreOwn));
        Assert.True(rule.Once);                                               // P67: kept
        Assert.Equal(new[] { "Fixture Alpha", "golden delta" }, rule.Characters);
        var second = again.Rules[1];
        Assert.Equal(("ef56ab78", false, "text", "game", "", "warning", "", (int?)null, true),
            (second.Id, second.Enabled, second.Kind, second.Source, second.Channel, second.Severity, second.Sound, second.QuietSeconds, second.IgnoreOwn));
        Assert.False(second.Once);                                            // and off for a rule that never said
        Assert.Empty(second.Characters);

        var bytes = File.ReadAllBytes(RulesFile);
        Assert.NotEqual(0xEF, bytes[0]);                                      // UTF-8, no byte order mark
        Assert.Contains("\"version\": 1", File.ReadAllText(RulesFile));
        Assert.Equal(new[] { CustomAlertStore.FileName }, Directory.GetFiles(Folder).Select(Path.GetFileName));   // no temporary file left
        Assert.Equal(0, Errors.Count);
    }

    /// <summary>P67: a file written before "once" existed loads with it off and every other field as it was; saving
    /// it keeps the other fields, and a rule that turns it on keeps it through a save and a load.</summary>
    [Fact]
    public void ARulesFileWithoutOnce_LoadsWithItOff_AndASaveChangesNothingElse()
    {
        var store = Loaded("{ \"version\": 1, \"rules\": [ { \"id\": \"ab12cd34\", \"name\": \"Old rule\", \"enabled\": true, \"kind\": \"text\", " +
            "\"pattern\": \"cyno\", \"source\": \"chat\", \"channel\": \"Fleet\", \"severity\": \"critical\", \"ignoreOwn\": false } ] }");
        var old = store.Rules.Single();
        Assert.Equal((false, "ab12cd34", "Old rule", true, "chat", "Fleet", "critical", false), (old.Once, old.Id, old.Name, old.Enabled, old.Source, old.Channel, old.Severity, old.IgnoreOwn));

        Assert.True(store.Save(store.Rules));
        var again = Store();
        again.Load();
        var kept = again.Rules.Single();
        Assert.Equal((false, "ab12cd34", "Old rule", true, "chat", "Fleet", "critical", false), (kept.Once, kept.Id, kept.Name, kept.Enabled, kept.Source, kept.Channel, kept.Severity, kept.IgnoreOwn));

        kept.Once = true;
        Assert.True(again.Save(new[] { kept }));
        var third = Store();
        third.Load();
        Assert.True(third.Rules.Single().Once);
        Assert.Contains("\"once\": true", File.ReadAllText(RulesFile));          // the file's word for it
        Assert.True(Full().Clone().Once);                                     // a copy keeps it too
    }

    [Fact]
    public void Rules_AreHandedOutAsCopies()
    {
        var store = Store();
        store.Save(new[] { Full() });
        store.Rules[0].Name = "changed without saving";
        Assert.Equal("Cyno watch", store.Rules[0].Name);
    }

    /// <summary>Review Focus: a rules file that isn't one. It is kept under another name, with every byte, and
    /// MultiPreview runs without custom rules.</summary>
    [Theory]
    [InlineData("not json at all")]
    [InlineData("{ \"rules\": [ { \"name\": ")]                               // cut off by a crash or a bad copy
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("\"text\"")]
    [InlineData("{ \"rules\": null }")]
    [InlineData("{ \"rules\": \"all of them\" }")]
    [InlineData("{ \"rules\": [ { \"enabled\": \"yes\" } ] }")]              // a wrong type
    [InlineData("{ \"rules\": [ { \"quietSeconds\": 99999999999999999999 } ] }")]
    public void AFileThatIsNoRulesFile_IsSetAside_AndTheAppRunsWithoutRules(string fileText)
    {
        var store = Loaded(fileText);
        Assert.Empty(store.Rules);
        Assert.False(File.Exists(RulesFile));
        Assert.Equal(new[] { "custom_alerts_unreadable_2026-10-10_14-02-00.json" }, SetAside());
        Assert.Equal(fileText, File.ReadAllText(Path.Combine(Folder, SetAside()[0])));
        Assert.Equal(1, Errors.Count);
        var log = File.ReadAllText(ErrorFile);
        Assert.Contains("Custom alerts: the rules file", log);
        Assert.Contains("custom_alerts_unreadable_2026-10-10_14-02-00.json", log);
        Assert.DoesNotContain("all of them", log);                           // nothing of the file's own text
        Assert.DoesNotContain(_t.Path, log);
    }

    [Fact]
    public void ASecondBadFileInTheSameSecond_GetsItsOwnName()
    {
        Loaded("one");
        Loaded("two");
        Assert.Equal(new[] { "custom_alerts_unreadable_2026-10-10_14-02-00.json", "custom_alerts_unreadable_2026-10-10_14-02-00_2.json" }, SetAside());
        Assert.Equal("one", File.ReadAllText(Path.Combine(Folder, SetAside()[0])));
        Assert.Equal("two", File.ReadAllText(Path.Combine(Folder, SetAside()[1])));
    }

    [Fact]
    public void AFileLargerThanARulesFileCanBe_IsSetAsideUnread()
    {
        var huge = "{ \"rules\": [], \"padding\": \"" + new string('x', CustomAlertStore.MaxFileBytes) + "\" }";   // valid JSON, and too large
        var store = Loaded(huge);
        Assert.Empty(store.Rules);
        Assert.Single(SetAside());
        Assert.Contains("larger than a rules file can be", File.ReadAllText(ErrorFile));

        // Just under the limit it is read.
        File.Delete(Path.Combine(Folder, SetAside()[0]));
        var fits = "{ \"rules\": [], \"padding\": \"" + new string('x', CustomAlertStore.MaxFileBytes - 100) + "\" }";
        Loaded(fits);
        Assert.Empty(SetAside());
    }

    [Fact]
    public void ADeeplyNestedFile_IsSetAside()
    {
        var store = Loaded("{ \"rules\": " + new string('[', 64) + new string(']', 64) + " }");
        Assert.Empty(store.Rules);
        Assert.Single(SetAside());
    }

    /// <summary>Review Focus: what a file holds is held to limits as it loads, and a rule that can't run is never on.</summary>
    [Fact]
    public void WhatAFileHolds_IsHeldToItsLimits()
    {
        string Text(int i) => "{ \"id\": \"rule" + i.ToString("0000") + "\", \"name\": \"Rule " + i + "\", \"enabled\": true, \"pattern\": \"cyno\" }";
        var odd = new[]
        {
            "{ \"id\": \"../../evil\", \"name\": \"" + new string('n', 200) + "\", \"enabled\": true, \"pattern\": \"cyno\" }",
            "{ \"id\": \"rule0000\", \"name\": \"same id\", \"enabled\": true, \"pattern\": \"cyno\" }",
            "{ \"name\": \"too long a pattern\", \"enabled\": true, \"pattern\": \"" + new string('p', CustomRules.MaxPattern + 1) + "\" }",
            "{ \"name\": \"broken\", \"enabled\": true, \"kind\": \"regex\", \"pattern\": \"(unclosed\" }",
            "{ \"name\": \"from the future\", \"enabled\": true, \"kind\": \"glob\", \"pattern\": \"cy*\", \"somethingNew\": { \"a\": [1, 2] } }",
            "{ \"name\": null, \"enabled\": true, \"pattern\": null, \"kind\": null, \"source\": null, \"channel\": null, \"characters\": null, \"severity\": null, \"sound\": null }",
            "{ \"name\": \"line\\r\\nbreak\\u0000\", \"enabled\": true, \"pattern\": \"cyno\", \"quietSeconds\": -5, \"characters\": [\"Fixture Alpha\", \"fixture alpha\", \"\", null, \"golden delta\"] }",
            "null",
        };
        var rules = string.Join(",\n", odd.Concat(Enumerable.Range(0, 60).Select(Text)));
        var store = Loaded("{ \"version\": 7, \"rules\": [\n" + rules + "\n] }");

        var loaded = store.Rules;
        Assert.Equal(CustomRules.MaxRules, loaded.Count);
        Assert.Empty(SetAside());                                             // the file is fine: it stays
        Assert.Contains("only the first 50 are used", File.ReadAllText(ErrorFile));
        Assert.All(loaded, r => Assert.Matches(@"^[a-z0-9]{4,32}\z", r.Id));
        Assert.Equal(loaded.Count, loaded.Select(r => r.Id).Distinct().Count());
        Assert.Equal(CustomRules.MaxName, loaded[0].Name.Length);
        Assert.Equal(("rule0000", true), (loaded[1].Id, loaded[1].Enabled));  // the first to use an id keeps it
        Assert.NotEqual("rule0000", loaded[8].Id);                            // the later one of the same id gets a new one
        Assert.Equal((false, CustomRules.MaxPattern + 1), (loaded[2].Enabled, loaded[2].Pattern.Length));   // kept as written, and off
        Assert.Equal((false, "(unclosed"), (loaded[3].Enabled, loaded[3].Pattern));
        Assert.Equal((false, "glob"), (loaded[4].Enabled, loaded[4].Kind));
        Assert.Equal((false, "", "", ""), (loaded[5].Enabled, loaded[5].Name, loaded[5].Pattern, loaded[5].Severity));
        Assert.Empty(loaded[5].Characters);
        Assert.Equal(("line break", 0), (loaded[6].Name, loaded[6].QuietSeconds));   // a line break in a name is a space (PlainText.OneLine)
        Assert.Equal(new[] { "Fixture Alpha", "golden delta" }, loaded[6].Characters);
        Assert.All(loaded.Where(r => r.Enabled), r => Assert.Equal(CustomRuleProblem.None, CustomRuleCheck.Problem(r, loaded)));
    }

    /// <summary>Review Focus: a rules file can come from another player. A sound that is not a file on a drive of
    /// this PC is dropped as the file loads (and as it is saved), so playing an alert never reaches for another
    /// computer. The rule itself stays, and stays on: it plays the default sound.</summary>
    [Theory]
    [InlineData(@"C:\Sounds\ping.wav", @"C:\Sounds\ping.wav")]
    [InlineData("  d:/sounds/ping.mp3 ", "d:/sounds/ping.mp3")]
    [InlineData(@"\\server\share\ping.wav", "")]
    [InlineData("//server/share/ping.wav", "")]
    [InlineData(@"\\?\UNC\server\share\ping.wav", "")]
    [InlineData(@"\\?\C:\Sounds\ping.wav", "")]
    [InlineData(@"\\.\pipe\ping", "")]
    [InlineData("http://example.invalid/ping.wav", "")]
    [InlineData("file://server/share/ping.wav", "")]
    [InlineData("ping.wav", "")]
    [InlineData(@"..\ping.wav", "")]
    [InlineData("C:ping.wav", "")]
    [InlineData("C:", "")]
    [InlineData("", "")]
    // T5-m6: nor anything that is no plain file name under a drive letter.
    [InlineData(@"C:\Sounds\*.wav", "")]                                     // a wildcard
    [InlineData(@"C:\Sounds\pi?g.wav", "")]
    [InlineData(@"C:\Sounds\ping.wav:hidden", "")]                           // a stream of a file
    [InlineData(@"C:\Sounds:hidden\ping.wav", "")]
    [InlineData(@"C:\Sounds\..\ping.wav", "")]                               // a way back up
    [InlineData(@"C:\..\ping.wav", "")]
    [InlineData("C:/Sounds/../ping.wav", "")]
    [InlineData(@"C:\Sounds\.\ping.wav", "")]
    [InlineData(@"C:\Sounds\ping.wav.", "")]                                 // a name Windows would read as another: it drops the dot
    [InlineData(@"C:\Sounds \ping.wav", "")]                                 // or the space
    [InlineData(@"C:\Sounds.\ping.wav", "")]
    [InlineData(@"C:\CON", "")]                                              // a device, not a file: a part that is a device's name
    [InlineData(@"C:\Sounds\NUL", "")]
    [InlineData(@"C:\PRN\ping.wav", "")]
    [InlineData(@"C:\aux\ping.wav", "")]
    [InlineData(@"C:\COM1\ping.wav", "")]
    [InlineData(@"C:\Sounds\COM0", "")]
    [InlineData("c:/sounds/com9", "")]
    [InlineData(@"C:\LPT0\ping.wav", "")]
    [InlineData("d:/sounds/Lpt9", "")]
    // P71: a part whose name before its first "." is a device's name is the device, whatever follows the dot.
    [InlineData(@"C:\Sounds\con.wav", "")]
    [InlineData(@"C:\Sounds\CON.WAV", "")]
    [InlineData(@"C:\Sounds\Con.Air (1997)\theme.wav", "")]                  // a file or a folder: Windows can make neither
    [InlineData(@"C:\Sounds\nul.tar.gz", "")]
    [InlineData(@"C:\Sounds\AUX.wav", "")]
    [InlineData("d:/sounds/lpt9.mp3", "")]
    [InlineData(@"C:\Sounds\COM5 .wav", "")]                                 // spaces behind the name are dropped
    [InlineData(@"C:\Sounds\prn   .wav", "")]
    [InlineData(@"C:\Sounds\nul.d\ping.wav", "")]                            // a folder with an extension
    [InlineData(@"C:\aux.x\y\ping.wav", "")]
    [InlineData("C:\\Sounds\\LPT\u00B9.wav", "")]                            // the superscript digits Windows keeps
    [InlineData("C:\\Sounds\\com\u00B3.x\\ping.wav", "")]
    // Only the name before the first "." counts: a device's name after it, or with more letters or words, is a name like any other.
    [InlineData(@"C:\Sounds\x.con", @"C:\Sounds\x.con")]
    [InlineData(@"C:\Sounds\ping.nul.wav", @"C:\Sounds\ping.nul.wav")]
    [InlineData(@"C:\Sounds\CON (1997)\theme.wav", @"C:\Sounds\CON (1997)\theme.wav")]
    [InlineData(@"C:\Sounds\xcon.wav", @"C:\Sounds\xcon.wav")]
    [InlineData(@"C:\Sounds\console.wav", @"C:\Sounds\console.wav")]         // nor is a name that only begins like one
    [InlineData(@"C:\Sounds\nullsec.wav", @"C:\Sounds\nullsec.wav")]
    [InlineData(@"C:\Sounds\COM10.wav", @"C:\Sounds\COM10.wav")]
    [InlineData(@"C:\Sounds\COM10", @"C:\Sounds\COM10")]
    [InlineData(@"C:\Sounds\COM.wav", @"C:\Sounds\COM.wav")]
    [InlineData(@"C:\Sounds\COM", @"C:\Sounds\COM")]
    // Only the ASCII digits make a device: Windows keeps no full-width or Arabic-Indic digit.
    [InlineData("C:\\Sounds\\COM\uFF11.wav", "C:\\Sounds\\COM\uFF11.wav")]
    [InlineData("C:\\Sounds\\LPT\u0663", "C:\\Sounds\\LPT\u0663")]
    [InlineData(@"C:\CONfig\my.sound..v2.wav", @"C:\CONfig\my.sound..v2.wav")]
    [InlineData(@"C:\Sounds\ping pong.wav", @"C:\Sounds\ping pong.wav")]
    public void ARulesSound_IsAFileOnADriveOfThisPc_OrNone(string written, string kept)
    {
        Assert.Equal(kept, CustomRuleCheck.LocalSound(written));
        var store = Loaded("{ \"rules\": [ { \"id\": \"ab12cd34\", \"name\": \"Ping\", \"enabled\": true, \"pattern\": \"ping\", \"sound\": "
            + System.Text.Json.JsonSerializer.Serialize(written) + " } ] }");
        Assert.Equal((kept, true), (store.Rules[0].Sound, store.Rules[0].Enabled));

        var rule = Full();
        rule.Sound = written;
        Assert.True(store.Save(new[] { rule }));
        Assert.Equal(kept, store.Rules[0].Sound);
    }

    /// <summary>P71: the names Windows keeps for devices, every one of them, in any case: CON, PRN, AUX, NUL, and COM
    /// and LPT followed by a digit from 0 to 9 or by a superscript 1, 2 or 3. A path part whose name before its first
    /// "." (spaces behind it dropped) is one of them is no file, with an extension or without ("con.wav" is the
    /// device CON to Windows 10); a name that only begins like one, or has one after its first ".", is.</summary>
    [Fact]
    public void ADevicesName_IsNoSound_WithOrWithoutAnExtension_AndAnotherNameIs()
    {
        var digits = "0123456789".Select(d => d.ToString()).Concat(new[] { ((char)0xB9).ToString(), ((char)0xB2).ToString(), ((char)0xB3).ToString() }).ToArray();
        var devices = new[] { "CON", "PRN", "AUX", "NUL" }.Concat(digits.Select(d => "COM" + d)).Concat(digits.Select(d => "LPT" + d)).ToArray();
        Assert.Equal(30, devices.Length);
        foreach (var device in devices)
        {
            foreach (var name in new[] { device, device.ToLowerInvariant(), device[..1] + device[1..].ToLowerInvariant() })
            {
                foreach (var refused in new[] { name, name + ".wav", name + ".WAV", name + ".tar.gz", name + ".Air (1997)", name + " .wav", name + "   .wav", name + "." + name })
                {
                    Assert.True(CustomRuleCheck.LocalSound(@"C:\Sounds\" + refused) == "", $"{refused} as the file");
                    Assert.True(CustomRuleCheck.LocalSound(@"C:\" + refused + @"\ping.wav") == "", $"{refused} as a folder");
                    Assert.True(CustomRuleCheck.LocalSound("d:/sounds/" + refused + "/deeper/ping.wav") == "", $"{refused} as a folder, with slashes");
                }
                foreach (var file in new[] { name + "x", "x" + name, name + " (1997)", name + "x.wav", "x" + name + ".wav", "x." + name, "ping." + name + ".wav", name + "_.wav" })
                {
                    Assert.True(CustomRuleCheck.LocalSound(@"C:\Sounds\" + file) == @"C:\Sounds\" + file, $"{file} as the file");
                    Assert.True(CustomRuleCheck.LocalSound(@"C:\" + file + @"\theme.wav") == @"C:\" + file + @"\theme.wav", $"{file} as a folder");
                }
            }
        }
        // A superscript digit that Windows does not keep, and a fourth character that is no digit at all.
        Assert.Equal(@"C:\Sounds\COM" + (char)0x2074, CustomRuleCheck.LocalSound(@"C:\Sounds\COM" + (char)0x2074));
        Assert.Equal(@"C:\Sounds\LPTx", CustomRuleCheck.LocalSound(@"C:\Sounds\LPTx"));
        Assert.Equal(@"C:\Sounds\LPTx.wav", CustomRuleCheck.LocalSound(@"C:\Sounds\LPTx.wav"));
        Assert.Equal(@"C:\Sounds\COM10.wav", CustomRuleCheck.LocalSound(@"C:\Sounds\COM10.wav"));
    }

    [Fact]
    public void ARulesSound_HasALimit_AndNeedNotBeThere()
    {
        Assert.Equal("", CustomRuleCheck.LocalSound(null));
        Assert.Equal("", CustomRuleCheck.LocalSound(@"C:\" + new string('s', CustomRules.MaxSound)));
        Assert.Equal(CustomRules.MaxSound, CustomRuleCheck.LocalSound(@"C:\" + new string('s', CustomRules.MaxSound - 3)).Length);
        Assert.Equal("", CustomRuleCheck.LocalSound("C:\\sounds\\pi" + (char)0 + "ng.wav"));
    }

    [Fact]
    public void Saving_HoldsTheRulesToTheSameLimits()
    {
        var store = Store();
        var broken = Full();
        broken.Pattern = "(unclosed";
        var many = Enumerable.Range(0, 70).Select(i => new CustomAlertRule { Id = "same", Name = "Rule " + i, Enabled = true, Pattern = "x" });
        Assert.True(store.Save(new[] { broken }.Concat(many)));
        Assert.Equal(CustomRules.MaxRules, store.Rules.Count);
        Assert.False(store.Rules[0].Enabled);                                 // a rule with a broken pattern can't be on
        Assert.Equal(CustomRules.MaxRules, store.Rules.Select(r => r.Id).Distinct().Count());
    }

    [Fact]
    public void ASaveThatFails_LeavesTheOldRules_AndSaysSo()
    {
        var store = Store();
        Assert.True(store.Save(new[] { Full() }));
        var before = File.ReadAllBytes(RulesFile);
        int changed = 0;
        store.Changed += () => changed++;

        using (new FileStream(RulesFile, FileMode.Open, FileAccess.Read, FileShare.None))   // another program holds the file
            Assert.False(store.Save(Array.Empty<CustomAlertRule>()));

        Assert.Equal(before, File.ReadAllBytes(RulesFile));
        Assert.Single(store.Rules);
        Assert.Equal(0, changed);
        Assert.Equal(1, Errors.Count);
        Assert.Equal(new[] { CustomAlertStore.FileName }, Directory.GetFiles(Folder).Select(Path.GetFileName));   // the temporary file is gone
    }

    /// <summary>A file another program holds open isn't a bad file: it stays where it is, and this session has no rules.
    /// The other program here writes to the file and lets it be renamed (T5-m8): it can't be read, and it could be
    /// moved aside, so only leaving it alone passes. (Held with no sharing at all, it couldn't be moved either, and
    /// a store that tried to set it aside looked the same.)</summary>
    [Fact]
    public void AFileThatCantBeOpened_IsNotSetAside()
    {
        Store().Save(new[] { Full() });
        var store = Store();
        using (new FileStream(RulesFile, FileMode.Open, FileAccess.Write, FileShare.Read | FileShare.Delete))
            store.Load();
        Assert.Empty(store.Rules);
        Assert.True(File.Exists(RulesFile));
        Assert.Empty(SetAside());
        Assert.Equal(1, Errors.Count);
        Assert.Contains("the rules file could not be opened; MultiPreview runs without custom rules this time", File.ReadAllText(ErrorFile));
        store.Load();                                                         // free again: the rules are there
        Assert.Single(store.Rules);
    }

    [Fact]
    public void TheRulesFile_IsNeverWrittenThroughALink()
    {
        var elsewhere = _t.File("elsewhere");
        Directory.CreateDirectory(elsewhere);
        SettingsHomeTests.Junction(Folder, elsewhere);
        Assert.False(Store().Save(new[] { Full() }));
        Assert.Empty(Directory.GetFileSystemEntries(elsewhere));
        Assert.Equal(1, Errors.Count);
    }

    // ── fix round B: ids, names, what a file can hold, who hears of a save ──

    /// <summary>The two characters that start a JSON escape, kept apart so that nothing that writes this file can take
    /// an escape in it for the character itself.</summary>
    private const string U = "\\" + "u";

    private static readonly string Emoji = char.ConvertFromUtf32(0x1F600);

    /// <summary>T5-m1, T5-m8: an id is 4 to 32 lower-case letters and digits to its very end, and nothing else. Any
    /// other is replaced by one of MultiPreview's own, when a file loads and when the rules are saved.</summary>
    [Theory]
    [InlineData("abcd", true)]
    [InlineData("a1b2c3d4", true)]
    [InlineData("0123456789abcdef0123456789abcdef", true)]                   // 32
    [InlineData("abc", false)]
    [InlineData("0123456789abcdef0123456789abcdef0", false)]                 // 33
    [InlineData("ABCD1234", false)]
    [InlineData("ab-12cd", false)]
    [InlineData("ab 12cd", false)]
    [InlineData("../../evil", false)]
    [InlineData("", false)]
    [InlineData("abcd\n", false)]                                            // "$" lets a line break at the end pass
    [InlineData("\nabcd", false)]
    public void AnId_IsFourTo32LowerCaseLettersAndDigits_ToItsVeryEnd(string id, bool kept)
    {
        var store = Loaded("{ \"rules\": [ { \"id\": " + System.Text.Json.JsonSerializer.Serialize(id) + ", \"name\": \"Ping\", \"enabled\": true, \"pattern\": \"ping\" } ] }");
        var rule = Assert.Single(store.Rules);
        Assert.Equal(kept, rule.Id == id);
        Assert.Matches(@"^[a-z0-9]{4,32}\z", rule.Id);
        Assert.True(rule.Enabled);

        var given = Full();
        given.Id = id;
        Assert.True(store.Save(new[] { given }));
        Assert.Equal(kept, store.Rules[0].Id == id);
        Assert.Matches(@"^[a-z0-9]{4,32}\z", store.Rules[0].Id);
    }

    /// <summary>What a name is after a save and a load; both hold the same.</summary>
    private string SavedName(string name)
    {
        var store = Store();
        var rule = Full();
        rule.Name = name;
        Assert.True(store.Save(new[] { rule }));
        var again = Store();
        again.Load();
        Assert.Equal(store.Rules[0].Name, again.Rules[0].Name);
        Assert.DoesNotContain((char)0xFFFD, again.Rules[0].Name);            // nothing was written as "can't be written"
        return again.Rules[0].Name;
    }

    /// <summary>T5-m2, T7-4, T7-2: a rule's name is only ever shown, so it is kept as text that is safe to show
    /// (PlainText.OneLine): one line, no character that hides or turns the text round, no half of a character, at
    /// most 40 units, and a cut never parts the two halves of a character.</summary>
    [Fact]
    public void ARulesName_IsKeptAsOneLineThatIsSafeToShow()
    {
        string zeroWidth = ((char)0x200B).ToString(), turnRound = ((char)0x202E).ToString(), lineSeparator = ((char)0x2028).ToString();

        Assert.Equal("Cyno watch now", SavedName("  Cyno" + turnRound + " watch" + lineSeparator + "now\t"));
        Assert.Equal("Cyno watch", SavedName("Cy" + zeroWidth + "no \r\n watch"));
        Assert.Equal("Fleet " + Emoji, SavedName("Fleet " + Emoji));
        // 39 letters and an emoji are 41 units. The cut at 40 would fall between the emoji's halves: it goes whole.
        Assert.Equal(new string('n', 39), SavedName(new string('n', 39) + Emoji));
        Assert.Equal(new string('n', 38) + Emoji, SavedName(new string('n', 38) + Emoji + "tail"));
        // Half a character, as a text box leaves one that cuts at 40 units: it is no text, and goes.
        Assert.Equal("Cyno watch", SavedName("Cyno" + Emoji[0] + " watch" + Emoji[1]));
        Assert.Equal(0, Errors.Count);
    }

    /// <summary>T7-4: a name of nothing that shows (spaces, zero-width characters, marks that turn the text round) is
    /// no name: its rule can't be on, and says so before it is ever saved.</summary>
    [Fact]
    public void ANameOfNothingThatShows_IsNoName_AndItsRuleIsOff()
    {
        var rule = Full();
        rule.Name = " " + (char)0x200B + (char)0x200D + (char)0x202E + (char)0x2028 + (char)0xFEFF;
        Assert.Equal(CustomRuleProblem.NameEmpty, CustomRuleCheck.Problem(rule));
        var store = Store();
        Assert.True(store.Save(new[] { rule }));
        Assert.Equal(("", false), (store.Rules[0].Name, store.Rules[0].Enabled));
        Assert.Equal(CustomRuleProblem.NameEmpty, CustomRuleCheck.Problem(store.Rules[0]));
    }

    /// <summary>T7-2: half a character written as an escape. The JSON reader refuses a whole file for one, and a
    /// session's rules were gone with it. It is taken out, wherever it stands, and the file loads; a whole character
    /// written as two escapes stays, and so does a backslash that merely stands before the same letters.</summary>
    [Fact]
    public void AFileHoldingHalfACharacter_LoadsWithItRemoved()
    {
        string high = U + "d83d", low = U + "DE00";
        var store = Loaded("{ \"rules\": [ "
            + "{ \"id\": \"ab12cd34\", \"name\": \"Cyno" + high + " watch" + low + "\", \"enabled\": true, \"pattern\": \"cy" + low + "no" + high + "\", "
            + "\"characters\": [\"Fixture" + high + " Alpha\"], \"source\": \"chat\", \"channel\": \"Fle" + low + "et\" }, "
            + "{ \"id\": \"ef56ab78\", \"name\": \"Smile " + high + low + "\", \"enabled\": true, \"kind\": \"regex\", \"pattern\": \"" + "\\\\" + "ud83d|x\" } ] }");

        Assert.Empty(SetAside());
        Assert.True(File.Exists(RulesFile));
        Assert.Equal(0, Errors.Count);
        var rule = store.Rules[0];
        Assert.Equal(("Cyno watch", "cyno", "Fleet", true), (rule.Name, rule.Pattern, rule.Channel, rule.Enabled));
        Assert.Equal(new[] { "Fixture Alpha" }, rule.Characters);
        Assert.Equal(("Smile " + Emoji, "\\" + "ud83d|x", true), (store.Rules[1].Name, store.Rules[1].Pattern, store.Rules[1].Enabled));

        Assert.True(store.Save(store.Rules));                                // and what was loaded can be saved
        var again = Store();
        again.Load();
        Assert.Equal(("Cyno watch", "Smile " + Emoji), (again.Rules[0].Name, again.Rules[1].Name));
    }

    /// <summary>T7-2 for the pattern: a text box that cuts at 500 units can leave half a character at a pattern's end.
    /// It never keeps the rules from being saved, and what the store holds is what the file holds: the half is gone
    /// from both, and nothing else of the pattern is touched (not its spaces, not a zero-width character).</summary>
    [Fact]
    public void HalfACharacterInAPattern_IsTakenOut_AndNothingElse()
    {
        string nonJoiner = ((char)0x200C).ToString();
        var rule = Full();
        rule.Kind = CustomRules.KindText + Emoji[1];
        rule.Severity = Emoji[0] + "critical";
        rule.Sound = "C:/sounds/cy" + Emoji[0] + "no.wav";
        rule.Pattern = "  cyno" + Emoji[0] + "  up" + nonJoiner + " " + Emoji + Emoji[1] + " ";
        var store = Store();
        Assert.True(store.Save(new[] { rule }));
        Assert.Equal("  cyno  up" + nonJoiner + " " + Emoji + " ", store.Rules[0].Pattern);
        Assert.Equal((CustomRules.KindText, "critical", "C:/sounds/cyno.wav"), (store.Rules[0].Kind, store.Rules[0].Severity, store.Rules[0].Sound));
        var again = Store();
        again.Load();
        var (kept, read) = (store.Rules[0], again.Rules[0]);
        Assert.Equal((kept.Pattern, kept.Kind, kept.Severity, kept.Sound, kept.Source), (read.Pattern, read.Kind, read.Severity, read.Sound, read.Source));
        Assert.True(read.Enabled);
        Assert.DoesNotContain((char)0xFFFD, File.ReadAllText(RulesFile));
        Assert.Equal(0, Errors.Count);
    }

    /// <summary>T5-m3: an entry of the character list that is blank once it is cleaned is no character.</summary>
    [Fact]
    public void ACharacterThatIsBlankOnceItIsCleaned_IsDropped()
    {
        var store = Loaded("{ \"rules\": [ { \"id\": \"ab12cd34\", \"name\": \"Ping\", \"enabled\": true, \"pattern\": \"ping\", \"characters\": "
            + "[\"" + U + "0001\", \" " + U + "0007 \", \"\", null, \"  Fixture Alpha \", \"fixture" + U + "0000 alpha\", \"golden delta\"] } ] }");
        Assert.Equal(new[] { "Fixture Alpha", "golden delta" }, store.Rules[0].Characters);

        var rule = Full();
        rule.Characters = new List<string> { ((char)1).ToString(), " ", "Fixture Alpha", Emoji[0].ToString() };
        Assert.True(store.Save(new[] { rule }));
        Assert.Equal(new[] { "Fixture Alpha" }, store.Rules[0].Characters);
    }

    /// <summary>A rule's characters and its channel are compared: with the name in a log's header, and with the
    /// names of log files. Nobody cleaned those, so the store keeps these two as they are, but for control
    /// characters, half characters and their length: a zero-width character or two spaces in a row stay.</summary>
    [Fact]
    public void ACharacterAndAChannel_AreKeptAsTheyAreCompared()
    {
        string nonJoiner = ((char)0x200C).ToString();
        string character = "Fixture" + nonJoiner + "  Alpha", channel = "My" + nonJoiner + "Intel  North";
        var rule = Full();
        rule.Characters = new List<string> { " " + character + "\t", character + (char)7 };
        rule.Channel = "  " + channel + (char)0 + " ";
        var store = Store();
        Assert.True(store.Save(new[] { rule }));
        var again = Store();
        again.Load();
        Assert.Equal((channel, true), (again.Rules[0].Channel, again.Rules[0].Enabled));
        Assert.Equal(new[] { character }, again.Rules[0].Characters);

        // Their limits hold, a cut never leaves half a character, and a channel that is too long stays too long.
        static bool Whole(string text) => !Enumerable.Range(0, text.Length).Any(i =>
            char.IsHighSurrogate(text[i]) ? i + 1 >= text.Length || !char.IsLowSurrogate(text[i + 1])
            : char.IsLowSurrogate(text[i]) && (i == 0 || !char.IsHighSurrogate(text[i - 1])));
        foreach (int letters in new[] { CustomRules.MaxChannel - 1, CustomRules.MaxChannel, CustomRules.MaxChannel + 1, 200 })
        {
            rule.Characters = new List<string> { new string('c', AlertHistory.MaxName - 1) + Emoji + "tail", Emoji[1] + "Fixture" + Emoji[0] + " Alpha" + Emoji[0] };
            rule.Channel = new string('c', letters) + Emoji + "tail";
            Assert.True(store.Save(new[] { rule }));
            var kept = store.Rules[0];
            Assert.Equal(new[] { new string('c', AlertHistory.MaxName - 1), "Fixture Alpha" }, kept.Characters);
            Assert.True(kept.Channel.Length > CustomRules.MaxChannel && kept.Channel.Length <= CustomRules.MaxChannel + 2 && Whole(kept.Channel), $"{letters} letters became {kept.Channel.Length} units");
            Assert.Equal((CustomRuleProblem.ChannelInvalid, false), (CustomRuleCheck.Problem(kept), kept.Enabled));
            again.Load();
            Assert.Equal((kept.Channel, kept.Characters[0]), (again.Rules[0].Channel, again.Rules[0].Characters[0]));
        }
    }

    /// <summary>T5-m8: a file can be well-typed and still nested deeper than a rules file ever is. It is set aside like
    /// any file that isn't one; nesting a rules file could have loads.</summary>
    [Fact]
    public void AWellTypedFileThatIsNestedTooDeep_IsSetAside()
    {
        string Nested(int deep) => "{ \"rules\": [ { \"id\": \"ab12cd34\", \"name\": \"Deep\", \"enabled\": true, \"pattern\": \"cyno\", \"somethingNew\": "
            + new string('[', deep) + new string(']', deep) + " } ] }";

        var store = Loaded(Nested(8));
        Assert.Equal("Deep", Assert.Single(store.Rules).Name);
        Assert.Empty(SetAside());

        store = Loaded(Nested(30));                                          // the JSON reader's own limit is 64
        Assert.Empty(store.Rules);
        Assert.Single(SetAside());
        Assert.Contains("the rules file could not be read", File.ReadAllText(ErrorFile));
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateHardLink(string newName, string existingFile, IntPtr security);

    /// <summary>T5-m8: the rules file is replaced by a new file, never written into, so a crash in the middle of a
    /// save leaves the old rules whole. The file that was there gets a second name first (a hard link: the same file,
    /// and no link the store refuses). After the save that name still holds the old rules: nothing wrote into it.</summary>
    [Fact]
    public void Saving_PutsANewFileInThePlaceOfTheOld_AndNeverWritesIntoIt()
    {
        var store = Store();
        Assert.True(store.Save(new[] { Full() }));
        var before = File.ReadAllBytes(RulesFile);
        var secondName = _t.File("the-file-that-was-there.json");
        Assert.True(CreateHardLink(secondName, RulesFile, IntPtr.Zero), "no second name for the file: the test proves nothing");

        Assert.True(store.Save(Array.Empty<CustomAlertRule>()));

        Assert.Equal(before, File.ReadAllBytes(secondName));
        Assert.NotEqual(before, File.ReadAllBytes(RulesFile));
        var again = Store();
        again.Load();
        Assert.Empty(again.Rules);
        Assert.Equal(new[] { CustomAlertStore.FileName }, Directory.GetFiles(Folder).Select(Path.GetFileName));
    }

    /// <summary>T5-m8: a rules file that is a link is not read, not set aside and not written through. The answer to
    /// "is it a link" is handed in here, so the test shows it on every PC.</summary>
    [Fact]
    public void ARulesFileThatIsALink_IsNeitherReadNorSetAsideNorWrittenThrough()
    {
        Directory.CreateDirectory(Folder);
        Store().Save(new[] { Full() });
        var before = File.ReadAllBytes(RulesFile);
        var asked = new List<string>();
        var store = new CustomAlertStore(Folder, Errors, () => Now, path => { asked.Add(path); return path == RulesFile; });

        store.Load();
        Assert.Empty(store.Rules);
        Assert.Empty(SetAside());
        Assert.Equal(1, Errors.Count);
        Assert.Contains("the rules file is a link", File.ReadAllText(ErrorFile));

        Assert.False(store.Save(new[] { Full(), Full() }));
        Assert.Equal(before, File.ReadAllBytes(RulesFile));
        Assert.Equal(new[] { CustomAlertStore.FileName }, Directory.GetFiles(Folder).Select(Path.GetFileName));
        Assert.Contains(RulesFile, asked);
        Assert.Contains(Folder, asked);                                      // the folder is asked before a save, too
    }

    /// <summary>The same with a real file link, where Windows lets a test make one (Developer Mode, or an
    /// administrator, as on the build server): nothing of what it points at is read, changed or copied, neither by the
    /// store nor by the move of the settings to AppData. Where none can be made, this test is reported as skipped,
    /// with the reason: it used to pass there without having shown anything.</summary>
    [FileLinkFact]
    public void ARealFileLink_IsNeitherReadNorWrittenThroughNorTakenAlong()
    {
        var elsewhere = _t.File("elsewhere");
        var exe = _t.File("exe");
        var appData = _t.File("appdata");
        Directory.CreateDirectory(elsewhere);
        Directory.CreateDirectory(exe);
        new CustomAlertStore(elsewhere, Errors).Save(new[] { Full() });
        var target = Path.Combine(elsewhere, CustomAlertStore.FileName);
        var before = File.ReadAllBytes(target);
        File.WriteAllText(Path.Combine(exe, AppPaths.SettingsFileName), SettingsService.Canonical(new AppSettings()));
        File.CreateSymbolicLink(Path.Combine(exe, CustomAlertStore.FileName), target);

        var store = new CustomAlertStore(exe, Errors);
        store.Load();
        Assert.Empty(store.Rules);
        Assert.False(store.Save(Array.Empty<CustomAlertRule>()));
        Assert.Equal(before, File.ReadAllBytes(target));

        Assert.True(SettingsHome.Resolve(exe, appData).Moved);
        Assert.False(File.Exists(Path.Combine(appData, CustomAlertStore.FileName)));
        Assert.True(SettingsHome.IsLink(Path.Combine(exe, CustomAlertStore.FileName)), "the link was replaced");
    }

    /// <summary>T8-6: whoever follows the rules is told of a save one by one. One that throws costs nothing: the save
    /// is done, the others still hear of it, and the error log gets the exception's type and stack, never its message.</summary>
    [Fact]
    public void AFollowerThatThrows_NeverMakesASaveThrow_AndTheOthersStillHear()
    {
        var store = Store();
        int heard = 0;
        store.Changed += () => throw new InvalidDataException("POISON-MESSAGE");
        store.Changed += () => heard++;
        store.Changed += ThrowsFromANamedPlace;

        Assert.True(store.Save(new[] { Full() }));
        Assert.Equal(1, heard);
        Assert.Single(store.Rules);
        var again = Store();
        again.Load();
        Assert.Single(again.Rules);                                          // the file was written

        Assert.Equal(2, Errors.Count);
        var log = File.ReadAllText(ErrorFile);
        Assert.Contains("CustomAlerts: InvalidOperationException: Custom alerts: something that follows the rules threw when they were saved: InvalidDataException", log);
        Assert.Contains("something that follows the rules threw when they were saved: NotSupportedException", log);
        Assert.Contains(nameof(ThrowsFromANamedPlace), log);                 // the stack says who it was
        Assert.DoesNotContain("POISON-MESSAGE", log);

        Assert.True(store.Save(Array.Empty<CustomAlertRule>()));             // and again: counted, written once
        Assert.Equal(2, heard);
        Assert.Equal(4, Errors.Count);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(ErrorFile), "threw when they were saved: InvalidDataException"));
    }

    private static void ThrowsFromANamedPlace() => throw new NotSupportedException("POISON-MESSAGE");

    /// <summary>T5-m7: the store asks whether each pattern reads, when a file loads and at every save. The answer is
    /// kept (CustomRulePatterns): loading or saving the same rules again builds no regular expression.</summary>
    [Fact]
    public void LoadingAndSavingTheSameRulesAgain_BuildsNoRegularExpression()
    {
        var rules = Enumerable.Range(0, 20).Select(i =>
        {
            var rule = Full();
            rule.Id = "rule" + i.ToString("0000");
            rule.Pattern = "cyno " + Guid.NewGuid().ToString("N") + @"\s+(up|lit)";
            return rule;
        }).ToList();
        var store = Store();
        CustomRulePatterns.Clear();                                          // or what other tests left could fill the 256 on the way
        int before = CustomRulePatterns.Built;
        Assert.True(store.Save(rules));
        Assert.Equal(before + 20, CustomRulePatterns.Built);

        var again = Store();
        again.Load();
        again.Load();
        Assert.True(again.Save(again.Rules));
        Assert.All(again.Rules, r => Assert.True(r.Enabled));
        Assert.Equal(before + 20, CustomRulePatterns.Built);
    }

    // ── the settings move and the hand-back (IDEAS #57) ──

    /// <summary>A copy that ran beside its exe (portable.txt) and is then moved to AppData takes its rules along, as it
    /// takes its layout presets. The original stays.</summary>
    [Fact]
    public void TheMoveToAppData_TakesTheRulesAlong()
    {
        var exe = _t.File("exe");
        var appData = _t.File("appdata");
        Directory.CreateDirectory(exe);
        File.WriteAllText(Path.Combine(exe, AppPaths.SettingsFileName), SettingsService.Canonical(new AppSettings()));
        new CustomAlertStore(exe, Errors).Save(new[] { Full() });

        var home = SettingsHome.Resolve(exe, appData);

        Assert.True(home.Moved);
        var moved = new CustomAlertStore(appData, Errors);
        moved.Load();
        Assert.Equal("Cyno watch", Assert.Single(moved.Rules).Name);
        Assert.True(File.Exists(Path.Combine(exe, CustomAlertStore.FileName)));

        // Rules already in AppData are never replaced, also when the move runs again (T5-I2: with the settings file
        // still in AppData a later start moves nothing at all, and this half could not fail).
        moved.Save(Array.Empty<CustomAlertRule>());
        File.Delete(Path.Combine(appData, AppPaths.SettingsFileName));
        Assert.True(SettingsHome.Resolve(exe, appData).Moved);
        moved.Load();
        Assert.Empty(moved.Rules);
    }

    /// <summary>T5-m9: a rules file is 256 KB at most. A larger file of that name is no rules file: it is not taken
    /// along (the store would only set it aside in AppData), and it stays where it is.</summary>
    [Fact]
    public void AFileLargerThanARulesFileCanBe_IsNotTakenAlong()
    {
        var exe = _t.File("exe");
        var appData = _t.File("appdata");
        Directory.CreateDirectory(exe);
        File.WriteAllText(Path.Combine(exe, AppPaths.SettingsFileName), SettingsService.Canonical(new AppSettings()));
        File.WriteAllText(Path.Combine(exe, "layout_presets.json"), "[]");
        var large = Path.Combine(exe, CustomAlertStore.FileName);
        File.WriteAllText(large, "{ \"rules\": [], \"padding\": \"" + new string('x', CustomAlertStore.MaxFileBytes) + "\" }");

        var home = SettingsHome.Resolve(exe, appData);

        Assert.True(home.Moved);
        Assert.True(File.Exists(Path.Combine(appData, "layout_presets.json")));          // what goes along went along
        Assert.False(File.Exists(Path.Combine(appData, CustomAlertStore.FileName)));
        Assert.True(File.Exists(large));
        Assert.Equal("Custom rules not copied: the file is larger than a rules file can be.", Assert.Single(home.Notes, n => n.Contains("rules")));

        // At the limit it goes along.
        Directory.Delete(appData, recursive: true);
        File.WriteAllBytes(large, new byte[CustomAlertStore.MaxFileBytes]);
        Assert.True(SettingsHome.Resolve(exe, appData).Moved);
        Assert.Equal(CustomAlertStore.MaxFileBytes, new FileInfo(Path.Combine(appData, CustomAlertStore.FileName)).Length);
    }

    /// <summary>T5-m9: a size that can't be read is no size that fits. No file a test can make has one (Windows
    /// answers "not there" for a file it won't describe), so how the size is read is handed in here. A file that is
    /// not there fits: there is nothing to copy, and nothing to say.</summary>
    [Fact]
    public void AFileWhoseSizeCantBeRead_IsNotTakenForARulesFile()
    {
        var file = _t.File(CustomAlertStore.FileName);
        Assert.True(SettingsHome.FitsARulesFile(file));                      // not there
        File.WriteAllBytes(file, new byte[CustomAlertStore.MaxFileBytes]);
        Assert.True(SettingsHome.FitsARulesFile(file));
        File.WriteAllBytes(file, new byte[CustomAlertStore.MaxFileBytes + 1]);
        Assert.False(SettingsHome.FitsARulesFile(file));

        string? asked = null;
        Assert.True(SettingsHome.FitsARulesFile(file, f => { asked = f; return CustomAlertStore.MaxFileBytes; }));
        Assert.Equal(file, asked);
        Assert.False(SettingsHome.FitsARulesFile(file, _ => CustomAlertStore.MaxFileBytes + 1L));
        Assert.True(SettingsHome.FitsARulesFile(file, _ => null));           // not there
        foreach (var cantBeRead in new Exception[] { new IOException("x"), new UnauthorizedAccessException("x"), new System.Security.SecurityException("x"), new NotSupportedException("x") })
            Assert.False(SettingsHome.FitsARulesFile(file, _ => throw cantBeRead));
    }

    /// <summary>Versions up to 2.3.42 have no custom rules and read nothing of the kind, so the hand-back before an
    /// older version is installed leaves the rules where they are, for the return.</summary>
    [Fact]
    public void AHandBackToAnOlderVersion_LeavesTheRulesInTheSettingsFolder()
    {
        var exe = _t.File("exe");
        var appData = _t.File("appdata");
        Directory.CreateDirectory(exe);
        Directory.CreateDirectory(appData);
        var active = Path.Combine(appData, AppPaths.SettingsFileName);
        File.WriteAllText(active, SettingsService.Canonical(new AppSettings { ShowSessionTimer = true }));
        new CustomAlertStore(appData, Errors).Save(new[] { Full() });

        var result = SettingsHome.HandBack(active, exe, Now);

        Assert.Equal(HandBackState.Done, result.State);
        Assert.True(File.Exists(Path.Combine(exe, AppPaths.SettingsFileName)));
        Assert.False(File.Exists(Path.Combine(exe, CustomAlertStore.FileName)));
        Assert.True(File.Exists(Path.Combine(appData, CustomAlertStore.FileName)));
    }
}
