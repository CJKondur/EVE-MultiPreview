using System.Linq;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>Plan 39 Ruling 6: the pairing desk, a pure rate limiter on a clock handed in. One window at a time, a pause of
/// <see cref="PairingDesk.CoolDown"/> after a Deny or a timeout (none after Allow), at most <see cref="PairingDesk.MaxPrompts"/>
/// windows per run; its status is the hello reply's pairing word.</summary>
public class PairingDeskTests
{
    private static TimeSpan At(double seconds) => TimeSpan.FromSeconds(seconds);

    [Fact]
    public void FirstRequest_Asks_SecondWhileOpen_IsAsking()
    {
        var desk = new PairingDesk();
        Assert.Equal("ready", desk.Status(At(0)));
        Assert.Equal(PairStep.Ask, desk.Request(At(1)));
        Assert.Equal("asking", desk.Status(At(1)));
        // A program that sends pair in a loop while the window is up gets no second window.
        for (int i = 0; i < 50; i++) Assert.Equal(PairStep.Asking, desk.Request(At(2 + i)));
        Assert.Equal("asking", desk.Status(At(60)));
    }

    [Fact]
    public void Deny_StartsSixtySecondCoolDown_ThenReady()
    {
        Assert.Equal(TimeSpan.FromSeconds(60), PairingDesk.CoolDown);
        var desk = new PairingDesk();
        Assert.Equal(PairStep.Ask, desk.Request(At(10)));
        desk.Answered(false, At(20));
        Assert.Equal("wait", desk.Status(At(20)));
        Assert.Equal(PairStep.Wait, desk.Request(At(20)));
        Assert.Equal(PairStep.Wait, desk.Request(At(79.999)));
        Assert.Equal("wait", desk.Status(At(79.999)));
        Assert.Equal("ready", desk.Status(At(80)));
        Assert.Equal(PairStep.Ask, desk.Request(At(80)));   // the cool-down counts from the answer, not from the ask
    }

    /// <summary>A window nobody answered closes as Deny after <see cref="PairingDesk.PromptLife"/>: App's timer answers false,
    /// and a desk whose window never reported back (it failed to close) expires on its own at the same moment.</summary>
    [Fact]
    public void Timeout_CountsAsDeny()
    {
        Assert.Equal(TimeSpan.FromSeconds(120), PairingDesk.PromptLife);
        var answered = new PairingDesk();
        Assert.Equal(PairStep.Ask, answered.Request(At(0)));
        answered.Answered(false, At(120));                  // App's timer closed the window
        Assert.Equal(PairStep.Wait, answered.Request(At(150)));
        Assert.Equal("ready", answered.Status(At(180)));

        var silent = new PairingDesk();
        Assert.Equal(PairStep.Ask, silent.Request(At(0)));
        Assert.Equal("asking", silent.Status(At(119.999)));
        Assert.Equal("wait", silent.Status(At(120)));        // expired as a Deny at 120 s
        Assert.Equal(PairStep.Wait, silent.Request(At(179.999)));
        Assert.Equal(PairStep.Ask, silent.Request(At(180)));
    }

    /// <summary>An answer with no window open (a window the desk already expired) starts no pause and counts nothing.</summary>
    [Fact]
    public void AnAnswer_WithNoWindowOpen_ChangesNothing()
    {
        var desk = new PairingDesk();
        desk.Answered(false, At(0));
        Assert.Equal("ready", desk.Status(At(0)));
        Assert.Equal(PairStep.Ask, desk.Request(At(0)));
        Assert.Equal("wait", desk.Status(At(120)));          // expired
        desk.Answered(false, At(170));                       // its window reports late: the pause still ends at 180
        Assert.Equal("ready", desk.Status(At(180)));
    }

