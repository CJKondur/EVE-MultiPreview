using System.Text.RegularExpressions;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>Plan 28 (Task 4): what the help says about the owner's decisions of IDEAS batch 24 (P67, P95, P17) shares
/// its names and numbers with the code. The sentences are the owner's; held here are the names the app shows and the
/// numbers the code holds.</summary>
public class DecisionDocsTests
{
    private static readonly string[] Languages = { "en", "de", "es", "fr", "it", "ja", "ko", "ru", "zh" };

    /// <summary>P95: a cancelled shutdown still leaves MultiPreview closed. The app cancels nothing: no
    /// SessionEnding handler sets Cancel.</summary>
    [Fact]
    public void TheApp_CancelsNoShutdown_BecauseNoSessionEndingHandlerSetsCancel()
    {
        var app = SourceText.Code("App.xaml.cs");
        Assert.Contains("SessionEnding +=", app);
        Assert.DoesNotMatch(@"\.Cancel\s*=", app);
    }

    /// <summary>P95: the help of Start with Windows carries the same note as a third paragraph in every language (the
    /// language's words are the translators'; a language without the paragraph would have two).</summary>
    [Fact]
    public void TheStartWithWindowsHelp_HasTheShutdownNote_InEveryLanguage()
    {
        foreach (var language in Languages)
        {
            var body = TestStrings.Load(language)["L.Help.app.general.startup.Body"];
            Assert.True(body.Split("\n\n").Length == 3, $"{language}: the Start with Windows help has no third paragraph");
        }
    }

    /// <summary>P17: the help and the card's note say how many changes are kept, the number the code holds, in every language.</summary>
    [Fact]
    public void TheRecentlyChangedHelpAndNote_GiveTheCapacityOfTheCode_InEveryLanguage()
    {
        var capacity = SettingChanges.Capacity.ToString();
        foreach (var language in Languages)
        {
            var strings = TestStrings.Load(language);
            foreach (var key in new[] { "L.Help.app.general.recent.Body", "L.S.app.general.recent.Desc" })
                Assert.True(Regex.IsMatch(strings[key], $@"(?<!\d){capacity}(?!\d)"), $"{language}: {key} does not say {capacity}");
        }
    }

    /// <summary>P67: the help about a chat rule gives the window a repeat is dropped within, as the code has it, and
    /// does not promise that the first character to READ the line is the one that alerts (a character whose alert
    /// cannot go through does not take the line).</summary>
    [Fact]
    public void TheChatRuleHelp_GivesTheOnceWindowOfTheCode_InEveryLanguage()
    {
        var seconds = (LogMonitorService.OnceWindowMs / 1000).ToString();
        foreach (var language in Languages)
        {
            var body = TestStrings.Load(language)["L.Help.alerts.custom.chat.Body"];
            var bullet = body.Split('\n').Single(p => p.Contains("**" + TestStrings.Load(language)["L.S.Rules.Once"] + "**", StringComparison.Ordinal));
            Assert.True(Regex.IsMatch(bullet, $@"(?<!\d){seconds}(?!\d)"), $"{language}: the once bullet does not say {seconds} seconds");
        }
        Assert.DoesNotContain("the first one to read it", TestStrings.English()["L.Help.alerts.custom.chat.Body"]);
    }
}
