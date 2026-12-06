using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.Threading.Tasks;
using EveMultiPreview.Sender;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS P128: the thin sender, inside this test process against a pipe of its own (EveMultiPreview.Test.&lt;guid&gt;),
/// never the app's. The exit codes are the full exe's second start; what the sender cannot finish goes to the full exe
/// (here a counter), and a command that was written to the pipe never does.</summary>
public class ThinSenderTests
{
    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(600);
    private static string UniqueName() => "EveMultiPreview.Test." + Guid.NewGuid().ToString("N");

    private sealed class Counter { public int Started; public int Start() { Started++; return 42; } }

    private static CommandServer Serve(string name, Func<RemoteCommand, RemoteOutcome> run, List<RemoteCommand> got)
    {
        var (user, owner) = CommandPipe.CurrentAccount();
        var server = new CommandServer(name, CommandPipe.Security(user, owner),
            command => { lock (got) got.Add(command); return Task.FromResult(run(command)); }, _ => { })
        { Access = new PipeAccess(true, false, false) };   // Plan 39: commands on, the sender identified by its real token
        server.Start();
        return server;
    }

    /// <summary>Plan 39 fix round 1 (on purpose: Refused used to end the sender with 1): a command the running MultiPreview
    /// refused never ran, so it is handed to the full exe, which asks hello and says that commands are off. Here the server's own
    /// gate refuses it (commands off): the command part is never reached, and the full exe's exit code is the sender's.</summary>
    [Fact]
    public void ARefusedCommand_IsHandedToTheFullExe_AndNothingRan()
    {
        var name = UniqueName();
        var got = new List<RemoteCommand>();
        var (user, owner) = CommandPipe.CurrentAccount();
        using var server = new CommandServer(name, CommandPipe.Security(user, owner),
            command => { lock (got) got.Add(command); return Task.FromResult(RemoteOutcome.Done); }, _ => { });   // Access: Closed
        server.Start();
        var full = new Counter();
        Assert.Equal(42, SenderApp.Run(new[] { "--focus", "Fixture Alpha" }, name, full.Start, TimeSpan.FromSeconds(10)));
        Assert.Equal(1, full.Started);
        Assert.Empty(got);
    }

    [Theory]
    [InlineData(RemoteOutcome.Done)]
    [InlineData(RemoteOutcome.Refused)]
    [InlineData(RemoteOutcome.NotFound)]
    public void ACommand_ReachesTheServer_AndTheAnswerIsTheExitCode(RemoteOutcome answer)
    {
        var name = UniqueName();
        var got = new List<RemoteCommand>();
        using var server = Serve(name, _ => answer, got);
        var full = new Counter();
        int exit = SenderApp.Run(new[] { "--focus", "Fixture Alpha" }, name, full.Start, TimeSpan.FromSeconds(10));
        // Plan 39 fix round 1 (on purpose): Refused (nothing ran) goes on to the full exe, whose exit code is then the sender's
        bool handedOn = answer == RemoteOutcome.Refused;
        Assert.Equal(handedOn ? 42 : (int)answer, exit);
        Assert.Equal(handedOn ? 1 : 0, full.Started);
        Assert.Equal(new RemoteCommand(RemoteVerb.Focus, "Fixture Alpha"), Assert.Single(got));
    }

    [Fact]
    public void EverySwitchOfTheFullExe_IsOneTheSenderSends()
    {
        var name = UniqueName();
        var got = new List<RemoteCommand>();
        using var server = Serve(name, _ => RemoteOutcome.Done, got);
        var sent = new List<RemoteCommand>();
        foreach (RemoteVerb verb in Enum.GetValues<RemoteVerb>())
        {
            var switchText = RemoteCommand.SwitchOf(verb);
            if (switchText.Length == 0) continue;   // a query: pipe-only
            var args = RemoteCommand.TakesName(verb) ? new[] { switchText, "Fixture Alpha" } : new[] { switchText };
            Assert.Equal(0, SenderApp.Run(args, name, () => 42, TimeSpan.FromSeconds(10)));
            sent.Add(RemoteCommand.FromArgs(args)!);
        }
        Assert.Equal(sent, got);
        Assert.Equal(29, got.Count);   // 19 before Plan 38, then nine nameless verbs and mute-30
    }

    /// <summary>Plan 38: the sender lets a command take the front by the same rule as the full exe, not by the narrower
    /// "switches a client": an open verb (settings, fleet board, alert history) shows a window and needs the right to be in front.</summary>
    [Fact]
    public void TheSendersFrontRule_IsTakesTheFront()
    {
        var sender = SourceText.Code("Sender/SenderApp.cs");
        Assert.Contains("command.TakesTheFront", sender);
        Assert.DoesNotContain("SwitchesAClient", sender);
    }

