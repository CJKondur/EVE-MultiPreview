using System.Text.Json;
using System.Text.Json.Serialization;

namespace EveMultiPreview.Models;

/// <summary>
/// Root model that matches the AHK JSON structure EXACTLY.
/// Used as an intermediate format for deserialization/serialization.
/// </summary>
public class AhkConfigRoot
{
    [JsonPropertyName("EveManager")]
    [JsonConverter(typeof(AhkEveManagerConverter))]
    public AhkEveManager? EveManager { get; set; }

    [JsonPropertyName("_Profiles")]
    public Dictionary<string, AhkProfile> Profiles { get; set; } = new()
    {
        ["Default"] = new AhkProfile()
    };

    [JsonPropertyName("global_Settings")]
    public AhkGlobalSettings GlobalSettings { get; set; } = new();

    // ── Conversion: AhkConfigRoot → AppSettings ────────────────────

    public AppSettings ToAppSettings()
    {
        var s = new AppSettings();
        var g = GlobalSettings;

        // ── Global Settings ─────────────────────────────────────────
        s.ThumbnailStartLocation = g.ThumbnailStartLocation ?? new ThumbnailRect { X = 20, Y = 20, Width = 280, Height = 180 };
        s.ThumbnailMinimumSize = g.ThumbnailMinimumSize ?? new ThumbnailSize { Width = 100, Height = 60 };
        s.ThumbnailMinimumSizeEnabled = g.ThumbnailMinimumSizeEnabled != 0;
        s.ThumbnailSnap = g.ThumbnailSnap != 0;
        s.ThumbnailSnapDistance = g.ThumbnailSnapDistance;
        s.ThumbnailGutter = g.ThumbnailGutter;
        s.ThumbnailStartHorizontal = g.ThumbnailStartHorizontal != 0;
        s.ConfineDragsToMonitor = g.ConfineDragsToMonitor != 0;
        s.ThumbnailBackgroundColor = g.ThumbnailBackgroundColor ?? "0x57504e";
        s.ColorBlindMode = g.ColorBlindMode != 0;
        s.ColorBlindSavedColors = g.ColorBlindSavedColors ?? "";
        s.GlobalHotkeys = g.GlobalHotkeys != 0;
        s.HotkeyWildcardModifiers = g.HotkeyWildcardModifiers != 0;
        s.PropagateHeldModifiers = g.PropagateHeldModifiers != 0;
        s.PropagateHeldKeys = g.PropagateHeldKeys != 0;
        s.HideHeldKeysOnSwitch = g.HideHeldKeysOnSwitch != 0;
        s.HideHotkeyKeystrokes = g.HideHotkeyKeystrokes != 0;
        s.CtrlClickAction = Math.Clamp(g.CtrlClickAction, 0, 2);
        s.ShiftClickAction = Math.Clamp(g.ShiftClickAction, 0, 2);
        s.SuspendHotkey = g.SuspendHotkeysHotkey ?? "";
        s.ClickThroughHotkey = g.ClickThroughHotkey ?? "";
        s.HideShowThumbnailsHotkey = g.HideShowThumbnailsHotkey ?? "";
        s.HidePrimaryHotkey = g.HidePrimaryHotkey ?? "";
        s.HideSecondaryHotkey = g.HideSecondaryHotkey ?? "";
        s.HideShowCropsHotkey = g.HideShowCropsHotkey ?? "";
        s.ProfileCycleForwardHotkey = g.ProfileCycleForwardHotkey ?? "";
        s.ProfileCycleBackwardHotkey = g.ProfileCycleBackwardHotkey ?? "";
        s.LockPositionsHotkey = g.LockPositionsHotkey ?? "";
        s.GlobalCycleForwardHotkey = g.GlobalCycleForwardHotkey ?? "";
        s.GlobalCycleBackwardHotkey = g.GlobalCycleBackwardHotkey ?? "";
        s.UndoLayoutHotkey = g.UndoLayoutHotkey ?? "";
        s.RedoLayoutHotkey = g.RedoLayoutHotkey ?? "";
        s.CloseAllClientsHotkey = g.CloseAllClientsHotkey ?? "";
        s.MuteAllClientsHotkey = g.MuteAllClientsHotkey ?? "";
        s.UnmuteAllClientsHotkey = g.UnmuteAllClientsHotkey ?? "";
        s.PreviousClientHotkey = g.PreviousClientHotkey ?? "";
        s.GoToLastAlertHotkey = g.GoToLastAlertHotkey ?? "";
        s.HideStatsOnLostFocus = g.HideStatsOnLostFocus != 0;
        s.IncludeLoginScreensInCycle = g.IncludeLoginScreensInCycle != 0;
        s.CycleOnlySameSystem = g.CycleOnlySameSystem != 0;
        s.CycleOnlyAlerting = g.CycleOnlyAlerting != 0;
        s.CycleSkipMuted = g.CycleSkipMuted != 0;
        s.ShowSessionTimer = g.ShowSessionTimer != 0;
        s.ShowSystemName = g.ShowSystemName != 0;
        s.PreferredMonitor = g.PreferredMonitor;
        s.LockPositions = g.LockPositions != 0;
        s.HideActiveThumbnail = g.HideActiveThumbnail != 0;
        s.HideThumbnailsWithOneClient = g.HideThumbnailsWithOneClient != 0;
        s.IndividualThumbnailResize = g.IndividualThumbnailResize != 0;
        s.LockResizeAspect = g.LockResizeAspect != 0;
        s.AutoLayoutOnMonitorChange = g.AutoLayoutOnMonitorChange != 0;
        s.StreamerMode = g.StreamerMode != 0;
        s.ThumbnailTextTemplate = Services.TextTemplate.Clean(g.ThumbnailTextTemplate);   // bounded: a hand-edited file can't make it long
        s.ResizeThumbnailsOnHover = g.ResizeThumbnailsOnHover != 0;
        s.HoverScale = UsableHoverScale(g.HoverScale);
        s.CycleDelayMs = g.CycleDelayMs;
        s.DotlanJumpCalibration = Math.Clamp(g.DotlanJumpCalibration, 0, 5);
        s.CycleWhileHeld = g.CycleWhileHeld != 0;
        s.MinimizeDelay = g.MinimizeDelay;
        s.SimpleMode = g.SimpleMode != 0;
        s.UseLegacySettingsWindow = g.UseLegacySettingsWindow != 0;
        s.SettingsHelpOpen = g.SettingsHelpOpen != 0;
        s.UiStyle = g.UiStyle ?? AppSettings.DefaultUiStyle;   // a written null is a missing key; "" and unknown ids are kept
        s.UiStyleFollowContrast = g.UiStyleFollowContrast != 0;
        s.UiStyleFollowWindows = g.UiStyleFollowWindows != 0;
        s.SetupCompleted = true; // Always bypass the First-Run wizard for migrated AHK users
        // StartupSettings: clamp to known values; unknown/missing → Off
        s.StartupSettings = g.StartupSettings switch
        {
            1 => StartupSettingsMode.Open,
            2 => StartupSettingsMode.OpenMinimized,
            _ => StartupSettingsMode.Off,
        };
        s.LastUsedProfile = g.LastUsedProfile ?? "Default";
        s.EnableKeyBlockGuard = g.EnableKeyBlockGuard != 0;

        s.EnableDebugLogging_Injection = g.EnableDebugLogging_Injection != 0;
        s.EnableDebugLogging_Cycling = g.EnableDebugLogging_Cycling != 0;
        s.EnableDebugLogging_WindowHooks = g.EnableDebugLogging_WindowHooks != 0;
        s.EnableDebugLogging_DWM = g.EnableDebugLogging_DWM != 0;
        s.EnableDebugLogging_Alerts = g.EnableDebugLogging_Alerts != 0;

        // Alert settings (PveMode / EnlargeOnAlert* move onto each profile below — #124)

        s.EnableAlertSounds = g.EnableAlertSounds != 0;
        s.AlertSoundVolume = g.AlertSoundVolume;
        s.DoNotDisturbHotkey = g.DoNotDisturbHotkey ?? "";
        s.QuietHoursEnabled = g.QuietHoursEnabled != 0;
        s.QuietHoursFrom = g.QuietHoursFrom ?? "23:00";
        s.QuietHoursTo = g.QuietHoursTo ?? "07:00";
        s.DoNotDisturbCriticalPlays = g.DoNotDisturbCriticalPlays != 0;
        s.EscalationEnabled = g.EscalationEnabled != 0;
        s.EscalationAfterSeconds = g.EscalationAfterSeconds;
        s.EscalationRepeats = g.EscalationRepeats;
        s.StragglerWaitSeconds = g.StragglerWaitSeconds;
        s.SpeakAlerts = g.SpeakAlerts != 0;
        s.SpeakAlertsFrom = g.SpeakAlertsFrom;
        s.SpeechVolume = g.SpeechVolume;
        s.SpeechVoices = g.SpeechVoices ?? "";
        s.WindowsNotifications = g.WindowsNotifications != 0;
        s.WindowsNotificationsFrom = g.WindowsNotificationsFrom;
        s.GroupAlertProfiles = g.GroupAlertProfiles ?? "";
        // Keep global values for seeding profiles that predate per-profile keys (#124).
        bool globalPve = g.PVEMode != 0;
        bool globalEnlarge = g.EnlargeOnAlert != 0;
        int globalEnlargeFrom = g.EnlargeOnAlertFrom;
        int globalEnlargePercent = g.EnlargeOnAlertPercent;
        int globalEnlargeSeconds = g.EnlargeOnAlertSeconds;
        s.GroupAlertSounds = g.GroupAlertSounds ?? "";
        s.DpsAlertThreshold = g.DpsAlertThreshold;
        s.DpsAlertSeconds = g.DpsAlertSeconds;
        s.RepsStoppedSeconds = g.RepsStoppedSeconds;
        s.StoppedShootingSeconds = g.StoppedShootingSeconds;
        s.PushAlerts = g.PushAlerts != 0;
        s.PushAlertsFrom = g.PushAlertsFrom;
        s.PushMention = g.PushMention;
        s.PushOnlyWhenAway = g.PushOnlyWhenAway != 0;
        s.PushDiscordWebhook = g.PushDiscordWebhook ?? "";
        s.KeepPcAwake = g.KeepPcAwake != 0;
        s.ShowPointerNotes = g.ShowPointerNotes != 0;
        s.ExitWhenSettingsClosed = g.ExitWhenSettingsClosed != 0;
        s.MinimizeToTray = g.MinimizeToTray != 0;
        s.DropClientFullscreen = g.DropClientFullscreen != 0;
        s.MemoryAlertMb = g.MemoryAlertMb;
        s.MemoryGrowthMb = g.MemoryGrowthMb;
        s.MemoryGrowthMinutes = g.MemoryGrowthMinutes;
        s.HotkeySheetHotkey = g.HotkeySheetHotkey ?? "";
        s.DowntimeWarnings = g.DowntimeWarnings != 0;
        s.TranquilityBackUp = g.TranquilityBackUp != 0;
        s.ClientNotRespondingBadge = g.ClientNotRespondingBadge != 0;
        s.ClientDisconnectedBadge = g.ClientDisconnectedBadge != 0;
        s.DisconnectedSeconds = g.DisconnectedSeconds;
        s.IdleAlertMinutes = g.IdleAlertMinutes;
        s.FocusModeHotkey = g.FocusModeHotkey ?? "";
        s.FocusModeGroup = g.FocusModeGroup ?? "";
        s.FocusModeShowAlerts = g.FocusModeShowAlerts != 0;
        s.AutoSelectProfile = g.AutoSelectProfile != 0;
        s.AcceptCommands = g.AcceptCommands != 0;
        s.AcceptCommandsUnelevated = g.AcceptCommandsUnelevated != 0;
        s.AllowPairingRequests = (g.AllowPairingRequests ?? 1) != 0;   // Plan 39 Ruling 24: absent (an older file) or null is on
        s.OpenSettingsHotkey = g.OpenSettingsHotkey ?? "";
        s.CommandPaletteHotkey = g.CommandPaletteHotkey ?? "";
        s.TrackPlaytime = g.TrackPlaytime != 0;
        s.NameBarMode = g.NameBarMode != 0;
        s.GamepadEnabled = g.GamepadEnabled != 0;
        s.GamepadBindings = g.GamepadBindings ?? "";
        s.AlertOpacityPercent = g.AlertOpacityPercent;
        s.AlertBorderThickness = g.AlertBorderThickness >= 0 ? g.AlertBorderThickness : 3;   // 0 = no band (#138)
        s.AlertCooldown = g.AlertCooldown;
        s.AlertCooldownBySeverity = g.AlertCooldownBySeverity != 0;
        s.AlertCooldownCritical = g.AlertCooldownCritical;
        s.AlertCooldownWarning = g.AlertCooldownWarning;
        s.AlertCooldownInfo = g.AlertCooldownInfo;
        s.AlertSoundFile = g.AlertSoundFile ?? "";
        s.AlertFlashColor = g.AlertFlashColor ?? "0xff0000";
        s.CycleWrapSoundEnabled = g.CycleWrapSoundEnabled != 0;
        s.CycleWrapSoundFile = g.CycleWrapSoundFile ?? "";
        s.AlertHubEnabled = g.AlertHubEnabled != 0; // 0 for missing/new configs, 1 when user enables
        s.AlertHubX = g.AlertHubX;
        s.AlertHubY = g.AlertHubY;
        s.AlertToastDirection = g.AlertToastDirection;
        s.AlertToastDuration = g.AlertToastDuration;
        s.AlertHubAutoHide = g.AlertHubAutoHide != 0;
        s.AlertHubAutoHideSeconds = g.AlertHubAutoHideSeconds > 0 ? g.AlertHubAutoHideSeconds : 5;
        s.SuppressAlertHubToastForActiveClient = g.SuppressAlertHubToastForActiveClient != 0;
        s.MuteActiveClientAlerts = g.MuteActiveClientAlerts != 0;
        s.AlertHistoryEnabled = g.AlertHistoryEnabled != 0;
        s.AlertHistoryDays = g.AlertHistoryDays > 0 ? g.AlertHistoryDays : 30;   // 0 or less never means "keep nothing"
        s.KeepAlertSnoozes = g.KeepAlertSnoozes != 0;

        // Dicts
        s.AlertColors = g.AlertColors ?? new();
        s.AlertSounds = g.AlertSounds ?? new();
        s.SoundCooldowns = g.SoundCooldowns ?? new();
        s.SeverityColors = g.SeverityColors ?? new();
        s.SeverityCooldowns = g.SeverityCooldowns ?? new();
        s.SeverityFlashRates = g.SeverityFlashRates ?? new();
        s.SeverityTrayNotify = ConvertIntDictToBoolDict(g.SeverityTrayNotify);
        s.EnabledAlertTypes = ConvertIntDictToBoolDict(g.EnabledAlertTypes);
        s.BadgeOnThumbnailAlertTypes = ConvertIntDictToBoolDict(g.BadgeOnThumbnailAlertTypes);
        s.AlertSolidBorder = ConvertIntDictToBoolDict(g.AlertSolidBorder);
        s.AlertDurations = g.AlertDurations ?? new();
        s.ShowAlertTextOnThumbnails = g.ShowAlertTextOnThumbnails != 0;
        s.AlertTextPosition = string.IsNullOrWhiteSpace(g.AlertTextPosition) ? "Bottom" : g.AlertTextPosition;
        s.StaticThumbnails = g.StaticThumbnails != 0;
        s.ShowAlertBadgeOnThumbnails = g.ShowAlertBadgeOnThumbnails != 0;
        s.CustomColorPalette = g.CustomColorPalette;
        s.SuspendThumbnailsWhenBackground = g.SuspendThumbnailsWhenBackground != 0;
        s.CycleExclusionBadgePosition = g.CycleExclusionBadgePosition ?? "TopLeft";

        // Log monitoring
        s.EnableChatLogMonitoring = g.EnableChatLogMonitoring != 0;
        s.EnableGameLogMonitoring = g.EnableGameLogMonitoring != 0;
        s.ChatLogDirectory = g.ChatLogDirectory ?? "";
        s.GameLogDirectory = g.GameLogDirectory ?? "";

        // Stats
        s.StatOverlayEnabled = g.StatOverlayEnabled != 0;
        s.StatOverlayFontSize = g.StatOverlayFontSize;
        s.StatOverlayOpacity = g.StatOverlayOpacity;
        s.StatOverlayBgColor = g.StatOverlayBgColor ?? "#1a1a2e";
        s.StatOverlayTextColor = g.StatOverlayTextColor ?? "#00FF88";
        s.StatOverlayBgOpacity = g.StatOverlayBgOpacity;
        s.StatOverlayAnchor = string.IsNullOrWhiteSpace(g.StatOverlayAnchor) ? "TopLeft" : g.StatOverlayAnchor;
        s.StatOverlayShowName = g.StatOverlayShowName != 0;
        s.StatLoggingEnabled = g.StatLogEnabled != 0;
        s.StatLogDirectory = g.StatLogPath ?? "";
        s.StatLogRetentionDays = g.StatLogRetentionDays;
        s.StatsExcludeNpcDamage = g.StatsExcludeNpcDamage != 0;
        s.PerCharacterStats = ConvertStatOverlayConfig(g.StatOverlayConfig);
        s.StatWindowPositions = g.StatWindowPositions ?? new();

        // Global stat metrics: prefer the canonical bitmask, fall back to migrating legacy category flags.
        if (g.GlobalStatMetrics.HasValue)
        {
            s.GlobalStatMetrics = (StatMetrics)(uint)g.GlobalStatMetrics.Value;
        }
        else
        {
            var m = StatMetrics.None;
            if (g.ShowDpsOverlay     is int dv && dv != 0) m |= StatMetrics.DpsMask;
            if (g.ShowLogiOverlay    is int lv && lv != 0) m |= StatMetrics.LogiMask;
            if (g.ShowMiningOverlay  is int mv && mv != 0) m |= StatMetrics.MineMask;
            if (g.ShowRattingOverlay is int rv && rv != 0) m |= StatMetrics.RatMask & ~StatMetrics.TipsAll;   // the all-accounts number (#134) is new: not turned on for an old file
            if (g.IncludeNpcDamage   is int nv && nv != 0) m |= StatMetrics.IncludeNpc;
            s.GlobalStatMetrics = m;
        }

        // RTSS
        s.RtssEnabled = g.RTSS_Enabled != 0;
        s.RtssFpsLimit = g.RTSS_IdleFPS;
        s.ShowRtssFps = g.RTSS_ShowFPS != 0;
        s.FpsOverlayMarginX = g.FpsOverlayMarginX;
        s.FpsOverlayMarginY = g.FpsOverlayMarginY;
        s.FpsOverlayTextSize = g.FpsOverlayTextSize;

        // Char select
        s.Language = g.Language ?? "";
        s.CharSelectCyclingEnabled = g.CharSelectCyclingEnabled != 0;
        s.CharSelectForwardHotkey = g.CharSelectForwardHotkey ?? "";
        s.CharSelectBackwardHotkey = g.CharSelectBackwardHotkey ?? "";

        // Under Fire Indicator
        s.EnableUnderFireIndicator = g.EnableUnderFireIndicator != 0;
        s.UnderFireTimeoutSeconds = g.UnderFireTimeoutSeconds;

        // Process monitor
        s.ShowProcessStats = g.ShowProcessStats != 0;
        s.ProcessStatsTextSize = g.ProcessStatsTextSize.ToString();

        // Thumbnail annotations
        s.ThumbnailAnnotations = g.ThumbnailAnnotations ?? new();
        s.ThumbnailLabelStyles = g.ThumbnailLabelStyles ?? new();

        // Quick-Switch Wheel
        s.QuickSwitchHotkey = g.QuickSwitchHotkey ?? "";
        s.QuickSwitchCardOrder = g.QuickSwitchCardOrder ?? new();

        // Settings window
        s.SettingsWindowWidth = g.SettingsWindowWidth;
        s.SettingsWindowHeight = g.SettingsWindowHeight;
        s.SettingsUiFontSize = g.SettingsUiFontSize;
        s.ReceivePreReleaseUpdates = g.ReceivePreReleaseUpdates != 0;
        s.CheckForUpdatesOnStartup = g.CheckForUpdatesOnStartup != 0;
        s.ShowBroadcastKeyHud = g.ShowBroadcastKeyHud != 0;
        s.BroadcastHudX = g.BroadcastHudX;
        s.BroadcastHudY = g.BroadcastHudY;
        s.AutoSoloClientAudio = g.AutoSoloClientAudio != 0;
        s.MuteAllClientAudioWhenNoneActive = g.MuteAllClientAudioWhenNoneActive != 0;

        // Eve Manager
        s.EveManagerUseESI = g.EveManagerUseESI != 0;
        s.EveBackupDir = g.EveBackupDir ?? "";
        s.EveSettingsDir = g.EveSettingsDir ?? "";
        s.AccountCharacterMap = g.AccountCharacterMap ?? new();
        s.AccountLabels = g.AccountLabels ?? new();

        // EveManager pass-through
        s.EveManager = EveManager;

        // ── Profiles ────────────────────────────────────────────────
        s.Profiles = new();
        foreach (var (name, ahkProfile) in Profiles)
        {
            var profile = new Profile();

            // Direct per-profile data
            profile.ThumbnailPositions = ahkProfile.ThumbnailPositions ?? new();
            profile.ClientPositions = ahkProfile.ClientPossitions ?? new();
            profile.Hotkeys = ConvertHotkeyArray(ahkProfile.Hotkeys);
            profile.HotkeyGroups = ahkProfile.HotkeyGroups ?? new();
            // #138: a profile without a list of its own takes a copy of the shared one.
            profile.ThumbnailGroups = ahkProfile.ThumbnailSettings?.ColourGroups
                ?? (g.ThumbnailGroups ?? new()).Select(x => new ThumbnailGroup { Name = x.Name, Color = x.Color, Members = new(x.Members ?? new()) }).ToList();
            profile.SecondaryThumbnails = ahkProfile.SecondaryThumbnails ?? new();
            profile.ThumbnailVisibility = ahkProfile.ThumbnailVisibility ?? new();
            profile.Groups = ahkProfile.Groups ?? new();
            profile.DontMinimizeClients = ahkProfile.ClientSettings?.DontMinimizeClients ?? new();

            // Thumbnail Settings (per-profile sub-object → flat profile fields)
            var ts = ahkProfile.ThumbnailSettings;
            if (ts != null)
            {
                profile.AppliedLayoutPreset = ts.AppliedLayoutPreset ?? "";
                profile.AutoSelectCharacters = ts.AutoSelectCharacters ?? "";
                profile.CycleOrder = EveMultiPreview.Services.AutoProfile.Characters(ts.CycleOrder).ToList();
                profile.ShowAllColoredBorders = ts.ShowAllColoredBorders != 0;
                profile.AutoCharacterBorders = ts.AutoCharacterBorders != 0;
                profile.ThumbnailCornerRadius = Math.Clamp(ts.ThumbnailCornerRadius, 0, Profile.MaxCornerRadius);   // a hand-edited file is held to the card's range
                profile.HideThumbnailsOnLostFocus = ts.HideThumbnailsOnLostFocus != 0;
                profile.ShowThumbnailsAlwaysOnTop = ts.ShowThumbnailsAlwaysOnTop != 0;
                profile.KeepThumbnailsAboveClients = ts.KeepThumbnailsAboveClients != 0;
                profile.ThumbnailOpacity = ts.ThumbnailOpacity;
                profile.OpacityOnHover = ts.OpacityOnHover != 0;
                profile.ClientHighlightBorderThickness = ts.ClientHighligtBorderthickness;
                profile.ClientHighlightColor = ts.ClientHighligtColor ?? "#E36A0D";
                profile.ShowClientHighlightBorder = ts.ShowClientHighlightBorder != 0;
                profile.HighlightOverridesGroupColor = ts.HighlightOverridesGroupColor != 0;
                profile.ThumbnailTextFont = ts.ThumbnailTextFont ?? "Gill Sans MT";
                profile.ThumbnailTextSize = ts.ThumbnailTextSize.ToString();
                profile.ThumbnailTextColor = ts.ThumbnailTextColor ?? "#FAC57A";
                profile.ShowThumbnailTextOverlay = ts.ShowThumbnailTextOverlay != 0;
                profile.ThumbnailTextMargins = ts.ThumbnailTextMargins ?? new ThumbnailMargins { X = 5, Y = 5 };
                profile.InactiveClientBorderThickness = ts.InactiveClientBorderthickness;
                profile.InactiveClientBorderColor = ts.InactiveClientBorderColor ?? "#8A8A8A";
                profile.NotLoggedInIndicator = ts.NotLoggedInIndicator ?? "text";
                profile.NotLoggedInColor = ts.NotLoggedInColor ?? "#555555";
                // Per-profile PvE / enlarge (#124): profile keys win; older files seed from global_Settings.
                profile.PveMode = ts.PVEMode.HasValue ? ts.PVEMode.Value != 0 : globalPve;
                profile.IgnoreSmartbombDamage = ts.IgnoreSmartbombDamage != 0;
                profile.EnlargeOnAlert = ts.EnlargeOnAlert.HasValue ? ts.EnlargeOnAlert.Value != 0 : globalEnlarge;
                profile.EnlargeOnAlertFrom = ts.EnlargeOnAlertFrom ?? globalEnlargeFrom;
                profile.EnlargeOnAlertPercent = ts.EnlargeOnAlertPercent ?? globalEnlargePercent;
                profile.EnlargeOnAlertSeconds = ts.EnlargeOnAlertSeconds ?? globalEnlargeSeconds;
            }
            else
            {
                profile.PveMode = globalPve;
                profile.EnlargeOnAlert = globalEnlarge;
                profile.EnlargeOnAlertFrom = globalEnlargeFrom;
                profile.EnlargeOnAlertPercent = globalEnlargePercent;
                profile.EnlargeOnAlertSeconds = globalEnlargeSeconds;
            }

            // Client Settings (per-profile sub-object)
            var cs = ahkProfile.ClientSettings;
            if (cs != null)
            {
                profile.MinimizeInactiveClients = cs.MinimizeInactiveClients != 0;
                profile.AlwaysMaximize = cs.AlwaysMaximize != 0;
                profile.TrackClientPositions = cs.TrackClientPossitions != 0;
                profile.ClientPositionMode = cs.ClientPositionMode;
                profile.ClientPositionX = cs.ClientPositionX;
                profile.ClientPositionY = cs.ClientPositionY;
                profile.ClientCoverTaskbar = cs.ClientCoverTaskbar != 0;
                profile.ClientSlots = cs.ClientSlots ?? new();
                profile.DefaultClientSlotId = cs.DefaultClientSlotId ?? "";
                profile.ClientSlotExcluded = cs.ClientSlotExcluded ?? new();
                profile.ClientSlotsResize = cs.ClientSlotsResize != 0;
            }

            // Custom Colors (per-profile sub-object with parallel arrays)
            var cc = ahkProfile.CustomColors;
            if (cc != null)
            {
                profile.CustomColorsActive = cc.cColorActive != 0;
                profile.CustomColors = ConvertParallelArrayColors(cc.cColors);
            }

            // Performance Settings
            var ps = ahkProfile.PerformanceSettings;
            if (ps != null)
            {
                profile.ManageAffinity = ps.ManageAffinity != 0;
                profile.AutoBalanceCores = ps.AutoBalanceCores != 0;
                profile.PerClientCores = ps.PerClientCores ?? new();
            }

            // Crops (per-profile)
            profile.CropEnabled = ahkProfile.CropEnabled != 0;
            profile.KeepCropsAlwaysOnTop = ahkProfile.KeepCropsAlwaysOnTop != 0;
            profile.Crops = ahkProfile.Crops ?? new();
            profile.PerClientAudioVolume = ahkProfile.PerClientAudioVolume ?? new();

            s.Profiles[name] = profile;
        }

        return s;
    }

