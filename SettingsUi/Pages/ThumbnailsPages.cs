using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq.Expressions;
using EveMultiPreview.Models;
using EveMultiPreview.Services;

namespace EveMultiPreview.SettingsUi;

/// <summary>Spec §5 Thumbnails: Appearance, Text &amp; borders, Layout &amp; screens, Visibility, Crop windows.</summary>
public static class ThumbnailsPages
{
    public const string AppearanceId = "thumbs.appearance";
    public const string TextId = "thumbs.text";
    public const string LayoutId = "thumbs.layout";
    public const string VisibilityId = "thumbs.visibility";
    /// <summary>The page the character page's crop link opens.</summary>
    public const string CropsId = CharacterPage.CropsPageId;

    public static IReadOnlyList<PageDef> All => new[] { Appearance(), Text(), Layout(), Visibility(), Crops() };

    public static IReadOnlyList<HelpTopic> Help => new[]
    {
        new HelpTopic(AppearanceId, "size", new[]
        {
            "thumbs.appearance.resizeAll", "thumbs.appearance.individualResize", "thumbs.appearance.lockAspect", "thumbs.appearance.minSizeOn",
            "thumbs.appearance.minWidth", "thumbs.appearance.minHeight",
        }),
        new HelpTopic(AppearanceId, "look", new[]
        {
            "thumbs.appearance.opacity", "thumbs.appearance.opacityOnHover", "thumbs.appearance.hoverZoom",
            "thumbs.appearance.hoverScale", "thumbs.appearance.background",
        }),
        new HelpTopic(TextId, "text", new[]
        {
            "thumbs.text.showText", "thumbs.text.showSystem", "thumbs.text.showTimer", "thumbs.text.color",
            "thumbs.text.font", "thumbs.text.size", "thumbs.text.marginX", "thumbs.text.marginY",
        }),
        new HelpTopic(TextId, "template", new[] { EditorIds.TextTemplateEditor }),
        new HelpTopic(TextId, "streamer", new[] { "thumbs.text.streamer" }),
        new HelpTopic(TextId, "stats", new[] { "thumbs.text.showStats", "thumbs.text.statsSize" }),
        new HelpTopic(TextId, "borders", new[]
        {
            "thumbs.text.highlight", "thumbs.text.highlightColor", "thumbs.text.highlightWidth", "thumbs.text.highlightInGroup",
            "thumbs.text.inactiveColor", "thumbs.text.inactiveWidth", "thumbs.text.cornerRadius", "thumbs.text.autoBorders", "thumbs.text.groupBorders",
        }),
        new HelpTopic(TextId, "marks", new[] { "thumbs.text.badgePosition" }),
        new HelpTopic(TextId, "clientState", new[] { "thumbs.text.notResponding", "thumbs.text.disconnected", "thumbs.text.disconnectSeconds" }),
        new HelpTopic(LayoutId, "screens", new[]
        {
            "thumbs.layout.monitor", "thumbs.layout.identifyRow", "thumbs.layout.startX", "thumbs.layout.startY",
            "thumbs.layout.startWidth", "thumbs.layout.startHeight", "thumbs.layout.gap",
        }),
        new HelpTopic(LayoutId, "lining", new[] { "thumbs.layout.snap", "thumbs.layout.snapDistance", "thumbs.layout.confine", "thumbs.layout.lock" }),
        new HelpTopic(LayoutId, "presets", new[] { "thumbs.layout.autoOnMonitorChange", "thumbs.layout.presets" }),
        new HelpTopic(LayoutId, "align", new[] { "thumbs.layout.align" }),
        new HelpTopic(LayoutId, "history", new[] { "thumbs.layout.history" }),
        new HelpTopic(VisibilityId, "stacking", new[]
        {
            "thumbs.visibility.alwaysOnTop", "thumbs.visibility.aboveClients", "thumbs.visibility.hideOnLostFocus", "thumbs.visibility.hideActive", "thumbs.visibility.hideLone",
        }),
        new HelpTopic(VisibilityId, "nameBar", new[] { "thumbs.nameBar" }),
        new HelpTopic(VisibilityId, "login", new[] { "thumbs.visibility.notLoggedIn", "thumbs.visibility.notLoggedInColor" }),
        new HelpTopic(VisibilityId, "pip", new[] { "thumbs.visibility.pipTable" }),
        new HelpTopic(CropsId, "crops", new[] { "thumbs.crops.enabled", "thumbs.crops.off", "thumbs.crops.editor" }),
        new HelpTopic(CropsId, "options", new[] { "thumbs.crops.editor", "thumbs.crops.alwaysOnTop" }),
    };

