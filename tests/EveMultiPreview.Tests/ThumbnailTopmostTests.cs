namespace EveMultiPreview.Tests;

/// <summary>#119: "Keep above EVE clients" left the thumbnail picture behind the client while its labels stayed above.
/// No test can raise real windows over an EVE client, so these pin the three parts of the fix in the source.</summary>
public class ThumbnailTopmostTests
{
    [Fact]
    public void ApplySettings_UsesTheSweepsRule_NotAlwaysOnTopAlone()
    {
        var code = SourceText.Code("Services", "ThumbnailManager.cs");
        Assert.Contains("thumb.SetTopmost(s.ShowThumbnailsAlwaysOnTop || (s.KeepThumbnailsAboveClients && _lastEveFocused));", code);
        Assert.DoesNotContain("thumb.SetTopmost(s.ShowThumbnailsAlwaysOnTop);", code);
    }

    [Fact]
    public void TheSweep_ConvergesOnTheRealTopmostBits()
    {
        var code = SourceText.Code("Services", "ThumbnailManager.cs");
        Assert.Contains("(desiredTopmost && thumb.TopmostBits() != (true, true))", code);
    }

    /// <summary>A thumbnail's right-click menu stays on top: the sweep leaves z-order alone while one is open, but only after
    /// the watchdog that clears a menu flag left up with no menu on the screen.</summary>
    [Fact]
    public void TheSweep_PausesWhileAThumbnailMenuIsOpen_AfterTheMenuWatchdog()
    {
        var code = SourceText.Code("Services", "ThumbnailManager.cs");
        int watchdog = code.IndexOf("t.EnsureMenuStateValid();", StringComparison.Ordinal);
        int pause = code.IndexOf("if (ThumbnailWindow.MenuOpen)\n            return;", StringComparison.Ordinal);
        if (pause < 0) pause = code.IndexOf("if (ThumbnailWindow.MenuOpen)\r\n            return;", StringComparison.Ordinal);
        int raise = code.IndexOf("bool desiredTopmost = s.ShowThumbnailsAlwaysOnTop", StringComparison.Ordinal);
        Assert.True(watchdog >= 0 && pause > watchdog && raise > pause);
    }

    // TheThumbnail_DropsWinFormsHiddenOwner (3.1.4) pinned the owner clear inside OnHandleCreated, where WinForms undid it
    // at once (#119). ThumbnailOwnerTests now checks the real window's owner instead.
}
