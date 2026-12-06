using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.Views;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS P129: <c>--mute "Name"</c> and <c>--unmute "Name"</c> are the thumbnail menu's whole-character alert mute,
/// asked for from a key. One method of ThumbnailManager (SetCharacterAlertMute) holds the mute; the menu's handler and the
/// command both end in it. No test shows a window on screen, plays a sound or touches the real pipe.</summary>
public class AlertMuteCommandTests
{
    private const string A = "Fixture Alpha";
    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly DateTime Start = new(2026, 11, 3, 12, 0, 0, DateTimeKind.Utc);

    /// <summary>A manager that is built and never started, with one thumbnail that is never shown (as in ClockSetBackTests),
    /// wired to the menu as App wires it, and a clock the test moves.</summary>
    private sealed class Rig : IDisposable
    {
        private readonly TestSettings _t = new();
        private readonly ThumbnailWindow _thumb = new();
        private readonly Delegate _menu;
        public ThumbnailManager Manager { get; }
        public DateTime UtcNow { get; set; } = Start;

        public Rig()
        {
            Manager = new ThumbnailManager(new WindowDiscoveryService(), _t.Service) { MuteClock = () => UtcNow };
            _thumb.Initialize(IntPtr.Zero, A, 200, 120, -10000, -10000);
            var pips = (ConcurrentDictionary<string, ThumbnailWindow>)typeof(ThumbnailManager).GetField("_secondaryThumbnails", Hidden)!.GetValue(Manager)!;
            pips[A] = _thumb;
            typeof(ThumbnailManager).GetMethod("WireMenu", Hidden)!.Invoke(Manager, new object[] { _thumb });
            _menu = (Delegate)typeof(ThumbnailWindow).GetField("AlertMuteRequested", Hidden)!.GetValue(_thumb)!;
        }

        /// <summary>Mute alerts › so many minutes, as the thumbnail's menu asks.</summary>
        public void ByMenu(int minutes) => _menu.DynamicInvoke(_thumb, minutes);
        /// <summary>The same, as the command asks (what App's RunCommand hands the runner).</summary>
        public void ByCommand(bool mute) => Manager.SetCharacterAlertMute(A, mute ? ThumbnailMenu.LongestTimedMuteMinutes : 0);

        public bool Muted => Manager.IsCharacterAlertMuted(A);
        public DateTime? ShownUntil => _thumb.AlertMutedUntil;
        /// <summary>The end the thumbnail's menu is handed when it opens (IDEAS P98 (4)).</summary>
        public DateTime? MenuUntil => _thumb.MutedUntilForMenu();
        public void Pass(double minutes) => UtcNow += TimeSpan.FromTicks((long)Math.Round(minutes * TimeSpan.TicksPerMinute));

        public RemoteCommandRunner Runner(IEnumerable<string> running) => new()
        {
            Running = () => running,
            Profiles = () => new[] { "Mining" },
            Focus = _ => throw new InvalidOperationException("a mute focuses nothing"),
            SwitchProfile = _ => { },
            ToggleThumbnails = () => { },
            ToggleFocusMode = () => { },
            Groups = () => new[] { "Miners" },
            CycleGroup = (_, _) => { },
            CycleAll = _ => { },
            PreviousClient = () => { },
            LastAlert = () => { },
            CycleProfile = _ => { },
            DoNotDisturb = () => { },
            IsDoNotDisturbOn = () => false,
            IsFocusModeOn = () => false,
            SetAlertMute = (name, mute) => Manager.SetCharacterAlertMute(name, mute ? ThumbnailMenu.LongestTimedMuteMinutes : 0),
        };

        public void Dispose() { _thumb.Cleanup(); _thumb.Dispose(); _t.Service.Dispose(); _t.Dispose(); }
    }

