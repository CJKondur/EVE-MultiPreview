using System.Diagnostics;
using Avalonia.Threading;
using EveMultiPreview.Models;
using EveMultiPreview.Services;

namespace EveMultiPreview.Linux;

/// <summary>Alerts on Linux: the Windows app's log monitor, alert rules, dispatcher and history, with Linux ways to
/// show an alert (the thumbnail's border, a desktop notification, a sound). The monitor raises alerts on its own
/// thread; everything that touches a window is posted to the UI thread.</summary>
public sealed class Alerts : IDisposable
{
    private readonly SettingsService _settings;
    private readonly LogMonitorService _monitor = new();
    private readonly AlertProfiles _profiles = new();
    /// <summary>Sounds for one group (IDEAS #58, App's _groupSounds): published at start and after every change.</summary>
    private readonly GroupSounds _groupSounds = new();
    private readonly EventSnoozes _snoozes = new();
    private readonly DoNotDisturb _doNotDisturb = new();
    private readonly AlertHistory _history;
    private readonly AlertTargets _targets;
    private readonly AlertWays _ways = new(ex => ErrorLog.Shared.Record(ex, "App", DateTime.Now));
    private readonly SpokenWay? _spoken;
    private readonly PushWay? _push;
    private readonly XIdle _idle = new();

    // The events MultiPreview works out itself (AlertEvents.Derived), raised through StragglerAlerts.Raise as App raises them:
    // "Left behind" (IDEAS #5), "Character idle" (#7), "Stopped shooting", "Client memory high" (#45), and the client ones handed in by the app.
    private readonly StragglerWatch _stragglers = new();
    private readonly IdleWatch _idleWatch = new();
    private readonly ShootingWatch _shootingWatch = new();
    private readonly MemoryWatch _memoryWatch = new();
    private readonly StragglerAlerts _derived;

    /// <summary>Enlarging a thumbnail on an alert (IDEAS #13): decides which thumbnails are enlarged and until when; the app
    /// asks it at every tick and tells the windows (Previews.Tick).</summary>
    public AlertEnlarge Enlarge { get; } = new();

    /// <summary>S7: the stats overlay's numbers (App's _statTracker), fed by every damage, repair, mining and bounty line the
    /// game-log reader sees, whether the overlay is on or not, as on Windows. Recorded on the log thread (the tracker is
    /// thread-safe); the app reads it once a second.</summary>
    public StatTrackerService Stats { get; } = new();

    /// <summary>S8: the jumps each character made this run (ThumbnailManager.Jumps, IDEAS P10), for a text template's {jumps};
    /// fed by the log monitor's SystemMoved on the log thread, as App feeds it (the counter holds a lock).</summary>
    public JumpCounter Jumps { get; } = new();

    /// <summary>The alert history, for the history window.</summary>
    public AlertHistory History => _history;

    /// <summary>The per-character mute of the thumbnails' menus: a muted character's alerts reach the history, nothing else.</summary>
    public CharacterMutes Mutes { get; } = new();

    /// <summary>The events snoozed for one character (a notification's button, the settings' list, a thumbnail's menu).</summary>
    public EventSnoozes Snoozes => _snoozes;

    /// <summary>The system the character was last seen in by the logs, or null.</summary>
    public string? SystemOf(string character) => _monitor.GetCharacterSystem(character);

    private readonly EventSnoozeFile _snoozeFile = new(AppPaths.ConfigDir);
    private readonly Func<string, bool> _switchTo;
    private readonly Action<string, string, TimeSpan?> _snooze;

