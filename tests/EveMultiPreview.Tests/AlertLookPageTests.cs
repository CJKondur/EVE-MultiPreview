using System.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

public class AlertLookPageTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();
    private AppSettings S => _t.Service.Settings;

    private static SettingDescriptor Find(string id) => SettingsRegistry.Settings.Single(s => s.Id == id);

    [Fact]
    public void Pulse_IsAFivePercentSlider_ThatNeverMovesAStoredValue()
    {
        var d = Find("alerts.look.pulse");
        Assert.Equal(35.0, d.Get(new AppSettings { AlertOpacityPercent = 33 }));
        Assert.Equal(10.0, d.Get(new AppSettings { AlertOpacityPercent = 0 }));
        var s = new AppSettings();
        d.Set(s, 45.0);
        Assert.Equal(45, s.AlertOpacityPercent);
        Assert.Equal((10.0, 100.0, 5.0), (d.Min, d.Max, d.Step));
        Assert.Equal(ApplyScope.Save, d.Apply);                    // read at every flash tick
    }

    [Fact]
    public void TextPosition_ShowsWhatThumbnailsPaint()
    {
        var d = Find("alerts.look.textPosition");
        Assert.Equal("TopLeft", d.Get(new AppSettings { AlertTextPosition = "" }));   // TextOverlayWindow's default branch
        Assert.Equal("Bottom", d.Get(new AppSettings()));
        Assert.Equal(ApplyScope.Thumbnails, d.Apply);
        Assert.False(d.ShowIf!(new AppSettings { ShowAlertTextOnThumbnails = false }));
        Assert.Equal(9, d.Options.Count);
    }

    [Fact]
    public void FlashSlider_SnapsToFiftyMilliseconds()
    {
        Assert.Equal(150.0, AlertFields.FlashSlider(130));
        Assert.Equal(100.0, AlertFields.FlashSlider(10));
        Assert.Equal(2000.0, AlertFields.FlashSlider(9000));
        Assert.Equal(500, AlertFields.FlashRate(new AppSettings { SeverityFlashRates = new() }, AlertEvents.Warning));   // the runtime default
    }

    [Fact]
    public void HubToast_MissingKeyIsOff_AsAppsGateReadsIt()
    {
        var s = new AppSettings { SeverityTrayNotify = new() };
        Assert.False(AlertFields.HubToast(s, AlertEvents.Critical));   // App: TryGetValue(...) && on
        s.SeverityTrayNotify["critical"] = true;
        Assert.True(AlertFields.HubToast(s, AlertEvents.Critical));
    }

    [Fact]
    public void SeverityColour_MissingFallsBackToWhatTheRuntimePaints()
    {
        var s = new AppSettings { SeverityColors = new(), AlertFlashColor = "0x00ff00" };
        Assert.Equal("0x00ff00", AlertFields.SeverityColour(s, AlertEvents.Info));       // ResolveAlertFlashColor: AlertFlashColor
        s.AlertFlashColor = "";
        Assert.Equal("#FF0000", AlertFields.SeverityColour(s, AlertEvents.Info));        // then red
        s.SeverityColors["info"] = "0x112233";
        Assert.Equal("0x112233", AlertFields.SeverityColour(s, AlertEvents.Info));
    }

    [Fact]
    public void SeverityTable_OpensWithoutWriting_AndEachCellWritesItsOwnEntry() => Sta.Run(() =>
    {
        S.SeverityFlashRates["warning"] = 130;
        var editor = new SeverityTableEditor(_t.Ctx);
        Assert.False(_t.Timer.Armed);                              // shown as 150, still 130
        Assert.Equal(130, S.SeverityFlashRates["warning"]);
        editor.SetFlash("warning", 600);
        Assert.Equal(600, S.SeverityFlashRates["warning"]);
        editor.SetHubToast("info", true);
        Assert.True(S.SeverityTrayNotify["info"]);
        _t.Host.ColorAnswer = "#00FF00";
        editor.PickColour("critical");
        Assert.Equal("0x00ff00", S.SeverityColors["critical"]);
        _t.Timer.Elapse();
        Assert.Equal(new[] { "save", "applied" }, _t.Calls);
    });

    /// <summary>Review Focus 1.</summary>
    [Fact]
    public void ColorBlind_AsksFirst_ThenWritesTheOldPalette() => Sta.Run(() =>
    {
        S.AlertColors["attack"] = "0x123456";
        S.ClientHighlightColor = "0x010203";
        var editor = new ColorBlindEditor(_t.Ctx);
        _t.Host.ConfirmAnswer = false;
        editor.SetOn(true);
        Assert.False(S.ColorBlindMode);
        Assert.False(editor.IsOn);                                 // the switch goes back
        Assert.Equal("0x010203", S.ClientHighlightColor);
        Assert.Single(S.AlertColors);
        Assert.False(_t.Timer.Armed);
        _t.Host.ConfirmAnswer = true;
        editor.SetOn(true);
        Assert.True(S.ColorBlindMode);
        Assert.Equal("#56B4E9", S.ClientHighlightColor);
        Assert.Empty(S.AlertColors);
        Assert.Equal(1, _t.Host.Reloads);                          // every card shows the new colours
        Assert.Equal(2, _t.Host.Confirms.Count);
        Assert.All(_t.Host.Confirms, title => Assert.Equal("L.S.alerts.look.colorBlind", title));
        Assert.Equal(new[] { "L.S.ColorBlind.ConfirmOn", "L.S.ColorBlind.ConfirmOn" }, _t.Host.ConfirmBodies);
        _t.Timer.Elapse();
        Assert.Equal(new[] { "save", "thumbnails", "crops", "applied" }, _t.Calls);
    });

    [Fact]
    public void ColorBlind_TurningOff_DeclineWritesNothing_AcceptWritesTheStandardSet() => Sta.Run(() =>
    {
        S.ColorBlindMode = true;
        S.ClientHighlightColor = "#56B4E9";
        S.AlertColors["attack"] = "0x123456";
        var editor = new ColorBlindEditor(_t.Ctx);
        _t.Host.ConfirmAnswer = false;
        editor.SetOn(false);
        Assert.True(S.ColorBlindMode);
        Assert.True(editor.IsOn);                                  // the switch goes back
        Assert.Equal("#56B4E9", S.ClientHighlightColor);
        Assert.Equal(0, _t.Host.Reloads);
        Assert.False(_t.Timer.Armed);
        _t.Host.ConfirmAnswer = true;
        editor.SetOn(false);
        Assert.False(S.ColorBlindMode);
        Assert.Equal(("#FF0000", "#FFA500", "#4A9EFF"), (S.SeverityColors["critical"], S.SeverityColors["warning"], S.SeverityColors["info"]));
        Assert.Equal("#E36A0D", S.ClientHighlightColor);
        Assert.Single(S.AlertColors);                              // off leaves per-event colours
        Assert.Equal(new[] { "L.S.ColorBlind.ConfirmOff", "L.S.ColorBlind.ConfirmOff" }, _t.Host.ConfirmBodies);
        Assert.Equal(1, _t.Host.Reloads);
    });

    [Fact]
    public void ColorBlind_ClaimsTheHeaderButtonAndEveryColourItWrites()
    {
        var editor = SettingsRegistry.Items.OfType<EditorItem>().Single(e => e.Id == "alerts.look.colorBlind");
        Assert.Contains("BtnColorBlind", editor.Replaces);
        Assert.Equal(ColorBlindSwitch.Binds, editor.Binds);
        Assert.Contains("AppSettings.AlertFlashColor", editor.Binds);
        Assert.Contains("AppSettings.StatOverlayTextColor", editor.Binds);
    }

    [Trait("Category", "LocalOnly")] // needs docs/superpowers/specs/2026-10-07-settings-ui-parity.json, which is local only (docs/ is not in git)
    [Fact]
    public void SeverityCooldowns_AreExcluded_BecauseTheyNeverTakeEffect() =>
        Assert.True(ParityData.Load().Excluded.ContainsKey("AppSettings.SeverityCooldowns"));
}
