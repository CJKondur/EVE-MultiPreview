using System;
using System.Collections.Generic;
using System.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>Unit tests for <see cref="ShootingWatch"/> and outgoing-miss detection in <see cref="LogMonitorService"/>.</summary>
public class ShootingWatchTests
{
    private const string A = "Fixture Alpha", B = "Fixture Bravo";
    private static readonly DateTime T0 = new(2026, 10, 22, 18, 0, 0, DateTimeKind.Utc);
    private static DateTime S(double seconds) => T0.AddSeconds(seconds);

    private static ShootingWatch On() => new() { Enabled = true };
    private static string[] Told(ShootingWatch w, double seconds, int grace = 15, params string[] loggedIn) =>
        w.Check(S(seconds), loggedIn.Length == 0 ? new[] { A, B } : loggedIn, grace).Select(a => a.Character).ToArray();

    [Fact]
    public void TheDefaults_AndTheRange()
    {
        Assert.Equal(("stopped_shooting", "warning", 3, 300, 15),
            (ShootingWatch.EventKey, ShootingWatch.Severity, ShootingWatch.MinSeconds, ShootingWatch.MaxSeconds, ShootingWatch.DefaultSeconds));
        Assert.Equal((15, 3, 300, 15),
            (ShootingWatch.Seconds(new AppSettings()),
             ShootingWatch.Seconds(new AppSettings { StoppedShootingSeconds = 0 }),
             ShootingWatch.Seconds(new AppSettings { StoppedShootingSeconds = 9999 }),
             ShootingWatch.Seconds(null)));
    }

    [Fact]
    public void ACharacterThatStopsShooting_IsToldAfterTheGracePeriod_OncePerLull()
    {
        var w = On();
        w.Shot(A, S(0));
        Assert.Empty(Told(w, 14.9));
        var told = Assert.Single(w.Check(S(15), new[] { A }, 15));
        Assert.Equal(new ShootingAlert(A, "15 s"), told);
        Assert.Empty(Told(w, 60));                                               // once per lull
        w.Shot(A, S(61));                                                        // shooting again: re-arms
        Assert.Empty(Told(w, 75.5));
        Assert.Equal(new[] { A }, Told(w, 76));
    }

    [Fact]
    public void AnotherShotWithinTheGracePeriod_ResetsTheCountdown()
    {
        var w = On();
        w.Shot(A, S(0));
        w.Shot(A, S(10));
        Assert.Empty(Told(w, 24.9));
        Assert.Equal(new[] { A }, Told(w, 25));
    }

    [Fact]
    public void ACharacterThatNeverShot_IsNeverTold()
    {
        var w = On();
        w.Disarm(A);
        Assert.Empty(Told(w, 600));
    }

    [Fact]
    public void Disarm_ClearsArmedCharacter_UntilNextShot()
    {
        var w = On();
        w.Shot(A, S(0));
        w.Disarm(A);                                                             // system jump, fleet warp, or regroup
        Assert.Empty(Told(w, 100));

        w.Shot(A, S(110));                                                       // shoots again in new system / fight
        Assert.Equal(new[] { A }, Told(w, 125));
    }

    [Fact]
    public void MultipleCharacters_AreTrackedIndependently()
    {
        var w = On();
        w.Shot(A, S(0));
        w.Shot(B, S(0));
        w.Shot(B, S(10));                                                        // B keeps shooting
        Assert.Equal(new[] { A }, Told(w, 15));                                  // only A stopped
        Assert.Equal(new[] { B }, Told(w, 25));                                  // B stops later; A is not repeated
    }

    [Fact]
    public void Check_ClampsOutOfRangeGraceSeconds()
    {
        var w = On();
        w.Shot(A, S(0));
        Assert.Empty(Told(w, 2.9, grace: 0));                                    // clamped up to MinSeconds (3)
        Assert.Equal(new[] { A }, Told(w, 3, grace: 0));

        w.Shot(B, S(0));
        Assert.Empty(Told(w, 299.9, grace: 9999));                               // clamped down to MaxSeconds (300)
        Assert.Equal(new[] { B }, Told(w, 300, grace: 9999));
    }

    [Fact]
    public void ALoggedOutCharacter_IsForgotten_AndStartsUnarmed()
    {
        var w = On();
        w.Shot(A, S(0));
        Assert.Empty(Told(w, 5, 15, B));                                         // A has no client now
        Assert.Empty(Told(w, 60, 15, A));                                        // back: unarmed until it shoots again
    }

    [Fact]
    public void TheClockSetBack_StartsTheGracePeriodAgain()
    {
        var w = On();
        w.Shot(A, S(0));
        Assert.Empty(Told(w, -60));
        Assert.Empty(Told(w, -45.5));
        Assert.Equal(new[] { A }, Told(w, -45));
    }

