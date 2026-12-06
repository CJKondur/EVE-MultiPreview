using System.IO;
using System.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

public class AlertSoundsHubPageTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();
    private AppSettings S => _t.Service.Settings;

    private static SettingDescriptor Find(string id) => SettingsRegistry.Settings.Single(s => s.Id == id);

    [Fact]
    public void SoundWait_ShowsWhatTheRuntimeUses()
    {
        var s = new AppSettings();
        Assert.Equal(0, AlertSoundFields.Wait(s, "attack"));          // the old box showed 5; App.PlayAlertSound uses 0
        s.SoundCooldowns["attack"] = -2;
        Assert.Equal(0, AlertSoundFields.Wait(s, "attack"));
        AlertSoundFields.SetWait(s, "attack", 0);
        Assert.False(s.SoundCooldowns.ContainsKey("attack"));
        Assert.Equal("L.S.Sounds.WaitError", AlertSoundFields.CheckWait("3601", out _));
        Assert.Null(AlertSoundFields.CheckWait(" ", out var none));
        Assert.Equal(0, none);
    }

    [Fact]
    public void PlayedFile_IsTheEventsOwnThenTheDefault()
    {
        var s = new AppSettings { AlertSoundFile = @"C:\sounds\default.wav" };
        s.AlertSounds["attack"] = "";
        Assert.Equal(@"C:\sounds\default.wav", AlertSoundFields.PlayedFile(s, "attack"));
        s.AlertSounds["attack"] = "  ";                  // App.PlayAlertSound takes it as the file: nothing plays
        Assert.True(AlertSoundFields.IsBlankOwn(s, "attack"));
        Assert.Equal("", AlertSoundFields.PlayedFile(s, "attack"));
        s.AlertSounds["attack"] = @"C:\sounds\attack.wav";
        Assert.Equal(@"C:\sounds\attack.wav", AlertSoundFields.PlayedFile(s, "attack"));
    }

    [Fact]
    public void SoundTable_ChangeClearAndWait_WriteOnlyTheirEntry() => Sta.Run(() =>
    {
        var editor = new SoundTableEditor(_t.Ctx);
        Assert.False(_t.Timer.Armed);
        _t.Host.FileAnswer = @"C:\sounds\attack.wav";
        editor.Change("attack");
        Assert.Equal(@"C:\sounds\attack.wav", S.AlertSounds["attack"]);
        editor.Clear("attack");
        Assert.False(S.AlertSounds.ContainsKey("attack"));
        _t.Host.FileAnswer = @"C:\sounds\default.wav";
        editor.Change(null);
        Assert.Equal(@"C:\sounds\default.wav", S.AlertSoundFile);
        Assert.Equal("L.S.Sounds.WaitError", editor.CommitWait("attack", "-5"));
        Assert.False(S.SoundCooldowns.ContainsKey("attack"));
        Assert.Null(editor.CommitWait("attack", "12"));
        Assert.Equal(12, S.SoundCooldowns["attack"]);
        _t.Timer.Elapse();
        Assert.Equal(new[] { "save", "applied" }, _t.Calls);
    });

    /// <summary>Plan 27 final review F1: a picked file the sound rule refuses (CustomRuleCheck.LocalSound) is not stored
    /// silently, as the group and rule pickers never did: one toast, the setting as it was. A name Windows keeps for a
    /// device (con.wav) says so; any other refusal says the file is not on a drive of this PC.</summary>
    [Fact]
    public void SoundTable_APickedFileTheRuleRefuses_IsToldWhy_AndNotStored() => Sta.Run(() =>
    {
        var en = TestStrings.English();
        var before = LocalizationService.DetachedStrings;
        LocalizationService.DetachedStrings = key => en.TryGetValue(key, out var text) ? text : null;
        try
        {
            S.AlertSoundFile = @"C:\sounds\default.wav";
            S.AlertSounds["attack"] = @"C:\sounds\attack.wav";
            var editor = new SoundTableEditor(_t.Ctx);

            _t.Host.FileAnswer = @"C:\Sounds\con.wav";
            editor.Change("attack");
            Assert.Equal(new[] { en["L.S.Rules.SoundDeviceName"] }, _t.Host.Toasts);
            Assert.Equal(@"C:\sounds\attack.wav", S.AlertSounds["attack"]);
            _t.Host.Toasts.Clear();
            editor.Change(null);                                              // the default sound is held to the same rule
            Assert.Equal(new[] { en["L.S.Rules.SoundDeviceName"] }, _t.Host.Toasts);
            Assert.Equal(@"C:\sounds\default.wav", S.AlertSoundFile);
            Assert.False(_t.Timer.Armed);                                     // nothing was changed, so nothing is saved
            _t.Host.Toasts.Clear();

            _t.Host.FileAnswer = @"\\server\share\ping.wav";                  // a refusal for another reason keeps its own text
            editor.Change("attack");
            Assert.Equal(new[] { en["L.S.Rules.SoundNotLocal"] }, _t.Host.Toasts);
            Assert.Equal(@"C:\sounds\attack.wav", S.AlertSounds["attack"]);
            Assert.False(_t.Timer.Armed);
        }
        finally { LocalizationService.DetachedStrings = before; }
    });

    [Fact]
    public void Play_SaysSoWhenThereIsNothingToPlay() => Sta.Run(() =>
    {
        var editor = new SoundTableEditor(_t.Ctx);
        S.AlertSounds["attack"] = Path.Combine(_t.Dir.Path, "missing.wav");
        Assert.False(editor.Play("attack"));
        Assert.Single(_t.Host.Toasts);
        Assert.False(AlertSoundPreview.Play(null, 100));
        Assert.False(AlertSoundPreview.Play(Path.Combine(_t.Dir.Path, "missing.wav"), 100));
    });

    [Fact]
    public void Volume_IsShownWithinTheSlider()
    {
        var d = Find("alerts.sounds.volume");
        Assert.Equal(100, d.Get(new AppSettings { AlertSoundVolume = 150 }));
        Assert.Contains("TxtMasterVolume", d.Replaces);
        Assert.Contains("ChkEnableSounds", Find("alerts.sounds.enabled").Replaces);
        Assert.Equal(new[] { "AppSettings.EnableAlertSounds" }, Find("alerts.sounds.enabled").Binds);   // Home's "Play a sound"
    }

    [Fact]
    public void HubDirection_ShowsTheSideTheHubUses()
    {
        var d = Find("alerts.hub.direction");
        Assert.Equal(3, d.Get(new AppSettings { AlertToastDirection = 5 }));   // the stored default, clamped by the hub
        var s = new AppSettings();
        d.Set(s, 1);
        Assert.Equal(1, s.AlertToastDirection);
        Assert.Equal(new object[] { 0, 1, 2, 3 }, d.Options.Select(o => o.Value));
        Assert.Equal(ApplyScope.Save, d.Apply);                                 // App pushes it to the hub on Applied
    }

    [Fact]
    public void HubRows_ShowOnlyWhileTheHubIsOn()
    {
        var off = new AppSettings { AlertHubEnabled = false, AlertHubAutoHide = true };
        foreach (var id in new[] { "alerts.hub.duration", "alerts.hub.direction", "alerts.hub.skipActive", "alerts.hub.autoHide", "alerts.hub.autoHideAfter" })
            Assert.False(Find(id).ShowIf!(off), id);
        Assert.False(Find("alerts.hub.autoHideAfter").ShowIf!(new AppSettings { AlertHubEnabled = true, AlertHubAutoHide = false }));
        Assert.Equal(Setting.ErrRange, Find("alerts.hub.duration").Validate!(0.0));   // 0 closed a toast at once; a negative threw
    }

    [Fact]
    public void ResetPosition_ForgetsThePlace_EvenWithoutAHub()
    {
        S.AlertHubX = 400;
        S.AlertHubY = 300;
        AlertsPages.ResetHubPosition(_t.Ctx);
        Assert.Equal((0, 0), (S.AlertHubX, S.AlertHubY));
        Assert.True(_t.Timer.Armed);
        Assert.Single(_t.Host.Toasts);
        var row = SettingsRegistry.Items.OfType<ActionRow>().Single(r => r.Id == "alerts.hub.positionRow");
        Assert.Contains("OnResetHubPosition", row.Actions.Single().Replaces);
    }
}
