using System.Collections;
using System.Collections.Concurrent;
using System.Drawing;
using System.Linq;
using System.Reflection;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.Views;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #36: ThumbnailManager.ApplyAlign moves and resizes the named thumbnails through the thumbnail's own
/// methods, as ONE layout-undo step, saves each moved one's place and the file once. Headless, like DragAllTests: the windows
/// are made and never shown, far off-screen; the work areas are handed in where a test is about the clamp.</summary>
public class ApplyAlignTests
{
    private const string A = "Fixture Alpha", B = "Fixture Bravo", C = "Fixture Charlie";
    private static readonly System.IntPtr WindowA = (System.IntPtr)1001, WindowB = (System.IntPtr)1002, WindowC = (System.IntPtr)1003;

    /// <summary>A work area that holds the far-off windows of these tests.</summary>
    private static readonly Rectangle Everywhere = new(-30000, -30000, 20000, 20000);
    private static readonly Rectangle[] Areas = { Everywhere };

    private static T Field<T>(object owner, string name) =>
        (T)owner.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(owner)!;

    private static ThumbnailWindow Thumb(System.IntPtr hwnd, string who, int x, int y, int w = 200, int h = 120)
    {
        var thumb = new ThumbnailWindow();
        thumb.Initialize(hwnd, who, w, h, x, y);
        return thumb;
    }

    private static Rectangle Place(ThumbnailWindow t) => new((int)t.Left, (int)t.Top, (int)t.Width, (int)t.Height);

    private static int UndoSteps(ThumbnailManager manager) => Field<IList>(manager, "_layoutUndo").Count;