    /// <summary>Review Focus 3: the menu's longest timed item and the command leave exactly the same state: muted, the same
    /// end shown on the thumbnail, over at the same moment; and an unmute from either ends it the same way.</summary>
    [Fact]
    public void TheMenuPathAndTheCommandPath_LeaveTheSameState() => Sta.Run(() =>
    {
        using var menu = new Rig();
        using var command = new Rig();
        menu.ByMenu(60);                                   // Mute alerts › For 1 hour
        command.ByCommand(mute: true);
        Assert.True(menu.Muted);
        Assert.True(command.Muted);
        Assert.Equal(Start.AddMinutes(60), menu.ShownUntil);
        Assert.Equal(menu.ShownUntil, command.ShownUntil);
        foreach (var rig in new[] { menu, command }) rig.Pass(59.9999);
        Assert.True(menu.Muted);
        Assert.True(command.Muted);                        // a moment before the hour is over
        foreach (var rig in new[] { menu, command }) rig.Pass(0.0001);
        Assert.False(menu.Muted);
        Assert.False(command.Muted);                       // over, at the same moment

        menu.ByMenu(60);
        command.ByCommand(mute: true);
        menu.ByMenu(0);                                    // Mute alerts › Unmute
        command.ByCommand(mute: false);
        Assert.False(menu.Muted);
        Assert.False(command.Muted);
        Assert.Null(menu.ShownUntil);
        Assert.Null(command.ShownUntil);
    });

    /// <summary>IDEAS P98 (4): a mute the command made is shown by the menu exactly as long as the manager's rule counts it, from
    /// either path; with the clock set back by more than the hour, both menus stop saying "muted" together.</summary>
    [Fact]
    public void TheMenuIsHandedACommandsMute_OnlyWhileTheManagersRuleCountsIt() => Sta.Run(() =>
    {
        using var menu = new Rig();
        using var command = new Rig();
        menu.ByMenu(60);
        command.ByCommand(mute: true);
        Assert.Equal(Start.AddMinutes(60), menu.MenuUntil);
        Assert.Equal(menu.MenuUntil, command.MenuUntil);
        foreach (var rig in new[] { menu, command }) rig.Pass(-90);       // the clock set back an hour and a half
        Assert.NotNull(command.ShownUntil);                               // the thumbnail's own copy is stale ...
        Assert.Null(menu.MenuUntil);                                      // ... and neither menu is handed it
        Assert.Null(command.MenuUntil);
        command.ByCommand(mute: true);
        Assert.NotNull(command.MenuUntil);                                // a new mute is shown again
        command.ByCommand(mute: false);
        Assert.Null(command.MenuUntil);
    });

    /// <summary>Through the runner, with the parts App hands it: a character is found ignoring case, muted for an hour and
    /// unmuted; one that is not running is NotFound and nobody is muted.</summary>
    [Fact]
    public void MuteAndUnmuteThroughTheRunner_ChangeTheManagersState_AndAnUnknownCharacterChangesNothing() => Sta.Run(() =>
    {
        using var rig = new Rig();
        var run = rig.Runner(new[] { A });
        Assert.Equal(RemoteOutcome.Done, run.Run(new RemoteCommand(RemoteVerb.Mute, "fixture ALPHA")));
        Assert.True(rig.Muted);
        Assert.Equal(Start.AddMinutes(ThumbnailMenu.LongestTimedMuteMinutes), rig.ShownUntil);
        Assert.Equal(RemoteOutcome.Done, run.Run(new RemoteCommand(RemoteVerb.Mute, A)));   // again: still muted, the hour starts over
        rig.Pass(30);
        Assert.Equal(RemoteOutcome.Done, run.Run(new RemoteCommand(RemoteVerb.Mute, A)));
        Assert.Equal(Start.AddMinutes(30 + ThumbnailMenu.LongestTimedMuteMinutes), rig.ShownUntil);
        Assert.Equal(RemoteOutcome.Done, run.Run(new RemoteCommand(RemoteVerb.Unmute, "FIXTURE alpha")));
        Assert.False(rig.Muted);
        Assert.Null(rig.ShownUntil);
        Assert.Equal(RemoteOutcome.Done, run.Run(new RemoteCommand(RemoteVerb.Unmute, A)));   // already unmuted: fine

        Assert.Equal(RemoteOutcome.NotFound, run.Run(new RemoteCommand(RemoteVerb.Mute, "Fixture Nobody")));
        Assert.Equal(RemoteOutcome.NotFound, run.Run(new RemoteCommand(RemoteVerb.Unmute, "Fixture Nobody")));
        Assert.False(rig.Muted);
        Assert.False(rig.Manager.IsCharacterAlertMuted("Fixture Nobody"));   // no entry was made for a name that does not run
    });

