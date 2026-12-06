using System.Collections.Generic;
using System.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #46: Windows is kept from sleeping while a character is logged in and the switch is on; the display
/// may still turn off. No test calls the real SetThreadExecutionState: each hands KeepAwake a recorder.</summary>
public class KeepAwakeTests
{
    private const string A = "Fixture Alpha";
    private const uint Hold = KeepAwake.EsContinuous | KeepAwake.EsSystemRequired;
    private const uint EsDisplayRequired = 0x00000002;

    private sealed class Windows
    {
        public readonly List<uint> Asked = new();
        public uint Answer = 0x80000000;          // what SetThreadExecutionState answers: the state before; 0 is a refusal
        public uint Set(uint flags) { Asked.Add(flags); return Answer; }
    }

    private static IEnumerable<string> NeverRead()
    {
        throw new InvalidOperationException("the characters were looked at");
#pragma warning disable CS0162
        yield break;
#pragma warning restore CS0162
    }

    [Fact]
    public void ItHolds_OnlyWhileWanted_AndAsksWindowsOnlyAtAChange()
    {
        var windows = new Windows();
        var keep = new KeepAwake(windows.Set, _ => { });
        keep.Follow(false);
        Assert.Empty(windows.Asked);                                     // off and not holding: Windows is not asked
        keep.Follow(true);
        keep.Follow(true);
        Assert.Equal(new[] { Hold }, windows.Asked);
        Assert.True(keep.Holding);
        keep.Follow(false);
        keep.Follow(false);
        Assert.Equal(new[] { Hold, KeepAwake.EsContinuous }, windows.Asked);
        Assert.False(keep.Holding);
        Assert.All(windows.Asked, flags => Assert.Equal(0u, flags & EsDisplayRequired));   // the display may sleep
    }

    [Fact]
    public void ARefusal_IsReportedOnce_AndAskedAgainOnlyAfterTheNextChange()
    {
        var windows = new Windows { Answer = 0 };
        var failures = new List<Exception>();
        var keep = new KeepAwake(windows.Set, failures.Add);
        keep.Follow(true);
        keep.Follow(true);
        keep.Follow(true);
        Assert.Single(windows.Asked);
        Assert.False(keep.Holding);
        Assert.Single(failures);
        keep.Follow(false);
        Assert.Single(windows.Asked);                                    // nothing held: nothing to let go
        keep.Follow(true);
        Assert.Equal(2, windows.Asked.Count);                            // asked again after the change
        Assert.Single(failures);                                         // and said once per session
        windows.Answer = 0x80000000;
        keep.Follow(false);
        keep.Follow(true);
        Assert.True(keep.Holding);
    }

    [Fact]
    public void Wanted_IsTheSwitch_AndALoggedInCharacter()
    {
        var s = new AppSettings();
        Assert.False(s.KeepPcAwake);
        Assert.False(KeepAwake.Wanted(s, new[] { A }));
        s.KeepPcAwake = true;
        Assert.False(KeepAwake.Wanted(s, Array.Empty<string>()));
        Assert.False(KeepAwake.Wanted(s, new[] { "", " " }));            // a client at the login screen has no character
        Assert.True(KeepAwake.Wanted(s, new[] { A }));
        Assert.False(KeepAwake.Wanted(null, new[] { A }));
    }

    [Fact]
    public void WhileOff_TheCharactersAreNotEvenLookedAt() =>
        Assert.False(KeepAwake.Wanted(new AppSettings(), NeverRead()));

    [Fact]
    public void TheKey_IsOff_HasACard_AndAnOlderFileLoadsItOff()
    {
        var card = SettingsRegistry.Settings.Single(d => d.Id == "app.general.keepAwake");
        Assert.Equal((SettingKind.Toggle, "AppSettings.KeepPcAwake"), (card.Kind, card.Binds.Single()));
        Assert.Equal("app.general", SettingsRegistry.PageOf(card.Id)!.Id);
        var topic = HelpTopics.ForSetting(card.Id);
        Assert.Equal(("app.general", "keepAwake"), (topic!.PageId, topic.Id));
        NewKeys.OlderFileLoads("KeepPcAwake", s => s.KeepPcAwake, false, s => s.KeepPcAwake = true, true);
    }

    /// <summary>App asks on the half-second timer that already follows do-not-disturb (the window's thread, whose
    /// execution state it is), lets go at exit, and passes the real call. Read from the source.</summary>
    [Fact]
    public void App_FollowsItOnTheHalfSecondTimer_AndLetsGoAtExit()
    {
        var app = SourceText.Code("App.xaml.cs");
        int timer = app.IndexOf("hotkeyToggleTimer.Tick += (_, _) =>", StringComparison.Ordinal);
        Assert.Contains("FollowKeepAwake();", app[timer..app.IndexOf("hotkeyToggleTimer.Start();", timer, StringComparison.Ordinal)]);
        Assert.Contains("new KeepAwake(KeepAwake.SetThreadExecutionState,", app);
        int follow = app.IndexOf("private void FollowKeepAwake()", StringComparison.Ordinal);
        Assert.Contains("KeepAwake.Wanted(_settings?.Settings, ", app[follow..app.IndexOf("\n    }", follow, StringComparison.Ordinal)]);
        int exit = app.IndexOf("protected override void OnExit(", StringComparison.Ordinal);
        Assert.Contains("_keepAwake.Follow(false);", app[exit..app.IndexOf("\n    }", exit, StringComparison.Ordinal)]);
        Assert.Equal(1, app.Split("KeepAwake.SetThreadExecutionState").Length - 1);
    }

    [Fact]
    public void TheWordsAndTheHelp_AreInNineLanguages() => NewKeys.InNineLanguages(
        "L.S.Sec.app.general.session", "L.S.app.general.keepAwake", "L.S.app.general.keepAwake.Desc",
        "L.Help.app.general.keepAwake.Title", "L.Help.app.general.keepAwake.Body");
}
