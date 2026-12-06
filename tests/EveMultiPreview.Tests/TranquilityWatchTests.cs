using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #34 and P120: a tray note when Tranquility accepts logins again after the daily downtime. The watch polls
/// the server status once a minute inside the downtime window only, stops at the first success, and tells it once. The
/// live status check is switched off until the owner approves it (P120): the fetch App passes answers "not allowed" and
/// no test, and no code of this task, reaches the network. Every time is handed in; the fetch is a fake.</summary>
public class TranquilityWatchTests
{
    private static DateTime Utc(int h, int m, int s = 0, int day = 21) => new(2026, 10, day, h, m, s, DateTimeKind.Utc);
    private static readonly StatusResult Up = new(true, 12345, false);

    /// <summary>A fetch that answers with <see cref="Next"/> and counts its calls.</summary>
    private sealed class Fetcher
    {
        public int Calls;
        public StatusResult Next = StatusResult.Down;
        public Task<StatusResult> Fetch(CancellationToken _) { Calls++; return Task.FromResult(Next); }
    }

    private static Task<int?> Poll(TranquilityWatch w, DateTime now) => w.PollAsync(now, CancellationToken.None);

    // ── the /status/ JSON ──

    [Fact]
    public void TheStatusJson_IsReadFromAFixture()
    {
        var up = TranquilityWatch.Parse("{\"players\":12345,\"server_version\":\"3141592\",\"start_time\":\"2026-10-21T11:12:13Z\",\"vip\":false}");
        Assert.Equal(new StatusResult(true, 12345, false), up);
        Assert.True(up.IsUp);
        Assert.True(TranquilityWatch.Parse("{\"players\":1}").IsUp);                       // vip missing: not set
        Assert.Equal(12345, TranquilityWatch.Parse("{\"server_version\":\"1\",\"players\":12345,\"extra\":[1,2]}").Players);
    }

    [Theory]
    [InlineData("{\"players\":12345,\"vip\":true}")]            // a server in VIP mode is not open to everyone
    [InlineData("{\"players\":0,\"vip\":false}")]               // nobody on yet
    [InlineData("{\"vip\":false}")]                             // players missing
    [InlineData("{\"players\":\"12345\"}")]                     // the wrong type
    [InlineData("{\"players\":-5}")]
    [InlineData("{\"players\":1.5}")]
    [InlineData("{\"players\":12345,\"vip\":\"false\"}")]       // vip of the wrong type is not taken for "off"
    [InlineData("[]")]
    [InlineData("12345")]
    [InlineData("null")]
    [InlineData("<html>503 Service Unavailable</html>")]
    [InlineData("{\"players\":123")]
    [InlineData("")]
    [InlineData(null)]
    public void VipZeroPlayersMissingOrGarbage_IsNotUp(string? json)
    {
        var r = TranquilityWatch.Parse(json);
        Assert.False(r.IsUp);
        Assert.True(r.Allowed);                                  // the status was asked; it says "not up", not "not allowed"
    }

    [Fact]
    public void NotAllowed_IsNeverUp_AndIsNotTheSameAsDown()
    {
        Assert.False(StatusResult.NotAllowed.Allowed);
        Assert.False(StatusResult.NotAllowed.IsUp);
        Assert.True(StatusResult.Down.Allowed);
        Assert.False(StatusResult.Down.IsUp);
        Assert.False(new StatusResult(false, 12345, false).IsUp);   // not allowed beats a player count
    }

    // ── the window ──

    [Fact]
    public async Task NothingIsAskedOutsideTheDowntimeWindow()
    {
        var f = new Fetcher { Next = Up };
        var w = new TranquilityWatch(f.Fetch);
        foreach (var t in new[] { Utc(0, 0), Utc(10, 59, 59), Utc(12, 0), Utc(12, 30), Utc(23, 59, 59), Utc(10, 59, 59, 22) })
            Assert.Null(await Poll(w, t));
        Assert.Equal(0, f.Calls);
    }

    [Fact]
    public async Task ThePollsComeEverySixtySeconds_FromOneIntervalAfterTheWindowOpens()
    {
        var f = new Fetcher();
        var w = new TranquilityWatch(f.Fetch);
        // A half-second timer: ticks between polls ask nothing. The first poll waits one interval (the status is cached for a
        // while, so at 11:00:00 it can still say up), then one a minute.
        var times = new List<DateTime>();
        for (var t = Utc(11, 0); t < Utc(11, 5, 1); t = t.AddMilliseconds(500))
        {
            int before = f.Calls;
            await Poll(w, t);
            if (f.Calls > before) times.Add(t);
        }
        Assert.Equal(new[] { Utc(11, 1), Utc(11, 2), Utc(11, 3), Utc(11, 4), Utc(11, 5) }, times);
    }