    private static SettingItem Toggle(string id, Expression<Func<AppSettings, bool>> prop, ApplyScope apply, params string[] replaces) =>
        new(Setting.Toggle(id, prop, apply) with { Replaces = replaces });

    /// <summary>A thumbnail colour: only what ThumbnailManager.ParseColor paints, stored the way the old
    /// window stored it (ThumbnailFields.StoreColour). <paramref name="allowEmpty"/> where empty means none.</summary>
    private static SettingDescriptor Colour(string id, Expression<Func<AppSettings, string>> prop, ApplyScope apply, bool allowEmpty = false)
    {
        var d = Setting.Color(id, prop, apply);
        return d with
        {
            Set = (s, v) => d.Set(s, ThumbnailFields.StoreColour(v as string)),
            Validate = v => ThumbnailFields.IsPaintable(v as string, allowEmpty) ? null : Setting.ErrColor,
        };
    }

    /// <summary>A size stored as text (ThumbnailTextSize, ProcessStatsTextSize): shown as a number, stored as
    /// a whole number (ThumbnailFields.WriteSize). Unreadable text shows <paramref name="fallback"/>.</summary>
    private static SettingDescriptor TextSize(string id, Expression<Func<AppSettings, string>> prop, double fallback,
        double min, double max, ApplyScope apply)
    {
        var text = Setting.Text(id, prop, apply);   // the Get, Set and Binds of the text property
        return Setting.Custom(id, SettingKind.Number,
            s => ThumbnailFields.ReadSize(text.Get(s) as string, fallback),
            (s, v) => text.Set(s, ThumbnailFields.WriteSize(v)),
            text.Binds, apply) with
        {
            Min = min, Max = max, UnitKey = "L.S.Unit.Pt",
            Validate = v => Setting.RangeError(v, min, max),
        };
    }

    private static SettingItem Number<T>(string id, Expression<Func<AppSettings, T>> prop, double min, double max,
        ApplyScope apply, params string[] replaces)
    {
        var d = Setting.Number(id, prop, min, max, "L.S.Unit.Px", apply);
        // The margins and the start place are doubles in the model, but the old boxes stored whole numbers
        // (the runtime casts to int): round half away from zero, so "5.5" stores 6.
        if (typeof(T) == typeof(double))
        {
            var set = d.Set;
            d = d with { Set = (s, v) => set(s, Math.Round(Convert.ToDouble(v, CultureInfo.InvariantCulture), MidpointRounding.AwayFromZero)) };
        }
        return new(d with { Replaces = replaces });
    }

    /// <summary>One side of the resize limit (IDEAS P26): whole pixels, shown while the limit is on.</summary>
    private static SettingItem MinSize(string id, Expression<Func<AppSettings, double>> prop, string replaces)
    {
        var item = Number(id, prop, ThumbnailManager.MinFloor, ThumbnailManager.MaxFloor, ApplyScope.Thumbnails, replaces);
        return new(item.Setting with { ShowIf = s => s.ThumbnailMinimumSizeEnabled });
    }

