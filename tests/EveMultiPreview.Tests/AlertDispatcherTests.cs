using System.Collections.Generic;
using System.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #1: what App does with an alert the log monitor raised, moved out of App's handler unchanged. These
/// pin what the inline handler did: the checks in their order, the calls in their order, and when a toast is asked for.</summary>
public class AlertDispatcherTests
{
    private static readonly IntPtr Window = new(0x1234);

    private sealed class Recorder
    {
        public readonly List<string> Calls = new();
        public string[] Active = { "Fixture Alpha" };
        public bool Muted;
        public IntPtr Front = IntPtr.Zero;
        /// <summary>What the held answer is (P81), and what the toast was handed.</summary>
        public bool Held;
        public readonly List<bool> ToastHeld = new();
        /// <summary>P90: a toast or a sound that throws, the ways that were told after it, and what was reported.</summary>
        public Exception? ToastThrows;
        public Exception? SoundThrows;
        public readonly List<string> WaysCalls = new();
        public readonly List<(string Way, Exception Error)> Failures = new();

        public AlertTargets Targets() => new()
        {
            Failed = (way, error) => Failures.Add((way, error)),
            Ways = (who, type, severity, _) => WaysCalls.Add($"ways {who} {type} {severity}"),
            SoundHeld = severity => { Calls.Add($"held? {severity}"); return Held; },
            ActiveCharacters = () => { Calls.Add("active?"); return Active; },
            IsMuted = who => { Calls.Add($"muted? {who}"); return Muted; },
            Flash = (who, severity, type) => Calls.Add($"flash {who} {severity} {type}"),
            Badge = (who, severity, type) => Calls.Add($"badge {who} {severity} {type}"),
            WindowOf = who => { Calls.Add($"window? {who}"); return Window; },
            ForegroundWindow = () => { Calls.Add("front?"); return Front; },
            Toast = (who, type, severity, held) =>
            {
                Calls.Add($"toast {who} {type} {severity}"); ToastHeld.Add(held);
                if (ToastThrows != null) throw ToastThrows;
            },
            Sound = (who, type, severity) =>
            {
                Calls.Add($"sound {who} {type} {severity}");
                if (SoundThrows != null) throw SoundThrows;
            },
        };
    }

    /// <summary>The hub on and critical alerts shown as toasts: what a player who turned the hub on has.</summary>
    private static AppSettings HubOn() => new() { AlertHubEnabled = true };

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UntilSwitchedTo_DoesNotStartAStickyFlashForTheClientAlreadyInFront(bool active)
    {
        var s = HubOn();
        s.AlertDurations["mine_asteroid_depleted"] = 0;
        var r = new Recorder { Front = active ? Window : new IntPtr(22) };
        AlertDispatcher.Dispatch(s, r.Targets(), "Fixture Alpha", "mine_asteroid_depleted", "info");
        Assert.Equal(!active, r.Calls.Contains("flash Fixture Alpha info mine_asteroid_depleted"));
        Assert.Contains("sound Fixture Alpha mine_asteroid_depleted info", r.Calls);
    }

    [Fact]
    public void ActiveMute_FollowsFocusWithoutSilencingOtherClientsOrLosingTheSetting()
    {
        var s = HubOn();
        Assert.False(s.MuteActiveClientAlerts);
        s.MuteActiveClientAlerts = true;
        s = AhkConfigRoot.FromAppSettings(s).ToAppSettings();
        Assert.True(s.MuteActiveClientAlerts);
        var r = new Recorder { Front = Window };
        var targets = r.Targets();
        Assert.False(AlertDispatcher.CanReach(s, targets, "Fixture Alpha", "attack"));
        Assert.Equal(AlertOutcome.Muted, AlertDispatcher.Dispatch(s, targets, "Fixture Alpha", "attack", "critical"));
        Assert.Empty(r.WaysCalls);
        Assert.All(r.Calls, call => Assert.Contains('?', call));
        r.Front = new IntPtr(22);
        Assert.True(AlertDispatcher.CanReach(s, targets, "Fixture Alpha", "attack"));
        Assert.Equal(AlertOutcome.Shown, AlertDispatcher.Dispatch(s, targets, "Fixture Alpha", "attack", "critical"));
        Assert.Contains("flash Fixture Alpha critical attack", r.Calls);
        Assert.Single(r.WaysCalls);
    }

