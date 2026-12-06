using System.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #22, #47: the two marks and the disconnect time are settings, off and at 60 s in a file without them.</summary>
public class ClientMarkKeysTests
{
    [Fact]
    public void TheThreeKeys_HaveTheirDefaults_TheirCards_AndAnOlderFileLoadsThem()
    {
        var s = new AppSettings();
        Assert.Equal((false, false, 60), (s.ClientNotRespondingBadge, s.ClientDisconnectedBadge, s.DisconnectedSeconds));
        foreach (var (id, kind, bind) in new[]
                 {
                     ("thumbs.text.notResponding", SettingKind.Toggle, "AppSettings.ClientNotRespondingBadge"),
                     ("thumbs.text.disconnected", SettingKind.Toggle, "AppSettings.ClientDisconnectedBadge"),
                     ("thumbs.text.disconnectSeconds", SettingKind.Number, "AppSettings.DisconnectedSeconds"),
                 })
        {
            var card = SettingsRegistry.Settings.Single(d => d.Id == id);
            Assert.Equal((kind, bind), (card.Kind, card.Binds.Single()));
            Assert.Equal(ThumbnailsPages.TextId, SettingsRegistry.PageOf(id)!.Id);
            Assert.Equal("clientState", HelpTopics.ForSetting(id)!.Id);
        }
        var seconds = SettingsRegistry.Settings.Single(d => d.Id == "thumbs.text.disconnectSeconds");
        Assert.False(seconds.ShowIf!(new AppSettings()));
        Assert.True(seconds.ShowIf!(new AppSettings { ClientDisconnectedBadge = true }));
        NewKeys.OlderFileLoads("ClientNotRespondingBadge", x => x.ClientNotRespondingBadge, false, x => x.ClientNotRespondingBadge = true, true);
        NewKeys.OlderFileLoads("ClientDisconnectedBadge", x => x.ClientDisconnectedBadge, false, x => x.ClientDisconnectedBadge = true, true);
        NewKeys.OlderFileLoads("DisconnectedSeconds", x => x.DisconnectedSeconds, 60, x => x.DisconnectedSeconds = 120, 120);
    }

    [Fact]
    public void TheOptions_FollowTheSettings_HeldToTheRange()
    {
        var s = new AppSettings { ClientNotRespondingBadge = true, DisconnectedSeconds = 5 };
        Assert.Equal(new ClientWatchOptions(true, true, false, ClientWatchOptions.MinSeconds), ClientWatchOptions.Of(s, key => key == ClientWatch.HungEvent));
        Assert.Equal(ClientWatchOptions.MaxSeconds, ClientWatchOptions.Of(new AppSettings { DisconnectedSeconds = 99999 }, _ => false).DisconnectSeconds);
        Assert.Equal(new ClientWatchOptions(false, false, false, ClientWatchOptions.DefaultSeconds), ClientWatchOptions.Of(null, _ => true));
    }

    [Fact]
    public void TheWordsAndTheHelp_AreInNineLanguages() => NewKeys.InNineLanguages(
        "L.S.Sec.thumbs.text.clientState", "L.S.thumbs.text.notResponding", "L.S.thumbs.text.notResponding.Desc",
        "L.S.thumbs.text.disconnected", "L.S.thumbs.text.disconnected.Desc", "L.S.thumbs.text.disconnectSeconds",
        "L.S.thumbs.text.disconnectSeconds.Desc", "L.Help.thumbs.text.clientState.Title", "L.Help.thumbs.text.clientState.Body");
}
