using System.Collections.Generic;
using System.Linq;
using System.Net;
using EveMultiPreview.Models;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #22, #47: which thumbnail says Not responding or Disconnected, and when "Client not responding" is raised.
/// Fed what the probe saw, with the time handed in; nothing here asks Windows.</summary>
public class ClientWatchTests
{
    private const string A = "Fixture Alpha";
    private static readonly IntPtr W1 = new(0x1001), W2 = new(0x1002);
    private static readonly DateTime T0 = new(2026, 10, 22, 18, 0, 0, DateTimeKind.Utc);
    private static readonly ClientWatchOptions All = new(HungBadge: true, HungEvent: true, LinkBadge: true, DisconnectSeconds: 60);
    private static readonly IPAddress Server = IPAddress.Parse("192.0.2.10"), Web = IPAddress.Parse("198.51.100.7");
    private static readonly TcpLink[] NoLinks = Array.Empty<TcpLink>();

    private static TcpLink Up(IPAddress to, int port, int pid = 10, bool established = true) => new(pid, to, port, established);

    private static ClientSample S(bool? hung = false, IReadOnlyList<TcpLink>? links = null, int pid = 10, string who = A, IntPtr? w = null) =>
        new(w ?? W1, who, pid, hung, links);

    private static ClientLook At(ClientWatch watch, double seconds, ClientWatchOptions o, params ClientSample[] clients) =>
        watch.Look(T0.AddSeconds(seconds), clients, o);

    private static ClientMark? Change(ClientLook look, IntPtr w) =>
        look.Changes.Where(c => c.Window == w).Select(c => (ClientMark?)c.Mark).SingleOrDefault();

    private static void Marked(ClientMark expected, ClientLook look, IntPtr? w = null) => Assert.Equal<ClientMark?>(expected, Change(look, w ?? W1));
    private static void Unchanged(ClientLook look, IntPtr? w = null) => Assert.Null(Change(look, w ?? W1));

    [Fact]
    public void TheDefaults_AndWhatIsAskedOfWindows()
    {
        Assert.Equal(("client_hung", "client_closed", "critical", 30), (ClientWatch.HungEvent, ClientWatch.ClosedEvent, ClientWatch.Severity, ClientWatch.HungAlertSeconds));
        Assert.Equal((20, 600, 60), (ClientWatchOptions.MinSeconds, ClientWatchOptions.MaxSeconds, ClientWatchOptions.DefaultSeconds));
        var off = new ClientWatchOptions(false, false, false, 60);
        Assert.Equal(ClientProbeWants.None, off.Wants(closedOn: false));
        Assert.Equal(ClientProbeWants.Exits, off.Wants(closedOn: true));
        Assert.Equal(ClientProbeWants.Hung, (off with { HungEvent = true }).Wants(false));
        Assert.Equal(ClientProbeWants.Hung | ClientProbeWants.Links, All.Wants(false));

        var s = new AppSettings();
        Assert.False(ClientWatch.IsOn(s, ClientWatch.HungEvent));               // a missing key is off
        s.EnabledAlertTypes[ClientWatch.HungEvent] = true;
        Assert.True(ClientWatch.IsOn(s, ClientWatch.HungEvent));
        Assert.True(ClientWatch.Owns("client_hung") && ClientWatch.Owns("client_closed") && !ClientWatch.Owns("client_memory"));
    }

    [Fact]
    public void NotResponding_ShowsWhileWindowsSaysSo_AndGoesWhenItAnswers()
    {
        var w = new ClientWatch();
        Unchanged(At(w, 0, All, S(hung: false)));
        Marked(ClientMark.NotResponding, At(w, 3, All, S(hung: true)));
        Unchanged(At(w, 6, All, S(hung: true)));                                 // said once
        Assert.True(w.IsHung(W1));
        Assert.Equal(10, w.PidOf(W1));
        Marked(ClientMark.None, At(w, 9, All, S(hung: false)));
        Assert.False(w.IsHung(W1));
    }

    [Fact]
    public void TheHungEvent_ComesAfterThirtySeconds_OncePerFreeze_AndOnlyForACharacter()
    {
        var w = new ClientWatch();
        Assert.Empty(At(w, 0, All, S(hung: true)).Alerts);
        Assert.Empty(At(w, 29, All, S(hung: true)).Alerts);
        Assert.Equal(new ClientAlert(A, "client_hung", "critical", "30 s"), Assert.Single(At(w, 30, All, S(hung: true)).Alerts));
        Assert.Empty(At(w, 60, All, S(hung: true)).Alerts);
        At(w, 63, All, S(hung: false));
        Assert.Empty(At(w, 64, All, S(hung: true)).Alerts);
        Assert.Single(At(w, 94, All, S(hung: true)).Alerts);                     // a new freeze is told again

        var login = new ClientWatch();
        Marked(ClientMark.NotResponding, At(login, 0, All, S(hung: true, who: "")));
        Assert.Empty(At(login, 40, All, S(hung: true, who: "")).Alerts);         // nobody to name

        var noEvent = new ClientWatch();
        At(noEvent, 0, All with { HungEvent = false }, S(hung: true));
        Assert.Empty(At(noEvent, 40, All with { HungEvent = false }, S(hung: true)).Alerts);

        var noBadge = new ClientWatch();
        Assert.Empty(At(noBadge, 0, All with { HungBadge = false }, S(hung: true)).Changes);
        Assert.Single(At(noBadge, 30, All with { HungBadge = false }, S(hung: true)).Alerts);
    }