    [Fact]
    public void AnAlert_IsFlashed_Badged_Toasted_ThenPlayed_InThatOrder()
    {
        var r = new Recorder();
        var outcome = AlertDispatcher.Dispatch(HubOn(), r.Targets(), "Fixture Alpha", "attack", "critical");
        Assert.Equal(AlertOutcome.Shown, outcome);
        Assert.Equal(new[]
        {
            "active?", "muted? Fixture Alpha",
            "flash Fixture Alpha critical attack", "badge Fixture Alpha critical attack",
            "held? critical", "toast Fixture Alpha attack critical", "sound Fixture Alpha attack critical",
        }, r.Calls);
    }

    /// <summary>P81: do-not-disturb's answer is asked once per alert, before its toast and its sound, and that one answer
    /// is what the toast is handed and what the caller (the history) gets back. A toast-less alert has it too.</summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void TheHeldAnswer_IsAskedOnce_AndGoesToTheToastAndTheCaller(bool held, bool hubOn)
    {
        var r = new Recorder { Held = held };
        var outcome = AlertDispatcher.Dispatch(new AppSettings { AlertHubEnabled = hubOn }, r.Targets(), "Fixture Alpha", "attack", "critical", null, out bool soundHeld);
        Assert.Equal(hubOn ? AlertOutcome.Shown : AlertOutcome.NoToast, outcome);
        Assert.Equal(held, soundHeld);
        Assert.Single(r.Calls, c => c.StartsWith("held?"));
        Assert.True(r.Calls.IndexOf("held? critical") < r.Calls.IndexOf("sound Fixture Alpha attack critical"));
        Assert.Equal(hubOn ? new[] { held } : Array.Empty<bool>(), r.ToastHeld);
        if (hubOn) Assert.True(r.Calls.IndexOf("held? critical") < r.Calls.IndexOf("toast Fixture Alpha attack critical"));
    }

    /// <summary>P81: an alert that never got to a sound (no window, muted, snoozed, off) asks nothing and holds nothing,
    /// whatever the delegate would have said.</summary>
    [Fact]
    public void AnAlertThatReachedNoSound_AsksNoHeldAnswer_AndHoldsNothing()
    {
        var r = new Recorder { Held = true, Active = new[] { "Fixture Bravo Two" } };
        Assert.Equal(AlertOutcome.NoWindow, AlertDispatcher.Dispatch(HubOn(), r.Targets(), "Fixture Alpha", "attack", "critical", null, out bool noWindow));
        Assert.False(noWindow);
        var muted = new Recorder { Held = true, Muted = true };
        Assert.Equal(AlertOutcome.Muted, AlertDispatcher.Dispatch(HubOn(), muted.Targets(), "Fixture Alpha", "attack", "critical", null, out bool wasMuted));
        Assert.False(wasMuted);
        var snoozed = new AlertTargets { SoundHeld = _ => true, ActiveCharacters = () => new[] { "Fixture Alpha" }, IsSnoozed = (_, _) => true };
        Assert.Equal(AlertOutcome.Snoozed, AlertDispatcher.Dispatch(HubOn(), snoozed, "Fixture Alpha", "attack", "critical", null, out bool wasSnoozed));
        Assert.False(wasSnoozed);
        var off = new AlertTargets { SoundHeld = _ => true, IsOn = (_, _) => false };
        Assert.Equal(AlertOutcome.Off, AlertDispatcher.Dispatch(HubOn(), off, "Fixture Alpha", "attack", "critical", null, out bool wasOff));
        Assert.False(wasOff);
        Assert.DoesNotContain(r.Calls.Concat(muted.Calls), c => c.StartsWith("held?"));
    }

    /// <summary>P67: the log monitor asks CanReach which listener may claim a "one alert per line" chat line. It must say no
    /// exactly where Dispatch turns the alert away for the character (NoWindow, Muted, Snoozed) and yes where it shows it, for
    /// every mix of the three, and with the character's name in any case.</summary>
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    public void CanReach_SaysYes_ExactlyWhenDispatchWouldShowTheAlert(bool windowless, bool muted, bool snoozed)
    {
        var targets = new AlertTargets
        {
            ActiveCharacters = () => windowless ? new[] { "Fixture Bravo Two" } : new[] { "fixture alpha" },
            IsMuted = who => muted && who == "Fixture Alpha",
            IsSnoozed = (who, type) => snoozed && who == "Fixture Alpha" && type == "attack",
        };
        var shown = AlertDispatcher.Dispatch(HubOn(), targets, "Fixture Alpha", "attack", "critical") is AlertOutcome.Shown or AlertOutcome.NoToast;
        Assert.Equal(shown, AlertDispatcher.CanReach(HubOn(), targets, "Fixture Alpha", "attack"));
        Assert.Equal(!windowless && !muted && !snoozed, shown);
        Assert.True(AlertDispatcher.CanReach(HubOn(), targets, "Fixture Alpha", "other") == (!windowless && !muted));   // a snooze is for one event
    }

