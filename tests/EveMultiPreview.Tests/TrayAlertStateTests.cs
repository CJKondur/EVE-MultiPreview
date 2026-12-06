using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using EveMultiPreview.Services;
using DrawBitmap = System.Drawing.Bitmap;
using DrawColor = System.Drawing.Color;
using DrawIcon = System.Drawing.Icon;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS P4: the tray icon turns red while a critical alert is unseen. The state is a pure function, the red
/// icon is the loaded one tinted at runtime (no new binary), and App picks the icon in one place. No NotifyIcon is
/// created here; App.xaml.cs can't run in a test, so its wiring is pinned by text.</summary>
public class TrayAlertStateTests
{
    private static readonly DateTime Noon = new(2026, 10, 11, 12, 0, 0, DateTimeKind.Utc);

    private static UnseenAlert Alert(string severity) => new(Noon, "Fixture Alpha", "attack", severity);

    // ── the state ────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void NothingUnseen_IsNormal_AndSuspendedIsSuspended()
    {
        Assert.Equal(TrayAlertKind.Normal, TrayAlertState.From(null, false));
        Assert.Equal(TrayAlertKind.Normal, TrayAlertState.From(Array.Empty<UnseenAlert>(), false));
        Assert.Equal(TrayAlertKind.Suspended, TrayAlertState.From(Array.Empty<UnseenAlert>(), true));
    }

    [Theory]
    [InlineData("critical")]
    [InlineData("CRITICAL")]
    public void ACriticalUnseenAlert_IsCriticalAlert_InAnyCase(string severity)
    {
        Assert.Equal(TrayAlertKind.CriticalAlert, TrayAlertState.From(new[] { Alert(severity) }, false));
    }

    [Theory]
    [InlineData("warning")]
    [InlineData("info")]
    [InlineData("")]
    [InlineData("nobody-knows")]
    public void ALesserUnseenAlert_StaysNormal(string severity)
    {
        Assert.Equal(TrayAlertKind.Normal, TrayAlertState.From(new[] { Alert(severity) }, false));
    }

    [Fact]
    public void OneCriticalAmongLesserOnes_Counts()
    {
        var unseen = new[] { Alert("info"), Alert("warning"), Alert("critical"), Alert("info") };
        Assert.Equal(TrayAlertKind.CriticalAlert, TrayAlertState.From(unseen, false));
    }

    [Fact]
    public void Suspend_WinsOverACriticalAlert()
    {
        Assert.Equal(TrayAlertKind.Suspended, TrayAlertState.From(new[] { Alert("critical") }, true));
    }

    // ── AlertAttention.Changed ───────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Changed_IsRaised_WhenAnAlertIsTakenAsUnseen_AndWhenItIsLookedAt()
    {
        var a = new AlertAttention(() => Noon);
        int changed = 0;
        a.Changed += () => changed++;

        a.Raised("Fixture Alpha", "attack", "critical", clientInFront: false);
        Assert.Equal(1, changed);
        Assert.True(a.Seen("Fixture Alpha"));
        Assert.Equal(2, changed);

        a.Raised("Fixture Alpha", "attack", "critical", clientInFront: false);
        Assert.True(a.Gone("Fixture Alpha"));
        Assert.Equal(4, changed);
    }

    [Fact]
    public void Changed_IsNotRaised_WhenNothingChanged()
    {
        var a = new AlertAttention(() => Noon);
        // Another character has an alert, so the table is not empty: the early return of an empty table must not be
        // what hides a raise for a character that has nothing.
        a.Raised("Fixture Charlie", "attack", "critical", clientInFront: false);
        int changed = 0;
        a.Changed += () => changed++;

        Assert.False(a.Raised("Fixture Alpha", "attack", "critical", clientInFront: true));   // seen as it arrives
        Assert.False(a.Raised("", "attack", "critical", clientInFront: false));               // no character
        Assert.False(a.Seen("Fixture Alpha"));                                                // nothing there
        Assert.False(a.Gone("Fixture Bravo Two"));
        Assert.Equal(0, changed);
        Assert.True(a.Has("Fixture Charlie"));                                                // the other one is untouched
    }