    // ── Conversion: AppSettings → AhkConfigRoot ────────────────────

    public static AhkConfigRoot FromAppSettings(AppSettings s)
    {
        var root = new AhkConfigRoot();
        var g = root.GlobalSettings;

        // ── Global Settings ─────────────────────────────────────────
        g.ThumbnailStartLocation = s.ThumbnailStartLocation;
        g.ThumbnailMinimumSize = s.ThumbnailMinimumSize;
        g.ThumbnailMinimumSizeEnabled = s.ThumbnailMinimumSizeEnabled ? 1 : 0;
        g.ThumbnailSnap = s.ThumbnailSnap ? 1 : 0;
        g.ThumbnailSnapDistance = s.ThumbnailSnapDistance;
        g.ThumbnailGutter = s.ThumbnailGutter;
        g.ThumbnailStartHorizontal = s.ThumbnailStartHorizontal ? 1 : 0;
        g.ConfineDragsToMonitor = s.ConfineDragsToMonitor ? 1 : 0;
        g.ThumbnailBackgroundColor = s.ThumbnailBackgroundColor;
        g.ColorBlindMode = s.ColorBlindMode ? 1 : 0;
        g.ColorBlindSavedColors = s.ColorBlindSavedColors;
        g.GlobalHotkeys = s.GlobalHotkeys ? 1 : 0;
        g.HotkeyWildcardModifiers = s.HotkeyWildcardModifiers ? 1 : 0;
        g.PropagateHeldModifiers = s.PropagateHeldModifiers ? 1 : 0;
        g.PropagateHeldKeys = s.PropagateHeldKeys ? 1 : 0;
        g.HideHeldKeysOnSwitch = s.HideHeldKeysOnSwitch ? 1 : 0;
        g.HideHotkeyKeystrokes = s.HideHotkeyKeystrokes ? 1 : 0;
        g.CtrlClickAction = s.CtrlClickAction;
        g.ShiftClickAction = s.ShiftClickAction;
        g.SuspendHotkeysHotkey = s.SuspendHotkey;
        g.ClickThroughHotkey = s.ClickThroughHotkey;
        g.HideShowThumbnailsHotkey = s.HideShowThumbnailsHotkey;
        g.HidePrimaryHotkey = s.HidePrimaryHotkey;
        g.HideSecondaryHotkey = s.HideSecondaryHotkey;
        g.HideShowCropsHotkey = s.HideShowCropsHotkey;
        g.ProfileCycleForwardHotkey = s.ProfileCycleForwardHotkey;
        g.ProfileCycleBackwardHotkey = s.ProfileCycleBackwardHotkey;
        g.LockPositionsHotkey = s.LockPositionsHotkey;
        g.GlobalCycleForwardHotkey = s.GlobalCycleForwardHotkey;
        g.GlobalCycleBackwardHotkey = s.GlobalCycleBackwardHotkey;
        g.UndoLayoutHotkey = s.UndoLayoutHotkey;
        g.RedoLayoutHotkey = s.RedoLayoutHotkey;
        g.CloseAllClientsHotkey = s.CloseAllClientsHotkey;
        g.MuteAllClientsHotkey = s.MuteAllClientsHotkey;
        g.UnmuteAllClientsHotkey = s.UnmuteAllClientsHotkey;
        g.PreviousClientHotkey = s.PreviousClientHotkey;
        g.GoToLastAlertHotkey = s.GoToLastAlertHotkey;
        g.HideStatsOnLostFocus = s.HideStatsOnLostFocus ? 1 : 0;
        g.IncludeLoginScreensInCycle = s.IncludeLoginScreensInCycle ? 1 : 0;
        g.CycleOnlySameSystem = s.CycleOnlySameSystem ? 1 : 0;
        g.CycleOnlyAlerting = s.CycleOnlyAlerting ? 1 : 0;
        g.CycleSkipMuted = s.CycleSkipMuted ? 1 : 0;
        g.ShowSessionTimer = s.ShowSessionTimer ? 1 : 0;
        g.ShowSystemName = s.ShowSystemName ? 1 : 0;
        g.PreferredMonitor = s.PreferredMonitor;
        g.LockPositions = s.LockPositions ? 1 : 0;
        g.HideActiveThumbnail = s.HideActiveThumbnail ? 1 : 0;
        g.HideThumbnailsWithOneClient = s.HideThumbnailsWithOneClient ? 1 : 0;
        g.IndividualThumbnailResize = s.IndividualThumbnailResize ? 1 : 0;
        g.LockResizeAspect = s.LockResizeAspect ? 1 : 0;
        g.AutoLayoutOnMonitorChange = s.AutoLayoutOnMonitorChange ? 1 : 0;
        g.StreamerMode = s.StreamerMode ? 1 : 0;
        g.ThumbnailTextTemplate = Services.TextTemplate.Clean(s.ThumbnailTextTemplate);
        g.ResizeThumbnailsOnHover = s.ResizeThumbnailsOnHover ? 1 : 0;
        g.HoverScale = UsableHoverScale(s.HoverScale);
        g.CycleDelayMs = s.CycleDelayMs;
        g.DotlanJumpCalibration = s.DotlanJumpCalibration;   // clamped where read: the card, the load, LookupLinks.DotlanRange
        g.CycleWhileHeld = s.CycleWhileHeld ? 1 : 0;
        g.MinimizeDelay = s.MinimizeDelay;
        g.SimpleMode = s.SimpleMode ? 1 : 0;
        g.UseLegacySettingsWindow = s.UseLegacySettingsWindow ? 1 : 0;
        g.SettingsHelpOpen = s.SettingsHelpOpen ? 1 : 0;
        g.UiStyle = s.UiStyle;
        g.UiStyleFollowContrast = s.UiStyleFollowContrast ? 1 : 0;
        g.UiStyleFollowWindows = s.UiStyleFollowWindows ? 1 : 0;
        g.SetupCompleted = s.SetupCompleted ? 1 : 0;
        g.StartupSettings = (int)s.StartupSettings;
        g.LastUsedProfile = s.LastUsedProfile;
        g.EnableKeyBlockGuard = s.EnableKeyBlockGuard ? 1 : 0;

        g.EnableDebugLogging_Injection = s.EnableDebugLogging_Injection ? 1 : 0;
        g.EnableDebugLogging_Cycling = s.EnableDebugLogging_Cycling ? 1 : 0;
        g.EnableDebugLogging_WindowHooks = s.EnableDebugLogging_WindowHooks ? 1 : 0;
        g.EnableDebugLogging_DWM = s.EnableDebugLogging_DWM ? 1 : 0;
        g.EnableDebugLogging_Alerts = s.EnableDebugLogging_Alerts ? 1 : 0;

        // Alert

        // PVEMode / EnlargeOnAlert* live only on each profile now (#124). Left at defaults on
        // global_Settings so a scalar settings edit does not also rewrite the legacy keys.
        g.PVEMode = 0;
        g.EnableAlertSounds = s.EnableAlertSounds ? 1 : 0;
        g.AlertSoundVolume = s.AlertSoundVolume;
        g.DoNotDisturbHotkey = s.DoNotDisturbHotkey;
        g.QuietHoursEnabled = s.QuietHoursEnabled ? 1 : 0;
        g.QuietHoursFrom = s.QuietHoursFrom;
        g.QuietHoursTo = s.QuietHoursTo;
        g.DoNotDisturbCriticalPlays = s.DoNotDisturbCriticalPlays ? 1 : 0;
        g.EscalationEnabled = s.EscalationEnabled ? 1 : 0;
        g.EscalationAfterSeconds = s.EscalationAfterSeconds;
        g.EscalationRepeats = s.EscalationRepeats;
        g.StragglerWaitSeconds = s.StragglerWaitSeconds;
        g.SpeakAlerts = s.SpeakAlerts ? 1 : 0;
        g.SpeakAlertsFrom = s.SpeakAlertsFrom;
        g.SpeechVolume = s.SpeechVolume;
        g.SpeechVoices = s.SpeechVoices;
        g.WindowsNotifications = s.WindowsNotifications ? 1 : 0;
        g.WindowsNotificationsFrom = s.WindowsNotificationsFrom;
        // EnlargeOnAlert* live only on each profile now (#124); leave global defaults alone.
        g.EnlargeOnAlert = 0;
        g.EnlargeOnAlertFrom = 0;
        g.EnlargeOnAlertPercent = 200;
        g.EnlargeOnAlertSeconds = 5;
        g.GroupAlertProfiles = s.GroupAlertProfiles;
        g.GroupAlertSounds = s.GroupAlertSounds;
        g.DpsAlertThreshold = s.DpsAlertThreshold;
        g.DpsAlertSeconds = s.DpsAlertSeconds;
        g.RepsStoppedSeconds = s.RepsStoppedSeconds;
        g.StoppedShootingSeconds = s.StoppedShootingSeconds;
        g.PushAlerts = s.PushAlerts ? 1 : 0;
        g.PushAlertsFrom = s.PushAlertsFrom;
        g.PushMention = s.PushMention;
        g.PushOnlyWhenAway = s.PushOnlyWhenAway ? 1 : 0;
        g.PushDiscordWebhook = s.PushDiscordWebhook;
        g.KeepPcAwake = s.KeepPcAwake ? 1 : 0;
        g.ShowPointerNotes = s.ShowPointerNotes ? 1 : 0;
        g.ExitWhenSettingsClosed = s.ExitWhenSettingsClosed ? 1 : 0;
        g.MinimizeToTray = s.MinimizeToTray ? 1 : 0;
        g.DropClientFullscreen = s.DropClientFullscreen ? 1 : 0;
        g.MemoryAlertMb = s.MemoryAlertMb;
        g.MemoryGrowthMb = s.MemoryGrowthMb;
        g.MemoryGrowthMinutes = s.MemoryGrowthMinutes;
        g.HotkeySheetHotkey = s.HotkeySheetHotkey;
        g.DowntimeWarnings = s.DowntimeWarnings ? 1 : 0;
        g.TranquilityBackUp = s.TranquilityBackUp ? 1 : 0;
        g.ClientNotRespondingBadge = s.ClientNotRespondingBadge ? 1 : 0;
        g.ClientDisconnectedBadge = s.ClientDisconnectedBadge ? 1 : 0;
        g.DisconnectedSeconds = s.DisconnectedSeconds;
        g.IdleAlertMinutes = s.IdleAlertMinutes;
        g.FocusModeHotkey = s.FocusModeHotkey;
        g.FocusModeGroup = s.FocusModeGroup;
        g.FocusModeShowAlerts = s.FocusModeShowAlerts ? 1 : 0;
        g.AutoSelectProfile = s.AutoSelectProfile ? 1 : 0;
        g.AcceptCommands = s.AcceptCommands ? 1 : 0;
        g.AcceptCommandsUnelevated = s.AcceptCommandsUnelevated ? 1 : 0;
        g.AllowPairingRequests = s.AllowPairingRequests ? null : 0;   // written only while off, so an older file saves back byte for byte
        g.OpenSettingsHotkey = s.OpenSettingsHotkey;
        g.CommandPaletteHotkey = s.CommandPaletteHotkey;
        g.TrackPlaytime = s.TrackPlaytime ? 1 : 0;
        g.NameBarMode = s.NameBarMode ? 1 : 0;
        g.GamepadEnabled = s.GamepadEnabled ? 1 : 0;
        g.GamepadBindings = s.GamepadBindings;
        g.AlertOpacityPercent = s.AlertOpacityPercent;
        g.AlertBorderThickness = s.AlertBorderThickness;
        g.AlertCooldown = s.AlertCooldown;
        g.AlertCooldownBySeverity = s.AlertCooldownBySeverity ? 1 : 0;
        g.AlertCooldownCritical = s.AlertCooldownCritical;
        g.AlertCooldownWarning = s.AlertCooldownWarning;
        g.AlertCooldownInfo = s.AlertCooldownInfo;
        g.AlertSoundFile = s.AlertSoundFile;
        g.AlertFlashColor = s.AlertFlashColor;
        g.CycleWrapSoundEnabled = s.CycleWrapSoundEnabled ? 1 : 0;
        g.CycleWrapSoundFile = s.CycleWrapSoundFile;
        g.AlertHubEnabled = s.AlertHubEnabled ? 1 : 0;
        g.AlertHubX = s.AlertHubX;
        g.AlertHubY = s.AlertHubY;
        g.AlertToastDirection = s.AlertToastDirection;
        g.AlertToastDuration = s.AlertToastDuration;
        g.AlertHubAutoHide = s.AlertHubAutoHide ? 1 : 0;
        g.AlertHubAutoHideSeconds = s.AlertHubAutoHideSeconds;
        g.SuppressAlertHubToastForActiveClient = s.SuppressAlertHubToastForActiveClient ? 1 : 0;
        g.MuteActiveClientAlerts = s.MuteActiveClientAlerts ? 1 : 0;
        g.AlertHistoryEnabled = s.AlertHistoryEnabled ? 1 : 0;
        g.AlertHistoryDays = s.AlertHistoryDays;
        g.KeepAlertSnoozes = s.KeepAlertSnoozes ? 1 : 0;

        g.AlertColors = s.AlertColors;
        g.AlertSounds = s.AlertSounds;
        g.SoundCooldowns = s.SoundCooldowns;
        g.SeverityColors = s.SeverityColors;
        g.SeverityCooldowns = s.SeverityCooldowns;
        g.SeverityFlashRates = s.SeverityFlashRates;
        g.SeverityTrayNotify = ConvertBoolDictToIntDict(s.SeverityTrayNotify);
        g.EnabledAlertTypes = ConvertBoolDictToIntDict(s.EnabledAlertTypes);
        g.BadgeOnThumbnailAlertTypes = ConvertBoolDictToIntDict(s.BadgeOnThumbnailAlertTypes);
        g.AlertSolidBorder = ConvertBoolDictToIntDict(s.AlertSolidBorder);
        g.AlertDurations = s.AlertDurations;
        g.ShowAlertTextOnThumbnails = s.ShowAlertTextOnThumbnails ? 1 : 0;
        g.AlertTextPosition = s.AlertTextPosition;
        g.StaticThumbnails = s.StaticThumbnails ? 1 : 0;
        g.SuspendThumbnailsWhenBackground = s.SuspendThumbnailsWhenBackground ? 1 : 0;
        g.CycleExclusionBadgePosition = s.CycleExclusionBadgePosition;
        g.ShowAlertBadgeOnThumbnails = s.ShowAlertBadgeOnThumbnails ? 1 : 0;
        g.CustomColorPalette = s.CustomColorPalette;

        // Log
        g.EnableChatLogMonitoring = s.EnableChatLogMonitoring ? 1 : 0;
        g.EnableGameLogMonitoring = s.EnableGameLogMonitoring ? 1 : 0;
        g.ChatLogDirectory = s.ChatLogDirectory;
        g.GameLogDirectory = s.GameLogDirectory;

        // Stats
        g.StatOverlayEnabled = s.StatOverlayEnabled ? 1 : 0;
        g.StatOverlayFontSize = s.StatOverlayFontSize;
        g.StatOverlayOpacity = s.StatOverlayOpacity;
        g.StatOverlayBgColor = s.StatOverlayBgColor;
        g.StatOverlayTextColor = s.StatOverlayTextColor;
        g.StatOverlayBgOpacity = s.StatOverlayBgOpacity;
        g.StatOverlayAnchor = s.StatOverlayAnchor;
        g.StatOverlayShowName = s.StatOverlayShowName ? 1 : 0;
        g.StatLogEnabled = s.StatLoggingEnabled ? 1 : 0;
        g.StatLogPath = s.StatLogDirectory;
        g.StatLogRetentionDays = s.StatLogRetentionDays;
        g.StatsExcludeNpcDamage = s.StatsExcludeNpcDamage ? 1 : 0;
        g.StatOverlayConfig = ConvertStatOverlayToAhk(s.PerCharacterStats);
        g.StatWindowPositions = s.StatWindowPositions;
        g.GlobalStatMetrics = (long)(uint)s.GlobalStatMetrics;
        // Clear legacy category fields so we don't re-migrate old values on the next load.
        g.ShowDpsOverlay = null;
        g.ShowLogiOverlay = null;
        g.ShowMiningOverlay = null;
        g.ShowRattingOverlay = null;
        g.IncludeNpcDamage = null;

        // RTSS
        g.RTSS_Enabled = s.RtssEnabled ? 1 : 0;
        g.RTSS_IdleFPS = s.RtssFpsLimit;
        g.RTSS_ShowFPS = s.ShowRtssFps ? 1 : 0;
        g.FpsOverlayMarginX = s.FpsOverlayMarginX;
        g.FpsOverlayMarginY = s.FpsOverlayMarginY;
        g.FpsOverlayTextSize = s.FpsOverlayTextSize;

        // Char select
        g.Language = s.Language;
        g.CharSelectCyclingEnabled = s.CharSelectCyclingEnabled ? 1 : 0;
        g.CharSelectForwardHotkey = s.CharSelectForwardHotkey;
        g.CharSelectBackwardHotkey = s.CharSelectBackwardHotkey;

        // Under Fire Indicator
        g.EnableUnderFireIndicator = s.EnableUnderFireIndicator ? 1 : 0;
        g.UnderFireTimeoutSeconds = s.UnderFireTimeoutSeconds;

        // Process monitor
        g.ShowProcessStats = s.ShowProcessStats ? 1 : 0;
        g.ProcessStatsTextSize = int.TryParse(s.ProcessStatsTextSize, out var pfs) ? pfs : 9;

        // Thumbnail annotations
        g.ThumbnailAnnotations = s.ThumbnailAnnotations ?? new();
        g.ThumbnailLabelStyles = s.ThumbnailLabelStyles ?? new();

        // Quick-Switch Wheel
        g.QuickSwitchHotkey = s.QuickSwitchHotkey;
        g.QuickSwitchCardOrder = s.QuickSwitchCardOrder;

        // Settings window
        g.SettingsWindowWidth = s.SettingsWindowWidth;
        g.SettingsWindowHeight = s.SettingsWindowHeight;
        g.SettingsUiFontSize = s.SettingsUiFontSize;
        g.ReceivePreReleaseUpdates = s.ReceivePreReleaseUpdates ? 1 : 0;
        g.CheckForUpdatesOnStartup = s.CheckForUpdatesOnStartup ? 1 : 0;
        g.ShowBroadcastKeyHud = s.ShowBroadcastKeyHud ? 1 : 0;
        g.BroadcastHudX = s.BroadcastHudX;
        g.BroadcastHudY = s.BroadcastHudY;
        g.AutoSoloClientAudio = s.AutoSoloClientAudio ? 1 : 0;
        g.MuteAllClientAudioWhenNoneActive = s.MuteAllClientAudioWhenNoneActive ? 1 : 0;

        // Eve Manager
        g.EveManagerUseESI = s.EveManagerUseESI ? 1 : 0;
        g.EveBackupDir = s.EveBackupDir;
        g.EveSettingsDir = s.EveSettingsDir;
        g.AccountCharacterMap = s.AccountCharacterMap;
        g.AccountLabels = s.AccountLabels;

        // The shared list of before #138: the current profile's, which is what an older MultiPreview then shows.
        g.ThumbnailGroups = s.ThumbnailGroups;

        // EveManager pass-through
        root.EveManager = s.EveManager;

        // ── Profiles ────────────────────────────────────────────────
        root.Profiles = new();
        foreach (var (name, profile) in s.Profiles)
        {
            var ap = new AhkProfile
            {
                ThumbnailPositions = profile.ThumbnailPositions,
                ClientPossitions = profile.ClientPositions,
                Hotkeys = ConvertHotkeyDictToArray(profile.Hotkeys),
                HotkeyGroups = profile.HotkeyGroups,
                SecondaryThumbnails = profile.SecondaryThumbnails,
                ThumbnailVisibility = profile.ThumbnailVisibility,
                Groups = profile.Groups,
            };

            // Thumbnail Settings sub-object
            ap.ThumbnailSettings = new AhkThumbnailSettings
            {
                // Left out only where it would say what the shared list already says: nothing.
                ColourGroups = profile.ThumbnailGroups.Count == 0 && s.ThumbnailGroups.Count == 0 ? null : profile.ThumbnailGroups,
                AppliedLayoutPreset = profile.AppliedLayoutPreset,
                AutoSelectCharacters = profile.AutoSelectCharacters,
                CycleOrder = EveMultiPreview.Services.AutoProfile.Join(profile.CycleOrder),
                ShowAllColoredBorders = profile.ShowAllColoredBorders ? 1 : 0,
                AutoCharacterBorders = profile.AutoCharacterBorders ? 1 : 0,
                ThumbnailCornerRadius = profile.ThumbnailCornerRadius,
                HideThumbnailsOnLostFocus = profile.HideThumbnailsOnLostFocus ? 1 : 0,
                ShowThumbnailsAlwaysOnTop = profile.ShowThumbnailsAlwaysOnTop ? 1 : 0,
                KeepThumbnailsAboveClients = profile.KeepThumbnailsAboveClients ? 1 : 0,
                ThumbnailOpacity = profile.ThumbnailOpacity,
                OpacityOnHover = profile.OpacityOnHover ? 1 : 0,
                ClientHighligtBorderthickness = profile.ClientHighlightBorderThickness,
                ClientHighligtColor = profile.ClientHighlightColor,
                ShowClientHighlightBorder = profile.ShowClientHighlightBorder ? 1 : 0,
                HighlightOverridesGroupColor = profile.HighlightOverridesGroupColor ? 1 : 0,
                ThumbnailTextFont = profile.ThumbnailTextFont,
                ThumbnailTextSize = int.TryParse(profile.ThumbnailTextSize, out var sz) ? sz : 12,
                ThumbnailTextColor = profile.ThumbnailTextColor,
                ShowThumbnailTextOverlay = profile.ShowThumbnailTextOverlay ? 1 : 0,
                ThumbnailTextMargins = profile.ThumbnailTextMargins,
                InactiveClientBorderthickness = profile.InactiveClientBorderThickness,
                InactiveClientBorderColor = profile.InactiveClientBorderColor,
                NotLoggedInIndicator = profile.NotLoggedInIndicator,
                NotLoggedInColor = profile.NotLoggedInColor,
                PVEMode = profile.PveMode ? 1 : 0,
                IgnoreSmartbombDamage = profile.IgnoreSmartbombDamage ? 1 : 0,
                EnlargeOnAlert = profile.EnlargeOnAlert ? 1 : 0,
                EnlargeOnAlertFrom = profile.EnlargeOnAlertFrom,
                EnlargeOnAlertPercent = profile.EnlargeOnAlertPercent,
                EnlargeOnAlertSeconds = profile.EnlargeOnAlertSeconds,
            };

            // Client Settings sub-object
            ap.ClientSettings = new AhkClientSettings
            {
                MinimizeInactiveClients = profile.MinimizeInactiveClients ? 1 : 0,
                AlwaysMaximize = profile.AlwaysMaximize ? 1 : 0,
                TrackClientPossitions = profile.TrackClientPositions ? 1 : 0,
                ClientPositionMode = profile.ClientPositionMode,
                ClientPositionX = profile.ClientPositionX,
                ClientPositionY = profile.ClientPositionY,
                ClientCoverTaskbar = profile.ClientCoverTaskbar ? 1 : 0,
                ClientSlots = profile.ClientSlots,
                DefaultClientSlotId = profile.DefaultClientSlotId,
                ClientSlotExcluded = profile.ClientSlotExcluded,
                ClientSlotsResize = profile.ClientSlotsResize ? 1 : 0,
                DontMinimizeClients = profile.DontMinimizeClients,
            };

            // Custom Colors sub-object
            ap.CustomColors = new AhkCustomColors
            {
                cColorActive = profile.CustomColorsActive ? 1 : 0,
                cColors = ConvertCustomColorsToParallel(profile.CustomColors),
            };

            // Performance Settings sub-object
            ap.PerformanceSettings = new AhkPerformanceSettings
            {
                ManageAffinity = profile.ManageAffinity ? 1 : 0,
                AutoBalanceCores = profile.AutoBalanceCores ? 1 : 0,
                PerClientCores = profile.PerClientCores,
            };

            // Crops (per-profile)
            ap.CropEnabled = profile.CropEnabled ? 1 : 0;
            ap.KeepCropsAlwaysOnTop = profile.KeepCropsAlwaysOnTop ? 1 : 0;
            ap.Crops = profile.Crops;
            ap.PerClientAudioVolume = profile.PerClientAudioVolume;

            root.Profiles[name] = ap;
        }

        return root;
    }

