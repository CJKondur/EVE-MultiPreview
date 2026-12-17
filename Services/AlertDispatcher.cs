using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using EveMultiPreview.Models;

namespace EveMultiPreview.Services;

/// <summary>What became of an alert the log monitor raised (IDEAS #1).</summary>
public enum AlertOutcome
{
    /// <summary>Border, badge and sound, and a hub toast was asked for.</summary>
    Shown,
    /// <summary>Border, badge and sound, but no toast: the hub is off, toasts are off for this severity, or the alert
    /// was on the client in front and toasts are skipped for it.</summary>
    NoToast,
    /// <summary>The character's alerts are muted or snoozed: nothing was shown or played.</summary>
    Muted,
    /// <summary>The character has no client window MultiPreview knows: nothing was shown or played.</summary>
    NoWindow,
    /// <summary>The player snoozed this event for this character (IDEAS #30): nothing was shown or played.</summary>
    Snoozed,
    /// <summary>The event is switched off for this character (its group's choice, IDEAS #31): it is no alert for
    /// that character. Nothing was shown or played, and nothing is written to the history, as for an event that is
    /// off for everyone.</summary>
    Off,
}

/// <summary>What an alert is shown with: the thumbnails, the hub and the sound. App wires each to the call its alert
/// handler always made; tests use recorders.</summary>
public sealed class AlertTargets
{
    /// <summary>(character, alert type): AlertProfiles.IsOn. Whether the event is on for that character (IDEAS #31:
    /// a group can have its own choice). Asked first; off means the alert is no alert for that character.</summary>
    public Func<string, string, bool> IsOn { get; init; } = (_, _) => true;
    /// <summary>The characters that have a thumbnail (ThumbnailManager.GetActiveCharacterNames).</summary>
    public Func<IEnumerable<string>> ActiveCharacters { get; init; } = () => Array.Empty<string>();
    /// <summary>ThumbnailManager.IsCharacterAlertMuted.</summary>
    public Func<string, bool> IsMuted { get; init; } = _ => false;
    /// <summary>(character, alert type): EventSnoozes.IsSnoozed. The player snoozed this one event for this one
    /// character (IDEAS #30).</summary>
    public Func<string, string, bool> IsSnoozed { get; init; } = (_, _) => false;
    /// <summary>(character, severity, alert type): ThumbnailManager.SetAlertFlash.</summary>
    public Action<string, string, string> Flash { get; init; } = (_, _, _) => { };
    /// <summary>(character, severity, alert type): ThumbnailManager.IncrementAlertBadge. Called after <see cref="Unseen"/>:
    /// it counts the alert only when the unseen list holds it.</summary>
    public Action<string, string, string> Badge { get; init; } = (_, _, _) => { };
    /// <summary>(character, alert type, severity): ThumbnailManager.NoteUnseenAlert. Called for every alert that was
    /// shown, directly after the border and before the badge: the alert is one the player has not looked at yet (IDEAS batch 5).</summary>
    public Action<string, string, string> Unseen { get; init; } = (_, _, _) => { };
    /// <summary>The character's client window, or zero (ThumbnailManager.GetHwndForCharacter).</summary>
    public Func<string, IntPtr> WindowOf { get; init; } = _ => IntPtr.Zero;
    /// <summary>The window in front (User32.GetForegroundWindow).</summary>
    public Func<IntPtr> ForegroundWindow { get; init; } = () => IntPtr.Zero;
    /// <summary>(severity): whether do-not-disturb holds this alert's sound (App: sounds are on and
    /// DoNotDisturb.Silences, P81). Asked once per alert that got past the gates, and its answer is handed to the toast
    /// and to the history: one answer for both.</summary>
    public Func<string, bool> SoundHeld { get; init; } = _ => false;
    /// <summary>(character, alert type, severity, sound held): AlertHub.ShowToast. The last argument is the answer of
    /// <see cref="SoundHeld"/>: the toast shows a crossed bell for it.</summary>
    public Action<string, string, string, bool> Toast { get; init; } = (_, _, _, _) => { };
    /// <summary>(character, alert type, severity): App.PlayAlertSound. It posts the play to the window's thread and returns
    /// (P57), so the alert goes on at once.</summary>
    public Action<string, string, string> Sound { get; init; } = (_, _, _) => { };
    /// <summary>(character, alert type, severity, when the alert was raised): AlertWays.Raised. The further ways an
    /// alert reaches the player (IDEAS batch 6): spoken, as a Windows notification, by an enlarged thumbnail. Called
    /// last, for every alert that got past the gates (border, badge and sound), with a hub toast or without one: the
    /// outcomes <see cref="AlertOutcome.Shown"/> and <see cref="AlertOutcome.NoToast"/>. For no other outcome. The
    /// time is the one Dispatch was handed, or null. The toast and the sound are only posted to the window's thread
    /// (P57), so the ways are told at once; a window that is busy may show and play the alert seconds later.</summary>
    public Action<string, string, string, DateTime?> Ways { get; init; } = (_, _, _, _) => { };
    /// <summary>(which way, what it threw): the toast or the sound threw while an alert was shown (P90). The alert goes on to
    /// its remaining ways; this is only told, and App writes it to the error log by the exception's type. Never given a
    /// name: the way is "toast" or "sound".</summary>
    public Action<string, Exception> Failed { get; init; } = (_, _) => { };
}

