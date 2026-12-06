using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #39: the pipe, end to end, inside this test process: each test opens its own pipe
/// (EveMultiPreview.Test.&lt;guid&gt;), never the app's, and stops it. The tests wait on that pipe's own I/O, with the
/// server's read time of 2 s (300 ms only where a quiet client is the point) and outer limits of 10 s; nothing sleeps.
/// A pipe made first by another Windows account cannot be made here: the test of a taken name makes it with this one.</summary>
public class CommandPipeTests
{
    private static readonly TimeSpan Plenty = TimeSpan.FromSeconds(10);
    private static string UniqueName() => "EveMultiPreview.Test." + Guid.NewGuid().ToString("N");

    private sealed class Served : IDisposable
    {
        public readonly List<RemoteCommand> Got = new();
        public readonly List<Exception> Failed = new();
        /// <summary>IDEAS P126: the queries the server handed to its query part (never to the command part).</summary>
        public readonly List<RemoteCommand> Asked = new();
        public readonly string Name = UniqueName();
        /// <summary>Plan 39: what the pairing seam was handed (hello and pair), with the client the server read.</summary>
        public readonly List<(RemoteCommand Command, PipeClient Client)> Paired = new();
        /// <summary>Plan 39: every client the server identified, one per connection that got as far as the gate.</summary>
        public readonly List<PipeClient> Clients = new();
        /// <summary>Plan 39: whether the server thread was still impersonating right after it identified the client (never).</summary>
        public readonly List<bool> StillImpersonating = new();
        public readonly CommandServer Server;

        /// <summary>Plan 39: <paramref name="access"/> defaults to commands on (the old tests' world); <paramref name="identify"/>
        /// null is the real one, <see cref="CommandPipe.ClientOf"/>, by impersonation of this test process.</summary>
        public Served(RemoteOutcome answer = RemoteOutcome.Done, TimeSpan? readTime = null, Func<RemoteCommand, QueryReply>? query = null, Func<long>? elapsedMs = null,
            PipeAccess? access = null, Func<NamedPipeServerStream, PipeClient>? identify = null, Func<RemoteCommand, PipeClient, QueryReply>? pairing = null)
        {
            var (user, owner) = CommandPipe.CurrentAccount();
            var who = identify ?? CommandPipe.ClientOf;
            Server = new CommandServer(Name, CommandPipe.Security(user, owner),
                command => { lock (Got) Got.Add(command); return Task.FromResult(answer); },
                ex => { lock (Failed) Failed.Add(ex); }, readTime ?? CommandServer.ReadTime,
                query is null ? null : command => { lock (Asked) Asked.Add(command); return Task.FromResult(query(command)); }, elapsedMs,
                pairing is null ? null : (command, client) => { lock (Paired) Paired.Add((command, client)); return Task.FromResult(pairing(command, client)); },
                pipe =>
                {
                    var client = who(pipe);
                    lock (Clients)
                    {
                        Clients.Add(client);
                        StillImpersonating.Add(WindowsIdentity.GetCurrent(ifImpersonating: true) != null);
                    }
                    return client;
                })
            { Access = access ?? Open };
            Server.Start();
        }

        public void Dispose() => Server.Dispose();
    }

    /// <summary>Plan 39: commands on, on a server that is not elevated: every verb passes the gate for this account.</summary>
    private static readonly PipeAccess Open = new(true, false, false);
    private static readonly PipeClient Me = new(true, false, 4321);

    private static byte[] Frame(byte[] message) => new[] { (byte)message.Length }.Concat(message).ToArray();
    private static byte[] Frame(string message) => Frame(Encoding.UTF8.GetBytes(message));