    // ── Helpers ─────────────────────────────────────────────────────

    /// <summary>A hover zoom scale a thumbnail can use, else the default 1.5 (an odd hand-edited value reads as NaN).</summary>
    private static double UsableHoverScale(double scale) => double.IsFinite(scale) && scale > 0 ? scale : 1.5;

    private static Dictionary<string, bool> ConvertIntDictToBoolDict(Dictionary<string, int>? dict)
    {
        if (dict == null) return new();
        var result = new Dictionary<string, bool>();
        foreach (var (k, v) in dict)
            result[k] = v != 0;
        return result;
    }

    private static Dictionary<string, int> ConvertBoolDictToIntDict(Dictionary<string, bool>? dict)
    {
        if (dict == null) return new();
        var result = new Dictionary<string, int>();
        foreach (var (k, v) in dict)
            result[k] = v ? 1 : 0;
        return result;
    }

    private static Dictionary<string, HotkeyBinding> ConvertHotkeyArray(List<Dictionary<string, string>>? arr)
    {
        var result = new Dictionary<string, HotkeyBinding>();
        if (arr == null) return result;
        foreach (var entry in arr)
        {
            foreach (var (charName, hotkey) in entry)
                result[charName] = new HotkeyBinding { Key = hotkey };
        }
        return result;
    }