    [Fact]
    public void Disconnected_OnlyAfterTheSeconds_AndOnlyOnceTheClientHadAServerConnection()
    {
        var w = new ClientWatch();
        Unchanged(At(w, 0, All, S(links: NoLinks)));                            // never connected: not judged
        Unchanged(At(w, 100, All, S(links: NoLinks)));
        Unchanged(At(w, 103, All, S(links: new[] { Up(Server, 26000) })));
        Unchanged(At(w, 106, All, S(links: NoLinks)));
        Unchanged(At(w, 165, All, S(links: NoLinks)));                          // 59 s
        Marked(ClientMark.Disconnected, At(w, 166, All, S(links: NoLinks)));
        Marked(ClientMark.None, At(w, 169, All, S(links: new[] { Up(Server, 26000) })));
    }

    [Fact]
    public void OnceTheServerPortWasSeen_OnlyItCounts()
    {
        var w = new ClientWatch();
        At(w, 0, All, S(links: new[] { Up(Server, 26000), Up(Web, 443) }));
        At(w, 3, All, S(links: new[] { Up(Web, 443) }));
        Marked(ClientMark.Disconnected, At(w, 63, All, S(links: new[] { Up(Web, 443) })));

        var never = new ClientWatch();                                           // never saw 26000: any remote link counts
        At(never, 0, All, S(links: new[] { Up(Web, 443) }));
        Unchanged(At(never, 100, All, S(links: new[] { Up(Web, 443) })));
    }

    [Fact]
    public void ALoopbackConnection_MeansALocalProxy_AndTheClientIsNeverMarked()
    {
        foreach (var local in new[] { IPAddress.Loopback, IPAddress.IPv6Loopback, IPAddress.Parse("::ffff:127.0.0.1") })
        {
            var w = new ClientWatch();
            At(w, 0, All, S(links: new[] { Up(Server, 26000), Up(local, 8888) }));
            At(w, 3, All, S(links: NoLinks));
            Unchanged(At(w, 300, All, S(links: NoLinks)));
        }
    }

    [Fact]
    public void ALinkOfAnotherProcess_OrNotEstablished_DoesNotCount()
    {
        var w = new ClientWatch();
        At(w, 0, All, S(links: new[] { Up(Server, 26000, pid: 99), Up(Server, 26000, established: false) }));
        At(w, 3, All, S(links: NoLinks));
        Unchanged(At(w, 300, All, S(links: NoLinks)));                          // never armed
    }

    [Fact]
    public void AClientAtTheLoginScreen_IsNotJudgedForDisconnect()
    {
        var w = new ClientWatch();
        At(w, 0, All, S(who: "", links: new[] { Up(Server, 26000) }));
        At(w, 3, All, S(who: "", links: NoLinks));
        Unchanged(At(w, 300, All, S(who: "", links: NoLinks)));
    }

    [Fact]
    public void NotResponding_WinsOverDisconnected_AndUnaskedLinksClearTheMark()
    {
        var w = new ClientWatch();
        At(w, 0, All, S(links: new[] { Up(Server, 26000) }));
        At(w, 3, All, S(links: NoLinks));
        Marked(ClientMark.Disconnected, At(w, 63, All, S(links: NoLinks)));
        Marked(ClientMark.NotResponding, At(w, 66, All, S(hung: true, links: NoLinks)));
        Marked(ClientMark.Disconnected, At(w, 69, All, S(hung: false, links: NoLinks)));
        Marked(ClientMark.None, At(w, 72, All with { LinkBadge = false }, S(links: null)));   // switched off, or a table Windows didn't give
    }

    [Fact]
    public void ANewProcessOnTheSameWindow_StartsAfresh()
    {
        var w = new ClientWatch();
        At(w, 0, All, S(links: new[] { Up(Server, 26000) }));
        Marked(ClientMark.NotResponding, At(w, 3, All, S(hung: true, links: NoLinks)));
        Marked(ClientMark.None, At(w, 6, All, S(pid: 11, links: NoLinks)));    // another client in that window: its own state
        Unchanged(At(w, 300, All, S(pid: 11, links: NoLinks)));                 // not armed yet
        Assert.Equal(11, w.PidOf(W1));
    }

    [Fact]
    public void TheClockSetBack_StartsTheCountsAgain()
    {
        var w = new ClientWatch();
        At(w, 0, All, S(hung: true));
        At(w, 20, All, S(hung: true));
        At(w, 20 - 3600, All, S(hung: true));                                    // the clock went back an hour
        Assert.Empty(At(w, 20 - 3600 + 29, All, S(hung: true)).Alerts);
        Assert.Single(At(w, 20 - 3600 + 30, All, S(hung: true)).Alerts);
    }

    [Fact]
    public void AWindowNoLongerHandedIn_IsForgotten_AndItsMarkTakenOff()
    {
        var w = new ClientWatch();
        Marked(ClientMark.NotResponding, At(w, 0, All, S(hung: true), S(w: W2, pid: 20)));
        var look = At(w, 3, All, S(w: W2, pid: 20));
        Marked(ClientMark.None, look);
        Assert.Null(w.PidOf(W1));
        Assert.Equal(20, w.PidOf(W2));
        At(w, 6, All with { HungBadge = false });
        Assert.Null(w.PidOf(W2));
    }
}
