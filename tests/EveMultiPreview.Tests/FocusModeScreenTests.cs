using EveMultiPreview.Services;
using EveMultiPreview.Views;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #35: a thumbnail focus mode holds stays hidden whatever shows it, letting go shows only what nothing else
/// hides, and App looks only while focus mode is on. The thumbnail is never shown on a monitor: it is moved far off-screen
/// first, should the hold ever fail.</summary>
public class FocusModeScreenTests
{
    private static string Body(string code, string signature)
    {
        int at = code.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(at >= 0, signature);
        return code[at..code.IndexOf("\n    }", at, StringComparison.Ordinal)];
    }

    /// <summary>Review Focus 4.</summary>
    [Fact]
    public void AHeldThumbnail_StaysHidden_WhateverShowsIt() => Sta.Run(() =>
    {
        using var thumb = new ThumbnailWindow();
        thumb.MoveTo(-20000, -20000);
        Assert.False(thumb.HeldHidden);
        thumb.SetHeldHidden(true);
        thumb.ShowWithOverlay();
        thumb.Visibility = System.Windows.Visibility.Visible;
        Assert.False(thumb.Visible);
        Assert.True(thumb.HeldHidden);
        thumb.SetHeldHidden(false);
        Assert.False(thumb.Visible);                                                       // letting go shows nothing by itself: the manager decides
    });