    private static List<Dictionary<string, string>> ConvertHotkeyDictToArray(Dictionary<string, HotkeyBinding>? dict)
    {
        var result = new List<Dictionary<string, string>>();
        if (dict == null) return result;
        foreach (var (charName, binding) in dict)
            result.Add(new Dictionary<string, string> { [charName] = binding.Key });
        return result;
    }

    // Stat overlay overrides persist as two uint bitmasks per character: forcedOn + forcedOff.
    // Legacy format used category keys ("dps"/"logi"/"mining"/"ratting"/"npc") with 0/1 values;
    // we migrate those into the corresponding metric-category masks on load.
    private static Dictionary<string, CharacterStatSettings> ConvertStatOverlayConfig(
        Dictionary<string, Dictionary<string, int>>? config)
    {
        var result = new Dictionary<string, CharacterStatSettings>();
        if (config == null) return result;
        foreach (var (charName, stats) in config)
        {
            var cs = new CharacterStatSettings();

            // New format: explicit bitmasks
            if (stats.TryGetValue("forcedOn", out var fOn))   cs.ForcedOn  = (StatMetrics)(uint)fOn;
            if (stats.TryGetValue("forcedOff", out var fOff)) cs.ForcedOff = (StatMetrics)(uint)fOff;

            // Legacy migration: category flags → whole-category masks.
            // Only apply when the new keys are absent, otherwise we'd clobber explicit edits.
            if (!stats.ContainsKey("forcedOn") && !stats.ContainsKey("forcedOff"))
            {
                MigrateCategory(cs, stats, "dps",     StatMetrics.DpsMask);
                MigrateCategory(cs, stats, "logi",    StatMetrics.LogiMask);
                MigrateCategory(cs, stats, "mining",  StatMetrics.MineMask);
                MigrateCategory(cs, stats, "ratting", StatMetrics.RatMask & ~StatMetrics.TipsAll);
                MigrateCategory(cs, stats, "npc",     StatMetrics.IncludeNpc);
            }

            result[charName] = cs;
        }
        return result;

        static void MigrateCategory(CharacterStatSettings cs, Dictionary<string, int> stats, string key, StatMetrics mask)
        {
            if (!stats.TryGetValue(key, out var v)) return;
            if (v != 0) cs.ForcedOn |= mask;
            else        cs.ForcedOff |= mask;
        }
    }