    /// <summary>At the cap a lesser alert is let go at once: what is unseen is the same, so nobody is told. One that
    /// keeps its place (and lets an older one go) is a change.</summary>
    [Fact]
    public void Changed_IsNotRaised_WhenTheNewAlertIsLetGoAtOnce_ButIsWhenItStays()
    {
        var a = new AlertAttention(() => Noon);
        for (int i = 0; i < AlertAttention.MaxPerCharacter; i++) a.Raised("Fixture Alpha", "attack", "critical", clientInFront: false);
        int changed = 0;
        a.Changed += () => changed++;

        Assert.True(a.Raised("Fixture Alpha", "gate", "info", clientInFront: false));    // still "taken as unseen" for the caller
        Assert.Equal(0, changed);                                                         // but nothing on show changed
        Assert.Equal(AlertAttention.MaxPerCharacter, a.For("Fixture Alpha")!.Value.Count);
        Assert.DoesNotContain(a.Unseen(), u => u.Severity == "info");

        a.Raised("Fixture Alpha", "attack", "critical", clientInFront: false);            // as severe: the oldest goes, this stays
        Assert.Equal(1, changed);
    }

    /// <summary>The followers run outside the lock: one that asks the table from another thread and waits for the answer
    /// must not deadlock it.</summary>
    [Fact]
    public void AFollowerThatAsksTheTableFromAnotherThread_DoesNotDeadlock()
    {
        var a = new AlertAttention(() => Noon);
        bool? answered = null;
        a.Changed += () =>
        {
            bool has = false;
            var task = System.Threading.Tasks.Task.Run(() => has = a.Has("Fixture Alpha"));
            if (((IAsyncResult)task).AsyncWaitHandle.WaitOne(TimeSpan.FromSeconds(2))) answered = has;
        };

        a.Raised("Fixture Alpha", "attack", "critical", clientInFront: false);
        Assert.True(answered, "the follower's question was not answered: Changed is raised inside the lock");

        answered = null;
        a.Seen("Fixture Alpha");
        Assert.False(answered);
    }

    [Fact]
    public void AFollowerThatThrows_NeverBreaksAnAlert_AndTheOthersStillRun()
    {
        var a = new AlertAttention(() => Noon);
        int after = 0, looked = 0;
        a.Looked += _ => looked++;
        a.Changed += () => throw new InvalidOperationException("a follower that fails");
        a.Changed += () => after++;

        Assert.True(a.Raised("Fixture Alpha", "attack", "critical", clientInFront: false));
        Assert.True(a.Has("Fixture Alpha"));                // the alert was kept
        Assert.Equal(1, after);

        Assert.True(a.Seen("Fixture Alpha"));
        Assert.False(a.Has("Fixture Alpha"));
        Assert.Equal(2, after);
        Assert.Equal(1, looked);                            // the Looked followers were reached too
    }

    // ── the tint ─────────────────────────────────────────────────────────────────────────────────────────────────