    private static NamedPipeClientStream Client(string name)
    {
        var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly, TokenImpersonationLevel.Identification);
        pipe.Connect((int)Plenty.TotalMilliseconds);
        return pipe;
    }

    /// <summary>What the server answers a raw frame: its one byte, or nothing when it hung up.</summary>
    private static byte[] Raw(string name, byte[] frame)
    {
        using var pipe = Client(name);
        pipe.Write(frame);
        pipe.Flush();
        var reply = new byte[2];
        using var limit = new CancellationTokenSource(Plenty);
        try { return reply[..pipe.ReadAsync(reply, limit.Token).AsTask().GetAwaiter().GetResult()]; }
        catch (IOException) { return Array.Empty<byte>(); }
    }

    /// <summary>IDEAS P127: the four explicit verbs travel the real pipe like any other and arrive as themselves, not as the toggles.</summary>
    [Fact]
    public void TheExplicitOnOffCommands_ReachTheServerAsThemselves()
    {
        using var served = new Served();
        var verbs = new[] { RemoteVerb.DoNotDisturbOn, RemoteVerb.DoNotDisturbOff, RemoteVerb.FocusModeOn, RemoteVerb.FocusModeOff };
        foreach (var verb in verbs)
            Assert.Equal(RemoteOutcome.Done, CommandPipe.Send(served.Name, new RemoteCommand(verb, ""), Plenty));
        Assert.Equal(verbs.Select(v => new RemoteCommand(v, "")).ToArray(), served.Got.ToArray());
    }

    // ── IDEAS P126: query verbs whose reply carries data ─────────────────────────────────────────

    private static readonly string[] Characters = { "Fixture Alpha", "Fixture Bravo" };

    private static QueryReply Answer(RemoteCommand command) => command.Verb switch
    {
        RemoteVerb.ListCharacters => new QueryReply(RemoteOutcome.Done, Characters),
        RemoteVerb.ListGroups => new QueryReply(RemoteOutcome.Done, new[] { "Miners", "Haulers" }),
        RemoteVerb.ListProfiles => new QueryReply(RemoteOutcome.Done, new[] { "Default", "Mining" }),
        RemoteVerb.State => new QueryReply(RemoteOutcome.Done, new[] { "do-not-disturb=off", "focus-mode=on", "thumbnails=shown" }),
        _ => new QueryReply(RemoteOutcome.Refused, Array.Empty<string>()),
    };

    /// <summary>A stand-in for a MultiPreview that answers with fixed bytes after reading one frame, so the client's reading of a
    /// reply can be tried with replies the real server never sends (an old server, a lie about the length, a stall).</summary>
    private sealed class Canned : IDisposable
    {
        public readonly string Name = UniqueName();
        private readonly NamedPipeServerStream _pipe;
        private readonly CancellationTokenSource _stop = new(Plenty);
        public readonly Task Finished;
        /// <summary>IDEAS P130: the message an old-shaped server read (exactly the length byte's count), and the three bytes after it when asked.</summary>
        public byte[]? Message, Trailer;

        public Canned(byte[] reply, bool readTrailer = false)
        {
            var (user, owner) = CommandPipe.CurrentAccount();
            _pipe = NamedPipeServerStreamAcl.Create(Name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0,
                CommandPipe.Security(user, owner));
            Finished = Task.Run(async () =>
            {
                try
                {
                    await _pipe.WaitForConnectionAsync(_stop.Token);
                    var length = new byte[1];
                    await _pipe.ReadExactlyAsync(length, _stop.Token);
                    Message = new byte[length[0]];
                    await _pipe.ReadExactlyAsync(Message, _stop.Token);
                    if (readTrailer)
                    {
                        Trailer = new byte[3];
                        await _pipe.ReadExactlyAsync(Trailer, _stop.Token);
                    }
                    await _pipe.WriteAsync(reply, _stop.Token);
                    await _pipe.FlushAsync(_stop.Token);
#pragma warning disable CA2022 // the hang-up of the client ends it, whatever came
                    await _pipe.ReadAsync(new byte[1], _stop.Token);
#pragma warning restore CA2022
                    _pipe.Dispose();   // like the old loop: the instance goes as soon as any byte or the end is read
                }
                catch (Exception ex) when (ex is IOException or OperationCanceledException) { }
            });
        }

        public void Dispose()
        {
            _stop.Cancel();
            try { Finished.GetAwaiter().GetResult(); } catch (Exception) { }
            _pipe.Dispose();
            _stop.Dispose();
        }
    }

    /// <summary>The query verbs reach the server's query part, never its command part, and the lines come back whole.</summary>
    [Fact]
    public void AQuery_ReachesTheQueryPart_AndItsLinesComeBack()
    {
        using var served = new Served(query: Answer);
        var characters = CommandPipe.Query(served.Name, new RemoteCommand(RemoteVerb.ListCharacters, ""), Plenty);
        Assert.Equal(RemoteOutcome.Done, characters.Outcome);
        Assert.Equal(Characters, characters.Lines);
        Assert.Equal(new[] { "Miners", "Haulers" }, CommandPipe.Query(served.Name, new RemoteCommand(RemoteVerb.ListGroups, ""), Plenty).Lines);
        Assert.Equal(new[] { "Default", "Mining" }, CommandPipe.Query(served.Name, new RemoteCommand(RemoteVerb.ListProfiles, ""), Plenty).Lines);
        Assert.Equal(new[] { "do-not-disturb=off", "focus-mode=on", "thumbnails=shown" },
            CommandPipe.Query(served.Name, new RemoteCommand(RemoteVerb.State, ""), Plenty).Lines);
        Assert.Equal(4, served.Asked.Count);
        Assert.Empty(served.Got);                       // a query is never run as a command
        Assert.Empty(served.Failed);
        Assert.Equal(RemoteOutcome.Done, CommandPipe.Send(served.Name, new RemoteCommand(RemoteVerb.FocusMode, ""), Plenty));   // the server goes on
    }

    /// <summary>Nobody running is an answer of no lines, not a failure.</summary>
    [Fact]
    public void AQueryWithNothingToList_IsDoneWithNoLines()
    {
        using var served = new Served(query: _ => new QueryReply(RemoteOutcome.Done, Array.Empty<string>()));
        var reply = CommandPipe.Query(served.Name, new RemoteCommand(RemoteVerb.ListCharacters, ""), Plenty);
        Assert.Equal(RemoteOutcome.Done, reply.Outcome);
        Assert.Empty(reply.Lines);
    }

    /// <summary>Review Focus 5: a command that is not a query keeps the one-byte reply exactly, whatever the verb. Plan 39: with
    /// commands on and the real identity of this account, every one of them still reaches the command part (pair, which goes to
    /// the pairing seam, is the one exception and has its own tests).</summary>
    [Fact]
    public void ACommandThatIsNotAQuery_GetsExactlyOneByte_NeverAPayload()
    {
        using var served = new Served(query: Answer, access: Open);
        var verbs = Enum.GetValues<RemoteVerb>().Where(v => !RemoteCommand.IsQuery(v) && !PipeGate.IsPairing(v)).ToArray();
        foreach (var verb in verbs)
        {
            var command = new RemoteCommand(verb, RemoteCommand.TakesName(verb) ? "Fixture Alpha" : "");
            Assert.Equal(new byte[] { 0 }, Raw(served.Name, Frame(command.ToMessage())));
        }
        Assert.Empty(served.Asked);
        Assert.Equal(verbs.Length, served.Got.Count);
        Assert.Equal(Enum.GetValues<RemoteVerb>().Count(v => !RemoteCommand.IsQuery(v)) - 1, verbs.Length);   // only pair is left out
    }

    // ── Plan 39: the gate, client identity and the pairing seam ───────────────────────────────

    /// <summary>Ruling 4, the real thing: the server reads this test process's own token by impersonation. It is this account, its
    /// elevation is this process's, its PID is this process's, and the server thread is no longer impersonating afterwards.</summary>
    [Fact]
    public void TheRealIdentity_OfAClientInThisProcess_IsThisAccount_AndImpersonationIsReverted()
    {
        using var served = new Served();
        Assert.Equal(RemoteOutcome.Done, CommandPipe.Send(served.Name, new RemoteCommand(RemoteVerb.FocusMode, ""), Plenty));
        lock (served.Clients)
        {
            var client = Assert.Single(served.Clients);
            Assert.Equal(new PipeClient(true, CommandPipe.IsElevated(), (uint)Environment.ProcessId), client);
            Assert.False(Assert.Single(served.StillImpersonating));
        }
    }

    /// <summary>Ruling 4: a pipe with no client (nothing to impersonate) cannot be identified, and that is Unknown, not a throw.</summary>
    [Fact]
    public void ClientOf_APipeWithNoClient_IsUnknown()
    {
        using var lonely = new NamedPipeServerStream(UniqueName(), PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        Assert.Same(PipeClient.Unknown, CommandPipe.ClientOf(lonely));
    }

    /// <summary>Ruling 4, fix round 1: a real client that allows only anonymous impersonation cannot be identified. It is Unknown,
    /// so even hello is refused (commands on), nothing runs, and the server thread is not left impersonating.</summary>
    [Fact]
    public async Task AnAnonymousClient_IsUnknown_HelloIsRefused_AndImpersonationIsReverted()
    {
        using var served = new Served(query: Answer, access: new PipeAccess(true, true, false),
            pairing: (_, _) => new QueryReply(RemoteOutcome.Done, PairingHello.Lines(true, "ready")));
        foreach (var message in new[] { "hello\n", "focus-mode\n" })
        {
            using var pipe = new NamedPipeClientStream(".", served.Name, PipeDirection.InOut,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly, TokenImpersonationLevel.Anonymous);
            pipe.Connect((int)Plenty.TotalMilliseconds);
            pipe.Write(Frame(message));
            pipe.Flush();
            var reply = new byte[2];
            using var limit = new CancellationTokenSource(Plenty);
            int read = await pipe.ReadAsync(reply, limit.Token);
            Assert.Equal(new byte[] { 1 }, reply[..read]);
        }
        lock (served.Clients)
        {
            Assert.Equal(new[] { PipeClient.Unknown, PipeClient.Unknown }, served.Clients.ToArray());
            Assert.Equal(new[] { false, false }, served.StillImpersonating.ToArray());
        }
        Assert.Empty(served.Paired);
        Assert.Empty(served.Got);
        Assert.Equal(RemoteOutcome.Done, CommandPipe.Send(served.Name, new RemoteCommand(RemoteVerb.FocusMode, ""), Plenty));   // a real client still gets in
    }

    /// <summary>Fix round 1, the second start's question over a real pipe: commands off, the gate refuses the command, hello is
    /// refused (no seam yet) or says commands=off, so the player is told; with commands=on in hello, not.</summary>
    [Fact]
    public void ASecondStartRefusedByTheGate_SaysCommandsOff_UnlessHelloSaysCommandsOn()
    {
        var focus = new[] { "--focus-mode" };
        string? pairingState = null;
        bool commandsOn = false;   // what Task 2's seam will read from the server's Access
        using var served = new Served(access: PipeAccess.Closed, identify: _ => Me,
            pairing: (_, _) => pairingState is { } state ? new QueryReply(RemoteOutcome.Done, PairingHello.Lines(commandsOn, state)) : QueryReply.Refused);
        QueryReply Hello() => CommandPipe.Query(served.Name, new RemoteCommand(RemoteVerb.Hello, ""), Plenty);
        var outcome = RemoteCommandLine.Forward(focus, c => CommandPipe.Send(served.Name, c, Plenty))!.Value;
        Assert.Equal(RemoteOutcome.Refused, outcome);
        Assert.True(RemoteCommandLine.SaysCommandsOff(focus, outcome, Hello));             // hello refused: no seam
        pairingState = "ready";
        Assert.True(RemoteCommandLine.SaysCommandsOff(focus, outcome, Hello));             // commands=off
        served.Server.Access = Open;
        commandsOn = true;
        Assert.False(RemoteCommandLine.SaysCommandsOff(focus, RemoteOutcome.Refused, Hello));   // commands=on: refused for another reason
        Assert.Empty(served.Got);
    }

    [Fact]
    public void ClosedAccess_FocusIsRefused_AndRunNeverCalled()
    {
        using var served = new Served(query: Answer, access: PipeAccess.Closed, identify: _ => Me);
        using (var unstarted = new CommandServer("x", new PipeSecurity(), _ => Task.FromResult(RemoteOutcome.Done), _ => { }))
            Assert.Equal(PipeAccess.Closed, unstarted.Access);                                                      // the start value
        Assert.Equal(RemoteOutcome.Refused, CommandPipe.Send(served.Name, new RemoteCommand(RemoteVerb.Focus, "Fixture Alpha"), Plenty));
        Assert.Equal(RemoteOutcome.Refused, CommandPipe.Query(served.Name, new RemoteCommand(RemoteVerb.LiveState, ""), Plenty).Outcome);
        Assert.Equal(RemoteOutcome.Refused, CommandPipe.Query(served.Name, new RemoteCommand(RemoteVerb.ListCharacters, ""), Plenty).Outcome);
        Assert.Equal(new byte[] { 1 }, Raw(served.Name, Frame("list-characters\n")));     // one byte: no payload, no names
        Assert.Empty(served.Got);
        Assert.Empty(served.Asked);
        Assert.Empty(served.Failed);
    }

    [Fact]
    public void ClosedAccess_HelloReachesThePairingSeam_WithTheClient()
    {
        var client = new PipeClient(true, false, 777);
        using var served = new Served(query: Answer, access: PipeAccess.Closed, identify: _ => client,
            pairing: (command, _) => new QueryReply(RemoteOutcome.Done,
                PairingHello.Lines(false, "ready").Concat(new[] { "Fixture Alpha", "x=1", "pairing=maybe" }).ToArray()));
        var hello = CommandPipe.Query(served.Name, new RemoteCommand(RemoteVerb.Hello, ""), Plenty);
        Assert.Equal(RemoteOutcome.Done, hello.Outcome);
        Assert.Equal(new[] { "v=1", "commands=off", "pairing=ready" }, hello.Lines);       // the framing keeps only the hello lines
        Assert.Equal(RemoteOutcome.Done, CommandPipe.Send(served.Name, new RemoteCommand(RemoteVerb.Pair, ""), Plenty));
        lock (served.Paired)
            Assert.Equal(new[] { (new RemoteCommand(RemoteVerb.Hello, ""), client), (new RemoteCommand(RemoteVerb.Pair, ""), client) }, served.Paired.ToArray());
        Assert.Empty(served.Got);
        Assert.Empty(served.Asked);
    }

    [Fact]
    public void UnknownClient_HelloIsRefused()
    {
        using var served = new Served(query: Answer, access: new PipeAccess(true, true, false), identify: _ => PipeClient.Unknown,
            pairing: (_, _) => new QueryReply(RemoteOutcome.Done, PairingHello.Lines(true, "ready")));
        Assert.Equal(RemoteOutcome.Refused, CommandPipe.Query(served.Name, new RemoteCommand(RemoteVerb.Hello, ""), Plenty).Outcome);
        Assert.Equal(RemoteOutcome.Refused, CommandPipe.Send(served.Name, new RemoteCommand(RemoteVerb.Pair, ""), Plenty));
        Assert.Equal(RemoteOutcome.Refused, CommandPipe.Send(served.Name, new RemoteCommand(RemoteVerb.FocusMode, ""), Plenty));
        Assert.Equal(RemoteOutcome.Refused, CommandPipe.Query(served.Name, new RemoteCommand(RemoteVerb.State, ""), Plenty).Outcome);
        Assert.Empty(served.Paired);
        Assert.Empty(served.Got);
        Assert.Empty(served.Asked);
    }

    /// <summary>An identify that throws is an Unknown client, never a crash and never a pass.</summary>
    [Fact]
    public void AnIdentifyThatThrows_IsAnUnknownClient()
    {
        using var served = new Served(access: Open, identify: _ => throw new InvalidOperationException("no token"));
        Assert.Equal(RemoteOutcome.Refused, CommandPipe.Send(served.Name, new RemoteCommand(RemoteVerb.FocusMode, ""), Plenty));
        Assert.Empty(served.Got);
    }

    [Fact]
    public void AccessChange_TakesEffectOnTheNextConnection_WithoutANewServer()
    {
        using var served = new Served(access: PipeAccess.Closed, identify: _ => Me);
        var focusMode = new RemoteCommand(RemoteVerb.FocusMode, "");
        Assert.Equal(RemoteOutcome.Refused, CommandPipe.Send(served.Name, focusMode, Plenty));
        served.Server.Access = Open;
        Assert.Equal(RemoteOutcome.Done, CommandPipe.Send(served.Name, focusMode, Plenty));
        served.Server.Access = new PipeAccess(true, false, ServerElevated: true);        // an ordinary client of an elevated server
        Assert.Equal(RemoteOutcome.Refused, CommandPipe.Send(served.Name, focusMode, Plenty));
        served.Server.Access = new PipeAccess(true, true, ServerElevated: true);         // the second switch lets it in
        Assert.Equal(RemoteOutcome.Done, CommandPipe.Send(served.Name, focusMode, Plenty));
        served.Server.Access = PipeAccess.Closed;
        Assert.Equal(RemoteOutcome.Refused, CommandPipe.Send(served.Name, focusMode, Plenty));
        Assert.Equal(new[] { focusMode, focusMode }, served.Got.ToArray());
        Assert.False(served.Server.Failed);
    }

    [Fact]
    public void PairWithoutSeam_IsRefusedInOneByte()
    {
        using (var bare = new Served(access: Open, identify: _ => Me))
        {
            Assert.Equal(new byte[] { 1 }, Raw(bare.Name, Frame("pair\n")));
            Assert.Equal(new byte[] { 1 }, Raw(bare.Name, Frame("hello\n")));
            Assert.Empty(bare.Got);
        }
        // with a seam, pair is still one byte: whatever lines the seam hands back are never sent
        using var seamed = new Served(access: PipeAccess.Closed, identify: _ => Me,
            pairing: (_, _) => new QueryReply(RemoteOutcome.Done, PairingHello.Lines(false, "asking")));
        Assert.Equal(new byte[] { 0 }, Raw(seamed.Name, Frame("pair\n")));
        Assert.Equal(new byte[] { 0, 0 }, Raw(seamed.Name, Frame("hello\n")));            // a query's Done: the payload follows
    }

    /// <summary>Review Focus 5: an old one-byte consumer reads the outcome of a query, hangs up with the rest unread, and the
    /// server goes on to the next client: the hang-up is still read as the end of a turn.</summary>
    [Fact]
    public void AnOldClient_ReadsTheOutcomeByteOfAQuery_HangsUp_AndTheServerGoesOn()
    {
        using var served = new Served(query: Answer);
        using (var pipe = Client(served.Name))
        {
            pipe.Write(Frame(new RemoteCommand(RemoteVerb.ListCharacters, "").ToMessage()));
            pipe.Flush();
            var one = new byte[1];
            using var limit = new CancellationTokenSource(Plenty);
            Assert.Equal(1, pipe.ReadAsync(one, limit.Token).AsTask().GetAwaiter().GetResult());
            Assert.Equal(0, one[0]);
        }
        Assert.Equal(RemoteOutcome.Done, CommandPipe.Send(served.Name, new RemoteCommand(RemoteVerb.ToggleThumbnails, ""), Plenty));
        Assert.Equal(Characters, CommandPipe.Query(served.Name, new RemoteCommand(RemoteVerb.ListCharacters, ""), Plenty).Lines);
        Assert.Empty(served.Failed);
    }

    /// <summary>Ruling 5, on the wire: the outcome byte, two bytes of length (big-endian), then the text.</summary>
    [Fact]
    public void AQueryReply_IsTheOutcomeByte_TheLength_ThenTheText()
    {
        using var served = new Served(query: Answer);
        using var pipe = Client(served.Name);
        pipe.Write(Frame(new RemoteCommand(RemoteVerb.ListCharacters, "").ToMessage()));
        pipe.Flush();
        var text = Encoding.UTF8.GetBytes("Fixture Alpha\nFixture Bravo\n");
        var reply = new byte[3 + text.Length];
        using var limit = new CancellationTokenSource(Plenty);
        pipe.ReadExactlyAsync(reply, limit.Token).AsTask().GetAwaiter().GetResult();
        Assert.Equal(new byte[] { 0, 0, (byte)text.Length }.Concat(text).ToArray(), reply);
    }

    /// <summary>A server with no query part (and an older MultiPreview, which does not know the word) answers Refused, one byte.</summary>
    [Fact]
    public void AQueryToAServerThatHasNoQueryPart_IsRefused()
    {
        using var served = new Served();
        var reply = CommandPipe.Query(served.Name, new RemoteCommand(RemoteVerb.ListCharacters, ""), Plenty);
        Assert.Equal(RemoteOutcome.Refused, reply.Outcome);
        Assert.Empty(reply.Lines);
        Assert.Empty(served.Got);
        Assert.Equal(new byte[] { 1 }, Raw(served.Name, Frame("list-characters\n")));
    }

    /// <summary>Review Focus 5: an older MultiPreview answers an unknown word Refused in one byte; the client reads no payload from it
    /// and does not wait for one.</summary>
    [Fact]
    public void AQueryToAnOlderServer_IsRefused_NotAHang()
    {
        using var older = new Canned(new byte[] { (byte)RemoteOutcome.Refused });
        var reply = CommandPipe.Query(older.Name, new RemoteCommand(RemoteVerb.State, ""), Plenty);
        Assert.Equal(RemoteOutcome.Refused, reply.Outcome);
        Assert.Empty(reply.Lines);
    }

    /// <summary>The query part says NotFound (or anything but Done): one byte, no payload.</summary>
    [Fact]
    public void AQueryThatIsNotDone_CarriesNoPayload()
    {
        using var served = new Served(query: _ => new QueryReply(RemoteOutcome.NotReachable, new[] { "Fixture Alpha" }));
        var reply = CommandPipe.Query(served.Name, new RemoteCommand(RemoteVerb.ListCharacters, ""), Plenty);
        Assert.Equal(RemoteOutcome.NotReachable, reply.Outcome);
        Assert.Empty(reply.Lines);
        Assert.Equal(new byte[] { 3 }, Raw(served.Name, Frame("list-characters\n")));
    }

    /// <summary>The reply is cut at a whole line within 4,096 bytes, and a name Clean refuses is left out, over the real pipe.</summary>
    [Fact]
    public void ALongAnswer_IsCutAtAWholeLine_AndARefusedNameIsLeftOut_OverThePipe()
    {
        var names = Enumerable.Range(0, 300).Select(i => ("Fixture " + i.ToString("D3")).PadRight(40, 'x')).ToList();   // 41 bytes with the break: 99 fit
        names.Insert(1, "Fixture" + char.ConvertFromUtf32(7) + "Bad");
        names.Insert(2, new string('a', RemoteCommand.MaxArgumentLength + 1));
        using var served = new Served(query: _ => new QueryReply(RemoteOutcome.Done, names));
        var reply = CommandPipe.Query(served.Name, new RemoteCommand(RemoteVerb.ListCharacters, ""), Plenty);
        Assert.Equal(RemoteOutcome.Done, reply.Outcome);
        var kept = names.Where(n => RemoteCommand.Clean(n) == n).ToList();
        Assert.True(reply.Lines.Count is > 50 and < 300, "the cut should keep many lines and drop the rest");
        Assert.Equal(kept.Take(reply.Lines.Count), reply.Lines);                           // whole lines, in order, none refused
        Assert.True(reply.Lines.Sum(l => Encoding.UTF8.GetByteCount(l) + 1) <= QueryPayload.MaxBytes);
        Assert.True(reply.Lines.Sum(l => Encoding.UTF8.GetByteCount(l) + 1) + 41 > QueryPayload.MaxBytes, "no room left for the next line");
        Assert.DoesNotContain(reply.Lines, l => RemoteCommand.Clean(l) != l);
    }

    // ── Plan 38: live-state ─────────────────────────────────────────────────────────────────────

    private static RemoteQueryRunner LiveRunner(Func<IReadOnlyList<string>>? liveState) => new()
    {
        Running = () => Characters,
        Profiles = () => new[] { "Default" },
        Groups = () => new[] { "Miners" },
        IsDoNotDisturbOn = () => false,
        IsFocusModeOn = () => false,
        AreThumbnailsHidden = () => false,
        LiveState = liveState,
    };

    private static readonly LiveGlobals SomeGlobals = new(true, false, false, true, false, "warning", "Default", "Default");

    /// <summary>Plan 38: live-state travels the real pipe like a query and arrives line for line; a character whose name would
    /// break the line format is left out by the server's framing, the rest are kept.</summary>
    [Fact]
    public void LiveState_RoundTripsThroughARealServer()
    {
        var good = new[] { new NameBarEntry("Fixture Alpha", "#4fc3f7", "critical", true), new NameBarEntry("Fixture Bravo", null, null, false) };
        var withBad = new[] { good[0], new NameBarEntry("Fixture|Bad", null, null, false), good[1] };
        using var served = new Served(query: LiveRunner(() => LiveState.Lines(SomeGlobals, withBad, n => n)).Query);
        var reply = CommandPipe.Query(served.Name, new RemoteCommand(RemoteVerb.LiveState, ""), Plenty);
        Assert.Equal(RemoteOutcome.Done, reply.Outcome);
        Assert.Equal(LiveState.Lines(SomeGlobals, good, n => n), reply.Lines);
        Assert.Equal("c=1|critical|4FC3F7|Fixture Alpha|Fixture Alpha", reply.Lines[9]);
        Assert.Empty(served.Got);
    }

    /// <summary>Plan 38 addendum: the event lines travel the real pipe with the rest, line for line; an event line of a character
    /// whose character line the server's framing refuses was never made, and an unlisted key is no line.</summary>
    [Fact]
    public void LiveState_RoundTrip_CarriesEventLines()
    {
        var globals = new LiveGlobals(true, false, false, true, false, "critical", "Default", "Default", "warp_scramble");
        var entries = new[]
        {
            new NameBarEntry("Fixture Alpha", "#4fc3f7", "critical", true, "warp_scramble"),
            new NameBarEntry("Fixture|Bad", null, "warning", false, "attack"),
            new NameBarEntry("Fixture Bravo", null, "warning", false, "custom"),
            new NameBarEntry("Fixture Charlie", null, null, false),
        };
        using var served = new Served(query: LiveRunner(() => LiveState.Lines(globals, entries, n => n)).Query);
        var reply = CommandPipe.Query(served.Name, new RemoteCommand(RemoteVerb.LiveState, ""), Plenty);
        Assert.Equal(RemoteOutcome.Done, reply.Outcome);
        Assert.Equal(new[]
        {
            "v=1", "do-not-disturb=on", "focus-mode=off", "thumbnails=shown", "name-bar=on", "streamer=off", "alert=critical",
            "profile=Default", "profile-shown=Default", "alert-event=warp_scramble",
            "c=1|critical|4FC3F7|Fixture Alpha|Fixture Alpha",
            "c=0|warning|-|Fixture Bravo|Fixture Bravo",
            "c=0|none|-|Fixture Charlie|Fixture Charlie",
            "e=Fixture Alpha|warp_scramble",
            "e=Fixture Bravo|custom",
        }, reply.Lines);
        Assert.Empty(served.Got);
    }

    /// <summary>Plan 38: a MultiPreview whose runner has no live-state part answers Refused in one byte, no payload.</summary>
    [Fact]
    public void LiveState_WithoutASeam_IsRefused_InOneByte()
    {
        using var served = new Served(query: LiveRunner(null).Query);
        var reply = CommandPipe.Query(served.Name, new RemoteCommand(RemoteVerb.LiveState, ""), Plenty);
        Assert.Equal(RemoteOutcome.Refused, reply.Outcome);
        Assert.Empty(reply.Lines);
        Assert.Equal(new byte[] { 1 }, Raw(served.Name, Frame("live-state\n")));
    }

    /// <summary>Plan 39 (Task 3): the two lists travel the real pipe, each judged by its own line format (a line the format refuses
    /// is left out, never cut); closed to the gate they are one byte, and the query part is never asked.</summary>
    [Fact]
    public void ListCommands_And_ListAlertTypes_RoundTrip_WhenAdmitted_RefusedWhenClosed()
    {
        var commands = RemoteCommand.CommandLines(v => "Do " + RemoteCommand.WordOf(v));
        var types = LiveState.AlertTypeLines(k => "Label " + k);
        var runner = new RemoteQueryRunner
        {
            Running = () => Characters, Profiles = () => new[] { "Default" }, Groups = () => new[] { "Miners" },
            IsDoNotDisturbOn = () => false, IsFocusModeOn = () => false, AreThumbnailsHidden = () => false,
            // after the good lines: the pipe-only words, a wrong kind, a name-rule line and a bar in a label, none of which may reach the plugin
            Commands = () => commands.Concat(new[] { "hello|n|Hello", "focus|n|Wrong kind", "Fixture Alpha", "focus|c|Bring|front" }).ToList(),
            AlertTypes = () => types.Concat(new[] { "custom:abc123|Rule", "attack|Under|attack", "Fixture Alpha" }).ToList(),
        };
        using (var served = new Served(query: runner.Query, identify: _ => Me))
        {
            var cmdReply = CommandPipe.Query(served.Name, new RemoteCommand(RemoteVerb.ListCommands, ""), Plenty);
            Assert.Equal(RemoteOutcome.Done, cmdReply.Outcome);
            Assert.Equal(commands, cmdReply.Lines);
            Assert.Contains("focus|c|Do focus", cmdReply.Lines);
            var typeReply = CommandPipe.Query(served.Name, new RemoteCommand(RemoteVerb.ListAlertTypes, ""), Plenty);
            Assert.Equal(RemoteOutcome.Done, typeReply.Outcome);
            Assert.Equal(types, typeReply.Lines);
            Assert.Contains("warp_scramble|Label warp_scramble", typeReply.Lines);
            Assert.Equal(new[] { RemoteVerb.ListCommands, RemoteVerb.ListAlertTypes }, served.Asked.Select(c => c.Verb).ToArray());
            Assert.Empty(served.Got);
        }

        // no part handed in (an older runner): Refused in one byte
        using (var bare = new Served(query: LiveRunner(null).Query, identify: _ => Me))
        {
            Assert.Equal(new byte[] { 1 }, Raw(bare.Name, Frame("list-commands\n")));
            Assert.Equal(new byte[] { 1 }, Raw(bare.Name, Frame("list-alert-types\n")));
        }

        // not admitted (commands off, nobody paired): one byte, nothing about the player leaves, the query part is not asked
        using var closed = new Served(query: runner.Query, access: PipeAccess.Closed, identify: _ => Me);
        Assert.Equal(new byte[] { 1 }, Raw(closed.Name, Frame("list-commands\n")));
        Assert.Equal(new byte[] { 1 }, Raw(closed.Name, Frame("list-alert-types\n")));
        Assert.Equal(RemoteOutcome.Refused, CommandPipe.Query(closed.Name, new RemoteCommand(RemoteVerb.ListCommands, ""), Plenty).Outcome);
        Assert.Empty(closed.Asked);
    }

    /// <summary>Plan 38: the other queries keep the name rule (a name with a bar passes, a long one does not); live-state is judged
    /// by its own format (a line that is no key=value of it is left out).</summary>
    [Fact]
    public void OldQueries_StillFrameWithTheOldRule()
    {
        var odd = new[] { "Fixture Alpha", "Fixture|Pipe", new string('a', RemoteCommand.MaxArgumentLength + 1), "v=1" };
        using var served = new Served(query: command => new QueryReply(RemoteOutcome.Done, command.Verb == RemoteVerb.LiveState
            ? new[] { "v=1", "Fixture Alpha", "streamer=on" } : odd));
        Assert.Equal(new[] { "Fixture Alpha", "Fixture|Pipe", "v=1" }, CommandPipe.Query(served.Name, new RemoteCommand(RemoteVerb.ListCharacters, ""), Plenty).Lines);
        Assert.Equal(new[] { "v=1", "streamer=on" }, CommandPipe.Query(served.Name, new RemoteCommand(RemoteVerb.LiveState, ""), Plenty).Lines);
    }

    /// <summary>The client reads no more than the cap: a length past 4,096 is no reply, though the bytes are there.</summary>
    [Fact]
    public void TheClient_RefusesALengthPastTheCap_EvenIfTheBytesFollow()
    {
        int length = QueryPayload.MaxBytes + 1;
        var lie = new byte[] { 0, (byte)(length >> 8), (byte)(length & 0xFF) }.Concat(Enumerable.Repeat((byte)'a', length - 1).Append((byte)'\n')).ToArray();
        using var canned = new Canned(lie, readTrailer: true);   // a server that read the trailer and then stays up
        var reply = CommandPipe.Query(canned.Name, new RemoteCommand(RemoteVerb.ListCharacters, ""), Plenty);
        Assert.Equal(RemoteOutcome.NotReachable, reply.Outcome);
        Assert.Empty(reply.Lines);
    }

    /// <summary>The client's read is bounded by the send time: a reply that promises 16 bytes and stops after 3 ends with the clock.</summary>
    [Fact]
    public void TheClientsRead_IsBoundedByTheSendTime()
    {
        using var canned = new Canned(new byte[] { 0, 0, 16, (byte)'a', (byte)'b', (byte)'\n' }, readTrailer: true);   // it stays up, waiting for the hang-up
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var reply = CommandPipe.Query(canned.Name, new RemoteCommand(RemoteVerb.ListCharacters, ""), TimeSpan.FromMilliseconds(600));
        clock.Stop();
        Assert.Equal(RemoteOutcome.NotReachable, reply.Outcome);
        Assert.Empty(reply.Lines);
        Assert.InRange(clock.Elapsed.TotalMilliseconds, 500, 5000);   // it waited for the stall and ended with the clock, not with a closed pipe
    }

    /// <summary>A reply whose text is not UTF-8 is no reply.</summary>
    [Fact]
    public void TheClient_RefusesATextThatIsNotUtf8()
    {
        using var canned = new Canned(new byte[] { 0, 0, 3, 0x46, 0xFF, 0x0A }, readTrailer: true);
        var reply = CommandPipe.Query(canned.Name, new RemoteCommand(RemoteVerb.ListCharacters, ""), Plenty);
        Assert.Equal(RemoteOutcome.NotReachable, reply.Outcome);
        Assert.Empty(reply.Lines);
    }

    /// <summary>Ruling 5: a query verb is refused where a command is sent (a second start's way), before any pipe is opened; and
    /// Query takes nothing but a query verb.</summary>
    [Fact]
    public void AQueryVerb_IsRefusedWhereACommandIsSent_AndACommandIsRefusedWhereAQueryIsSent()
    {
        using var served = new Served(query: Answer);
        foreach (var verb in new[] { RemoteVerb.ListCharacters, RemoteVerb.ListGroups, RemoteVerb.ListProfiles, RemoteVerb.State })
            Assert.Equal(RemoteOutcome.Refused, CommandPipe.Send(served.Name, new RemoteCommand(verb, ""), Plenty));
        Assert.Empty(served.Asked);
        Assert.Empty(served.Got);
        // no server at all: still Refused, not NotReachable: it never tried to connect
        Assert.Equal(RemoteOutcome.Refused, CommandPipe.Send(UniqueName(), new RemoteCommand(RemoteVerb.State, ""), TimeSpan.FromMilliseconds(300)));
        var wrong = CommandPipe.Query(served.Name, new RemoteCommand(RemoteVerb.Focus, "Fixture Alpha"), Plenty);
        Assert.Equal(RemoteOutcome.Refused, wrong.Outcome);
        Assert.Empty(wrong.Lines);
        Assert.Empty(served.Got);
    }

    [Fact]
    public void AQuery_WithNoServer_IsNotReachable()
    {
        var reply = CommandPipe.Query(UniqueName(), new RemoteCommand(RemoteVerb.State, ""), TimeSpan.FromMilliseconds(300));
        Assert.Equal(RemoteOutcome.NotReachable, reply.Outcome);
        Assert.Empty(reply.Lines);
    }

    /// <summary>A query part that throws is reported like a command that throws, and the server goes on.</summary>
    [Fact]
    public void AQueryPartThatThrows_IsNotReachable_AndTheServerGoesOn()
    {
        using var served = new Served(query: command => command.Verb == RemoteVerb.State ? throw new InvalidOperationException("boom") : Answer(command));
        Assert.Equal(RemoteOutcome.NotReachable, CommandPipe.Query(served.Name, new RemoteCommand(RemoteVerb.State, ""), Plenty).Outcome);
        Assert.Equal(Characters, CommandPipe.Query(served.Name, new RemoteCommand(RemoteVerb.ListCharacters, ""), Plenty).Lines);
        lock (served.Failed) Assert.Single(served.Failed);
    }

    [Fact]
    public void ACommand_ReachesTheServer_AndItsAnswerComesBack()
    {
        using var served = new Served(RemoteOutcome.NotFound);
        Assert.Equal(RemoteOutcome.NotFound, CommandPipe.Send(served.Name, new RemoteCommand(RemoteVerb.Focus, "Fixture Alpha"), Plenty));
        Assert.Equal(RemoteOutcome.NotFound, CommandPipe.Send(served.Name, new RemoteCommand(RemoteVerb.FocusMode, ""), Plenty));
        Assert.Equal(new[] { new RemoteCommand(RemoteVerb.Focus, "Fixture Alpha"), new RemoteCommand(RemoteVerb.FocusMode, "") }, served.Got);
        Assert.Empty(served.Failed);
    }

    /// <summary>IDEAS P130 (a): a command that ran far more rarely ends its sender with exit 3. App waits up to CommandServer.ReadTime
    /// for the window's thread to START a command and then awaits the started command; the server serves one sender at a time, so a
    /// sender queued behind another also waits that sender's whole turn. The sender's one clock (connect + write + answer) covers
    /// its own queue wait, the sender ahead of it, and a margin of two seconds for the started command to finish. (Three or more
    /// queued senders can still outlast it: a time budget, not a guarantee.)</summary>
    [Fact]
    public void TheSender_WaitsLongerThanTwoQueueWaits_SoACommandThatRanIsAnsweredBeforeItGivesUp()
    {
        Assert.True(CommandPipe.SendTime >= CommandServer.ReadTime + CommandServer.ReadTime + TimeSpan.FromSeconds(2),
            $"SendTime is {CommandPipe.SendTime}: shorter than two queue waits and a margin of two seconds");
    }

    /// <summary>IDEAS P130 (a), the review's addition: the longer clock is for the write and the answer. Finding nobody (no pipe of
    /// that name: the switch is off, or MultiPreview is still starting) still gives up after <see cref="CommandPipe.ConnectTime"/>,
    /// as it did when the whole clock was 3 s, for a command and for a query alike. About 3 s of wall time, no CPU: the pipe is
    /// waited for, with the clock far from SendTime.</summary>
    [Fact]
    public async Task NobodyThere_IsGivenUpOnAfterTheConnectTime_NotAfterTheWholeSendTime()
    {
        Assert.Equal(TimeSpan.FromSeconds(3), CommandPipe.ConnectTime);
        Assert.True(CommandPipe.ConnectTime < CommandPipe.SendTime);
        var name = UniqueName();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var command = Task.Run(() => CommandPipe.SendAsync(name, new RemoteCommand(RemoteVerb.FocusMode, ""), CommandPipe.SendTime));
        var query = Task.Run(() => CommandPipe.QueryAsync(name, new RemoteCommand(RemoteVerb.State, ""), CommandPipe.SendTime));
        Assert.Equal(RemoteOutcome.NotReachable, await command.WaitAsync(Plenty));
        Assert.Equal(RemoteOutcome.NotReachable, (await query.WaitAsync(Plenty)).Outcome);
        clock.Stop();
        Assert.True(clock.Elapsed < CommandPipe.ConnectTime + TimeSpan.FromSeconds(1.5),
            $"gave up after {clock.Elapsed}: the connect was not cut at {CommandPipe.ConnectTime}");
    }

    /// <summary>IDEAS P130 (a), the review's story: a second sender sits behind a first whose command takes 2.2 s. Its turn starts
    /// when the first is answered, so its answer comes at about 4.5 s: past the old 3 s clock (it would have exited 3 while its
    /// command ran afterwards), inside SendTime. Both are answered Done and both commands ran. About 4.5 s of wall time, no CPU.
    /// Not pinned: a third sender behind these two (6.7 s) outlasts SendTime, which is the budget's limit.</summary>
    [Fact]
    public async Task ASenderQueuedBehindAnother_IsStillAnswered_WhenItsTurnComesAfterTheOldClock()
    {
        var perCommand = TimeSpan.FromSeconds(2.2);
        var name = UniqueName();
        int ran = 0;
        var (user, owner) = CommandPipe.CurrentAccount();
        using var server = new CommandServer(name, CommandPipe.Security(user, owner),
            async command => { await Task.Delay(perCommand); Interlocked.Increment(ref ran); return RemoteOutcome.Done; }, _ => { }) { Access = Open };
        server.Start();

        var first = Task.Run(() => CommandPipe.Send(name, new RemoteCommand(RemoteVerb.FocusMode, ""), CommandPipe.SendTime));
        await Task.Delay(TimeSpan.FromMilliseconds(100));   // the second writes while the first is being served
        var second = Task.Run(() => CommandPipe.Send(name, new RemoteCommand(RemoteVerb.ToggleThumbnails, ""), CommandPipe.SendTime));

        Assert.Equal(RemoteOutcome.Done, await first.WaitAsync(Plenty));
        Assert.Equal(RemoteOutcome.Done, await second.WaitAsync(Plenty));
        Assert.Equal(2, Volatile.Read(ref ran));
    }

    /// <summary>IDEAS P130 (a): the server answers a command as soon as that command has returned, never after the next queued
    /// one. The second sender's command is still running when the first one's answer must already be on the pipe.</summary>
    [Fact]
    public async Task AStartedCommandsAnswer_DoesNotWaitForTheCommandQueuedBehindIt()
    {
        var name = UniqueName();
        var firstRunning = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondRunning = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseSecond = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var (user, owner) = CommandPipe.CurrentAccount();
        using var server = new CommandServer(name, CommandPipe.Security(user, owner),
            async command =>
            {
                var (running, release) = command.Verb == RemoteVerb.FocusMode ? (firstRunning, releaseFirst) : (secondRunning, releaseSecond);
                running.TrySetResult();
                await release.Task;
                return RemoteOutcome.Done;
            },
            _ => { }) { Access = Open };
        server.Start();

        var first = Task.Run(() => CommandPipe.Send(name, new RemoteCommand(RemoteVerb.FocusMode, ""), Plenty));
        await firstRunning.Task.WaitAsync(Plenty);
        var second = Task.Run(() => CommandPipe.Send(name, new RemoteCommand(RemoteVerb.ToggleThumbnails, ""), Plenty));

        releaseFirst.SetResult();
        Assert.Equal(RemoteOutcome.Done, await first.WaitAsync(Plenty));       // a TimeoutException here: the answer waited for the second command
        await secondRunning.Task.WaitAsync(Plenty);                              // the queued command still gets its own turn
        releaseSecond.SetResult();
        Assert.Equal(RemoteOutcome.Done, await second.WaitAsync(Plenty));
    }

    /// <summary>Review Focus 1.</summary>
    [Fact]
    public void AnythingElse_IsRefused_AndTheServerGoesOn()
    {
        using var served = new Served();
        Assert.Equal(new byte[] { 1 }, Raw(served.Name, new byte[] { 0 }));                              // an empty message
        Assert.Equal(new byte[] { 1 }, Raw(served.Name, Frame(new byte[] { 0x66, 0x0A, 0xFF, 0xFE })));   // not UTF-8
        Assert.Equal(new byte[] { 1 }, Raw(served.Name, Frame("quit\n")));
        Assert.Equal(new byte[] { 1 }, Raw(served.Name, Frame("focus\n")));
        Assert.Equal(new byte[] { 1 }, Raw(served.Name, Frame("toggle-thumbnails\nnow")));
        Assert.Empty(served.Got);
        Assert.Equal(RemoteOutcome.Done, CommandPipe.Send(served.Name, new RemoteCommand(RemoteVerb.ToggleThumbnails, ""), Plenty));
        Assert.Single(served.Got);
        Assert.Empty(served.Failed);
    }

    /// <summary>Review Focus 1: a client that promises 200 bytes and sends 3 is let go after the read time.</summary>
    [Fact]
    public void AClientThatSaysNothing_IsLetGo_AfterTheReadTime()
    {
        using var served = new Served(readTime: TimeSpan.FromMilliseconds(300));
        Assert.Empty(Raw(served.Name, new byte[] { 200, 1, 2, 3 }));
        Assert.Equal(RemoteOutcome.Done, CommandPipe.Send(served.Name, new RemoteCommand(RemoteVerb.FocusMode, ""), Plenty));
        Assert.Single(served.Got);
    }

    /// <summary>Review Focus 1: a client that sends a command and never reads the answer is let go after the read time,
    /// and the next client is served.</summary>
    [Fact]
    public void AClientThatNeverReads_IsLetGo_AndTheNextIsServed()
    {
        using var served = new Served();
        using var deaf = Client(served.Name);
        deaf.Write(Frame(new RemoteCommand(RemoteVerb.FocusMode, "").ToMessage()));
        deaf.Flush();
        Assert.Equal(RemoteOutcome.Done, CommandPipe.Send(served.Name, new RemoteCommand(RemoteVerb.ToggleThumbnails, ""), Plenty));
        Assert.Equal(2, served.Got.Count);
        Assert.Empty(served.Failed);
    }

    /// <summary>Plan 22 final review: a client that asks a query with a large answer and never reads it is let go after the
    /// read time (the payload write is bounded like the one-byte reply), and the next client is served.</summary>
    [Fact]
    public void AClientThatAsksAQueryAndNeverReads_IsLetGo_AndTheNextIsServed()
    {
        var big = Enumerable.Range(0, 100).Select(i => "Fixture " + new string('a', 40) + i).ToArray();
        using var served = new Served(readTime: TimeSpan.FromMilliseconds(300), query: _ => new QueryReply(RemoteOutcome.Done, big));
        using var deaf = Client(served.Name);
        deaf.Write(Frame(new RemoteCommand(RemoteVerb.ListCharacters, "").ToMessage()));
        deaf.Flush();
        Assert.Equal(RemoteOutcome.Done, CommandPipe.Send(served.Name, new RemoteCommand(RemoteVerb.ToggleThumbnails, ""), Plenty));
        Assert.Single(served.Got);
        Assert.Empty(served.Failed);
    }

    /// <summary>A command built past the allow-list's checks is never sent: not cut short to the length byte, not thrown.</summary>
    [Fact]
    public void ACommandOffTheList_IsNeverSent()
    {
        using var served = new Served();
        Assert.Equal(RemoteOutcome.Refused, CommandPipe.Send(served.Name, new RemoteCommand(RemoteVerb.Focus, new string('a', 300)), Plenty));
        Assert.Equal(RemoteOutcome.Refused, CommandPipe.Send(served.Name, new RemoteCommand(RemoteVerb.Focus, "Fixture" + (char)0xD800), Plenty));
        Assert.Equal(RemoteOutcome.Refused, CommandPipe.Send(served.Name, new RemoteCommand(RemoteVerb.Focus, " Fixture Alpha"), Plenty));
        Assert.Equal(RemoteOutcome.Refused, CommandPipe.Send(served.Name, new RemoteCommand((RemoteVerb)99, ""), Plenty));   // no such verb
        Assert.Empty(served.Got);
    }

    /// <summary>Review Focus 1: a pipe of that name made first by someone else is never joined (its maker's door would
    /// govern it). Made here by this account in this process, the closest a test can come to another account's.</summary>
    [Fact]
    public async Task ANameAlreadyTaken_IsNeverJoined_AndTheFailureCarriesNoName()
    {
        var name = UniqueName();
        using var taken = new NamedPipeServerStream(name, PipeDirection.InOut, CommandServer.Instances, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var failed = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
        var got = new List<RemoteCommand>();
        var (user, owner) = CommandPipe.CurrentAccount();
        using (var server = new CommandServer(name, CommandPipe.Security(user, owner),
                   command => { lock (got) got.Add(command); return Task.FromResult(RemoteOutcome.Done); },
                   ex => failed.TrySetResult(ex)))
        {
            server.Start();
            var failure = await failed.Task.WaitAsync(Plenty);   // a TimeoutException: the server joined a pipe it did not make
            Assert.DoesNotContain(name, failure.ToString(), StringComparison.OrdinalIgnoreCase);
            Assert.True(server.Failed, "a server that gave up says so, so that App can try again");
            Assert.Equal(RemoteOutcome.NotReachable,
                CommandPipe.Send(name, new RemoteCommand(RemoteVerb.FocusMode, ""), TimeSpan.FromSeconds(1)));   // only the taker's door, which never answers
        }
        Assert.Empty(got);
    }

    /// <summary>What reaches failed never carries the pipe's name (it holds the account's SID), whatever the exception
    /// says; and the server goes on.</summary>
    [Fact]
    public void AFailure_NeverCarriesThePipesName()
    {
        var name = UniqueName();
        var failed = new List<Exception>();
        var (user, owner) = CommandPipe.CurrentAccount();
        using var server = new CommandServer(name, CommandPipe.Security(user, owner),
            command => command.Verb == RemoteVerb.FocusMode ? throw new InvalidOperationException("pipe " + name) : Task.FromResult(RemoteOutcome.Done),
            ex => { lock (failed) failed.Add(ex); }) { Access = Open };
        server.Start();
        Assert.Equal(RemoteOutcome.NotReachable, CommandPipe.Send(name, new RemoteCommand(RemoteVerb.FocusMode, ""), Plenty));
        lock (failed)
        {
            Assert.Single(failed);
            Assert.DoesNotContain(name, failed[0].ToString(), StringComparison.OrdinalIgnoreCase);
        }
        Assert.Equal(RemoteOutcome.Done, CommandPipe.Send(name, new RemoteCommand(RemoteVerb.ToggleThumbnails, ""), Plenty));
        Assert.False(server.Failed, "one command that threw is no reason to drop a server that goes on");
    }

    /// <summary>Review Focus 1: the door the running server made, read back from the live pipe. No SID is printed.</summary>
    [Fact]
    public void TheLivePipe_HasThatDoor()
    {
        using var served = new Served();
        using var pipe = Client(served.Name);
        var live = pipe.GetAccessControl();
        var (user, owner) = CommandPipe.CurrentAccount();
        var network = new SecurityIdentifier(WellKnownSidType.NetworkSid, null);
        var open = new[] { WellKnownSidType.WorldSid, WellKnownSidType.AnonymousSid, WellKnownSidType.AuthenticatedUserSid }
            .Select(t => new SecurityIdentifier(t, null)).ToList();
        var rules = live.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<PipeAccessRule>().ToList();

        Assert.True(owner.Equals(live.GetOwner(typeof(SecurityIdentifier))), "the live pipe's owner is not the token's default owner");
        Assert.True(live.AreAccessRulesProtected);
        Assert.Equal(2, rules.Count);                                                   // the owner's allow and the network's deny, elevated or not
        // Boolean asserts only: a collection assert prints each rule, and a rule prints its SID.
        Assert.True(rules.Exists(r => r.AccessControlType == AccessControlType.Allow && r.IdentityReference.Equals(owner)), "no door for this token's owner");
        Assert.Equal(owner.Equals(user), rules.Exists(r => r.AccessControlType == AccessControlType.Allow && r.IdentityReference.Equals(user)));   // elevated: the account's own (medium) token has no door
        Assert.True(rules.Exists(r => r.AccessControlType == AccessControlType.Deny && r.IdentityReference.Equals(network)), "the network is not denied");
        Assert.True(rules.TrueForAll(r => r.AccessControlType != AccessControlType.Allow || r.IdentityReference.Equals(owner)),
            "a door for someone else");
        Assert.False(rules.Exists(r => open.Any(o => r.IdentityReference.Equals(o))), "a door for everyone, anonymous or any signed-in account");
    }

    [Fact]
    public void NoServer_IsNotReachable()
    {
        Assert.Equal(RemoteOutcome.NotReachable,
            CommandPipe.Send(UniqueName(), new RemoteCommand(RemoteVerb.FocusMode, ""), TimeSpan.FromMilliseconds(300)));
    }

    /// <summary>Review Focus 1: the door is this account's only, and never the network's. Built from fixed SIDs: no real
    /// account is read here.</summary>
    [Fact]
    public void TheDoor_IsThisAccountsOnly_AndNeverTheNetworks()
    {
        var user = new SecurityIdentifier("S-1-5-21-1000000001-1000000002-1000000003-1001");
        var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        var network = new SecurityIdentifier(WellKnownSidType.NetworkSid, null);
        static List<PipeAccessRule> Rules(PipeSecurity s) =>
            s.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<PipeAccessRule>().ToList();

        var plain = CommandPipe.Security(user, user);
        Assert.Equal(user, plain.GetOwner(typeof(SecurityIdentifier)));
        Assert.True(plain.AreAccessRulesProtected);
        var rules = Rules(plain);
        Assert.Equal(2, rules.Count);
        Assert.True(rules.Exists(r => r.AccessControlType == AccessControlType.Allow && r.IdentityReference.Equals(user)), "no door for the account");
        Assert.True(rules.Exists(r => r.AccessControlType == AccessControlType.Deny && r.IdentityReference.Equals(network)), "the network is not denied");

        var elevated = CommandPipe.Security(user, admins);                                   // an elevated token's default owner
        Assert.Equal(admins, elevated.GetOwner(typeof(SecurityIdentifier)));
        var elevatedRules = Rules(elevated);
        Assert.Equal(2, elevatedRules.Count);                                                // the owner's allow and the network's deny
        Assert.True(elevatedRules.Exists(r => r.AccessControlType == AccessControlType.Allow && r.IdentityReference.Equals(admins)), "no door for the owner");
        Assert.False(elevatedRules.Exists(r => r.IdentityReference.Equals(user)), "a non-elevated token of the same account would get in");
        Assert.True(elevatedRules.Exists(r => r.AccessControlType == AccessControlType.Deny && r.IdentityReference.Equals(network)), "the network is not denied");
    }

    [Fact]
    public void TheName_IsPerAccountAndSession()
    {
        Assert.Equal("EveMultiPreview.Commands.2.S-1-5-21-1-2-3-1001", CommandPipe.Name("S-1-5-21-1-2-3-1001", 2));
#pragma warning disable xUnit2009 // Assert.StartsWith would print the name when it fails, and the name holds the SID
        Assert.True(CommandPipe.CurrentName().StartsWith("EveMultiPreview.Commands.", StringComparison.Ordinal));   // never printed: it holds the SID
#pragma warning restore xUnit2009
        Assert.Equal(TimeSpan.FromSeconds(2), CommandServer.ReadTime);
    }

    /// <summary>Review Focus 5.</summary>
    [Fact]
    public void TheDoor_HasNoAccountRule_UnlessAskedAndElevated()
    {
        var user = new SecurityIdentifier(WellKnownSidType.WorldSid, null);                      // stand-ins: the rules, not the account, are under test
        var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        Assert.True(AllowsAccount(CommandPipe.Security(user, user), user));                      // not elevated: owner == user, one rule
        Assert.Single(CommandPipe.Security(user, user).GetAccessRules(true, false, typeof(SecurityIdentifier)).Cast<PipeAccessRule>()
            .Where(r => r.AccessControlType == AccessControlType.Allow));
        Assert.Single(CommandPipe.Security(user, user, alsoUser: true).GetAccessRules(true, false, typeof(SecurityIdentifier)).Cast<PipeAccessRule>()
            .Where(r => r.AccessControlType == AccessControlType.Allow));                         // asked, but not elevated: still one rule
        var elevatedPlain = CommandPipe.Security(user, admins);
        Assert.False(AllowsAccount(elevatedPlain, user));                                         // elevated, not asked: the account is out (Plan 14)
        Assert.True(AllowsAccount(elevatedPlain, admins));
        var elevatedAsked = CommandPipe.Security(user, admins, alsoUser: true);
        Assert.True(AllowsAccount(elevatedAsked, user));                                          // elevated and asked: the account is in too
        Assert.True(AllowsAccount(elevatedAsked, admins));
        // ...but with read/write only: it may send a command, never change the door, take it over or make an instance of it
        var accountRule = elevatedAsked.GetAccessRules(true, false, typeof(SecurityIdentifier)).Cast<PipeAccessRule>()
            .Single(r => r.AccessControlType == AccessControlType.Allow && r.IdentityReference == user);
        foreach (var never in new[] { PipeAccessRights.ChangePermissions, PipeAccessRights.TakeOwnership, PipeAccessRights.CreateNewInstance })
            Assert.True((accountRule.PipeAccessRights & never) == 0, never.ToString());
        Assert.True((accountRule.PipeAccessRights & PipeAccessRights.ReadWrite) == PipeAccessRights.ReadWrite);
        var ownerRule = elevatedAsked.GetAccessRules(true, false, typeof(SecurityIdentifier)).Cast<PipeAccessRule>()
            .Single(r => r.AccessControlType == AccessControlType.Allow && r.IdentityReference == admins);
        Assert.Equal(PipeAccessRights.FullControl, ownerRule.PipeAccessRights);                    // the owner's rule is untouched
    }

    [Fact]
    public void TheNetworkIsStillDenied_WhateverTheSwitchSays()
    {
        var user = new SecurityIdentifier(WellKnownSidType.WorldSid, null);
        var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        var network = new SecurityIdentifier(WellKnownSidType.NetworkSid, null);
        foreach (var security in new[] { CommandPipe.Security(user, user), CommandPipe.Security(user, admins), CommandPipe.Security(user, admins, alsoUser: true) })
        {
            var rules = security.GetAccessRules(true, false, typeof(SecurityIdentifier)).Cast<PipeAccessRule>().ToList();
            Assert.Contains(rules, r => r.AccessControlType == AccessControlType.Deny && r.IdentityReference == network);
            Assert.True(security.AreAccessRulesProtected);                                        // nothing inherited
            Assert.DoesNotContain(rules, r => r.AccessControlType == AccessControlType.Allow && r.IdentityReference == network);
        }
    }

    [Fact]
    public void ASenderOnlyTrustsThisAccountsOwnProcess()
    {
        Assert.False(CommandPipe.IsThisAccountsElevatedProcess(0));                               // no such process
        Assert.False(CommandPipe.IsThisAccountsElevatedProcess(uint.MaxValue - 3));
        Assert.False(CommandPipe.IsThisAccountsElevatedProcess(4));                               // the System process: another account, and not readable
        // this process: the account matches, so the answer is exactly "is this process elevated"
        Assert.Equal(CommandPipe.IsElevated(), CommandPipe.IsThisAccountsElevatedProcess((uint)System.Environment.ProcessId));
    }

    private static bool AllowsAccount(PipeSecurity security, SecurityIdentifier sid) =>
        security.GetAccessRules(true, false, typeof(SecurityIdentifier)).Cast<PipeAccessRule>()
            .Any(r => r.AccessControlType == AccessControlType.Allow && r.IdentityReference == sid);

    // ── IDEAS P130: the sender's deadline travels with the command ───────────────────────────────

    private static byte[] FrameWithTrailer(byte[] message, TimeSpan left, params byte[] after) =>
        Frame(message).Concat(CommandPipe.Trailer(left)).Concat(after).ToArray();

    /// <summary>Like <see cref="Raw"/>, for a frame whose last bytes the server never reads: the pipe has no buffer, so the write stays
    /// pending until the server lets go, and the answer is read meanwhile (as the real sender does).</summary>
    private static async Task<byte[]> Answered(string name, byte[] frame)
    {
        using var pipe = Client(name);
        using var limit = new CancellationTokenSource(Plenty);
        var write = pipe.WriteAsync(frame, limit.Token).AsTask();
        var reply = new byte[2];
        var answer = reply[..await pipe.ReadAsync(reply, limit.Token)];
        try { await write; } catch (IOException) { }
        return answer;
    }

    private static readonly byte[] Focus = new RemoteCommand(RemoteVerb.FocusMode, "").ToMessage();

    [Fact]
    public void Trailer_RoundTrips_AndCapsAt65535()
    {
        Assert.Equal(new byte[] { 0xD1, 0x04, 0xD2 }, CommandPipe.Trailer(TimeSpan.FromMilliseconds(1234)));   // big-endian
        Assert.Equal(TimeSpan.FromMilliseconds(1234), CommandPipe.ParseTrailer(CommandPipe.Trailer(TimeSpan.FromMilliseconds(1234))));
        Assert.Equal(TimeSpan.FromMilliseconds(65535), CommandPipe.ParseTrailer(CommandPipe.Trailer(TimeSpan.FromMilliseconds(65535))));
        Assert.Equal(TimeSpan.FromMilliseconds(65535), CommandPipe.ParseTrailer(CommandPipe.Trailer(TimeSpan.FromMilliseconds(65536))));
        Assert.Equal(TimeSpan.FromMilliseconds(65535), CommandPipe.ParseTrailer(CommandPipe.Trailer(TimeSpan.FromHours(3))));
        Assert.Equal(TimeSpan.Zero, CommandPipe.ParseTrailer(CommandPipe.Trailer(TimeSpan.FromSeconds(-5))));   // a clock already past
        Assert.Equal(TimeSpan.FromMilliseconds(1), CommandPipe.ParseTrailer(CommandPipe.Trailer(TimeSpan.FromMilliseconds(1.9))));   // rounded down
    }

    [Fact]
    public void ParseTrailer_RefusesWrongMarkerAndShortInput()
    {
        Assert.Null(CommandPipe.ParseTrailer(ReadOnlySpan<byte>.Empty));
        Assert.Null(CommandPipe.ParseTrailer(new byte[] { 0xD1 }));
        Assert.Null(CommandPipe.ParseTrailer(new byte[] { 0xD1, 0x10 }));
        Assert.Null(CommandPipe.ParseTrailer(new byte[] { 0xD1, 0x10, 0x00, 0x00 }));   // longer: not a trailer either
        Assert.Null(CommandPipe.ParseTrailer(new byte[] { 0xD0, 0x10, 0x00 }));
        Assert.Null(CommandPipe.ParseTrailer(new byte[] { 0x00, 0x10, 0x00 }));
        Assert.NotNull(CommandPipe.ParseTrailer(new byte[] { 0xD1, 0x00, 0x00 }));
    }

    /// <summary>An older sender writes [length][message] and nothing else: the command runs, one byte comes back, whatever the
    /// server's clock says (a clock a long way on would end a command that has no deadline if "no trailer" meant "no time").</summary>
    [Fact]
    public void OldSender_NoTrailer_StillRuns()
    {
        long now = 0;
        using var served = new Served(elapsedMs: () => Volatile.Read(ref now));
        Volatile.Write(ref now, 10 * 60 * 1000);
        Assert.Equal(new byte[] { 0 }, Raw(served.Name, Frame(Focus)));
        Assert.Single(served.Got);
        Assert.Empty(served.Failed);
        Assert.Equal(new byte[] { 0 }, Raw(served.Name, Frame(Focus)));   // and the next one: the 50 ms wait is per command
        Assert.Equal(2, served.Got.Count);
    }

    [Fact]
    public void NewSender_PlentyOfTime_Runs()
    {
        using var served = new Served();
        Assert.Equal(new byte[] { 0 }, Raw(served.Name, FrameWithTrailer(Focus, TimeSpan.FromSeconds(10))));
        Assert.Equal(RemoteOutcome.Done, CommandPipe.Send(served.Name, new RemoteCommand(RemoteVerb.ToggleThumbnails, ""), Plenty));
        Assert.Equal(2, served.Got.Count);
    }

    /// <summary>The server's own clock is used: a trailer saying 6,000 ms, read 2,001 ms later, leaves 3,999 ms, under the 4,000
    /// (ReadTime + RunBudget) the command needs. The runner is never called; the answer is the reserved 3. One more millisecond
    /// of trailer runs it.</summary>
    [Fact]
    public void NewSender_TooLittleTimeLeft_IsNotRun_AndAnswers3()
    {
        int calls = 0;   // two reads of the clock per command with a trailer: when the serving starts, when the trailer is read
        using var served = new Served(elapsedMs: () => Interlocked.Increment(ref calls) % 2 == 1 ? 0 : 2001);
        Assert.Equal(CommandServer.ReadTime + CommandServer.RunBudget, TimeSpan.FromMilliseconds(4000));
        Assert.Equal(new byte[] { 3 }, Raw(served.Name, FrameWithTrailer(Focus, TimeSpan.FromMilliseconds(5999))));
        Assert.Equal(new byte[] { 3 }, Raw(served.Name, FrameWithTrailer(Focus, TimeSpan.FromMilliseconds(6000))));
        Assert.Empty(served.Got);
        Assert.Equal(new byte[] { 0 }, Raw(served.Name, FrameWithTrailer(Focus, TimeSpan.FromMilliseconds(6001))));
        Assert.Single(served.Got);
        Assert.Empty(served.Failed);
    }

    [Fact]
    public void NewSender_NoTimeAtAll_IsNotRun_ForACommandAndAQuery()
    {
        using var served = new Served(query: Answer);
        Assert.Equal(new byte[] { 3 }, Raw(served.Name, FrameWithTrailer(Focus, TimeSpan.Zero)));
        Assert.Equal(new byte[] { 3 }, Raw(served.Name, FrameWithTrailer(new RemoteCommand(RemoteVerb.ListCharacters, "").ToMessage(), TimeSpan.FromSeconds(1))));
        Assert.Empty(served.Got);
        Assert.Empty(served.Asked);
        Assert.Equal(RemoteOutcome.Done, CommandPipe.Send(served.Name, new RemoteCommand(RemoteVerb.FocusMode, ""), Plenty));   // the server goes on
    }

    /// <summary>Review Focus 4: the trailer is untrusted. Only exactly [0xD1][hi][lo] counts; bytes after it are never read as
    /// part of it (a short deadline followed by padding still ends the command), and a half or wrong trailer is no deadline at all.</summary>
    [Fact]
    public async Task Server_ReadsNoMoreThanTheTrailer()
    {
        using var served = new Served();
        var junk = new byte[] { 0xD1, 0xFF, 0xFF, 1, 2, 3, 4 };
        Assert.Equal(new byte[] { 3 }, await Answered(served.Name, FrameWithTrailer(Focus, TimeSpan.FromSeconds(1), junk)));    // the first three bytes decide
        Assert.Empty(served.Got);
        Assert.Equal(new byte[] { 0 }, await Answered(served.Name, FrameWithTrailer(Focus, TimeSpan.FromSeconds(10), junk)));   // the padding is not a second trailer
        Assert.Single(served.Got);
        Assert.Empty(served.Failed);
    }

    [Fact]
    public void AHalfOrWrongTrailer_IsNoDeadline_AndTheCommandRuns()
    {
        using var served = new Served();
        Assert.Equal(new byte[] { 0 }, Raw(served.Name, Frame(Focus).Concat(new byte[] { 0xD1 }).ToArray()));                 // marker alone: nothing follows in 50 ms
        Assert.Equal(new byte[] { 0 }, Raw(served.Name, Frame(Focus).Concat(new byte[] { 0xD1, 0x00 }).ToArray()));
        Assert.Equal(new byte[] { 0 }, Raw(served.Name, Frame(Focus).Concat(new byte[] { 0xAA, 0x00, 0x00 }).ToArray()));    // a wrong marker with a zero in it
        Assert.Equal(3, served.Got.Count);
        Assert.Empty(served.Failed);
    }

    /// <summary>A message the server cannot parse is refused, and the trailer behind it is read first on purpose: the pipe has no
    /// buffer, so the sender's write ends only once every byte of it was read.</summary>
    [Fact]
    public void ARefusedMessage_IsStillRefused_WithOrWithoutATrailer()
    {
        using var served = new Served();
        Assert.Equal(new byte[] { 1 }, Raw(served.Name, FrameWithTrailer(Encoding.UTF8.GetBytes("not-a-command"), TimeSpan.FromSeconds(10))));
        Assert.Equal(new byte[] { 1 }, Raw(served.Name, Frame("not-a-command")));
        Assert.Empty(served.Got);
    }

    /// <summary>A reader like the old server's (exactly the length byte's count of bytes, then the answer, then one byte as the
    /// hang-up, then the instance goes) sees the sender's command whole, answers it, and the new sender still reads that answer.</summary>
    [Fact]
    public async Task OldServerShapedFrame_WithTrailer_StillParses()
    {
        var command = new RemoteCommand(RemoteVerb.Focus, "Fixture Alpha");
        using var old = new Canned(new byte[] { 0 });
        Assert.Equal(RemoteOutcome.Done, CommandPipe.Send(old.Name, command, Plenty));
        await old.Finished.WaitAsync(Plenty);
        Assert.Equal(command.ToMessage(), old.Message);
        Assert.Equal(command, RemoteCommand.FromMessage(old.Message!));
    }

    /// <summary>Review fix 1: an old-shaped server that never reads the trailer and answers a query with Done and its payload in
    /// ONE write. The client must read the payload while its own write is still pending; waiting for the write first deadlocks
    /// both ends until the clock fires (NotReachable).</summary>
    [Fact]
    public async Task AQuery_ToAServerThatNeverReadsTheTrailer_ReturnsItsLines()
    {
        using var canned = new Canned(new byte[] { 0, 0, 9 }.Concat(Encoding.UTF8.GetBytes("Alpha\nBr\n")).ToArray());
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var reply = await CommandPipe.QueryAsync(canned.Name, new RemoteCommand(RemoteVerb.ListCharacters, ""), Plenty);
        Assert.Equal(RemoteOutcome.Done, reply.Outcome);
        Assert.Equal(new[] { "Alpha", "Br" }, reply.Lines);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(3), $"took {clock.Elapsed}: the reply waited for the write");
    }

    /// <summary>The sender's trailer is its own clock at the write: a bit under the limit it was given, not the limit, not zero.</summary>
    [Fact]
    public async Task TheSender_AppendsItsTimeLeft_AtTheWrite()
    {
        using var canned = new Canned(new byte[] { 0 }, readTrailer: true);
        Assert.Equal(RemoteOutcome.Done, CommandPipe.Send(canned.Name, new RemoteCommand(RemoteVerb.FocusMode, ""), TimeSpan.FromSeconds(30)));
        await canned.Finished.WaitAsync(Plenty);
        var left = CommandPipe.ParseTrailer(canned.Trailer!);
        Assert.NotNull(left);
        Assert.InRange(left!.Value.TotalMilliseconds, 27000, 29999);   // 30 s minus the connect and the write
    }
}
