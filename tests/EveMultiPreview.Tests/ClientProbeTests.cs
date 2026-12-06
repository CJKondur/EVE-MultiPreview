using System.Collections.Generic;
using System.Linq;
using System.Net;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #22, #47: the probe asks Windows only what is wanted, with every question handed in.</summary>
public class ClientProbeTests
{
    private const string A = "Fixture Alpha";
    private static readonly IntPtr W1 = new(0x1001), W2 = new(0x1002), W3 = new(0x1003);
    private static readonly (IntPtr Window, string Character)[] Windows = { (W1, A), (W2, ""), (W3, "Fixture Gone") };

    private static int PidOf(IntPtr w) => w == W1 ? 10 : w == W2 ? 20 : 0;     // W3: its window is gone

    [Fact]
    public void NothingWanted_AsksWindowsNothing()
    {
        Assert.Empty(ClientProbe.Take(Windows, ClientProbeWants.None,
            _ => throw new InvalidOperationException("asked a process"), _ => throw new InvalidOperationException("asked frozen"), null));
    }

    [Fact]
    public void OnlyWhatIsWanted_IsAsked_AndEachClientGetsItsOwnLinks()
    {
        var links = new[]
        {
            new TcpLink(10, IPAddress.Parse("192.0.2.10"), 26000, true),
            new TcpLink(30, IPAddress.Parse("192.0.2.10"), 26000, true),
        };
        var asked = new List<IntPtr>();
        var exitsOnly = ClientProbe.Take(Windows, ClientProbeWants.Exits, PidOf, w => { asked.Add(w); return true; }, links);
        Assert.Equal(new[] { (W1, A, 10), (W2, "", 20) }, exitsOnly.Select(s => (s.Window, s.Character, s.Pid)));
        Assert.All(exitsOnly, s => Assert.True(s.Hung == null && s.Links == null));
        Assert.Empty(asked);

        var all = ClientProbe.Take(Windows, ClientProbeWants.Hung | ClientProbeWants.Links, PidOf, w => w == W1, links);
        Assert.Equal(new bool?[] { true, false }, all.Select(s => s.Hung));
        Assert.Equal(new[] { 1, 0 }, all.Select(s => s.Links!.Count));
        Assert.Equal(10, all[0].Links![0].Pid);

        var noTable = ClientProbe.Take(Windows, ClientProbeWants.Links, PidOf, _ => false, null);
        Assert.All(noTable, s => Assert.Null(s.Links));                           // a table Windows didn't give: not judged
    }
}