    private static DrawBitmap Sample()
    {
        var bmp = new DrawBitmap(4, 1, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        bmp.SetPixel(0, 0, DrawColor.FromArgb(255, 20, 200, 40));    // green
        bmp.SetPixel(1, 0, DrawColor.FromArgb(128, 30, 40, 250));    // half-transparent blue
        bmp.SetPixel(2, 0, DrawColor.FromArgb(255, 255, 255, 255));  // white
        bmp.SetPixel(3, 0, DrawColor.FromArgb(0, 10, 200, 10));      // fully transparent
        return bmp;
    }

    [Fact]
    public void TheTint_MakesRedDominate_AndKeepsEveryAlpha()
    {
        using var source = Sample();
        using var tinted = TrayIcons.Tint(source);

        Assert.Equal(source.Size, tinted.Size);
        for (int x = 0; x < 3; x++)
        {
            var c = tinted.GetPixel(x, 0);
            Assert.True(c.R > c.G + 40 && c.R > c.B + 40, $"pixel {x}: red must dominate, got {c}");
            Assert.Equal(source.GetPixel(x, 0).A, c.A);
        }
        Assert.Equal(0, tinted.GetPixel(3, 0).A);     // what was see-through stays see-through
    }

    [Fact]
    public void TheTint_KeepsTheShading_ABrighterPixelIsABrighterRed()
    {
        using var source = new DrawBitmap(2, 1, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        source.SetPixel(0, 0, DrawColor.FromArgb(255, 20, 20, 20));
        source.SetPixel(1, 0, DrawColor.FromArgb(255, 220, 220, 220));
        using var tinted = TrayIcons.Tint(source);
        Assert.True(tinted.GetPixel(1, 0).R > tinted.GetPixel(0, 0).R);
    }

    [Fact]
    public void TheTint_LeavesItsSourceAlone()
    {
        using var source = Sample();
        var before = source.GetPixel(0, 0);
        using var tinted = TrayIcons.Tint(source);
        Assert.Equal(before, source.GetPixel(0, 0));
        Assert.NotSame(source, tinted);
    }

    // ── the icon set ─────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>A real .ico stream of a 16 px green square, as the manifest would hand over.</summary>
    private static byte[] IconBytes(DrawColor colour)
    {
        using var bmp = new DrawBitmap(16, 16, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        for (int x = 0; x < 16; x++) for (int y = 0; y < 16; y++) bmp.SetPixel(x, y, colour);
        var handle = bmp.GetHicon();
        try
        {
            using var icon = DrawIcon.FromHandle(handle);
            using var ms = new MemoryStream();
            icon.Save(ms);
            return ms.ToArray();
        }
        finally { TrayIcons.DestroyHandle(handle); }
    }

    private static Func<string, Stream?> Resources(Dictionary<string, byte[]> files, List<string>? asked = null) =>
        name =>
        {
            asked?.Add(name);
            return files.TryGetValue(name, out var bytes) ? new MemoryStream(bytes) : null;
        };

    [Fact]
    public void TheIconSet_GivesTheLoadedIcons_AndAnotherInstanceOfTheRedOneNeverTwice()
    {
        var files = new Dictionary<string, byte[]>
        {
            [TrayIcons.NormalResource] = IconBytes(DrawColor.FromArgb(255, 30, 160, 60)),
            [TrayIcons.SuspendResource] = IconBytes(DrawColor.FromArgb(255, 120, 120, 120)),
        };
        using var set = new TrayIcons(Resources(files));

        var normal = set.For(TrayAlertKind.Normal);
        var suspended = set.For(TrayAlertKind.Suspended);
        var red = set.For(TrayAlertKind.CriticalAlert);

        Assert.Same(normal, set.For(TrayAlertKind.Normal));          // cached: a toggle allocates nothing
        Assert.Same(suspended, set.For(TrayAlertKind.Suspended));
        Assert.Same(red, set.For(TrayAlertKind.CriticalAlert));
        Assert.NotSame(normal, red);
        Assert.NotSame(normal, suspended);

        using var bmp = red.ToBitmap();
        var c = bmp.GetPixel(bmp.Width / 2, bmp.Height / 2);
        Assert.True(c.R > c.G + 40 && c.R > c.B + 40, $"the red icon must be red, got {c}");
        using var plain = normal.ToBitmap();
        var p = plain.GetPixel(plain.Width / 2, plain.Height / 2);
        Assert.True(p.G > p.R, $"the normal icon is not touched, got {p}");
    }

    [Fact]
    public void AMissingResource_FallsBack_AndNothingThrows()
    {
        using var set = new TrayIcons(Resources(new Dictionary<string, byte[]>()));
        Assert.NotNull(set.For(TrayAlertKind.Normal));
        Assert.NotNull(set.For(TrayAlertKind.Suspended));
        Assert.NotNull(set.For(TrayAlertKind.CriticalAlert));
    }

    /// <summary>Plan 23 fix wave C (C-5): the stock icon is shared by the whole process, and an icon the suspended slot only
    /// borrows from the normal slot is the normal one's to dispose: Dispose lets go of each real icon once and of nothing else.</summary>
    [Fact]
    public void Dispose_NeverDisposesAStockIcon_OrAnAliasOfAnotherIcon()
    {
        var released = new List<DrawIcon>();
        var green = IconBytes(DrawColor.FromArgb(255, 30, 160, 60));
        var grey = IconBytes(DrawColor.FromArgb(255, 120, 120, 120));

        // Both resources missing: the normal icon is the stock one and the suspended icon is the same object.
        var none = new TrayIcons(Resources(new Dictionary<string, byte[]>()), release: released.Add);
        var stock = none.For(TrayAlertKind.Normal);
        Assert.Same(stock, none.For(TrayAlertKind.Suspended));
        none.Dispose();
        Assert.Empty(released);

        // Only the normal resource: the suspended slot is an alias of it. It is released once, not twice.
        var aliased = new TrayIcons(Resources(new Dictionary<string, byte[]> { [TrayIcons.NormalResource] = green }), release: released.Add);
        var normal = aliased.For(TrayAlertKind.Normal);
        Assert.Same(normal, aliased.For(TrayAlertKind.Suspended));
        aliased.Dispose();
        Assert.Same(normal, Assert.Single(released));

        // Both resources: two icons, each released once.
        released.Clear();
        var both = new TrayIcons(Resources(new Dictionary<string, byte[]> { [TrayIcons.NormalResource] = green, [TrayIcons.SuspendResource] = grey }), release: released.Add);
        var n = both.For(TrayAlertKind.Normal);
        var s = both.For(TrayAlertKind.Suspended);
        both.Dispose();
        both.Dispose();
        Assert.Equal(2, released.Count);
        Assert.Contains(n, released);
        Assert.Contains(s, released);
    }

    [Fact]
    public void TheRedIcon_IsMadeOnlyWhenNeeded_AndItsHandleIsDestroyedOnce_OnDispose()
    {
        var destroyed = new List<IntPtr>();
        var asked = new List<string>();
        var files = new Dictionary<string, byte[]> { [TrayIcons.NormalResource] = IconBytes(DrawColor.FromArgb(255, 30, 160, 60)) };
        var set = new TrayIcons(Resources(files, asked), destroyed.Add);

        set.For(TrayAlertKind.Normal);
        Assert.Empty(destroyed);
        Assert.DoesNotContain(TrayIcons.SuspendResource, asked);     // not loaded until asked for

        var red = set.For(TrayAlertKind.CriticalAlert);
        var handle = red.Handle;
        Assert.Empty(destroyed);                                     // alive while it is in use

        set.Dispose();
        set.Dispose();                                               // twice is harmless
        Assert.Equal(new[] { handle }, destroyed);                   // exactly the red icon's handle, once
        Assert.NotEqual(IntPtr.Zero, handle);
        TrayIcons.DestroyHandle(handle);                             // the fake destroy kept it; do not leak it from the test
    }

    // ── App wiring (App.xaml.cs can't run in a test) ─────────────────────────────────────────────────────────────

    [Fact]
    public void App_SetsTheTrayIconInOnePlace_AndStartupSuspendAndChangedAllUseIt()
    {
        var app = SourceText.Code("App.xaml.cs");

        // one assignment of the NotifyIcon's Icon in the whole file, inside ApplyTrayIcon
        Assert.Single(Regex.Matches(app, @"_trayIcon\.Icon\s*="));
        int apply = app.IndexOf("private void ApplyTrayIcon(", StringComparison.Ordinal);
        Assert.True(apply > 0, "ApplyTrayIcon not found");
        var body = app[apply..app.IndexOf("\n    }", apply, StringComparison.Ordinal)];
        Assert.Contains("_trayIcon.Icon = ", body);
        Assert.Contains("TrayAlertState.From(", body);
        Assert.Contains("Dispatcher.CheckAccess()", body);                        // marshalled to the UI thread
        Assert.Contains("Dispatcher.BeginInvoke(", body);

        // the NotifyIcon initialiser sets no icon of its own, and the old per-toggle load is gone
        int create = app.IndexOf("_trayIcon = new NotifyIcon", StringComparison.Ordinal);
        var initialiser = app[create..app.IndexOf("};", create, StringComparison.Ordinal)];
        Assert.DoesNotMatch(@"\bIcon\s*=", initialiser);
        Assert.DoesNotContain("new System.Drawing.Icon(", app);
        Assert.DoesNotContain("Icon-Suspend.ico", app);                           // named only in TrayIcons now

        // the three callers
        var setup = app[app.IndexOf("private void SetupTrayIcon()", StringComparison.Ordinal)..];
        setup = setup[..setup.IndexOf("\n    }", StringComparison.Ordinal)];
        Assert.Contains("ApplyTrayIcon();", setup);
        Assert.Contains("Attention.Changed += ApplyTrayIcon;", setup);
        // the follower is on before the first choice: an alert raised in between would otherwise be missed
        Assert.True(setup.IndexOf("Attention.Changed += ApplyTrayIcon;", StringComparison.Ordinal) < setup.IndexOf("ApplyTrayIcon();", StringComparison.Ordinal),
            "Attention.Changed is subscribed after the first ApplyTrayIcon()");

        int toggled = app.IndexOf("_hotkeyService.SuspendToggled += () =>", StringComparison.Ordinal);
        var suspend = app[toggled..app.IndexOf("_thumbnailManager?.ShowSuspendTooltip(", toggled, StringComparison.Ordinal)];
        Assert.Contains("ApplyTrayIcon();", suspend);
        Assert.Contains("TrayMenu.TooltipText(", suspend);                       // the tooltip is still told here
    }

    [Fact]
    public void App_LetsGoOfTheIconSet_WhenItExits_AndTheTooltipKeepsItsThreeCallSites()
    {
        var app = SourceText.Code("App.xaml.cs");
        Assert.Contains("_trayIcons?.Dispose();", app);
        Assert.Equal(3, app.Split("TrayMenu.TooltipText(").Length - 1);
    }
}