    private static void Run(System.Action<ThumbnailManager, ThumbnailWindow, ThumbnailWindow, ThumbnailWindow, TestSettings> body) => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var manager = new ThumbnailManager(new WindowDiscoveryService(), t.Service);
        using var a = Thumb(WindowA, A, -20000, -20000);
        using var b = Thumb(WindowB, B, -19000, -18000);
        using var c = Thumb(WindowC, C, -19500, -19000);
        try
        {
            var mains = Field<ConcurrentDictionary<System.IntPtr, ThumbnailWindow>>(manager, "_thumbnails");
            mains[WindowA] = a; mains[WindowB] = b; mains[WindowC] = c;
            body(manager, a, b, c, t);
        }
        finally { t.Service.Dispose(); }
    });

    [Fact]
    public void AlignLeft_MovesTheOthersToTheLeftmostEdge_InOneUndoStep_BeforeAnythingMoved() => Run((manager, a, b, c, t) =>
    {
        Assert.True(manager.ApplyAlign(AlignOp.Left, new[] { A, B, C }, workAreas: Areas));

        Assert.Equal(new[] { -20000, -20000, -20000 }, new[] { a, b, c }.Select(x => (int)x.Left));
        Assert.Equal((-18000, -19000), ((int)b.Top, (int)c.Top));                     // only x changed
        Assert.Equal(1, UndoSteps(manager));                                           // one step for three thumbnails
        var snapshot = (Dictionary<string, ThumbnailRect>)Field<IList>(manager, "_layoutUndo")[0]!;
        Assert.Equal(-19000, snapshot[B].X);                                           // taken before the move
        Assert.Equal(-19500, snapshot[C].X);
    });

    [Fact]
    public void EveryMovedThumbnailIsSaved_InMemoryAndOnDisk() => Run((manager, a, b, c, t) =>
    {
        var path = t.Dir.File("EVE MultiPreview.json");
        manager.ApplyAlign(AlignOp.Top, new[] { A, B, C }, workAreas: Areas);

        var savedB = t.Service.GetThumbnailPosition(B)!;
        var savedC = t.Service.GetThumbnailPosition(C)!;
        Assert.Equal((-19000, -20000, 200, 120), (savedB.X, savedB.Y, savedB.Width, savedB.Height));
        Assert.Equal((-19500, -20000, 200, 120), (savedC.X, savedC.Y, savedC.Width, savedC.Height));

        var again = new SettingsService(path);                                         // the file was written, not only the settings in memory
        again.Load();
        Assert.Equal(-20000, again.GetThumbnailPosition(B)!.Y);
        Assert.Equal(-20000, again.GetThumbnailPosition(C)!.Y);
    });

    [Fact]
    public void DistributeH_PutsTheMiddleOneHalfwayBetweenTheOuterTwo() => Run((manager, a, b, c, t) =>
    {
        c.MoveTo(-19900, -19000);                                                     // next to A: A at -20000, B at -19000

        Assert.True(manager.ApplyAlign(AlignOp.DistributeH, new[] { A, B, C }, workAreas: Areas));

        Assert.Equal((-20000, -19500, -19000), ((int)a.Left, (int)c.Left, (int)b.Left));   // gaps of 300 between 200 wide thumbnails
        Assert.Equal(-19000, t.Service.GetThumbnailPosition(C)!.Y);
    });

    [Fact]
    public void WithTooFew_NothingMoves_NoUndoStepIsMade_AndItSaysSo() => Run((manager, a, b, c, t) =>
    {
        Assert.False(manager.ApplyAlign(AlignOp.DistributeH, new[] { A, B }, workAreas: Areas));       // spacing needs three
        Assert.False(manager.ApplyAlign(AlignOp.Left, new[] { A }, workAreas: Areas));                // aligning needs two
        Assert.False(manager.ApplyAlign(AlignOp.Left, new[] { A, "Fixture Nobody" }, workAreas: Areas));   // a name that is not running does not count
        Assert.False(manager.ApplyAlign(AlignOp.Left, System.Array.Empty<string>(), workAreas: Areas));

        Assert.Equal(0, UndoSteps(manager));
        Assert.False(manager.CanUndoLayout);
        Assert.Equal((-19000, -18000), ((int)b.Left, (int)b.Top));
        Assert.Null(t.Service.GetThumbnailPosition(B));
    });

    [Fact]
    public void AnOperationThatChangesNothing_MakesNoUndoStep() => Run((manager, a, b, c, t) =>
    {
        Assert.False(manager.ApplyAlign(AlignOp.Nudge, new[] { A }, 0, 0, Areas));
        Assert.True(manager.ApplyAlign(AlignOp.Top, new[] { A, B }, workAreas: Areas));
        Assert.Equal(1, UndoSteps(manager));
        Assert.False(manager.ApplyAlign(AlignOp.Top, new[] { A, B }, workAreas: Areas));              // already there
        Assert.Equal(1, UndoSteps(manager));
    });

    [Fact]
    public void ANudge_MovesBySteps_AndStopsAtTheWorkAreaEdge() => Run((manager, a, b, c, t) =>
    {
        Assert.True(manager.ApplyAlign(AlignOp.Nudge, new[] { A }, 10, -1, Areas));
        Assert.Equal((-19990, -20001), ((int)a.Left, (int)a.Top));
        Assert.Equal(-19990, t.Service.GetThumbnailPosition(A)!.X);

        manager.ApplyAlign(AlignOp.Nudge, new[] { B }, 0, 0, Areas);
        manager.ApplyAlign(AlignOp.Nudge, new[] { B }, -90000, 0, Areas);                           // far past the left edge of the area
        Assert.Equal(Everywhere.Left, (int)b.Left);
    });

    [Fact]
    public void WithoutWorkAreasHandedIn_TheScreensOwnAreAnythingOutsideIsPulledOnToOne() => Run((manager, a, b, c, t) =>
    {
        // The windows stand far off every screen: aligning them can only end up on a screen.
        Assert.True(manager.ApplyAlign(AlignOp.Left, new[] { A, B }));

        var screens = System.Windows.Forms.Screen.AllScreens.Select(s => s.WorkingArea).ToList();
        foreach (var thumb in new[] { a, b })
            Assert.Contains(screens, area => area.Contains(Place(thumb)));
    });

    [Fact]
    public void MatchWidth_CopiesTheFirstNamesWidth_NotTheFirstInTheList() => Run((manager, a, b, c, t) =>
    {
        b.Resize(300, 90);

        Assert.True(manager.ApplyAlign(AlignOp.MatchWidth, new[] { B, A, C }, workAreas: Areas));

        Assert.Equal(new[] { 300, 300, 300 }, new[] { a, b, c }.Select(x => (int)x.Width));
        Assert.Equal(new[] { 120, 90, 120 }, new[] { a, b, c }.Select(x => (int)x.Height));     // without the lock only the width changes
        Assert.Equal(300, t.Service.GetThumbnailPosition(A)!.Width);
        Assert.Equal(120, t.Service.GetThumbnailPosition(A)!.Height);
        Assert.Null(t.Service.GetThumbnailPosition(B));                                          // B was already 300: not moved, not saved
    });

    [Fact]
    public void MatchWidth_WithTheAspectLock_KeepsEachShape_WithoutItOnlyTheWidthChanges() => Run((manager, a, b, c, t) =>
    {
        b.Resize(400, 100);                                                                       // 4:1; A is 200 x 120
        t.Service.Settings.LockResizeAspect = true;

        manager.ApplyAlign(AlignOp.MatchWidth, new[] { A, B }, workAreas: Areas);
        Assert.Equal((200, 50), ((int)b.Width, (int)b.Height));                                   // 200 wide at 4:1

        t.Service.Settings.LockResizeAspect = false;
        b.Resize(400, 100);
        manager.ApplyAlign(AlignOp.MatchWidth, new[] { A, B }, workAreas: Areas);
        Assert.Equal((200, 100), ((int)b.Width, (int)b.Height));
    });

    /// <summary>A Match never leaves a thumbnail smaller than a drag could: the resize floor (80 x 50 by default) is handed to
    /// LayoutAlign, and the shape is kept while the lock is on.</summary>
    [Fact]
    public void MatchWidth_NeverSetsASizeUnderTheResizeFloor() => Run((manager, a, b, c, t) =>
    {
        a.Resize(400, 100);                                                                       // 4:1
        b.Resize(100, 60);
        t.Service.Settings.LockResizeAspect = true;
        var (floorW, floorH) = ThumbnailManager.ResizeFloor(t.Service.Settings);

        manager.ApplyAlign(AlignOp.MatchWidth, new[] { B, A }, workAreas: Areas);                 // 100 wide at 4:1 would be 100 x 25

        Assert.True(a.Width >= floorW && a.Height >= floorH, $"{a.Width} x {a.Height} is under {floorW} x {floorH}");
        Assert.Equal((200, 50), ((int)a.Width, (int)a.Height));                                   // scaled together, still 4:1
    });

    [Fact]
    public void MatchHeight_AndASecondUndoStep_AreSeparateOperations() => Run((manager, a, b, c, t) =>
    {
        b.Resize(200, 60);
        manager.ApplyAlign(AlignOp.MatchHeight, new[] { B, A, C }, workAreas: Areas);
        Assert.Equal(new[] { 60, 60, 60 }, new[] { a, b, c }.Select(x => (int)x.Height));
        manager.ApplyAlign(AlignOp.Left, new[] { A, B }, workAreas: Areas);
        Assert.Equal(2, UndoSteps(manager));
    });

    [Fact]
    public void ANameInAnotherCase_FindsItsThumbnail() => Run((manager, a, b, c, t) =>
    {
        Assert.True(manager.ApplyAlign(AlignOp.Left, new[] { "fixture alpha", "FIXTURE BRAVO" }, workAreas: Areas));
        Assert.Equal((int)a.Left, (int)b.Left);
    });
}
