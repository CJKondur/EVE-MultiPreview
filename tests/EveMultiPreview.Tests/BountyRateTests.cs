using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>Ratting ISK/hr (TIPH). The port kept bounties in the 30 s damage window and asked for 60 s of them, so the rate
/// was always 0, and it added every hit on an NPC to the bounty list as if it were ISK. Now as in the AHK version: the
/// session's bounty ISK over the time since its first bounty, once that is more than a minute.</summary>
public class BountyRateTests
{
    private static readonly DateTime T0 = new(2026, 11, 25, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void The_rate_is_the_sessions_bounty_over_the_time_since_the_first_bounty()
    {
        Assert.Equal(12_000_000, StatTrackerService.BountyRate(3_000_000, T0, T0.AddMinutes(15)), 3);
    }

    [Fact]
    public void No_rate_before_a_minute_or_without_a_bounty()
    {
        Assert.Equal(0, StatTrackerService.BountyRate(500_000, T0, T0.AddSeconds(59)));
        Assert.Equal(0, StatTrackerService.BountyRate(0, null, T0.AddHours(1)));
    }

    [Fact]
    public void Damage_on_npcs_is_not_bounty()
    {
        var tracker = new StatTrackerService();
        tracker.RecordDamage("Ratter", 900, isIncoming: false, isNpc: true);
        tracker.CountNpcDamage = false;
        tracker.RecordDamage("Ratter", 900, isIncoming: false, isNpc: true);
        var snap = tracker.GetSnapshot("Ratter");
        Assert.Equal((0.0, 0.0), (snap.BountySession, snap.LastBountyTick));
        Assert.Null(tracker.FirstBountyAt("Ratter"));   // the clock starts at a bounty, never at a hit
    }

    [Fact]
    public void A_bounty_starts_the_clock_once_and_adds_to_the_session()
    {
        var tracker = new StatTrackerService();
        tracker.RecordBounty("Ratter", 250_000);
        var first = tracker.FirstBountyAt("Ratter");
        Assert.NotNull(first);
        tracker.RecordBounty("Ratter", 750_000);
        Assert.Equal(first, tracker.FirstBountyAt("Ratter"));
        Assert.Equal((1_000_000.0, 750_000.0), (tracker.GetSnapshot("Ratter").BountySession, tracker.GetSnapshot("Ratter").LastBountyTick));
    }
}