    private static PageDef Appearance() => new(AppearanceId, NavGroup.Thumbnails, new[]
    {
        new SectionDef("thumbs.appearance.size", new PageItem[]
        {
            new EditorItem("thumbs.appearance.resizeAll")
            {
                Binds = new[] { "AppSettings.ThumbnailStartLocation" },
                Replaces = new[] { "TxtResizeAllW", "TxtResizeAllH", "OnApplySizeToAll" },
            },
            // Read at each resize gesture: Save is enough.
            Toggle("thumbs.appearance.individualResize", s => s.IndividualThumbnailResize, ApplyScope.Save, "ChkIndividualResize"),
            // IDEAS P7: ApplySettings hands every thumbnail the switch, so a re-apply makes it live.
            Toggle("thumbs.appearance.lockAspect", s => s.LockResizeAspect, ApplyScope.Thumbnails),
            // The drag-resize floor (IDEAS P26). ApplySettings hands every thumbnail its floor, so a re-apply makes it live.
            Toggle("thumbs.appearance.minSizeOn", s => s.ThumbnailMinimumSizeEnabled, ApplyScope.Thumbnails),
            MinSize("thumbs.appearance.minWidth", s => s.ThumbnailMinimumSize.Width, "TxtMinWidth"),
            MinSize("thumbs.appearance.minHeight", s => s.ThumbnailMinimumSize.Height, "TxtMinHeight"),
        }),
        new SectionDef("thumbs.appearance.seeThrough", new PageItem[]
        {
            // Home's card again: live while dragging, as the old slider.
            new SettingItem(Setting.Custom("thumbs.appearance.opacity", SettingKind.Slider,
                s => OpacityPercent.FromByte(s.ThumbnailOpacity),
                (s, v) => s.ThumbnailOpacity = OpacityPercent.ToByte(Convert.ToDouble(v, CultureInfo.InvariantCulture)),
                binds: new[] { "AppSettings.ThumbnailOpacity" }, apply: ApplyScope.Opacity) with
            {
                Min = 0, Max = 100, Step = 1, UnitKey = "L.S.Unit.Percent",
                OnChanged = ctx => ctx.Services.Thumbnails?.ApplyOpacityToAll(),
                Replaces = new[] { "SliderOpacity" },
            }),
            // ApplyOpacityToAll reads it too.
            Toggle("thumbs.appearance.opacityOnHover", s => s.OpacityOnHover, ApplyScope.Opacity, "ChkOpacityOnHover"),
        }),
        new SectionDef("thumbs.appearance.zoom", new PageItem[]
        {
            // ApplySettings sets every thumbnail's zoom; off gives 1.0 (Task 1).
            Toggle("thumbs.appearance.hoverZoom", s => s.ResizeThumbnailsOnHover, ApplyScope.Thumbnails, "ChkHoverZoom"),
            new SettingItem(Setting.Custom("thumbs.appearance.hoverScale", SettingKind.Slider,
                s => ThumbnailFields.ZoomPercent(s.HoverScale),
                (s, v) => s.HoverScale = ThumbnailFields.ZoomScale(Convert.ToDouble(v, CultureInfo.InvariantCulture)),
                binds: new[] { "AppSettings.HoverScale" }, apply: ApplyScope.Thumbnails) with
            {
                Min = ThumbnailFields.ZoomMin, Max = ThumbnailFields.ZoomMax, Step = 1, UnitKey = "L.S.Unit.Percent",
                ShowIf = s => s.ResizeThumbnailsOnHover,
                Replaces = new[] { "TxtHoverScale" },
            }),
        }),
        new SectionDef("thumbs.appearance.backdrop", new PageItem[]
        {
            new SettingItem(Colour("thumbs.appearance.background", s => s.ThumbnailBackgroundColor, ApplyScope.Thumbnails) with
            {
                Replaces = new[] { "TxtBackgroundColor" },
            }),
        }),
    });

