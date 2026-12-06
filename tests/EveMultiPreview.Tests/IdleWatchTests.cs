using System.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #7: which character to tell that it stopped working. Fed what App's log handlers see, with the time
/// handed in.</summary>
public class IdleWatchTests
{
    private const string A = "Fixture Alpha", B = "Fixture Bravo";
    private static readonly DateTime T0 = new(2026, 10, 22, 18, 0, 0, DateTimeKind.Utc);
    private static DateTime M(double minutes) => T0.AddMinutes(minutes);

    private static IdleWatch On() => new() { Enabled = true };
    private static string[] Told(IdleWatch w, double minutes, params string[] loggedIn) =>
        w.Check(M(minutes), loggedIn.Length == 0 ? new[] { A, B } : loggedIn, 5).Select(a => a.Character).ToArray();

    [Fact]
    public void TheDefaults_AndTheRange()
    {
        Assert.Equal(("char_idle", "warning", 2, 120, 5), (IdleWatch.EventKey, IdleWatch.Severity, IdleWatch.MinMinutes, IdleWatch.MaxMinutes, IdleWatch.DefaultMinutes));
        Assert.Equal((5, 2, 120, 5), (IdleWatch.Minutes(new AppSettings()), IdleWatch.Minutes(new AppSettings { IdleAlertMinutes = 0 }),
            IdleWatch.Minutes(new AppSettings { IdleAlertMinutes = 9999 }), IdleWatch.Minutes(null)));
    }

    [Fact]
    public void AQuietCharacter_IsToldAfterTheMinutes_OncePerLull()
    {
        var w = On();
        w.Active(A, M(0));
        Assert.Empty(Told(w, 4.9));
        var told = Assert.Single(w.Check(M(5), new[] { A }, 5));
        Assert.Equal(new IdleAlert(A, "5 min"), told);
        Assert.Empty(Told(w, 20));                                               // once
        w.Active(A, M(21));                                                      // working again: a new lull
        Assert.Equal(new[] { A }, Told(w, 26));
    }

    [Fact]
    public void ACharacterThatDidNothing_IsNeverTold()
    {
        var w = On();
        w.Moved(A, M(0));
        w.Alerted(A, "follow_warp", M(1));
        w.Alerted(A, "mine_module_stopped", M(2));
        Assert.Empty(Told(w, 600));
    }

    [Fact]
    public void AJumpOrAFleetWarp_StartsTheCountAgain()
    {
        var w = On();
        w.Active(A, M(0));
        w.Moved(A, M(4));                                                         // a jump into another system
        Assert.Empty(Told(w, 8.9));
        w.Alerted(A, "regroup", M(8));
        Assert.Empty(Told(w, 12.9));
        Assert.Equal(new[] { A }, Told(w, 13));
    }

    [Fact]
    public void AStopMiningAlreadyTold_IsNotToldAgain()
    {
        var w = On();
        w.Active(A, M(0));
        w.Alerted(A, "mine_asteroid_depleted", M(1));
        Assert.Empty(Told(w, 30));
        w.Active(A, M(31));                                                       // mining again
        Assert.Equal(new[] { A }, Told(w, 36));
        w.Active(B, M(40));
        w.Alerted(B, "mine_cargo_full", M(39));                                   // raised before its last activity: not this lull's
        Assert.Equal(new[] { B }, Told(w, 45));
    }

    [Fact]
    public void ALoggedOutCharacter_IsForgotten_AndStartsUnarmed()
    {
        var w = On();
        w.Active(A, M(0));
        Assert.Empty(Told(w, 1, B));                                              // A has no client now
        Assert.Empty(Told(w, 30, A));                                             // back: not armed until it works
    }

    [Fact]
    public void TheClockSetBack_StartsTheCountAgain()
    {
        var w = On();
        w.Active(A, M(0));
        Assert.Empty(Told(w, -60));
        Assert.Empty(Told(w, -55.1));
        Assert.Equal(new[] { A }, Told(w, -55));
    }

    [Fact]
    public void TheClockSetBack_AMiningStopAfterIt_StillTellsTheLull()
    {
        var w = On();
        w.Active(A, M(0));
        Assert.Empty(Told(w, -60));                                               // the clock went back an hour
        w.Alerted(A, "mine_module_stopped", M(-59));                              // Miner stopped told it, after the setback
        Assert.Empty(Told(w, -50));
    }

    [Fact]
    public void WhileOff_NothingIsNoted()
    {
        var w = new IdleWatch();
        w.Active(A, M(0));
        w.Enabled = true;
        Assert.Empty(Told(w, 60));
        w.Active(A, M(61));
        w.Forget();
        Assert.Empty(Told(w, 90));
    }
}