    [Fact]
    public void ACharacterWithoutAWindow_GetsNothing()
    {
        var r = new Recorder { Active = new[] { "Fixture Bravo Two" } };
        Assert.Equal(AlertOutcome.NoWindow, AlertDispatcher.Dispatch(HubOn(), r.Targets(), "Fixture Alpha", "attack", "critical"));
        Assert.Equal(new[] { "active?" }, r.Calls);                 // not even asked whether it is muted
    }

    [Fact]
    public void AMutedCharacter_GetsNothing()
    {
        var r = new Recorder { Muted = true };
        Assert.Equal(AlertOutcome.Muted, AlertDispatcher.Dispatch(HubOn(), r.Targets(), "Fixture Alpha", "attack", "critical"));
        Assert.Equal(new[] { "active?", "muted? Fixture Alpha" }, r.Calls);
    }

    /// <summary>The window title's spelling of a name and the log's may differ in case.</summary>
    [Fact]
    public void TheCharacter_IsFoundWhateverItsCase()
    {
        var r = new Recorder { Active = new[] { "FIXTURE alpha" } };
        Assert.Equal(AlertOutcome.Shown, AlertDispatcher.Dispatch(HubOn(), r.Targets(), "Fixture Alpha", "attack", "critical"));
    }

    /// <summary>A toast needs the hub on and the severity's toast switch on (only critical is, by default). Border,
    /// badge and sound don't depend on either.</summary>
    [Theory]
    [InlineData(true, "critical", true)]
    [InlineData(false, "critical", false)]
    [InlineData(true, "warning", false)]
    [InlineData(true, "info", false)]
    [InlineData(true, "no such severity", false)]
    public void AToast_NeedsTheHubAndTheSeveritysSwitch(bool hubOn, string severity, bool toast)
    {
        var r = new Recorder();
        var outcome = AlertDispatcher.Dispatch(new AppSettings { AlertHubEnabled = hubOn }, r.Targets(), "Fixture Alpha", "decloak", severity);
        Assert.Equal(toast ? AlertOutcome.Shown : AlertOutcome.NoToast, outcome);
        Assert.Equal(toast, r.Calls.Any(c => c.StartsWith("toast ")));
        Assert.Contains($"flash Fixture Alpha {severity} decloak", r.Calls);
        Assert.Contains($"badge Fixture Alpha {severity} decloak", r.Calls);
        Assert.Equal($"sound Fixture Alpha decloak {severity}", r.Calls[^1]);
        Assert.DoesNotContain("front?", r.Calls);                   // the window in front is only asked when its setting is on
    }

    /// <summary>Issue #47: with "no toast for the client in front" on, only that client's toast is skipped.</summary>
    [Theory]
    [InlineData(true, false)]      // the alerting client is in front: no toast
    [InlineData(false, true)]      // another window is in front: toast
    public void TheClientInFront_GetsNoToast_WhenThatIsTurnedOn(bool alertingClientInFront, bool toast)
    {
        var r = new Recorder { Front = alertingClientInFront ? Window : new IntPtr(0x9999) };
        var s = HubOn();
        s.SuppressAlertHubToastForActiveClient = true;
        var outcome = AlertDispatcher.Dispatch(s, r.Targets(), "Fixture Alpha", "attack", "critical");
        Assert.Equal(toast ? AlertOutcome.Shown : AlertOutcome.NoToast, outcome);
        Assert.Equal(toast, r.Calls.Contains("toast Fixture Alpha attack critical"));
        Assert.Contains("window? Fixture Alpha", r.Calls);
        Assert.Contains("sound Fixture Alpha attack critical", r.Calls);   // the sound still plays
    }

    /// <summary>A character whose window isn't known (zero) is never "the client in front", also when nothing is in front.</summary>
    [Fact]
    public void ACharacterWithoutAHandle_IsNotTheClientInFront()
    {
        var r = new Recorder();
        var s = HubOn();
        s.SuppressAlertHubToastForActiveClient = true;
        s.MuteActiveClientAlerts = true;
        var targets = new AlertTargets
        {
            ActiveCharacters = r.Targets().ActiveCharacters,
            WindowOf = _ => IntPtr.Zero,
            ForegroundWindow = () => IntPtr.Zero,
            Toast = (who, type, severity, _) => r.Calls.Add("toast"),
        };
        Assert.Equal(AlertOutcome.Shown, AlertDispatcher.Dispatch(s, targets, "Fixture Alpha", "attack", "critical"));
        Assert.Contains("toast", r.Calls);
    }