    [Fact]
    public async Task TheWindowOpensAtElevenExactly_AndATimeOfLocalKindIsTheSameMoment()
    {
        var f = new Fetcher();
        var w = new TranquilityWatch(f.Fetch);
        await Poll(w, Utc(10, 59, 59));
        Assert.Equal(0, f.Calls);
        await Poll(w, Utc(11, 1));                                      // 11:00:00 itself is inside (NextUtc says tomorrow there)
        Assert.Equal(1, f.Calls);
        await Poll(w, Utc(11, 2).ToLocalTime());
        Assert.Equal(2, f.Calls);
    }

    [Fact]
    public async Task AtTheFirstSuccess_ItTellsThePlayersOnce_AndAsksNoMore()
    {
        var f = new Fetcher();
        var w = new TranquilityWatch(f.Fetch);
        Assert.Null(await Poll(w, Utc(11, 1)));
        Assert.Null(await Poll(w, Utc(11, 2)));
        f.Next = Up;
        Assert.Null(await Poll(w, Utc(11, 2, 30)));                     // between polls
        Assert.Equal(12345, await Poll(w, Utc(11, 3)));
        int calls = f.Calls;
        for (var t = Utc(11, 3, 1); t < Utc(12, 5); t = t.AddSeconds(30)) Assert.Null(await Poll(w, t));
        Assert.Equal(calls, f.Calls);
    }

    [Fact]
    public async Task ThePlayersAreWhateverTheServerSaid()
    {
        var f = new Fetcher { Next = new StatusResult(true, 7, false) };
        Assert.Equal(7, await Poll(new TranquilityWatch(f.Fetch), Utc(11, 20)));
    }

    [Fact]
    public async Task VipZeroPlayersAndGarbage_KeepPolling_UntilARealSuccess()
    {
        var answers = new Queue<StatusResult>(new[]
        {
            new StatusResult(true, 500, true),                    // VIP only
            new StatusResult(true, 0, false),                     // nobody on yet
            TranquilityWatch.Parse("<html>503</html>"),           // garbage
            TranquilityWatch.Parse(null),
            Up,
        });
        int calls = 0;
        var w = new TranquilityWatch(_ => { calls++; return Task.FromResult(answers.Dequeue()); });
        for (int minute = 1; minute <= 4; minute++) Assert.Null(await Poll(w, Utc(11, minute)));
        Assert.Equal(4, calls);
        Assert.Equal(12345, await Poll(w, Utc(11, 5)));
    }

    [Fact]
    public async Task WhenTheCapIsReached_ItStopsQuietly()
    {
        var f = new Fetcher();
        var w = new TranquilityWatch(f.Fetch);
        for (var t = Utc(11, 1); t < Utc(12, 0); t = t.AddMinutes(1)) Assert.Null(await Poll(w, t));
        Assert.Equal(59, f.Calls);                                // 11:01 .. 11:59
        f.Next = Up;                                              // it comes up at last, but the hour is over
        Assert.Null(await Poll(w, Utc(12, 0)));
        Assert.Null(await Poll(w, Utc(12, 1)));
        Assert.Null(await Poll(w, Utc(15, 0)));
        Assert.Equal(59, f.Calls);
        Assert.Equal(TimeSpan.FromMinutes(60), TranquilityWatch.Cap);
        Assert.Equal(TimeSpan.FromSeconds(60), TranquilityWatch.PollEvery);
    }

    [Fact]
    public async Task TheNextDay_HasItsOwnWindow_AfterASuccessAndAfterACap()
    {
        var f = new Fetcher { Next = Up };
        var w = new TranquilityWatch(f.Fetch);
        Assert.Equal(12345, await Poll(w, Utc(11, 5)));
        Assert.Null(await Poll(w, Utc(11, 6)));
        Assert.Equal(12345, await Poll(w, Utc(11, 5, 0, 22)));          // the next downtime
        f.Next = StatusResult.Down;
        for (var t = Utc(11, 1, 0, 23); t < Utc(12, 0, 0, 23); t = t.AddMinutes(1)) await Poll(w, t);
        f.Next = Up;
        Assert.Equal(12345, await Poll(w, Utc(11, 1, 0, 24)));          // a window that ran out does not close the next one
    }

    // ── the clock ──

    [Fact]
    public async Task AClockSetBackInsideTheWindow_AsksWithinAMinute_NotAfterTheOldDeadline()
    {
        var f = new Fetcher();
        var w = new TranquilityWatch(f.Fetch);
        await Poll(w, Utc(11, 10));
        Assert.Equal(1, f.Calls);
        await Poll(w, Utc(11, 3));                                      // set back seven minutes: the next poll is not at 11:11
        Assert.Equal(1, f.Calls);
        await Poll(w, Utc(11, 3, 59));
        Assert.Equal(1, f.Calls);
        await Poll(w, Utc(11, 4));
        Assert.Equal(2, f.Calls);
    }

