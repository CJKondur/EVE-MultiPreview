using System.Collections.Generic;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #11: which profile the characters logged in point to, when, and when to ask first. Fed the logged-in
/// characters and the profiles' lists, with the time handed in; nothing here switches a profile.</summary>
public class AutoProfileTests
{
    private const string A = "Fixture Alpha", B = "Fixture Bravo", C = "Fixture Charlie", D = "Fixture Delta";
    private static readonly DateTime T0 = new(2026, 10, 23, 18, 0, 0, DateTimeKind.Utc);

    private static readonly (string Profile, IReadOnlyList<string> Characters)[] Profiles =
    {
        ("Mining", new[] { A, B, C }),
        ("PvP", new[] { C, D }),
        ("Default", Array.Empty<string>()),
    };

    private static AutoProfileChoice? Look(AutoProfile w, double seconds, string current, params string[] loggedIn) =>
        w.Look(T0.AddSeconds(seconds), loggedIn, Profiles, current);

    [Fact]
    public void TheStoredText_IsAListOfNames()
    {
        Assert.Equal(new[] { A, B }, AutoProfile.Characters(" Fixture Alpha ,, fixture alpha,Fixture Bravo,"));
        Assert.Empty(AutoProfile.Characters(null));
        Assert.Empty(AutoProfile.Characters(""));
        Assert.Equal(A + "," + B, AutoProfile.With(A, B));
        Assert.Equal(A, AutoProfile.With(A, "FIXTURE ALPHA"));                              // once, first spelling kept
        Assert.Equal(B, AutoProfile.Without(A + "," + B, "fixture alpha"));
        Assert.True(AutoProfile.IsUsableName(A));
        Assert.False(AutoProfile.IsUsableName("Fixture One, Fixture Two"));                // a comma
        Assert.False(AutoProfile.IsUsableName("Fixture\tOne"));                            // a control character
        Assert.False(AutoProfile.IsUsableName(" "));
        Assert.False(AutoProfile.IsUsableName(null));
        Assert.Equal(A, AutoProfile.With(A, "x,y"));                                       // a name with a comma is dropped
        Assert.Equal((10.0, 10.0),(AutoProfile.Settle.TotalSeconds, AutoProfile.RecentManual.TotalMinutes));
    }

    [Fact]
    public void TheBest_IsTheProfileWithTheMostOfItsCharactersLoggedIn()
    {
        Assert.Equal("Mining", AutoProfile.Best(Profiles, new[] { A, B }, "Default"));
        Assert.Equal("PvP", AutoProfile.Best(Profiles, new[] { "fixture charlie", D }, "Default"));   // two of PvP's, one of Mining's
        Assert.Null(AutoProfile.Best(Profiles, new[] { D, "Fixture Echo" }, "PvP"));                  // already there
        Assert.Null(AutoProfile.Best(Profiles, new[] { "Fixture Echo" }, "Default"));                 // nobody belongs anywhere
        // The current profile scores first (1), then another scores higher (2): the current one is no longer among the best.
        Assert.Equal("PvP", AutoProfile.Best(Profiles, new[] { C, D }, "Mining"));
        // A tie (X, Y) and then a higher score (Z): the tie is over.
        var tieThenHigher = new (string Profile, IReadOnlyList<string> Characters)[]
        {
            ("X", new[] { A }), ("Y", new[] { B }), ("Z", new[] { C, D }),
        };
        Assert.Equal("Z", AutoProfile.Best(tieThenHigher, new[] { A, B, C, D }, "Default"));
    }

    /// <summary>Review Focus 3.</summary>
    [Fact]
    public void ATie_OrTheCurrentProfileAmongTheBest_ChangesNothing()
    {
        Assert.Null(AutoProfile.Best(Profiles, new[] { C }, "Default"));                   // one of each
        Assert.Null(AutoProfile.Best(Profiles, new[] { A, C, D }, "Mining"));              // two of each, Mining among them
        Assert.Null(AutoProfile.Best(Profiles, new[] { A, C, D }, "Default"));
        Assert.Null(AutoProfile.Best(Profiles, new[] { A, B }, "Mining"));                 // the current one is the only best (no tie)
    }

