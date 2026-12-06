using System.Collections.Generic;
using System.Linq;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #22: which client ended, with what code and by whom, and ending a frozen one. Every process here is a
/// fake; no test opens or ends a real one.</summary>
public class ClientExitsTests
{
    private const string A = "Fixture Alpha", B = "Fixture Bravo";

    private sealed class FakeProcess : IClientProcess
    {
        public bool HasExited, Refuse, Disposed;
        public uint Code;
        public int Ends;
        public bool Exited(out uint exitCode) { exitCode = Code; return HasExited; }
        public bool End() { Ends++; if (Refuse) return false; HasExited = true; Code = 1; return true; }
        public void Dispose() => Disposed = true;
    }

    private sealed class Opener
    {
        public readonly Dictionary<int, FakeProcess> Of = new();
        public readonly List<int> Asked = new();
        public IClientProcess? Open(int pid) { Asked.Add(pid); return Of.TryGetValue(pid, out var p) ? p : null; }
        /// <summary>What Windows said for a pid it refused (5: access denied, a client run as administrator).</summary>
        public readonly Dictionary<int, int> ErrorOf = new();
        public IClientProcess? OpenWithError(int pid, out int error)
        {
            error = ErrorOf.TryGetValue(pid, out var e) ? e : 5;
            return Open(pid);
        }
    }

    private static (ClientExits Exits, Opener Opener, FakeProcess P10) Make()
    {
        var opener = new Opener();
        var p10 = new FakeProcess();
        opener.Of[10] = p10;
        return (new ClientExits(opener.Open), opener, p10);
    }

    [Fact]
    public void AClientThatEndsWithZero_IsNoSurprise_AndOneWithAnotherCode_Is()
    {
        var (exits, opener, p10) = Make();
        var p11 = opener.Of[11] = new FakeProcess();
        exits.Track(10, A);
        exits.Track(11, B);
        Assert.Empty(exits.Look());
        p10.HasExited = true;                                                     // the player quit
        p11.HasExited = true; p11.Code = 0xC0000005;                              // a crash
        var ended = exits.Look().OrderBy(e => e.Pid).ToList();
        Assert.Equal(new[] { new ClientExit(10, A, 0, false), new ClientExit(11, B, 0xC0000005, false) }, ended);
        Assert.Equal(new[] { false, true }, ended.Select(e => e.Unexpected));
        Assert.Equal("0xC0000005", ClientExits.CodeText(0xC0000005));
    }

    [Fact]
    public void ACloseByMultiPreview_IsNeverUnexpected()
    {
        var (exits, _, p10) = Make();
        exits.Track(10, A);
        exits.EndedByMultiPreview(10);
        p10.HasExited = true; p10.Code = 1;                                       // Process.Kill ends with 1
        Assert.False(Assert.Single(exits.Look()).Unexpected);
    }

    /// <summary>Task 5 review: Close client told ClientExits it ends the client, then Windows refused the end (EVE run as
    /// administrator). The undo makes a later crash of that client a surprise again.</summary>
    [Fact]
    public void ACloseThatWindowsRefused_IsUndone_SoALaterCrashIsUnexpected()
    {
        var (exits, _, p10) = Make();
        exits.Track(10, A);
        exits.EndedByMultiPreview(10);
        exits.NotEndedByMultiPreview(10);                                        // Process.Kill threw
        exits.NotEndedByMultiPreview(99);                                        // not held: nothing to undo
        p10.HasExited = true; p10.Code = 0xC0000005;
        Assert.True(Assert.Single(exits.Look()).Unexpected);
    }

    [Fact]
    public void EachProcess_IsOpenedOnce_AndOneThatCantBeOpened_IsNotHeld()
    {
        var (exits, opener, _) = Make();
        exits.Track(10, A);
        exits.Track(10, A);
        exits.Track(12, B);                                                       // run as administrator: Windows says no
        exits.Track(12, B);
        Assert.Equal(new[] { 10, 12, 12 }, opener.Asked);
        Assert.Equal(1, exits.Held);
        exits.Track(0, A);
        Assert.Equal(3, opener.Asked.Count);                                      // no process: nothing asked
    }

    [Fact]
    public void TheCharacterKept_IsTheLastNameTheClientHad()
    {
        var (exits, _, p10) = Make();
        exits.Track(10, A);
        exits.Track(10, "");                                                      // back at the login screen
        p10.HasExited = true; p10.Code = 3;
        Assert.Equal(A, Assert.Single(exits.Look()).Character);
    }