    private static Dictionary<string, Dictionary<string, int>> ConvertStatOverlayToAhk(
        Dictionary<string, CharacterStatSettings>? config)
    {
        var result = new Dictionary<string, Dictionary<string, int>>();
        if (config == null) return result;
        foreach (var (charName, stats) in config)
        {
            result[charName] = new Dictionary<string, int>
            {
                ["forcedOn"]  = (int)(uint)stats.ForcedOn,
                ["forcedOff"] = (int)(uint)stats.ForcedOff,
            };
        }
        return result;
    }

    private static Dictionary<string, CustomColorEntry> ConvertParallelArrayColors(AhkCColors? cColors)
    {
        var result = new Dictionary<string, CustomColorEntry>();
        if (cColors == null) return result;
        var names = cColors.CharNames ?? new();
        var borders = cColors.Bordercolor ?? new();
        var texts = cColors.TextColor ?? new();
        var iaBorders = cColors.IABordercolor ?? new();

        for (int i = 0; i < names.Count; i++)
        {
            result[names[i]] = new CustomColorEntry
            {
                Border = i < borders.Count ? borders[i] : "FFFFFF",
                Text = i < texts.Count ? texts[i] : "FFFFFF",
                InactiveBorder = i < iaBorders.Count ? iaBorders[i] : "FFFFFF",
            };
        }
        return result;
    }

    private static AhkCColors ConvertCustomColorsToParallel(Dictionary<string, CustomColorEntry>? dict)
    {
        var cc = new AhkCColors();
        if (dict == null) return cc;
        foreach (var (name, entry) in dict)
        {
            cc.CharNames.Add(name);
            cc.Bordercolor.Add(entry.Border ?? "FFFFFF");
            cc.TextColor.Add(entry.Text ?? "FFFFFF");
            cc.IABordercolor.Add(entry.InactiveBorder ?? "FFFFFF");
        }
        return cc;
    }
}

// ── AHK Profile ────────────────────────────────────────────────────

public class AhkProfile
{
    [JsonPropertyName("Thumbnail Positions")]
    public Dictionary<string, ThumbnailRect>? ThumbnailPositions { get; set; }

    [JsonPropertyName("Client Possitions")]
    public Dictionary<string, ClientPosition>? ClientPossitions { get; set; }

    [JsonPropertyName("Hotkeys")]
    public List<Dictionary<string, string>>? Hotkeys { get; set; }

    [JsonPropertyName("Hotkey Groups")]
    public Dictionary<string, HotkeyGroup>? HotkeyGroups { get; set; }

    [JsonPropertyName("Secondary Thumbnails")]
    public Dictionary<string, SecondaryThumbnailSettings>? SecondaryThumbnails { get; set; }


    [JsonPropertyName("Thumbnail Settings")]
    public AhkThumbnailSettings? ThumbnailSettings { get; set; }

    [JsonPropertyName("Client Settings")]
    public AhkClientSettings? ClientSettings { get; set; }

    [JsonPropertyName("Custom Colors")]
    public AhkCustomColors? CustomColors { get; set; }

    [JsonPropertyName("Thumbnail Visibility")]
    public Dictionary<string, int>? ThumbnailVisibility { get; set; }

    [JsonPropertyName("Groups")]
    public Dictionary<string, ThumbnailGroup>? Groups { get; set; }

    [JsonPropertyName("Performance Settings")]
    public AhkPerformanceSettings? PerformanceSettings { get; set; }

    [JsonPropertyName("CropEnabled")]
    public int CropEnabled { get; set; }

    // #127. Written only when on, so files from before it (and their goldens) stay byte-identical.
    [JsonPropertyName("KeepCropsAlwaysOnTop")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int KeepCropsAlwaysOnTop { get; set; }

    [JsonPropertyName("Crops")]
    public Dictionary<string, List<CropDefinition>>? Crops { get; set; }

    [JsonPropertyName("PerClientAudioVolume")]
    public Dictionary<string, int>? PerClientAudioVolume { get; set; }
}

// ── AHK Thumbnail Settings (per-profile sub-object) ────────────────

public class AhkThumbnailSettings
{
    /// <summary>#138: this profile's colour groups; absent in an older file (it had one list for all profiles).
    /// Here and not beside "Groups": an older version's file may lack a key of this section and still count as unchanged
    /// (SettingsHome.OnlyLacksNewerSettings).</summary>
    [JsonPropertyName("ColourGroups")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<ThumbnailGroup>? ColourGroups { get; set; }

    /// <summary>The layout preset last applied to this profile (#94). Saved since the settings rework; a file
    /// without it loads "".</summary>
    [JsonPropertyName("AppliedLayoutPreset")]
    public string? AppliedLayoutPreset { get; set; } = "";

    /// <summary>The characters that pick this profile (IDEAS #11), batch 10: a file without it loads "" (none). A text, so
    /// that no odd value in it can make the file unloadable.</summary>
    [JsonPropertyName("AutoSelectCharacters")]
    public string? AutoSelectCharacters { get; set; } = "";

    /// <summary>Home › Switching › Cycle order: names joined by commas, as AutoSelectCharacters (EVE names have none); a file
    /// without it loads "" (window order). A text, so that no odd value in it can make the file unloadable.</summary>
    [JsonPropertyName("CycleOrder")]
    public string? CycleOrder { get; set; } = "";

    [JsonPropertyName("ShowAllColoredBorders")]
    public int ShowAllColoredBorders { get; set; }

    /// <summary>Automatic border colours (IDEAS P19), batch 13: a file without it loads 0 (off).</summary>
    [JsonPropertyName("AutoCharacterBorders")]
    public int AutoCharacterBorders { get; set; }

    /// <summary>Rounded thumbnail corners in pixels (IDEAS P8), batch 30: a file without it loads 0 (square).</summary>
    [JsonPropertyName("ThumbnailCornerRadius")]
    public int ThumbnailCornerRadius { get; set; }

    [JsonPropertyName("HideThumbnailsOnLostFocus")]
    public int HideThumbnailsOnLostFocus { get; set; }

    [JsonPropertyName("ShowThumbnailsAlwaysOnTop")]
    public int ShowThumbnailsAlwaysOnTop { get; set; } = 1;

    [JsonPropertyName("KeepThumbnailsAboveClients")]
    public int KeepThumbnailsAboveClients { get; set; }

    [JsonPropertyName("ThumbnailOpacity")]
    public int ThumbnailOpacity { get; set; } = 80;

    [JsonPropertyName("OpacityOnHover")]
    public int OpacityOnHover { get; set; } = 0;

    [JsonPropertyName("ClientHighligtBorderthickness")]
    public int ClientHighligtBorderthickness { get; set; } = 4;

    [JsonPropertyName("ClientHighligtColor")]
    public string? ClientHighligtColor { get; set; } = "#E36A0D";

    [JsonPropertyName("ShowClientHighlightBorder")]
    public int ShowClientHighlightBorder { get; set; } = 1;

    [JsonPropertyName("HighlightOverridesGroupColor")]
    public int HighlightOverridesGroupColor { get; set; }

    [JsonPropertyName("ThumbnailTextFont")]
    public string? ThumbnailTextFont { get; set; } = "Gill Sans MT";

    [JsonPropertyName("ThumbnailTextSize")]
    public int ThumbnailTextSize { get; set; } = 12;

    [JsonPropertyName("ThumbnailTextColor")]
    public string? ThumbnailTextColor { get; set; } = "#FAC57A";

    [JsonPropertyName("ShowThumbnailTextOverlay")]
    public int ShowThumbnailTextOverlay { get; set; } = 1;

    [JsonPropertyName("ThumbnailTextMargins")]
    public ThumbnailMargins? ThumbnailTextMargins { get; set; }

    [JsonPropertyName("InactiveClientBorderthickness")]
    public int InactiveClientBorderthickness { get; set; } = 2;

    [JsonPropertyName("InactiveClientBorderColor")]
    public string? InactiveClientBorderColor { get; set; } = "#8A8A8A";

    [JsonPropertyName("NotLoggedInIndicator")]
    public string? NotLoggedInIndicator { get; set; } = "text";

    [JsonPropertyName("NotLoggedInColor")]
    public string? NotLoggedInColor { get; set; } = "#555555";

    /// <summary>PvE Mode for this profile (#124). Null = not in the file; load seeds from global_Settings.</summary>
    [JsonPropertyName("PVEMode")]
    public int? PVEMode { get; set; }

    [JsonPropertyName("IgnoreSmartbombDamage")]
    public int IgnoreSmartbombDamage { get; set; }

    /// <summary>Enlarge on alert for this profile (#124). Null = seed from global_Settings.</summary>
    [JsonPropertyName("EnlargeOnAlert")]
    public int? EnlargeOnAlert { get; set; }

    [JsonPropertyName("EnlargeOnAlertFrom")]
    public int? EnlargeOnAlertFrom { get; set; }

    [JsonPropertyName("EnlargeOnAlertPercent")]
    public int? EnlargeOnAlertPercent { get; set; }

    [JsonPropertyName("EnlargeOnAlertSeconds")]
    public int? EnlargeOnAlertSeconds { get; set; }
}

// ── AHK Client Settings (per-profile sub-object) ──────────────────

public class AhkClientSettings
{
    [JsonPropertyName("MinimizeInactiveClients")]
    public int MinimizeInactiveClients { get; set; }

