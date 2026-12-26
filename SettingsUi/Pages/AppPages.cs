using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.Services;

namespace EveMultiPreview.SettingsUi;

/// <summary>Spec §5 App group: General, Profiles &amp; backups, About &amp; updates, Diagnostics.</summary>
public static class AppPages
{
    /// <summary>App settings › Look (UI styles spec §9.1).</summary>
    public const string LookId = "app.look";

    public static IReadOnlyList<PageDef> All => new[] { General(), Look(), Profiles(), About(), Diagnostics() };

    public static IReadOnlyList<HelpTopic> Help => new[]
    {
        new HelpTopic("app.general", "language", new[] { "app.general.language", "app.general.scale" }),
        new HelpTopic("app.general", "startup", new[] { "app.general.startupSettings", "app.general.startWithWindows" }),
        new HelpTopic("app.general", "window", new[] { "app.general.exitOnClose", "app.general.minimizeToTray" }),
        new HelpTopic("app.general", "notes", new[] { "app.general.notes" }),
        new HelpTopic("app.general", "keepAwake", new[] { "app.general.keepAwake" }),
        new HelpTopic("app.general", "downtime", new[] { "app.general.downtime" }),
        new HelpTopic("app.general", "tranquility", new[] { "app.general.tranquility" }),
        new HelpTopic("app.general", "jumpCalibration", new[] { "app.general.jumpCalibration" }),
        new HelpTopic("app.general", "commands", new[] { "app.general.acceptCommands" }),
        new HelpTopic("app.general", "pairing", new[] { "app.general.allowPairingRequests" }),
        new HelpTopic("app.general", "buttons", new[] { EditorIds.CommandButtonsEditor }),
        new HelpTopic("app.general", "commandsAdmin", new[] { "app.general.acceptCommandsUnelevated" }),
        new HelpTopic("app.general", "recent", new[] { EditorIds.RecentChangesEditor }),
        new HelpTopic(LookId, "look", new[] { EditorIds.LookGallery }),
        new HelpTopic(LookId, "theme", new[] { "app.look.followTheme" }),
        new HelpTopic(LookId, "contrast", new[] { "app.look.followContrast" }),
        new HelpTopic("app.diagnostics", "logs", new[]
        {
            "app.diagnostics.injection", "app.diagnostics.cycling", "app.diagnostics.windowHooks",
            "app.diagnostics.dwm", "app.diagnostics.alerts", "app.diagnostics.folder",
        }),
        new HelpTopic("app.diagnostics", "errors", new[] { "app.diagnostics.errorLog" }),
        new HelpTopic("app.diagnostics", "report", new[] { "app.diagnostics.bugReport" }),
        new HelpTopic("app.diagnostics", "playtime", new[] { "app.diagnostics.trackPlaytime", "app.diagnostics.playtimeHistory" }),
        new HelpTopic("app.profiles", "profiles", new[] { "app.profiles.current" }),
        new HelpTopic("app.profiles", "auto", new[] { "app.profiles.autoSelect", EditorIds.AutoProfileEditor }),
        new HelpTopic("app.profiles", "backups", new[] { "app.profiles.backup" }),
        new HelpTopic("app.about", "updates", new[] { "app.about.links", "app.about.checkOnStartup", "app.about.preRelease", "app.about.installVersion" }),
        new HelpTopic("app.about", "window", new[] { "app.about.useOldWindow" }),
        new HelpTopic("app.about", "fonts", new[] { EditorIds.FontLicencesEditor }),
        new HelpTopic("app.about", "uninstall", new[] { "app.about.uninstallRow" }),
    };