    [Fact]
    public async Task AClockSetBack_AfterASuccess_TellsNothingAgainInTheSameDowntime()
    {
        var f = new Fetcher { Next = Up };
        var w = new TranquilityWatch(f.Fetch);
        Assert.Equal(12345, await Poll(w, Utc(11, 20)));
        Assert.Null(await Poll(w, Utc(11, 2)));
        Assert.Null(await Poll(w, Utc(11, 30)));
        Assert.Equal(1, f.Calls);
    }

    [Fact]
    public async Task AClockSetBackAcrossTheDayBoundary_NeverTellsOneDowntimeTwice()
    {
        var f = new Fetcher { Next = Up };
        var w = new TranquilityWatch(f.Fetch);
        Assert.Equal(12345, await Poll(w, Utc(11, 20, 0, 21)));
        Assert.Null(await Poll(w, Utc(11, 30, 0, 20)));                 // yesterday's downtime: an earlier one than the one told
        Assert.Null(await Poll(w, Utc(11, 40, 0, 21)));                 // back to today's: told already
        Assert.Equal(1, f.Calls);
        Assert.Equal(12345, await Poll(w, Utc(11, 5, 0, 22)));          // tomorrow's is a new one
    }

    // ── the fetch ──

    [Fact]
    public async Task ANotAllowedFetch_NeverRaises_NeverTells_AndIsNotAskedAgainInThatWindow()
    {
        Assert.False(TranquilityWatch.LiveCheckApproved);
        var asked = 0;
        var w = new TranquilityWatch(async ct => { asked++; return await TranquilityWatch.NotAllowedFetch(ct); });
        for (var t = Utc(11, 0); t < Utc(12, 5); t = t.AddSeconds(10)) Assert.Null(await Poll(w, t));
        Assert.Equal(1, asked);
        Assert.Null(await Poll(w, Utc(11, 1, 0, 22)));                  // asked once more for the next downtime, answered the same way
        Assert.Equal(2, asked);
    }

    [Fact]
    public async Task TheNotAllowedFetch_AnswersNotAllowed_WithoutWaiting()
    {
        var task = TranquilityWatch.NotAllowedFetch(CancellationToken.None);
        Assert.True(task.IsCompletedSuccessfully);
        Assert.Equal(StatusResult.NotAllowed, await task);
        Assert.False(TranquilityWatch.NotAllowedFetch(new CancellationToken(true)).IsFaulted);
    }

    [Fact]
    public async Task AFetchThatThrows_IsADownAnswer_AndPollingGoesOn()
    {
        int calls = 0;
        var w = new TranquilityWatch(_ =>
        {
            calls++;
            if (calls == 1) throw new IOException("Fixture failure");
            if (calls == 2) return Task.FromException<StatusResult>(new InvalidOperationException("Fixture failure"));
            return Task.FromResult(Up);
        });
        Assert.Null(await Poll(w, Utc(11, 1)));
        Assert.Null(await Poll(w, Utc(11, 2)));
        Assert.Equal(12345, await Poll(w, Utc(11, 3)));
    }

