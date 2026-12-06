using System;
using Xunit;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS P57 (part): the log reader's thread raises the events, so a handler that waits for the window's
/// thread makes the reader wait: one stalled window and every log behind it stands still. The toast and the system
/// label are posted, not waited for. So is the alert's own sound (P57, Plan 26): only the overload the reader calls,
/// which says nothing back; the one the repeats use answers whether the sound played, and stays as it was.</summary>
public class LogReaderDoesNotWaitTests
{
    /// <summary>The text of the method whose signature starts with <paramref name="signature"/>: from its opening brace
    /// to the matching closing one (comment lines left out, so a comment that quotes the old call is no call).</summary>
    private static string BodyOf(string code, string signature)
    {
        int at = code.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(at >= 0, signature + " is not in the file");
        int open = code.IndexOf('{', at);
        int depth = 0;
        for (int i = open; i < code.Length; i++)
        {
            if (code[i] == '{') depth++;
            else if (code[i] == '}' && --depth == 0) return code[open..(i + 1)];
        }
        throw new InvalidOperationException(signature + " has no closing brace");
    }

    [Theory]
    [InlineData("Views/AlertHub.cs", "public void ShowToast(")]
    [InlineData("Services/ThumbnailManager.cs", "public void UpdateCharacterSystem(")]
    public void TheToastAndTheSystemLabel_DoNotBlockTheLogReader(string file, string signature)
    {
        var body = BodyOf(SourceText.Code(file.Split('/')), signature);
        Assert.Contains("BeginInvoke(", body);
        Assert.DoesNotContain("Dispatcher.Invoke(", body);        // the guard: the call that waits for the window
    }

    /// <summary>P57 follow-up: toasts paused between the post and the run must not show. Guard: without the check
    /// inside the posted lambda only the check before the post is left, and a pause in between lets the toast through.</summary>
    [Fact]
    public void AToast_ChecksThePauseAgain_WhenThePostedWorkRuns()
    {
        var body = BodyOf(SourceText.Code("Views", "AlertHub.cs"), "public void ShowToast(");
        int post = body.IndexOf("BeginInvoke(", StringComparison.Ordinal);
        Assert.True(post > 0 && body.IndexOf("_isSuspended", StringComparison.Ordinal) < post, "checked before the post");
        int again = body.IndexOf("_isSuspended", post, StringComparison.Ordinal);
        Assert.True(again > post && again < body.IndexOf("try", post, StringComparison.Ordinal), "checked again first thing in the posted lambda");
    }

    /// <summary>A posted lambda that throws reaches the app's unhandled-exception handler, where the reader's own
    /// bad-line record never saw it: each body records the failure itself, by type.</summary>
    [Theory]
    [InlineData("Views/AlertHub.cs", "public void ShowToast(")]
    [InlineData("Services/ThumbnailManager.cs", "public void UpdateCharacterSystem(")]
    public void ThePostedWork_RecordsAFailureItself_ByTypeNeverByMessage(string file, string signature)
    {
        var body = BodyOf(SourceText.Code(file.Split('/')), signature);
        Assert.Contains("catch (Exception", body);
        Assert.Contains("ErrorLog.Shared.Record(", body);
        Assert.DoesNotContain(".Message", body);                  // a message can quote a name another player chose
    }

    /// <summary>P57 (Plan 26): the void PlayAlertSound is what the log reader's thread calls for an alert. It posts the
    /// play to the window's thread and returns; the play itself (the six answers, the quiet-time check and stamp) is
    /// the same member as before, run there in the order the alerts were posted. A throw inside the posted lambda is
    /// recorded here, by type. Guard: with Dispatcher.Invoke the reader waited for the window at every sound.</summary>
    [Fact]
    public void TheAlertsOwnSound_IsPostedNotWaitedFor_AndRecordsAFailureByType()
    {
        var app = SourceText.Code("App.xaml.cs");
        // An expression-bodied member (a statement of its own, so the pins that slice App from here to the next
        // method's closing brace still reach the play): its text runs to the end of the posted lambda.
        int member = app.IndexOf("private void PlayAlertSound(string character, string alertType, string severity) =>", StringComparison.Ordinal);
        Assert.True(member > 0, "the void PlayAlertSound is an expression-bodied member");
        var body = app[member..(app.IndexOf("}));", member, StringComparison.Ordinal) + 4)];
        Assert.Contains("Dispatcher.BeginInvoke(", body);
        Assert.DoesNotContain("Dispatcher.Invoke(", body);
        Assert.Contains("PlayAlertSound(character, alertType, severity, repeat: 0, volume: null);", body);   // the same play, repeat 0
        Assert.Contains("catch (Exception ex)", body);
        Assert.Contains("ErrorLog.Shared.Record(", body);
        Assert.Contains("ex.GetType().Name", body);
        Assert.DoesNotContain(".Message", body);                                                          // a message can quote a name
        int record = body.IndexOf("ErrorLog.Shared.Record(", StringComparison.Ordinal);
        Assert.DoesNotContain("character", body[record..body.IndexOf(");", record, StringComparison.Ordinal)]);   // nobody's name in the record
        // The play's own wait for the window (it answers whether the sound started) is the repeats' path and stays.
        var play = BodyOf(app, "private SoundResult PlayAlertSound(string character, string alertType, string severity, int repeat, int? volume)");
        Assert.Equal(1, play.Split("Dispatcher.Invoke(").Length - 1);
    }

    /// <summary>P57 (Plan 26): a sound that was posted and reaches the window's thread after the exit began plays nothing
    /// and records nothing: the posted lambda's first line is the shutdown check, before the try. Guard: without it one
    /// sound (or one error-log line) could follow the quit.</summary>
    [Fact]
    public void ThePostedSound_DoesNothing_WhenTheExitHasBegun()
    {
        var app = SourceText.Code("App.xaml.cs");
        int member = app.IndexOf("private void PlayAlertSound(string character, string alertType, string severity) =>", StringComparison.Ordinal);
        Assert.True(member > 0, "the void PlayAlertSound is an expression-bodied member");
        var body = app[member..(app.IndexOf("}));", member, StringComparison.Ordinal) + 4)];
        int post = body.IndexOf("Dispatcher.BeginInvoke(", StringComparison.Ordinal);
        int guard = body.IndexOf("if (_isShuttingDown) return;", StringComparison.Ordinal);
        Assert.True(post > 0 && guard > post, "the shutdown check is inside the posted lambda");
        Assert.True(guard < body.IndexOf("PlayAlertSound(character, alertType, severity, repeat: 0", StringComparison.Ordinal), "and it comes before the play");
        Assert.True(guard < body.IndexOf("try", post, StringComparison.Ordinal), "and before the try");
    }

    /// <summary>P90 (Plan 26): App tells AlertDispatcher where a failed toast or sound is written: the error log, by the
    /// exception's type only.</summary>
    [Fact]
    public void AFailedToastOrSound_IsWrittenToTheErrorLog_ByTypeNeverByMessage()
    {
        var app = SourceText.Code("App.xaml.cs");
        int at = app.IndexOf("Failed = (way, ex) =>", StringComparison.Ordinal);
        Assert.True(at > 0, "AlertTargets.Failed is wired");
        var wired = app[at..app.IndexOf('\n', at)];
        Assert.Contains("ErrorLog.Shared.Record(", wired);
        Assert.Contains("ex.GetType().Name", wired);
        Assert.DoesNotContain(".Message", wired);
        Assert.Equal(1, app.Split("Failed = (way, ex) =>").Length - 1);
    }
}
