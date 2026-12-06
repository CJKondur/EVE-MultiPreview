using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>Plan 29 (Task 3): what the two help texts and the owner's release checklist say about the clean uninstall
/// (P16), the built-in tones (P15) and the first release (P59, #54) shares its names and numbers with the code and the
/// workflows. The sentences are the owner's; held here are the names the app shows, the places and keys the code uses,
/// and that the committed checklist carries no Windows user name and no local path.</summary>
[Trait("Category", "LocalOnly")] // needs the owner's release checklist under docs/, which is local only
public class UninstallAndToneDocsTests
{
    private static readonly string[] Languages = { "en", "de", "es", "fr", "it", "ja", "ko", "ru", "zh" };
    private static readonly string Checklist = File.ReadAllText(RepoPaths.File("docs", "RELEASE-CHECKLIST.md")).Replace("\r\n", "\n");

    /// <summary>The help names, in every language, the folder it deletes, the RTSS file and the backups folder it keeps,
    /// by the button's own title in that language, and lists three things removed and three kept.</summary>
    [Fact]
    public void TheHelpOnCleanUninstall_NamesWhatGoesAndWhatStays_InNineLanguages()
    {
        foreach (var lang in Languages)
        {
            var strings = TestStrings.Load(lang);
            var body = strings["L.Help.app.about.uninstall.Body"];
            Assert.True(body.Contains("**" + strings["L.S.Sec.app.about.uninstall"] + "**", StringComparison.Ordinal), $"{lang}: the help doesn't name the button");
            Assert.True(body.Contains(@"%APPDATA%\" + AppPaths.AppDataFolderName, StringComparison.Ordinal), $"{lang}: the help doesn't name the settings folder");
            Assert.True(body.Contains("EVEMPBackups", StringComparison.Ordinal), $"{lang}: the help doesn't name the folder of the backups it keeps");
            Assert.True(body.Contains(RtssProfileService.ProfileFileName, StringComparison.Ordinal), $"{lang}: the help doesn't name the RTSS profile");
            Assert.True(body.Split('\n').Count(line => line.StartsWith("- ", StringComparison.Ordinal)) == 6, $"{lang}: the help doesn't list three things removed and three kept");
        }
    }

    /// <summary>The sound help names the Built-in button by its title, the five tones by the names the menu shows, the
    /// folder a tone is written to and the second name a foreign file of the same name leads to, in every language.</summary>
    [Fact]
    public void TheHelpOnSounds_NamesTheBuiltInButtonAndTheFiveTones_InNineLanguages()
    {
        Assert.Equal(5, ToneSounds.All.Count);
        foreach (var lang in Languages)
        {
            var strings = TestStrings.Load(lang);
            var body = strings["L.Help.alerts.sounds.sounds.Body"];
            Assert.True(body.Contains("**" + strings["L.S.Sounds.Tone"] + "**", StringComparison.Ordinal), $"{lang}: the help doesn't name the Built-in button");
            foreach (var tone in ToneSounds.All)
                Assert.True(body.Contains(strings[ToneSounds.NameKey(tone)], StringComparison.Ordinal), $"{lang}: the help doesn't name the tone {tone}");
            Assert.True(body.Contains(ToneSounds.FolderName, StringComparison.Ordinal), $"{lang}: the help doesn't name the {ToneSounds.FolderName} folder");
            Assert.True(body.Contains("(2)", StringComparison.Ordinal), $"{lang}: the help doesn't name the second file name");
        }
    }

    /// <summary>Every built-in tone stays under 0.6 seconds.</summary>
    [Fact]
    public void TheBuiltInTones_EachStayUnderSixTenthsOfASecond()
    {
        foreach (var tone in ToneSounds.All)
        {
            double seconds = (ToneSounds.Wav(tone).Length - 44) / 2.0 / ToneSounds.SampleRate;      // 16-bit mono after a 44-byte header
            Assert.True(seconds < 0.6, $"{tone} is {seconds:0.00} seconds");
        }
    }

    /// <summary>The checklist is committed, so it names no Windows user name and no folder of this PC; it names the
    /// workflows, the checker and the commits it speaks of, and the version a release tag must carry (the workflow throws
    /// on any other), all as the repository has them.</summary>
    [Fact]
    public void TheReleaseChecklist_NamesNoUserOrLocalPath_AndAgreesWithTheWorkflows()
    {
        var user = Environment.UserName;
        if (user.Length >= 4) Assert.False(Regex.IsMatch(Checklist, @"(?<![A-Za-z0-9])" + Regex.Escape(user) + @"(?![A-Za-z0-9])", RegexOptions.IgnoreCase), "the checklist names the Windows user");
        Assert.DoesNotContain(@"C:\Users", Checklist, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(@"\Desktop\", Checklist, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(@"\AppData\", Checklist, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotMatch(@"\b[A-Za-z]:\\", Checklist);                                 // no drive letter followed by a backslash: no local path of any user
        Assert.DoesNotContain("@", Checklist);                                            // no e-mail address (the owner's Windows account is often one)

        foreach (var name in new[] { "ci.yml", "release.yml" })
        {
            Assert.True(File.Exists(RepoPaths.File(".github", "workflows", name)), name);
            Assert.Contains("`" + name + "`", Checklist);
        }
        Assert.True(File.Exists(RepoPaths.File("tools", "ci", "check_workflows.py")));
        Assert.Contains("tools/ci/check_workflows.py", Checklist);
        Assert.Contains("f52363e", Checklist);
        Assert.Contains("d6b9a09", Checklist);

        // The tag rule, not a version number: the checklist says a tag is the csproj's version with a `v` in front, and
        // release.yml does exactly that. A version bump must not turn this test red (the checklist's "3.0.0 on this branch" is
        // history, not a rule).
        var release = File.ReadAllText(RepoPaths.File(".github", "workflows", "release.yml"));
        Assert.Matches(@"<Version>[^<]+</Version>", File.ReadAllText(RepoPaths.File("EveMultiPreview.csproj")));
        Assert.Contains("EveMultiPreview.csproj", release);
        Assert.Contains("//Version", release);
        Assert.Contains("EveMultiPreview.csproj", Checklist);
        Assert.Contains("with a `v` in front", Checklist);

        // The checklist's workflow facts, held to the workflows they describe where that is cheap.
        Assert.Contains("--draft", release);
        Assert.Contains("**draft**", Checklist);
        Assert.Contains("dotnet --version", release);
        Assert.Contains("`dotnet --version`", Checklist);
    }

    private static string DataAndEsiSection()
    {
        int start = Checklist.IndexOf("## 4. Data and ESI decisions", StringComparison.Ordinal);
        Assert.True(start >= 0, "the checklist has no Data and ESI decisions section");
        return Checklist[start..];
    }

    /// <summary>Plan 30 (Task 3): the owner section of the checklist speaks of the code as it is. It names the six rows, the
    /// hosts they would add, the symbols of the Tranquility watcher and the unread key by the code's own names, and the four
    /// things to settle before the live status request is written. Held to the code: the request is not approved (the day
    /// <c>LiveCheckApproved</c> turns true, the section must be rewritten), the watcher and the desktop app's own sources
    /// hold none of the new hosts, and the timeout gap the section describes is still there.</summary>
    [Fact]
    public void TheReleaseChecklist_DataAndEsiSection_AgreesWithTheCode()
    {
        var section = DataAndEsiSection();

        foreach (var row in new[] { "#6", "#21", "#48", "#44", "P9", "#34", "P120" }) Assert.Contains(row, section);
        foreach (var code in new[]
        {
            nameof(TranquilityWatch.LiveCheckApproved), nameof(TranquilityWatch.NotAllowedFetch), nameof(TranquilityWatch),
            nameof(EveMultiPreview.Models.AppSettings.TranquilityBackUp), nameof(EveMultiPreview.Models.AppSettings.EveManagerUseESI),
            nameof(MiningEvent.Amount), nameof(MiningEvent.OreType), nameof(MiningEvent.MineType), "App.FollowTranquility", "_fetching",
        })
            Assert.Contains(code, section);
        foreach (var word in new[] { "login.eveonline.com", "images.evetech.net", "/markets/prices/", "stargate data", "proxy_manager.py", "Omega" })
            Assert.Contains(word, section);
        Assert.DoesNotContain("mapSolarSystemJumps", section);   // the name of a third-party conversion, not CCP's own SDE
        Assert.Contains("Before that fetch is wired", section);
        Assert.Equal(4, Regex.Matches(section[section.IndexOf("Before that fetch is wired", StringComparison.Ordinal)..], @"^- \[ \] \*\*", RegexOptions.Multiline).Count);

        // The section says the request is not approved and the app reaches nothing: that must stay true until it is rewritten.
        Assert.False(TranquilityWatch.LiveCheckApproved, "the live status check is approved: rewrite the Data and ESI section of the release checklist");
        var watcher = SourceText.Code("Services", "TranquilityWatch.cs");
        Assert.DoesNotContain("HttpClient", watcher);
        Assert.DoesNotContain("https://", watcher);

        // No source of the app talks to a host the section calls new; the name lookup is the one direct ESI call it names.
        foreach (var file in Directory.EnumerateFiles(RepoPaths.Root, "*.cs", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(RepoPaths.Root, file);
            if (rel.StartsWith("tests", StringComparison.OrdinalIgnoreCase) || rel.StartsWith("bin", StringComparison.OrdinalIgnoreCase)
                || rel.StartsWith("obj", StringComparison.OrdinalIgnoreCase) || rel.StartsWith(".", StringComparison.Ordinal)) continue;
            var text = File.ReadAllText(file);
            Assert.DoesNotContain("login.eveonline.com", text);
            Assert.DoesNotContain("images.evetech.net", text);
            Assert.DoesNotContain("/markets/prices", text);
        }
        Assert.Contains("esi.evetech.net/v3/universe/names", SourceText.Code("Services", "EveManagerService.cs"));

        // The timeout gap: the section says App gives the fetch no timeout and re-reads nothing after the wait. A fix removes
        // the first two lines of the section's list together with these asserts.
        var app = SourceText.Code("App.xaml.cs");
        int follow = app.IndexOf("private async void FollowTranquility()", StringComparison.Ordinal);
        Assert.True(follow > 0);
        var body = app[follow..app.IndexOf("\n    }", follow, StringComparison.Ordinal)];
        Assert.Contains("CancellationToken.None", body);
        Assert.Single(Regex.Matches(body, "TranquilityBackUp"));
    }
}