    [Fact]
    public async Task ACancelledPoll_IsNotSwallowed()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var w = new TranquilityWatch(ct => Task.FromCanceled<StatusResult>(ct));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => w.PollAsync(Utc(11, 1), cts.Token));
    }

    [Fact]
    public async Task WhileAFetchIsStillRunning_NoSecondOneStarts_AndItsAnswerIsNotLost()
    {
        var gate = new TaskCompletionSource<StatusResult>();
        int calls = 0;
        var w = new TranquilityWatch(_ => { calls++; return gate.Task; });
        try
        {
            var first = w.PollAsync(Utc(11, 1), CancellationToken.None);
            Assert.False(first.IsCompleted);
            // A minute later, still waiting. A second poll that started a fetch of its own would wait on the gate for ever:
            // the watchdog turns that hang into a failure.
            var second = w.PollAsync(Utc(11, 2), CancellationToken.None);
            Assert.Same(second, await Task.WhenAny(second, Task.Delay(TimeSpan.FromSeconds(5))));
            Assert.Null(await second);
            Assert.Equal(1, calls);
            gate.SetResult(Up);
            Assert.Equal(12345, await first);
        }
        finally { gate.TrySetResult(StatusResult.Down); }   // a failed run must not leave a fetch hanging
    }

    // ── the words ──

    [Fact]
    public void TheNote_IsTheCatalogs_AndCarriesThePlayers() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var text = TranquilityWatch.BalloonText(12345);
        Assert.Equal(string.Format(TestStrings.English()["L.Tray.TranquilityBackUp"], 12345.ToString("N0", CultureInfo.CurrentCulture)), text);
        Assert.Contains(12345.ToString("N0", CultureInfo.CurrentCulture), text);
        Assert.True(text.Length <= Downtime.BalloonMax);
    });

    [Fact]
    public void TheWordsAndTheHelp_AreInNineLanguages() => NewKeys.InNineLanguages(
        "L.S.app.general.tranquility", "L.S.app.general.tranquility.Desc", "L.S.app.general.tranquilityWaiting",
        "L.Tray.TranquilityBackUp", "L.Help.app.general.tranquility.Title", "L.Help.app.general.tranquility.Body");

    // ── the key, its card, App's wiring ──

    [Fact]
    public void TheKey_IsOff_HasACardAndHelp_AndAnOlderFileLoadsItOff()
    {
        var card = SettingsRegistry.Settings.Single(d => d.Id == "app.general.tranquility");
        Assert.Equal((SettingKind.Toggle, "AppSettings.TranquilityBackUp"), (card.Kind, card.Binds.Single()));
        var topic = HelpTopics.ForSetting(card.Id);
        Assert.Equal(("app.general", "tranquility"), (topic!.PageId, topic.Id));
        NewKeys.OlderFileLoads("TranquilityBackUp", s => s.TranquilityBackUp, false, s => s.TranquilityBackUp = true, true);
    }

    [Fact]
    public void TheCardLine_AboutTheApproval_ShowsOnlyWhileTheSwitchIsOn_AndTheCheckIsNotApproved()
    {
        var page = SettingsRegistry.Page("app.general")!;
        var section = page.Sections.Single(s => s.Items.OfType<SettingItem>().Any(i => i.Setting.Id == "app.general.tranquility"));
        var line = section.Items.OfType<InfoItem>().Single(i => i.Id == "app.general.tranquilityWaiting");
        Assert.NotNull(line.ShowIf);
        var s = new Models.AppSettings();
        Assert.False(line.ShowIf!(s));
        s.TranquilityBackUp = true;
        Assert.Equal(!TranquilityWatch.LiveCheckApproved, line.ShowIf(s));
        Assert.True(line.ShowIf(s));                              // today the check waits for the owner
    }

    [Fact]
    public void App_PollsFromTheHalfSecondTimer_OnlyWhileOn_AndPassesTheNotAllowedFetch()
    {
        var app = SourceText.Code("App.xaml.cs");
        int timer = app.IndexOf("hotkeyToggleTimer.Tick += (_, _) =>", StringComparison.Ordinal);
        Assert.Contains("FollowTranquility();", app[timer..app.IndexOf("hotkeyToggleTimer.Start();", timer, StringComparison.Ordinal)]);
        Assert.Contains("new TranquilityWatch(TranquilityWatch.NotAllowedFetch)", app);
        int follow = app.IndexOf("private async void FollowTranquility()", StringComparison.Ordinal);
        Assert.True(follow > 0);
        var body = app[follow..app.IndexOf("\n    }", follow, StringComparison.Ordinal)];
        int off = body.IndexOf("if (_settings?.Settings.TranquilityBackUp != true) return;", StringComparison.Ordinal);
        int poll = body.IndexOf("_tranquilityWatch.PollAsync(DateTime.UtcNow", StringComparison.Ordinal);
        Assert.True(off > 0 && poll > off, "the switch first, then the poll");
        Assert.Contains("ShowBalloon(10000, TranquilityWatch.BalloonText(", body);
        Assert.Contains("!_isShuttingDown", body);                              // no tray note once the app is closing
        Assert.Contains("catch (Exception ex) { LogError(ex); }", body);      // a failure is logged, never raised from an async void
    }

    /// <summary>Review focus 1: nothing in this task can reach the network. The service and App's method hold no HTTP type,
    /// no URL, no host and no socket, and the settings Info line names the release checklist, not an address.</summary>
    [Fact]
    public void NothingHereCanReachTheNetwork()
    {
        var service = File.ReadAllText(RepoPaths.File("Services", "TranquilityWatch.cs"));
        var app = SourceText.Code("App.xaml.cs");
        var follow = app[app.IndexOf("private async void FollowTranquility()", StringComparison.Ordinal)..];
        follow = follow[..follow.IndexOf("\n    }", StringComparison.Ordinal)];
        foreach (var text in new[] { service, follow })
            foreach (var banned in new[] { "HttpClient", "HttpWebRequest", "WebClient", "Socket", "Uri(", "http:", "https:", "evetech", "System.Net" })
                Assert.DoesNotContain(banned, text, StringComparison.OrdinalIgnoreCase);
    }
}