    [Fact]
    public void AfterItsEnd_TheHandleIsLetGo_AndForgetLetsGoOfAll()
    {
        var (exits, opener, p10) = Make();
        var p11 = opener.Of[11] = new FakeProcess();
        exits.Track(10, A);
        exits.Track(11, B);
        p10.HasExited = true;
        exits.Look();
        Assert.True(p10.Disposed);
        Assert.Equal(1, exits.Held);
        exits.Forget();
        Assert.True(p11.Disposed);
        Assert.Equal(0, exits.Held);
        Assert.Empty(exits.Look());
    }

    [Fact]
    public void End_EndsOnlyThatProcess_AndOnlyWhileItIsStillThatFrozenClient()
    {
        var (exits, opener, p10) = Make();
        exits.Track(10, A);
        Assert.Equal(EndResult.NoLongerFrozen, exits.End(10, () => false));       // it answered again, or the window is another's
        Assert.Equal(0, p10.Ends);
        Assert.Equal(EndResult.Ended, exits.End(10, () => true));
        Assert.Equal(1, p10.Ends);
        Assert.False(Assert.Single(exits.Look()).Unexpected);                    // MultiPreview ended it: no alert

        var p11 = opener.Of[11] = new FakeProcess { Refuse = true };
        exits.Track(11, B);
        Assert.Equal(EndResult.Refused, exits.End(11, () => true));
        p11.HasExited = true; p11.Code = 7;
        Assert.True(Assert.Single(exits.Look()).Unexpected);                     // a refused end marks nothing

        var p12 = opener.Of[12] = new FakeProcess { HasExited = true };
        Assert.Equal(EndResult.Gone, exits.End(12, () => true));
        Assert.True(p12.Disposed);                                               // opened for this end only, and let go
        Assert.Equal(0, p12.Ends);
        Assert.Equal(EndResult.Refused, exits.End(99, () => true));               // can't be opened
    }

    [Fact]
    public void WithClosing_AddsTheClosingCharacter_Once()
    {
        Assert.Equal(new[] { A }, ClientExits.WithClosing(new[] { A }, null));
        Assert.Equal(new[] { A }, ClientExits.WithClosing(new[] { A }, A.ToLowerInvariant()));
        Assert.Equal(new[] { A, B }, ClientExits.WithClosing(new[] { A }, B));
    }

    // ---- IDEAS P117: a client MultiPreview cannot watch is said once ----

    private static (ClientExits Exits, Opener Opener, List<(int Pid, int Error)> Told) MakeTelling()
    {
        var opener = new Opener();
        var told = new List<(int Pid, int Error)>();
        return (new ClientExits(opener.OpenWithError, (pid, error) => told.Add((pid, error))), opener, told);
    }

    [Fact]
    public void AClientThatCantBeOpened_IsToldOnce_WithItsPidAndWindowsError_HoweverOftenItIsLookedAt()
    {
        var (exits, opener, told) = MakeTelling();
        opener.ErrorOf[12] = 5;
        for (int i = 0; i < 4; i++) exits.Track(12, A);                           // the probe asks again at every look
        Assert.Equal(new[] { (12, 5) }, told);
        Assert.Equal(new[] { 12, 12, 12, 12 }, opener.Asked);                     // still asked each look
        Assert.Equal(0, exits.Held);
    }

    [Fact]
    public void ANewProcessId_IsToldAgain_AndEachCarriesItsOwnError()
    {
        var (exits, opener, told) = MakeTelling();
        opener.ErrorOf[12] = 5; opener.ErrorOf[13] = 87;
        exits.Track(12, A); exits.Track(13, B); exits.Track(12, A); exits.Track(13, B);
        Assert.Equal(new[] { (12, 5), (13, 87) }, told);
    }

    /// <summary>The probe tracks every client on each cycle and then looks, so a pid not tracked between two looks has left
    /// the list: a later process that reuses the number and cannot be opened either is told as a new one.</summary>
    [Fact]
    public void AProcessIdThatLeftTheList_AndComesBackUnopenable_IsToldAgain()
    {
        var (exits, opener, told) = MakeTelling();
        opener.ErrorOf[12] = 5;
        exits.Track(12, A); exits.Look();                                         // cycle 1: told
        exits.Track(12, A); exits.Look();                                         // cycle 2: still on the list, not told again
        Assert.Single(told);
        exits.Look();                                                             // cycle 3: 12 is gone from the list
        exits.Track(12, B);                                                       // cycle 4: another process has the number
        Assert.Equal(new[] { (12, 5), (12, 5) }, told);
        exits.Track(12, B);
        Assert.Equal(2, told.Count);                                              // and that one is told once too
    }