    private static PageDef General() => new("app.general", NavGroup.App, new[]
    {
        new SectionDef("app.general.display", new PageItem[]
        {
            new SettingItem(Setting.Choice("app.general.language", s => s.Language, LanguageOptions()) with
            {
                // Same live switch as the old window; Reload re-reads cards, help, search and the CJK font.
                OnChanged = ctx => { LocalizationService.SetLanguage(ctx.S.Language); ctx.Host.Reload(); },
                Replaces = new[] { "CmbLanguage" },
            }),
            // A dropdown, not the old slider: scaling the window moved the slider under the
            // mouse, which needed a drag-completed workaround (and arrow keys never applied).
            new SettingItem(Setting.Choice("app.general.scale", s => s.SettingsUiFontSize, ScaleOptions()) with
            {
                OnChanged = ctx => ctx.Host.Reload(),
                Replaces = new[] { "SliderUiScale" },
            }),
        }),
        new SectionDef("app.general.startup", new PageItem[]
        {
            new SettingItem(Setting.Choice("app.general.startupSettings", s => s.StartupSettings, new[]
            {
                new ChoiceOption(StartupSettingsMode.Off, "L.S.Opt.StartupOff"),
                new ChoiceOption(StartupSettingsMode.Open, "L.S.Opt.StartupOpen"),
                new ChoiceOption(StartupSettingsMode.OpenMinimized, "L.S.Opt.StartupMinimized"),
            }) with { Replaces = new[] { "CmbStartupSettings" } }),
            // Not in the settings file: the Windows Run key (Services/StartWithWindows).
            new SettingItem(Setting.Custom("app.general.startWithWindows", SettingKind.Toggle,
                _ => StartWithWindows.IsEnabled(),
                (_, v) => StartWithWindows.Set(v is true),
                binds: Array.Empty<string>()) with { External = true, Replaces = new[] { "ChkStartWithWindows" } }),
        }),
        // Read when the window is closed or minimized, so a change only saves.
        new SectionDef("app.general.window", new PageItem[]
        {
            new SettingItem(Setting.Toggle("app.general.exitOnClose", s => s.ExitWhenSettingsClosed)),
            new SettingItem(Setting.Toggle("app.general.minimizeToTray", s => s.MinimizeToTray)),
        }),
        // IDEAS batch 8: App reads both on its half-second timer, so a change only saves.
        new SectionDef("app.general.session", new PageItem[]
        {
            new SettingItem(Setting.Toggle("app.general.notes", s => s.ShowPointerNotes)),   // read at every note (#138)
            new SettingItem(Setting.Toggle("app.general.keepAwake", s => s.KeepPcAwake)),
            new SettingItem(Setting.Toggle("app.general.downtime", s => s.DowntimeWarnings)),
            // IDEAS #34, P120: App polls on its half-second timer, so a change only saves. The status check itself is not
            // wired until the owner approves it (TranquilityWatch.LiveCheckApproved); the line says so while the switch is on.
            new SettingItem(Setting.Toggle("app.general.tranquility", s => s.TranquilityBackUp)),
            new InfoItem("app.general.tranquilityWaiting", InfoSeverity.Info)
                { ShowIf = s => s.TranquilityBackUp && !TranquilityWatch.LiveCheckApproved },
        }),
        // The thumbnail menu's Open range on Dotlan ›: read each time the menu opens, so a change only saves.
        new SectionDef("app.general.lookup", new PageItem[]
        {
            new SettingItem(Setting.Number("app.general.jumpCalibration", s => s.DotlanJumpCalibration, 0, 5)),
        }),
        // IDEAS #39: App opens or closes the pipe after every settings change (FollowCommandServer).
        new SectionDef("app.general.control", new PageItem[]
        {
            new SettingItem(Setting.Toggle("app.general.acceptCommands", s => s.AcceptCommands)),
            // IDEAS #15, Plan 39 Ruling 24: always shown. App reads it with the first switch (FollowCommandServer): off with commands off = no pipe.
            new SettingItem(Setting.Toggle("app.general.allowPairingRequests", s => s.AllowPairingRequests)),
            // IDEAS #15, Plan 38: always shown, with its "Make Stream Deck buttons" button. The question that button asks turns the two
            // switches on (through the normal save); while commands are on the card also lists the commands to copy, save or try.
            new EditorItem(EditorIds.CommandButtonsEditor),
            // IDEAS #15: App reads it with the first switch (FollowCommandServer); it only matters while MultiPreview is elevated.
            new SettingItem(Setting.Toggle("app.general.acceptCommandsUnelevated", s => s.AcceptCommandsUnelevated) with { ShowIf = s => s.AcceptCommands }),
        }),
        // IDEAS P17: writes no setting; lists this run's changes to the simple cards and undoes one that is still as it was left.
        new SectionDef("app.general.recent", new PageItem[]
        {
            new EditorItem(EditorIds.RecentChangesEditor),
        }),
    });