    [Fact]
    public void AMuteForNoName_IsNothing() => Sta.Run(() =>
    {
        using var rig = new Rig();
        rig.Manager.SetCharacterAlertMute("", ThumbnailMenu.LongestTimedMuteMinutes);
        rig.Manager.SetCharacterAlertMute(null!, ThumbnailMenu.LongestTimedMuteMinutes);
        Assert.False(rig.Muted);
        Assert.False(rig.Manager.IsCharacterAlertMuted(""));
    });

    /// <summary>The note keeps the streamer mask and the key stays the real name (StreamerSurfacesTests pins the key); the
    /// menu's handler only hands its thumbnail's name on, so there is one body to keep right.</summary>
    [Fact]
    public void TheMuteBody_IsOneMethod_ThatMasksTheNote_AndTheMenuHandlerDelegatesToIt()
    {
        var code = SourceText.Code("Services", "ThumbnailManager.cs");
        int start = code.IndexOf("    public void SetCharacterAlertMute(string charName, int minutes)\n", StringComparison.Ordinal);
        Assert.True(start > 0);
        var body = code[start..code.IndexOf("\n    }\n", start, StringComparison.Ordinal)];
        Assert.Contains("StreamerMask.Name(StreamerKind.Character, charName)", body);
        Assert.Contains("ShowTooltipFeedback(note);", body);
        Assert.Equal(1, code.Split("L.Msg.AlertsMuted\"").Length - 1);   // the note's text lives in this one place
        int handler = code.IndexOf("    private void OnAlertMuteRequested(ThumbnailWindow thumb, int minutes)\n", StringComparison.Ordinal);
        var handlerBody = code[handler..code.IndexOf("\n    }\n", handler, StringComparison.Ordinal)];
        Assert.Contains("SetCharacterAlertMute(charName, minutes);", handlerBody);
        Assert.DoesNotContain("_alertMutedChars", handlerBody);
    }

    /// <summary>IDEAS P86: a mute tells the one who asks (App hands it to the Windows notifications), once, with the name it
    /// was given, from the menu and from the command alike; an unmute, a mute of nobody and an expired mute say nothing.</summary>
    [Fact]
    public void AMute_SaysWhoWasMuted_FromTheMenuAndTheCommand_AndAnUnmuteSaysNothing() => Sta.Run(() =>
    {
        using var rig = new Rig();
        var told = new List<string>();
        rig.Manager.AlertMuted += told.Add;
        rig.ByMenu(60);
        Assert.Equal(new[] { A }, told);
        rig.ByCommand(mute: true);
        rig.Manager.SetCharacterAlertMute(A, int.MaxValue);
        Assert.Equal(new[] { A, A, A }, told);
        rig.ByMenu(0);
        rig.ByCommand(mute: false);
        rig.Manager.SetCharacterAlertMute("", ThumbnailMenu.LongestTimedMuteMinutes);
        rig.Manager.SetCharacterAlertMute(null!, ThumbnailMenu.LongestTimedMuteMinutes);
        Assert.Equal(3, told.Count);
        rig.ByCommand(mute: true);
        told.Clear();
        rig.Pass(ThumbnailMenu.LongestTimedMuteMinutes + 1);            // it ran out by itself: nobody is told
        Assert.False(rig.Muted);
        Assert.Empty(told);
    });

    /// <summary>The mute only says who was muted: what that means for Windows notifications is the notifications' own
    /// (NotificationsWay.Muted), wired by App, so ThumbnailManager holds none of it.</summary>
    [Fact]
    public void TheMuteBody_RaisesTheEventOnlyWhenMuting_AndHoldsNoNotificationLogic()
    {
        var code = SourceText.Code("Services", "ThumbnailManager.cs");
        int start = code.IndexOf("    public void SetCharacterAlertMute(string charName, int minutes)\n", StringComparison.Ordinal);
        Assert.True(start > 0);
        var body = code[start..code.IndexOf("\n    }\n", start, StringComparison.Ordinal)];
        int muting = body.IndexOf("        if (until != null)\n        {\n", StringComparison.Ordinal);
        int told = body.IndexOf("AlertMuted?.Invoke(charName);", StringComparison.Ordinal);
        Assert.True(muting > 0 && told > muting, "the event is raised inside the branch that mutes");
        Assert.Equal(1, body.Split("AlertMuted?.Invoke(").Length - 1);
        Assert.DoesNotContain("Notification", code);
    }
}