    [Fact]
    public void AProcessIdThatStaysOnTheList_IsNotForgotten_BecauseAnotherLeft()
    {
        var (exits, opener, told) = MakeTelling();
        exits.Track(12, A); exits.Track(13, B); exits.Look();
        exits.Track(12, A); exits.Look();                                         // 13 left, 12 stayed
        exits.Track(12, A); exits.Track(13, B);
        Assert.Equal(new[] { (12, 5), (13, 5), (13, 5) }, told);
    }

    [Fact]
    public void AClientThatOpensLater_IsHeldAsAnyOther_AndNotToldAgain()
    {
        var (exits, opener, told) = MakeTelling();
        exits.Track(10, A);                                                       // refused: the fake has no such process yet
        Assert.Single(told);
        var p10 = opener.Of[10] = new FakeProcess();                              // Windows lets it open now
        exits.Track(10, A);
        Assert.Equal(1, exits.Held);
        p10.HasExited = true; p10.Code = 0xC0000005;
        Assert.True(Assert.Single(exits.Look()).Unexpected);                      // watched from here on
        Assert.Single(told);
    }

    [Fact]
    public void APidThatWasRefused_ThenHeld_ThenEnded_AndIsRefusedAgain_IsToldAgain()
    {
        var (exits, opener, told) = MakeTelling();
        exits.Track(10, A);                                                       // refused: told once
        var p10 = opener.Of[10] = new FakeProcess();
        exits.Track(10, A);                                                       // opens now: held, the refusal is taken back
        p10.HasExited = true;
        exits.Track(10, A);
        Assert.Single(exits.Look());                                              // its end is seen, the handle let go
        opener.Of.Remove(10);
        exits.Track(10, A);                                                       // the number again, refused again
        Assert.Equal(new[] { (10, 5), (10, 5) }, told);
    }

    [Fact]
    public void AClientThatOpens_OrIsHeld_IsNeverToldAbout()
    {
        var (exits, opener, told) = MakeTelling();
        opener.Of[10] = new FakeProcess();
        exits.Track(10, A);
        exits.Track(10, A);
        exits.Track(0, A);
        exits.Track(-3, A);
        Assert.Empty(told);
    }

    [Fact]
    public void EndingAClientThatCantBeOpened_IsRefused_AndToldAboutNothing()
    {
        var (exits, _, told) = MakeTelling();
        Assert.Equal(EndResult.Refused, exits.End(99, () => true));
        Assert.Empty(told);                                                       // the telling belongs to the look, not to an end
    }

    [Fact]
    public void ALogThatThrows_NeverStopsTheLook_AndNoTellerIsNeeded()
    {
        var opener = new Opener();
        var loud = new ClientExits(opener.OpenWithError, (_, _) => throw new InvalidOperationException("log full"));
        loud.Track(12, A);
        loud.Track(12, A);
        var quiet = new ClientExits(opener.OpenWithError);
        quiet.Track(12, A);
        Assert.Equal(0, loud.Held + quiet.Held);
    }

    [Fact]
    public void TheErrorLogSentence_HasThePidAndTheCode_AndNoNameOrPath()
    {
        var text = ClientExits.NotWatchableText(31337, 5);
        Assert.Contains("31337", text);
        Assert.Contains("5", text.Replace("31337", ""));
        Assert.DoesNotContain(A, text);
        Assert.DoesNotContain("\\", text);
        Assert.DoesNotContain(":", text);                                         // no drive letter, no path
        Assert.NotEqual(text, ClientExits.NotWatchableText(31338, 5));             // the pid is what tells two apart
    }

    [Fact]
    public void WindowsOpen_OfAProcessThatDoesNotExist_ReturnsNull_WithWindowsErrorCode()
    {
        // No real process is opened: this id belongs to nothing, so Windows says "invalid parameter" (87).
        var process = WindowsClientProcess.Open(0x7FFFFFF0, out int error);
        Assert.Null(process);
        Assert.NotEqual(0, error);
    }
}