    /// <summary>UI styles spec §9.1: the look of the app, a gallery of the looks. An App page, so Simple mode has it too.
    /// Its second section, Windows light and dark (IDEAS P3): the switch that shows Daylight while Windows' app theme is
    /// light, and while it does a line that says why the pick does not show. Its third, Windows contrast themes (spec §12):
    /// the switch, and while High contrast is drawn in Windows' colours a line that says why the pick does not show (O25).</summary>
    private static PageDef Look() => new(LookId, NavGroup.App, new[]
    {
        new SectionDef("app.look.look", new PageItem[]
        {
            new EditorItem(EditorIds.LookGallery) { Binds = new[] { "AppSettings.UiStyle" } },
        }),
        new SectionDef("app.look.theme", new PageItem[]
        {
            // IDEAS P3: App reads the key with the saved look (ApplySavedLook); the switch draws at once and saves.
            new SettingItem(Setting.Toggle("app.look.followTheme", s => s.UiStyleFollowWindows) with
            {
                OnChanged = ctx => { UiStyles.FollowWindowsTheme(ctx.S.UiStyleFollowWindows); ctx.Host.Reload(); },
            }),
            new InfoItem("app.look.themeOn", InfoSeverity.Info) { ShowIf = _ => UiStyles.ShowsWindowsTheme },
        }),
        new SectionDef("app.look.contrast", new PageItem[]
        {
            new SettingItem(Setting.Toggle("app.look.followContrast", s => s.UiStyleFollowContrast) with
            {
                OnChanged = ctx => { UiStyles.FollowWindowsContrast(ctx.S.UiStyleFollowContrast); ctx.Host.Reload(); },
            }),
            new InfoItem("app.look.contrastOn", InfoSeverity.Info) { ShowIf = _ => UiStyles.ShowsWindowsContrast },
        }),
    });

    private static PageDef Profiles() => new("app.profiles", NavGroup.App, new[]
    {
        new SectionDef("app.profiles.profiles", new PageItem[]
        {
            new EditorItem("app.profiles.current")
            {
                Binds = new[] { "AppSettings.LastUsedProfile", "AppSettings.Profiles" },
                Replaces = new[] { "OnCopyLayout", "CmbProfiles", "OnProfileChanged", "OnCreateProfile", "OnDeleteProfile" },
            },
        }),
        // IDEAS #11: App reads both on its half-second timer (AutoProfile), so a change only saves.
        new SectionDef("app.profiles.auto", new PageItem[]
        {
            new SettingItem(Setting.Toggle("app.profiles.autoSelect", s => s.AutoSelectProfile)),
            new EditorItem(EditorIds.AutoProfileEditor)
            {
                Binds = new[] { "Profile.AutoSelectCharacters" },
                ShowIf = s => s.AutoSelectProfile,
            },
        }),
        new SectionDef("app.profiles.backups", new PageItem[]
        {
            // IDEAS #57: %APPDATA%\EVE MultiPreview, or the exe folder when portable.
            new InfoItem("app.profiles.folderText", InfoSeverity.Info) { Args = _ => new object[] { AppPaths.ConfigDir } },
            new ActionRow("app.profiles.backup", new[]
            {
                new ActionDef("app.profiles.backupNow", SettingsBackup.BackupInteractive) { Replaces = new[] { "OnBackupConfig" } },
                new ActionDef("app.profiles.export", SettingsBackup.ExportInteractive) { Replaces = new[] { "OnExportSettings" } },
                // ImportInteractive asks for confirmation itself, after checking the file is valid.
                new ActionDef("app.profiles.import", SettingsBackup.ImportInteractive) { Replaces = new[] { "OnImportSettings" } },
                new ActionDef("app.profiles.openFolder", _ => DiagnosticsService.OpenFolder(AppPaths.ConfigDir)),
            }),
        }),
    });

    private static PageDef About() => new("app.about", NavGroup.App, new[]
    {
        new SectionDef("app.about.version", new PageItem[]
        {
            new InfoItem("app.about.versionText", InfoSeverity.Info) { Args = _ => new object[] { AboutActions.VersionText } },
            new ActionRow("app.about.links", new[]
            {
                new ActionDef("app.about.checkNow", AboutActions.CheckNow) { Replaces = new[] { "BtnCheckVersion" } },
                new ActionDef("app.about.github", _ => AboutActions.OpenGitHub()) { Replaces = new[] { "OnOpenGitHub" } },
            }),
        }),
        new SectionDef("app.about.updates", new PageItem[]
        {
            new SettingItem(Setting.Toggle("app.about.checkOnStartup", s => s.CheckForUpdatesOnStartup) with { Replaces = new[] { "ChkCheckUpdatesOnStartup" } }),
            new SettingItem(Setting.Toggle("app.about.preRelease", s => s.ReceivePreReleaseUpdates) with { Replaces = new[] { "ChkPreReleaseUpdates" } }),
            new EditorItem("app.about.installVersion") { Replaces = new[] { "CmbOtherVersion", "BtnInstallVersion" } },
        }),
        new SectionDef("app.about.window", new PageItem[]
        {
            new SettingItem(Setting.Toggle("app.about.useOldWindow", s => s.UseLegacySettingsWindow) with
            {
                OnChanged = ctx => ctx.Host.Toast(SettingsContext.Str("L.S.app.about.useOldWindow.Toast")),
            }),
        }),
        // UI styles spec §11.1: the typefaces the looks carry, and their licences.
        new SectionDef("app.about.fonts", new PageItem[]
        {
            new EditorItem(EditorIds.FontLicencesEditor),
        }),
        // IDEAS P16: removes MultiPreview's own Windows entries and, if asked, its settings folder, then closes it. The
        // button asks for itself (two answers and Cancel), so it is not flagged Confirm.
        new SectionDef("app.about.uninstall", new PageItem[]
        {
            new ActionRow("app.about.uninstallRow", new[]
            {
                new ActionDef("app.about.cleanUninstall", CleanUninstallActions.Run) { Destructive = true },
            }),
        }),
    });