    [JsonPropertyName("AlwaysMaximize")]
    public int AlwaysMaximize { get; set; }

    [JsonPropertyName("TrackClientPossitions")]
    public int TrackClientPossitions { get; set; }

    [JsonPropertyName("ClientPositionMode")]
    public int ClientPositionMode { get; set; }

    [JsonPropertyName("ClientCoverTaskbar")]
    public int ClientCoverTaskbar { get; set; }

    [JsonPropertyName("ClientPositionX")]
    public int ClientPositionX { get; set; }

    [JsonPropertyName("ClientPositionY")]
    public int ClientPositionY { get; set; }

    // Fixed client slots (ClientPositionMode = 3). Absent in older configs → empty.
    [JsonPropertyName("ClientSlots")]
    public List<ClientSlot>? ClientSlots { get; set; }

    [JsonPropertyName("DefaultClientSlotId")]
    public string? DefaultClientSlotId { get; set; }

    [JsonPropertyName("ClientSlotExcluded")]
    public List<string>? ClientSlotExcluded { get; set; }

    // Defaults to 1 so configs written before this key existed keep resizing on.
    [JsonPropertyName("ClientSlotsResize")]
    public int ClientSlotsResize { get; set; } = 1;

    [JsonPropertyName("Dont_Minimize_Clients")]
    public List<string> DontMinimizeClients { get; set; } = new();
}

// ── AHK Custom Colors (per-profile sub-object) ────────────────────

public class AhkCustomColors
{
    [JsonPropertyName("cColorActive")]
    public int cColorActive { get; set; }

    [JsonPropertyName("cColors")]
    public AhkCColors? cColors { get; set; }
}

public class AhkCColors
{
    [JsonPropertyName("CharNames")]
    public List<string> CharNames { get; set; } = new();

    [JsonPropertyName("Bordercolor")]
    public List<string> Bordercolor { get; set; } = new();

    [JsonPropertyName("TextColor")]
    public List<string> TextColor { get; set; } = new();

    [JsonPropertyName("IABordercolor")]
    public List<string> IABordercolor { get; set; } = new();
}

// ── AHK Performance Settings (per-profile sub-object) ─────────────────

public class AhkPerformanceSettings
{
    [JsonPropertyName("ManageAffinity")]
    public int ManageAffinity { get; set; }

    [JsonPropertyName("AutoBalanceCores")]
    public int AutoBalanceCores { get; set; } = 1;

    [JsonPropertyName("PerClientCores")]
    public Dictionary<string, int>? PerClientCores { get; set; }
}

// ── AHK Global Settings ───────────────────────────────────────────

public class AhkGlobalSettings
{
    [JsonPropertyName("ThumbnailStartLocation")]
    public ThumbnailRect? ThumbnailStartLocation { get; set; }

    [JsonPropertyName("ThumbnailMinimumSize")]
    public ThumbnailSize? ThumbnailMinimumSize { get; set; }

    // New in the settings rework (IDEAS P26): a file without it loads off, the fixed 80 x 50 floor.
    [JsonPropertyName("ThumbnailMinimumSizeEnabled")]
    public int ThumbnailMinimumSizeEnabled { get; set; }

    [JsonPropertyName("ThumbnailSnap")]
    public int ThumbnailSnap { get; set; } = 1;

    [JsonPropertyName("ThumbnailSnap_Distance")]
    public int ThumbnailSnapDistance { get; set; } = 20;

    [JsonPropertyName("ThumbnailGutter")]
    public int ThumbnailGutter { get; set; } = 8;

    [JsonPropertyName("ThumbnailStartHorizontal")]
    public int ThumbnailStartHorizontal { get; set; }

    [JsonPropertyName("ConfineDragsToMonitor")]
    public int ConfineDragsToMonitor { get; set; }

    [JsonPropertyName("ThumbnailBackgroundColor")]
    public string? ThumbnailBackgroundColor { get; set; } = "#57504E";

    [JsonPropertyName("ColorBlindMode")]
    public int ColorBlindMode { get; set; }

    // New in the ideas batch (IDEAS P29): the colours colour-blind mode replaced, as one line of JSON text. A file
    // without it loads "", and turning the mode off then sets the standard colours, as before.
    [JsonPropertyName("ColorBlindSavedColors")]
    public string? ColorBlindSavedColors { get; set; } = "";

    [JsonPropertyName("Global_Hotkeys")]
    public int GlobalHotkeys { get; set; } = 0;   // matches AppSettings: EVE-only at first

    [JsonPropertyName("HotkeyWildcardModifiers")]
    public int HotkeyWildcardModifiers { get; set; } = 1;

    // Both default OFF since 2.3.42: a config that never saved these keys gets off;
    // one that saved them keeps the user's value.
    [JsonPropertyName("PropagateHeldModifiers")]
    public int PropagateHeldModifiers { get; set; }

    [JsonPropertyName("PropagateHeldKeys")]
    public int PropagateHeldKeys { get; set; }

    [JsonPropertyName("HideHeldKeysOnSwitch")]
    public int HideHeldKeysOnSwitch { get; set; }

    [JsonPropertyName("HideHotkeyKeystrokes")]
    public int HideHotkeyKeystrokes { get; set; } = 1;

    [JsonPropertyName("CtrlClickAction")]
    public int CtrlClickAction { get; set; } = 1;

    [JsonPropertyName("ShiftClickAction")]
    public int ShiftClickAction { get; set; } = 2;

    [JsonPropertyName("Suspend_Hotkeys_Hotkey")]
    public string? SuspendHotkeysHotkey { get; set; } = "";

    [JsonPropertyName("ClickThroughHotkey")]
    public string? ClickThroughHotkey { get; set; } = "";

    [JsonPropertyName("HideShowThumbnailsHotkey")]
    public string? HideShowThumbnailsHotkey { get; set; } = "";

    [JsonPropertyName("HidePrimaryHotkey")]
    public string? HidePrimaryHotkey { get; set; } = "";

    [JsonPropertyName("HideSecondaryHotkey")]
    public string? HideSecondaryHotkey { get; set; } = "";

    [JsonPropertyName("HideShowCropsHotkey")]
    public string? HideShowCropsHotkey { get; set; } = "";

    [JsonPropertyName("ProfileCycleForwardHotkey")]
    public string? ProfileCycleForwardHotkey { get; set; } = "";

    [JsonPropertyName("ProfileCycleBackwardHotkey")]
    public string? ProfileCycleBackwardHotkey { get; set; } = "";

    [JsonPropertyName("LockPositionsHotkey")]
    public string? LockPositionsHotkey { get; set; } = "";

    [JsonPropertyName("GlobalCycleForwardHotkey")]
    public string? GlobalCycleForwardHotkey { get; set; } = "";

    [JsonPropertyName("GlobalCycleBackwardHotkey")]
    public string? GlobalCycleBackwardHotkey { get; set; } = "";

    [JsonPropertyName("UndoLayoutHotkey")]
    public string? UndoLayoutHotkey { get; set; } = "";

    [JsonPropertyName("RedoLayoutHotkey")]
    public string? RedoLayoutHotkey { get; set; } = "";

    [JsonPropertyName("CloseAllClientsHotkey")]
    public string? CloseAllClientsHotkey { get; set; } = "";

    /// <summary>Mute all clients' game audio (#124). Empty / missing = unbound.</summary>
    [JsonPropertyName("MuteAllClientsHotkey")]
    public string? MuteAllClientsHotkey { get; set; } = "";

    /// <summary>Unmute all clients and restore each saved volume (#124). Empty / missing = unbound.</summary>
    [JsonPropertyName("UnmuteAllClientsHotkey")]
    public string? UnmuteAllClientsHotkey { get; set; } = "";

    // IDEAS batch 5 (Plan 9), new after 2.3.42: a file without it loads the key unbound.
    [JsonPropertyName("PreviousClientHotkey")]
    public string? PreviousClientHotkey { get; set; } = "";

    [JsonPropertyName("GoToLastAlertHotkey")]
    public string? GoToLastAlertHotkey { get; set; } = "";

    [JsonPropertyName("HideStatsOnLostFocus")]
    public int HideStatsOnLostFocus { get; set; } = 0;

    [JsonPropertyName("IncludeLoginScreensInCycle")]
    public int IncludeLoginScreensInCycle { get; set; } = 0;

    // Cycle filters (IDEAS #40), new after 2.3.42: a file without them loads all three off.
    [JsonPropertyName("CycleOnlySameSystem")]
    public int CycleOnlySameSystem { get; set; }

    [JsonPropertyName("CycleOnlyAlerting")]
    public int CycleOnlyAlerting { get; set; }

    [JsonPropertyName("CycleSkipMuted")]
    public int CycleSkipMuted { get; set; }

    [JsonPropertyName("ShowSessionTimer")]
    public int ShowSessionTimer { get; set; }

    [JsonPropertyName("ShowSystemName")]
    public int ShowSystemName { get; set; } = 1;

    [JsonPropertyName("PreferredMonitor")]
    public int PreferredMonitor { get; set; } = 1;

    [JsonPropertyName("LockPositions")]
    public int LockPositions { get; set; }

    [JsonPropertyName("HideActiveThumbnail")]
    public int HideActiveThumbnail { get; set; }

    // #139: a file without it loads off.
    [JsonPropertyName("HideThumbnailsWithOneClient")]
    public int HideThumbnailsWithOneClient { get; set; }

    [JsonPropertyName("IndividualThumbnailResize")]
    public int IndividualThumbnailResize { get; set; }

    // Keep a thumbnail's shape while the mouse resizes it (IDEAS P7), new after 2.3.42: a file without it loads off.
    [JsonPropertyName("LockResizeAspect")]
    public int LockResizeAspect { get; set; }

    // Apply the layout saved for the monitor arrangement when the monitors change (IDEAS #10), new after 2.3.42: a file without it loads off.
    [JsonPropertyName("AutoLayoutOnMonitorChange")]
    public int AutoLayoutOnMonitorChange { get; set; }

    // Streamer mode, IDEAS #19: names, labels and systems are masked where MultiPreview draws them. New after 2.3.42: a file without it loads off.
    [JsonPropertyName("StreamerMode")]
    public int StreamerMode { get; set; }

    // Thumbnail text template, IDEAS P2: "{name} · {system}" and the like. New after 2.3.42: a file without it loads empty (the separate lines).
    [JsonPropertyName("ThumbnailTextTemplate")]
    public string? ThumbnailTextTemplate { get; set; } = "";

    // Hover zoom and its size were live-only until the settings rework; a file without them loads off and 1.5.
    [JsonPropertyName("ResizeThumbnailsOnHover")]
    public int ResizeThumbnailsOnHover { get; set; }

    [JsonPropertyName("HoverScale")]
    [JsonConverter(typeof(EveMultiPreview.Converters.LenientDoubleConverter))]
    public double HoverScale { get; set; } = 1.5;

    [JsonPropertyName("CycleDelayMs")]
    public int CycleDelayMs { get; set; } = 100;

    [JsonPropertyName("DotlanJumpCalibration")]
    public int DotlanJumpCalibration { get; set; } = 5;

    [JsonPropertyName("CycleWhileHeld")]
    public int CycleWhileHeld { get; set; } = 1;

    [JsonPropertyName("SimpleMode")]
    public int SimpleMode { get; set; }

    [JsonPropertyName("UseLegacySettingsWindow")]
    public int UseLegacySettingsWindow { get; set; } = 0;

    [JsonPropertyName("SettingsHelpOpen")]
    public int SettingsHelpOpen { get; set; } = 0;

    /// <summary>UI styles spec §10: the look's id. A file without the key loads the default look.</summary>
    [JsonPropertyName("UiStyle")]
    public string? UiStyle { get; set; } = AppSettings.DefaultUiStyle;

    [JsonPropertyName("UiStyleFollowContrast")]
    public int UiStyleFollowContrast { get; set; } = 1;

    // Follow Windows' light or dark app theme (IDEAS P3, Plan 31): a file without it loads it off.
    [JsonPropertyName("UiStyleFollowWindows")]
    public int UiStyleFollowWindows { get; set; }

    [JsonPropertyName("SetupCompleted")]
    public int SetupCompleted { get; set; }

    /// <summary>Auto-open behavior for the Settings window on app launch.
    /// 0 = Off, 1 = Open, 2 = Open minimized to taskbar.</summary>
    [JsonPropertyName("StartupSettings")]
    public int StartupSettings { get; set; }

    [JsonPropertyName("LastUsedProfile")]
    public string? LastUsedProfile { get; set; } = "Default";

    [JsonPropertyName("EnableKeyBlockGuard")]
    public int EnableKeyBlockGuard { get; set; }

    [JsonPropertyName("EnableDebugLogging_Injection")]
    public int EnableDebugLogging_Injection { get; set; }

    [JsonPropertyName("EnableDebugLogging_Cycling")]
    public int EnableDebugLogging_Cycling { get; set; }

