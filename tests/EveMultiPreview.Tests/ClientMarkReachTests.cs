using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.Views;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS P114 (Plan 20, Task 4): Not responding and Disconnected are drawn on a client's second thumbnail and crop
/// windows as on its main thumbnail, from the same state (ClientWatch's change, handed to ThumbnailManager.SetClientMark).
/// Windows are shown off-screen; no pixel is read.</summary>
public class ClientMarkReachTests
{
    private const string A = "Fixture Alpha", B = "Fixture Bravo";
    private static readonly IntPtr WindowA = (IntPtr)1001, WindowB = (IntPtr)1002;

    private static T Field<T>(object owner, string name) =>
        (T)owner.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(owner)!;

    private static ThumbnailWindow Thumb(IntPtr hwnd, string who)
    {
        var thumb = new ThumbnailWindow();
        thumb.Initialize(hwnd, who, 200, 120, -20000, -20000);
        return thumb;
    }

    /// <summary>What the badge of a window's text overlay shows: its words, or null while it is hidden.</summary>
    private static string? Badge(TextOverlayWindow overlay)
    {
        var badge = (Border)overlay.FindName("ClientMarkBadge");
        var text = (TextBlock)overlay.FindName("ClientMarkText");
        return badge.Visibility == Visibility.Visible ? text.Text : null;
    }

    private static string? Badge(ThumbnailWindow window) => Badge(Field<TextOverlayWindow>(window, "_textOverlay"));

    /// <summary>The crop's label overlay is made when its window has loaded.</summary>
    private static string? Badge(CropWindow window)
    {
        window.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
        return Badge(Field<TextOverlayWindow>(window, "_textOverlay"));
    }

    [Fact]
    public void TheWords_AreOneMappingForEveryWindowKind()
    {
        var en = TestStrings.English();
        Assert.Equal(en["L.Thumb.NotResponding"], ClientMarks.Text(ClientMark.NotResponding));
        Assert.Equal(en["L.Thumb.Disconnected"], ClientMarks.Text(ClientMark.Disconnected));
        Assert.Null(ClientMarks.Text(ClientMark.None));
        // The three window kinds ask that one mapping and draw it on the same overlay.
        Assert.Contains("_textOverlay?.SetClientMark(ClientMarks.Text(mark));", SourceText.Code("Views", "ThumbnailWindow.cs"));
        Assert.Contains("_textOverlay?.SetClientMark(ClientMarks.Text(mark));", SourceText.Code("Views", "CropWindow.xaml.cs"));
    }