    /// <summary>Answered says whether a window was open: a late Allow (the desk expired the window first) is false, so App turns
    /// nothing on for it; the answer of a window the desk is still waiting for is true, Allow or Deny.</summary>
    [Fact]
    public void Answered_IsTrueOnlyForAnOpenWindow()
    {
        var none = new PairingDesk();
        Assert.False(none.Answered(true, At(0)));            // nothing was asked

        var allow = new PairingDesk();
        allow.Request(At(0));
        Assert.True(allow.Answered(true, At(119.999)));
        Assert.False(allow.Answered(true, At(119.999)));     // a second answer of the same window counts for nothing

        var deny = new PairingDesk();
        deny.Request(At(0));
        Assert.True(deny.Answered(false, At(5)));

        var late = new PairingDesk();
        late.Request(At(0));
        Assert.False(late.Answered(true, At(120)));          // the window was shown late; the desk's deadline passed first
        Assert.Equal("wait", late.Status(At(121)));          // and it was the Deny the desk made of it
        Assert.Equal("ready", late.Status(At(180)));
    }

    /// <summary>The window's timer is sized from when the desk opened the window, so a window that reaches the screen late
    /// still closes at the desk's deadline.</summary>
    [Fact]
    public void Remaining_CountsFromWhenTheDeskOpenedTheWindow()
    {
        var desk = new PairingDesk();
        Assert.Equal(TimeSpan.Zero, desk.Remaining(At(0)));  // none open
        desk.Request(At(10));
        Assert.Equal(At(120), desk.Remaining(At(10)));
        Assert.Equal(At(90), desk.Remaining(At(40)));        // shown 30 s late: 90 s left
        Assert.Equal(At(0.5), desk.Remaining(At(129.5)));
        Assert.Equal(TimeSpan.Zero, desk.Remaining(At(130))); // floor at zero
        Assert.Equal(TimeSpan.Zero, desk.Remaining(At(500)));
        desk.Answered(false, At(50));
        Assert.Equal(TimeSpan.Zero, desk.Remaining(At(50))); // answered: none open
    }

    [Fact]
    public void ThreePrompts_ThenBlockedForTheRun()
    {
        Assert.Equal(3, PairingDesk.MaxPrompts);
        var desk = new PairingDesk();
        double now = 0;
        for (int i = 0; i < PairingDesk.MaxPrompts; i++)
        {
            Assert.Equal(PairStep.Ask, desk.Request(At(now)));
            desk.Answered(false, At(now + 1));
            now += 1 + 60;
        }
        Assert.Equal("blocked", desk.Status(At(now)));
        foreach (var later in new[] { now, now + 3600, now + 86400 * 30 })
            Assert.Equal(PairStep.Blocked, desk.Request(At(later)));
        Assert.Equal("blocked", desk.Status(At(now + 86400 * 30)));

        // Allowed prompts count too: three windows per run, whatever they were answered.
        var allowing = new PairingDesk();
        for (int i = 0; i < PairingDesk.MaxPrompts; i++)
        {
            Assert.Equal(PairStep.Ask, allowing.Request(At(i)));
            allowing.Answered(true, At(i + 0.5));
        }
        Assert.Equal(PairStep.Blocked, allowing.Request(At(10)));
    }

    [Fact]
    public void Allow_NoCoolDown()
    {
        var desk = new PairingDesk();
        Assert.Equal(PairStep.Ask, desk.Request(At(0)));
        desk.Answered(true, At(5));
        Assert.Equal("ready", desk.Status(At(5)));
        Assert.Equal(PairStep.Ask, desk.Request(At(5)));
    }

    [Fact]
    public void Status_WordsMatchHelloSet()
    {
        var seen = new HashSet<string>();
        var desk = new PairingDesk();
        seen.Add(desk.Status(At(0)));                        // ready
        desk.Request(At(0));
        seen.Add(desk.Status(At(0)));                        // asking
        desk.Answered(false, At(1));
        seen.Add(desk.Status(At(1)));                        // wait
        desk.Request(At(62)); desk.Answered(false, At(62));
        desk.Request(At(123)); desk.Answered(false, At(123));
        seen.Add(desk.Status(At(200)));                      // blocked
        Assert.Equal(new[] { "asking", "blocked", "ready", "wait" }, seen.OrderBy(s => s, StringComparer.Ordinal));
        foreach (var word in seen)
            Assert.Contains("pairing=" + word, PairingHello.Lines(false, word));   // every word survives the hello framing
    }
}