    /// <param name="running">The characters that have a thumbnail.</param>
    /// <param name="windowOf">The character's client window, or 0.</param>
    /// <param name="inFront">The window in front.</param>
    /// <param name="flash">(character, severity, alert type): start the thumbnail's alert border. Called on the UI thread.</param>
    /// <param name="attention">The alerts the player has not looked at yet: every alert that is shown is entered in it (the
    /// Windows app's ThumbnailManager.NoteUnseenAlert), unless its client is in front.</param>
    /// <param name="switchTo">A notification's "Switch to": brings the character's client to the front. On the UI thread.</param>
    /// <param name="snooze">A notification's "Snooze for 15 minutes": (character, event, length). On the UI thread.</param>
    public Alerts(SettingsService settings, Func<IReadOnlyCollection<string>> running, Func<string, uint> windowOf,
        Func<uint> inFront, Action<string, string, string> flash, AlertAttention attention,
        Func<string, bool> switchTo, Action<string, string, TimeSpan?> snooze)
    {
        _settings = settings;
        _switchTo = switchTo;
        _snooze = snooze;
        _attention = attention;
        _windowOf = windowOf;
        _flash = flash;
        _history = new AlertHistory(AppPaths.HistoryDir, ErrorLog.Shared)
        {
            Enabled = settings.LoadedSuccessfully && S.AlertHistoryEnabled,
            KeepDays = S.AlertHistoryDays,
        };
        _targets = new AlertTargets
        {
            IsOn = (c, type) => _profiles.IsOn(c, type),
            IsMuted = c => Mutes.IsMuted(c),
            ActiveCharacters = () => Ui(running),
            IsSnoozed = (c, type) => _snoozes.IsSnoozed(c, type),
            Flash = (c, severity, type) => Dispatcher.UIThread.Post(() => flash(c, severity, type)),
            Unseen = (c, type, severity) => NoteUnseen(attention, c, type, severity, windowOf, inFront),
            WindowOf = c => (IntPtr)Ui(() => windowOf(c)),
            ForegroundWindow = () => (IntPtr)Ui(inFront),
            SoundHeld = severity => S.EnableAlertSounds && _doNotDisturb.Silences(S, severity, DateTime.Now),
            Toast = (c, type, severity, _) => Notify(c, type, severity),
            Sound = (c, type, severity) => PlaySound(c, type, severity),
            // After every gate. Whether the character's client is the window in front is asked once, and only while a
            // further way is on (AlertWays.Raised).
            Ways = (c, type, severity, raisedUtc) => _ways.Raised(S, c, type, severity, () => ClientInFront(c, windowOf, inFront), raisedUtc),
            Failed = (way, ex) => ErrorLog.Shared.Record(new InvalidOperationException($"An alert's {way} failed: " + ex.GetType().Name), "AlertDispatcher", DateTime.Now),
        };

        // A focused listener must not claim a shared chat alert. Avoid a UI round trip on every
        // incoming hit (idle-logi checks) when the option is off.
        _monitor.CanReach = (who, _) => !S.MuteActiveClientAlerts || !ClientInFront(who, windowOf, inFront);
        _ways.Add(Enlarge);
        _derived = new StragglerAlerts(_stragglers, () => S, () => Ui(running), _monitor.GetCharacterSystem, _targets, _history,
            ex => ErrorLog.Shared.Record(ex, "App", DateTime.Now), s => StragglerWatch.IsOn(s) || _profiles.OnForSomeone(StragglerWatch.EventKey));

        // Spoken alerts and Discord, wired as the Windows app wires them (App.xaml.cs): each way is told of every alert that
        // got past the gates and decides for itself. A voice that could not be made is simply not there.
        try
        {
            _spoken = new SpokenWay(Speaker, () => S,
                (s, severity) => _doNotDisturb.Silences(s, severity, DateTime.Now),
                EventName, LocalizationService.Str, () => LocalizationService.CurrentLanguage,
                ex => ErrorLog.Shared.Record(ex, "App", DateTime.Now),
                stillWanted: alert => !_snoozes.IsSnoozed(alert.Character, alert.EventKey));
            _ways.Add(_spoken);
            // The webhook link is read from its 0600 file (WebhookFile); "away" is the X server's idle time. A system
            // that can't tell its idle time (null) counts as away, as PushWay documents.
            _push = new PushWay(new DiscordSender(DiscordSender.RealHandler()), WebhookFile.Read,
                (s, severity) => _doNotDisturb.Silences(s, severity, DateTime.Now),
                _idle.Query, EventName, LocalizationService.Str,
                failed: ex => ErrorLog.Shared.Record(ex, "App", DateTime.Now));
            _ways.Add(_push);
            // IDEAS #29: the last repeat of a critical alert nobody looked at is said and pushed once more (App's HandOff).
            _escalation.HandOff = alert => { _spoken?.HandedOff(alert); _push?.HandedOff(alert); };
        }
        catch (Exception ex)
        {
            ErrorLog.Shared.Record(AlertWays.Failure("Alert ways: making them at start-up", ex), "App", DateTime.Now);
        }
    }