    private static PageDef Text() => new(TextId, NavGroup.Thumbnails, new[]
    {
        new SectionDef("thumbs.text.labels", new PageItem[]
        {
            // ApplySettings shows or hides the name and the system on every thumbnail.
            Toggle("thumbs.text.showText", s => s.ShowThumbnailTextOverlay, ApplyScope.Thumbnails, "ChkShowName"),
            Toggle("thumbs.text.showSystem", s => s.ShowSystemName, ApplyScope.Thumbnails, "ChkShowSystem"),
            // Spec D11: moved here from General. Read every second (and hidden while off, Task 1).
            Toggle("thumbs.text.showTimer", s => s.ShowSessionTimer, ApplyScope.Save, "ChkShowTimer"),
            // IDEAS P2: a template builds the text from the name, system, timer and label. ThumbnailManager.ApplySettings gives it to
            // every thumbnail; a token whose switch above is off is empty. Empty keeps the separate lines.
            new EditorItem(EditorIds.TextTemplateEditor) { Binds = new[] { "AppSettings.ThumbnailTextTemplate" } },
            // IDEAS #19: StreamerMask is asked wherever a name is drawn. A re-apply redraws the thumbnails and the stats windows,
            // a crop refresh the crop names; the alert history window follows through App's applied handler.
            Toggle("thumbs.text.streamer", s => s.StreamerMode, ApplyScope.Thumbnails | ApplyScope.Crops),
            // Crop window names use the same colour, font and size (CropManager re-reads them on Refresh).
            new SettingItem(Colour("thumbs.text.color", s => s.ThumbnailTextColor, ApplyScope.Thumbnails | ApplyScope.Crops) with
            {
                Replaces = new[] { "TxtTextColor" },
            }),
            new SettingItem(Setting.Text("thumbs.text.font", s => s.ThumbnailTextFont, ApplyScope.Thumbnails | ApplyScope.Crops) with
            {
                Validate = v => string.IsNullOrWhiteSpace(v as string) ? "L.S.Err.FontName" : null,
                Replaces = new[] { "TxtTextFont" },
            }),
            new SettingItem(TextSize("thumbs.text.size", s => s.ThumbnailTextSize, 12, 6, 48, ApplyScope.Thumbnails | ApplyScope.Crops) with
            {
                Replaces = new[] { "TxtTextSize" },
            }),
            Number("thumbs.text.marginX", s => s.ThumbnailTextMargins.X, 0, 500, ApplyScope.Thumbnails, "TxtTextMarginX"),
            Number("thumbs.text.marginY", s => s.ThumbnailTextMargins.Y, 0, 500, ApplyScope.Thumbnails, "TxtTextMarginY"),
        }),
        new SectionDef("thumbs.text.stats", new PageItem[]
        {
            // A re-apply clears the numbers when this goes off; on, they are read at each stats tick.
            Toggle("thumbs.text.showStats", s => s.ShowProcessStats, ApplyScope.Thumbnails, "ChkShowStats"),
            new SettingItem(TextSize("thumbs.text.statsSize", s => s.ProcessStatsTextSize, 9, 6, 36, ApplyScope.Thumbnails) with
            {
                ShowIf = s => s.ShowProcessStats,
                Replaces = new[] { "TxtStatsTextSize" },
            }),
        }),
        new SectionDef("thumbs.text.active", new PageItem[]
        {
            // Painted by the focus sweep when the client in front changes. While settings is in front no
            // client is, so a change shows when the player goes back to EVE: Save is enough.
            Toggle("thumbs.text.highlight", s => s.ShowClientHighlightBorder, ApplyScope.Save, "ChkShowHighlightBorder"),
            new SettingItem(Colour("thumbs.text.highlightColor", s => s.ClientHighlightColor, ApplyScope.Save) with
            {
                ShowIf = s => s.ShowClientHighlightBorder,
                Replaces = new[] { "TxtActiveColor" },
            }),
            new SettingItem(Setting.Number("thumbs.text.highlightWidth", s => s.ClientHighlightBorderThickness, 1, 30, "L.S.Unit.Px") with
            {
                ShowIf = s => s.ShowClientHighlightBorder,
                Replaces = new[] { "TxtActiveBorderThickness" },
            }),
            // Matters only while group borders or automatic colours (IDEAS P19, which act as a group's) are on
            // (the old switch was greyed out otherwise).
            new SettingItem(Setting.Toggle("thumbs.text.highlightInGroup", s => s.HighlightOverridesGroupColor) with
            {
                ShowIf = s => s.ShowClientHighlightBorder && (s.ShowAllColoredBorders || s.AutoCharacterBorders),
                Replaces = new[] { "ChkHighlightOverridesGroup" },
            }),
        }),
        new SectionDef("thumbs.text.others", new PageItem[]
        {
            // ApplySettings repaints every thumbnail with the not-in-front look at once.
            new SettingItem(Colour("thumbs.text.inactiveColor", s => s.InactiveClientBorderColor, ApplyScope.Thumbnails, allowEmpty: true) with
            {
                Replaces = new[] { "TxtInactiveColor" },
            }),
            Number("thumbs.text.inactiveWidth", s => s.InactiveClientBorderThickness, 0, 30, ApplyScope.Thumbnails, "TxtFrameThickness"),
            // IDEAS P8: the corner radius of every thumbnail window; ApplySettings hands it to each.
            Number("thumbs.text.cornerRadius", s => s.ThumbnailCornerRadius, 0, EveMultiPreview.Views.ThumbnailWindow.MaxCornerRadius, ApplyScope.Thumbnails),
            // IDEAS P19: a colour of its own for each character without one of its own or a group's; ApplySettings repaints.
            new SettingItem(Setting.Toggle("thumbs.text.autoBorders", s => s.AutoCharacterBorders, ApplyScope.Thumbnails)),
            // ShowAllColoredBorders has one switch, on Groups (spec §5; Plan 3a claimed ChkShowAllBorders there).
            new ActionRow("thumbs.text.groupBorders", new[]
            {
                new ActionDef("thumbs.text.openGroups", ctx => ctx.Host.Navigate(ClientsPages.GroupsId, "clients.groups.showBorders")),
            }),
        }),
        new SectionDef("thumbs.text.marks", new PageItem[]
        {
            new SettingItem(Setting.Custom("thumbs.text.badgePosition", SettingKind.Choice,
                s => ThumbnailFields.Anchor(s.CycleExclusionBadgePosition),
                (s, v) => s.CycleExclusionBadgePosition = v as string ?? "TopLeft",
                binds: new[] { "AppSettings.CycleExclusionBadgePosition" }, apply: ApplyScope.Thumbnails) with
            {
                Options = ThumbnailFields.AnchorOptions,
                Replaces = new[] { "CmbExclusionBadgePos" },
            }),
        }),
        // IDEAS #22, #47: App reads all three at each look of the process monitor (every 3 s), so a change only saves.
        new SectionDef("thumbs.text.clientState", new PageItem[]
        {
            new SettingItem(Setting.Toggle("thumbs.text.notResponding", s => s.ClientNotRespondingBadge)),
            new SettingItem(Setting.Toggle("thumbs.text.disconnected", s => s.ClientDisconnectedBadge)),
            new SettingItem(Setting.Number("thumbs.text.disconnectSeconds", s => s.DisconnectedSeconds,
                ClientWatchOptions.MinSeconds, ClientWatchOptions.MaxSeconds, "L.S.Unit.Sec") with
            {
                Get = s => Math.Clamp(s.DisconnectedSeconds, ClientWatchOptions.MinSeconds, ClientWatchOptions.MaxSeconds),
                ShowIf = s => s.ClientDisconnectedBadge,
            }),
        }),
    });

