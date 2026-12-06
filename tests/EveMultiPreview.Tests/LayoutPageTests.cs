using System.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

public class LayoutPageTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();
    private AppSettings S => _t.Service.Settings;

    private static SettingDescriptor Find(string id) => SettingsRegistry.Settings.Single(s => s.Id == id);
    private static EditorItem Editor(string id) => SettingsRegistry.Items.OfType<EditorItem>().Single(e => e.Id == id);

    [Fact]
    public void NewThumbnails_EditTheStartLocation_AndRepaint()
    {
        var x = Find("thumbs.layout.startX");
        x.Set(S, 40.0);
        Assert.Equal(40.0, S.ThumbnailStartLocation.X);
        Assert.Equal(280.0, S.ThumbnailStartLocation.Width);                  // the other fields stay
        Assert.Equal(new[] { "AppSettings.ThumbnailStartLocation" }, x.Binds);
        Assert.Equal(ApplyScope.Thumbnails, x.Apply);
        Assert.Equal(Setting.ErrRange, Find("thumbs.layout.startWidth").Validate!(30.0));
        Assert.Null(Find("thumbs.layout.startY").Validate!(-200.0));         // an offset may be negative
    }

    [Fact]
    public void Snapping_OnlySaves_AndTheDistanceFollowsTheSwitch()
    {
        Assert.Equal(ApplyScope.Save, Find("thumbs.layout.snap").Apply);
        var distance = Find("thumbs.layout.snapDistance");
        Assert.Equal(ApplyScope.Save, distance.Apply);
        Assert.False(distance.ShowIf!(new AppSettings { ThumbnailSnap = false }));
        Assert.True(distance.ShowIf!(new AppSettings { ThumbnailSnap = true }));
        Assert.DoesNotContain("TxtGutter", distance.Replaces);               // the gap card claims it now (IDEAS P27)
    }

    [Fact]
    public void LockAndConfine_ReapplyLikeTheOldSwitches()
    {
        Assert.Equal(ApplyScope.Thumbnails, Find("thumbs.layout.lock").Apply);
        Assert.Equal(new[] { "AppSettings.LockPositions" }, Find("thumbs.layout.lock").Binds);
        Assert.Equal(ApplyScope.Thumbnails, Find("thumbs.layout.confine").Apply);
    }

    /// <summary>Never run Identify here: it opens a window on every real monitor.</summary>
    [Fact]
    public void Identify_AndTheMonitorPicker_AreOnThisPage()
    {
        var identify = SettingsRegistry.Actions.Single(a => a.Id == "thumbs.layout.identify");
        Assert.Contains("OnIdentifyMonitors", identify.Replaces);
        Assert.Equal(ThumbnailsPages.LayoutId, SettingsRegistry.PageOf("thumbs.layout.identifyRow")!.Id);
        Assert.Equal(new[] { "AppSettings.PreferredMonitor" }, Editor("thumbs.layout.monitor").Binds);
    }

    [Fact]
    public void History_IsGreyedOutWithoutThumbnails_AndResetAsksNothing() => Sta.Run(() =>
    {
        var editor = new LayoutHistoryEditor(_t.Ctx);
        Assert.Equal((false, false, false), (editor.CanUndo, editor.CanRedo, editor.CanReset));
        editor.Reset();
        Assert.Empty(_t.Host.Confirms);
        Assert.Equal(new[] { "OnUndoLayout", "OnRedoLayout", "OnResetThumbnailPositions" }, Editor("thumbs.layout.history").Replaces);
    });
}