    [Theory]
    [InlineData("--nope")]
    [InlineData("--focus")]                          // takes a name
    [InlineData("--cycle-all", "extra")]             // takes none
    [InlineData("--focus", "--profile")]             // a name that is another switch
    public void ACommandLineTheFullExeRefuses_IsRefusedHere_WithNoPipeAndNoFullExe(params string[] args)
    {
        var full = new Counter();
        Assert.Equal((int)RemoteOutcome.Refused, SenderApp.Run(args, UniqueName(), full.Start, Short));
        Assert.Equal(0, full.Started);
    }

    [Fact]
    public void NoArguments_AreTheFullExesBusinessAlone()
    {
        var full = new Counter();
        Assert.Equal(42, SenderApp.Run(Array.Empty<string>(), UniqueName(), full.Start, Short));
        Assert.Equal(1, full.Started);
    }

    [Fact]
    public void NoPipe_NothingWasWritten_SoTheFullExeGetsTheCommandAndItsExitCodeIsTheSenders()
    {
        var full = new Counter();
        Assert.Equal(42, SenderApp.Run(new[] { "--cycle-all" }, UniqueName(), full.Start, Short));
        Assert.Equal(1, full.Started);
    }

    /// <summary>The command may have run: a server that read it and hung up without an answer ends the sender with 3, and the
    /// full exe is never asked, or the command could run twice.</summary>
    [Fact]
    public async Task ACommandThatWasWritten_IsNeverHandedOnWhateverCameBack()
    {
        var name = UniqueName();
        var (user, owner) = CommandPipe.CurrentAccount();
        using var raw = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var served = Task.Run(async () =>
        {
            await raw.WaitForConnectionAsync();
            var length = new byte[1];
            await raw.ReadExactlyAsync(length);
            await raw.ReadExactlyAsync(new byte[length[0]]);
            raw.Disconnect();   // read, then no answer
        });
        var full = new Counter();
        int exit = SenderApp.Run(new[] { "--cycle-all" }, name, full.Start, TimeSpan.FromSeconds(5));
        await served;
        Assert.Equal((int)RemoteOutcome.NotReachable, exit);
        Assert.Equal(0, full.Started);
    }

    [Fact]
    public void TheFullExeIsFoundUnderEitherName_BesideTheSender()
    {
        Assert.Equal(new[] { "EVE MultiPreview.exe", "EVE.MultiPreview.exe" }, SenderApp.FullExeNames);
    }

    [Fact]
    public void TheFullExeIsFoundBesideTheSender_AndMissingMeansNothingTookTheCommand()
    {
        var folder = Path.Combine(Path.GetTempPath(), "EveMultiPreview.Test." + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try { Assert.Equal((int)RemoteOutcome.NotReachable, SenderApp.StartFull(folder, new[] { "--cycle-all" })); }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void TheButtonsCard_RunsTheExeItself()
    {
        // One exe (owner 2026-11-01): a sender left beside the exe is never picked up, so it cannot go stale under a button.
        var code = SourceText.Code("SettingsUi", "Pages", "CommandButtonsEditor.cs");
        Assert.Contains("this(ctx, () => Environment.ProcessPath,", code);
        Assert.DoesNotContain("Send.exe", SourceText.Code("Services", "CommandLines.cs"));
        const string Exe = @"C:\Games\EVE MultiPreview\EVE MultiPreview.exe";
        var command = new RemoteCommand(RemoteVerb.Focus, "Fixture Alpha");
        Assert.Equal("\"" + Exe + "\" --focus \"Fixture Alpha\"", CommandLines.Line(Exe, command));
    }

    /// <summary>The sender is the pipe code and the verb list of the full exe compiled in, not a copy of them; the full exe
    /// leaves the sender's sources out of its own compile.</summary>
    [Fact]
    public void TheSenderSharesTheFullExesSources_AndTheFullExeLeavesItsOut()
    {
        var sender = SourceText.Code("Sender/EveMultiPreviewSend.csproj");
        Assert.Contains(@"Include=""..\Services\RemoteCommand.cs""", sender);
        Assert.Contains(@"Include=""..\Services\CommandPipe.cs""", sender);
        // Plan 38: the pipe code judges a live-state reply with LiveState.IsLine, which names NameBarEntry and AlertAttention.Rank
        Assert.Contains(@"<Compile Include=""..\Services\LiveState.cs"" Link=""Shared\LiveState.cs"" />", sender);
        Assert.Contains(@"Include=""..\Services\NameBar.cs""", sender);
        Assert.Contains(@"Include=""..\Services\AlertAttention.cs""", sender);
        Assert.Contains("<PublishAot>true</PublishAot>", sender);
        Assert.Contains("<OutputType>WinExe</OutputType>", sender);   // no console window for a Stream Deck key to flash
        var app = SourceText.Code("EveMultiPreview.csproj");
        Assert.Contains(@"<Compile Remove=""Sender\**"" />", app);
        // Plan 38 final review: the plugin's folder (with node_modules) is excluded from the default globs, not only removed after them
        Assert.Contains(@"<DefaultItemExcludes>$(DefaultItemExcludes);StreamDeckPlugin\**</DefaultItemExcludes>", app);
        Assert.Contains(@"<Compile Remove=""StreamDeckPlugin\**"" />", app);
    }
}