    [JsonPropertyName("EnableDebugLogging_WindowHooks")]
    public int EnableDebugLogging_WindowHooks { get; set; }

    [JsonPropertyName("EnableDebugLogging_DWM")]
    public int EnableDebugLogging_DWM { get; set; }

    [JsonPropertyName("EnableDebugLogging_Alerts")]
    public int EnableDebugLogging_Alerts { get; set; }

    [JsonPropertyName("PVEMode")]
    public int PVEMode { get; set; }

    [JsonPropertyName("EnableAlertSounds")]
    public int EnableAlertSounds { get; set; }

    [JsonPropertyName("CycleWrapSoundEnabled")]
    public int CycleWrapSoundEnabled { get; set; }

    [JsonPropertyName("CycleWrapSoundFile")]
    public string? CycleWrapSoundFile { get; set; } = "";

    [JsonPropertyName("AlertSoundVolume")]
    public int AlertSoundVolume { get; set; } = 100;

    // Do-not-disturb (IDEAS #32), new after 2.3.42: a file without them has no hotkey, no quiet hours, and lets a
    // critical alert play.
    [JsonPropertyName("DoNotDisturbHotkey")]
    public string? DoNotDisturbHotkey { get; set; } = "";

    [JsonPropertyName("QuietHoursEnabled")]
    public int QuietHoursEnabled { get; set; }

    [JsonPropertyName("QuietHoursFrom")]
    public string? QuietHoursFrom { get; set; } = "23:00";

    [JsonPropertyName("QuietHoursTo")]
    public string? QuietHoursTo { get; set; } = "07:00";

    [JsonPropertyName("DoNotDisturbCriticalPlays")]
    public int DoNotDisturbCriticalPlays { get; set; } = 1;

    // Escalation (IDEAS #29), new after 2.3.42: a file without them loads off, 20 seconds, 3 repeats.
    [JsonPropertyName("EscalationEnabled")]
    public int EscalationEnabled { get; set; }

    [JsonPropertyName("EscalationAfterSeconds")]
    public int EscalationAfterSeconds { get; set; } = 20;

    [JsonPropertyName("EscalationRepeats")]
    public int EscalationRepeats { get; set; } = 3;

    // "Left behind" (IDEAS #5), new after 2.3.42: a file without it loads 10 seconds.
    [JsonPropertyName("StragglerWaitSeconds")]
    public int StragglerWaitSeconds { get; set; } = 10;

    // Spoken alerts (IDEAS #26), new after 2.3.42: a file without them loads off, critical only, full volume, no voice chosen.
    [JsonPropertyName("SpeakAlerts")]
    public int SpeakAlerts { get; set; }

    [JsonPropertyName("SpeakAlertsFrom")]
    public int SpeakAlertsFrom { get; set; }

    [JsonPropertyName("SpeechVolume")]
    public int SpeechVolume { get; set; } = 100;

    // One line of JSON text, read as GroupAlertProfiles is: an object written by hand is read as its text (P85).
    [JsonPropertyName("SpeechVoices")]
    [JsonConverter(typeof(EveMultiPreview.Converters.GroupAlertChoicesTextConverter))]
    public string? SpeechVoices { get; set; } = "";

    // Windows notifications (IDEAS #33), new after 2.3.42: a file without them loads off, critical only.
    [JsonPropertyName("WindowsNotifications")]
    public int WindowsNotifications { get; set; }

    [JsonPropertyName("WindowsNotificationsFrom")]
    public int WindowsNotificationsFrom { get; set; }

    // Enlarging a thumbnail on an alert (IDEAS #13), new after 2.3.42: a file without them loads off, critical only, 200 %, 5 seconds.
    [JsonPropertyName("EnlargeOnAlert")]
    public int EnlargeOnAlert { get; set; }

    [JsonPropertyName("EnlargeOnAlertFrom")]
    public int EnlargeOnAlertFrom { get; set; }

    [JsonPropertyName("EnlargeOnAlertPercent")]
    public int EnlargeOnAlertPercent { get; set; } = 200;

    [JsonPropertyName("EnlargeOnAlertSeconds")]
    public int EnlargeOnAlertSeconds { get; set; } = 5;

    // Alerts per group (IDEAS #31), new after 2.3.42: one line of JSON text. A file without it loads "": no group has a choice.
    // Its own converter (T8-I7): an object written by hand is read as its text; a number, true, an array or null is no choices.
    [JsonPropertyName("GroupAlertProfiles")]
    [JsonConverter(typeof(EveMultiPreview.Converters.GroupAlertChoicesTextConverter))]
    public string? GroupAlertProfiles { get; set; } = "";

    // Sounds per group (IDEAS #58), new after 2.3.42: one line of JSON text, read as GroupAlertProfiles is. A file without it loads "": no group has a sound.
    [JsonPropertyName("GroupAlertSounds")]
    [JsonConverter(typeof(EveMultiPreview.Converters.GroupAlertChoicesTextConverter))]
    public string? GroupAlertSounds { get; set; } = "";

    // "Incoming DPS high" and "Reps stopped" (IDEAS #27, #28), new after 2.3.42: a file without them loads 400 DPS, 10 s and 10 s.
    [JsonPropertyName("DpsAlertThreshold")]
    public int DpsAlertThreshold { get; set; } = 400;

    [JsonPropertyName("DpsAlertSeconds")]
    public int DpsAlertSeconds { get; set; } = 10;

    [JsonPropertyName("RepsStoppedSeconds")]
    public int RepsStoppedSeconds { get; set; } = 10;

    // The Stopped shooting grace period in seconds: a file without it loads 15.
    [JsonPropertyName("StoppedShootingSeconds")]
    public int StoppedShootingSeconds { get; set; } = 15;

    // Alerts to a Discord webhook (IDEAS #2), new after 2.3.42: a file without them loads off, critical only, only
    // while away, no link. The link is kept DPAPI-encrypted for the Windows user (WebhookSecret), never in plain.
    [JsonPropertyName("PushAlerts")]
    public int PushAlerts { get; set; }

    [JsonPropertyName("PushAlertsFrom")]
    public int PushAlertsFrom { get; set; }

    // @here / @everyone on a pushed critical alert (IDEAS #2, batch 30): a file without it loads 0 (nobody is mentioned).
    [JsonPropertyName("PushMention")]
    public int PushMention { get; set; }

    [JsonPropertyName("PushOnlyWhenAway")]
    public int PushOnlyWhenAway { get; set; } = 1;

    [JsonPropertyName("PushDiscordWebhook")]
    public string? PushDiscordWebhook { get; set; } = "";

    // Keep the PC awake while EVE runs (IDEAS #46), new after 2.3.42: a file without it loads off.
    [JsonPropertyName("KeepPcAwake")]
    public int KeepPcAwake { get; set; }

    // #138: on in a file without it, as the notes always were.
    [JsonPropertyName("ShowPointerNotes")]
    public int ShowPointerNotes { get; set; } = 1;

    // What the settings window's X and minimize button do: a file without these loads both off, as it always was.
    [JsonPropertyName("ExitWhenSettingsClosed")]
    public int ExitWhenSettingsClosed { get; set; }

    [JsonPropertyName("MinimizeToTray")]
    public int MinimizeToTray { get; set; }

    // Linux only (LinuxSupport.LinuxItems): a file without it loads off.
    [JsonPropertyName("DropClientFullscreen")]
    public int DropClientFullscreen { get; set; }

    // Client memory high (IDEAS #45), new after 2.3.42: a file without them loads 6144 MB, 1024 MB and 120 minutes.
    [JsonPropertyName("MemoryAlertMb")]
    public int MemoryAlertMb { get; set; } = 6144;

    [JsonPropertyName("MemoryGrowthMb")]
    public int MemoryGrowthMb { get; set; } = 1024;

    [JsonPropertyName("MemoryGrowthMinutes")]
    public int MemoryGrowthMinutes { get; set; } = 120;

    // The hotkey cheat sheet's key (IDEAS #16), new after 2.3.42: a file without it loads it unbound.
    [JsonPropertyName("HotkeySheetHotkey")]
    public string? HotkeySheetHotkey { get; set; } = "";

    // The downtime countdown and warnings (IDEAS #9), new after 2.3.42: a file without it loads them off.
    [JsonPropertyName("DowntimeWarnings")]
    public int DowntimeWarnings { get; set; }

    // The Tranquility-is-back-up tray note (IDEAS #34, P120), batch 26: a file without it loads it off.
    [JsonPropertyName("TranquilityBackUp")]
    public int TranquilityBackUp { get; set; }

    // The Not responding and Disconnected marks and the disconnect time (IDEAS #22, #47), batch 9: a file without them loads off, off, 60.
    [JsonPropertyName("ClientNotRespondingBadge")]
    public int ClientNotRespondingBadge { get; set; }

    [JsonPropertyName("ClientDisconnectedBadge")]
    public int ClientDisconnectedBadge { get; set; }

    [JsonPropertyName("DisconnectedSeconds")]
    public int DisconnectedSeconds { get; set; } = 60;

    // The Character idle minutes (IDEAS #7), batch 9: a file without it loads 5.
    [JsonPropertyName("IdleAlertMinutes")]
    public int IdleAlertMinutes { get; set; } = 5;

    // Focus mode's key, group and alerts switch (IDEAS #35), batch 10: a file without them loads unbound, "" and on.
    [JsonPropertyName("FocusModeHotkey")]
    public string? FocusModeHotkey { get; set; } = "";

    [JsonPropertyName("FocusModeGroup")]
    public string? FocusModeGroup { get; set; } = "";

    [JsonPropertyName("FocusModeShowAlerts")]
    public int FocusModeShowAlerts { get; set; } = 1;

    // Switch profiles by who is logged in (IDEAS #11), batch 10: a file without it loads off.
    [JsonPropertyName("AutoSelectProfile")]
    public int AutoSelectProfile { get; set; }

    // Take commands from other programs (IDEAS #39), batch 10: a file without it loads off.
    [JsonPropertyName("AcceptCommands")]
    public int AcceptCommands { get; set; }

    // Also take commands from programs that are not run as administrator (IDEAS #15), batch 11: a file without it loads off.
    [JsonPropertyName("AcceptCommandsUnelevated")]
    public int AcceptCommandsUnelevated { get; set; }