    private AppSettings S => _settings.Settings;

    /// <summary>ThumbnailManager.NoteUnseen: an alert of a character with a client is entered as unseen, unless that client
    /// is in front. A character without a client gets no entry (nothing to go to, nothing would take it off again). The
    /// client is asked for again after the entry is made: this runs on the log monitor's thread while the UI thread may be
    /// closing that client, and if its "gone" came first the entry is taken off here.</summary>
    private static void NoteUnseen(AlertAttention attention, string character, string alertType, string severity,
        Func<string, uint> windowOf, Func<uint> inFront)
    {
        uint client = Ui(() => windowOf(character));
        if (client == 0) return;
        if (!attention.Raised(character, alertType, severity, clientInFront: client == Ui(inFront))) return;
        if (Ui(() => windowOf(character)) == 0) attention.Gone(character);
    }

    /// <summary>The alerts of this session, newest first (the walk of "Go to the last alert" goes back through them once
    /// nothing is unseen). Empty while the history is off.</summary>
    public IReadOnlyList<AlertHistoryEntry> Recent() => _history.Recent();

    /// <summary>The character's client is the window in front.</summary>
    private static bool ClientInFront(string character, Func<string, uint> windowOf, Func<uint> inFront) =>
        Ui(() => windowOf(character) is var w && w != 0 && w == inFront());

    /// <summary>Do not disturb: the tray's switch (quiet hours from the settings count as on too).</summary>
    public bool DoNotDisturbOn
    {
        get => _doNotDisturb.IsOn(S, DateTime.Now);
        set { if (value != DoNotDisturbOn) _doNotDisturb.Toggle(S, DateTime.Now); }
    }

    /// <summary>One press of the do-not-disturb hotkey: flips it, and gives the note that says what it is now (key, English).</summary>
    public (string Key, string English) PressDoNotDisturb() => _doNotDisturb.Press(S, DateTime.Now);

    /// <summary>A short note for the player after a hotkey that shows nothing by itself (the Windows app shows a tip near the
    /// cursor): a line on the console and a desktop notification that replaces the one before it. Do-not-disturb holds
    /// sounds, not notifications.</summary>
    public static void Say(string text, int milliseconds = 3000)
    {
        Console.WriteLine(text);
        if (!NotesOn) return;   // App › General (#138): the console line stays
        Run("notify-send", "--app-name=EVE MultiPreview", "--expire-time=" + milliseconds,
            "--hint=string:x-canonical-private-synchronous:evemp-hotkey", text);
    }

    /// <summary>Whether <see cref="Say"/> shows its notes (ShowPointerNotes): followed at start and after every change.</summary>
    private static bool NotesOn = true;

    private static T Ui<T>(Func<T> read) =>
        Dispatcher.UIThread.CheckAccess() ? read() : Dispatcher.UIThread.Invoke(read);

    /// <summary>The player's own alert rules (IDEAS #8, App's _customAlerts): read from the settings folder at start (a file
    /// from the Windows app works as it is); a save through the settings window reaches the log monitor at once.</summary>
    public CustomAlertStore? CustomAlerts { get; private set; }

    /// <summary>Which custom rules the log monitor switched off for what they cost (the rules page says it on their cards).</summary>
    public IReadOnlyDictionary<string, string> CustomRulesSwitchedOff => _monitor.CustomRulesSwitchedOff;

    /// <summary>App.ApplyCustomRules: the rules' names for the alerts, and the compiled rules for the log monitor.</summary>
    private void ApplyCustomRules()
    {
        if (CustomAlerts == null) return;
        var rules = CustomAlerts.Rules;
        CustomAlertTypes.Publish(rules);
        _monitor.SetCustomRules(CustomAlertEngine.Build(rules, ErrorLog.Shared));
    }

    /// <summary>Starts reading the logs. Returns the folders read ("" for one that is off or not found).</summary>
    /// <summary>A character's client took damage (from a player or an NPC), raised on the UI thread.</summary>
    public event Action<string>? UnderFire;

