using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using EveMultiPreview.Models;
using EveMultiPreview.Services;

using Rectangle = System.Drawing.Rectangle;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #23: what goes into the bug report, and what never does. Every input is a fixture; nothing here reads this
/// PC's logs, settings or user name.</summary>
public class BugReportTests
{
    private const string User = "fixtureuser", Pc = "FIXTURE-PC", A = "Fixture Alpha";
    private const string Profile = @"C:\Users\fixtureuser";

    [Fact]
    public void LogFileNames_CarryNoCharacterId_WhenNamesAreHidden_AndTheSameIdKeepsTheSameMark()
    {
        var s = new AppSettings();
        s.AccountCharacterMap["9000001"] = new List<string> { "2112000001" };
        var json = SettingsService.Canonical(s);
        var logs = new[]
        {
            new BugReportLog("debug_alerts.log", new[]
            {
                "Reading 20260102_030405_2112000001.txt",
                "Reading 20260102_030406_2112000001.txt again",
                "Reading 20260102_030407_2112000002.txt",
                "Reading 20260102_030408_2112000002.txt.bak and 12345678_123456.txt",
            }),
            new BugReportLog("other.log", new[] { "Opened 20260103_000000_2112000002.txt" }),
        };

        var masked = BugReport.Build(new[] { "" }, new[] { "" }, json, logs, User, Profile, Pc, Array.Empty<string>(), maskNames: true);
        var all = string.Join("\n", masked.Select(f => f.Text));
        Assert.DoesNotContain("2112000001", all);
        Assert.DoesNotContain("2112000002", all);
        var alerts = masked.Single(f => f.Name == "logs/debug_alerts.log").Text.Split('\n');
        Assert.Equal("Reading 20260102_030405_" + BugReport.CharacterIdMark(1) + ".txt", alerts[0]);   // the settings' mark for the same id
        Assert.Equal("Reading 20260102_030406_" + BugReport.CharacterIdMark(1) + ".txt again", alerts[1]);
        Assert.Equal("Reading 20260102_030407_" + BugReport.CharacterIdMark(2) + ".txt", alerts[2]);
        Assert.Equal("Opened 20260103_000000_" + BugReport.CharacterIdMark(2) + ".txt", masked.Single(f => f.Name == "logs/other.log").Text);

        var plain = BugReport.Build(new[] { "" }, new[] { "" }, json, logs, User, Profile, Pc, Array.Empty<string>(), maskNames: false);
        Assert.Contains("20260102_030405_2112000001.txt", plain.Single(f => f.Name == "logs/debug_alerts.log").Text);
    }