    [Fact]
    public void WhileOff_NothingIsNoted_AndForgetClearsState()
    {
        var w = new ShootingWatch();
        w.Shot(A, S(0));
        w.Enabled = true;
        Assert.Empty(Told(w, 60));
        w.Shot(A, S(61));
        w.Forget();
        Assert.Empty(Told(w, 120));
    }

    [Fact]
    public void OutgoingMiss_FiresOnEnglishOutgoingMissLines_AndIgnoresIncomingOrMarkup()
    {
        using var golden = new GoldenLog();
        var missed = new List<string>();
        golden.Monitor.OutgoingMiss += c => missed.Add(c);

        // Outgoing drone miss, turret group miss, and a target starting with "your"
        golden.Game("[ 2026.01.01 00:00:00 ] (combat) Your Hammerhead II misses Dire Pithum Mortifier completely - Hammerhead II");
        golden.Game("[ 2026.01.01 00:00:00 ] (combat) Your group of 425mm AutoCannon II misses Guristas Despoiler completely - 425mm AutoCannon II");
        golden.Game("[ 2026.01.01 00:00:00 ] (combat) Your Heavy Pulse Laser II misses your target completely - Heavy Pulse Laser II");
        Assert.Equal(new[] { GoldenLog.Listener, GoldenLog.Listener, GoldenLog.Listener }, missed);

        missed.Clear();
        // Incoming misses (including an attacker whose name starts with "Your ") must not fire OutgoingMiss
        golden.Game("[ 2026.01.01 00:00:00 ] (combat) Guristas Despoiler misses you completely");
        golden.Game("[ 2026.01.01 00:00:00 ] (combat) Your Drone misses you completely - Heavy Pulse Laser II");
        // Outgoing damage hit goes through DamageDealt, not OutgoingMiss
        golden.Game("[ 2026.01.01 00:00:00 ] (combat) <color=0xff00ffff><b>123</b> <color=0x77ffffff><font size=10>to</font> <b><color=0xffffffff>Guristas Despoiler</b><font size=10><color=0x77ffffff> - 125mm Gatling AutoCannon II - Hits");
        // Spoofed markup line carrying "Your ... misses ... completely" must be rejected
        golden.Game("[ 2026.01.01 00:00:00 ] (combat) <color=0xffffffff>Your Gun misses Target completely");
        Assert.Empty(missed);
    }

    [Fact]
    public void OutgoingMiss_IgnoresMissingTagAndContinuationLines()
    {
        using var golden = new GoldenLog();
        var missed = new List<string>();
        golden.Monitor.OutgoingMiss += c => missed.Add(c);

        // Missing-tag / continuation lines carrying "(combat) Your ... misses ... completely" must not fire OutgoingMiss
        golden.Game("(combat) Your Hammerhead II misses Dire Pithum Mortifier completely - Hammerhead II");
        golden.Game("continuation text (combat) Your Hammerhead II misses Dire Pithum Mortifier completely - Hammerhead II");
        golden.Game("[ 2026.01.01 00:00:00 ] (notify) (combat) Your Hammerhead II misses Dire Pithum Mortifier completely - Hammerhead II");
        golden.Game("[ 2026.01.01 00:00:00 ] not-a-tag (combat) Your Hammerhead II misses Dire Pithum Mortifier completely - Hammerhead II");
        Assert.Empty(missed);
    }

    [Fact]
    public void FleetMoved_FiresOnFollowWarpAndRegroup_EvenWhenThoseAlertsAreDisabled()
    {
        using var golden = new GoldenLog();
        golden.Monitor.SetEnabledAlertTypes(new Dictionary<string, bool> { ["follow_warp"] = false, ["regroup"] = false });
        var moved = new List<string>();
        golden.Monitor.FleetMoved += c => moved.Add(c);

        Assert.Empty(golden.Game("[ 2026.01.01 00:00:00 ] (notify) Following Fixture Alpha in warp"));
        Assert.Empty(golden.Game("[ 2026.01.01 00:00:00 ] (notify) Regrouping to Fixture Alpha"));
        Assert.Equal(new[] { GoldenLog.Listener, GoldenLog.Listener }, moved);

        moved.Clear();
        // Bare "Regrouping" and unrelated notify lines do not fire FleetMoved
        golden.Game("[ 2026.01.01 00:00:00 ] (notify) Regrouping");
        golden.Game("[ 2026.01.01 00:00:00 ] (notify) All drones returning to drone bay");
        Assert.Empty(moved);
    }
}
