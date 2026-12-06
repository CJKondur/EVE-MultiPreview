using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using EveMultiPreview.Views;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #13: the thumbnail of a client that raises an alert grows for a few seconds and goes back by
/// itself. The decision has a clock that is handed in; the window is a real ThumbnailWindow without a handle (nothing
/// is shown) on a monitor the test makes up.</summary>
public class AlertEnlargeTests
{
    private const string A = "Fixture Alpha", B = "Fixture Bravo Two", D = "Fixture Delta";
    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly DateTime Noon = new(2026, 10, 11, 12, 0, 0, DateTimeKind.Utc);
    private static readonly Rectangle Monitor = new(0, 0, 1920, 1040);

    private static AppSettings On(int from = 0, int percent = 200, int seconds = 5) =>
        new() { EnlargeOnAlert = true, EnlargeOnAlertFrom = from, EnlargeOnAlertPercent = percent, EnlargeOnAlertSeconds = seconds };

    private static AlertNotice Notice(double at, string who, string severity = "critical", bool inFront = false) =>
        new(Noon.AddSeconds(at), who, "attack", severity, inFront);

    private static List<string> Tick(AlertEnlarge enlarge, double at, AppSettings s, string? inFront = null, params string[] gone) =>
        enlarge.Tick(Noon.AddSeconds(at), s, who => who == inFront, who => !gone.Contains(who))
            .Select(c => c.Character + " " + c.Scale.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)).ToList();

    /// <summary>A tick while a thumbnail's right-click menu is open: growth is held.</summary>
    private static List<string> TickUnderAMenu(AlertEnlarge enlarge, double at, AppSettings s) =>
        enlarge.Tick(Noon.AddSeconds(at), s, _ => false, _ => true, holdGrowth: true)
            .Select(c => c.Character + " " + c.Scale.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)).OrderBy(x => x).ToList();

    // ── the decision ─────────────────────────────────────────────────────────

    [Fact]
    public void AnAlert_EnlargesItsThumbnail_UntilItsTimeIsOver()
    {
        var s = On();
        var enlarge = new AlertEnlarge();
        Assert.True(enlarge.IsOn(s));
        Assert.False(enlarge.Any);
        Assert.Empty(Tick(enlarge, 0, s));                               // nothing to do: nothing is asked

        enlarge.Raised(Notice(0, A), s);
        Assert.True(enlarge.Any);
        Assert.Equal(new[] { A + " 2.0" }, Tick(enlarge, 0.05, s));      // told once
        Assert.Empty(Tick(enlarge, 0.1, s));
        Assert.Empty(Tick(enlarge, 4.95, s));
        Assert.Equal(new[] { A + " 1.0" }, Tick(enlarge, 5, s));         // five seconds from the alert: back
        Assert.False(enlarge.Any);
        Assert.Empty(Tick(enlarge, 5.05, s));
    }

    [Fact]
    public void ANewerAlert_KeepsItEnlargedLonger_AndSaysNothingNew()
    {
        var s = On();
        var enlarge = new AlertEnlarge();
        enlarge.Raised(Notice(0, A), s);
        Assert.Single(Tick(enlarge, 0.05, s));
        enlarge.Raised(Notice(3, A.ToUpperInvariant()), s);             // the same character, whatever its case
        Assert.Empty(Tick(enlarge, 3.05, s));                            // still enlarged: no second "grow"
        Assert.Empty(Tick(enlarge, 7.95, s));
        Assert.Equal(new[] { A + " 1.0" }, Tick(enlarge, 8, s));

        // Only longer, never shorter (T6-m15): an alert that would end before the end that is held changes nothing.
        // Here the seconds were set from sixty to five while the thumbnail was enlarged.
        var minute = On(seconds: 60);
        enlarge.Raised(Notice(10, B), minute);                           // until 70
        Assert.Single(Tick(enlarge, 10.05, minute));
        enlarge.Raised(Notice(13, B), s);                                // would end at 18
        Assert.Empty(Tick(enlarge, 18, s));
        Assert.Empty(Tick(enlarge, 69.95, s));
        Assert.Equal(new[] { B + " 1.0" }, Tick(enlarge, 70, s));
    }

    [Fact]
    public void WhenItsClientComesToTheFront_ItGoesBackAtOnce()
    {
        var s = On();
        var enlarge = new AlertEnlarge();
        enlarge.Raised(Notice(0, A), s);
        enlarge.Raised(Notice(0, B), s);
        Assert.Equal(2, Tick(enlarge, 0.05, s).Count);
        Assert.Equal(new[] { A + " 1.0" }, Tick(enlarge, 1, s, inFront: A));
        Assert.Empty(Tick(enlarge, 1.05, s));                            // and it does not grow again when the player switches away
        Assert.Equal(new[] { B + " 1.0" }, Tick(enlarge, 5, s));
    }

    /// <summary>Review Focus 1 and 3: not for an alert the player sees anyway or did not choose.</summary>
    [Fact]
    public void NotForTheClientInFront_NotBelowTheChosenSeverity_NotWhileSwitchedOff()
    {
        var enlarge = new AlertEnlarge();
        enlarge.Raised(Notice(0, A, inFront: true), On());
        enlarge.Raised(Notice(0, A, "warning"), On(from: 0));
        enlarge.Raised(Notice(0, A), new AppSettings());
        enlarge.Raised(Notice(0, ""), On());
        Assert.False(enlarge.Any);
        Assert.False(enlarge.IsOn(new AppSettings()));
        enlarge.Raised(Notice(0, A, "warning"), On(from: 1));
        Assert.True(enlarge.Any);
    }

    /// <summary>Review Focus 3, and the Critical finding of the review (T6-C1). A thumbnail that was never told to
    /// grow because its client came to the front first is not told to shrink. And a character whose name no
    /// thumbnail carries any more is forgotten without a word, because there is no window to say it to. But "no
    /// thumbnail by that name" is not "no window left": a character that LOGS OFF keeps its client's window, which
    /// only changes its name (ThumbnailManager.OnWindowTitleChanged). That window was enlarged, and after the
    /// forgetting nobody would ever tell it to go back: it stayed enlarged for ever, and passed enlarged to the next
    /// character that logged in on it. So the manager looks at every thumbnail again at each focus sweep
    /// (ThumbnailManager.PutBackUnheld): one that is enlarged, or was asked to be, for a character AlertEnlarge does
    /// not hold is put back.</summary>
    [Fact]
    public void ACharacterThatLeavesItsWindow_IsForgotten_ItsWindowGoesBack_AndOneThatNeverGrewIsNotToldToShrink() => Sta.Run(() =>
    {
        var s = On();
        var enlarge = new AlertEnlarge();
        enlarge.Raised(Notice(0, A), s);
        Assert.Empty(Tick(enlarge, 0.05, s, inFront: A));                // in front before the first tick: never grew
        Assert.False(enlarge.Any);

        enlarge.Raised(Notice(1, A), s);
        Assert.True(enlarge.Holds(A.ToUpperInvariant()));                // held from the alert on, whatever the name's case
        Assert.False(enlarge.Holds(B));
        Assert.False(enlarge.Holds(""));
        Assert.False(enlarge.Holds(null));
        Assert.Single(Tick(enlarge, 1.05, s));
        Assert.Empty(Tick(enlarge, 2, s, null, A));                      // no thumbnail carries the name: forgotten, nothing told
        Assert.False(enlarge.Any);
        Assert.False(enlarge.Holds(A));

        // The same with the window that is really there. One alert, 200 % for five seconds.
        using var desk = new Desk();
        var thumb = desk.Add(A);
        desk.Alert(10, A);
        desk.Tick(10.05);
        Assert.True(thumb.IsAlertEnlarged);
        Assert.Equal(new Rectangle(400, 240, 400, 240), Real(thumb));

        thumb.UpdateCharacterName("");                                   // +2 s: logged off. The same window, at character select
        desk.Tick(12.05);                                                // nobody is called Fixture Alpha: forgotten …
        Assert.False(desk.Enlarge.Any);
        desk.Sweep();                                                    // … and the next focus sweep puts the window back
        Assert.False(thumb.IsAlertEnlarged);
        Assert.False(thumb.IsAlertEnlargementAsked);
        Assert.Equal(new Rectangle(500, 300, 200, 120), Real(thumb));    // exactly where it was

        thumb.UpdateCharacterName(B);                                    // an hour later another character logs in on that window,
        thumb.MoveTo(900, 100);                                          // and the manager gives it that character's saved place
        thumb.Resize(280, 180);
        desk.Tick(3700);
        desk.Sweep();
        Assert.False(thumb.IsAlertEnlarged);
        Assert.Equal(new Rectangle(900, 100, 280, 180), Real(thumb));    // at its own size, not at the last character's enlarged one
        Assert.Equal(Real(thumb), Seen(thumb));
        Assert.Empty(desk.Reported);
    });

    /// <summary>The watchdog touches nothing that is as it should be: a thumbnail whose character is held stays
    /// enlarged through any number of sweeps (also when the alert named the character in another case), and one that
    /// is not enlarged is left alone. What it takes back is also a growth that was only asked for: a thumbnail that
    /// was told to grow while the pointer rested on it, and whose character then left, must not grow under the next
    /// character when the pointer leaves.</summary>
    [Fact]
    public void TheWatchdog_LeavesAHeldThumbnailAlone_AndTakesBackAGrowthThatWasOnlyAskedFor() => Sta.Run(() =>
    {
        using var desk = new Desk();
        var held = desk.Add(A, 100, 300);
        var idle = desk.Add(B, 600, 300);
        desk.Alert(0, A.ToUpperInvariant());
        desk.Tick(0.05);
        Assert.True(held.IsAlertEnlarged);
        for (int sweep = 0; sweep < 3; sweep++) desk.Sweep();
        Assert.True(held.IsAlertEnlarged);                               // held: the tick tells it to go back, not the watchdog
        Assert.False(idle.IsAlertEnlarged);
        Assert.Equal(new Rectangle(600, 300, 200, 120), Real(idle));
        desk.Tick(5);
        Assert.False(held.IsAlertEnlarged);

        var asked = desk.Add(D, 1100, 300);
        asked.PointerOn();
        desk.Alert(10, D);
        desk.Tick(10.05);                                                // told; the pointer is on it, so it waits
        Assert.True(asked.IsAlertEnlargementAsked);
        Assert.False(asked.IsAlertEnlarged);
        desk.Sweep();
        Assert.True(asked.IsAlertEnlargementAsked);                      // held: still waiting

        asked.UpdateCharacterName("");                                   // its character logs off
        desk.Tick(11);
        desk.Sweep();
        Assert.False(asked.IsAlertEnlargementAsked);
        asked.PointerOff();                                              // the pointer leaves: nothing grows now
        Assert.False(asked.IsAlertEnlarged);
        Assert.Equal(new Rectangle(1100, 300, 200, 120), Real(asked));
        Assert.Empty(desk.Reported);
    });

    /// <summary>The manager's tick, run (T6-I4: it was only read before, and no test executed it). It tells the
    /// thumbnails what AlertEnlarge answers, it asks which client is in front with the two lookups it is handed,
    /// and a character that has no thumbnail is forgotten at the first look.</summary>
    [Fact]
    public void TheManagersTick_TellsTheThumbnails_AsksWhichClientIsInFront_AndForgetsACharacterWithoutAThumbnail() => Sta.Run(() =>
    {
        using var desk = new Desk();
        var a = desk.Add(A, 100, 300);
        var b = desk.Add(B, 600, 300);

        desk.Tick(0);                                                    // nothing is held: nothing happens
        desk.InFront = A;
        desk.Alert(0, A);                                                // an alert on the client in front is not for this way
        Assert.False(desk.Enlarge.Any);
        desk.InFront = null;

        desk.Alert(1, A.ToLowerInvariant());                             // the alert names it in another case than its window does
        desk.Alert(1, B);
        desk.Tick(1.05);
        Assert.True(a.IsAlertEnlarged);
        Assert.True(b.IsAlertEnlarged);
        Assert.Equal(AlertEnlarge.Place(new Rectangle(100, 300, 200, 120), 2.0, Monitor), Real(a));

        desk.InFront = B;                                                // the player switches to Bravo's client
        desk.Tick(2);
        Assert.False(b.IsAlertEnlarged);                                 // back at once
        Assert.True(a.IsAlertEnlarged);
        desk.InFront = null;
        desk.Tick(2.05);
        Assert.False(b.IsAlertEnlarged);                                 // and not again when the player leaves it

        desk.Alert(3, D);                                                // a character whose client is not running
        Assert.True(desk.Enlarge.Holds(D));
        desk.Tick(3.05);
        Assert.False(desk.Enlarge.Holds(D));
        Assert.True(desk.Enlarge.Holds(A));

        desk.Tick(5.95);
        Assert.True(a.IsAlertEnlarged);
        desk.Tick(6);                                                    // five seconds from Alpha's alert
        Assert.False(a.IsAlertEnlarged);
        Assert.Equal(new Rectangle(100, 300, 200, 120), Real(a));
        Assert.False(desk.Enlarge.Any);
        Assert.Empty(desk.Reported);
    });

    /// <summary>T6-m1: one thumbnail that throws when it is told to go back must not cost the others their going
    /// back. Whichever of three is the one that throws, the other two go back; the failure is reported once, by the
    /// type of what was thrown and never by its message; the window that could not be moved still counts as
    /// enlarged and still answers with its own place (so nothing of the enlargement can be saved); and the watchdog
    /// puts it back once Windows lets it.</summary>
    [Theory]
    [InlineData(A)]
    [InlineData(B)]
    [InlineData(D)]
    public void OneThumbnailThatThrows_CostsTheOthersNothing_IsReportedByItsTypeAlone_AndIsPutBackLater(string thrower) => Sta.Run(() =>
    {
        using var desk = new Desk();
        desk.Add(A, 100, 300);
        desk.Add(B, 600, 300);
        desk.Add(D, 1100, 300);
        foreach (var t in desk.Thumbs) desk.Alert(0, t.CharacterName);
        desk.Tick(0.05);
        Assert.All(desk.Thumbs, t => Assert.True(t.IsAlertEnlarged));

        var bad = desk.Of(thrower)!;
        var own = Seen(bad);
        bad.Refuses = true;
        desk.Tick(5);                                                    // the time of all three is over
        foreach (var t in desk.Thumbs.Where(t => t != bad))
        {
            Assert.False(t.IsAlertEnlarged, t.CharacterName + " did not go back");
            Assert.Equal(Seen(t), Real(t));
        }
        var report = Assert.Single(desk.Reported);
        Assert.Contains(nameof(NotSupportedException), report.Message);
        Assert.DoesNotContain("Fixture", report.ToString());
        Assert.False(desk.Enlarge.Any);                                  // the tick is done with all three

        Assert.True(bad.IsAlertEnlarged);                                // it still stands enlarged, and says so …
        Assert.Equal(own, Seen(bad));                                    // … and what the manager reads is still its own place
        desk.Sweep();                                                    // still refused: asked again, reported again, nothing lost
        Assert.True(bad.IsAlertEnlarged);
        Assert.Equal(2, desk.Reported.Count);
        bad.Refuses = false;
        desk.Sweep();
        Assert.False(bad.IsAlertEnlarged);
        Assert.Equal(own, Real(bad));
        Assert.Equal(2, desk.Reported.Count);

        bad.Refuses = true;                                              // and a growth that Windows refuses leaves it as it is
        desk.Alert(20, thrower);
        desk.Tick(20.05);
        Assert.False(bad.IsAlertEnlarged);                               // not enlarged, and it does not count as enlarged
        Assert.Equal(own, Real(bad));
        Assert.Equal(own, Seen(bad));
        Assert.Equal(3, desk.Reported.Count);
        Assert.DoesNotContain("Fixture", desk.Reported[2].ToString());
    });

    /// <summary>T6-m2: a window that is closing is asked back first. Closing ends a drag, and the end of a drag asks
    /// "enlarge now?": a thumbnail that had been told to grow during the drag grew on its way out. An enlarged
    /// one goes back to its own place before it goes.</summary>
    [Fact]
    public void AWindowThatCloses_IsAskedBackFirst_AndDoesNotGrowOnItsWayOut() => Sta.Run(() =>
    {
        var enlarged = Watched();
        enlarged.SetAlertScale(2.0);
        Assert.True(enlarged.IsAlertEnlarged);
        enlarged.Cleanup();
        Assert.False(enlarged.IsAlertEnlarged);
        Assert.False(enlarged.IsAlertEnlargementAsked);
        Assert.Equal(new Rectangle(500, 300, 200, 120), Real(enlarged));
        enlarged.Dispose();

        var dragged = Watched();
        Dragging(dragged, true);
        dragged.SetAlertScale(2.0);                                      // told during a drag: it waits for the drag's end
        Assert.False(dragged.IsAlertEnlarged);
        dragged.Cleanup();                                               // its client closed before the drag ended
        Assert.False(dragged.IsAlertEnlarged);
        Assert.Equal(new Rectangle(500, 300, 200, 120), Real(dragged));
        dragged.Dispose();
    });

    /// <summary>T6-m3: "Mute alerts" in a thumbnail's menu makes that client quiet now. The border stopped flashing
    /// at once, but the thumbnail stayed enlarged until its seconds were over (up to a minute). The manager and the
    /// thumbnail are built here and never shown, as in PipMenuTests.
    /// <para>RD-m2: the mute put the window back but the character stayed held and "told": after an unmute every
    /// alert within the seconds of the one before only made that enlargement longer, and enlarged nothing (with 60
    /// seconds chosen: for a whole fight). Now the mute forgets the character, and the next alert enlarges anew.</para></summary>
    /// <summary>FY-n3: a snooze of an event for a character, from a toast's menu or a notification's button, puts
    /// that character's thumbnail back at once and forgets its enlargement, as a mute does: the next alert of it
    /// enlarges it anew. Another character's thumbnail stays enlarged. App snoozes through one place for both ways
    /// (App_SnoozesThroughOnePlace_ThatPutsTheThumbnailBack).</summary>
    [Fact]
    public void SnoozingAnEventForACharacter_PutsItsThumbnailBackAtOnce_AndTheNextAlertEnlargesItAgain() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var manager = new ThumbnailManager(new WindowDiscoveryService(), t.Service);
        var thumb = Watched();
        var other = Watched(B, 900, 300);
        var s = On();
        var reported = new List<Exception>();
        void Tick(double at) => ThumbnailManager.TellEnlarged(manager.Enlarge, Noon.AddSeconds(at), s, manager.GetHwndForCharacter, () => (IntPtr)999,
            manager.GetThumbnailForCharacter, ThumbnailWindow.MenuOpen, reported.Add);
        try
        {
            var thumbnails = (ConcurrentDictionary<IntPtr, ThumbnailWindow>)typeof(ThumbnailManager).GetField("_thumbnails", Hidden)!.GetValue(manager)!;
            thumbnails[(IntPtr)1001] = thumb;
            thumbnails[(IntPtr)1002] = other;
            manager.Enlarge.Raised(Notice(0, A), s);
            manager.Enlarge.Raised(Notice(0, B), s);
            Tick(0.05);
            Assert.True(thumb.IsAlertEnlarged);
            Assert.True(other.IsAlertEnlarged);

            manager.PutBackForASnooze(A.ToUpperInvariant());              // snoozed (the name in another case)
            Assert.False(thumb.IsAlertEnlarged);
            Assert.False(thumb.IsAlertEnlargementAsked);
            Assert.Equal(new Rectangle(500, 300, 200, 120), Real(thumb));
            Assert.False(manager.Enlarge.Holds(A));                      // forgotten
            Assert.True(other.IsAlertEnlarged);                          // Bravo's stays
            Assert.True(manager.Enlarge.Holds(B));

            manager.Enlarge.Raised(Notice(2, A), s);                     // another event of Alpha's, within the first one's seconds
            Tick(2.05);
            Assert.True(thumb.IsAlertEnlarged);                          // enlarges it anew
            manager.PutBackForASnooze("");                               // nobody: nothing
            Assert.True(thumb.IsAlertEnlarged);
            Assert.Empty(reported);
        }
        finally
        {
            foreach (var w in new[] { thumb, other }) { w.Cleanup(); w.Dispose(); }
            t.Service.Dispose();
        }
    });

    /// <summary>FY-n3, read: both ways a player snoozes from (a toast's menu, a notification's button) go through one
    /// place of App, which snoozes and then puts the thumbnail back.</summary>
    [Fact]
    public void App_SnoozesThroughOnePlace_ThatPutsTheThumbnailBack()
    {
        var app = SourceText.Code("App.xaml.cs");
        Assert.Contains("\n    private void SnoozeEvent(string character, string alertType, TimeSpan? length)\n    {\n" +
            "        _snoozes.Snooze(character, alertType, length);\n        _thumbnailManager?.PutBackForASnooze(character);\n" +
            "        _notificationsWay?.Snoozed(character, alertType);\n    }\n", app);
        Assert.Equal(1, app.Split("_snoozes.Snooze(").Length - 1);       // nowhere else
        Assert.Contains("\n                SnoozeEvent(charName, alertType, length);\n", app);
        Assert.Contains("\n                (who, type, length) => SnoozeEvent(who, type, length), _thumbnailManager.ShowTooltipFeedback,\n", app);
    }

    [Fact]
    public void MutingACharacterFromTheMenu_PutsItsThumbnailBackAtOnce_AndAfterAnUnmuteTheNextAlertEnlargesItAgain() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var manager = new ThumbnailManager(new WindowDiscoveryService(), t.Service);
        var thumb = Watched();
        var s = On();
        var reported = new List<Exception>();
        void Tick(double at) => ThumbnailManager.TellEnlarged(manager.Enlarge, Noon.AddSeconds(at), s, manager.GetHwndForCharacter, () => (IntPtr)999,
            manager.GetThumbnailForCharacter, ThumbnailWindow.MenuOpen, reported.Add);
        try
        {
            var thumbnails = (ConcurrentDictionary<IntPtr, ThumbnailWindow>)typeof(ThumbnailManager).GetField("_thumbnails", Hidden)!.GetValue(manager)!;
            thumbnails[(IntPtr)1001] = thumb;
            typeof(ThumbnailManager).GetMethod("WireMenu", Hidden)!.Invoke(manager, new object[] { thumb });
            var menu = (Delegate)typeof(ThumbnailWindow).GetField("AlertMuteRequested", Hidden)!.GetValue(thumb)!;

            manager.Enlarge.Raised(Notice(0, A), s);                     // an alert: enlarged for five seconds
            Tick(0.05);
            Assert.True(thumb.IsAlertEnlarged);
            menu.DynamicInvoke(thumb, 0);                                // Unmute: nothing was muted, nothing changes
            Assert.True(thumb.IsAlertEnlarged);
            Assert.True(manager.Enlarge.Holds(A));
            menu.DynamicInvoke(thumb, 10);                               // Mute alerts > For 10 minutes
            Assert.True(manager.IsCharacterAlertMuted(A));
            Assert.False(thumb.IsAlertEnlarged);
            Assert.False(thumb.IsAlertEnlargementAsked);
            Assert.Equal(new Rectangle(500, 300, 200, 120), Real(thumb));
            Assert.False(manager.Enlarge.Holds(A));                      // and nothing is held for it any more

            menu.DynamicInvoke(thumb, 0);                                // Unmute, two seconds later
            Assert.False(manager.IsCharacterAlertMuted(A));
            manager.Enlarge.Raised(Notice(3, A), s);                     // the next alert, within the five seconds of the first
            Tick(3.05);
            Assert.True(thumb.IsAlertEnlarged);                          // enlarges it again
            Tick(7.95);
            Assert.True(thumb.IsAlertEnlarged);                          // for its own five seconds
            Tick(8);
            Assert.False(thumb.IsAlertEnlarged);
            Assert.Empty(reported);
        }
        finally { thumb.Cleanup(); thumb.Dispose(); t.Service.Dispose(); }
    });

    /// <summary>RD-m2, the decision: a forgotten character is not held, no tick speaks of it, and its next alert is a
    /// new enlargement with its own time. The name is found whatever its case; a name that is not held, no name and
    /// an empty one change nothing.</summary>
    [Fact]
    public void AForgottenCharacter_IsNotHeld_AndItsNextAlertEnlargesAnew()
    {
        var s = On();
        var enlarge = new AlertEnlarge();
        enlarge.Forget(A);                                               // nothing is held: nothing happens
        enlarge.Forget(null);
        enlarge.Forget("");
        Assert.False(enlarge.Any);

        enlarge.Raised(Notice(0, A), s);
        enlarge.Raised(Notice(0, B), s);
        Assert.Equal(2, Tick(enlarge, 0.05, s).Count);
        enlarge.Forget(D);                                               // a name that is not held
        enlarge.Forget(A.ToUpperInvariant());
        Assert.False(enlarge.Holds(A));
        Assert.True(enlarge.Holds(B));
        Assert.True(enlarge.Any);
        Assert.Empty(Tick(enlarge, 1, s));                               // no word about the forgotten one

        enlarge.Raised(Notice(2, A), s);                                 // within the five seconds of its first alert
        Assert.Equal(new[] { A + " 2.0" }, Tick(enlarge, 2.05, s));      // told to grow anew
        Assert.Equal(new[] { B + " 1.0" }, Tick(enlarge, 5, s));
        Assert.Equal(new[] { A + " 1.0" }, Tick(enlarge, 7, s));         // five seconds from ITS alert
        Assert.False(enlarge.Any);

        enlarge.Raised(Notice(8, D), s);
        enlarge.Forget(D);                                               // the last one held
        Assert.False(enlarge.Any);
        Assert.Empty(Tick(enlarge, 8.05, s));
    }

    [Fact]
    public void SwitchedOff_EverythingGoesBack()
    {
        var s = On();
        var enlarge = new AlertEnlarge();
        enlarge.Raised(Notice(0, A), s);
        enlarge.Raised(Notice(0, B), s);
        Tick(enlarge, 0.05, s);
        s.EnlargeOnAlert = false;
        Assert.Equal(new[] { A + " 1.0", B + " 1.0" }, Tick(enlarge, 1, s).OrderBy(x => x));
        Assert.False(enlarge.Any);
    }

    /// <summary>The PC's clock set back by an hour while a thumbnail is enlarged: its end would lie an hour ahead.
    /// An end further away than this enlargement can last is no end: it goes back now. "Can last" is the seconds
    /// of the alert that set the end, plus one (T6-m4), not the longest time the setting allows: with five seconds
    /// chosen, a clock set back by half a minute left the thumbnail enlarged for 35 seconds.</summary>
    [Fact]
    public void AClockSetBack_EndsIt()
    {
        var s = On(seconds: 60);
        var enlarge = new AlertEnlarge();
        enlarge.Raised(Notice(0, A), s);
        Tick(enlarge, 0.05, s);
        Assert.Empty(Tick(enlarge, -0.5, s));                            // half a second back is nothing
        Assert.Equal(new[] { A + " 1.0" }, Tick(enlarge, -3600, s));

        var five = On(seconds: 5);
        enlarge.Raised(Notice(0, A), five);
        Tick(enlarge, 0.05, five);
        Assert.Empty(Tick(enlarge, -0.5, five));
        Assert.Empty(Tick(enlarge, -1, five));                           // six seconds ahead: five and the one to spare
        Assert.Equal(new[] { A + " 1.0" }, Tick(enlarge, -1.05, five));

        enlarge.Raised(Notice(0, B), five);
        Tick(enlarge, 0.05, five);
        Assert.Equal(new[] { B + " 1.0" }, Tick(enlarge, -30, five));    // set back 30 s at 5 s chosen: back now, not 35 s later

        // A newer alert that sets a later end brings its own seconds: the end 63 s ahead is no clock set back.
        enlarge.Raised(Notice(0, A), five);
        Tick(enlarge, 0.05, five);
        enlarge.Raised(Notice(3, A), s);
        Assert.Empty(Tick(enlarge, 3.05, five));
        Assert.Empty(Tick(enlarge, 2, five));                            // 61 ahead: sixty and the one to spare
        Assert.Equal(new[] { A + " 1.0" }, Tick(enlarge, 1.95, five));
    }

    [Fact]
    public void TheNumbers_AreHeldToTheirRanges()
    {
        Assert.Equal(new EnlargeOptions(false, 0, 200, 5), EnlargeOptions.Of(new AppSettings()));
        var odd = EnlargeOptions.Of(new AppSettings { EnlargeOnAlert = true, EnlargeOnAlertPercent = 5000, EnlargeOnAlertSeconds = 0 });
        Assert.Equal((EnlargeOptions.MaxPercent, EnlargeOptions.MinSeconds), (odd.Percent, odd.Seconds));
        Assert.Equal(4.0, odd.Scale);
        Assert.Equal(EnlargeOptions.MinPercent, EnlargeOptions.Of(new AppSettings { EnlargeOnAlertPercent = -1 }).Percent);
        Assert.Equal(EnlargeOptions.MaxSeconds, EnlargeOptions.Of(new AppSettings { EnlargeOnAlertSeconds = 9999 }).Seconds);
    }

    // ── where an enlarged thumbnail stands ───────────────────────────────────

    public static TheoryData<int, int, int, int, double, int, int, int, int> Places => new()
    {
        // own x, y, w, h, scale → enlarged x, y, w, h   (the monitor is 1920 × 1040 at 0,0)
        { 500, 300, 200, 120, 2.0, 400, 240, 400, 240 },        // around its own middle
        { 500, 300, 200, 120, 1.5, 450, 270, 300, 180 },
        { 0, 0, 200, 120, 2.0, 0, 0, 400, 240 },                // in a corner: moved back inside
        { 1800, 980, 200, 120, 2.0, 1520, 800, 400, 240 },      // standing out at the other corner
        { 500, 300, 960, 540, 4.0, 56, 0, 1848, 1040 },         // too large for the monitor: cut to what fits (1040 high)
        { 500, 300, 200, 120, 1.0, 500, 300, 200, 120 },        // nothing to enlarge
        { 500, 300, 1920, 1040, 2.0, 500, 300, 1920, 1040 },    // as large as the monitor already: left alone
        { 500, 300, 0, 0, 2.0, 500, 300, 0, 0 },
    };

    [Theory]
    [MemberData(nameof(Places))]
    public void AnEnlargedThumbnail_StandsAroundItsMiddle_NeverLargerThanTheMonitor_AndInsideIt(
        int x, int y, int w, int h, double scale, int ex, int ey, int ew, int eh)
    {
        var placed = AlertEnlarge.Place(new Rectangle(x, y, w, h), scale, Monitor);
        Assert.Equal(new Rectangle(ex, ey, ew, eh), placed);
        if (w > 0 && placed != new Rectangle(x, y, w, h)) Assert.True(Monitor.Contains(placed));
    }

    /// <summary>Review Focus 3: only the thumbnail's own place takes a click.</summary>
    [Theory]
    [InlineData(500, 300, true)]        // its top left corner
    [InlineData(699, 419, true)]        // its bottom right pixel
    [InlineData(700, 419, false)]       // one to the right: the part that grew
    [InlineData(499, 300, false)]
    [InlineData(600, 250, false)]
    [InlineData(600, 420, false)]
    public void OnlyTheThumbnailsOwnPlace_TakesAClick(int x, int y, bool own) =>
        Assert.Equal(own, AlertEnlarge.InOwnPlace(new Rectangle(500, 300, 200, 120), x, y));

    /// <summary>When a thumbnail that was asked to be enlarged is enlarged: not while it is dragged, not on top of
    /// the hover zoom, and never changing under the pointer.</summary>
    [Theory]
    [InlineData(2.0, false, false, false, false, true)]      // free: it grows
    [InlineData(2.0, false, false, false, true, true)]       // and stays
    [InlineData(1.0, false, false, false, true, false)]      // asked back: it goes back
    [InlineData(2.0, true, false, false, true, false)]       // a drag begins: back first
    [InlineData(2.0, true, false, false, false, false)]
    [InlineData(2.0, false, true, true, false, false)]       // hover-zoomed: the hover zoom has it
    [InlineData(2.0, false, false, true, false, false)]      // the pointer is on it: not now
    [InlineData(2.0, false, false, true, true, true)]        // the pointer came onto an enlarged one: it stays
    [InlineData(1.0, false, false, true, true, false)]       // its time is over: back, pointer or not
    public void AThumbnailIsEnlarged_OnlyWhileNothingElseHasIt(double scale, bool dragging, bool hoverZoomed, bool pointerOnIt, bool enlargedNow, bool wanted) =>
        Assert.Equal(wanted, AlertEnlarge.Wanted(scale, dragging, hoverZoomed, pointerOnIt, enlargedNow));

    // ── the window obeys ─────────────────────────────────────────────────────

    private static ThumbnailWindow Thumb(int x = 500, int y = 300, int w = 200, int h = 120)
    {
        var thumb = new ThumbnailWindow { WorkAreaFor = _ => Monitor };
        thumb.Initialize(IntPtr.Zero, A, w, h, x, y);
        return thumb;
    }

    private static Rectangle Real(ThumbnailWindow thumb) => thumb.Bounds;
    private static Rectangle Seen(ThumbnailWindow thumb) => new((int)thumb.Left, (int)thumb.Top, (int)thumb.Width, (int)thumb.Height);

    /// <summary>A real ThumbnailWindow without a handle (nothing is shown, nothing of Windows is asked), with what a
    /// test must be able to say in the mouse's and in Windows' place.</summary>
    private sealed class Probe : ThumbnailWindow
    {
        /// <summary>Windows refuses to move or size this window: every attempt throws, and its message names the
        /// character (which must never reach a report).</summary>
        public bool Refuses;

        /// <summary>Windows ignores every move and every new size without a word (RD-m3): nothing throws, and the
        /// window stays as it stands.</summary>
        public bool Ignores;

        /// <summary>How often Windows was asked to move or size this window.</summary>
        public int Moves;

        /// <summary>How often it raised itself above its neighbours. A window without a handle has nothing to
        /// raise, so the raise is counted here in the place of the real one (BringToFront).</summary>
        public int Raises;

        /// <summary>Whether its right-click menu is on the screen, said in the menu's place (no test shows one).
        /// Null: as the window itself knows, which has no menu.</summary>
        public bool? MenuOnScreen;

        protected override bool MenuShown => MenuOnScreen ?? base.MenuShown;

        public void PointerOn() => OnMouseEnter(EventArgs.Empty);
        public void PointerOff() => OnMouseLeave(EventArgs.Empty);

        /// <summary>The window procedure's own answer to "what is at this point of the screen?" (WM_NCHITTEST), asked
        /// as Windows asks it, of a window that has no handle.</summary>
        public IntPtr HitTest(int screenX, int screenY)
        {
            var ask = System.Windows.Forms.Message.Create(IntPtr.Zero, 0x0084, IntPtr.Zero, (IntPtr)((screenY << 16) | (screenX & 0xFFFF)));
            WndProc(ref ask);
            return ask.Result;
        }

        protected override void RaiseAboveNeighbours() => Raises++;

        protected override void SetBoundsCore(int x, int y, int width, int height, System.Windows.Forms.BoundsSpecified specified)
        {
            Moves++;
            if (Refuses) throw new NotSupportedException("no window for " + CharacterName);
            if (Ignores) return;
            base.SetBoundsCore(x, y, width, height, specified);
        }
    }

    private static Probe Watched(string who = A, int x = 500, int y = 300, int w = 200, int h = 120)
    {
        var thumb = new Probe { WorkAreaFor = _ => Monitor };
        thumb.Initialize(IntPtr.Zero, who, w, h, x, y);
        return thumb;
    }

    /// <summary>Puts a thumbnail into a drag, or takes it out, without a mouse: a real drag starts a timer that reads
    /// the mouse's buttons.</summary>
    private static void Dragging(ThumbnailWindow thumb, bool on)
    {
        var mode = typeof(ThumbnailWindow).GetField("_dragMode", Hidden)!;
        mode.SetValue(thumb, Enum.ToObject(mode.FieldType, on ? 1 : 0));
    }

    /// <summary>What the right button's press says to a thumbnail before it takes the drag's start: "back to your
    /// own size" (ShrinkFromAlert). It says so at every press, also to a thumbnail that is not enlarged. Said here
    /// without the press, which would start the drag's timer.</summary>
    private static void BackBeforeADrag(ThumbnailWindow thumb) =>
        typeof(ThumbnailWindow).GetMethod("ShrinkFromAlert", Hidden)!.Invoke(thumb, null);

    /// <summary>The right button's press on a thumbnail whose position is LOCKED, as the window procedure calls it.
    /// Only for a locked one: it notes the time and returns, where an unlocked one would start the drag's timer.</summary>
    private static void PressOnALockedOne(ThumbnailWindow thumb)
    {
        Assert.True(thumb.IsLocked);
        typeof(ThumbnailWindow).GetMethod("OnRightButtonDown", Hidden)!.Invoke(thumb, null);
    }

    /// <summary>The right button's release after a press without movement, as far as it goes before the menu is
    /// shown: the drag ends (StopDrag), which asks the thumbnail "enlarge now?". The menu itself is said by the
    /// test (NoteMenu), because no test shows one.</summary>
    private static void EndOfTheDrag(ThumbnailWindow thumb) =>
        typeof(ThumbnailWindow).GetMethod("StopDrag", Hidden)!.Invoke(thumb, null);

    /// <summary>What must hold from the moment a thumbnail's right-click menu is counted as open (RD-I1): NO
    /// thumbnail is enlarged, each stands exactly on its own place, no point of a window answers "not me" any more
    /// (so no click can fall through a grown part to a menu item under it), and a raise loop of the manager
    /// raises none of them as an enlarged one.</summary>
    private static void NothingIsEnlargedUnderTheMenu(Desk desk)
    {
        Assert.True(ThumbnailWindow.MenuOpen);
        var notMe = (IntPtr)(-1);                                        // HTTRANSPARENT
        foreach (var thumb in desk.Thumbs)
        {
            Assert.False(thumb.IsAlertEnlarged, thumb.CharacterName + " stands enlarged while a menu is open");
            Assert.Equal(Seen(thumb), Real(thumb));
            int raised = thumb.Raises;
            thumb.RaiseWhileEnlarged();                                  // what each raise loop of the manager ends with
            Assert.Equal(raised, thumb.Raises);
            var own = Real(thumb);
            foreach (var (x, y) in new[] { (own.Left - 40, own.Top - 30), (own.Right + 40, own.Bottom + 30), (own.Right + 40, own.Top + 10) })
                Assert.NotEqual(notMe, thumb.HitTest(x, y));
        }
    }

    /// <summary>A test's thumbnails, and what the manager's tick is handed in the manager's place: a character's
    /// client and its thumbnail (found whatever the name's case, as GetHwndForCharacter and GetThumbnailForCharacter
    /// find them), the window in front, and a list for what is reported. The tick and the watchdog themselves are
    /// the manager's own code: ThumbnailManager.TellEnlarged and ThumbnailManager.PutBackUnheld. No client's handle
    /// is ever given to a window: the handles here are numbers the lookups make up.</summary>
    private sealed class Desk : IDisposable
    {
        public readonly AlertEnlarge Enlarge = new();
        public readonly List<Probe> Thumbs = new();
        public readonly List<Exception> Reported = new();
        public AppSettings S = On();
        /// <summary>The character whose client is the window in front; null while it is no client's.</summary>
        public string? InFront;

        public Probe Add(string who, int x = 500, int y = 300, int w = 200, int h = 120)
        {
            var thumb = Watched(who, x, y, w, h);
            Thumbs.Add(thumb);
            return thumb;
        }

        public Probe? Of(string who) => Thumbs.FirstOrDefault(t => string.Equals(t.CharacterName, who, StringComparison.OrdinalIgnoreCase));

        private IntPtr ClientOf(string who)
        {
            int at = Thumbs.FindIndex(t => string.Equals(t.CharacterName, who, StringComparison.OrdinalIgnoreCase));
            return at < 0 ? IntPtr.Zero : (IntPtr)(1000 + at);
        }

        /// <summary>An alert as the way gets it from AlertWays: with whether its client is in front.</summary>
        public void Alert(double at, string who, string severity = "critical") =>
            Enlarge.Raised(Notice(at, who, severity, inFront: InFront != null && ClientOf(who) == ClientOf(InFront)), S);

        /// <summary>One tick of the manager's 50 ms timer, at a time the test names.</summary>
        public void Tick(double at) => ThumbnailManager.TellEnlarged(Enlarge, Noon.AddSeconds(at), S, ClientOf,
            () => InFront == null ? (IntPtr)999 : ClientOf(InFront), Of, ThumbnailWindow.MenuOpen, Reported.Add);

        /// <summary>The watchdog's part of one focus sweep.</summary>
        public void Sweep()
        {
            foreach (var thumb in Thumbs) ThumbnailManager.PutBackUnheld(Enlarge, thumb, Reported.Add);
        }

        public void Dispose()
        {
            foreach (var thumb in Thumbs)
            {
                thumb.Refuses = false;
                thumb.Ignores = false;
                thumb.Cleanup();                                         // takes its menu's count away too
                thumb.Dispose();
            }
        }
    }

    /// <summary>Review Focus 3: an enlargement is never saved. While a thumbnail is enlarged, everything that reads
    /// its position and size (the saved layout, snapping, drag-all, undo) is answered with its own place.</summary>
    [Fact]
    public void WhatTheManagerReads_IsTheThumbnailsOwnPlace() => Sta.Run(() =>
    {
        using var thumb = Thumb();
        thumb.IsLocked = true;                                           // locked positions: enlarged all the same
        thumb.SetAlertScale(2.0);
        Assert.True(thumb.IsAlertEnlarged);
        Assert.Equal(new Rectangle(400, 240, 400, 240), Real(thumb));
        Assert.Equal(new Rectangle(500, 300, 200, 120), Seen(thumb));

        thumb.SetAlertScale(1.0);
        Assert.False(thumb.IsAlertEnlarged);
        Assert.Equal(new Rectangle(500, 300, 200, 120), Real(thumb));    // back exactly
        Assert.Equal(Real(thumb), Seen(thumb));
    });

    /// <summary>It goes back to exactly where it was, from anywhere on the monitor and at any size: also where the
    /// enlarged thumbnail had to be cut or moved to fit.</summary>
    [Theory]
    [InlineData(0, 0, 200, 120, 2.0)]
    [InlineData(1800, 980, 200, 120, 3.0)]
    [InlineData(37, 911, 333, 77, 1.5)]
    [InlineData(500, 300, 960, 540, 4.0)]
    [InlineData(-150, 300, 200, 120, 2.0)]                               // partly off the monitor to begin with
    public void ItGoesBackExactly(int x, int y, int w, int h, double scale) => Sta.Run(() =>
    {
        using var thumb = Thumb(x, y, w, h);
        thumb.SetAlertScale(scale);
        Assert.True(thumb.IsAlertEnlarged);
        Assert.Equal(AlertEnlarge.Place(new Rectangle(x, y, w, h), scale, Monitor), Real(thumb));
        thumb.SetAlertScale(1.0);
        Assert.Equal(new Rectangle(x, y, w, h), Real(thumb));
    });

    /// <summary>Drag-all, snapping, a layout preset or an undo while one thumbnail is enlarged: they write the
    /// thumbnail's own place, the enlarged window goes with it, and it comes back to where they put it.</summary>
    [Fact]
    public void MovedOrResizedWhileEnlarged_ItsOwnPlaceMoves_AndItComesBackThere() => Sta.Run(() =>
    {
        using var thumb = Thumb();
        thumb.SetAlertScale(2.0);

        thumb.Left = 700;                                                // drag-all and snapping set the two one by one
        Assert.Equal(new Rectangle(700, 300, 200, 120), Seen(thumb));    // RD-m5: only the left was written: its own top stays
        thumb.Top = 500;
        Assert.Equal(new Rectangle(700, 500, 200, 120), Seen(thumb));
        Assert.Equal(new Rectangle(600, 440, 400, 240), Real(thumb));

        thumb.MoveTo(900, 100);
        Assert.Equal(new Rectangle(900, 100, 200, 120), Seen(thumb));

        thumb.Resize(300, 180);                                          // a size change from the settings, or another thumbnail's resize
        Assert.Equal(new Rectangle(900, 100, 300, 180), Seen(thumb));
        Assert.True(thumb.IsAlertEnlarged);
        Assert.Equal(AlertEnlarge.Place(new Rectangle(900, 100, 300, 180), 2.0, Monitor), Real(thumb));

        thumb.SetAlertScale(1.0);
        Assert.Equal(new Rectangle(900, 100, 300, 180), Real(thumb));
    });

    [Fact]
    public void AThumbnailWithNoRoomToGrow_StaysAsItIs() => Sta.Run(() =>
    {
        using var thumb = Thumb(0, 0, 1920, 1040);
        thumb.SetAlertScale(2.0);
        Assert.False(thumb.IsAlertEnlarged);
        Assert.Equal(new Rectangle(0, 0, 1920, 1040), Real(thumb));
    });

    /// <summary>T6-I4: a word said twice must not be done twice. In the monitor's corner the enlarged window is
    /// moved back inside, so its offset from the thumbnail's own place is not half of what it gained, and every
    /// second doing shows. Told to grow again, or asked again because the pointer passed over it: it must not grow
    /// a second time from the enlarged place (it would stand displaced, and a save would then read the displaced
    /// place). Told back again, and told "back to your own size" by a drag that starts later: it must not move by
    /// the offset it once had.</summary>
    [Fact]
    public void ToldTwice_ToldBackTwice_AndADragStartedAfterwards_NothingIsDoneASecondTime() => Sta.Run(() =>
    {
        var own = new Rectangle(1800, 980, 200, 120);
        var grown = new Rectangle(1520, 800, 400, 240);
        using var thumb = Watched(A, own.X, own.Y);
        thumb.SetAlertScale(2.0);
        Assert.Equal(grown, Real(thumb));
        thumb.SetAlertScale(2.0);                                        // told again
        Assert.Equal(grown, Real(thumb));
        Assert.Equal(own, Seen(thumb));
        thumb.PointerOn();                                               // the pointer passes over it: asked again as it leaves
        thumb.PointerOff();
        Assert.Equal(grown, Real(thumb));
        Assert.Equal(own, Seen(thumb));

        thumb.SetAlertScale(1.0);
        Assert.Equal(own, Real(thumb));
        thumb.SetAlertScale(1.0);                                        // told back again
        Assert.Equal(own, Real(thumb));
        BackBeforeADrag(thumb);                                          // a drag starts: said to a thumbnail at its own size
        Assert.Equal(own, Real(thumb));
        Assert.Equal(own, Seen(thumb));

        thumb.SetAlertScale(2.0);                                        // and the next alert finds it where it always stood
        Assert.Equal(grown, Real(thumb));
        BackBeforeADrag(thumb);                                          // a drag of an enlarged one starts from its own place
        Assert.Equal(own, Real(thumb));
        Assert.True(thumb.IsAlertEnlargementAsked);                      // still asked: it grows again when the drag is over
    });

    /// <summary>T6-I4 (M68): the window procedure's own answer, asked as Windows asks it. On the part that grew it
    /// answers "not me" (HTTRANSPARENT), so that Windows offers the click to what lies under it. On the thumbnail's
    /// own place, and everywhere while it is not enlarged, it answers what it always did. The window has no handle
    /// and gets none: nothing is shown.</summary>
    [Fact]
    public void TheWindowProcedure_AnswersNotMeOnThePartThatGrew_AndAsAlwaysOnItsOwnPlace() => Sta.Run(() =>
    {
        var notMe = (IntPtr)(-1);                                        // HTTRANSPARENT
        using var thumb = Watched();
        var always = thumb.HitTest(600, 360);                            // at its own size
        Assert.NotEqual(notMe, always);
        Assert.Equal(always, thumb.HitTest(450, 250));                   // not enlarged: no point is "not me"

        thumb.SetAlertScale(2.0);                                        // 400,240 400 x 240 around its own 500,300 200 x 120
        Assert.Equal(notMe, thumb.HitTest(450, 250));                    // on the part that grew
        Assert.Equal(notMe, thumb.HitTest(700, 419));                    // one pixel right of its own place
        Assert.Equal(notMe, thumb.HitTest(600, 420));                    // one pixel below it
        Assert.Equal(notMe, thumb.HitTest(499, 300));
        Assert.Equal(always, thumb.HitTest(500, 300));                   // its own top left corner
        Assert.Equal(always, thumb.HitTest(699, 419));                   // its own bottom right pixel
        Assert.Equal(always, thumb.HitTest(600, 360));

        thumb.SetAlertScale(1.0);
        Assert.Equal(always, thumb.HitTest(450, 250));
        Assert.False(thumb.IsHandleCreated);
    });

    /// <summary>T6-I4, the order of what happens when the pointer leaves: the hover zoom ends first, and only then
    /// is the thumbnail asked "enlarge now?". Asked first, it would still count as hover-zoomed and under the
    /// pointer, and an alert that came while the pointer rested on it would never enlarge it. It grows around its
    /// OWN place, not around the hover-zoomed one.</summary>
    [Fact]
    public void WhenThePointerLeaves_TheHoverZoomEndsFirst_AndThenTheThumbnailGrowsAroundItsOwnPlace() => Sta.Run(() =>
    {
        var thumb = Watched();
        try
        {
            thumb.SetHoverScale(1.5);
            thumb.PointerOn();
            Elapse(HoverWait(thumb)!);
            Assert.Equal(new Rectangle(450, 270, 300, 180), Real(thumb));    // hover-zoomed
            thumb.SetAlertScale(2.0);                                    // an alert: not on top of the hover zoom, and not under the pointer
            Assert.False(thumb.IsAlertEnlarged);
            Assert.Equal(new Rectangle(450, 270, 300, 180), Real(thumb));

            thumb.PointerOff();
            Assert.True(thumb.IsAlertEnlarged);
            Assert.Equal(new Rectangle(400, 240, 400, 240), Real(thumb));
            Assert.Equal(new Rectangle(500, 300, 200, 120), Seen(thumb));
            thumb.SetAlertScale(1.0);
            Assert.Equal(new Rectangle(500, 300, 200, 120), Real(thumb));
        }
        finally
        {
            thumb.Cleanup();
            thumb.Dispose();
        }
    });

    /// <summary>T6-I1: no thumbnail grows while ANY thumbnail's right-click menu is open. A right-click on an
    /// enlarged thumbnail put it back, opened the menu, and when the pointer went into the menu the thumbnail grew
    /// again OVER ITS OWN MENU: "Mute alerts" lay under the picture, and a click on the part that grew fell through
    /// to a menu item nobody could see ("Close client" ends the client without asking). The same when a
    /// neighbour's alert came while a menu was open. What is over still goes back under an open menu: such a menu
    /// can stay open for a long time (its window never becomes the window in front, so a click into the game does
    /// not close it), and a thumbnail must not stay enlarged for that long. The menu is said here, not shown.
    /// <para>Since RD-I1 a tick under an open menu also tells every thumbnail it had told to grow to go back, and
    /// tells it to grow again at the first tick after the menu has closed. So a thumbnail that waited under its
    /// own menu grows at once when the menu closes only if no tick came meanwhile (the first part); after a tick
    /// it grows at the next one (the second part), as the neighbour does.</para></summary>
    [Fact]
    public void WhileAThumbnailsMenuIsOpen_NothingGrows_WhatIsOverStillGoesBack_AndWhatWaitedGrowsWhenItHasClosed() => Sta.Run(() =>
    {
        using var desk = new Desk();
        var a = desk.Add(A, 100, 300);
        var b = desk.Add(B, 600, 300);
        Assert.False(ThumbnailWindow.MenuOpen);
        try
        {
            a.PointerOn();                                               // the player points at Alpha's thumbnail
            desk.Alert(0, A);
            desk.Tick(0.05);                                             // told to grow; not under the pointer
            Assert.False(a.IsAlertEnlarged);
            a.NoteMenu(true);                                            // a right-click: its menu opens
            Assert.True(ThumbnailWindow.MenuOpen);
            a.PointerOff();                                              // the pointer goes into the menu, so it leaves the thumbnail
            Assert.False(a.IsAlertEnlarged);                             // and the thumbnail does not grow over its own menu
            a.NoteMenu(false);                                           // the menu closes before the next tick
            Assert.False(ThumbnailWindow.MenuOpen);
            Assert.True(a.IsAlertEnlarged);                              // its own thumbnail is asked again at once

            a.PointerOn();                                               // the same again, and this time the menu stays open
            BackBeforeADrag(a);                                          // the press puts it back
            a.NoteMenu(true);
            a.PointerOff();
            Assert.False(a.IsAlertEnlarged);
            desk.Alert(1, B);                                            // a neighbour's alert while that menu is open
            desk.Tick(1.05);
            Assert.False(b.IsAlertEnlarged);
            Assert.False(b.IsAlertEnlargementAsked);                     // the tick has not even told it: it waits for the menu
            Assert.True(desk.Enlarge.Holds(B));
            Assert.False(a.IsAlertEnlargementAsked);                     // and Alpha's, told before, was told back …
            Assert.True(desk.Enlarge.Holds(A));                          // … and is not forgotten

            a.NoteMenu(false);                                           // the menu has closed
            Assert.False(ThumbnailWindow.MenuOpen);
            Assert.False(a.IsAlertEnlarged);                             // nothing is asked of it until the tick
            desk.Tick(1.1);
            Assert.True(a.IsAlertEnlarged);                              // both are told at the first tick after it
            Assert.True(b.IsAlertEnlarged);

            b.NoteMenu(true);                                            // another menu, and it stays open
            Assert.False(a.IsAlertEnlarged);                             // both go back as it opens (RD-I1)
            Assert.False(b.IsAlertEnlarged);
            desk.Tick(5);                                                // Alpha's time is over under that menu
            Assert.False(desk.Enlarge.Holds(A));
            desk.Tick(6);
            Assert.False(b.IsAlertEnlarged);
            Assert.False(desk.Enlarge.Any);

            desk.Alert(7, A);                                            // an alert whose whole time passes under that menu
            desk.Tick(7.05);
            desk.Tick(11.95);
            Assert.False(a.IsAlertEnlargementAsked);
            desk.Tick(12);
            Assert.False(desk.Enlarge.Any);                              // over, and nothing was ever told
            b.NoteMenu(false);
            Assert.False(a.IsAlertEnlarged);
            Assert.False(b.IsAlertEnlarged);
            Assert.Empty(desk.Reported);
        }
        finally
        {
            a.NoteMenu(false);
            b.NoteMenu(false);
        }
    });

    /// <summary>The count of open menus must come back to nothing whatever happens, or no thumbnail would ever grow
    /// again: a thumbnail's menu counts once however often it is said, two thumbnails' menus are two, and a
    /// thumbnail whose client closes while its menu is open takes its own away.</summary>
    [Fact]
    public void AnOpenMenu_CountsOncePerThumbnail_AndAThumbnailThatClosesTakesItsOwnAway() => Sta.Run(() =>
    {
        var a = Watched(A, 100, 300);
        var b = Watched(B, 600, 300);
        try
        {
            a.NoteMenu(true);
            a.NoteMenu(true);                                            // said twice: one menu
            a.NoteMenu(false);
            Assert.False(ThumbnailWindow.MenuOpen);
            a.NoteMenu(false);                                           // taken away twice: nothing more is taken away
            a.NoteMenu(true);
            Assert.True(ThumbnailWindow.MenuOpen);
            b.NoteMenu(true);
            a.NoteMenu(false);
            Assert.True(ThumbnailWindow.MenuOpen);                       // Bravo's is still open
            a.SetAlertScale(2.0);
            Assert.False(a.IsAlertEnlarged);                             // not while Bravo's menu is open

            b.Cleanup();                                                 // Bravo's client closes while its menu is open
            Assert.False(ThumbnailWindow.MenuOpen);
            a.SetAlertScale(2.0);                                        // the next word enlarges it
            Assert.True(a.IsAlertEnlarged);
        }
        finally
        {
            a.NoteMenu(false);
            b.NoteMenu(false);
            a.Cleanup();
            b.Cleanup();
            a.Dispose();
            b.Dispose();
        }
    });

    // ── RD-I1: while ANY thumbnail's right-click menu is open, NO thumbnail is enlarged ──────────────────────
    //
    // The part of an enlarged thumbnail that grew takes no click: the click goes to the window under it. Where
    // that window is a thumbnail's menu, the click lands on a menu item nobody can see, and "Close client" ends the
    // game client without asking. Round D stopped GROWTH while a menu is open; a thumbnail that was enlarged already
    // could still stand over (or under) an open menu by four roads, one story each below. Now a menu that opens
    // puts every enlarged thumbnail back at once, a tick under the menu tells what it had told to grow to go back
    // (and to grow again at the first tick after the menu has closed), and an enlarged thumbnail is not raised
    // while a menu is open. The menu is said (NoteMenu), never shown; the pointer is said, never read.

    /// <summary>The decision (RD-I1, part 1): while growth is held, what was told to grow is told to go back, once,
    /// and stays held; what was not told yet is not told; and at the first look without the hold everything that is
    /// still due is told to grow. A time that ends under the hold ends without another word to a thumbnail that
    /// was told back already.</summary>
    [Fact]
    public void WhileGrowthIsHeld_WhatWasToldGoesBack_StaysHeld_AndIsToldAgainAfterwards()
    {
        var s = On(seconds: 30);
        var enlarge = new AlertEnlarge();
        enlarge.Raised(Notice(0, A), s);
        Assert.Equal(new[] { A + " 2.0" }, Tick(enlarge, 0.05, s));
        Assert.Equal(new[] { A + " 1.0" }, TickUnderAMenu(enlarge, 1, s));       // a menu opened: back
        Assert.Empty(TickUnderAMenu(enlarge, 1.05, s));                          // said once
        Assert.True(enlarge.Holds(A));                                           // and not forgotten
        enlarge.Raised(Notice(2, B), s);                                         // an alert under the menu is not told
        Assert.Empty(TickUnderAMenu(enlarge, 2.05, s));
        Assert.Equal(new[] { A + " 2.0", B + " 2.0" }, Tick(enlarge, 3, s).OrderBy(x => x));   // the menu closed: both grow

        Assert.Equal(new[] { A + " 1.0", B + " 1.0" }, TickUnderAMenu(enlarge, 4, s));   // the next menu: both back
        Assert.Empty(TickUnderAMenu(enlarge, 30, s));                            // Alpha's time ends under it: it stands at its own size already
        Assert.False(enlarge.Holds(A));
        Assert.True(enlarge.Holds(B));
        Assert.Equal(new[] { B + " 2.0" }, Tick(enlarge, 31, s));                // closed with a second of Bravo's time left
        Assert.Equal(new[] { B + " 1.0" }, Tick(enlarge, 32, s));
        Assert.False(enlarge.Any);
    }

    /// <summary>Road (a): "Lock positions" is on. A right-click then starts no drag, so the press did not put an
    /// enlarged thumbnail back (the press of an unlocked one does), and the release opened its menu under its own
    /// enlarged picture. Now the menu's opening puts it back, also here.</summary>
    [Fact]
    public void RoadA_WithPositionsLocked_AnEnlargedThumbnailGoesBackWhenItsOwnMenuOpens_AndGrowsAgainWhenItHasClosed() => Sta.Run(() =>
    {
        using var desk = new Desk { S = On(seconds: 30) };
        var a = desk.Add(A);                                             // 500,300 200 x 120
        a.Topmost = true;
        a.IsLocked = true;
        desk.Alert(0, A);
        desk.Tick(0.05);
        Assert.Equal(new Rectangle(400, 240, 400, 240), Real(a));
        a.PointerOn();                                                   // the pointer comes onto its own place: it stays enlarged
        PressOnALockedOne(a);                                            // locked: no drag starts, and nothing puts it back
        Assert.True(a.IsAlertEnlarged);

        a.NoteMenu(true);                                                // the release: its menu opens at the pointer
        NothingIsEnlargedUnderTheMenu(desk);
        Assert.Equal(new Rectangle(500, 300, 200, 120), Real(a));        // at once, before any tick
        a.PointerOff();                                                  // the pointer goes into the menu
        NothingIsEnlargedUnderTheMenu(desk);
        desk.Tick(0.1);                                                  // the tick under the menu tells it back, and keeps it
        Assert.False(a.IsAlertEnlargementAsked);
        Assert.True(desk.Enlarge.Holds(A));
        NothingIsEnlargedUnderTheMenu(desk);

        a.NoteMenu(false);                                               // the menu has closed
        desk.Tick(3);
        Assert.Equal(new Rectangle(400, 240, 400, 240), Real(a));        // enlarged again: its time is not over
        desk.Tick(30);
        Assert.Equal(new Rectangle(500, 300, 200, 120), Real(a));
        Assert.False(desk.Enlarge.Any);
        Assert.Empty(desk.Reported);
    });

    /// <summary>Road (b): a NEIGHBOUR was enlarged before another thumbnail's menu opened. Its enlarged picture
    /// reached over that thumbnail and over where its menu opens (a right-click on the big picture itself falls
    /// through to the thumbnail under it, and opens that one's menu under the picture).</summary>
    [Fact]
    public void RoadB_ANeighbourThatWasEnlargedBefore_GoesBackWhenAnotherThumbnailsMenuOpens_AndGrowsAgainWhenItHasClosed() => Sta.Run(() =>
    {
        using var desk = new Desk { S = On(seconds: 30) };
        var neighbour = desk.Add(A);                                     // enlarged: 400,240 400 x 240
        var clicked = desk.Add(B, 700, 400);                             // its own place lies partly under that picture
        neighbour.Topmost = true;
        clicked.Topmost = true;
        desk.Alert(0, A);
        desk.Tick(0.05);
        Assert.True(Real(neighbour).IntersectsWith(Real(clicked)));

        clicked.NoteMenu(true);                                          // Bravo's menu opens
        NothingIsEnlargedUnderTheMenu(desk);
        Assert.Equal(new Rectangle(500, 300, 200, 120), Real(neighbour));
        desk.Alert(1, B);                                                // and an alert for the clicked one itself
        desk.Tick(1.05);
        Assert.False(neighbour.IsAlertEnlargementAsked);                 // told back, and kept
        Assert.False(clicked.IsAlertEnlargementAsked);
        Assert.True(desk.Enlarge.Holds(A));
        NothingIsEnlargedUnderTheMenu(desk);

        clicked.NoteMenu(false);
        Assert.False(neighbour.IsAlertEnlarged);                         // a closing menu asks only its own thumbnail; the tick tells the rest
        desk.Tick(1.1);
        Assert.True(neighbour.IsAlertEnlarged);
        Assert.True(clicked.IsAlertEnlarged);
        desk.Tick(31);
        Assert.Equal(new Rectangle(500, 300, 200, 120), Real(neighbour));
        Assert.Equal(new Rectangle(700, 400, 200, 120), Real(clicked));
        Assert.Empty(desk.Reported);
    });

    /// <summary>Road (c): menu A closes on the PRESS that will open menu B on the release. A's thumbnail, which
    /// waited under its own menu, is enlarged between the two: at once when its menu closes if no tick had told it
    /// back, and otherwise by the tick that falls between the press and the release. Either way it stood enlarged
    /// when B's menu opened.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RoadC_WhenOneMenuClosesOnThePressThatOpensTheNext_NoThumbnailStandsEnlargedUnderTheSecond(bool aTickCameUnderTheFirstMenu) => Sta.Run(() =>
    {
        using var desk = new Desk { S = On(seconds: 30) };
        var a = desk.Add(A);
        var b = desk.Add(B, 900, 300);
        a.Topmost = true;
        desk.Alert(0, A);
        desk.Tick(0.05);
        a.PointerOn();
        BackBeforeADrag(a);                                              // the press on Alpha (not locked) puts it back …
        Dragging(a, true);
        EndOfTheDrag(a);                                                 // … the release ends the drag: the pointer is on it, so it waits …
        a.NoteMenu(true);                                                // … and its menu opens
        a.PointerOff();                                                  // the pointer goes into the menu, and from there to Bravo
        NothingIsEnlargedUnderTheMenu(desk);
        if (aTickCameUnderTheFirstMenu) desk.Tick(0.5);

        a.NoteMenu(false);                                               // the press on Bravo closes Alpha's menu
        if (aTickCameUnderTheFirstMenu) desk.Tick(1.05);                 // a tick between that press and its release
        Assert.True(a.IsAlertEnlarged);                                  // Alpha is enlarged again: no menu was open
        b.NoteMenu(true);                                                // the release: Bravo's menu opens
        NothingIsEnlargedUnderTheMenu(desk);
        Assert.Equal(new Rectangle(500, 300, 200, 120), Real(a));
        desk.Tick(1.1);
        NothingIsEnlargedUnderTheMenu(desk);
        Assert.True(desk.Enlarge.Holds(A));

        b.NoteMenu(false);
        desk.Tick(2);
        Assert.True(a.IsAlertEnlarged);                                  // and when no menu is open any more it grows again
        Assert.Empty(desk.Reported);
    });

    /// <summary>Road (d): the release that opens the menu first ends the drag (StopDrag), and the end of a drag asks
    /// the thumbnail "enlarge now?" BEFORE the menu is counted. With the pointer known to be on the thumbnail it
    /// waits; a thumbnail whose "the pointer came" was never said grew again there, and its menu opened under it.</summary>
    [Fact]
    public void RoadD_AThumbnailThatGrewAgainAtTheEndOfTheClick_GoesBackAsItsMenuOpens() => Sta.Run(() =>
    {
        using var desk = new Desk { S = On(seconds: 30) };
        var a = desk.Add(A);
        a.Topmost = true;
        desk.Alert(0, A);
        desk.Tick(0.05);
        BackBeforeADrag(a);                                              // the press: back to its own size, and a drag begins
        Dragging(a, true);
        Assert.False(a.IsAlertEnlarged);
        EndOfTheDrag(a);                                                 // the release, first half: the drag is over, and it is asked again
        Assert.True(a.IsAlertEnlarged);                                  // nobody said the pointer is on it: it grew again
        a.NoteMenu(true);                                                // the release, second half: its menu opens
        NothingIsEnlargedUnderTheMenu(desk);
        Assert.Equal(new Rectangle(500, 300, 200, 120), Real(a));
        desk.Tick(0.1);
        NothingIsEnlargedUnderTheMenu(desk);

        a.NoteMenu(false);
        desk.Tick(0.15);
        Assert.True(a.IsAlertEnlarged);
        Assert.Empty(desk.Reported);
    });

    /// <summary>Road (e), FX-m2: the TRAY's menu. It is counted as a thumbnail's menu is (App counts it as it opens
    /// and when it has closed: App_CountsTheTrayMenu_AndTheSweepHealsTheAppsMenus). It paused the tick, so an
    /// enlarged thumbnail stayed enlarged under it, and a click on the grown part could reach "Exit". Now the
    /// enlarged ones go back as it opens, none grows and none is raised while it is open, and they grow again when
    /// it has closed. A lost "closed" heals at the next focus sweep.</summary>
    [Fact]
    public void RoadE_UnderTheTrayMenu_NoThumbnailIsEnlarged_AndTheyGrowAgainWhenItHasClosed() => Sta.Run(() =>
    {
        using var desk = new Desk { S = On(seconds: 30) };
        var a = desk.Add(A);
        var b = desk.Add(B, 1100, 300);
        a.Topmost = true;
        b.Topmost = true;
        desk.Alert(0, A);
        desk.Tick(0.05);
        Assert.True(a.IsAlertEnlarged);
        bool onScreen = true;
        var tray = new ThumbnailWindow.AppMenu(() => onScreen);

        tray.Note(true);                                                 // the tray's menu opens
        NothingIsEnlargedUnderTheMenu(desk);
        Assert.Equal(new Rectangle(500, 300, 200, 120), Real(a));        // at once, before any tick
        desk.Alert(1, B);
        desk.Tick(1.05);                                                 // nothing grows under it
        NothingIsEnlargedUnderTheMenu(desk);
        ThumbnailWindow.AppMenu.EnsureStatesValid();                     // it is on the screen: it stays counted
        NothingIsEnlargedUnderTheMenu(desk);

        tray.Note(false);                                                // closed
        Assert.False(ThumbnailWindow.MenuOpen);
        desk.Tick(1.1);
        Assert.True(a.IsAlertEnlarged);
        Assert.True(b.IsAlertEnlarged);

        tray.Note(true);
        tray.Note(true);                                                 // said twice, counted once
        NothingIsEnlargedUnderTheMenu(desk);
        desk.Tick(1.15);                                                 // the tick under it tells them back, and keeps them
        NothingIsEnlargedUnderTheMenu(desk);
        onScreen = false;                                                // it closed, and its "closed" never came
        ThumbnailWindow.AppMenu.EnsureStatesValid();
        Assert.False(ThumbnailWindow.MenuOpen);
        desk.Tick(1.2);
        Assert.True(a.IsAlertEnlarged);
        tray.Note(false);                                                // the late "closed" takes nothing away twice
        Assert.False(ThumbnailWindow.MenuOpen);
        desk.Tick(32);
        Assert.False(desk.Enlarge.Any);
        Assert.Empty(desk.Reported);
    });

    /// <summary>Road (f), FX-m1: a TOAST's right-click menu, as the hub opens it (the hub's window and its toasts are
    /// never shown, and the menu is handed to a list instead of the screen). It was not counted at all: a thumbnail
    /// grew and was raised over an open toast menu, and a click on the grown part reached Dismiss or a snooze.</summary>
    [Fact]
    public void RoadF_UnderAToastsMenu_NoThumbnailIsEnlarged_AndTheyGrowAgainWhenItHasClosed_WhicheverWay() => Sta.Run(() =>
    {
        using var desk = new Desk { S = On(seconds: 30) };
        var a = desk.Add(A);
        a.Topmost = true;
        desk.Alert(0, A);
        desk.Tick(0.05);
        Assert.True(a.IsAlertEnlarged);
        var hub = new AlertHub(new AppSettings());
        var menus = new List<ToastMenu>();
        hub.ShowMenu = menus.Add;
        var toast = new AlertToast(D, "mine_asteroid_depleted", System.Windows.Media.Colors.OrangeRed, durationSeconds: 6, system: "Jita", topmost: true);
        try
        {
            hub.Take(toast);
            RightClick(toast);                                           // its menu opens
            Assert.Single(menus);
            NothingIsEnlargedUnderTheMenu(desk);
            desk.Alert(1, A);
            desk.Tick(1.05);
            NothingIsEnlargedUnderTheMenu(desk);

            RaiseClosed(menus[0].Strip);                                 // closed by an item or a click away
            Assert.False(ThumbnailWindow.MenuOpen);
            desk.Tick(1.1);
            Assert.True(a.IsAlertEnlarged);

            RightClick(toast);                                           // again, and a second menu over the first
            NothingIsEnlargedUnderTheMenu(desk);
            RightClick(toast);                                           // the first is disposed: no "closed" comes from it
            NothingIsEnlargedUnderTheMenu(desk);
            desk.Tick(1.15);                                             // the tick under it tells it back, and keeps it
            NothingIsEnlargedUnderTheMenu(desk);
            ThumbnailWindow.AppMenu.EnsureStatesValid();                 // the one that is open is not on the screen here: a lost "closed" heals
            Assert.False(ThumbnailWindow.MenuOpen);
            desk.Tick(1.2);
            Assert.True(a.IsAlertEnlarged);

            RightClick(toast);
            NothingIsEnlargedUnderTheMenu(desk);
        }
        finally
        {
            hub.Dispose();                                               // the hub goes away with a menu open
            toast.Dispose();
        }
        Assert.False(ThumbnailWindow.MenuOpen);
        Assert.Empty(desk.Reported);
    });

    private static void RightClick(AlertToast toast)
    {
        foreach (var what in new[] { System.Windows.UIElement.MouseRightButtonDownEvent, System.Windows.UIElement.MouseRightButtonUpEvent })
            ((System.Windows.UIElement)toast.Window.Content).RaiseEvent(
                new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Right) { RoutedEvent = what });
    }

    private static void RaiseClosed(System.Windows.Forms.ContextMenuStrip strip) =>
        typeof(System.Windows.Forms.ToolStripDropDown).GetMethod("OnClosed", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(strip, new object[] { new System.Windows.Forms.ToolStripDropDownClosedEventArgs(System.Windows.Forms.ToolStripDropDownCloseReason.AppClicked) });

    /// <summary>RD-I1, the two guards behind the roads. A thumbnail that Windows refuses to move when a menu opens
    /// costs the others nothing: they go back, and the menu still opens. The one that could not go back still
    /// counts as enlarged and still answers with its own place; no raise loop lifts it over the menu while the menu
    /// is open; and the tick asks it back again and reports the refusal by its type.</summary>
    [Fact]
    public void WhileAMenuIsOpen_AThumbnailThatCouldNotGoBack_CostsTheOthersNothing_AndIsNotRaisedOverTheMenu() => Sta.Run(() =>
    {
        using var desk = new Desk { S = On(seconds: 30) };
        var stuck = desk.Add(A, 100, 300);
        var free = desk.Add(B, 600, 300);
        var clicked = desk.Add(D, 1100, 300);
        foreach (var thumb in desk.Thumbs) thumb.Topmost = true;
        desk.Alert(0, A);
        desk.Alert(0, B);
        desk.Tick(0.05);
        Assert.Equal((1, 1), (stuck.Raises, free.Raises));               // each was raised as it grew
        var own = Seen(stuck);

        stuck.Refuses = true;
        clicked.NoteMenu(true);                                          // does not throw: the menu opens all the same
        Assert.True(ThumbnailWindow.MenuOpen);
        Assert.False(free.IsAlertEnlarged);                              // the other one went back
        Assert.Equal(new Rectangle(600, 300, 200, 120), Real(free));
        Assert.True(stuck.IsAlertEnlarged);                              // this one still stands enlarged, and says so
        Assert.Equal(own, Seen(stuck));                                  // and nothing of the enlargement can be saved
        foreach (var thumb in desk.Thumbs) thumb.RaiseWhileEnlarged();   // a raise loop of the manager while the menu is open
        Assert.Equal(1, stuck.Raises);                                   // it is not lifted over the menu
        Assert.Empty(desk.Reported);

        desk.Tick(0.1);                                                  // the tick asks it back again, and reports
        var report = Assert.Single(desk.Reported);
        Assert.Contains(nameof(NotSupportedException), report.Message);
        Assert.DoesNotContain("Fixture", report.ToString());
        Assert.True(stuck.IsAlertEnlarged);

        stuck.Refuses = false;
        clicked.NoteMenu(false);
        stuck.RaiseWhileEnlarged();                                      // no menu any more: an enlarged one is raised as before
        Assert.Equal(2, stuck.Raises);
        desk.Tick(0.15);                                                 // and it is asked to be enlarged again, as it stands
        Assert.True(stuck.IsAlertEnlargementAsked);
        Assert.True(free.IsAlertEnlarged);
        desk.Tick(30);
        Assert.False(stuck.IsAlertEnlarged);
        Assert.Equal(own, Real(stuck));
        Assert.Single(desk.Reported);
    });

    /// <summary>RD-m4: the count of open menus heals itself. A menu's "closed" that never came left the count up,
    /// and then no thumbnail was enlarged until that thumbnail's next menu or until its client went (the reviewer's
    /// story: alerts at 0, 60 and 600 seconds, nothing grows). Now each focus sweep looks: a menu that is counted
    /// while it is not on the screen is counted closed, and its thumbnail is asked again as when a menu closes.</summary>
    [Fact]
    public void AMenuThatIsCountedButNotOnTheScreen_IsCountedClosedAtTheNextLook() => Sta.Run(() =>
    {
        using var desk = new Desk();
        var a = desk.Add(A, 100, 300);
        var b = desk.Add(B, 600, 300);
        a.MenuOnScreen = true;
        a.PointerOn();
        desk.Alert(0, A);
        desk.Tick(0.05);                                                 // Alpha is told, and waits under the pointer
        a.NoteMenu(true);
        a.PointerOff();
        foreach (var thumb in desk.Thumbs) thumb.EnsureMenuStateValid(); // the menu is on the screen: it stays counted
        Assert.True(ThumbnailWindow.MenuOpen);
        desk.Alert(1, B);
        desk.Tick(1.05);
        Assert.False(b.IsAlertEnlarged);

        a.MenuOnScreen = false;                                          // it closed, and its "closed" never came
        b.EnsureMenuStateValid();                                        // another thumbnail's look changes nothing
        Assert.True(ThumbnailWindow.MenuOpen);
        a.EnsureMenuStateValid();
        Assert.False(ThumbnailWindow.MenuOpen);
        desk.Tick(1.1);
        Assert.True(a.IsAlertEnlarged);                                  // growth is on again
        Assert.True(b.IsAlertEnlarged);
        a.EnsureMenuStateValid();                                        // nothing is counted: nothing is taken away twice
        Assert.False(ThumbnailWindow.MenuOpen);

        desk.Tick(6);                                                    // both times are over
        Assert.False(desk.Enlarge.Any);
        b.PointerOn();                                                   // Bravo is told while the pointer rests on it, and waits
        desk.Alert(10, B);
        desk.Tick(10.05);
        b.MenuOnScreen = null;                                           // as the window itself knows: it never made a menu
        b.NoteMenu(true);
        Assert.True(ThumbnailWindow.MenuOpen);
        b.PointerOff();                                                  // into the menu: it does not grow over it
        Assert.False(b.IsAlertEnlarged);
        b.EnsureMenuStateValid();                                        // that menu is not on the screen
        Assert.False(ThumbnailWindow.MenuOpen);
        Assert.True(b.IsAlertEnlarged);                                  // and its thumbnail is asked again, as when a menu closes
    });

    /// <summary>RD-m7: a window that closes while it is enlarged is asked back first, and Windows can refuse that.
    /// The refusal left Cleanup as an exception: the hover timer was not disposed, the DWM thumbnail not
    /// unregistered, and the menu's count stayed up (so nothing grew again). Now the rest is done whatever the
    /// go-back does, and a window that is gone is not asked back by the next menu.</summary>
    [Fact]
    public void AWindowThatClosesWhileItRefusesToGoBack_IsStillCleanedUp_AndTakesItsMenuCountAway() => Sta.Run(() =>
    {
        var closing = Watched();
        var other = Watched(B, 900, 300);
        try
        {
            closing.SetHoverScale(1.5);
            closing.PointerOn();                                         // a hover wait begins …
            closing.PointerOff();                                        // … and is stopped; its timer is still the window's
            Assert.NotNull(HoverWait(closing));
            closing.SetAlertScale(2.0);
            closing.Refuses = true;
            closing.NoteMenu(true);                                      // its menu opens; Windows refuses the go-back
            Assert.True(closing.IsAlertEnlarged);
            Assert.True(ThumbnailWindow.MenuOpen);

            closing.Cleanup();                                           // its client closes: nothing is thrown …
            Assert.Null(HoverWait(closing));                             // … the timer is gone …
            Assert.False(ThumbnailWindow.MenuOpen);                      // … and so is the menu's count
            int asked = closing.Moves;
            other.NoteMenu(true);                                        // the next menu asks nothing of a window that is gone
            Assert.Equal(asked, closing.Moves);
        }
        finally
        {
            closing.Refuses = false;
            other.NoteMenu(false);
            closing.NoteMenu(false);
            closing.Cleanup();
            other.Cleanup();
            closing.Dispose();
            other.Dispose();
        }
    });

    /// <summary>RD-m3: a move that Windows IGNORES without a word (nothing throws, the window stays as it stands).
    /// The window noted the move as done all the same: after an ignored go-back it counted as "not enlarged" and
    /// answered Left, Top, Width and Height with its ENLARGED bounds, which the next save would have written into
    /// the layout; after an ignored growth it answered with a place it never stood on. Now a move that changed
    /// nothing changes no note: the window is still what it was, and what the manager reads is still its own place.</summary>
    [Fact]
    public void AMoveThatWindowsIgnoresWithoutAWord_ChangesNoNote_AndNothingOfTheEnlargementCanBeSaved() => Sta.Run(() =>
    {
        var own = new Rectangle(500, 300, 200, 120);
        var grown = new Rectangle(400, 240, 400, 240);
        using var desk = new Desk();
        var a = desk.Add(A);
        desk.Alert(0, A);
        desk.Tick(0.05);
        Assert.Equal(grown, Real(a));

        a.Ignores = true;
        desk.Tick(5);                                                    // its time is over, and Windows ignores the go-back
        Assert.Equal(grown, Real(a));
        Assert.True(a.IsAlertEnlarged);                                  // it still stands enlarged, and says so
        Assert.Equal(own, Seen(a));                                      // what the manager reads (and saves) is its own place
        desk.Sweep();                                                    // the watchdog asks again: still ignored, nothing lost
        Assert.True(a.IsAlertEnlarged);
        Assert.Equal(own, Seen(a));
        a.Ignores = false;
        desk.Sweep();                                                    // Windows lets it again
        Assert.False(a.IsAlertEnlarged);
        Assert.Equal(own, Real(a));

        a.Ignores = true;                                                // a growth that is ignored leaves it not enlarged, where it stands
        desk.Alert(20, A);
        desk.Tick(20.05);
        Assert.False(a.IsAlertEnlarged);
        Assert.Equal(own, Real(a));
        Assert.Equal(own, Seen(a));
        a.Ignores = false;
        desk.Tick(25);
        Assert.Equal(own, Real(a));

        desk.Alert(30, A);                                               // and a move of an enlarged one that is ignored
        desk.Tick(30.05);
        Assert.Equal(grown, Real(a));
        a.Ignores = true;
        a.MoveTo(0, 0);                                                  // Reset positions: the window does not move
        Assert.Equal(grown, Real(a));
        Assert.True(a.IsAlertEnlarged);
        Assert.Equal(own, Seen(a));                                      // so its own place is where it was
        a.Ignores = false;
        desk.Tick(35);
        Assert.Equal(own, Real(a));
        Assert.Empty(desk.Reported);
    });

    /// <summary>T6-I2 and T6-m10: an enlarged thumbnail is raised above its neighbours when it grows, and again
    /// whenever the manager has raised every thumbnail (RaiseWhileEnlarged), because the neighbours raised behind
    /// it in such a loop covered most of what the enlargement had added. Only while the thumbnails are in the
    /// topmost band, where raising them is what the player chose ("always on top"), and not while raising is held
    /// off because the settings window is in front. One that is not enlarged is never raised by this.</summary>
    [Fact]
    public void AnEnlargedThumbnail_IsRaisedWhenItGrows_AndAgainOnTheManagersWord_OnlyInTheTopmostBand_AndNotWhileRaisingIsHeldOff() => Sta.Run(() =>
    {
        bool heldOff = false;
        using var thumb = Watched();
        thumb.RaiseSuppressed = () => heldOff;
        thumb.RaiseWhileEnlarged();                                      // not enlarged: nothing to raise
        Assert.Equal(0, thumb.Raises);

        thumb.SetAlertScale(2.0);                                        // "always on top" is off: it grows where it stands among the windows
        Assert.True(thumb.IsAlertEnlarged);
        thumb.RaiseWhileEnlarged();
        Assert.Equal(0, thumb.Raises);
        thumb.SetAlertScale(1.0);

        thumb.Topmost = true;
        thumb.RaiseWhileEnlarged();                                      // topmost, at its own size: still nothing
        Assert.Equal(0, thumb.Raises);
        thumb.SetAlertScale(2.0);                                        // growing raises it
        Assert.Equal(1, thumb.Raises);
        thumb.RaiseWhileEnlarged();                                      // and so does the manager, behind each of its own raises
        Assert.Equal(2, thumb.Raises);

        heldOff = true;                                                  // the settings window is in front
        thumb.RaiseWhileEnlarged();
        Assert.Equal(2, thumb.Raises);
        thumb.SetAlertScale(1.0);
        thumb.SetAlertScale(2.0);                                        // an alert meanwhile: enlarged, and not raised over the settings window
        Assert.True(thumb.IsAlertEnlarged);
        Assert.Equal(2, thumb.Raises);

        heldOff = false;
        thumb.RaiseWhileEnlarged();
        Assert.Equal(3, thumb.Raises);
        thumb.SetAlertScale(1.0);
        thumb.RaiseWhileEnlarged();                                      // back at its own size
        Assert.Equal(3, thumb.Raises);

        using var free = Watched();                                      // nobody set the question: raising is not held off
        free.Topmost = true;
        free.SetAlertScale(2.0);
        Assert.Equal(1, free.Raises);
    });

    /// <summary>T6-m6: a move while a thumbnail is enlarged (Reset positions, a layout preset, snapping, drag-all)
    /// is a move of its own place, and the enlarged window is fitted to the monitor again around the new place. It
    /// kept its offset before, and stood partly off the monitor until it went back.</summary>
    [Fact]
    public void MovedWhileEnlarged_ItIsFittedToTheMonitorAgain() => Sta.Run(() =>
    {
        using var thumb = Thumb(700, 500, 280, 180);
        thumb.SetAlertScale(2.0);
        Assert.Equal(new Rectangle(560, 410, 560, 360), Real(thumb));

        thumb.Resize(280, 180);                                          // Reset positions: the size, then the place
        thumb.MoveTo(20, 20);
        Assert.Equal(new Rectangle(20, 20, 280, 180), Seen(thumb));
        Assert.Equal(new Rectangle(0, 0, 560, 360), Real(thumb));        // moved back inside, not at -120, -70
        Assert.True(thumb.IsAlertEnlarged);

        thumb.Left = 1630;                                               // snapping and drag-all set the two one by one
        Assert.True(Monitor.Contains(Real(thumb)));
        thumb.Top = 850;
        Assert.Equal(new Rectangle(1630, 850, 280, 180), Seen(thumb));
        Assert.Equal(AlertEnlarge.Place(new Rectangle(1630, 850, 280, 180), 2.0, Monitor), Real(thumb));
        Assert.True(Monitor.Contains(Real(thumb)));

        thumb.SetAlertScale(1.0);
        Assert.Equal(new Rectangle(1630, 850, 280, 180), Real(thumb));   // and back to exactly where it was put

        // A place with no room to grow (a monitor no larger than the thumbnail): it stands there at its own size.
        using var small = new ThumbnailWindow { WorkAreaFor = own => own.Left >= 2000 ? new Rectangle(2000, 0, 280, 180) : Monitor };
        small.Initialize(IntPtr.Zero, A, 280, 180, 500, 300);
        small.SetAlertScale(2.0);
        Assert.True(small.IsAlertEnlarged);
        small.MoveTo(2000, 0);
        Assert.False(small.IsAlertEnlarged);
        Assert.Equal(new Rectangle(2000, 0, 280, 180), Real(small));
        Assert.Equal(Real(small), Seen(small));
    });

    /// <summary>T6-m7: a width or a height written to an enlarged thumbnail is the thumbnail's own (as a size from
    /// Resize is): it is not lost when the thumbnail goes back. No caller writes them today.</summary>
    [Fact]
    public void AWidthOrHeightWrittenWhileEnlarged_IsTheThumbnailsOwn_AndIsKeptWhenItGoesBack() => Sta.Run(() =>
    {
        using var thumb = Thumb();
        thumb.SetAlertScale(2.0);
        thumb.Width = 320;
        Assert.Equal(new Rectangle(500, 300, 320, 120), Seen(thumb));    // RD-m5: only the width was written: its own height stays
        thumb.Height = 200;
        Assert.Equal(new Rectangle(500, 300, 320, 200), Seen(thumb));
        Assert.True(thumb.IsAlertEnlarged);
        Assert.Equal(AlertEnlarge.Place(new Rectangle(500, 300, 320, 200), 2.0, Monitor), Real(thumb));
        thumb.SetAlertScale(1.0);
        Assert.Equal(new Rectangle(500, 300, 320, 200), Real(thumb));

        thumb.Width = 240;                                               // at its own size: as it always was
        thumb.Height = 150;
        Assert.Equal(new Rectangle(500, 300, 240, 150), Real(thumb));
    });

    /// <summary>T6-m12: the click diagnostic of issue #95 exists to show a window that covers its neighbours. While a
    /// thumbnail is enlarged that is exactly what it does, so the line names where the window really stands, says
    /// that this is the enlarged window, and names its own place too. Not enlarged: the line as it always was.</summary>
    [Fact]
    public void TheClickDiagnostic_NamesWhereTheWindowReallyStands() => Sta.Run(() =>
    {
        using var thumb = Thumb();
        Assert.Equal("500,300,200x120", ThumbnailManager.ClickRect(thumb));
        thumb.SetAlertScale(2.0);
        var enlarged = ThumbnailManager.ClickRect(thumb);
        Assert.StartsWith("400,240,400x240 ", enlarged);
        Assert.Contains("enlarged", enlarged);
        Assert.EndsWith("500,300,200x120)", enlarged);
        thumb.SetAlertScale(1.0);
        Assert.Equal("500,300,200x120", ThumbnailManager.ClickRect(thumb));
    });

    private static System.Windows.Forms.Timer? HoverWait(ThumbnailWindow thumb) =>
        (System.Windows.Forms.Timer?)typeof(ThumbnailWindow).GetField("_hoverTimer", Hidden)!.GetValue(thumb);

    /// <summary>Lets a WinForms timer's time be over, in the place of the 100 ms no test waits for.</summary>
    private static void Elapse(System.Windows.Forms.Timer timer) =>
        typeof(System.Windows.Forms.Timer).GetMethod("OnTick", Hidden)!.Invoke(timer, new object[] { EventArgs.Empty });

    /// <summary>T6-m13: the hover zoom is held off while a thumbnail is enlarged for an alert. When the time ended
    /// with the pointer still on the thumbnail, the thumbnail went to its own size and did not zoom until the
    /// pointer left and came back. Now the go-back says "the pointer is here" once more, and the hover zoom begins
    /// as when the pointer comes.</summary>
    [Fact]
    public void WhenItsTimeEndsUnderThePointer_TheHoverZoomTakesOver_AsIfThePointerHadJustCome() => Sta.Run(() =>
    {
        var thumb = Watched();
        var away = Watched(B, 900, 300);
        try
        {
            thumb.SetHoverScale(1.5);
            thumb.SetAlertScale(2.0);
            thumb.PointerOn();                                           // onto an enlarged one: it stays so, and no hover zoom on top of it
            Assert.Null(HoverWait(thumb));
            Assert.Equal(new Rectangle(400, 240, 400, 240), Real(thumb));

            thumb.SetAlertScale(1.0);                                    // its time is over; the pointer still rests on it
            Assert.Equal(new Rectangle(500, 300, 200, 120), Real(thumb));
            var wait = HoverWait(thumb);
            Assert.True(wait is { Enabled: true }, "the hover zoom's wait begins when the thumbnail goes back under the pointer");
            Elapse(wait!);
            Assert.Equal(new Rectangle(450, 270, 300, 180), Real(thumb));    // 150 % around its middle: the hover zoom has it
            thumb.PointerOff();
            Assert.Equal(new Rectangle(500, 300, 200, 120), Real(thumb));

            away.SetHoverScale(1.5);                                     // the pointer is not on this one
            away.SetAlertScale(2.0);
            away.SetAlertScale(1.0);
            Assert.Null(HoverWait(away));
        }
        finally
        {
            thumb.Cleanup();
            away.Cleanup();
            thumb.Dispose();
            away.Dispose();
        }
    });

    /// <summary>IDEAS P96: the pointer's hover zoom puts the window at 150 % around its middle (the zoom happens when
    /// the hover timer's time is over; no test waits for it). Said here without the wait.</summary>
    private static void ZoomedByThePointer(Probe thumb)
    {
        thumb.SetHoverScale(1.5);
        thumb.PointerOn();
        var wait = HoverWait(thumb);
        Assert.True(wait is { Enabled: true }, "the hover zoom's wait begins when the pointer comes");
        Elapse(wait!);
    }

    /// <summary>IDEAS P96: while the pointer's zoom has a thumbnail, the four are its own place and size, as they are
    /// while it is enlarged for an alert. The window itself (Bounds) is the larger one.</summary>
    [Fact]
    public void HoverZoomed_ReportsItsOwnPlaceAndSize() => Sta.Run(() =>
    {
        var thumb = Watched();
        try
        {
            ZoomedByThePointer(thumb);
            Assert.Equal(new Rectangle(450, 270, 300, 180), Real(thumb));    // the window: 150 % around its middle
            Assert.Equal(200, (int)thumb.Width);
            Assert.Equal(120, (int)thumb.Height);
            Assert.Equal(500, (int)thumb.Left);
            Assert.Equal(300, (int)thumb.Top);
            Assert.True(thumb.Bounds.Width > (int)thumb.Width);
            thumb.PointerOff();
            Assert.Equal(new Rectangle(500, 300, 200, 120), Seen(thumb));
            Assert.Equal(Seen(thumb), Real(thumb));                          // not zoomed: the same as it always was
        }
        finally { thumb.Cleanup(); thumb.Dispose(); }
    });

    /// <summary>IDEAS P96: the zoom and the go-back are exact, also for sizes that do not halve evenly: nothing
    /// drifts however often the pointer comes and goes. The go-back reads the window's own size, not the shim.</summary>
    [Fact]
    public void UnHover_ReturnsToTheExactRestingBounds() => Sta.Run(() =>
    {
        var thumb = Watched(A, 501, 301, 201, 121);
        try
        {
            for (int round = 0; round < 3; round++)
            {
                ZoomedByThePointer(thumb);
                Assert.NotEqual(new Rectangle(501, 301, 201, 121), Real(thumb));
                Assert.Equal(new Rectangle(501, 301, 201, 121), Seen(thumb));
                thumb.PointerOff();
                Assert.Equal(new Rectangle(501, 301, 201, 121), Real(thumb));
                Assert.Equal(new Rectangle(501, 301, 201, 121), Seen(thumb));
            }
        }
        finally { thumb.Cleanup(); thumb.Dispose(); }
    });

    /// <summary>IDEAS P96: a save while the pointer's zoom has a thumbnail wrote the zoomed size and its corner. The
    /// manager's snapshot of the live layout (the place a save reads the four from) now has the resting ones.</summary>
    [Fact]
    public void ASettingsSaveWhileZoomed_WritesTheRestingSize() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var manager = new ThumbnailManager(new WindowDiscoveryService(), t.Service);
        var thumb = Watched();
        try
        {
            var thumbnails = (ConcurrentDictionary<IntPtr, ThumbnailWindow>)typeof(ThumbnailManager).GetField("_thumbnails", Hidden)!.GetValue(manager)!;
            thumbnails[(IntPtr)1001] = thumb;
            ZoomedByThePointer(thumb);
            Assert.Equal(new Rectangle(450, 270, 300, 180), Real(thumb));

            var snap = (Dictionary<string, ThumbnailRect>)typeof(ThumbnailManager).GetMethod("CaptureLiveLayout", Hidden)!.Invoke(manager, null)!;
            var saved = snap[A];
            Assert.Equal((500, 300, 200, 120), ((int)saved.X, (int)saved.Y, (int)saved.Width, (int)saved.Height));

            // and the window's own save (a drag or a resize that ends), which reads the same four
            (int X, int Y, int W, int H)? said = null;
            thumb.PositionChanged += (_, x, y, w, h) => said = (x, y, w, h);
            typeof(ThumbnailWindow).GetMethod("SavePosition", Hidden)!.Invoke(thumb, null);
            Assert.Equal((500, 300, 200, 120), said);
        }
        finally { thumb.Cleanup(); thumb.Dispose(); t.Service.Dispose(); }
    });

    /// <summary>IDEAS P96: a size or a place written to a zoomed thumbnail ends the zoom first and is then the
    /// thumbnail's own: the window ends at the written size, not the zoomed one plus or minus an offset.</summary>
    [Fact]
    public void ASetWidthWhileZoomed_ResizesTheThumbnail() => Sta.Run(() =>
    {
        // One thumbnail for each write: the shims write the window and leave the resting size the manager set (Resize)
        // as it was, so a second zoom of the same one would go back to that.
        void Zoomed(Action<Probe> write, Rectangle expected)
        {
            var thumb = Watched();
            try
            {
                ZoomedByThePointer(thumb);
                write(thumb);
                Assert.Equal(expected, Real(thumb));
                Assert.Equal(expected, Seen(thumb));
                thumb.PointerOff();
                Assert.Equal(expected, Real(thumb));
            }
            finally { thumb.Cleanup(); thumb.Dispose(); }
        }

        Zoomed(t => t.Width = 240, new Rectangle(500, 300, 240, 120));
        Zoomed(t => t.Height = 150, new Rectangle(500, 300, 200, 150));
        Zoomed(t => { t.Left = 520; t.Top = 330; }, new Rectangle(520, 330, 200, 120));
    });

    /// <summary>What the window does around its menu, at a click and for its raise, read: no test shows a menu or
    /// reads the pointer. The count goes up BEFORE the menu is shown and comes down when it has closed, when it
    /// did not open, and when showing it failed; the stray-click guard of issue #95 asks about the thumbnail's own
    /// place while it is enlarged (T6-m8: the enlarged bounds are four times the area, and the part that grew
    /// takes no click); and the raise is the window's own BringToFront, which is raw SetWindowPos without
    /// activation: the code of the enlargement sets no topmost flag, activates nothing and takes no focus.</summary>
    [Fact]
    public void TheWindow_CountsItsMenuBeforeItIsShown_GuardsAClickByItsOwnPlace_AndRaisesItselfWithoutATopmostFlagOrAFocus()
    {
        var code = File.ReadAllText(RepoPaths.File("Views", "ThumbnailWindow.cs")).Replace("\r\n", "\n");
        string Body(string start, string end) => code[code.IndexOf(start, StringComparison.Ordinal)..code.IndexOf(end, code.IndexOf(start, StringComparison.Ordinal), StringComparison.Ordinal)];

        var show = Body("private void ShowContextMenu()", "private bool _cycleExcluded;");
        int counted = show.IndexOf("NoteMenu(true);", StringComparison.Ordinal);
        int shown = show.IndexOf("_menu.Strip.Show(Cursor.Position);", StringComparison.Ordinal);
        Assert.True(counted > 0 && shown > counted, "the menu is counted before it is shown");
        int hooked = show.IndexOf("_menu.Strip.Closed += OnMenuClosed;", StringComparison.Ordinal);
        Assert.True(hooked > 0 && hooked < shown, "its closing is listened for before it is shown");
        Assert.True(show.IndexOf("if (!_menu.Strip.Visible) NoteMenu(false);", StringComparison.Ordinal) > shown, "a menu that did not open is not counted");
        Assert.True(show.IndexOf("NoteMenu(false);", show.IndexOf("catch (Exception ex)", StringComparison.Ordinal), StringComparison.Ordinal) > 0,
            "a menu that failed to show is not counted");
        Assert.Contains("private void OnMenuClosed(object? sender, ToolStripDropDownClosedEventArgs e) => NoteMenu(false);", code);

        Assert.Contains("if (!(_alertGrown ? OwnPlace() : base.Bounds).Contains(Cursor.Position))", Body("private void OnLeftButtonUp()", "private void DragTick("));

        Assert.Contains("protected virtual void RaiseAboveNeighbours() => BringToFront();", code);
        var enlarge = Body("Enlarged for an alert (IDEAS #13)", "private void OnRightButtonDown()");
        foreach (var never in new[] { "TopMost", "Topmost =", "User32.", ".Activate(", "Focus(", "SetForegroundWindow" })
            Assert.DoesNotContain(never, enlarge);
    }

    /// <summary>The manager's side of T6-I2, T6-m10 and T6-m12, read (a real raise needs real windows): behind each
    /// of the five loops that raise every thumbnail, second thumbnail and stat window, the enlarged thumbnails are
    /// raised again, through the window's own word; each main thumbnail is handed the manager's "raising is held
    /// off"; and the click diagnostic writes the rectangle the test above pins.</summary>
    [Fact]
    public void TheManager_RaisesTheEnlargedThumbnailsAgain_BehindEachLoopThatRaisesThemAll()
    {
        var manager = File.ReadAllText(RepoPaths.File("Services", "ThumbnailManager.cs")).Replace("\r\n", "\n");
        var behind = manager.Split("sw.BringToFront();");
        Assert.Equal(6, behind.Length);                                  // five loops end with the stat windows' raise
        foreach (var part in behind.Skip(1))
            Assert.StartsWith("RaiseEnlargedAgain();", part.TrimStart());
        Assert.Contains("private void RaiseEnlargedAgain()\n    {\n", manager);
        Assert.Contains("\n        foreach (var (_, thumb) in _thumbnails) thumb.RaiseWhileEnlarged();\n    }", manager);   // behind FY-m4's one read
        Assert.Contains("thumbWindow.RaiseSuppressed = () => _suppressTopmost;", manager);
        Assert.Contains("$\"rect={ClickRect(thumb)}\");", manager);
    }

    /// <summary>What can't be run without a mouse or a window handle is read: the window goes back before a drag
    /// begins and asks again when it ends and when the pointer leaves; the hover zoom leaves an enlarged thumbnail
    /// alone; the message loop lets only the thumbnail's own place take the mouse; and what a finished drag hands
    /// the manager is the thumbnail's own place.</summary>
    [Fact]
    public void TheWindow_GoesBackBeforeADrag_AsksAgainAfterIt_AndLetsOnlyItsOwnPlaceTakeTheMouse()
    {
        var code = File.ReadAllText(RepoPaths.File("Views", "ThumbnailWindow.cs")).Replace("\r\n", "\n");
        string Body(string start, string end) => code[code.IndexOf(start, StringComparison.Ordinal)..code.IndexOf(end, code.IndexOf(start, StringComparison.Ordinal), StringComparison.Ordinal)];

        // Each of these holds an ORDER (T6-I4): the same lines in another order compile and do the wrong thing.
        static void InOrder(string body, string what, params string[] lines)
        {
            int at = 0;
            foreach (var line in lines)
            {
                int found = body.IndexOf(line, at, StringComparison.Ordinal);
                Assert.True(found >= 0, what + ": \"" + line + "\" is missing, or stands before the line it must follow");
                at = found + line.Length;
            }
        }

        // The press: the hover zoom ends, the thumbnail goes back to its own size, and only then is the drag's start
        // taken (a start taken from the enlarged window would move the thumbnail by the enlargement's offset).
        InOrder(Body("private void OnRightButtonDown()", "private void OnRightButtonUp()"), "a drag starts from the thumbnail's own place",
            "UnHover();", "ShrinkFromAlert();", "_dragStartLeft = base.Left;", "_dragStartTop = base.Top;", "_dragMode = DragMode.Drag;");
        // The end of a drag: it is no drag any more, the place the window was dragged to is taken, and then it is asked.
        InOrder(Body("private void StopDrag()", "private void SavePosition()"), "a drag ends before the thumbnail is asked again",
            "_dragMode = DragMode.None;", "base.Left = rect.Left;", "base.Top = rect.Top;", "FollowAlertScale();");
        // The pointer leaves: it is not on the thumbnail any more, the hover zoom ends, and then it is asked.
        InOrder(Body("protected override void OnMouseLeave(", "private void RegisterDwmThumbnail()"), "the pointer is gone and the hover zoom ended before the thumbnail is asked again",
            "_isMouseOver = false;", "UnHover();", "FollowAlertScale();");
        // A new size: an enlarged thumbnail goes back, takes it, and is asked again.
        InOrder(Body("public new void Resize(int width, int height)", "public void MoveTo(int x, int y)"), "a new size is the thumbnail's own",
            "if (enlarged) ShrinkFromAlert();", "_baseWidth = width;", "_baseHeight = height;", "if (enlarged) FollowAlertScale();");
        // A window that closes: asked back before the drag is ended (T6-m2).
        InOrder(Body("public void Cleanup()", "_hoverTimer?.Stop();"), "a closing window is asked back first", "_alertScale = 1.0;", "StopDrag();");
        // And the guard that makes "back to your own size" safe to say to a thumbnail that is not enlarged.
        InOrder(Body("private void ShrinkFromAlert()", "private void OnRightButtonDown()"), "going back is done once",
            "if (!_alertGrown) return;", "var own = OwnPlace();", "base.SetBounds(own.Left, own.Top, own.Width, own.Height);", "_alertGrown = false;");
        var enter = Body("protected override void OnMouseEnter(", "protected override void OnMouseLeave(");
        Assert.Contains("if (_hoverScale <= 1.0 || _dragMode != DragMode.None || _alertGrown) return;", enter);
        Assert.Contains("if (!_isMouseOver || _alertGrown) return;", enter);
        Assert.Contains("AlertEnlarge.Wanted(_alertScale, _dragMode != DragMode.None, _isHovered, _isMouseOver, _alertGrown)", code);

        var loop = Body("protected override void WndProc(ref Message m)", "public void EnsureHoverStateValid()");
        Assert.Contains("case WM_NCHITTEST:", loop);
        Assert.Contains("if (_alertGrown && !AlertEnlarge.InOwnPlace(OwnPlace(),", loop);
        Assert.Contains("private const int WM_NCHITTEST = 0x0084;", code);
        Assert.Contains("private const int HTTRANSPARENT = -1;", code);
        Assert.Contains("PositionChanged?.Invoke(this, (int)Left, (int)Top, (int)Width, (int)Height);", code);
    }

    /// <summary>The manager asks on the timer the border flash runs on, pays one read while nothing is enlarged,
    /// leaves the tray menu alone, and tells only a character's main thumbnail. Read: a real tick needs real
    /// windows.</summary>
    [Fact]
    public void OnlyTheMainThumbnail_IsTold_OnTheFlashTimer_BehindOneCheapTest()
    {
        var manager = File.ReadAllText(RepoPaths.File("Services", "ThumbnailManager.cs")).Replace("\r\n", "\n");
        Assert.Contains("public AlertEnlarge Enlarge { get; } = new();", manager);
        Assert.Contains("_flashTimer.Tick += (_, _) => { using var op = StallWatch.Op(\"alert flash\"); FlashAlertTick(); EnlargeTick(); };", manager);
        int tick = manager.IndexOf("private void EnlargeTick()", StringComparison.Ordinal);
        var body = manager[tick..manager.IndexOf("\n    }", tick, StringComparison.Ordinal)];
        // FX-m2: the tray's menu no longer pauses the tick: it is counted among the app's menus (ThumbnailWindow.MenuOpen).
        Assert.Contains("\n        if (!Enlarge.Any) return;\n", body);
        Assert.DoesNotContain("_trayMenuOpen", body);
        // What it hands the tick (ThumbnailManager.TellEnlarged, which the tests above run): the clock in UTC, as
        // an alert's time is, and the manager's own two lookups, which both find a character whatever its case
        // (T6-m5: the thumbnail was looked up by an exact match, so an alert that named its character in another
        // case than the window's title never enlarged anything).
        Assert.Contains("TellEnlarged(Enlarge, DateTime.UtcNow, _settings.Settings, GetHwndForCharacter, Interop.User32.GetForegroundWindow,", body);
        Assert.Contains(" GetThumbnailForCharacter, ", body);
        // RD-m1: and whether a thumbnail's right-click menu is open, as the window counts it. The tick that the
        // tests run is handed it by the tests; the real one must not hand "no menu" for ever.
        Assert.Contains(" GetThumbnailForCharacter, ThumbnailWindow.MenuOpen, ReportEnlarge);", body);
        Assert.DoesNotContain("FindThumbnailByCharacter", body);
        Assert.DoesNotContain("_secondaryThumbnails", body);
        Assert.Contains("_alertWays.Add(_thumbnailManager.Enlarge);", File.ReadAllText(RepoPaths.File("App.xaml.cs")));
    }

    /// <summary>The manager's two lookups by name, run on a manager that is built and never started: both find a
    /// character whatever the case of its name, and a name nobody carries finds nothing.</summary>
    [Fact]
    public void TheManagersTwoLookups_FindACharacterWhateverTheCaseOfItsName() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var manager = new ThumbnailManager(new WindowDiscoveryService(), t.Service);
        var thumb = Watched();
        try
        {
            var thumbnails = (ConcurrentDictionary<IntPtr, ThumbnailWindow>)typeof(ThumbnailManager).GetField("_thumbnails", Hidden)!.GetValue(manager)!;
            thumbnails[(IntPtr)1001] = thumb;
            Assert.Same(thumb, manager.GetThumbnailForCharacter(A));
            Assert.Same(thumb, manager.GetThumbnailForCharacter(A.ToUpperInvariant()));
            Assert.Equal((IntPtr)1001, manager.GetHwndForCharacter(A.ToLowerInvariant()));
            Assert.Null(manager.GetThumbnailForCharacter(B));
            Assert.Equal(IntPtr.Zero, manager.GetHwndForCharacter(B));
        }
        finally { thumb.Cleanup(); thumb.Dispose(); t.Service.Dispose(); }
    });

    /// <summary>The two places of the manager that need a real client to run, read: a title change in which the
    /// character left puts the thumbnail back at once (the same name in another spelling keeps it), and every focus
    /// sweep runs the watchdog beside the hover zoom's (T6-C1) and the look that heals the count of open menus
    /// (RD-m4), in ONE walk over the thumbnails (FY-m4). Read without the lines that are only a comment (FX-m9): a
    /// call that is commented out is no call. And behind every raise loop, the enlarged ones are raised again only
    /// when one is enlarged (FY-m4: one read while none is).</summary>
    [Fact]
    public void TheManager_PutsAThumbnailBackWhenItsCharacterLeaves_AndRunsTheWatchdogAtEverySweep()
    {
        var manager = SourceText.Code("Services", "ThumbnailManager.cs");
        string Body(string start, string end) => manager[manager.IndexOf(start, StringComparison.Ordinal)..manager.IndexOf(end, manager.IndexOf(start, StringComparison.Ordinal), StringComparison.Ordinal)];

        Assert.Contains("\n                if (CharacterLeft(oldChar, window.CharacterName)) thumbWindow.SetAlertScale(1.0);\n",
            Body("private void OnWindowTitleChanged(", "private bool IsCharacterUserHidden("));

        var sweep = Body("private void UpdateActiveBorders()", "var fgHwnd = Interop.User32.GetForegroundWindow();");
        Assert.Contains("\n        foreach (var (_, t) in _thumbnails)\n        {\n            t.EnsureHoverStateValid();\n" +
            "            t.EnsureMenuStateValid();\n            PutBackUnheld(Enlarge, t, ReportEnlarge);\n        }\n", sweep);
        Assert.Equal(1, sweep.Split("in _thumbnails").Length - 1);       // one walk, and no other

        var again = Body("    private void RaiseEnlargedAgain()", "\n    }\n");
        Assert.Contains("\n        if (!ThumbnailWindow.AnyEnlarged) return;", again);
        Assert.True(again.IndexOf("if (!ThumbnailWindow.AnyEnlarged) return;", StringComparison.Ordinal)
            < again.IndexOf("\n        foreach (var (_, thumb) in _thumbnails) thumb.RaiseWhileEnlarged();", StringComparison.Ordinal), "asked before the walk");
    }

    /// <summary>FY-m4: what the raise loops ask first. True exactly while a thumbnail stands enlarged for an alert.</summary>
    [Fact]
    public void AnyEnlarged_IsTrueExactlyWhileAThumbnailStandsEnlarged() => Sta.Run(() =>
    {
        // The list is the windows' own, for the whole process: a thumbnail of an earlier test that was disposed while
        // enlarged may still stand in it. It is set aside for this test and put back behind it.
        var listed = (List<ThumbnailWindow>)typeof(ThumbnailWindow).GetField("_enlargedNow", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        var earlier = listed.ToList();
        listed.Clear();
        try
        {
            using var thumb = Thumb();
            Assert.False(ThumbnailWindow.AnyEnlarged);
            thumb.SetAlertScale(2.0);
            Assert.True(thumb.IsAlertEnlarged);
            Assert.True(ThumbnailWindow.AnyEnlarged);
            thumb.SetAlertScale(1.0);
            Assert.False(ThumbnailWindow.AnyEnlarged);
        }
        finally
        {
            listed.Clear();
            listed.AddRange(earlier);
        }
    });

    /// <summary>FX-m1, FX-m2, read: App counts the tray's menu among the app's menus as it opens and when it has
    /// closed; the hub counts a toast's menu before it is shown and when it has closed; and every focus sweep heals
    /// the count of these menus BEFORE the tray's pause (a lost "closed" of the tray's menu holds that pause too).
    /// Roads (e) and (f) run what the counts do.</summary>
    [Fact]
    public void App_CountsTheTrayMenu_AndTheSweepHealsTheAppsMenus()
    {
        var app = SourceText.Code("App.xaml.cs");
        Assert.Contains("\n        var counted = new ThumbnailWindow.AppMenu(() => menu.Visible);\n", app);
        Assert.Contains("\n            _thumbnailManager?.SetTrayMenuOpen(true);\n            counted.Note(true);\n", app);
        Assert.Contains("\n            _thumbnailManager?.SetTrayMenuOpen(false);\n            counted.Note(false);\n", app);

        var hub = SourceText.Code("Views", "AlertHub.cs");
        Assert.Contains("\n            var menu = MenuFor(toast);\n            _toastMenuCounted?.Note(true);", hub);
        Assert.Contains("\n                counted?.Note(false);\n                toast.Resume();\n", hub);

        var manager = SourceText.Code("Services", "ThumbnailManager.cs");
        int sweep = manager.IndexOf("    private void UpdateActiveBorders()", StringComparison.Ordinal);
        int heal = manager.IndexOf("\n        ThumbnailWindow.AppMenu.EnsureStatesValid();\n", sweep, StringComparison.Ordinal);
        int pause = manager.IndexOf("\n        if (_trayMenuOpen)\n            return;\n", sweep, StringComparison.Ordinal);
        Assert.True(sweep > 0 && heal > sweep && pause > heal, "the sweep heals the app's menus before the tray's pause");
    }

    // ── the help ─────────────────────────────────────────────────────────────

    /// <summary>The help says what is true of an enlarged thumbnail, in every language, and names what it points at
    /// by that language's own title. The part that grew takes no click (so a player who clicks the big picture must
    /// be told where to click); it stands above its neighbours only while the thumbnails are kept on top, which are
    /// two cards of the Visibility page; for a minimised client and with still thumbnails the picture is a
    /// snapshot; and do not disturb, which holds the sounds and the voice, does not hold the thumbnail.</summary>
    [Fact]
    public void TheHelp_NamesTheCardsThatKeepItOnTop_TheStillPicture_AndDoNotDisturb_InEveryLanguage()
    {
        const string key = "L.Help.alerts.look.enlarge.Body";
        var english = TestStrings.English()[key];
        foreach (var lang in new[] { "en" }.Concat(LocalizationConsistencyTests.Languages))
        {
            var strings = TestStrings.Load(lang);
            var body = strings[key];
            foreach (var card in new[]
                     {
                         "L.S.alerts.look.enlarge", "L.S.alerts.look.enlargeFrom", "L.S.alerts.look.enlargePercent", "L.S.alerts.look.enlargeSeconds",
                         "L.S.thumbs.visibility.alwaysOnTop", "L.S.thumbs.visibility.aboveClients", "L.S.perf.gpu.static",
                     })
                Assert.True(body.Contains("**" + strings[card] + "**", StringComparison.Ordinal), lang + ": " + card + " is not named by its title");
            Assert.True(body.Contains(strings["L.S.Sec.alerts.sounds.dnd"], StringComparison.OrdinalIgnoreCase), lang + ": do not disturb is not named");
            Assert.True(Regex.Matches(english, @"\*\*").Count == Regex.Matches(body, @"\*\*").Count, lang + ": bold marks");
            Assert.True(english.Count(c => c == '\n') == body.Count(c => c == '\n'), lang + ": line breaks");
            var line = File.ReadLines(RepoPaths.File("Resources", $"Strings.{lang}.xaml")).Single(l => l.Contains("x:Key=\"" + key + "\"", StringComparison.Ordinal));
            Assert.True(line.TrimEnd().EndsWith("</sys:String> <!-- draft -->", StringComparison.Ordinal) == (lang != "en"), lang + ": the draft mark");
            if (lang != "en") Assert.True(body != english, lang + ": still English");
        }
    }

    /// <summary>RD-m6, RD-I1 and the re-review of round F (RF-m7, RF-m8), in every language. A click on the part that
    /// grew does not only reach "another thumbnail": it goes to whatever window of MultiPreview lies under it, so
    /// the help names MultiPreview there, in each language (the product's name is the same in all nine). In English,
    /// by key words and never by a whole sentence: the windows it lists, that the thumbnail goes back when its
    /// character logs off, and that the two things the help said wrongly are gone (a thumbnail "under the pointer is
    /// not enlarged": one that is enlarged stays so when the pointer arrives; "reaches another thumbnail ... and
    /// nothing otherwise").</summary>
    [Fact]
    public void TheHelp_SaysWhereAClickOnThePartThatGrewGoes_AndWhenAThumbnailDoesNotGrow_InEveryLanguage()
    {
        const string key = "L.Help.alerts.look.enlarge.Body";
        foreach (var lang in new[] { "en" }.Concat(LocalizationConsistencyTests.Languages))
        {
            var points = TestStrings.Load(lang)[key].Split('\n').Where(l => l.StartsWith("- ", StringComparison.Ordinal)).ToList();
            Assert.True(points.Count == 8, lang + ": the help has " + points.Count + " points");
            Assert.True(points.Count(p => p.Contains("MultiPreview", StringComparison.Ordinal)) == 1, lang + ": one point names MultiPreview's windows, which take the click");
        }
        var english = TestStrings.English()[key].Split('\n').Where(l => l.StartsWith("- ", StringComparison.Ordinal)).ToList();
        var click = english.Single(p => p.Contains("MultiPreview", StringComparison.Ordinal));
        foreach (var window in new[] { "another thumbnail", "second thumbnail", "stats overlay", "crop window" }) Assert.Contains(window, click);
        Assert.DoesNotContain("reaches another thumbnail if one lies under it", click);
        Assert.Contains("logs off", english[1]);
        Assert.DoesNotContain(english, p => p.StartsWith("- The thumbnail under the pointer", StringComparison.Ordinal));
        Assert.Contains("right-click menu", english[6]);                // the point that says when a thumbnail is not enlarged
        Assert.Contains("pointer", english[6]);
    }

    // ── the settings ─────────────────────────────────────────────────────────

    [Fact]
    public void TheFourSettings_HaveTheirDefaults_TheirCards_AndAnOlderFileLoadsThem()
    {
        var s = new AppSettings();
        Assert.Equal((false, 0, 200, 5), (s.EnlargeOnAlert, s.EnlargeOnAlertFrom, s.EnlargeOnAlertPercent, s.EnlargeOnAlertSeconds));
        foreach (var (id, kind, bind) in new[]
                 {
                     ("alerts.look.enlarge", SettingKind.Toggle, "AppSettings.EnlargeOnAlert"),
                     ("alerts.look.enlargeFrom", SettingKind.Choice, "AppSettings.EnlargeOnAlertFrom"),
                     ("alerts.look.enlargePercent", SettingKind.Number, "AppSettings.EnlargeOnAlertPercent"),
                     ("alerts.look.enlargeSeconds", SettingKind.Number, "AppSettings.EnlargeOnAlertSeconds"),
                 })
        {
            var card = SettingsRegistry.Settings.Single(d => d.Id == id);
            Assert.Equal((kind, bind), (card.Kind, card.Binds.Single()));
            Assert.Equal(AlertsPages.LookId, SettingsRegistry.PageOf(id)!.Id);
            Assert.Equal("enlarge", HelpTopics.ForSetting(id)!.Id);
        }
        var percent = SettingsRegistry.Settings.Single(d => d.Id == "alerts.look.enlargePercent");
        Assert.Equal((EnlargeOptions.MinPercent, EnlargeOptions.MaxPercent), ((int)percent.Min!, (int)percent.Max!));
        Assert.Equal(EnlargeOptions.MaxPercent, percent.Get(new AppSettings { EnlargeOnAlertPercent = 100000 }));   // the card shows the number that is used
        Assert.Equal(EnlargeOptions.MinPercent, percent.Get(new AppSettings { EnlargeOnAlertPercent = 5 }));
        Assert.Equal(150, percent.Get(new AppSettings { EnlargeOnAlertPercent = 150 }));
        var seconds = SettingsRegistry.Settings.Single(d => d.Id == "alerts.look.enlargeSeconds");
        Assert.Equal((EnlargeOptions.MinSeconds, EnlargeOptions.MaxSeconds), ((int)seconds.Min!, (int)seconds.Max!));
        Assert.Equal(EnlargeOptions.MaxSeconds, seconds.Get(new AppSettings { EnlargeOnAlertSeconds = 3600 }));     // and so does this one
        Assert.Equal(EnlargeOptions.MinSeconds, seconds.Get(new AppSettings { EnlargeOnAlertSeconds = 0 }));
        Assert.Equal(8, seconds.Get(new AppSettings { EnlargeOnAlertSeconds = 8 }));

        // The switch is always there; the three cards behind it only while it is on.
        Assert.Null(SettingsRegistry.Settings.Single(d => d.Id == "alerts.look.enlarge").ShowIf);
        foreach (var id in new[] { "alerts.look.enlargeFrom", "alerts.look.enlargePercent", "alerts.look.enlargeSeconds" })
        {
            var behind = SettingsRegistry.Settings.Single(d => d.Id == id);
            Assert.False(behind.ShowIf!(new AppSettings()), id + " is shown while the switch is off");
            Assert.True(behind.ShowIf!(new AppSettings { EnlargeOnAlert = true }), id + " is hidden while the switch is on");
        }

        LegacyConfigGuard.ThrowIfPresent();
        using var dir = new TempDir();
        var path = dir.File("EVE MultiPreview.json");
        // #124: EnlargeOnAlert* also live under each profile's Thumbnail Settings; strip every copy for an older file.
        var older = Regex.Replace(SettingsService.Canonical(new AppSettings()),
            "\\s*\"EnlargeOnAlert(?:From|Percent|Seconds)?\": [^\\r\\n,]+,?", "");
        Assert.DoesNotContain("EnlargeOnAlert", older);
        File.WriteAllText(path, older);
        var first = new SettingsService(path);
        first.Load();
        Assert.Equal(new EnlargeOptions(false, 0, 200, 5), EnlargeOptions.Of(first.Settings));
        first.Settings.EnlargeOnAlert = true;
        first.Settings.EnlargeOnAlertFrom = 2;
        first.Settings.EnlargeOnAlertPercent = 150;
        first.Settings.EnlargeOnAlertSeconds = 8;
        first.Save();
        var second = new SettingsService(path);
        second.Load();
        Assert.Equal(new EnlargeOptions(true, 2, 150, 8), EnlargeOptions.Of(second.Settings));
    }
}