    /// <summary>An alert type no built-in code knows (a custom rule's, IDEAS #8) goes the same way as any other.</summary>
    [Fact]
    public void AnUnknownAlertType_IsDispatchedLikeAnyOther()
    {
        var r = new Recorder();
        Assert.Equal(AlertOutcome.Shown, AlertDispatcher.Dispatch(HubOn(), r.Targets(), "Fixture Alpha", "custom:ab12cd34", "critical"));
        Assert.Contains("toast Fixture Alpha custom:ab12cd34 critical", r.Calls);
    }

    /// <summary>P90: the toast is posted to the window, but what it does on this thread can still throw. It must cost
    /// the alert nothing else: the sound plays and the further ways are told, after it, in the same order. The failure
    /// is reported as "toast", with the exception itself (App writes its type only). Guard: before, the exception
    /// reached the reader and the sound and every way were lost.</summary>
    [Fact]
    public void AToastThatThrows_StillPlaysTheSound_AndTellsTheWays_AndIsReported()
    {
        var oops = new InvalidOperationException("toast broke");
        var r = new Recorder { ToastThrows = oops };
        var outcome = AlertDispatcher.Dispatch(HubOn(), r.Targets(), "Fixture Alpha", "attack", "critical");
        Assert.Equal(AlertOutcome.Shown, outcome);                        // a toast was asked for
        Assert.True(r.Calls.IndexOf("toast Fixture Alpha attack critical") < r.Calls.IndexOf("sound Fixture Alpha attack critical"));
        Assert.Equal("sound Fixture Alpha attack critical", r.Calls[^1]);
        Assert.Equal(new[] { "ways Fixture Alpha attack critical" }, r.WaysCalls);
        var failure = Assert.Single(r.Failures);
        Assert.Equal("toast", failure.Way);
        Assert.Same(oops, failure.Error);
    }

    /// <summary>P90: the same for a sound that throws: the toast was already asked for, and the ways are still told.</summary>
    [Fact]
    public void ASoundThatThrows_StillTellsTheWays_AndIsReported()
    {
        var oops = new InvalidOperationException("sound broke");
        var r = new Recorder { SoundThrows = oops };
        var outcome = AlertDispatcher.Dispatch(HubOn(), r.Targets(), "Fixture Alpha", "attack", "critical");
        Assert.Equal(AlertOutcome.Shown, outcome);
        Assert.Contains("toast Fixture Alpha attack critical", r.Calls);
        Assert.Equal(new[] { "ways Fixture Alpha attack critical" }, r.WaysCalls);
        var failure = Assert.Single(r.Failures);
        Assert.Equal("sound", failure.Way);
        Assert.Same(oops, failure.Error);
    }

    /// <summary>P90: both throw, and every way is still told; each failure is reported on its own. An alert with no
    /// toast (hub off) reports no toast failure.</summary>
    [Theory]
    [InlineData(true, new[] { "toast", "sound" })]
    [InlineData(false, new[] { "sound" })]
    public void AToastAndASoundThatBothThrow_AreEachReported_AndTheWaysAreStillTold(bool hubOn, string[] reported)
    {
        var r = new Recorder { ToastThrows = new InvalidOperationException(), SoundThrows = new InvalidOperationException() };
        AlertDispatcher.Dispatch(new AppSettings { AlertHubEnabled = hubOn }, r.Targets(), "Fixture Alpha", "attack", "critical");
        Assert.Equal(reported, r.Failures.Select(f => f.Way));
        Assert.Single(r.WaysCalls);
    }

    /// <summary>P90: an App that wired no <see cref="AlertTargets.Failed"/> (the default does nothing) still loses nothing.</summary>
    [Fact]
    public void WithNoFailedWired_AThrowingToast_IsStillSwallowed_AndTheSoundPlays()
    {
        var r = new Recorder { ToastThrows = new InvalidOperationException() };
        var wired = r.Targets();
        var bare = new AlertTargets
        {
            ActiveCharacters = wired.ActiveCharacters, Toast = wired.Toast, Sound = wired.Sound, Ways = wired.Ways,
        };
        Assert.Equal(AlertOutcome.Shown, AlertDispatcher.Dispatch(HubOn(), bare, "Fixture Alpha", "attack", "critical"));
        Assert.Contains("sound Fixture Alpha attack critical", r.Calls);
        Assert.Single(r.WaysCalls);
    }
}