    /// <summary>Review Focus 4: a held thumbnail's text overlay stays hidden when a settings Apply, the settings window closing,
    /// a client restored from minimized or a switch back to EVE reaches ApplyVisualOpacity (through ShowDwmOnly); it needs no
    /// look of focus mode to be hidden again. Let go, the same call shows it. The window is moved off-screen first.</summary>
    [Fact]
    public void AHeldThumbnailsText_IsNotShownByAnApply_AndLettingGoShowsItAgain() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var manager = new ThumbnailManager(new WindowDiscoveryService(), t.Service);
        using var thumb = new ThumbnailWindow();
        try
        {
            thumb.Initialize(IntPtr.Zero, "Fixture Alpha", 200, 120, -20000, -20000);
            var thumbnails = (System.Collections.Concurrent.ConcurrentDictionary<IntPtr, ThumbnailWindow>)typeof(ThumbnailManager)
                .GetField("_thumbnails", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(manager)!;
            thumbnails[(IntPtr)1001] = thumb;
            var overlay = (TextOverlayWindow)typeof(ThumbnailWindow)
                .GetField("_textOverlay", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(thumb)!;
            thumb.ShowWithOverlay();
            Assert.True(overlay.IsVisible);

            manager.HoldForFocus(new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Fixture Alpha" });
            Assert.True(thumb.HeldHidden);
            Assert.False(overlay.IsVisible);

            thumb.ApplyVisualOpacity(255);                                             // what an Apply does to every thumbnail
            Assert.False(overlay.IsVisible);                                           // no tick needed: the text did not come back
            thumb.ApplyVisualOpacity(0);
            Assert.False(overlay.IsVisible);

            thumb.SetHeldHidden(false);
            thumb.ApplyVisualOpacity(255);
            Assert.False(overlay.IsVisible);                                           // the thumbnail is still hidden, so its text is too (#138)
            thumb.ShowWithOverlay();                                                   // what the manager does when it lets go
            thumb.ApplyVisualOpacity(255);
            Assert.True(overlay.IsVisible);
        }
        finally { thumb.Cleanup(); t.Service.Dispose(); }
    });

    /// <summary>Review Focus 4, the backstop: should anything else show a held thumbnail's text overlay, the next look of focus
    /// mode (HoldForFocus) hides it again with the thumbnail still held. The window is moved off-screen first.</summary>
    [Fact]
    public void AHeldThumbnailsText_ShownByAnythingElse_IsHiddenAtTheNextLook() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var manager = new ThumbnailManager(new WindowDiscoveryService(), t.Service);
        using var thumb = new ThumbnailWindow();
        try
        {
            thumb.Initialize(IntPtr.Zero, "Fixture Alpha", 200, 120, -20000, -20000);
            var thumbnails = (System.Collections.Concurrent.ConcurrentDictionary<IntPtr, ThumbnailWindow>)typeof(ThumbnailManager)
                .GetField("_thumbnails", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(manager)!;
            thumbnails[(IntPtr)1001] = thumb;
            var overlay = (TextOverlayWindow)typeof(ThumbnailWindow)
                .GetField("_textOverlay", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(thumb)!;
            thumb.ShowWithOverlay();

            var held = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Fixture Alpha" };
            manager.HoldForFocus(held);
            Assert.False(overlay.IsVisible);

            overlay.Show();                                                            // stands for any other path that shows it
            Assert.True(overlay.IsVisible);
            manager.HoldForFocus(held);                                                // the next look
            Assert.False(overlay.IsVisible);
            Assert.False(thumb.Visible);
            Assert.True(thumb.HeldHidden);
        }
        finally { thumb.Cleanup(); t.Service.Dispose(); }
    });

    /// <summary>Review Focus 4: letting go shows a thumbnail only when nothing else hides it.</summary>
    [Fact]
    public void LettingGo_ShowsOnlyWhatNothingElseHides()
    {
        var manager = SourceText.Code("Services", "ThumbnailManager.cs");
        var hold = Body(manager, "public void HoldForFocus(IReadOnlySet<string> held)");
        Assert.Contains("thumb.SetHeldHidden(hold);", hold);
        Assert.Contains("if (!hold && ShowsWhenLetGo(hwnd, thumb)) thumb.ShowWithOverlay();", hold);
        var shows = manager[manager.IndexOf("private bool ShowsWhenLetGo(IntPtr hwnd, ThumbnailWindow thumb) =>", StringComparison.Ordinal)..];
        shows = shows[..shows.IndexOf(';')];
        foreach (var part in new[] { "!_thumbnailsHidden", "!_primaryHidden &&", "!_primaryHiddenByFocus", "!IsCharacterUserHidden(thumb.CharacterName ?? \"\")",
                                     "!(_settings.Settings.HideActiveThumbnail && hwnd == Interop.User32.GetForegroundWindow())" })
            Assert.Contains(part, shows);
        Assert.Contains("_thumbnails.TryGetValue(ActiveClient(), out var thumb) ? thumb.CharacterName ?? \"\" : \"\"", manager);
        var window = SourceText.Code("Views", "ThumbnailWindow.cs");
        Assert.Contains("if (HeldHidden) return;", Body(window, "public void ShowWithOverlay()"));
        Assert.Contains("if (shouldShow) { if (!Visible && !HeldHidden) { Show(); ", window);
    }

    [Fact]
    public void App_TogglesFocusMode_AndLooksOnlyWhileItIsOn()
    {
        var app = SourceText.Code("App.xaml.cs");
        Assert.Contains("_hotkeyService.FocusModeToggled += ToggleFocusMode;", app);
        int timer = app.IndexOf("hotkeyToggleTimer.Tick += (_, _) =>", StringComparison.Ordinal);
        Assert.Contains("FollowFocusMode();", app[timer..app.IndexOf("hotkeyToggleTimer.Start();", timer, StringComparison.Ordinal)]);
        var follow = Body(app, "private void FollowFocusMode()");
        int on = follow.IndexOf("if (!_focusModeOn", StringComparison.Ordinal);
        Assert.True(on >= 0 && on < follow.IndexOf("FocusMode.Options(", StringComparison.Ordinal), "nothing is read while focus mode is off");
        Assert.Contains("_thumbnailManager.HoldForFocus(FocusMode.Held(group, _thumbnailManager.GetActiveCharacterNames(), alertsShow,", follow);
        Assert.Contains("name => _thumbnailManager.Attention.Has(name)", follow);
        var toggle = Body(app, "private void ToggleFocusMode()");
        Assert.Contains("_thumbnailManager.HoldForFocus(FocusMode.Nobody);", toggle);
        Assert.DoesNotContain("Save", toggle);                                               // on or off is never saved
    }

    [Fact]
    public void ThePressSays_WhichGroup_OrWhyEverythingShows()
    {
        var en = TestStrings.English();
        Assert.Contains("{0}", en["L.Focus.On"]);
        Assert.Contains("{0}", en["L.Focus.NoSuchGroup"]);
        Assert.DoesNotContain("{0}", en["L.Focus.NoGroup"]);
        NewKeys.InNineLanguages("L.Focus.On", "L.Focus.Off", "L.Focus.NoGroup", "L.Focus.NoSuchGroup");
    }
}