    private static PageDef Diagnostics() => new("app.diagnostics", NavGroup.App, new[]
    {
        // IDEAS #55: errors MultiPreview handled and kept running after, and a last session that didn't close.
        // Both lines read their value each time the page is built or refreshed, not once at startup.
        new SectionDef("app.diagnostics.errors", new PageItem[]
        {
            new InfoItem("app.diagnostics.errorCount", InfoSeverity.Warning)
            {
                ShowIf = _ => ErrorLog.Shared.Count > 0,
                Args = _ => new object[] { ErrorLog.Shared.Count },
            },
            new InfoItem("app.diagnostics.uncleanExit", InfoSeverity.Warning)
            {
                ShowIf = _ => RunMarker.PreviousUncleanStart != null,
                Args = _ => new object[] { RunMarker.PreviousUncleanStart?.ToString("g", CultureInfo.CurrentCulture) ?? "" },
            },
            new ActionRow("app.diagnostics.errorLog", new[]
            {
                new ActionDef("app.diagnostics.openErrorLog", _ => DiagnosticsService.OpenErrorLog()),
            }),
        }),
        // IDEAS #23: a zip for a bug report, made on this PC and shown before it is saved; nothing is sent.
        new SectionDef("app.diagnostics.report", new PageItem[]
        {
            new ActionRow("app.diagnostics.bugReport", new[] { new ActionDef("app.diagnostics.createReport", BugReportActions.Open) }),
        }),
        // IDEAS P11: the thumbnail text's {week}. ThumbnailManager reads the switch on its one-second tick, so a change only saves.
        // The button is always there: playtime.json can be left from an earlier time with the switch off.
        new SectionDef("app.diagnostics.playtime", new PageItem[]
        {
            new SettingItem(Setting.Toggle("app.diagnostics.trackPlaytime", s => s.TrackPlaytime)),
            new ActionRow("app.diagnostics.playtimeHistory", new[]
            {
                new ActionDef("app.diagnostics.clearPlaytime", PlaytimeActions.Clear) { Confirm = true, Destructive = true },
            }),
        }),
        new SectionDef("app.diagnostics.logs", new PageItem[]
        {
            new InfoItem("app.diagnostics.note", InfoSeverity.Info),
            new SettingItem(Setting.Toggle("app.diagnostics.injection", s => s.EnableDebugLogging_Injection) with { Replaces = new[] { "ChkDebugInjection" } }),
            new SettingItem(Setting.Toggle("app.diagnostics.cycling", s => s.EnableDebugLogging_Cycling) with { Replaces = new[] { "ChkDebugCycling" } }),
            new SettingItem(Setting.Toggle("app.diagnostics.windowHooks", s => s.EnableDebugLogging_WindowHooks) with { Replaces = new[] { "ChkDebugWindowHooks" } }),
            new SettingItem(Setting.Toggle("app.diagnostics.dwm", s => s.EnableDebugLogging_DWM) with { Replaces = new[] { "ChkDebugDwm" } }),
            new SettingItem(Setting.Toggle("app.diagnostics.alerts", s => s.EnableDebugLogging_Alerts) with { Replaces = new[] { "ChkDebugAlerts" } }),
            new ActionRow("app.diagnostics.folder", new[]
            {
                new ActionDef("app.diagnostics.openLogs", _ => DiagnosticsService.OpenLogsFolder()) { Replaces = new[] { "OnOpenLogsFolder" } },
            }),
        }),
    });

    /// <summary>"" = Automatic (Windows language, LocalizationService.Resolve), then the native names.</summary>
    private static IReadOnlyList<ChoiceOption> LanguageOptions() =>
        new[] { new ChoiceOption("", "L.S.Opt.LanguageAuto") }
            .Concat(LocalizationService.Languages.Select(l => new ChoiceOption(l.Code, "") { Literal = l.Name }))
            .ToList();

    /// <summary>SettingsUiFontSize 9–20 pt, shown as the window scale it gives (size / 12).</summary>
    private static IReadOnlyList<ChoiceOption> ScaleOptions() =>
        Enumerable.Range(9, 12).Select(pt => new ChoiceOption(pt, "") { Literal = $"{Math.Round(pt * 100 / 12.0)}%" }).ToList();
}
