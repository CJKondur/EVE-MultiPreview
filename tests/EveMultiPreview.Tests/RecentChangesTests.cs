using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using W = System.Windows.Controls;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS P17 (Plan 28, ruling 3): App settings › General › Recently changed lists the last 20 changes the player
/// made to a simple setting in this run of the app, with a guarded undo. The list is held on the settings service (it
/// survives the window, not a restart) and is never written to disk.</summary>
public class RecentChangesTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();

    private SettingChanges Changes => _t.Service.Changes;
    private AppSettings S => _t.Service.Settings;

    private SettingVM Awake() => new(Setting.Toggle("test.awake", s => s.KeepPcAwake), _t.Ctx);
    private SettingVM Delay() => new(Setting.Number("test.delay", s => s.CycleDelayMs, 25, 2000, "L.S.Unit.Ms"), _t.Ctx);

    // ── what is listed ───────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void ACommit_IsListed_NewestFirst_WithBothValuesAsTheCardShowsThem()
    {
        var awake = Awake();
        var delay = Delay();
        var before = S.CycleDelayMs;
        awake.IsOn = !awake.IsOn;
        delay.Text = "150";
        Assert.Equal(new[] { "L.S.test.delay", "L.S.test.awake" }, Changes.Items.Select(c => c.LabelKey));
        var shown = Changes.Items[0];
        Assert.Equal(before.ToString(), shown.OldText.Split(' ')[0]);
        Assert.StartsWith("150", shown.NewText);
        Assert.Contains(SettingsContext.Str("L.S.Unit.Ms"), shown.NewText);       // a number carries its unit, as the card does
        Assert.Equal(SettingsContext.Str(S.KeepPcAwake ? "L.S.On" : "L.S.Off"), Changes.Items[1].NewText);
        Assert.Equal(SettingsContext.Str(S.KeepPcAwake ? "L.S.Off" : "L.S.On"), Changes.Items[1].OldText);
    }

    [Fact]
    public void ARejectedEntry_AndAnUnchangedOne_AreNotListed()
    {
        var delay = Delay();
        delay.Text = "fast";                                  // not a number
        delay.Text = "999999";                               // out of range
        delay.Text = S.CycleDelayMs.ToString();              // the value it already has
        Assert.Empty(Changes.Items);
    }

    [Fact]
    public void AChoice_AHotkey_AndAnEmptyText_AreShownAsTheirCardsShowThem()
    {
        var options = new[] { new ChoiceOption(0, "L.S.Opt.A"), new ChoiceOption(1, "L.S.Opt.B"), new ChoiceOption(2, "L.S.Opt.C") };
        new SettingVM(Setting.Choice("test.ctrl", s => s.CtrlClickAction, options), _t.Ctx).Selected = options[2];
        var choice = Changes.Items[0];
        Assert.Equal(SettingsContext.Str("L.S.Opt.B"), choice.OldText);           // CtrlClickAction starts at 1
        Assert.Equal(SettingsContext.Str("L.S.Opt.C"), choice.NewText);

        _t.Host.HotkeyAnswer = "^F5";
        new SettingVM(Setting.Hotkey("test.suspend", s => s.SuspendHotkey), _t.Ctx).CaptureHotkeyCommand.Execute(null);
        var key = Changes.Items[0];
        Assert.Equal(SettingsContext.Str("L.S.Hotkey.None"), key.OldText);      // no key was set
        Assert.Equal("Ctrl + F5", key.NewText);

        S.ChatLogDirectory = @"C:\Fixture\Chat";
        new SettingVM(Setting.Folder("test.dir", s => s.ChatLogDirectory), _t.Ctx).ClearCommand.Execute(null);
        var cleared = Changes.Items[0];
        Assert.Equal(@"C:\Fixture\Chat", cleared.OldText);
        Assert.Equal(SettingsContext.Str("L.S.Changes.Empty"), cleared.NewText);   // never a blank line
    }

    [Fact]
    public void OnlyTheLast20_AreKept_NewestFirst()
    {
        var changes = new SettingChanges(() => new DateTime(2026, 10, 21, 12, 0, 0, DateTimeKind.Utc));
        var profile = CharacterDirectory.Current(S);
        var descriptors = Enumerable.Range(1, SettingChanges.Capacity + 5).Select(i => Setting.Toggle("test.n" + i, s => s.KeepPcAwake)).ToList();
        foreach (var d in descriptors) changes.Record(d, profile, false, true);
        Assert.Equal(SettingChanges.Capacity, changes.Items.Count);
        Assert.Equal(20, SettingChanges.Capacity);
        Assert.Equal(descriptors[^1].Id, changes.Items[0].Id);
        Assert.Equal(descriptors[5].Id, changes.Items[^1].Id);             // the five oldest fell off
    }

    [Fact]
    public void AChangeThatContinuesTheNewestOne_IsMergedIntoIt_AndEndingWhereItBeganLeavesNoRow()
    {
        var delay = Delay();
        var start = S.CycleDelayMs;
        delay.Text = "100";                                  // a slider dragged, a number typed digit by digit
        delay.Text = "120";
        delay.Text = "140";
        var only = Assert.Single(Changes.Items);
        Assert.Equal(start, Convert.ToInt32(only.OldValue));
        Assert.Equal(140, Convert.ToInt32(only.NewValue));
        delay.Text = start.ToString();                       // back where it began: nothing changed
        Assert.Empty(Changes.Items);

        var awake = Awake();
        awake.IsOn = !awake.IsOn;
        delay.Text = (start + 50).ToString();                // another setting in between: no merging across it
        awake.IsOn = !awake.IsOn;
        Assert.Equal(3, Changes.Items.Count);
    }

    [Fact]
    public void TheTimeIsTheClocks()
    {
        var now = new DateTime(2026, 10, 21, 9, 30, 0, DateTimeKind.Utc);
        var changes = new SettingChanges(() => now);
        changes.Record(Setting.Toggle("test.a", s => s.KeepPcAwake), CharacterDirectory.Current(S), false, true);
        now = now.AddMinutes(7);
        changes.Record(Setting.Toggle("test.b", s => s.KeepPcAwake), CharacterDirectory.Current(S), false, true);
        Assert.Equal(new[] { now, now.AddMinutes(-7) }, changes.Items.Select(c => c.Time));
    }

    // ── undo ─────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Undo_PutsTheOldValueBack_ThroughTheSameSteps_AndIsNotRecordedItself()
    {
        var ran = 0;
        var d = Setting.Toggle("test.timer", s => s.ShowSessionTimer, ApplyScope.Thumbnails) with { OnChanged = _ => ran++ };
        new SettingVM(d, _t.Ctx).IsOn = true;
        _t.Timer.Elapse();
        _t.Calls.Clear();
        ran = 0;
        var change = Changes.Items.Single();

        Assert.True(Changes.Undo(change, _t.Ctx));

        Assert.False(S.ShowSessionTimer);                    // stored
        Assert.Equal(1, ran);                                // OnChanged ran, once
        Assert.True(_t.Timer.Armed);                         // the apply scope was requested
        _t.Timer.Elapse();
        Assert.Equal(new[] { "save", "thumbnails", "applied" }, _t.Calls);
        Assert.Empty(Changes.Items);                         // the undone change left the list and the undo is no row of its own
    }

    [Fact]
    public void Undo_IsRefused_WhenTheSettingChangedAgainSince_AndNothingIsTouched()
    {
        var ran = 0;
        var delay = new SettingVM(Setting.Number("test.delay", s => s.CycleDelayMs, 25, 2000) with { OnChanged = _ => ran++ }, _t.Ctx);
        var awake = Awake();
        var start = S.CycleDelayMs;
        delay.Text = "150";
        awake.IsOn = !awake.IsOn;
        delay.Text = "300";                                  // changed again since the first change
        var first = Changes.Items[2];
        ran = 0;
        _t.Timer.Elapse();
        _t.Calls.Clear();

        Assert.False(Changes.Undo(first, _t.Ctx));

        Assert.Equal(300, S.CycleDelayMs);                   // the newer choice stands
        Assert.Equal(3, Changes.Items.Count);
        Assert.Empty(_t.Calls);
        Assert.False(_t.Timer.Armed);
        Assert.Equal(0, ran);
        // Newest first: the newer change comes off, and then the older one can go.
        Assert.True(Changes.Undo(Changes.Items[0], _t.Ctx));
        Assert.Equal(150, S.CycleDelayMs);
        Assert.True(Changes.Undo(Changes.Items[1], _t.Ctx));
        Assert.Equal(start, S.CycleDelayMs);
        Assert.Equal(2, ran);                                // OnChanged ran for the two undos that were allowed, not for the refused one
    }

    [Fact]
    public void Undo_IsRefused_WhenSomethingElseChangedTheValue_AndWhenItWentBackByItself()
    {
        var delay = Delay();
        var start = S.CycleDelayMs;
        delay.Text = "150";
        var change = Changes.Items.Single();
        S.CycleDelayMs = 777;                                // a hand-built editor, an import, another window
        Assert.False(Changes.Undo(change, _t.Ctx));
        Assert.Equal(777, S.CycleDelayMs);
        S.CycleDelayMs = start;                              // now it holds the OLD value: still not the one the change gave it
        Assert.False(Changes.Undo(change, _t.Ctx));
        Assert.Equal(start, S.CycleDelayMs);
        Assert.Single(Changes.Items);
    }

    /// <summary>A setting a profile holds (OpacityOnHover is a Profile property) is undone in the profile it was changed in.</summary>
    [Fact]
    public void Undo_IsRefused_InAnotherProfile_ThatHoldsTheSameValue()
    {
        S.Profiles["Mining"] = new Profile();
        var hover = new SettingVM(Setting.Toggle("test.hover", s => s.OpacityOnHover), _t.Ctx);
        hover.IsOn = true;                                   // Default: off → on
        var change = Changes.Items.Single();
        Assert.NotNull(change.Scope);                        // a profile's setting knows its profile
        _t.Service.SwitchProfile("Mining");
        S.OpacityOnHover = true;                             // Mining happens to hold the new value as well
        Assert.False(Changes.Undo(change, _t.Ctx));
        Assert.True(S.OpacityOnHover);                       // it was not turned off in the wrong profile
        _t.Service.SwitchProfile("Default");
        Assert.True(Changes.Undo(change, _t.Ctx));
        Assert.False(S.OpacityOnHover);
    }

    /// <summary>A global setting means the same in every profile, so it is undone from any of them (it used to be refused
    /// with "that setting has changed since", which was not true). Held with a setting a profile has no twin of.</summary>
    [Fact]
    public void AGlobalSetting_CanBeUndone_FromAnotherProfile()
    {
        S.Profiles["Mining"] = new Profile();
        Assert.Null(typeof(Profile).GetProperty(nameof(AppSettings.KeepPcAwake)));   // KeepPcAwake is not a profile's
        var awake = Awake();
        var before = S.KeepPcAwake;
        awake.IsOn = !before;
        var change = Changes.Items.Single();
        Assert.Null(change.Scope);
        _t.Service.SwitchProfile("Mining");
        Assert.True(Changes.Undo(change, _t.Ctx));
        Assert.Equal(before, S.KeepPcAwake);
        Assert.Empty(Changes.Items);
    }

    /// <summary>Which settings belong to a profile: a <c>Profile.X</c> bind does (the branch a character's hotkey and
    /// Never-minimize take), a global one does not.</summary>
    [Fact]
    public void ASettingBoundToAProfileProperty_BelongsToTheProfile_AGlobalOneToNone()
    {
        var d = Setting.Custom("test.dm", SettingKind.Toggle, _ => true, (_, _) => { }, binds: new[] { "Profile.DontMinimizeClients" });
        Assert.Same(CharacterDirectory.Current(S), SettingChanges.ScopeOf(d, S));
        var g = Setting.Toggle("test.awake", s => s.KeepPcAwake);
        Assert.Null(SettingChanges.ScopeOf(g, S));
    }

    /// <summary>A character's hotkey is a profile's: changed in Default, then the profile switched to one that holds the same
    /// key for that character, the undo is refused and the other profile's key stays.</summary>
    [Fact]
    public void ACharactersHotkey_ChangedInOneProfile_IsNotUndoneIntoAnother()
    {
        const string name = "Fixture Scout Alpha";
        S.Profiles["Mining"] = new Profile { Hotkeys = { [name] = new HotkeyBinding { Key = "F3" } } };   // holds the new key too
        var hotkey = (SettingVM)new PageVM(CharacterPage.Build(name), _t.Ctx).Find("character.hotkey")!;
        _t.Host.HotkeyAnswer = "F3";
        hotkey.CaptureHotkeyCommand.Execute(null);                       // Default: none → F3
        var change = Changes.Items.Single();
        Assert.NotNull(change.Scope);

        _t.Service.SwitchProfile("Mining");
        Assert.False(Changes.Undo(change, _t.Ctx));
        Assert.Equal("F3", S.Profiles["Mining"].Hotkeys[name].Key);      // not blanked in the wrong profile
        Assert.Single(Changes.Items);

        _t.Service.SwitchProfile("Default");
        Assert.True(Changes.Undo(change, _t.Ctx));
    }

    // ── merging ──────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The merge needs the new change to START where the newest row ENDED. When something else moved the value in
    /// between (A→B, another path B→C, the card C→D) the row would read A→D and an undo would erase C: two rows.</summary>
    [Fact]
    public void AChangeThatDoesNotStartWhereTheNewestRowEnded_IsNotMergedIntoIt()
    {
        var delay = Delay();
        var start = S.CycleDelayMs;
        delay.Text = "120";
        S.CycleDelayMs = 500;                                // a hand-built editor, an import, another window
        delay.Text = "700";
        Assert.Equal(2, Changes.Items.Count);
        Assert.Equal((500, 700), (Convert.ToInt32(Changes.Items[0].OldValue), Convert.ToInt32(Changes.Items[0].NewValue)));
        Assert.Equal((start, 120), (Convert.ToInt32(Changes.Items[1].OldValue), Convert.ToInt32(Changes.Items[1].NewValue)));
    }

    /// <summary>Two settings whose values chain (one ends at 2, the next starts at 2) are two rows: the merge needs the same
    /// setting, and a merge into the wrong row would drop a change from the list.</summary>
    [Fact]
    public void ChangesOfTwoSettings_ThatChainTheirValues_AreNotMerged()
    {
        var changes = new SettingChanges(() => new DateTime(2026, 10, 21, 12, 0, 0, DateTimeKind.Utc));
        var profile = CharacterDirectory.Current(S);
        var a = Setting.Number("test.a", s => s.CycleDelayMs, 0, 9);
        var b = Setting.Number("test.b", s => s.CycleDelayMs, 0, 9);
        changes.Record(a, profile, 1, 2);
        changes.Record(b, profile, 2, 1);
        Assert.Equal(new[] { "test.b", "test.a" }, changes.Items.Select(c => c.Id));
    }

    /// <summary>The same setting in another profile (or a profile's against none) is another row, not a continuation.</summary>
    [Fact]
    public void TheSameSetting_InAnotherProfile_IsNotMerged_AndTwoGlobalChangesAre()
    {
        var changes = new SettingChanges(() => new DateTime(2026, 10, 21, 12, 0, 0, DateTimeKind.Utc));
        var d = Setting.Number("test.a", s => s.CycleDelayMs, 0, 9);
        changes.Record(d, new Profile(), 1, 2);
        changes.Record(d, new Profile(), 2, 3);
        Assert.Equal(2, changes.Items.Count);

        var global = new SettingChanges(() => new DateTime(2026, 10, 21, 12, 0, 0, DateTimeKind.Utc));
        global.Record(d, null, 1, 2);
        global.Record(d, null, 2, 3);                        // no profile on either: a continuation
        var only = Assert.Single(global.Items);
        Assert.Equal((1, 3), (Convert.ToInt32(only.OldValue), Convert.ToInt32(only.NewValue)));
    }

    /// <summary>Only a slider, a number and a text are merged (continuous input). A choice or a toggle changed twice is two
    /// rows, so the player can step back to the middle value, and a toggle on and off again is not made to vanish.</summary>
    [Fact]
    public void AChoiceAndAToggle_ChangedTwiceInARow_StayTwoRows()
    {
        var options = new[] { new ChoiceOption(0, "L.S.Opt.A"), new ChoiceOption(1, "L.S.Opt.B"), new ChoiceOption(2, "L.S.Opt.C") };
        var choice = new SettingVM(Setting.Choice("test.ctrl", s => s.CtrlClickAction, options), _t.Ctx);
        choice.Selected = options[2];                        // 1 → 2
        choice.Selected = options[0];                        // 2 → 0
        Assert.Equal(2, Changes.Items.Count);
        Assert.Equal(2, Convert.ToInt32(Changes.Items[0].OldValue));
        Assert.True(Changes.Undo(Changes.Items[0], _t.Ctx));
        Assert.Equal(2, S.CtrlClickAction);                  // stepped back to the middle value

        var awake = Awake();
        var rows = Changes.Items.Count;
        awake.IsOn = !awake.IsOn;
        awake.IsOn = !awake.IsOn;
        Assert.Equal(rows + 2, Changes.Items.Count);
    }

    /// <summary>What the setting reads back is recorded, not what was typed: a slider dragged to 57.4 on a whole-number setting
    /// stores 57, and the undo compares 57 with 57 (recording 57.4 would refuse every such undo).</summary>
    [Fact]
    public void ASliderOnAWholeNumberSetting_RecordsTheValueReadBack_AndCanBeUndone()
    {
        var slider = new SettingVM(Setting.Slider("test.slide", s => s.CycleDelayMs, 25, 2000), _t.Ctx);
        var start = S.CycleDelayMs;
        slider.Number = 57.4;
        Assert.Equal(57, S.CycleDelayMs);
        var change = Changes.Items.Single();
        Assert.Equal(57, Convert.ToInt32(change.NewValue));
        Assert.Equal("57", Convert.ToString(change.NewValue, System.Globalization.CultureInfo.InvariantCulture));
        Assert.True(Changes.Undo(change, _t.Ctx));
        Assert.Equal(start, S.CycleDelayMs);
    }

    [Fact]
    public void AChangeAlreadyUndone_CannotBeUndoneTwice()
    {
        var awake = Awake();
        awake.IsOn = !awake.IsOn;
        var change = Changes.Items.Single();
        Assert.True(Changes.Undo(change, _t.Ctx));
        awake.IsOn = !awake.IsOn;                            // the player sets it the same way again
        Assert.False(Changes.Undo(change, _t.Ctx));          // the old entry is gone; only the new one counts
        Assert.True(Changes.Undo(Changes.Items.Single(), _t.Ctx));
    }

    // ── a character's setting ────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void ACharactersSetting_IsListedByItsLabelAlone_NeverByTheCharactersName()
    {
        const string name = "Fixture Scout Alpha";
        var page = new PageVM(CharacterPage.Build(name), _t.Ctx);
        var label = (SettingVM)page.Find("character.label")!;
        label.Text = "Mining alt";
        var show = (SettingVM)page.Find("character.show")!;
        show.IsOn = !show.IsOn;

        Assert.Equal(new[] { "L.S.character.show", "L.S.character.label" }, Changes.Items.Select(c => c.LabelKey));
        var everything = string.Join("|", Changes.Items.SelectMany(c => new[] { c.Id, c.LabelKey, c.OldText, c.NewText }));
        Assert.DoesNotContain(name, everything);
        Assert.Equal("Mining alt", Changes.Items[1].NewText);                    // the value as its own card shows it

        Assert.True(Changes.Undo(Changes.Items[1], _t.Ctx));                    // the descriptor knows whose label it is
        Assert.False(S.ThumbnailAnnotations.ContainsKey(name));
    }

    // ── the card ─────────────────────────────────────────────────────────────────────────────────────────────────

    private static IEnumerable<DependencyObject> Logical(DependencyObject node) =>
        LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>().SelectMany(c => new[] { c }.Concat(Logical(c)));

    private static List<string> Texts(RecentChangesEditor editor) => Logical(editor).OfType<W.TextBlock>().Select(t => t.Text).ToList();

    [Fact]
    public void TheCard_ListsARowWithAnUndoButtonPerChange_AndAnEmptyStateWhenThereIsNone() => Sta.Run(() =>
    {
        var editor = new RecentChangesEditor(_t.Ctx);
        Assert.Empty(editor.UndoButtons);
        Assert.True(editor.ShowsEmptyState);
        var awake = Awake();
        awake.IsOn = !awake.IsOn;
        Delay().Text = "150";
        editor.Refresh();
        Assert.False(editor.ShowsEmptyState);
        Assert.Equal(2, editor.UndoButtons.Count);
        Assert.Equal(new[] { "L.S.test.delay", "L.S.test.awake" }, editor.Shown.Select(c => c.LabelKey));
        var texts = Texts(editor);
        Assert.Contains(Changes.Items[0].OldText + " → " + Changes.Items[0].NewText, texts);
        Assert.Contains(Changes.Items[1].OldText + " → " + Changes.Items[1].NewText, texts);
        Assert.All(editor.UndoButtons, b => Assert.False(string.IsNullOrWhiteSpace(System.Windows.Automation.AutomationProperties.GetName(b))));
        Assert.Equal(2, editor.UndoButtons.Select(b => System.Windows.Automation.AutomationProperties.GetName(b)).Distinct().Count());   // a screen reader hears whose row
    });

    [Fact]
    public void TheUndoButton_PutsTheValueBack_RefreshesTheCards_AndAsksNothing() => Sta.Run(() =>
    {
        var awake = Awake();
        var was = awake.IsOn;
        awake.IsOn = !was;
        var editor = new RecentChangesEditor(_t.Ctx);
        editor.UndoButtons.Single().RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Assert.Equal(was, S.KeepPcAwake);
        Assert.Empty(editor.UndoButtons);                    // the row went
        Assert.Equal(1, _t.Host.Reloads);                    // the cards re-read the setting
        Assert.Empty(_t.Host.Confirms);                      // a guarded, reversible step: no question
        Assert.Empty(_t.Host.Toasts);
    });

    [Fact]
    public void ARefusedUndo_SaysSo_AndTheRowStays() => Sta.Run(() =>
    {
        var delay = Delay();
        delay.Text = "150";
        var editor = new RecentChangesEditor(_t.Ctx);
        S.CycleDelayMs = 900;
        editor.UndoButtons.Single().RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Assert.Equal(900, S.CycleDelayMs);
        Assert.Single(editor.UndoButtons);
        Assert.Equal(new[] { SettingsContext.Str("L.S.Changes.Refused") }, _t.Host.Toasts);
        Assert.Equal(0, _t.Host.Reloads);
        Assert.Empty(_t.Host.Confirms);
    });

    /// <summary>The refusal that is about the profile says so, and not that the setting "has changed since" (it has not).</summary>
    [Fact]
    public void AnUndoRefusedByTheProfileCheck_SaysItBelongsToAnotherProfile() => Sta.Run(() =>
    {
        S.Profiles["Mining"] = new Profile();
        var hover = new SettingVM(Setting.Toggle("test.hover", s => s.OpacityOnHover), _t.Ctx);
        hover.IsOn = true;
        var editor = new RecentChangesEditor(_t.Ctx);
        _t.Service.SwitchProfile("Mining");
        editor.UndoButtons.Single().RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Assert.Equal(new[] { SettingsContext.Str("L.S.Changes.OtherProfile") }, _t.Host.Toasts);
        Assert.NotEqual(SettingsContext.Str("L.S.Changes.Refused"), SettingsContext.Str("L.S.Changes.OtherProfile"));
        Assert.Single(editor.UndoButtons);
        Assert.Equal(0, _t.Host.Reloads);
    });

    /// <summary>A card on the same page as Recently changed (App › General hosts both) lists its change at once, not on the
    /// next visit.</summary>
    [Fact]
    public void AChangeMadeOnTheCardsOwnPage_ShowsInTheCardAtOnce() => Sta.Run(() =>
    {
        var page = new PageVM(SettingsRegistry.Page("app.general")!, _t.Ctx);
        var editor = (RecentChangesEditor)((EditorVM)page.Find(RecentChangesEditor.ItemId)!).Element;
        Assert.Empty(editor.Shown);
        var awake = (SettingVM)page.Find("app.general.keepAwake")!;
        awake.IsOn = !awake.IsOn;
        Assert.Equal(new[] { "L.S.app.general.keepAwake" }, editor.Shown.Select(c => c.LabelKey));
    });

    [Fact]
    public void TheCard_IsOnTheGeneralPage_WritesNoSetting_AndHasAHelpTopic()
    {
        var item = SettingsRegistry.Items.OfType<EditorItem>().Single(i => i.Id == RecentChangesEditor.ItemId);
        Assert.Empty(item.Binds);                            // no settings key, nothing for the parity data
        Assert.Empty(item.Replaces);
        Assert.Equal("app.general", SettingsRegistry.PageOf(RecentChangesEditor.ItemId)!.Id);
        Assert.Equal(RecentChangesEditor.ItemId, SettingsRegistry.Page("app.general")!.Sections.Last().Items.Single().Id);
        var topic = HelpTopics.ForSetting(RecentChangesEditor.ItemId)!;
        Assert.Equal(("app.general", "recent"), (topic.PageId, topic.Id));
        NewKeys.InNineLanguages("L.S.Sec.app.general.recent", "L.S.app.general.recent", "L.S.app.general.recent.Desc",
            "L.S.Changes.Undo", "L.S.Changes.None", "L.S.Changes.NotListed", "L.S.Changes.Refused", "L.S.Changes.OtherProfile", "L.S.Changes.Empty",
            "L.Help.app.general.recent.Title", "L.Help.app.general.recent.Body");
    }

    // ── memory only ──────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void TheList_SurvivesClosingAndReopeningTheWindow_ButNotARestart_AndIsNeverWritten() => Sta.Run(() =>
    {
        var strings = ShellHarness.English();
        using (var first = new ShellHarness(_t.Service, strings))
        {
            first.Open("app.general");
            var card = (SettingVM)first.Shell.Vm.Current!.Find("app.general.keepAwake")!;
            card.IsOn = !card.IsOn;
        }                                                    // the window is closed
        using (var again = new ShellHarness(_t.Service, strings))
        {
            again.Open("app.general");
            var editor = SurfaceHarness.Descendants(again.Shell.SectionList).OfType<RecentChangesEditor>().Single();
            Assert.Equal(new[] { "L.S.app.general.keepAwake" }, editor.Shown.Select(c => c.LabelKey));
            Assert.Single(editor.UndoButtons);
        }

        _t.Service.Save();
        var text = File.ReadAllText(_t.Service.SettingsPath);
        Assert.DoesNotContain("keepAwake", text);            // the list's ids and labels are not in the settings file
        Assert.DoesNotContain("OldValue", text);
        using var restarted = new SettingsService(_t.Service.SettingsPath);
        restarted.Load();
        Assert.Empty(restarted.Changes.Items);               // a restart empties it
        Assert.Equal(_t.Service.Settings.KeepPcAwake, restarted.Settings.KeepPcAwake);   // the setting itself was saved as it always is
    });

    [Fact]
    public void TheListClass_WritesNothing_AndLogsNothing()
    {
        var code = SourceText.Code("SettingsUi", "SettingChanges.cs") + SourceText.Code("SettingsUi", "Pages", "RecentChangesEditor.cs");
        foreach (var banned in new[] { "System.IO", "File.Write", "File.Read", "File.Append", "Directory.Create", "Directory.Enumerate", "Serialize", "Log(", "LogError", "Debug.", "Trace.", "Registry" })
            Assert.DoesNotContain(banned, code);
    }
}