    public (string Chat, string Game) Start()
    {
        _monitor.SetSettings(S);
        CustomAlerts = new CustomAlertStore(AppPaths.ConfigDir, ErrorLog.Shared);
        CustomAlerts.Load();
        CustomAlerts.Changed += ApplyCustomRules;
        ApplyCustomRules();
        ApplyMonitorOptions();
        _profiles.Apply(S, _monitor.SetEnabledAlertTypes);
        _groupSounds.Publish(S);
        FollowWays();
        StreamerMask.Follow(_settings);
        if (_settings.LoadedSuccessfully) _history.DeleteOldDays();
        // Snoozes kept across a restart (KeepAlertSnoozes): read once now, written at every change of them and of the switch.
        if (_settings.LoadedSuccessfully && S.KeepAlertSnoozes) _snoozeFile.Load(_snoozes);
        _snoozes.Changed += FollowSnoozeFile;

        var (chat, game) = EveLogs.Folders(S);
        _monitor.AlertTriggered += OnAlert;
        // App.xaml.cs's handlers for the derived events, on the log thread: every move (whether the event is on or not),
        // what counts as a character working (IdleWatch notes it only while "Character idle" is on), and what arms or
        // disarms ShootingWatch (noted only while "Stopped shooting" is on).
        _monitor.SystemChanged += (character, system) =>
        {
            _stragglers.Moved(character, system, DateTime.UtcNow);
            _idleWatch.Moved(character, DateTime.UtcNow);
            _shootingWatch.Disarm(character);
        };
        _monitor.SystemMoved += (character, from, to, backfill) => Jumps.Moved(character, to, from, backfill);   // S8: App's handler
        _monitor.DamageReceived += d =>
        {
            Stats.RecordDamage(d.CharacterName, d.Amount, true, d.IsNpc, damageType: d.Type);
            _idleWatch.Active(d.CharacterName, DateTime.UtcNow);
            // App's SignalUnderFire (S6): the under-fire border, on the UI thread.
            if (!d.SuppressUnderFire && UnderFire is { } fire && !string.IsNullOrEmpty(d.CharacterName)) Dispatcher.UIThread.Post(() => fire(d.CharacterName));
        };
        _monitor.DamageDealt += d => { Stats.RecordDamage(d.CharacterName, d.Amount, false, d.IsNpc); _idleWatch.Active(d.CharacterName, DateTime.UtcNow); _shootingWatch.Shot(d.CharacterName, DateTime.UtcNow); };
        _monitor.OutgoingMiss += character => _shootingWatch.Shot(character, DateTime.UtcNow);
        _monitor.TravelStarted += character => _shootingWatch.Disarm(character);
        _monitor.MiningYield += m => { Stats.RecordMining(m.CharacterName, m.Amount, m.MineType); _idleWatch.Active(m.CharacterName, DateTime.UtcNow); };
        _monitor.RepairReceived += r => { Stats.RecordRepair(r.CharacterName, r.Amount, r.IsIncoming, r.RepairType); _idleWatch.Active(r.CharacterName, DateTime.UtcNow); };
        _monitor.BountyReceived += b => { Stats.RecordBounty(b.CharacterName, b.Amount); _idleWatch.Active(b.CharacterName, DateTime.UtcNow); };
        _monitor.AlertTriggered += (character, alertType, _) => { if (_profiles.IsOn(character, alertType)) _idleWatch.Alerted(character, alertType, DateTime.UtcNow); };
        _monitor.Start("", chat, game, S.EnableChatLogMonitoring && chat.Length > 0, S.EnableGameLogMonitoring && game.Length > 0);
        _folders = (chat, game);
        // EVE makes its log folders the first time it runs in a Proton profile, which may be after MultiPreview started
        // (a first install, a new prefix): look again every 10 s and read them from the moment they are there.
        new DispatcherTimer(TimeSpan.FromSeconds(10), DispatcherPriority.Background, (_, _) => FollowFolders()).Start();
        return (chat, game);
    }

    private (string Chat, string Game) _folders;

