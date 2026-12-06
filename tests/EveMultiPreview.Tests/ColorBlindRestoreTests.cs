using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS P29: turning colour-blind mode on keeps the colours it replaces, and turning it off gives them back.
/// With none kept (turned on before this version), off sets the standard colours, as before.</summary>
public class ColorBlindRestoreTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();
    private AppSettings S => _t.Service.Settings;

    private static void Own(AppSettings s)
    {
        s.SeverityColors["warning"] = "#123456";
        s.AlertFlashColor = "0xabcdef";
        s.ClientHighlightColor = "0x010203";
        s.StatOverlayTextColor = "#00AA00";
        s.ThumbnailTextColor = "#EEEEEE";
        s.NotLoggedInColor = "#333333";
        s.AlertColors["attack"] = "0x112233";
    }

    private static void Switch(AppSettings s, bool on)
    {
        s.ColorBlindMode = on;                // as both windows do: the mode, then the palette
        ColorBlindPalette.Apply(s, on);
    }

    [Fact]
    public void ColorBlind_GivesYourColoursBack()
    {
        var s = new AppSettings();
        Own(s);
        Switch(s, true);
        Assert.NotEqual("", s.ColorBlindSavedColors);
        Assert.Equal(("#D55E00", "#F0E442", "#56B4E9"), (s.SeverityColors["critical"], s.SeverityColors["warning"], s.ClientHighlightColor));
        Assert.Empty(s.AlertColors);

        Switch(s, false);
        Assert.Equal(("#FF0000", "#123456", "#4A9EFF"), (s.SeverityColors["critical"], s.SeverityColors["warning"], s.SeverityColors["info"]));
        Assert.Equal(("0xabcdef", "0x010203", "#00AA00", "#EEEEEE", "#333333"),
            (s.AlertFlashColor, s.ClientHighlightColor, s.StatOverlayTextColor, s.ThumbnailTextColor, s.NotLoggedInColor));
        Assert.Equal("0x112233", s.AlertColors["attack"]);
        Assert.Equal("", s.ColorBlindSavedColors);
    }

    /// <summary>Review Focus 5: turned on in one profile and off in another, the three per-profile colours go back to the
    /// profile they came from; the other profile keeps its own, which the mode never touched.</summary>
    [Fact]
    public void ColorBlind_GivesTheProfileColoursBackToTheirProfile()
    {
        var s = new AppSettings();
        s.Profiles["PvP"] = new Profile { ClientHighlightColor = "#ABCDEF", ThumbnailTextColor = "#FEDCBA" };
        Own(s);
        Switch(s, true);                      // in Default
        s.LastUsedProfile = "PvP";
        Switch(s, false);                     // in PvP
        Assert.Equal(("0x010203", "#EEEEEE", "#333333"),
            (s.Profiles["Default"].ClientHighlightColor, s.Profiles["Default"].ThumbnailTextColor, s.Profiles["Default"].NotLoggedInColor));
        Assert.Equal(("#ABCDEF", "#FEDCBA"), (s.Profiles["PvP"].ClientHighlightColor, s.Profiles["PvP"].ThumbnailTextColor));
    }

    /// <summary>The profile the colours came from was deleted while the mode was on: the current profile's own colours stay.</summary>
    [Fact]
    public void ColorBlind_SkipsTheProfilePart_WhenItsProfileIsGone()
    {
        var s = new AppSettings();
        s.Profiles["PvP"] = new Profile { ClientHighlightColor = "#ABCDEF", ThumbnailTextColor = "#FEDCBA", NotLoggedInColor = "#123123" };
        Own(s);
        Switch(s, true);                      // in Default
        s.Profiles.Remove("Default");
        s.LastUsedProfile = "PvP";
        Switch(s, false);
        Assert.Equal(("#ABCDEF", "#FEDCBA", "#123123"),
            (s.Profiles["PvP"].ClientHighlightColor, s.Profiles["PvP"].ThumbnailTextColor, s.Profiles["PvP"].NotLoggedInColor));
        Assert.Equal("0xabcdef", s.AlertFlashColor);   // the global colours still come back
    }

    /// <summary>Nothing kept (an older version turned it on), or a hand-edited kept set: off sets the standard colours.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("5.5")]
    public void ColorBlind_WithNothingReadableKept_SetsTheStandardColours(string kept)
    {
        var s = new AppSettings { ColorBlindMode = true, ColorBlindSavedColors = kept, ClientHighlightColor = "#56B4E9" };
        Switch(s, false);
        Assert.Equal("#E36A0D", s.ClientHighlightColor);
        Assert.Equal("", s.ColorBlindSavedColors);
    }

    [Fact]
    public void ASecondOn_KeepsTheFirstColours()
    {
        var s = new AppSettings();
        Own(s);
        Switch(s, true);
        var kept = s.ColorBlindSavedColors;
        ColorBlindPalette.Apply(s, true);     // the old window can't, but nothing may overwrite the kept set with the mode's colours
        Assert.Equal(kept, s.ColorBlindSavedColors);
    }

    /// <summary>The question says what turning it off does: gives colours back, or (nothing kept) sets the standard set.</summary>
    [Fact]
    public void TurnOffQuestion_SaysWhatHappens() => Sta.Run(() =>
    {
        Own(S);
        var editor = new ColorBlindEditor(_t.Ctx);
        editor.SetOn(true);
        editor.SetOn(false);
        Assert.Equal(new[] { "L.S.ColorBlind.ConfirmOn", "L.S.ColorBlind.ConfirmOffRestore" }, _t.Host.ConfirmBodies);
        Assert.Equal("0x010203", S.ClientHighlightColor);
        Assert.Contains("AppSettings.ColorBlindSavedColors", ColorBlindSwitch.Binds);
    });
}