    private static PageDef Layout() => new(LayoutId, NavGroup.Thumbnails, new[]
    {
        new SectionDef("thumbs.layout.screens", new PageItem[]
        {
            // Home's editor again (MultiPreview's own 1-based order); it repaints thumbnails.
            new EditorItem("thumbs.layout.monitor")
            {
                Binds = new[] { "AppSettings.PreferredMonitor" },
                Replaces = new[] { "CmbPreferredMonitor" },
            },
            new ActionRow("thumbs.layout.identifyRow", new[]
            {
                // Shows a badge on every real monitor for 2.5 s: never run it in a test.
                new ActionDef("thumbs.layout.identify", _ => MonitorIdentify.Show(MonitorBadge)) { Replaces = new[] { "OnIdentifyMonitors" } },
            }),
        }),
        new SectionDef("thumbs.layout.newThumbnails", new PageItem[]
        {
            // Used for a thumbnail with no saved place (a new client, Reset); a re-apply moves those at once.
            Number("thumbs.layout.startX", s => s.ThumbnailStartLocation.X, -10000, 10000, ApplyScope.Thumbnails, "TxtStartX"),
            Number("thumbs.layout.startY", s => s.ThumbnailStartLocation.Y, -10000, 10000, ApplyScope.Thumbnails, "TxtStartY"),
            Number("thumbs.layout.startWidth", s => s.ThumbnailStartLocation.Width, CharacterSize.Min, CharacterSize.Max, ApplyScope.Thumbnails, "TxtThumbWidth"),
            Number("thumbs.layout.startHeight", s => s.ThumbnailStartLocation.Height, CharacterSize.Min, CharacterSize.Max, ApplyScope.Thumbnails, "TxtThumbHeight"),
            // The gap in the column new thumbnails and Reset use (ThumbnailManager.FlowSlot, IDEAS P27); read when a
            // thumbnail is placed, so Save is enough.
            new SettingItem(Setting.Number("thumbs.layout.gap", s => s.ThumbnailGutter, 0, 200, "L.S.Unit.Px") with
            {
                Replaces = new[] { "TxtGutter" },
            }),
        }),
        new SectionDef("thumbs.layout.lining", new PageItem[]
        {
            // Read when a drag ends: Save is enough.
            Toggle("thumbs.layout.snap", s => s.ThumbnailSnap, ApplyScope.Save, "ChkSnap"),
            new SettingItem(Setting.Number("thumbs.layout.snapDistance", s => s.ThumbnailSnapDistance, 1, 200, "L.S.Unit.Px") with
            {
                ShowIf = s => s.ThumbnailSnap,
                Replaces = new[] { "TxtSnapDistance" },
            }),
            // ReapplySettings passes these to every thumbnail (lock also to second thumbnails and stats windows).
            Toggle("thumbs.layout.confine", s => s.ConfineDragsToMonitor, ApplyScope.Thumbnails, "ChkConfineMonitor"),
            Toggle("thumbs.layout.lock", s => s.LockPositions, ApplyScope.Thumbnails, "ChkLockPositions"),
        }),
        new SectionDef("thumbs.layout.saved", new PageItem[]
        {
            // IDEAS #10: ThumbnailManager's MonitorLayoutFollower reads it when the monitors change: Save is enough.
            Toggle("thumbs.layout.autoOnMonitorChange", s => s.AutoLayoutOnMonitorChange, ApplyScope.Save),
            new EditorItem("thumbs.layout.presets")
            {
                // Apply records the layout this profile is on; the layouts themselves live in their own file.
                Binds = new[] { "Profile.AppliedLayoutPreset" },
                Replaces = new[]
                {
                    "CmbLayoutPresets", "OnSaveLayoutPreset", "OnApplyLayoutPreset", "OnRemapLayoutPreset",
                    "OnDeleteLayoutPreset", "OnExportLayoutPreset", "OnImportLayoutPreset",
                },
            },
        }),
        new SectionDef("thumbs.layout.align", new PageItem[]
        {
            // Buttons act on the ticked characters through ThumbnailManager.ApplyAlign (one Undo step); no setting is stored.
            new EditorItem("thumbs.layout.align"),
        }),
        new SectionDef("thumbs.layout.undo", new PageItem[]
        {
            new EditorItem("thumbs.layout.history")
            {
                Replaces = new[] { "OnUndoLayout", "OnRedoLayout", "OnResetThumbnailPositions" },
            },
        }),
    });

