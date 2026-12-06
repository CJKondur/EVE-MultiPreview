using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using TextBox = System.Windows.Controls.TextBox;

namespace EveMultiPreview.Tests;

public class CropsPageTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();
    private AppSettings S => _t.Service.Settings;
    private Profile P => CharacterDirectory.Current(S);

    private static SettingDescriptor Find(string id) => SettingsRegistry.Settings.Single(s => s.Id == id);

    /// <summary>#127: "Keep crop windows always on top" holds crops topmost whatever the thumbnails' rule says.</summary>
    [Fact]
    public void KeepCropsAlwaysOnTop_IsPerProfile_AndOverridesTheThumbnailRule()
    {
        var item = Find("thumbs.crops.alwaysOnTop");
        Assert.Equal(new[] { "AppSettings.KeepCropsAlwaysOnTop" }, item.Binds);
        Assert.Equal(ApplyScope.Crops, item.Apply);

        S.ShowThumbnailsAlwaysOnTop = false;
        S.KeepThumbnailsAboveClients = false;
        Assert.False(S.KeepCropsAlwaysOnTop);                                 // off by default: old behaviour
        Assert.False(CropManager.CropsTopmost(S, eveFocused: true));
        S.KeepCropsAlwaysOnTop = true;
        Assert.True(P.KeepCropsAlwaysOnTop);                                  // stored on the profile
        Assert.True(CropManager.CropsTopmost(S, eveFocused: false));
        S.KeepCropsAlwaysOnTop = false;
        S.KeepThumbnailsAboveClients = true;
        Assert.True(CropManager.CropsTopmost(S, eveFocused: true));           // thumbnails' rule still applies
        Assert.False(CropManager.CropsTopmost(S, eveFocused: false));
    }

    [Fact]
    public void CropsPage_IsTheCharacterPagesTarget()
    {
        var page = SettingsRegistry.Page(CharacterPage.CropsPageId)!;
        Assert.Equal(NavGroup.Thumbnails, page.Group);
        var enabled = Find("thumbs.crops.enabled");
        Assert.Equal(new[] { "AppSettings.CropEnabled" }, enabled.Binds);
        Assert.Equal(ApplyScope.Crops, enabled.Apply);
    }

    [Fact]
    public void CropLink_OpensTheCropPageOnThatCharacter() => Sta.Run(() =>
    {
        S.Crops["Scout"] = new List<CropDefinition> { new() };
        var link = CharacterPage.Build("Logi").Sections.SelectMany(s => s.Items).OfType<ActionRow>().Single(r => r.Id == "character.cropsLink");
        Assert.True(link.ShowIf!(S));                                         // the page exists now
        link.Actions.Single().Run(_t.Ctx);
        Assert.Equal((CharacterPage.CropsPageId, (string?)null), _t.Host.Navigations.Single());
        var editor = new CropsEditor(_t.Ctx);
        Assert.Equal("Logi", editor.Selected);                               // not the first name listed
        Assert.Equal(new[] { "Scout", "Logi" }, editor.Names);               // listed although nothing is stored yet
    });

    [Fact]
    public void Editor_ListsKnownCharacters_AndWritesNothing() => Sta.Run(() =>
    {
        S.Crops["Scout"] = new List<CropDefinition> { new() { Name = "Overview" } };
        P.Hotkeys["Logi"] = new HotkeyBinding { Key = "F1" };
        var editor = new CropsEditor(_t.Ctx);
        Assert.Equal(new[] { "Logi", "Scout" }, editor.Names);
        Assert.Equal("Logi", editor.Selected);
        Assert.Empty(editor.Crops);
        Assert.False(_t.Timer.Armed);
    });

    [Fact]
    public void Editor_AddCopyDelete_RefreshEveryCropWindow() => Sta.Run(() =>
    {
        P.Hotkeys["Logi"] = new HotkeyBinding();
        P.Hotkeys["Scout"] = new HotkeyBinding();
        var editor = new CropsEditor(_t.Ctx);
        editor.AddCrop();
        var crop = editor.Crops.Single();
        Assert.Equal(string.Format(SettingsContext.Str("L.S.Crops.DefaultName"), 1), crop.Name);
        editor.CopyTo(crop, new[] { "Scout" });
        Assert.Single(S.Crops["Scout"]);
        _t.Host.ConfirmAnswer = false;
        editor.Delete("Logi", crop);
        Assert.Single(editor.Crops);                                         // it asked, and No keeps it
        _t.Host.ConfirmAnswer = true;
        editor.Delete("Logi", crop);
        Assert.Empty(editor.Crops);
        _t.Timer.Elapse();
        Assert.Equal(new[] { "save", "crops", "applied" }, _t.Calls);
    });

    [Fact]
    public void Editor_FieldEdits_SaveAndPushLive_WithoutARefresh() => Sta.Run(() =>
    {
        var def = CropEdits.Add(S, "Logi", "Overview");
        var editor = new CropsEditor(_t.Ctx);
        def.Opacity = 60;
        editor.Store("Logi", def);
        _t.Timer.Elapse();
        Assert.Equal(new[] { "save", "applied" }, _t.Calls);                 // no "crops": ApplyDefinitionEdits moves the live window
    });

    private static TextBox Box(DependencyObject root, string labelKey, string fieldKey)
    {
        var name = SettingsContext.Str(labelKey) + " " + SettingsContext.Str(fieldKey);
        return All(root).OfType<TextBox>().Single(b => System.Windows.Automation.AutomationProperties.GetName(b) == name);
    }

    private static IEnumerable<DependencyObject> All(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var d in All(child)) yield return d;
        }
    }

    private static void Commit(TextBox box, string text)
    {
        box.Text = text;
        box.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));
    }

    /// <summary>Final review I1: a crop window dragged after the card was built keeps its place when a size box is edited.</summary>
    [Fact]
    public void Editor_BoxEdit_KeepsADraggedWindowsPlace() => Sta.Run(() =>
    {
        var def = CropEdits.Add(S, "Logi", "Overview");
        var editor = new CropsEditor(_t.Ctx);
        def.PopupX = 700;                                                    // a drag, behind the card
        def.PopupY = 450;
        Commit(Box(editor, "L.S.Crops.Window", "L.S.Slot.W"), "333");
        Assert.Equal((700, 450, 333), (def.PopupX, def.PopupY, def.PopupWidth));
        def.PopupX = 10;                                                     // dragged again; the next edit is another box
        Commit(Box(editor, "L.S.Crops.Window", "L.S.Slot.H"), "222");
        Assert.Equal((10, 450, 333, 222), (def.PopupX, def.PopupY, def.PopupWidth, def.PopupHeight));
        // A box that still holds the text it was given writes nothing (the stale X would undo the drag).
        _t.Timer.Elapse();
        def.PopupX = 99;
        Commit(Box(editor, "L.S.Crops.Window", "L.S.Slot.X"), Box(editor, "L.S.Crops.Window", "L.S.Slot.X").Text);
        Assert.Equal(99, def.PopupX);
    });

    /// <summary>Final review I2: "All other characters" is running ∪ has crops, not every known name.</summary>
    [Fact]
    public void Editor_CopyTargets_AreRunningOrCropOwners() => Sta.Run(() =>
    {
        S.Crops["Scout"] = new List<CropDefinition> { new() };
        S.Crops["logi"] = new List<CropDefinition> { new() };               // the source, in another case
        P.ThumbnailPositions["Ghost"] = new ThumbnailRect { X = 1, Y = 1, Width = 100, Height = 100 };
        P.Hotkeys["Hotkeyed"] = new HotkeyBinding();
        var editor = new CropsEditor(_t.Ctx);
        Assert.Contains("Ghost", editor.Names);                             // listed in the picker…
        Assert.Equal(new[] { "Scout" }, editor.CopyTargets("Logi"));         // …but not a copy target
    });

    /// <summary>Review Focus 4: a saved layout with visibility set CropEnabled behind the cached page.</summary>
    [Fact]
    public void CropsPage_ShowsTheStateAPresetLeft()
    {
        using var vm = new ShellVM(_t.Ctx, SettingsRegistry.Pages, a => a(), SettingsRegistry.Dynamic);
        vm.Navigate(ThumbnailsPages.CropsId);
        var enabled = (SettingVM)vm.Current!.Find("thumbs.crops.enabled")!;
        Assert.False(enabled.IsOn);
        Assert.True(vm.Current.Find("thumbs.crops.off")!.IsVisible);
        var raised = new List<string?>();
        enabled.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        S.CropEnabled = true;                                                // what ThumbnailManager.ApplyLayoutPreset does
        vm.Navigate(ThumbnailsPages.LayoutId);
        vm.Navigate(ThumbnailsPages.CropsId);
        Assert.Same(enabled, vm.Current!.Find("thumbs.crops.enabled"));      // the cached page…
        Assert.Contains("", raised);                                         // …told its switch to re-read
        Assert.True(enabled.IsOn);
        Assert.False(vm.Current.Find("thumbs.crops.off")!.IsVisible);
    }

    /// <summary>Review Focus 5: values an old or hand-edited file can hold. Opening a page must not "fix" them.</summary>
    [Fact]
    public void OpeningEveryThumbnailsPage_WritesNothing() => Sta.Run(() =>
    {
        S.ResizeThumbnailsOnHover = true;                 // shows the zoom slider…
        S.HoverScale = 1.333;                             // …at a value between whole percents
        S.CycleExclusionBadgePosition = "";               // shown as top left
        S.ThumbnailTextSize = "12,5";                     // typed in another language
        S.ShowProcessStats = true;
        S.ProcessStatsTextSize = "";                      // shown as 9
        S.NotLoggedInIndicator = "color";                 // a style with no option
        S.InactiveClientBorderColor = "";                 // no border
        S.ThumbnailBackgroundColor = "rgb(1,2,3)";        // a colour thumbnails can't paint
        S.SecondaryThumbnails["Logi"] = new SecondaryThumbnailSettings { Enabled = 0, Opacity = 10 };   // under the 8 % floor
        S.Crops["Logi"] = new List<CropDefinition> { new() { Opacity = 3 } };                           // under the 10 % floor
        var before = JsonSerializer.Serialize(S);
        var timer = new FakeTimer();
        using var h = new ShellHarness(_t.Service, ShellHarness.English(), timer);
        foreach (var id in new[] { ThumbnailsPages.AppearanceId, ThumbnailsPages.TextId, ThumbnailsPages.LayoutId, ThumbnailsPages.VisibilityId, ThumbnailsPages.CropsId })
        {
            h.Open(id, pumpMs: 300);                      // lets the slider cards' Delay=150 bindings run
            h.SaveFullPage("page-" + id + "-odd");
        }
        Assert.False(timer.Armed);
        Assert.Equal(before, JsonSerializer.Serialize(S));
    });

}
