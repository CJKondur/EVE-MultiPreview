using System;
using System.Collections.Generic;
using System.Globalization;

namespace EveMultiPreview.Services;

/// <summary>One "Stopped shooting" alert: the character to name and the text (seconds since the last shot).</summary>
public sealed record ShootingAlert(string Character, string Text);

/// <summary>Watches characters that were shooting (outgoing damage or English outgoing miss) and raises an alert once
/// per lull when no shot has been logged for the configured grace period. A character that has not shot since login
/// (a trader, hauler, scout or logi) is never armed. Jumping into another system, taking a fleet warp or regroup
/// (<see cref="Disarm"/>), or logging out disarms the character so travel never raises a false alert. App asks it on
/// the window's thread on its half-second timer (<see cref="Check"/>).</summary>
public sealed class ShootingWatch
{
    public const string EventKey = "stopped_shooting", Severity = "warning";
    public const int MinSeconds = 3, MaxSeconds = 300, DefaultSeconds = 15;

    /// <summary>Off until switched on: a missing key is off.</summary>
    public static bool IsOn(Models.AppSettings s) =>
        s.EnabledAlertTypes is { } types && types.TryGetValue(EventKey, out var on) && on;

    /// <summary>Grace period in seconds, held to 3-300 (a stored number outside it is not rewritten).</summary>
    public static int Seconds(Models.AppSettings? s) =>
        Math.Clamp(s?.StoppedShootingSeconds ?? DefaultSeconds, MinSeconds, MaxSeconds);

    private sealed class State
    {
        public DateTime LastShotUtc;
        public bool Told;
    }

    private readonly object _lock = new();
    private readonly Dictionary<string, State> _states = new(StringComparer.OrdinalIgnoreCase);
    private volatile bool _enabled;

    /// <summary>While false, the log thread notes nothing.</summary>
    public bool Enabled { get => _enabled; set => _enabled = value; }

    /// <summary>The character shot (outgoing hit or outgoing miss): it is armed, and a fresh grace window starts.</summary>
    public void Shot(string character, DateTime utc)
    {
        if (!_enabled || string.IsNullOrWhiteSpace(character)) return;
        lock (_lock)
        {
            if (!_enabled) return;
            if (!_states.TryGetValue(character, out var st)) _states[character] = st = new State();
            st.LastShotUtc = utc;
            st.Told = false;
        }
    }

    /// <summary>Disarms the character (system jump, fleet warp, regroup): nothing is raised until it shoots again.</summary>
    public void Disarm(string character)
    {
        if (!_enabled || string.IsNullOrWhiteSpace(character)) return;
        lock (_lock) _states.Remove(character);
    }

    /// <summary>The characters that were shooting and have gone quiet for at least <paramref name="graceSeconds"/>,
    /// each once per lull. A character not logged in is forgotten; a last-shot time ahead of now (the clock set back)
    /// is taken as now.</summary>
    public IReadOnlyList<ShootingAlert> Check(DateTime utcNow, IEnumerable<string> loggedIn, int graceSeconds)
    {
        lock (_lock)
        {
            if (_states.Count == 0) return Array.Empty<ShootingAlert>();
        }
        var present = new HashSet<string>(loggedIn, StringComparer.OrdinalIgnoreCase);
        var after = TimeSpan.FromSeconds(Math.Clamp(graceSeconds, MinSeconds, MaxSeconds));
        List<ShootingAlert>? told = null;
        lock (_lock)
        {
            if (_states.Count == 0) return Array.Empty<ShootingAlert>();
            foreach (var name in new List<string>(_states.Keys))
            {
                if (!present.Contains(name)) { _states.Remove(name); continue; }
                var st = _states[name];
                if (st.LastShotUtc > utcNow) st.LastShotUtc = utcNow;
                var quiet = utcNow - st.LastShotUtc;
                if (st.Told || quiet < after) continue;
                st.Told = true;
                (told ??= new List<ShootingAlert>()).Add(new ShootingAlert(name, string.Format(CultureInfo.InvariantCulture, "{0} s", (int)quiet.TotalSeconds)));
            }
        }
        return (IReadOnlyList<ShootingAlert>?)told ?? Array.Empty<ShootingAlert>();
    }

    /// <summary>Forgets every character (the event was switched off).</summary>
    public void Forget()
    {
        lock (_lock) _states.Clear();
    }
}