    // Let Stream Deck and other programs ask to connect (IDEAS #15, Plan 39 Ruling 24): ON in a file without it. Held as a nullable
    // int, read by the same tolerant converter as every other flag here (a hand-edited false, "x" or 5.5 never refuses the file),
    // and left out of the file while null, which is while it is on: the one key written only when it is off.
    [JsonPropertyName("AllowPairingRequests")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? AllowPairingRequests { get; set; }

    // The settings window's own key (IDEAS P5), batch 13: a file without it loads it unbound.
    [JsonPropertyName("OpenSettingsHotkey")]
    public string? OpenSettingsHotkey { get; set; } = "";

    // The command palette's key (IDEAS #14), batch 18: a file without it loads it unbound.
    [JsonPropertyName("CommandPaletteHotkey")]
    public string? CommandPaletteHotkey { get; set; } = "";

    // Weekly playtime per character (IDEAS P11), batch 19: a file without it loads it off.
    [JsonPropertyName("TrackPlaytime")]
    public int TrackPlaytime { get; set; }

    // A compact name bar instead of the main thumbnails (IDEAS #38), batch 30: a file without it loads it off.
    [JsonPropertyName("NameBarMode")]
    public int NameBarMode { get; set; }

    // A game pad can switch like a hotkey (IDEAS #43), batch 30: a file without these loads it off and unbound.
    [JsonPropertyName("GamepadEnabled")]
    public int GamepadEnabled { get; set; }

    [JsonPropertyName("GamepadBindings")]
    public string? GamepadBindings { get; set; } = "";

    [JsonPropertyName("AlertOpacityPercent")]
    public int AlertOpacityPercent { get; set; } = 100;

    [JsonPropertyName("AlertBorderThickness")]
    public int AlertBorderThickness { get; set; } = 3;

    // The repeat wait, the default alert sound and the last-resort flash colour were live-only until the settings
    // rework; a file without them loads 5 s, no sound and red.
    [JsonPropertyName("AlertCooldown")]
    public int AlertCooldown { get; set; } = 5;

    // Per-severity quiet times (IDEAS P28), new in the settings rework: a file without them loads off, 5 s each.
    [JsonPropertyName("AlertCooldownBySeverity")]
    public int AlertCooldownBySeverity { get; set; }

    [JsonPropertyName("AlertCooldownCritical")]
    public int AlertCooldownCritical { get; set; } = 5;

    [JsonPropertyName("AlertCooldownWarning")]
    public int AlertCooldownWarning { get; set; } = 5;

    [JsonPropertyName("AlertCooldownInfo")]
    public int AlertCooldownInfo { get; set; } = 5;

    [JsonPropertyName("AlertSoundFile")]
    public string? AlertSoundFile { get; set; } = "";

    [JsonPropertyName("AlertFlashColor")]
    public string? AlertFlashColor { get; set; } = "0xff0000";

    [JsonPropertyName("AlertHubEnabled")]
    public int AlertHubEnabled { get; set; } = 0;

    [JsonPropertyName("AlertHubX")]
    public int AlertHubX { get; set; }

    [JsonPropertyName("AlertHubY")]
    public int AlertHubY { get; set; }

    [JsonPropertyName("AlertToastDirection")]
    public int AlertToastDirection { get; set; } = 5;

    [JsonPropertyName("AlertToastDuration")]
    public int AlertToastDuration { get; set; } = 6;

    [JsonPropertyName("AlertHubAutoHide")]
    public int AlertHubAutoHide { get; set; }

    [JsonPropertyName("AlertHubAutoHideSeconds")]
    public int AlertHubAutoHideSeconds { get; set; } = 5;

    [JsonPropertyName("SuppressAlertHubToastForActiveClient")]
    public int SuppressAlertHubToastForActiveClient { get; set; }

    [JsonPropertyName("MuteActiveClientAlerts")]
    public int MuteActiveClientAlerts { get; set; }

    // The alert history (IDEAS #1), new after 2.3.42: a file without them loads on, kept 30 days.
    [JsonPropertyName("AlertHistoryEnabled")]
    public int AlertHistoryEnabled { get; set; } = 1;

    [JsonPropertyName("AlertHistoryDays")]
    public int AlertHistoryDays { get; set; } = 30;

    // IDEAS #30, new after 2.3.42: a file without it loads off.
    [JsonPropertyName("KeepAlertSnoozes")]
    public int KeepAlertSnoozes { get; set; }

    [JsonPropertyName("AlertColors")]
    public Dictionary<string, string>? AlertColors { get; set; }

    [JsonPropertyName("AlertSounds")]
    public Dictionary<string, string>? AlertSounds { get; set; }

    [JsonPropertyName("SoundCooldowns")]
    public Dictionary<string, int>? SoundCooldowns { get; set; }

    [JsonPropertyName("SeverityColors")]
    public Dictionary<string, string>? SeverityColors { get; set; }

    [JsonPropertyName("SeverityCooldowns")]
    public Dictionary<string, int>? SeverityCooldowns { get; set; }

    [JsonPropertyName("SeverityFlashRates")]
    public Dictionary<string, int>? SeverityFlashRates { get; set; }

    [JsonPropertyName("SeverityTrayNotify")]
    public Dictionary<string, int>? SeverityTrayNotify { get; set; }

    [JsonPropertyName("EnabledAlertTypes")]
    public Dictionary<string, int>? EnabledAlertTypes { get; set; }

    [JsonPropertyName("BadgeOnThumbnailAlertTypes")]
    public Dictionary<string, int>? BadgeOnThumbnailAlertTypes { get; set; }

    [JsonPropertyName("AlertSolidBorder")]
    public Dictionary<string, int>? AlertSolidBorder { get; set; }

    [JsonPropertyName("AlertDurations")]
    public Dictionary<string, int>? AlertDurations { get; set; }

    [JsonPropertyName("ShowAlertTextOnThumbnails")]
    public int ShowAlertTextOnThumbnails { get; set; } = 1;

    [JsonPropertyName("AlertTextPosition")]
    public string? AlertTextPosition { get; set; } = "Bottom";

    [JsonPropertyName("StaticThumbnails")]
    public int StaticThumbnails { get; set; }

    [JsonPropertyName("ShowAlertBadgeOnThumbnails")]
    public int ShowAlertBadgeOnThumbnails { get; set; } = 1;

    [JsonPropertyName("CustomColorPalette")]
    public int[]? CustomColorPalette { get; set; }

    [JsonPropertyName("SuspendThumbnailsWhenBackground")]
    public int SuspendThumbnailsWhenBackground { get; set; }

    [JsonPropertyName("CycleExclusionBadgePosition")]
    public string? CycleExclusionBadgePosition { get; set; }

    [JsonPropertyName("EnableChatLogMonitoring")]
    public int EnableChatLogMonitoring { get; set; } = 1;

    [JsonPropertyName("EnableGameLogMonitoring")]
    public int EnableGameLogMonitoring { get; set; } = 1;

    [JsonPropertyName("ChatLogDirectory")]
    public string? ChatLogDirectory { get; set; } = "";

    [JsonPropertyName("GameLogDirectory")]
    public string? GameLogDirectory { get; set; } = "";

    [JsonPropertyName("StatOverlayConfig")]
    public Dictionary<string, Dictionary<string, int>>? StatOverlayConfig { get; set; }

    /// <summary>Canonical global metric bitmask (new per-metric format).</summary>
    [JsonPropertyName("GlobalStatMetrics")]
    public long? GlobalStatMetrics { get; set; }

    // Legacy category-level master switches — kept only for one-shot migration into
    // GlobalStatMetrics the first time an old config is loaded. Never written again.
    [JsonPropertyName("ShowDpsOverlay")]
    public int? ShowDpsOverlay { get; set; }

    [JsonPropertyName("ShowLogiOverlay")]
    public int? ShowLogiOverlay { get; set; }

    [JsonPropertyName("ShowMiningOverlay")]
    public int? ShowMiningOverlay { get; set; }

    [JsonPropertyName("ShowRattingOverlay")]
    public int? ShowRattingOverlay { get; set; }

    [JsonPropertyName("IncludeNpcDamage")]
    public int? IncludeNpcDamage { get; set; }

    [JsonPropertyName("StatOverlayEnabled")]
    public int StatOverlayEnabled { get; set; } = 1;

    [JsonPropertyName("StatOverlayFontSize")]
    public int StatOverlayFontSize { get; set; } = 8;

    [JsonPropertyName("StatOverlayOpacity")]
    public int StatOverlayOpacity { get; set; } = 200;

    [JsonPropertyName("StatOverlayBgColor")]
    public string? StatOverlayBgColor { get; set; } = "#1a1a2e";

    [JsonPropertyName("StatOverlayTextColor")]
    public string? StatOverlayTextColor { get; set; } = "#00FF88";

    // #137: a file without these three loads the look the stats windows always had.
    [JsonPropertyName("StatOverlayBgOpacity")]
    public int StatOverlayBgOpacity { get; set; } = 208;

    [JsonPropertyName("StatOverlayAnchor")]
    public string? StatOverlayAnchor { get; set; } = "TopLeft";

    [JsonPropertyName("StatOverlayShowName")]
    public int StatOverlayShowName { get; set; } = 1;

    [JsonPropertyName("StatLogEnabled")]
    public int StatLogEnabled { get; set; }

    [JsonPropertyName("StatLogPath")]
    public string? StatLogPath { get; set; } = "";

    [JsonPropertyName("StatLogRetentionDays")]
    public int StatLogRetentionDays { get; set; } = 30;

    // New in the ideas batch (IDEAS P32): a file without it loads off, every hit counts.
    [JsonPropertyName("StatsExcludeNpcDamage")]
    public int StatsExcludeNpcDamage { get; set; }

    [JsonPropertyName("StatWindowPositions")]
    public Dictionary<string, ThumbnailRect>? StatWindowPositions { get; set; }

    [JsonPropertyName("RTSS_Enabled")]
    public int RTSS_Enabled { get; set; }

    [JsonPropertyName("RTSS_IdleFPS")]
    public int RTSS_IdleFPS { get; set; } = 15;

    [JsonPropertyName("RTSS_ShowFPS")]
    public int RTSS_ShowFPS { get; set; }

    [JsonPropertyName("FpsOverlayMarginX")]
    public int FpsOverlayMarginX { get; set; } = -1;

    [JsonPropertyName("FpsOverlayMarginY")]
    public int FpsOverlayMarginY { get; set; } = -1;

    [JsonPropertyName("FpsOverlayTextSize")]
    public int FpsOverlayTextSize { get; set; }

    [JsonPropertyName("Language")]
    public string? Language { get; set; } = "";

    [JsonPropertyName("CharSelect_CyclingEnabled")]
    public int CharSelectCyclingEnabled { get; set; }

    [JsonPropertyName("CharSelect_ForwardHotkey")]
    public string? CharSelectForwardHotkey { get; set; } = "";

    [JsonPropertyName("CharSelect_BackwardHotkey")]
    public string? CharSelectBackwardHotkey { get; set; } = "";

    [JsonPropertyName("SettingsWindowWidth")]
    public int SettingsWindowWidth { get; set; } = 1080;

    [JsonPropertyName("SettingsWindowHeight")]
    public int SettingsWindowHeight { get; set; } = 1080;

    [JsonPropertyName("SettingsUiFontSize")]
    public int SettingsUiFontSize { get; set; } = 12;

    [JsonPropertyName("ReceivePreReleaseUpdates")]
    public int ReceivePreReleaseUpdates { get; set; }

    [JsonPropertyName("CheckForUpdatesOnStartup")]
    public int CheckForUpdatesOnStartup { get; set; } = 1;

    [JsonPropertyName("ShowBroadcastKeyHud")]
    public int ShowBroadcastKeyHud { get; set; }

    [JsonPropertyName("BroadcastHudX")]
    public int BroadcastHudX { get; set; }

    [JsonPropertyName("BroadcastHudY")]
    public int BroadcastHudY { get; set; }

    [JsonPropertyName("AutoSoloClientAudio")]
    public int AutoSoloClientAudio { get; set; }

    [JsonPropertyName("MuteAllClientAudioWhenNoneActive")]
    public int MuteAllClientAudioWhenNoneActive { get; set; }

    [JsonPropertyName("EveManagerUseESI")]
    public int EveManagerUseESI { get; set; } = 1;

    [JsonPropertyName("EveBackupDir")]
    public string? EveBackupDir { get; set; } = "";

    [JsonPropertyName("EveSettingsDir")]
    public string? EveSettingsDir { get; set; } = "";

    [JsonPropertyName("AccountCharacterMap")]
    public Dictionary<string, List<string>>? AccountCharacterMap { get; set; }

    [JsonPropertyName("AccountLabels")]
    public Dictionary<string, string>? AccountLabels { get; set; }

    [JsonPropertyName("ThumbnailGroups")]
    public List<ThumbnailGroup>? ThumbnailGroups { get; set; }

    [JsonPropertyName("Minimize_Delay")]
    public int MinimizeDelay { get; set; } = 100;

    [JsonPropertyName("ShowProcessStats")]
    public int ShowProcessStats { get; set; }

    [JsonPropertyName("ProcessStatsTextSize")]
    public int ProcessStatsTextSize { get; set; } = 9;

    [JsonPropertyName("QuickSwitchHotkey")]
    public string? QuickSwitchHotkey { get; set; } = "";

    [JsonPropertyName("QuickSwitchCardOrder")]
    public List<string>? QuickSwitchCardOrder { get; set; }

    [JsonPropertyName("ThumbnailAnnotations")]
    public Dictionary<string, string>? ThumbnailAnnotations { get; set; } = new();

    [JsonPropertyName("ThumbnailLabelStyles")]
    public Dictionary<string, ThumbnailLabelStyle>? ThumbnailLabelStyles { get; set; } = new();

    // ── Under Fire Indicator ────────────────────────────────────────
    // Default 1 (enabled) to match AppSettings default; previously unmapped,
    // which caused user toggles to be lost on restart (issue #18).
    [JsonPropertyName("EnableUnderFireIndicator")]
    public int EnableUnderFireIndicator { get; set; } = 1;

    [JsonPropertyName("UnderFireTimeoutSeconds")]
    public int UnderFireTimeoutSeconds { get; set; } = 5;
}

// ── AHK EveManager ────────────────────────────────────────────────

public class AhkEveManager
{
    [JsonPropertyName("CharNameCache")]
    public Dictionary<string, AhkCharCacheEntry>? CharNameCache { get; set; }
}

public class AhkCharCacheEntry
{
    [JsonPropertyName("fetched")]
    public string? Fetched { get; set; }

    [JsonPropertyName("method")]
    public string? Method { get; set; }

    [JsonPropertyName("name")]
    public string? Name { get; set; }
}

public class AhkEveManagerConverter : JsonConverter<AhkEveManager>
{
    public override AhkEveManager? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            // AHK serializes uninitialized objects as empty strings
            reader.GetString(); 
            return null;
        }

        if (reader.TokenType == JsonTokenType.StartObject)
        {
            var result = new AhkEveManager();
            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                if (reader.TokenType == JsonTokenType.PropertyName)
                {
                    string propName = reader.GetString() ?? "";
                    reader.Read();
                    if (propName.Equals("CharNameCache", StringComparison.OrdinalIgnoreCase))
                    {
                        if (reader.TokenType == JsonTokenType.StartObject)
                        {
                            result.CharNameCache = JsonSerializer.Deserialize<Dictionary<string, AhkCharCacheEntry>>(ref reader, options);
                        }
                        else
                        {
                            reader.Skip();
                        }
                    }
                    else
                    {
                        reader.Skip();
                    }
                }
            }
            return result;
        }

        reader.Skip();
        return null;
    }

    public override void Write(Utf8JsonWriter writer, AhkEveManager value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        if (value.CharNameCache != null)
        {
            writer.WritePropertyName("CharNameCache");
            JsonSerializer.Serialize(writer, value.CharNameCache, options);
        }
        writer.WriteEndObject();
    }
}