    private static PageDef Crops() => new(CropsId, NavGroup.Thumbnails, new[]
    {
        new SectionDef("thumbs.crops.master", new PageItem[]
        {
            // CropManager.Refresh opens or closes every crop window (the old switch saved and refreshed at once).
            Toggle("thumbs.crops.enabled", s => s.CropEnabled, ApplyScope.Crops, "ChkCropEnabled"),
            new InfoItem("thumbs.crops.off", InfoSeverity.Info) { ShowIf = s => !s.CropEnabled },
            // #127: CropManager.Refresh re-applies each crop's topmost; the focus sweep (ApplyZOrder) holds it.
            Toggle("thumbs.crops.alwaysOnTop", s => s.KeepCropsAlwaysOnTop, ApplyScope.Crops),
        }),
        new SectionDef("thumbs.crops.list", new PageItem[]
        {
            new EditorItem("thumbs.crops.editor")
            {
                SearchLabelKey = "L.S.Act.thumbs.crops.add",
                Binds = new[] { "AppSettings.Crops" },
                // The list follows running clients by itself, so the old Refresh button has no job.
                Replaces = new[] { "CmbCropCharacter", "OnAddCrop", "OnRefreshCropCharacters" },
            },
        }),
    });

    private static PageDef Visibility() => new(VisibilityId, NavGroup.Thumbnails, new[]
    {
        new SectionDef("thumbs.visibility.stacking", new PageItem[]
        {
            // ReapplySettings re-pins thumbnails, second thumbnails and stats windows; crop windows follow on Refresh.
            Toggle("thumbs.visibility.alwaysOnTop", s => s.ShowThumbnailsAlwaysOnTop, ApplyScope.Thumbnails | ApplyScope.Crops, "ChkAlwaysOnTop"),
            // Read by the 250 ms focus sweep (and CropManager on a focus change): Save is enough.
            Toggle("thumbs.visibility.aboveClients", s => s.KeepThumbnailsAboveClients, ApplyScope.Save, "ChkAboveClients"),
        }),
        new SectionDef("thumbs.visibility.hiding", new PageItem[]
        {
            Toggle("thumbs.visibility.hideOnLostFocus", s => s.HideThumbnailsOnLostFocus, ApplyScope.Save, "ChkHideOnLostFocus"),
            Toggle("thumbs.visibility.hideActive", s => s.HideActiveThumbnail, ApplyScope.Save, "ChkHideActive"),
            // #139: ThumbnailManager.FollowLoneClient reads it at App's half-second look: Save is enough.
            Toggle("thumbs.visibility.hideLone", s => s.HideThumbnailsWithOneClient, ApplyScope.Save),
            // IDEAS #38: App's half-second look (FollowNameBar) holds the main thumbnails and makes or closes the bar: Save is enough.
            Toggle("thumbs.nameBar", s => s.NameBarMode, ApplyScope.Save),
        }),
        new SectionDef("thumbs.visibility.login", new PageItem[]
        {
            // ApplySettings marks the thumbnails of clients still at character selection.
            new SettingItem(Setting.Choice("thumbs.visibility.notLoggedIn", s => s.NotLoggedInIndicator, new[]
            {
                new ChoiceOption("none", "L.S.Opt.NotLoggedInNone"),
                new ChoiceOption("text", "L.S.Opt.NotLoggedInText"),
                new ChoiceOption("border", "L.S.Opt.NotLoggedInBorder"),
                new ChoiceOption("dim", "L.S.Opt.NotLoggedInDim"),
            }, ApplyScope.Thumbnails) with { Replaces = new[] { "CmbNotLoggedIn" } }),
            new SettingItem(Colour("thumbs.visibility.notLoggedInColor", s => s.NotLoggedInColor, ApplyScope.Thumbnails) with
            {
                ShowIf = s => ThumbnailFields.UsesLoginColour(s.NotLoggedInIndicator),
                Replaces = new[] { "TxtNotLoggedInColor" },
            }),
        }),
        new SectionDef("thumbs.visibility.pip", new PageItem[]
        {
            new EditorItem("thumbs.visibility.pipTable")
            {
                Binds = new[] { "AppSettings.SecondaryThumbnails" },
                Replaces = new[] { "LvSecondaryThumbnails", "SliderSecOpacity", "OnSecThumbAdd", "OnSecThumbRemove" },
            },
        }),
    });

    /// <summary>"Monitor 2" (and "(primary)" below it) on Identify's badges, in the settings language.</summary>
    private static string MonitorBadge(int number, bool primary) =>
        string.Format(SettingsContext.Str("L.S.Monitor.Badge"), number)
        + (primary ? "\n" + SettingsContext.Str("L.S.Monitor.Primary") : "");
}
