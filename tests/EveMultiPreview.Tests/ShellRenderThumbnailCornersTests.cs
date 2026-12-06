using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using EveMultiPreview.Views;
using Xunit.Abstractions;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS P8: the window region of a rounded thumbnail. It needs a created window handle (the region is Windows'
/// own, read back with GetWindowRgnBox), so it lives with the render classes. Windows stay hidden, 10 000 pixels off
/// the screen; the DWM source is none.</summary>
public class ShellRenderThumbnailCornersTests
{
    private readonly ITestOutputHelper _out;
    public ShellRenderThumbnailCornersTests(ITestOutputHelper output) => _out = output;

    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly Rectangle Monitor = new(-20000, -20000, 1920, 1040);

    [DllImport("user32.dll")] private static extern int GetWindowRgnBox(IntPtr hwnd, out RECT box);
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    private const int RegionError = 0;    // the window has no region

    /// <summary>A real thumbnail with its handle made (not shown), and the pointer's part said in its place.</summary>
    private sealed class Cornered : ThumbnailWindow
    {
        public void PointerOn() => OnMouseEnter(EventArgs.Empty);
        public void PointerOff() => OnMouseLeave(EventArgs.Empty);
        public void HoverZoomNow()
        {
            var timer = (System.Windows.Forms.Timer)typeof(ThumbnailWindow).GetField("_hoverTimer", Hidden)!.GetValue(this)!;
            typeof(System.Windows.Forms.Timer).GetMethod("OnTick", Hidden)!.Invoke(timer, new object[] { EventArgs.Empty });
        }
    }

    private static Cornered Made(int x = -10000, int y = -10000, int w = 200, int h = 120)
    {
        var thumb = new Cornered { WorkAreaFor = _ => Monitor };
        thumb.Initialize(IntPtr.Zero, "Fixture Alpha", w, h, x, y);
        _ = thumb.Handle;
        return thumb;
    }

    private static void Close(ThumbnailWindow thumb)
    {
        thumb.Cleanup();
        thumb.Dispose();
    }

    /// <summary>The size of the region Windows holds for the window, or null when it holds none.</summary>
    private static Size? WindowsRegion(ThumbnailWindow thumb)
    {
        if (GetWindowRgnBox(thumb.Handle, out var box) == RegionError) return null;
        Assert.Equal((0, 0), (box.Left, box.Top));
        return new Size(box.Right, box.Bottom);
    }

    [Fact]
    public void ZeroRadius_LeavesNoRegion() => Sta.Run(() =>
    {
        var thumb = Made();
        try
        {
            Assert.Null(thumb.Region);
            Assert.Null(WindowsRegion(thumb));                 // never set: the window is as square as it always was
            thumb.SetCornerRadius(12);
            Assert.NotNull(WindowsRegion(thumb));
            thumb.SetCornerRadius(0);                          // and switched off again
            Assert.Null(thumb.Region);
            Assert.Null(WindowsRegion(thumb));
        }
        finally { Close(thumb); }
    });

    /// <summary>The production order: ThumbnailManager initialises the window and applies the settings (the radius) before
    /// any handle exists; the handle comes later. The region must then reach the real HWND, not only be stored.</summary>
    [Fact]
    public void ARadiusSetBeforeTheHandleExists_IsOnTheWindowWhenTheHandleIsMade() => Sta.Run(() =>
    {
        var thumb = new Cornered { WorkAreaFor = _ => Monitor };
        thumb.Initialize(IntPtr.Zero, "Fixture Alpha", 200, 120, -10000, -10000);
        try
        {
            thumb.SetCornerRadius(12);
            Assert.False(thumb.IsHandleCreated);
            _ = thumb.Handle;
            Assert.Equal(new Size(200, 120), WindowsRegion(thumb));      // no size change since: the handle alone must do it
            Assert.False(thumb.Region!.IsVisible(new Point(0, 0)));
        }
        finally { Close(thumb); }
    });

    [Fact]
    public void RadiusSet_GivesARegionOfTheWindowSize_AndFollowsAResize() => Sta.Run(() =>
    {
        var thumb = Made();
        try
        {
            thumb.SetCornerRadius(12);
            Assert.Equal(new Size(200, 120), WindowsRegion(thumb));
            Assert.False(thumb.Region!.IsVisible(new Point(0, 0)));      // the corner is cut
            Assert.True(thumb.Region.IsVisible(new Point(100, 60)));

            thumb.Resize(300, 180);                                      // the manager's resize
            Assert.Equal(new Size(300, 180), WindowsRegion(thumb));
            Assert.False(thumb.Region!.IsVisible(new Point(299, 179)));  // the NEW corner is cut, not the old one's place
            Assert.True(thumb.Region.IsVisible(new Point(250, 150)));

            thumb.Width = 150;                                           // a size written through the shim (a drag, a save)
            thumb.Height = 90;
            Assert.Equal(new Size(150, 90), WindowsRegion(thumb));
        }
        finally { Close(thumb); }
    });

    /// <summary>The window's REAL size is what the region follows: the hover zoom has the window larger than the size
    /// the Width and Height shims report, and an alert grows it too.</summary>
    [Fact]
    public void TheRegion_FollowsTheRealSize_InAHoverZoom_AndInAnAlertGrowth() => Sta.Run(() =>
    {
        var thumb = Made(-19000, -19500);
        try
        {
            thumb.SetCornerRadius(12);
            thumb.SetHoverScale(1.5);
            thumb.PointerOn();
            thumb.HoverZoomNow();
            Assert.Equal(new Size(300, 180), thumb.Size);                // zoomed
            Assert.Equal(200.0, thumb.Width);                            // and the shim says the resting size
            Assert.Equal(new Size(300, 180), WindowsRegion(thumb));      // the region is of the real one
            Assert.False(thumb.Region!.IsVisible(new Point(299, 0)));

            thumb.PointerOff();                                          // the zoom ends
            Assert.Equal(new Size(200, 120), thumb.Size);
            Assert.Equal(new Size(200, 120), WindowsRegion(thumb));

            thumb.SetAlertScale(2.0);                                    // an alert grows it around its own place
            Assert.True(thumb.IsAlertEnlarged);
            Assert.Equal(new Size(400, 240), thumb.Size);
            Assert.Equal(new Size(400, 240), WindowsRegion(thumb));
            Assert.False(thumb.Region!.IsVisible(new Point(399, 239)));

            thumb.SetAlertScale(1.0);
            Assert.False(thumb.IsAlertEnlarged);
            Assert.Equal(new Size(200, 120), WindowsRegion(thumb));
        }
        finally { Close(thumb); }
    });

    /// <summary>The measured cost the plan asks for: 24 thumbnails, each resized 50 times without corners and then 50 times
    /// at radius 12. The numbers go to the test output; the assertion is only that every window ends with a region of its
    /// own size.</summary>
    [Fact]
    public void TwentyFourThumbnails_ResizeWithRegions() => Sta.Run(() =>
    {
        const int count = 24, resizes = 50;
        var windows = new List<Cornered>();
        try
        {
            for (int i = 0; i < count; i++)
                windows.Add(Made(-10000 + i * 20, -10000 + i * 20, 200 + i, 120 + i));

            TimeSpan Pass(int firstStep)
            {
                var clock = Stopwatch.StartNew();
                for (int step = firstStep; step < firstStep + resizes; step++)
                    for (int i = 0; i < count; i++)
                        windows[i].Resize(200 + i + step * 4, 120 + i + step * 3);
                return clock.Elapsed;
            }

            var square = Pass(1);                                        // radius 0: what resizing costs anyway
            foreach (var thumb in windows) thumb.SetCornerRadius(12);
            var rounded = Pass(1 + resizes);                             // radius 12: the same, with a region each time

            for (int i = 0; i < count; i++)
                Assert.Equal(new Size(200 + i + 2 * resizes * 4, 120 + i + 2 * resizes * 3), WindowsRegion(windows[i]));

            int total = count * resizes;
            _out.WriteLine($"{count} thumbnails x {resizes} resizes = {total} resizes per pass. " +
                           $"Radius 0: {square.TotalMilliseconds:0.0} ms in all, {square.TotalMilliseconds / total:0.000} ms per resize. " +
                           $"Radius 12: {rounded.TotalMilliseconds:0.0} ms in all, {rounded.TotalMilliseconds / total:0.000} ms per resize. " +
                           $"The regions cost {(rounded - square).TotalMilliseconds / total:0.000} ms per resize.");
        }
        finally { foreach (var thumb in windows) Close(thumb); }
    });
}