    [Fact]
    public void TheMark_ReachesTheSecondThumbnail_OfThatCharacterOnly_AndGoesWithTheState() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var manager = new ThumbnailManager(new WindowDiscoveryService(), t.Service);
        using var mainA = Thumb(WindowA, A);
        using var mainB = Thumb(WindowB, B);
        using var pipA = Thumb(IntPtr.Zero, A);
        using var pipB = Thumb(IntPtr.Zero, B);
        try
        {
            var mains = Field<ConcurrentDictionary<IntPtr, ThumbnailWindow>>(manager, "_thumbnails");
            var pips = Field<ConcurrentDictionary<string, ThumbnailWindow>>(manager, "_secondaryThumbnails");
            mains[WindowA] = mainA; mains[WindowB] = mainB; pips[A] = pipA; pips[B] = pipB;

            manager.SetClientMark(WindowA, ClientMark.NotResponding);
            Assert.Equal(ClientMarks.Text(ClientMark.NotResponding), Badge(mainA));
            Assert.Equal(ClientMarks.Text(ClientMark.NotResponding), Badge(pipA));   // the same words, from the same state
            Assert.Equal(ClientMark.NotResponding, pipA.Mark);                       // so its menu offers "End this frozen client…" too
            Assert.Null(Badge(pipB));                                                // another character's second thumbnail
            Assert.Null(Badge(mainB));

            manager.SetClientMark(WindowA, ClientMark.Disconnected);
            Assert.Equal(ClientMarks.Text(ClientMark.Disconnected), Badge(pipA));

            manager.SetClientMark(WindowA, ClientMark.None);
            Assert.Null(Badge(mainA));
            Assert.Null(Badge(pipA));
            Assert.Equal(ClientMark.None, pipA.Mark);

            manager.SetClientMark(WindowA, ClientMark.NotResponding);
            manager.SetClientMark((IntPtr)4242, ClientMark.None);                    // a window with no thumbnail: nothing changes, nothing throws
            Assert.Equal(ClientMarks.Text(ClientMark.NotResponding), Badge(pipA));
        }
        finally { t.Service.Dispose(); }
    });

    [Fact]
    public void AClientAtCharacterSelect_MarksItsMainThumbnail_AndNoSecondThumbnail() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var manager = new ThumbnailManager(new WindowDiscoveryService(), t.Service);
        using var main = Thumb(WindowA, "");
        using var pip = Thumb(IntPtr.Zero, "");
        try
        {
            Field<ConcurrentDictionary<IntPtr, ThumbnailWindow>>(manager, "_thumbnails")[WindowA] = main;
            Field<ConcurrentDictionary<string, ThumbnailWindow>>(manager, "_secondaryThumbnails")[""] = pip;   // can't exist, but must not be reached by name ""
            manager.SetClientMark(WindowA, ClientMark.Disconnected);
            Assert.Equal(ClientMarks.Text(ClientMark.Disconnected), Badge(main));
            Assert.Null(Badge(pip));
        }
        finally { t.Service.Dispose(); }
    });

    [Fact]
    public void ASecondThumbnailMadeWhileTheClientIsMarked_ShowsTheMarkAtOnce() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var manager = new ThumbnailManager(new WindowDiscoveryService(), t.Service);
        using var main = Thumb(WindowA, A);
        try
        {
            Field<ConcurrentDictionary<IntPtr, ThumbnailWindow>>(manager, "_thumbnails")[WindowA] = main;
            manager.SetClientMark(WindowA, ClientMark.NotResponding);
            var secondary = new SecondaryThumbnailSettings { Enabled = 1, X = -20000, Y = -20000, Width = 160, Height = 120 };
            typeof(ThumbnailManager).GetMethod("CreateSecondaryThumbnail", BindingFlags.NonPublic | BindingFlags.Instance)!
                .Invoke(manager, new object[] { A, WindowA, secondary });
            var pip = Field<ConcurrentDictionary<string, ThumbnailWindow>>(manager, "_secondaryThumbnails")[A];
            try { Assert.Equal(ClientMarks.Text(ClientMark.NotResponding), Badge(pip)); }
            finally { pip.Cleanup(); pip.Close(); }
        }
        finally { t.Service.Dispose(); }
    });

    [Fact]
    public void TheMark_ReachesTheCropWindows_OfThatCharacter_ThroughTheManagersChange() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var manager = new ThumbnailManager(new WindowDiscoveryService(), t.Service);
        using var crops = new CropManager(new WindowDiscoveryService(), t.Service);
        crops.AttachThumbnailManager(manager);
        using var mainA = Thumb(WindowA, A);
        try
        {
            Field<ConcurrentDictionary<IntPtr, ThumbnailWindow>>(manager, "_thumbnails")[WindowA] = mainA;
            var cropA1 = Crop(h, A); var cropA2 = Crop(h, A); var cropB = Crop(h, B);
            var windows = Field<ConcurrentDictionary<string, Dictionary<string, CropWindow>>>(crops, "_windows");
            windows[A] = new Dictionary<string, CropWindow> { ["one"] = cropA1, ["two"] = cropA2 };
            windows[B] = new Dictionary<string, CropWindow> { ["one"] = cropB };

            manager.SetClientMark(WindowA, ClientMark.NotResponding);                // App's one call; the crops hear of it
            Assert.Equal(ClientMarks.Text(ClientMark.NotResponding), Badge(cropA1));
            Assert.Equal(ClientMarks.Text(ClientMark.NotResponding), Badge(cropA2));
            Assert.Null(Badge(cropB));

            manager.SetClientMark(WindowA, ClientMark.Disconnected);
            Assert.Equal(ClientMarks.Text(ClientMark.Disconnected), Badge(cropA1));
            manager.SetClientMark(WindowA, ClientMark.None);
            Assert.Null(Badge(cropA1));
            Assert.Equal(ClientMark.None, cropA2.Mark);
        }
        finally { t.Service.Dispose(); }
    });

    [Fact]
    public void ACropMadeWhileTheClientIsMarked_ShowsTheMarkOnceItsOverlayExists() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var manager = new ThumbnailManager(new WindowDiscoveryService(), t.Service);
        using var crops = new CropManager(new WindowDiscoveryService(), t.Service);
        crops.AttachThumbnailManager(manager);
        using var mainA = Thumb(WindowA, A);
        try
        {
            Field<ConcurrentDictionary<IntPtr, ThumbnailWindow>>(manager, "_thumbnails")[WindowA] = mainA;
            manager.SetClientMark(WindowA, ClientMark.Disconnected);
            t.Service.Settings.Crops[A] = new List<CropDefinition> { new() { Id = "one", PopupX = -20000, PopupY = -20000 } };
            typeof(CropManager).GetMethod("ReconcileCharacter", BindingFlags.NonPublic | BindingFlags.Instance)!
                .Invoke(crops, new object[] { A, IntPtr.Zero });
            var crop = Field<ConcurrentDictionary<string, Dictionary<string, CropWindow>>>(crops, "_windows")[A]["one"];
            Assert.Equal(ClientMark.Disconnected, crop.Mark);
            Assert.Equal(ClientMarks.Text(ClientMark.Disconnected), Badge(crop));    // the overlay was made after the mark was set
        }
        finally { t.Service.Dispose(); }
    });

    [Fact]
    public void ACropWindow_DrawsAMarkThatWasSetBeforeItsOverlayExisted() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var win = new CropWindow();
        win.Initialize(IntPtr.Zero, A, new CropDefinition { PopupX = -20000, PopupY = -20000 });
        win.SetClientMark(ClientMark.NotResponding);                    // before the window has loaded: no overlay yet
        Assert.Equal(ClientMark.NotResponding, win.Mark);
        h.Show(win);
        Assert.Equal(ClientMarks.Text(ClientMark.NotResponding), Badge(win));   // the overlay, once made, shows it
    });

    private static CropWindow Crop(SurfaceHarness h, string who)
    {
        var win = new CropWindow();
        win.Initialize(IntPtr.Zero, who, new CropDefinition { PopupX = -20000, PopupY = -20000 });
        return h.Show(win);
    }

    [Fact]
    public void TheManager_StillMarksItsMainThumbnailFirst_AndTellsTheOthersFromIt()
    {
        var manager = SourceText.Code("Services", "ThumbnailManager.cs");
        int at = manager.IndexOf("public void SetClientMark(IntPtr window, ClientMark mark)", StringComparison.Ordinal);
        Assert.True(at > 0);
        var body = manager[at..manager.IndexOf("\n    }", at, StringComparison.Ordinal)];
        Assert.Contains("if (_thumbnails.TryGetValue(window, out var thumb)) thumb.SetClientMark(mark);", body);
        Assert.Contains("_secondaryThumbnails.TryGetValue(who, out var pip)", body);
        Assert.Contains("ClientMarkChanged?.Invoke(who, mark);", body);
    }
}
