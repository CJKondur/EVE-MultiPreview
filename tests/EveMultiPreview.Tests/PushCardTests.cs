using System.IO;
using System.Linq;
using System.Threading.Tasks;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #2: the card that takes the webhook link, and the lines of App that make, follow and stop the way.</summary>
public class PushCardTests
{
    private const string Kept = WebhookSecret.Prefix + "fake";
    private static string Fake(Uri link) => Kept;
    private static Uri? ReadFake(string? stored) => stored == Kept && DiscordWebhook.TryParse(DiscordWebhookTests.Link, out var w) ? w : null;

    /// <summary>Waits for the card's test on the STA thread the card lives on (the fake answers at once).</summary>
    private static void Finish(Task test) => test.GetAwaiter().GetResult();

    [Fact]
    public void AGoodLink_IsKeptEncrypted_TheBoxEmptied_AndShownMasked() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var card = new PushWebhookEditor(t.Ctx, Fake, ReadFake);
        Assert.Equal("L.S.Push.NoLink", card.Shown);
        Assert.True(card.Save(DiscordWebhookTests.Link));
        Assert.Equal(Kept, t.Service.Settings.PushDiscordWebhook);
        Assert.Equal("", card.BoxText);
        Assert.EndsWith("8899", card.Shown);
        Assert.DoesNotContain(DiscordWebhookTests.Token, card.Shown);
        Assert.True(t.Timer.Armed);
    });

    /// <summary>The box as the player uses it: the link pasted into it and saved from it. The test above saves a text
    /// handed in, so only this one sees a box that keeps the link after the save.</summary>
    [Fact]
    public void ALinkPastedIntoTheBox_LeavesNothingInIt_OnceSaved() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var card = new PushWebhookEditor(t.Ctx, Fake, ReadFake);
        card.BoxText = DiscordWebhookTests.Link;
        Assert.True(card.Save(card.BoxText));
        Assert.Equal("", card.BoxText);
    });

    [Fact]
    public void ALinkThatIsNotDiscords_IsNotKept_AndSaysSo() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var card = new PushWebhookEditor(t.Ctx, Fake, ReadFake);
        Assert.False(card.Save("https://discord.com.evil.example/api/webhooks/1/2"));
        Assert.Equal("", t.Service.Settings.PushDiscordWebhook);
        Assert.False(t.Timer.Armed);
        Assert.Equal("L.S.Push.NotAWebhook", card.StatusLine);
    });

    [Fact]
    public void ALinkThisPcCanNotRead_SaysPasteItAgain() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        t.Service.Settings.PushDiscordWebhook = WebhookSecret.Prefix + "from-another-pc";
        var card = new PushWebhookEditor(t.Ctx, Fake, ReadFake);
        Assert.Equal("L.S.Push.Unreadable", card.Shown);
    });

    [Fact]
    public void Remove_AsksFirst_ThenForgetsTheLink() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var card = new PushWebhookEditor(t.Ctx, Fake, ReadFake);
        card.Save(DiscordWebhookTests.Link);
        t.Host.ConfirmAnswer = false;
        card.Remove();
        Assert.Equal(Kept, t.Service.Settings.PushDiscordWebhook);
        t.Host.ConfirmAnswer = true;
        card.Remove();
        Assert.Equal("", t.Service.Settings.PushDiscordWebhook);
        Assert.Equal("L.S.Push.NoLink", card.Shown);
    });

    [Fact]
    public void TheTest_SaysWhatDiscordAnswered() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var ctx = new SettingsContext(t.Service, t.Applier, new AppServices
        {
            TestPush = () => Task.FromResult(new PushResult(PushOutcome.Gone, 404)),
            PushStatus = () => new PushStatus(PushOutcome.Gone, 404, new DateTime(2026, 10, 20, 12, 0, 0, DateTimeKind.Utc)),
        }, t.Host);
        var card = new PushWebhookEditor(ctx, Fake, ReadFake);
        card.Save(DiscordWebhookTests.Link);
        Finish(card.Test());
        Assert.Equal("L.S.Push.Status.Gone", card.StatusLine);
    });

    [Fact]
    public void TheCard_IsOnTheHubPage_InThePushTopic_AndShownWhileTheSwitchIsOn()
    {
        var item = SettingsRegistry.Items.OfType<EditorItem>().Single(i => i.Id == PushWebhookEditor.ItemId);
        Assert.Equal(new[] { "AppSettings.PushDiscordWebhook" }, item.Binds);
        Assert.False(item.ShowIf!(new EveMultiPreview.Models.AppSettings()));
        Assert.True(item.ShowIf!(new EveMultiPreview.Models.AppSettings { PushAlerts = true }));
        Assert.Equal("push", HelpTopics.ForSetting(PushWebhookEditor.ItemId)!.Id);
    }

    private static string AppCode => File.ReadAllText(RepoPaths.File("App.xaml.cs"));

    [Fact]
    public void App_AddsTheWay_FollowsEveryChange_AndStopsItAtTheEnd()
    {
        var code = AppCode;
        Assert.Contains("_alertWays.Add(_pushWay);", code);
        Assert.Contains("new PushWay(new DiscordSender(", code);
        Assert.Contains("DiscordSender.RealHandler()", code);
        Assert.Contains("WebhookSecret.Unprotect", code);
        Assert.Contains("PushWay.Idle(Environment.TickCount, EveMultiPreview.Interop.User32.LastInputTick())", code);
        int live = code.IndexOf("Action applyLiveSettings = () =>", StringComparison.Ordinal);
        Assert.Contains("_pushWay?.Follow(_settings!.Settings);", code[live..code.IndexOf("\n        };", live, StringComparison.Ordinal)]);
        Assert.Contains("_pushWay?.Stop();", code);
        Assert.Contains("TestPush = ", code);
        Assert.Contains("PushStatus = ", code);
    }

    [Fact]
    public void TheCardsWords_AreInNineLanguages()
    {
        string[] keys =
        {
            "L.S.alerts.hub.pushWebhook", "L.S.alerts.hub.pushWebhook.Desc", "L.S.Push.LinkBox", "L.S.Push.Save", "L.S.Push.Remove",
            "L.S.Push.RemoveTitle", "L.S.Push.RemoveBody", "L.S.Push.TestButton", "L.S.Push.NotAWebhook", "L.S.Push.NoLink",
            "L.S.Push.Unreadable", "L.S.Push.Status.Sent", "L.S.Push.Status.Gone", "L.S.Push.Status.Refused",
            "L.S.Push.Status.Unreachable", "L.S.Push.Status.Limited",
        };
        foreach (var language in new[] { "en", "de", "es", "fr", "it", "ja", "ko", "ru", "zh" })
        {
            var strings = TestStrings.Load(language);
            foreach (var key in keys) Assert.False(string.IsNullOrWhiteSpace(strings[key]), language + ": " + key);
        }
    }
}