    /// <summary>Review Focus 3: a crew logging in one by one is one switch, after it has settled.</summary>
    [Fact]
    public void ACrewLoggingIn_IsOneSwitch_AfterItSettles()
    {
        var w = new AutoProfile();
        Assert.Null(Look(w, 0, "Default", A));
        Assert.Null(Look(w, 4, "Default", A, B));
        Assert.Null(Look(w, 8, "Default", A, B, C));
        Assert.Null(Look(w, 17.9, "Default", A, B, C));
        Assert.Equal(new AutoProfileChoice("Mining", false), Look(w, 18, "Default", A, B, C));
        Assert.Null(Look(w, 30, "Default", A, B, C));                                     // decided once for this set
        Assert.Null(Look(w, 31, "Mining", A, B, C, D));
        Assert.Null(Look(w, 41, "Mining", A, B, C, D));                                   // three of Mining's, two of PvP's: it stays
    }

    /// <summary>Review Focus 3.</summary>
    [Fact]
    public void EveryoneLoggingOut_ChangesNothing()
    {
        var w = new AutoProfile();
        Look(w, 0, "Default", C, D);
        Assert.Equal("PvP", Look(w, 10, "Default", C, D)!.Profile);
        Assert.Null(Look(w, 20, "PvP"));
        Assert.Null(Look(w, 40, "PvP"));
    }

    /// <summary>Review Focus 3: for ten minutes after a switch the player made, the switch is a question.</summary>
    [Fact]
    public void AManualSwitch_MakesItAsk_ForTenMinutes()
    {
        var w = new AutoProfile();
        w.ManualSwitch(T0);
        Look(w, 0, "Default", A, B);
        Assert.Equal(new AutoProfileChoice("Mining", true), Look(w, 10, "Default", A, B));
        Look(w, 580, "Default", C, D);
        Assert.True(Look(w, 590, "Default", C, D)!.Ask);
        Look(w, 600, "Default", A, B);
        Assert.False(Look(w, 610, "Default", A, B)!.Ask);
    }

    /// <summary>The ten minutes are exclusive: 590 s after the switch asks, exactly 600 s does not.</summary>
    [Fact]
    public void TheTenMinutes_EndExactlyAtTenMinutes()
    {
        var w = new AutoProfile();
        w.ManualSwitch(T0);
        Look(w, 580, "Default", A, B);
        Assert.True(Look(w, 590, "Default", A, B)!.Ask);
        var v = new AutoProfile();
        v.ManualSwitch(T0);
        Look(v, 590, "Default", A, B);
        Assert.False(Look(v, 600, "Default", A, B)!.Ask);
    }

    [Fact]
    public void TheClockSetBack_CountsTheWaitAgain()
    {
        var w = new AutoProfile();
        Look(w, 0, "Default", A, B);
        Assert.Null(Look(w, -3600, "Default", A, B));
        Assert.Null(Look(w, -3600 + 9.9, "Default", A, B));
        Assert.NotNull(Look(w, -3600 + 10, "Default", A, B));
        var v = new AutoProfile();
        v.ManualSwitch(T0.AddHours(1));                                                     // "later" than now, after a clock set back
        Look(v, 0, "Default", A);
        Assert.False(Look(v, 10, "Default", A)!.Ask);
    }

    [Fact]
    public void Forget_StartsTheLookOver_AndKeepsTheManualSwitch()
    {
        var w = new AutoProfile();
        w.ManualSwitch(T0);
        Look(w, 0, "Default", A, B);
        w.Forget();
        Assert.Null(Look(w, 10, "Default", A, B));                                         // seen afresh at 10
        Assert.Equal(new AutoProfileChoice("Mining", true), Look(w, 20, "Default", A, B));
    }
}