    /// <summary>App.xaml.cs's log-monitor options, at start and after every change: PvE mode (NPC damage and ewar are not
    /// alerts), the time an event waits before it alerts again, per event and (IDEAS P28) per severity.</summary>
    private void ApplyMonitorOptions()
    {
        NotesOn = S.ShowPointerNotes;
        _monitor.PveMode = S.PveMode;
        _monitor.IgnoreSmartbombDamage = S.IgnoreSmartbombDamage;
        _monitor.SetCooldown(S.AlertCooldown);
        if (S.SeverityCooldowns != null) _monitor.SetEventCooldowns(S.SeverityCooldowns);
        _monitor.SetSeverityCooldowns(LogMonitorService.SeverityWaits(S));
    }

    /// <summary>Whether an event is on for everyone or (IDEAS #31) for some group: App's ClientEventOn / MemoryOn / IdleOn / ShootingOn.</summary>
    public bool EventOn(string key) => SettingsUi.AlertFields.IsOn(S, key) || _profiles.OnForSomeone(key);

    /// <summary>App's LookForStragglers, FollowIdle and FollowShooting, twice a second on the UI thread: a member a jump
    /// wave left behind, a character that was working and stopped, or one that stopped shooting. A failure costs that
    /// look, never the timer.</summary>
    public void LookDerived(DateTime utcNow, IReadOnlyCollection<string> loggedIn)
    {
        _derived.Look(utcNow);
        LookEscalation(utcNow);
        try
        {
            if (!EventOn(IdleWatch.EventKey))
            {
                if (_idleWatch.Enabled) { _idleWatch.Enabled = false; _idleWatch.Forget(); }
            }
            else
            {
                _idleWatch.Enabled = true;
                foreach (var alert in _idleWatch.Check(utcNow, loggedIn, IdleWatch.Minutes(S)))
                    Raise(utcNow, alert.Character, IdleWatch.EventKey, IdleWatch.Severity, alert.Text);
            }
        }
        catch (Exception ex) { ErrorLog.Shared.Record(ex, "App", DateTime.Now); }
        try
        {
            if (!EventOn(ShootingWatch.EventKey))
            {
                _shootingWatch.Enabled = false;
            }
            else
            {
                _shootingWatch.Enabled = true;
                foreach (var alert in _shootingWatch.Check(utcNow, loggedIn, ShootingWatch.Seconds(S)))
                    Raise(utcNow, alert.Character, ShootingWatch.EventKey, ShootingWatch.Severity, alert.Text);
            }
        }
        catch (Exception ex) { ErrorLog.Shared.Record(ex, "App", DateTime.Now); }
    }

    /// <summary>App's LookAtMemory: is a client's memory high? (character, process, resident memory in MB) of each client.</summary>
    public void LookAtMemory(DateTime utcNow, IEnumerable<(string Character, int Pid, long RamMb)> clients)
    {
        try
        {
            if (!EventOn(MemoryWatch.EventKey)) { _memoryWatch.Forget(); return; }
            foreach (var alert in _memoryWatch.Check(utcNow, clients, MemoryOptions.Of(S)))
                Raise(utcNow, alert.Character, MemoryWatch.EventKey, MemoryWatch.Severity, alert.Text);
        }
        catch (Exception ex) { ErrorLog.Shared.Record(ex, "App", DateTime.Now); }
    }

    /// <summary>Raises an alert MultiPreview worked out itself ("Client ready", "Client not responding", ...), through the
    /// dispatcher and into the history, one try per alert (StragglerAlerts.Raise). On the UI thread.</summary>
    public void Raise(DateTime utcNow, string character, string alertType, string severity, string? text = null)
    {
        try { _derived.Raise(utcNow, character, alertType, severity, text); }
        catch (Exception ex) { ErrorLog.Shared.Record(ex, "App", DateTime.Now); }
    }

    private void FollowFolders()
    {
        var now = EveLogs.Folders(S);
        if (now == _folders) return;
        _folders = now;
        _monitor.Reconfigure(now.Chat, now.Game, S.EnableChatLogMonitoring && now.Chat.Length > 0, S.EnableGameLogMonitoring && now.Game.Length > 0);
        Console.WriteLine($"Logs: chat {(now.Chat.Length > 0 ? now.Chat : "not found")}; game {(now.Game.Length > 0 ? now.Game : "not found")}");
    }

