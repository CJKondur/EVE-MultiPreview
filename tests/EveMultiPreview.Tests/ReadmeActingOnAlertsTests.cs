using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS batch 5: the defaults and the Win-key rule that what a feature needs before it does anything stands on.</summary>
public class ReadmeActingOnAlertsTests
{
    [Fact]
    public void WhatAFeatureNeeds_IsWhatANewInstallAndTheRefusalRuleHave()
    {
        // Repeating a critical alert plays the alert's sound again: it needs the alert sounds, which are off at first.
        Assert.False(new AppSettings().EnableAlertSounds);
        // Back to the client before this one, pressed in another program: a keyboard key reaches MultiPreview there
        // only while hotkeys work everywhere, which a new install does not: it starts at "only while EVE is in front".
        Assert.False(new AppSettings().GlobalHotkeys);
        // Keys Windows refused: for a combination with the Win key the card names Windows itself.
        Assert.True(HotkeyRefusals.BoundWithWin("#F5"));
    }
}
