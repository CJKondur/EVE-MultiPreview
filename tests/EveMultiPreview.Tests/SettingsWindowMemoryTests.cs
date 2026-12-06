using System.Linq;
using System.Runtime.CompilerServices;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>A closed settings window is not kept in memory. Measured 2026-10-24: every window built with an action row
/// (ActionVM, bound by the card template without raising PropertyChanged) stayed alive after it was closed, held by WPF's
/// static property-descriptor table, and kept its whole page with it: 0.6 MB on average and up to 4 MB per open, so a long
/// session with the window opened now and then grew without end. A heap dump named the chain; the fix was one base class.
/// This opens and closes the real window on the pages that were worst and asks the garbage collector what is left, so the
/// next view model bound without change notification is caught here and not by a player.</summary>
public class SettingsWindowMemoryTests : IDisposable
{
    private readonly TestSettings _t = new();
    private readonly TempDir _eve = new();
    public void Dispose() { _t.Dispose(); _eve.Dispose(); }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private WeakReference OpenAndClose(string page)
    {
        using var h = new ShellHarness(_t.Service, ShellHarness.English());
        var weak = new WeakReference(h.Shell);
        h.Open(page, pumpMs: 40);
        return weak;
    }

    [Fact]
    public void ClosedSettingsWindows_AreNotKeptAlive() => Sta.Run(() =>
    {
        ShellHarness.ShowEverything(_t.Service.Settings, _eve.Path, _t.Service.ConfigDirectory);
        // Pages that held every closed window before the fix (they carry action rows), and one without.
        var pages = new[] { "thumbs.layout", "app.profiles", "tools.stats", "app.about", "home" };
        OpenAndClose("home");   // the first window of a process warms WPF's own statics: not counted
        var closed = new List<WeakReference>();
        for (int round = 0; round < 3; round++)
            foreach (var page in pages) closed.Add(OpenAndClose(page));
        // The last few windows may still be pinned for a moment by timers that have not fired yet (a busy machine, a whole
        // suite running beside this): they are not judged. Every older one must go; the test waits for it, up to about 8 s.
        var judged = closed.Take(closed.Count - 3).ToList();
        int alive = judged.Count;
        for (int round = 0; round < 25 && alive > 1; round++)
        {
            ShellHarness.Pump(300);
            WpfInternals.PurgeViewCache();   // WPF empties its view cache lazily: a closed window may wait in it until then
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            alive = judged.Count(w => w.IsAlive);
        }
        // A leak holds all of them (10 of 15 were still alive with the bug in): one straggler is not a leak.
        Assert.True(alive <= 1, $"{alive} of {judged.Count} older closed settings windows are still in memory after repeated full garbage collections. " +
            "Something a window builds is held by a static (an object bound in a template without INotifyPropertyChanged, a static event never unsubscribed).");
    });
}