    /// <summary>Applies the settings again after the player changed them: which events are on, the two log switches and
    /// folders, and whether the history is kept. Nothing that is being read is dropped.</summary>
    public void Reapply()
    {
        _monitor.SetSettings(S);
        ApplyMonitorOptions();
        _profiles.Apply(S, _monitor.SetEnabledAlertTypes);
        _groupSounds.Publish(S);
        var (chat, game) = EveLogs.Folders(S);
        _monitor.Reconfigure(chat, game, S.EnableChatLogMonitoring && chat.Length > 0, S.EnableGameLogMonitoring && game.Length > 0);
        _folders = (chat, game);
        _history.Enabled = _settings.LoadedSuccessfully && S.AlertHistoryEnabled;
        _history.KeepDays = S.AlertHistoryDays;   // App.xaml.cs: deletes nothing now; the next start keeps this many days
        FollowWays();
        FollowSnoozeFile();
    }

    /// <summary>With keeping on the snooze file holds what is snoozed now; with it off there is none. Not before the settings
    /// were read: a file that failed to load must not decide the switch.</summary>
    private void FollowSnoozeFile()
    {
        if (_settings.LoadedSuccessfully) _snoozeFile.Follow(S.KeepAlertSnoozes, _snoozes);
    }

    /// <summary>Tells the voice and the Discord way about the settings as they are now (after every change, as App does).</summary>
    private void FollowWays()
    {
        _spoken?.Follow(S.SpeakAlerts);
        _push?.Follow(S);
    }

    /// <summary>The player looked at this character's client: the voice forgets what it holds against saying that
    /// character's alerts again.</summary>
    public void Looked(string character) => _spoken?.Looked(character);

    /// <summary>The settings page's "Send a test message": one message now. Refused when no link can be read here.</summary>
    public Task<PushResult> TestPush() => _push?.TestAsync(S) ?? Task.FromResult(new PushResult(PushOutcome.Refused));

    /// <summary>What Discord last answered, or null before the first message.</summary>
    public PushStatus? PushStatus => _push?.Status;

    /// <summary>The voice the alerts are said with; the settings page lists its voices and tries them.</summary>
    public LinuxSpeaker Speaker { get; } = new(() => LocalizationService.CurrentLanguage);

    /// <summary>The voice said a sentence that came through: a run of failures that stopped it ends.</summary>
    public void VoiceAnswered() => _spoken?.VoiceAnswered();

    private void OnAlert(string character, string alertType, string severity)
    {
        var matched = _monitor.RaisingCustomText;
        var rule = CustomAlertTypes.Find(alertType)?.Name;
        var raised = DateTime.UtcNow;
        var outcome = AlertDispatcher.Dispatch(S, _targets, character, alertType, severity, raised, out bool soundHeld);
        if (outcome == AlertOutcome.Off || !_history.Enabled) return;
        _history.Record(AlertHistory.Entry(raised, character, alertType, severity,
            _monitor.GetCharacterSystem(character), outcome, rule, matched, soundHeld));
    }

    /// <summary>The event's name as the hub shows it: a custom rule's own name, else the built-in event's name.</summary>
    private static string EventName(string alertType) =>
        CustomAlertTypes.Find(alertType)?.Name is { Length: > 0 } name ? name : LocalizationService.Str("L.AlertEvt." + alertType, alertType);

    /// <summary>A desktop notification (notify-send, freedesktop notifications), for the severities the player
    /// chose to have toasts for. The text goes as arguments, never through a shell.</summary>
    private void Notify(string character, string alertType, string severity)
    {
        if (!SettingsUi.AlertFields.HubToast(S, severity)) return;
        var who = StreamerMask.Name(StreamerKind.Character, character);
        // "Left behind" says where the others went (AlertHub.PlaceLookup on Windows); streamer mode hides places.
        var body = LocalizationService.Str("L.S.Sev." + severity, severity);
        if (StreamerMask.Name(StreamerKind.System, _derived.PlaceOf(character, alertType)) is { Length: > 0 } place) body += " · " + place;
        // "Toasts last" (AlertToastDuration, the hub toast's seconds): how long the notification stays, where the desktop lets it.
        var args = new List<string> { "--app-name=EVE MultiPreview", "--urgency=" + (severity == "critical" ? "critical" : "normal"),
            "--expire-time=" + Math.Clamp(S.AlertToastDuration, 1, 120) * 1000 };
        if (!NotifyHasActions.Value)
        {
            Run("notify-send", [.. args, $"{who}: {EventName(alertType)}", body]);
            return;
        }
        // The Windows notification's two buttons (NotificationsWay): Switch to ‹character›, Snooze for 15 minutes. A click on
        // the notification itself ("default") switches too. notify-send waits for the answer and prints the button's key.
        args.Add("--wait");
        args.Add("--action=default=" + string.Format(LocalizationService.Str("L.Notify.Switch", "Switch to {0}"), who));
        args.Add("--action=switch=" + string.Format(LocalizationService.Str("L.Notify.Switch", "Switch to {0}"), who));
        args.Add("--action=nap=" + LocalizationService.Str("L.Notify.Snooze", "Snooze for 15 minutes"));
        args.Add($"{who}: {EventName(alertType)}");
        args.Add(body);
        _ = AnswerAsync(args, character, alertType);
    }

