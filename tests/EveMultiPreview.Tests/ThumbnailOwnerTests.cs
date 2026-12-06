using EveMultiPreview.Interop;
using EveMultiPreview.Views;

namespace EveMultiPreview.Tests;

/// <summary>#119 (Pooooooky): with Keep above EVE clients, a thumbnail's picture sat behind the EVE client while its labels
/// stayed above. The 3.1.11 [Thumb:Stuck] log showed every stuck body with topmost=False, swpOk=True and owner= non-zero:
/// the raise succeeded and did not hold, because the body was owned. 3.1.4 cleared the owner in OnHandleCreated, but
/// WinForms' Form.CreateHandle sets the hidden taskbar owner of a ShowInTaskbar=false form AFTER that event, so the clear
/// was undone at once on every thumbnail. The owner is now cleared once CreateHandle has returned.</summary>
public class ThumbnailOwnerTests
{
    [Fact]
    public void A_thumbnail_has_no_owner_once_its_window_exists() => Sta.Run(() =>
    {
        using var thumb = new ThumbnailWindow();
        thumb.MoveTo(-20000, -20000);
        var hwnd = thumb.Handle;   // creates the window
        Assert.Equal(IntPtr.Zero, User32.GetWindowLongPtr(hwnd, User32.GWLP_HWNDPARENT));
    });

    /// <summary>Not asserted here: that the body then takes the topmost band. Whether Windows grants that to a process
    /// that is not in front varied from run to run on the test host (#119 investigation, 2026-11-24).</summary>
    [Fact]
    public void A_shown_thumbnail_still_has_no_owner() => Sta.Run(() =>
    {
        using var thumb = new ThumbnailWindow();
        thumb.MoveTo(-20000, -20000);
        thumb.Show();
        thumb.SetTopmost(true);
        Assert.Equal(IntPtr.Zero, User32.GetWindowLongPtr(thumb.Handle, User32.GWLP_HWNDPARENT));
        thumb.Hide();
    });

    [Fact]
    public void A_thumbnail_stays_off_the_taskbar_without_its_owner() => Sta.Run(() =>
    {
        using var thumb = new ThumbnailWindow();
        var ex = User32.GetWindowLong(thumb.Handle, User32.GWL_EXSTYLE);
        Assert.NotEqual(0, ex & User32.WS_EX_TOOLWINDOW);   // what keeps it off the taskbar and Alt+Tab now
    });
}