/// <summary>Decides what happens to an alert the log monitor raised, and does it. This is the body App's AlertTriggered
/// handler had inline until IDEAS #1, moved here unchanged so it can be tested and its outcome recorded: the same
/// checks in the same order, and the same calls. It runs on the log monitor's reading thread.</summary>
public static class AlertDispatcher
{
    /// <summary>P67: whether an alert of this type would get past Dispatch's gates that look at the character (a window, not
    /// muted, not snoozed for the event), asked by the log monitor to decide which listener claims a "one alert per line"
    /// chat line. The same three targets Dispatch asks, so what Dispatch would turn away with NoWindow, Muted or Snoozed is
    /// what this says no to (a test holds the two together). The group's choice (<see cref="AlertTargets.IsOn"/>) is the
    /// reader's own gate and is not asked here. Writes nothing to the diagnostics log.</summary>
    public static bool CanReach(AppSettings settings, AlertTargets to, string charName, string alertType) =>
        to.ActiveCharacters().Any(n => string.Equals(n, charName, StringComparison.OrdinalIgnoreCase))
        && !to.IsMuted(charName) && !to.IsSnoozed(charName, alertType)
        && !(settings.MuteActiveClientAlerts && IsInFront(to, charName));

    private static bool IsInFront(AlertTargets to, string character)
    {
        var window = to.WindowOf(character);
        return window != IntPtr.Zero && window == to.ForegroundWindow();
    }

    /// <param name="raisedUtc">When the alert was raised, where the caller knows it (the time the history entry
    /// keeps). It is handed on to the further ways and used for nothing else.</param>
    public static AlertOutcome Dispatch(AppSettings settings, AlertTargets to, string charName, string alertType, string severity,
        DateTime? raisedUtc = null) =>
        Dispatch(settings, to, charName, alertType, severity, raisedUtc, out _);