    /// <summary>How long a notification's buttons are listened for. One left open longer (a notification centre that keeps
    /// it) is let go: its notify-send is ended, and a click on it later does nothing.</summary>
    private static readonly TimeSpan AnswerLimit = TimeSpan.FromMinutes(10);

    private async Task AnswerAsync(List<string> args, string character, string alertType)
    {
        try
        {
            var start = new ProcessStartInfo("notify-send") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var a in args) start.ArgumentList.Add(a);
            using var p = Process.Start(start);
            if (p == null) return;
            _ = p.StandardError.ReadToEndAsync();
            using var limit = new CancellationTokenSource(AnswerLimit);
            string answer;
            try
            {
                answer = (await p.StandardOutput.ReadToEndAsync(limit.Token)).Trim();
                await p.WaitForExitAsync(limit.Token);
            }
            catch (OperationCanceledException)
            {
                try { p.Kill(); } catch { }
                return;
            }
            if (answer is "default" or "switch") Dispatcher.UIThread.Post(() => _switchTo(character));
            else if (answer == "nap")
                Dispatcher.UIThread.Post(() =>
                {
                    _snooze(character, alertType, AlertNotifications.SnoozeFor);
                    Say(string.Format(LocalizationService.Str("L.Snooze.Done", "Snoozed “{0}” for {1}"),
                        EventName(alertType), StreamerMask.Name(StreamerKind.Character, character)));
                });
        }
        catch (System.ComponentModel.Win32Exception) { }   // not installed
    }

    /// <summary>Whether this notify-send knows --action and --wait (libnotify 0.7.9 and later; an older one refuses the
    /// whole notification). Asked once.</summary>
    private static readonly Lazy<bool> NotifyHasActions = new(() =>
    {
        try
        {
            var start = new ProcessStartInfo("notify-send") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            start.ArgumentList.Add("--version");
            using var p = Process.Start(start);
            if (p == null) return false;
            var text = p.StandardOutput.ReadToEnd();
            if (!p.WaitForExit(2000)) return false;
            return NotifyVersionHasActions(text);
        }
        catch (System.ComponentModel.Win32Exception) { return false; }
    });

    /// <summary>"notify-send 0.8.3" → true; 0.7.8 and older, or text that is not a version, → false.</summary>
    public static bool NotifyVersionHasActions(string versionText)
    {
        var m = System.Text.RegularExpressions.Regex.Match(versionText, @"(\d+)\.(\d+)\.(\d+)");
        if (!m.Success) return false;
        var v = new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value));
        return v >= new Version(0, 7, 9);
    }

    /// <summary>When each character's event last played its sound (App.PlayAlertSound's _soundCooldowns), UTC.</summary>
    private readonly Dictionary<string, DateTime> _soundPlayed = new(StringComparer.Ordinal);

    /// <summary>The alert's sound file, as the Windows app picks it, played by the desktop's sound player. An event with a
    /// wait of its own (SoundCooldowns, Alerts › Sounds › Sound for each event) plays again for the same character only once
    /// that wait is over, as App.PlayAlertSound keys it: other characters' alerts each get their sound.</summary>
    /// <param name="volume">A repeat's volume (AlertEscalation.Volume); null for the alert itself, at the set volume.</param>
    /// <returns>App.PlayAlertSound's answer: played, later (do-not-disturb, the event's wait), or never (sounds off, no file).</returns>
    private SoundResult PlaySound(string character, string alertType, string severity, int? volume = null)
    {
        if (!S.EnableAlertSounds) return SoundResult.Never;
        if (_doNotDisturb.Silences(S, severity, DateTime.Now)) return SoundResult.Later;
        string key = $"sound_{character}_{alertType}";
        int wait = S.SoundCooldowns?.GetValueOrDefault(alertType, 0) ?? 0;
        var now = DateTime.UtcNow;
        lock (_soundPlayed)
        {
            if (wait > 0 && _soundPlayed.TryGetValue(key, out var last) && AlertSoundChoice.StillWaits(last, now, wait)) return SoundResult.Later;
        }
        // A group's own sound for the event (or for every event) comes first, as App.PlayAlertSound asks GroupSounds.
        if (AlertSoundChoice.FileToPlay(S, alertType, File.Exists, _groupSounds.For(character, alertType)) is not { } file || !File.Exists(file)) return SoundResult.Never;
        lock (_soundPlayed) _soundPlayed[key] = now;
        return PlayFile(file, volume ?? AlertEscalation.Volume(S.AlertSoundVolume, 0, false)) ? SoundResult.Played : SoundResult.Never;
    }

    // ── Escalation (IDEAS #29) ──

    private readonly AlertEscalation _escalation = new();
    private readonly AlertAttention _attention;
    private readonly Func<string, uint> _windowOf;
    private readonly Action<string, string, string> _flash;

    /// <summary>App's AlertTick for the repeats: is a repeat due for a critical alert that is still unseen? AlertEscalation
    /// decides it and what becomes of it; the repeat plays as the alert's own sound does (sounds on, the event's wait,
    /// do-not-disturb), louder each time, and the client's border flashes again. Asked twice a second from the app's
    /// half-second look (no timer of its own); with the repeats off it asks nothing and keeps nothing. On the UI thread.</summary>
    private void LookEscalation(DateTime utcNow)
    {
        var s = S;
        _escalation.Tick(s, utcNow,
            unseen: _attention.Unseen,
            // What ends a chain for good: the character is muted, the event is snoozed for it, its client is gone, or the
            // event was switched off (a rule of the player's own: off or deleted).
            quieted: (who, type) => Mutes.IsMuted(who) || _snoozes.IsSnoozed(who, type) || _windowOf(who) == 0 || !_profiles.StillOn(s, who, type),
            soundsHeld: () => _doNotDisturb.Silences(s, "critical", DateTime.Now),
            doNotDisturb: () => DoNotDisturbOn,
            play: (due, volume) => PlaySound(due.Alert.Character, due.Alert.EventKey, due.Alert.Severity, volume),
            failed: ex => ErrorLog.Shared.Record(ex, "App", DateTime.Now),
            flash: due => _flash(due.Alert.Character, due.Alert.Severity, due.Alert.EventKey));
    }

    /// <summary>Plays a sound file once at a volume (0–100) with the desktop's sound player (paplay, pw-play, else aplay at
    /// its own volume). False when there is no such file or no player. The settings window's Play button uses it too.</summary>
    public static bool PlayFile(string file, int volumePercent)
    {
        if (string.IsNullOrWhiteSpace(file) || !File.Exists(file)) return false;
        int volume = Math.Clamp(volumePercent, 0, 100);
        return Run("paplay", $"--volume={volume * 65536 / 100}", file)
            || Run("pw-play", $"--volume={volume / 100.0:0.00}", file)
            || Run("aplay", "-q", file);
    }

    /// <summary>Starts <paramref name="program"/> with these arguments, no shell, no window. False when it isn't installed.</summary>
    private static bool Run(string program, params string[] args)
    {
        try
        {
            var start = new ProcessStartInfo(program) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var a in args) start.ArgumentList.Add(a);
            using var p = Process.Start(start);
            return p != null;
        }
        catch (System.ComponentModel.Win32Exception) { return false; }   // not installed
    }

    public void Dispose()
    {
        _monitor.Stop();
        _spoken?.Stop();
        _push?.Stop();
        _idle.Dispose();
        _history.Dispose();
    }
}
