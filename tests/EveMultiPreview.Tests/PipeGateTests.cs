using System.Linq;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>Plan 39 Rulings 2 and 9: the gate of the command pipe and the hello reply's lines, as pure functions.</summary>
public class PipeGateTests
{
    private static readonly PipeClient Me = new(true, false, 4321);
    private static readonly PipeClient MeElevated = new(true, true, 4321);
    private static readonly PipeClient OtherAccount = new(false, true, 4321);

    private static readonly PipeAccess[] EveryAccess =
        (from commands in new[] { false, true }
         from unelevated in new[] { false, true }
         from server in new[] { false, true }
         select new PipeAccess(commands, unelevated, server)).ToArray();

    private static readonly RemoteVerb[] EveryVerb = Enum.GetValues<RemoteVerb>();

    [Fact]
    public void Admits_HelloAndPair_AlwaysForThisAccount_NeverForUnknown()
    {
        Assert.Equal(new[] { RemoteVerb.Hello, RemoteVerb.Pair }, EveryVerb.Where(PipeGate.IsPairing).ToArray());
        Assert.False(PipeGate.IsPairing((RemoteVerb)99));
        foreach (var access in EveryAccess)
        {
            foreach (var client in new[] { Me, MeElevated })
            {
                Assert.True(PipeGate.Admits(RemoteVerb.Hello, client, access));
                Assert.True(PipeGate.Admits(RemoteVerb.Pair, client, access));
            }
            // a client that could not be read, or one of another account, gets nothing at all: hello neither
            foreach (var client in new[] { PipeClient.Unknown, OtherAccount, new PipeClient(false, false, 4321) })
                foreach (var verb in EveryVerb)
                    Assert.False(PipeGate.Admits(verb, client, access), $"{verb} {client} {access}");
        }
        Assert.Equal(new PipeClient(false, false, 0), PipeClient.Unknown);
    }

    [Fact]
    public void Admits_CommandsOff_RefusesEverythingElse_IncludingLiveStateAndLists()
    {
        Assert.Equal(new PipeAccess(false, false, false), PipeAccess.Closed);
        var queries = new[]
        {
            RemoteVerb.LiveState, RemoteVerb.ListCharacters, RemoteVerb.ListGroups, RemoteVerb.ListProfiles, RemoteVerb.State,
            RemoteVerb.ListCommands, RemoteVerb.ListAlertTypes,
        };
        foreach (var access in EveryAccess.Where(a => !a.Commands))
            foreach (var client in new[] { Me, MeElevated })
            {
                foreach (var verb in EveryVerb.Where(v => !PipeGate.IsPairing(v)))
                    Assert.False(PipeGate.Admits(verb, client, access), $"{verb} {client} {access}");
                foreach (var query in queries) Assert.False(PipeGate.Admits(query, client, access));
            }
    }

    /// <summary>Ruling 3: an elevated MultiPreview's list lets its account's ordinary programs connect; the gate keeps them to
    /// hello and pair until the second switch is on. An elevated client needs only the first.</summary>
    [Theory]
    [InlineData(false, false, false, false)]
    [InlineData(false, false, true, false)]
    [InlineData(false, true, false, false)]
    [InlineData(false, true, true, false)]
    [InlineData(true, false, false, false)]   // commands on, second switch off, ordinary program: refused
    [InlineData(true, false, true, true)]
    [InlineData(true, true, false, true)]
    [InlineData(true, true, true, true)]
    public void Admits_ElevatedServer_UnelevatedClient_NeedsTheSecondSwitch(bool commands, bool unelevated, bool clientElevated, bool admitted)
    {
        var access = new PipeAccess(commands, unelevated, ServerElevated: true);
        var client = new PipeClient(true, clientElevated, 4321);
        foreach (var verb in EveryVerb.Where(v => !PipeGate.IsPairing(v)))
            Assert.Equal(admitted, PipeGate.Admits(verb, client, access));
        Assert.True(PipeGate.Admits(RemoteVerb.Hello, client, access));
        Assert.True(PipeGate.Admits(RemoteVerb.Pair, client, access));
    }

    [Fact]
    public void Admits_NormalServer_IgnoresClientElevation()
    {
        foreach (var unelevated in new[] { false, true })
        {
            var access = new PipeAccess(true, unelevated, ServerElevated: false);
            foreach (var verb in EveryVerb)
            {
                Assert.True(PipeGate.Admits(verb, Me, access));
                Assert.True(PipeGate.Admits(verb, MeElevated, access));
            }
        }
    }

    /// <summary>Ruling 1 + 24: no pipe at all only when both switches are off (Plan 38's behaviour); commands on keep the pipe
    /// whatever the pairing switch says.</summary>
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    public void Listens_TruthTable(bool allowPairing, bool acceptCommands, bool listens) =>
        Assert.Equal(listens, PipeGate.Listens(allowPairing, acceptCommands));

    [Fact]
    public void PairingHello_LinesAndIsLine()
    {
        Assert.Equal(new[] { "v=1", "commands=off", "pairing=ready" }, PairingHello.Lines(false, "ready"));
        Assert.Equal(new[] { "v=1", "commands=on", "pairing=blocked" }, PairingHello.Lines(true, "blocked"));
        foreach (var state in new[] { "ready", "asking", "wait", "blocked" })
            Assert.True(PairingHello.IsLine("pairing=" + state));
        Assert.Equal(new[] { "v=1", "commands=off" }, PairingHello.Lines(false, "maybe"));   // a state not on the list is left out
        foreach (var bad in new[]
                 {
                     "pairing=maybe", "pairing=", "pairing=Ready", "pairing=ready ", "commands=yes", "commands=", "x=1", "v=2", "v=1 ",
                     "", "Fixture Alpha", "pairing=ready\n", null,
                 })
            Assert.False(PairingHello.IsLine(bad), bad ?? "null");
    }
}