    [Fact]
    public void Redact_TakesTheUserOutOfEveryPath_AndThePcName()
    {
        var text = string.Join("\n",
            @"C:\Users\fixtureuser\Documents\EVE\logs",
            @"""ChatLogDirectory"": ""C:\\Users\\fixtureuser\\Documents\\EVE\\logs\\Chatlogs"",",
            "/c/Users/FixtureUser/AppData",
            @"C:\Users\fixtureuser",
            @"C:\Users\fixtureuser is the profile",
            "fixtureusers stays, fixtureuser alone stays",
            @"\\FIXTURE-PC\share and FIXTURE-PCX",
            @"C:\Users\fixtureuser.CORP\AppData");
        var redacted = BugReport.Redact(text, User, Pc).Split('\n');
        Assert.Equal(@"C:\Users\<user>\Documents\EVE\logs", redacted[0]);
        Assert.Equal(@"""ChatLogDirectory"": ""C:\\Users\\<user>\\Documents\\EVE\\logs\\Chatlogs"",", redacted[1]);
        Assert.Equal("/c/Users/<user>/AppData", redacted[2]);
        Assert.Equal(@"C:\Users\<user>", redacted[3]);
        Assert.Equal(@"C:\Users\<user> is the profile", redacted[4]);
        Assert.Equal("fixtureusers stays, fixtureuser alone stays", redacted[5]);
        Assert.Equal(@"\\<pc>\share and FIXTURE-PCX", redacted[6]);
        Assert.Equal(@"C:\Users\<user>.CORP\AppData", redacted[7]);
        Assert.Equal(text, BugReport.Redact(text, "", ""));
    }

    [Fact]
    public void Redact_TakesOutTheProfileFolder_ARenamedAccount_AndTheShortForm()
    {
        var logs = new[] { new BugReportLog("debug_log.txt", new[]
        {
            @"C:\Users\fixtureold\AppData\Roaming\EVE MultiPreview",
            @"C:\Users\fixtureuser.CORP\Documents",
        }) };
        var renamed = BugReport.Build(new[] { "" }, new[] { "" }, "{}", logs, "fixturenew", @"C:\Users\fixtureold\", Pc, Array.Empty<string>(), false);
        Assert.Equal(@"C:\Users\<user>\AppData\Roaming\EVE MultiPreview", renamed[3].Text.Split('\n')[0]);
        var domain = BugReport.Build(new[] { "" }, new[] { "" }, "{}", logs, User, @"C:\Users\fixtureuser.CORP", Pc, Array.Empty<string>(), false);
        Assert.Equal(@"C:\Users\<user>\Documents", domain[3].Text.Split('\n')[1]);

        Assert.Equal(@"C:\Users\<user>\AppData\Local\Temp\evemultipreview_perf.log",
            BugReport.Redact(@"C:\Users\FIXTUR~1\AppData\Local\Temp\evemultipreview_perf.log", new[] { User, "FIXTUR~1" }, Pc));
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern uint GetShortPathNameW(string longPath, [Out] char[] shortPath, uint size);

    [Fact]
    public void UserFolders_HoldTheName_TheProfileFolder_AndItsShortFormWhenWindowsHasOne()
    {
        Assert.Equal(new[] { User, "fixtureuser.CORP" }, BugReport.UserFolders(User, @"C:\Users\fixtureuser.CORP"));
        Assert.Equal(new[] { User }, BugReport.UserFolders(User, ""));

        using var dir = new TempDir();
        var folder = dir.File("fixture long profile folder");
        Directory.CreateDirectory(folder);
        var buffer = new char[32768];
        var length = GetShortPathNameW(folder, buffer, (uint)buffer.Length);
        Assert.True(length > 0);
        var shortLeaf = Path.GetFileName(new string(buffer, 0, (int)length));
        var expected = new[] { User, "fixture long profile folder", shortLeaf }.Distinct(StringComparer.OrdinalIgnoreCase);
        Assert.Equal(expected, BugReport.UserFolders(User, folder));   // the short form only where 8.3 names are on
    }

    /// <summary>A roaming profile on a share is never handed to GetShortPathNameW: asking Windows about \\server\… would
    /// reach the network. Its last folder is still taken out.</summary>
    [Fact]
    public void UserFolders_NeverAskForTheShortFormOfAUncPath()
    {
        var asked = new List<string>();
        string? Short(string path) { asked.Add(path); return null; }
        Assert.Equal(new[] { User, "fixtureuser.CORP" }, BugReport.UserFolders(User, @"\\192.0.2.1\profiles\fixtureuser.CORP", Short));
        Assert.Equal(new[] { User, "fixtureuser.CORP" }, BugReport.UserFolders(User, "//192.0.2.1/profiles/fixtureuser.CORP", Short));
        Assert.Empty(asked);
        Assert.Equal(new[] { User, "fixtureuser.CORP", "FIXTUR~1.COR" }, BugReport.UserFolders(User, @"C:\Users\fixtureuser.CORP", p => @"C:\Users\FIXTUR~1.COR"));
    }

    [Fact]
    public void WithoutWebhook_EmptiesTheKeptLink()
    {
        var json = "{\n    \"PushAlerts\": 1,\n    \"PushDiscordWebhook\": \"dpapi1:AAAAfixture\",\n    \"KeepPcAwake\": 0\n}";
        var clean = BugReport.WithoutWebhook(json);
        Assert.Contains("\"PushDiscordWebhook\": \"\",", clean);
        Assert.DoesNotContain("dpapi1:", clean);
        Assert.Contains("\"KeepPcAwake\": 0", clean);
    }

    [Fact]
    public void Mask_ReplacesEveryKnownName_LongestFirst_AsWholeNames()
    {
        var names = new[] { A, "Fixture Alpha Two", "Fixture Bo", " ", "fixture alpha", "Fixture A.B" };
        Assert.Equal("Character 2 met Character 1 and Fixture Bob; Character 3 said",
            BugReport.Mask("Fixture Alpha Two met fixture ALPHA and Fixture Bob; fixture bo said", names));
        Assert.Equal("Character 4, Fixture AxB, xFixture Alpha", BugReport.Mask("Fixture A.B, Fixture AxB, xFixture Alpha", names));
        Assert.Equal("no names", BugReport.Mask("no names", Array.Empty<string>()));
    }

    [Fact]
    public void Mask_ANameMatchedThroughWiderCaseFolding_IsStillMasked_NotThrown()
    {
        var kelvin = char.ConvertFromUtf32(0x212A);
        Assert.Equal("Character met Character 1", BugReport.Mask("Fixture " + kelvin + "ilo met Fixture Kilo", new[] { "Fixture Kilo" }));
    }

    private static BugReportLog Log(string name, params string[] lines) => new(name, lines);

    [Fact]
    public void Build_LeavesOutTheWebhook_TheUser_AndTheCharacters()
    {
        var json = "{\n    \"PushDiscordWebhook\": \"dpapi1:AAAAfixture\",\n    \"GameLogDirectory\": \"C:\\\\Users\\\\fixtureuser\\\\Gamelogs\",\n    \"Hotkeys\": { \"Fixture Alpha\": \"F1\" }\n}";
        var logs = new[] { Log("debug_log.txt", "[App] 'Fixture Alpha' moved", @"C:\Users\fixtureuser\x") };
        var about = new[] { "EVE MultiPreview 3.0.0", "Settings folder: C:\\Users\\fixtureuser\\AppData\\Roaming\\EVE MultiPreview" };
        var monitors = new[] { "1: primary, 2560 x 1440" };

        var masked = BugReport.Build(about, monitors, json, logs, User, Profile, Pc, new[] { A }, maskNames: true);
        Assert.Equal(new[] { "about.txt", "monitors.txt", "settings.json", "logs/debug_log.txt" }, masked.Select(f => f.Name));
        foreach (var file in masked)
        {
            Assert.DoesNotContain(User, file.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("dpapi1:", file.Text);
            Assert.DoesNotContain(A, file.Text);
        }
        Assert.Contains("EVE MultiPreview 3.0.0", masked[0].Text);
        Assert.Contains("Character 1", masked[3].Text);

        var plain = BugReport.Build(about, monitors, json, logs, User, Profile, Pc, new[] { A }, maskNames: false);
        Assert.Contains(A, plain[2].Text);
        Assert.All(plain, f => Assert.DoesNotContain(User, f.Text, StringComparison.OrdinalIgnoreCase));
        Assert.All(plain, f => Assert.DoesNotContain("dpapi1:", f.Text));
    }

    /// <summary>Review fix 1b: a character id is public (its name can be looked up), so with names hidden the settings
    /// copy loses EVE Manager's id-to-name cache and the ids of the account map; shown, both stay. The live settings
    /// are never touched.</summary>
    [Fact]
    public void Build_WithNamesHidden_TheSettingsLoseTheCharacterIds_OnTheCopyOnly()
    {
        var s = new AppSettings
        {
            EveManager = new AhkEveManager
            {
                CharNameCache = new Dictionary<string, AhkCharCacheEntry> { ["2112000001"] = new AhkCharCacheEntry { Name = "Fixture Cache", Method = "ESI" } },
            },
        };
        s.AccountCharacterMap["9000001"] = new List<string> { "2112000001", "2112000002" };
        s.AccountCharacterMap["9000002"] = new List<string> { "2112000002" };
        var json = SettingsService.Canonical(s);
        Assert.Contains("2112000001", json);                                   // the real file's shape carries both

        var masked = BugReport.Build(new[] { "" }, new[] { "" }, json, Array.Empty<BugReportLog>(), User, Profile, Pc,
            Array.Empty<string>(), maskNames: true)[2].Text;
        Assert.DoesNotContain("2112000001", masked);
        Assert.DoesNotContain("2112000002", masked);
        Assert.DoesNotContain("Fixture Cache", masked);
        var root = JsonNode.Parse(masked)!;
        Assert.Empty(root["EveManager"]!["CharNameCache"]!.AsObject());
        var map = root["global_Settings"]!["AccountCharacterMap"]!;
        Assert.Equal(new[] { BugReport.CharacterIdMark(1), BugReport.CharacterIdMark(2) }, map["9000001"]!.AsArray().Select(n => n!.ToString()));
        Assert.Equal(new[] { BugReport.CharacterIdMark(2) }, map["9000002"]!.AsArray().Select(n => n!.ToString()));

        var plain = BugReport.Build(new[] { "" }, new[] { "" }, json, Array.Empty<BugReportLog>(), User, Profile, Pc,
            Array.Empty<string>(), maskNames: false)[2].Text;
        Assert.Contains("2112000001", plain);
        Assert.Contains("Fixture Cache", plain);

        Assert.Equal("Fixture Cache", s.EveManager.CharNameCache!["2112000001"].Name);
        Assert.Equal(new[] { "2112000001", "2112000002" }, s.AccountCharacterMap["9000001"]);
        Assert.Equal(json, SettingsService.Canonical(s));
    }

    [Fact]
    public void Build_CleansTheJsonEscapedForms_OfTheUserAndTheCharacters()
    {
        // As the settings file writes them: default escaping turns the ü into \u00FC and the apostrophe into \u0027.
        var json = JsonSerializer.Serialize(new Dictionary<string, string> { ["Fixture O'Neil"] = @"C:\Users\fixtureüser\Documents" });
        Assert.Contains("\\u00FC", json, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("\\u0027", json);

        var files = BugReport.Build(new[] { "" }, new[] { "" }, json, Array.Empty<BugReportLog>(), "fixtureüser", @"C:\Users\fixtureüser",
            Pc, new[] { "Fixture O'Neil" }, maskNames: true);
        var settings = files[2].Text;
        Assert.DoesNotContain("fixture\\u00FCser", settings, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("O\\u0027Neil", settings);
        Assert.Contains(@"\\<user>\\Documents", settings);
        Assert.Contains("Character 1", settings);
    }

    [Fact]
    public void Build_TakesEveryDiscordWebhookOutOfEveryFile()
    {
        var logs = new[] { Log("error_log.txt",
            "posting to https://canary.discordapp.com/api/webhooks/123456789/fixture-token-abc failed",
            "https://discord.com/api/webhooks/1/fixture and https://ptb.discord.com/api/webhooks/2/fixture",
            "kept dpapi1:AAAA\\u002Bfixture= here",
            "versioned https://discord.com/api/v10/webhooks/4/fixture-token and https://discordapp.com/api/V9/webhooks/5/fixture") };
        var about = new[] { "Webhook: HTTPS://Discord.com/api/webhooks/3/fixture" };
        var files = BugReport.Build(about, new[] { "" }, "{}", logs, User, Profile, Pc, Array.Empty<string>(), maskNames: false);
        foreach (var file in files)
        {
            Assert.DoesNotContain("/webhooks", file.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("dpapi1:", file.Text);
            Assert.DoesNotContain("fixture", file.Text);
        }
        Assert.Equal(new[] { "posting to <webhook> failed", "<webhook> and <webhook>", "kept <webhook> here", "versioned <webhook> and <webhook>" },
            files[3].Text.Split('\n'));
    }

    [Fact]
    public void Build_CutsALogLine_OnlyOnceItIsCleaned()
    {
        var line = new string('x', 1990) + " Fixture Alpha moved";
        var files = BugReport.Build(new[] { "" }, new[] { "" }, "{}", new[] { Log("debug_log.txt", line) }, User, Profile, Pc,
            new[] { A }, maskNames: true);
        Assert.Equal(BugReport.MaxLineLength, files[3].Text.Length);
        Assert.EndsWith(" Character", files[3].Text);
    }

    [Fact]
    public void LastLines_KeepsTheEnd_AndReadsAFileThatIsOpenForWriting()
    {
        using var dir = new TempDir();
        var path = dir.File("debug_log.txt");
        File.WriteAllLines(path, Enumerable.Range(0, 600).Select(i => "line " + i).Append(new string('x', 3000)));
        using (new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite))
        {
            var lines = BugReport.LastLines(path);
            Assert.Equal(BugReport.LogLines, lines.Count);
            Assert.Equal("line 599", lines[^2]);
            Assert.Equal(3000, lines[^1].Length);   // cut by Build, after cleaning
        }
        Assert.Empty(BugReport.LastLines(dir.File("missing.log")));
    }

    [Fact]
    public void LastLines_OfABigLog_ReadsOnlyItsLastMegabyte_AndDropsThePartialLine()
    {
        using var dir = new TempDir();
        var path = dir.File("debug_log.txt");
        // 99 characters and CRLF a line: the last MiB starts inside a line (1 MiB is not a multiple of 101).
        var all = Enumerable.Range(0, 15000).Select(i => "line " + i.ToString("D6") + new string('x', 88)).ToArray();
        File.WriteAllLines(path, all);
        var lines = BugReport.LastLines(path, 100000);
        Assert.Equal(BugReport.MaxTailBytes / 101, lines.Count);
        Assert.All(lines, l => Assert.Equal(99, l.Length));
        Assert.Equal(all[^1], lines[^1]);
    }

    [Fact]
    public void WriteZip_HoldsExactlyTheFiles_AsUtf8WithoutABom()
    {
        var files = new[] { new BugReportFile("about.txt", "Ä version"), new BugReportFile("logs/error_log.txt", "e") };
        using var stream = new MemoryStream();
        BugReport.WriteZip(stream, files);
        stream.Position = 0;
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        Assert.Equal(files.Select(f => f.Name), zip.Entries.Select(e => e.FullName));
        using var reader = new BinaryReader(zip.Entries[0].Open());
        var bytes = reader.ReadBytes(64);
        Assert.Equal("Ä version", Encoding.UTF8.GetString(bytes));
        Assert.NotEqual(0xEF, bytes[0]);
    }

    [Fact]
    public void AMonitor_IsDescribed_WithItsRealScaling()
    {
        var primary = BugReport.Monitor(1, true, new Rectangle(0, 0, 2560, 1440), new Rectangle(0, 0, 2560, 1400), (2560, 1440), 1.25);
        Assert.Contains("primary", primary);
        Assert.Contains("2560 x 1440", primary);
        Assert.Contains("scaling 125 %", primary);
        // A 4K monitor at 150 % beside a 125 % primary: this system-aware process sees it 3200 wide.
        var second = BugReport.Monitor(2, false, new Rectangle(2560, 0, 3200, 1800), new Rectangle(2560, 0, 3200, 1760), (3840, 2160), 1.25);
        Assert.DoesNotContain("primary", second);
        Assert.Contains("scaling 150 %", second);
    }
}