    /// <param name="soundHeld">Whether do-not-disturb held the alert's sound (<see cref="AlertTargets.SoundHeld"/>, asked
    /// once): false for every alert that did not get past the gates, as nothing was played for it.</param>
    public static AlertOutcome Dispatch(AppSettings settings, AlertTargets to, string charName, string alertType, string severity,
        DateTime? raisedUtc, out bool soundHeld)
    {
        soundHeld = false;
        // IDEAS #31: an event that is switched off for this character is no alert for it. Before anything else, and
        // before any line that names the character.
        if (!to.IsOn(charName, alertType))
        {
            DiagnosticsService.LogAlerts($"[App] OFF: '{alertType}' is switched off for this character. Nothing shown, nothing kept.");
            return AlertOutcome.Off;
        }
        Debug.WriteLine($"[App:Alert] ⚡ Alert: {alertType} [{severity}] for '{charName}'");
        var activeChars = to.ActiveCharacters();
        DiagnosticsService.LogAlerts(
            $"[App] AlertTriggered received: type={alertType} severity={severity} char='{charName}' " +
            $"activeChars=[{string.Join(", ", activeChars.Select(c => $"'{c}'"))}]");
        if (!activeChars.Any(n => string.Equals(n, charName, StringComparison.OrdinalIgnoreCase)))
        {
            Debug.WriteLine($"[App:Alert] ⏭ Skipped — '{charName}' not in active windows");
            DiagnosticsService.LogAlerts(
                $"[App] DROPPED — '{charName}' not in active-windows list. Alert will not flash/badge/toast.");
            return AlertOutcome.NoWindow;
        }
        // One focus decision per alert. Never treat an unknown/closed client as being in front.
        bool untilFocused = settings.AlertDurations.TryGetValue(alertType, out var seconds) && seconds == 0;
        bool inFront = (settings.MuteActiveClientAlerts || settings.SuppressAlertHubToastForActiveClient || untilFocused)
            && IsInFront(to, charName);
        if (to.IsMuted(charName) || (settings.MuteActiveClientAlerts && inFront))
        {
            Debug.WriteLine($"[App:Alert] 🔇 Skipped — alerts muted/snoozed for '{charName}'");
            DiagnosticsService.LogAlerts(
                $"[App] MUTED — alerts snoozed for '{charName}'. No flash/badge/toast/sound.");
            return AlertOutcome.Muted;
        }
        if (to.IsSnoozed(charName, alertType))
        {
            // No name in this line: the alert's own line above says whose it is.
            DiagnosticsService.LogAlerts(
                $"[App] SNOOZED — '{alertType}' is snoozed for this character. No flash/badge/toast/sound.");
            return AlertOutcome.Snoozed;
        }
        DiagnosticsService.LogAlerts(
            $"[App] '{charName}' found in active windows, dispatching to flash/badge/toast/sound");
        // A zero-duration border waits for focus. If already focused, there may never be a switch (#131).
        if (!(untilFocused && inFront)) to.Flash(charName, severity, alertType);
        // Unseen before Badge (IDEAS P75): the badge asks the unseen list whether the player has looked at this client,
        // so the list has to have taken the alert first.
        to.Unseen(charName, alertType, severity);
        to.Badge(charName, severity, alertType);
        bool trayEnabled = settings.SeverityTrayNotify.TryGetValue(severity, out var tn) && tn;

        // Hub toast gate. Shown when the hub is enabled AND the
        // severity is configured to surface there. Optionally (issue
        // #47) suppressed for the foreground EVE client — you're
        // already looking at that client, so the toast is noise.
        // The suppression is per-character: only the alerting char's
        // own toast is dropped, never a background client's, so the
        // old simultaneous-alert bug can't recur.
        bool suppressForActive = settings.SuppressAlertHubToastForActiveClient && inFront;
        DiagnosticsService.LogAlerts(
            $"[App] toast decision for '{charName}': hubEnabled={settings.AlertHubEnabled} trayNotify[{severity}]={trayEnabled} suppressForActive={suppressForActive}");
        bool toast = settings.AlertHubEnabled && trayEnabled && !suppressForActive;
        soundHeld = to.SoundHeld(severity);
        // P90: the toast, the sound and the further ways are told in this order, and one that throws costs the alert
        // none of the others. The failure is handed on by way and exception only; App writes the type, never a name.
        if (toast)
        {
            try { to.Toast(charName, alertType, severity, soundHeld); }
            catch (Exception ex) { to.Failed("toast", ex); }
        }

        try { to.Sound(charName, alertType, severity); }
        catch (Exception ex) { to.Failed("sound", ex); }
        to.Ways(charName, alertType, severity, raisedUtc);
        return toast ? AlertOutcome.Shown : AlertOutcome.NoToast;
    }
}
