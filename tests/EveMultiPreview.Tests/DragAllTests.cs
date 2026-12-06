using System.Collections.Concurrent;
using System.Reflection;
using EveMultiPreview.Services;
using EveMultiPreview.Views;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS P96 (Plan 20, Task 5): a drag-all (Ctrl held while a thumbnail is dragged) moves every thumbnail with the
/// dragged one. When it ends, the others' places are saved and the table of start positions is cleared, so the next drag-all
/// starts from where the thumbnails are then. The windows are shown off-screen; no pixel is read, no mouse is moved.</summary>
public class DragAllTests
{
    private const string A = "Fixture Alpha", B = "Fixture Bravo";
    private static readonly IntPtr WindowA = (IntPtr)1001, WindowB = (IntPtr)1002;

    private static T Field<T>(object owner, string name) =>
        (T)owner.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(owner)!;

    private static ThumbnailWindow Thumb(IntPtr hwnd, string who, int x, int y)
    {
        var thumb = new ThumbnailWindow();
        thumb.Initialize(hwnd, who, 200, 120, x, y);
        return thumb;
    }

    private static void Call(ThumbnailManager manager, string method, params object[] args) =>
        typeof(ThumbnailManager).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(manager, args);

    /// <summary>One tick of a drag-all: the dragged thumbnail is <paramref name="source"/>, the mouse is dx, dy from where it started.</summary>
    private static void DragAll(ThumbnailManager manager, ThumbnailWindow source, double dx, double dy) =>
        Call(manager, "OnDragMoveAll", source, dx, dy);

    /// <summary>The drag ends: the thumbnail reports its place, as it does when the right button is let go.</summary>
    private static void Release(ThumbnailManager manager, ThumbnailWindow source) =>
        Call(manager, "OnThumbnailPositionChanged", source, (int)source.Left, (int)source.Top, (int)source.Width, (int)source.Height);

    private static int StartTableSize(ThumbnailManager manager) =>
        ((System.Collections.IDictionary)Field<object>(manager, "_dragAllStartPositions")).Count;

    private static void Run(System.Action<ThumbnailManager, ThumbnailWindow, ThumbnailWindow, TestSettings> body) => Sta.Run(() =>
    {
        using var t = new TestSettings();
        t.Service.Settings.ThumbnailSnap = false;
        var manager = new ThumbnailManager(new WindowDiscoveryService(), t.Service);
        using var a = Thumb(WindowA, A, -20000, -20000);
        using var b = Thumb(WindowB, B, -19000, -18000);
        try
        {
            var mains = Field<ConcurrentDictionary<IntPtr, ThumbnailWindow>>(manager, "_thumbnails");
            mains[WindowA] = a; mains[WindowB] = b;
            body(manager, a, b, t);
        }
        finally { t.Service.Dispose(); }
    });

    [Fact]
    public void WhenADragAllEnds_TheOthersPlacesAreSaved_AndTheStartTableIsCleared() => Run((manager, a, b, t) =>
    {
        DragAll(manager, a, 10, 5);
        DragAll(manager, a, 20, 10);
        Assert.Equal((-18980, -17990), ((int)b.Left, (int)b.Top));      // the other thumbnail followed the mouse
        Assert.Equal(2, StartTableSize(manager));                      // the gesture's start positions, while it runs
        Assert.Null(t.Service.GetThumbnailPosition(B));                // and nothing is saved on the way: not on every move

        Release(manager, a);

        Assert.Equal(0, StartTableSize(manager));
        var saved = t.Service.GetThumbnailPosition(B);
        Assert.NotNull(saved);
        Assert.Equal((-18980, -17990), (saved!.X, saved.Y));
    });

    [Fact]
    public void ASecondDragAll_StartsFromWhereTheOthersAre_NotFromTheFirstOnesStart() => Run((manager, a, b, t) =>
    {
        DragAll(manager, a, 10, 5);
        Release(manager, a);                                           // b stands at (-18990, -17995)

        DragAll(manager, a, 4, 4);

        Assert.Equal((-18986, -17991), ((int)b.Left, (int)b.Top));
    });

    [Fact]
    public void AReleaseWithoutADragAll_SavesOnlyThatThumbnail() => Run((manager, a, b, t) =>
    {
        Release(manager, a);

        Assert.NotNull(t.Service.GetThumbnailPosition(A));
        Assert.Null(t.Service.GetThumbnailPosition(B));
        Assert.Equal((-19000, -18000), ((int)b.Left, (int)b.Top));
    });
}
