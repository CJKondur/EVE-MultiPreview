using System.Collections.Generic;
using System.IO;
using System.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS P63: a settings file can come from another player. A sound path to another computer
/// ("\\server\share\x.wav", or the same behind "\\?\") made Windows log in to that computer, with the player's Windows
/// credentials, when the sound played, was previewed, or a file picker opened on its folder. Custom rules and group
/// sounds already refused such a path (CustomRuleCheck.LocalSound); now every sound path is held to that rule where it
/// is used. No test here hands such a path to the disk: every "exists" a test hands in throws when asked.</summary>
public class LocalSoundPathsTests
{
    private const string Unc = @"\\fixture-server\share\ping.wav", Device = @"\\?\UNC\fixture-server\share\ping.wav";
    private const string Local = @"C:\Sounds\ping.wav", Other = @"D:\Sounds\horn.wav";

    private static bool NeverAsked(string path) => throw new InvalidOperationException("the disk was asked for " + path);

    [Fact]
    public void AnEventsOwnSoundOnAnotherComputer_PlaysNothing_AndTheDiskIsNotAsked()
    {
        foreach (var far in new[] { Unc, Device, "//fixture-server/share/ping.wav", "http://fixture-server/ping.wav" })
        {
            var s = new AppSettings { AlertSoundFile = Local };
            s.AlertSounds["attack"] = far;
            Assert.Equal("", AlertSoundChoice.FileFor(s, "attack"));
            Assert.Equal("", AlertSoundChoice.FileToPlay(s, "attack", NeverAsked));
        }
        var ok = new AppSettings { AlertSoundFile = Local };
        ok.AlertSounds["attack"] = Other;
        Assert.Equal(Other, AlertSoundChoice.FileFor(ok, "attack"));
        ok.AlertSounds["attack"] = "   ";
        Assert.Equal("   ", AlertSoundChoice.FileFor(ok, "attack"));      // blank stays "play nothing", as before
        ok.AlertSounds.Remove("attack");
        Assert.Equal(Local, AlertSoundChoice.FileFor(ok, "attack"));      // no own sound: the default, as before
    }

    [Fact]
    public void TheDefaultSoundOnAnotherComputer_IsNoSound()
    {
        foreach (var far in new[] { Unc, Device })
        {
            var s = new AppSettings { AlertSoundFile = far };
            Assert.Null(AlertSoundChoice.FileFor(s, "decloak"));
            Assert.Null(AlertSoundChoice.FileToPlay(s, "decloak", NeverAsked));
        }
    }

    [Fact]
    public void AGroupsSoundOnAnotherComputer_IsNotAsked()
    {
        var s = new AppSettings { AlertSoundFile = Local };
        var asked = new List<string>();
        Assert.Equal(Local, AlertSoundChoice.FileToPlay(s, "attack", path => { asked.Add(path); return true; }, Unc));
        Assert.DoesNotContain(Unc, asked);
        Assert.Equal(Other, AlertSoundChoice.FileToPlay(s, "attack", path => { asked.Add(path); return true; }, Other));
    }

    /// <summary>Plan 27 final review F1: why a path is refused, for the toast. Only a path that LocalSound refuses for
    /// a device's name alone is "device named"; one refused for any other reason, and one that is fine, is not.</summary>
    [Theory]
    [InlineData(@"C:\Sounds\con.wav", true)]
    [InlineData("c:/sounds/COM1/ping.wav", true)]
    [InlineData(@"C:\Sounds\Con.Air (1997)\theme.wav", true)]
    [InlineData(@"C:\Sounds\LPT¹.wav", true)]
    [InlineData(@"  C:\Sounds\nul.mp3  ", true)]
    [InlineData(@"C:\Sounds\ping.wav", false)]
    [InlineData(@"C:\Sounds\console.wav", false)]
    [InlineData(@"\\server\share\con.wav", false)]                    // another computer: that is the reason
    [InlineData("http://host/con.wav", false)]
    [InlineData(@"C:\Sounds\..\con.wav", false)]
    [InlineData(@"C:\Sounds\*.wav", false)]
    [InlineData(@"C:\Sounds\ping.wav.", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void ADeviceNamedPath_IsToldApartFromAnyOtherRefusal(string? path, bool device)
    {
        Assert.Equal(device, CustomRuleCheck.IsDeviceNamed(path));
        if (device) Assert.Equal("", CustomRuleCheck.LocalSound(path));   // it is a refusal to begin with
    }

    [Fact]
    public void TheWrapSound_IsOnlyAFileOnThisPc()
    {
        Assert.Equal("", AlertSoundChoice.WrapSound(new AppSettings { CycleWrapSoundFile = Unc }));
        Assert.Equal("", AlertSoundChoice.WrapSound(new AppSettings { CycleWrapSoundFile = Device }));
        Assert.Equal("", AlertSoundChoice.WrapSound(new AppSettings()));
        Assert.Equal(Local, AlertSoundChoice.WrapSound(new AppSettings { CycleWrapSoundFile = Local }));
    }

    [Fact]
    public void ThePreview_AndThePicker_NeverAskTheDiskForAnotherComputer()
    {
        Assert.False(AlertSoundPreview.Playable(Unc, NeverAsked));
        Assert.False(AlertSoundPreview.Playable(Device, NeverAsked));
        Assert.False(AlertSoundPreview.Playable("  ", NeverAsked));
        Assert.True(AlertSoundPreview.Playable(Local, path => path == Local));
        Assert.False(AlertSoundPreview.Playable(Local, _ => false));

        Assert.Null(SettingsShell.StartFolder(Unc, NeverAsked));
        Assert.Null(SettingsShell.StartFolder(Device, NeverAsked));
        Assert.Null(SettingsShell.StartFolder(null, NeverAsked));
        using var dir = new TempDir();
        var file = dir.File("ping.wav");
        Assert.Equal(Path.GetDirectoryName(file), SettingsShell.StartFolder(file, Directory.Exists));
        Assert.Null(SettingsShell.StartFolder(@"C:\Sounds\ping.wav", _ => false));
    }

    /// <summary>App plays the wrap sound through that rule, the old window's Play button asks it before the disk, and
    /// every Play button of the new window goes through Playable. Read from the source (App and the old window cannot
    /// run in a test).</summary>
    [Fact]
    public void App_TheOldWindow_AndThePreview_UseTheRule()
    {
        var app = SourceText.Code("App.xaml.cs");
        Assert.Contains("var wrap = AlertSoundChoice.WrapSound(s);", app);
        Assert.DoesNotContain("File.Exists(s.CycleWrapSoundFile)", app);
        Assert.DoesNotContain("new Uri(s.CycleWrapSoundFile)", app);

        var old = SourceText.Code("Views", "SettingsWindow.Panels2.cs");
        Assert.Contains("EveMultiPreview.Services.CustomRuleCheck.LocalSound(fileTb.Text)", old);
        Assert.DoesNotContain("if (File.Exists(fileTb.Text))", old);

        var preview = SourceText.Code("SettingsUi", "Pages", "Alerts", "SoundTableEditor.cs");
        Assert.Contains("if (!Playable(file, System.IO.File.Exists)) return false;", preview);
        var shell = SourceText.Code("SettingsUi", "SettingsShell.xaml.cs");
        Assert.Contains("var dir = StartFolder(initial, Directory.Exists);", shell);
    }

    /// <summary>IDEAS P15: a built-in tone is written into the settings folder, and it is stored by the pickers' own
    /// rule. A settings folder that rule refuses (a name Windows keeps for a device; no drive letter) gets no file, the
    /// setting stays as it was, and the toast is the picker's own. No disk is asked: such a folder is never written.</summary>
    [Fact]
    public void ABuiltInTone_InASettingsFolderTheRuleRefuses_IsToldWhy_NotWrittenAndNotStored() => Sta.Run(() =>
    {
        var en = TestStrings.English();
        var before = LocalizationService.DetachedStrings;
        LocalizationService.DetachedStrings = key => en.TryGetValue(key, out var text) ? text : null;
        try
        {
            using var dir = new TempDir();
            foreach (var (folder, reason) in new[] { (Path.Combine(dir.Path, "nul", "cfg"), "L.S.Rules.SoundDeviceName"), ("fixture-relative-cfg", "L.S.Rules.SoundNotLocal") })
            {
                var service = new SettingsService(Path.Combine(folder, "EVE MultiPreview.json"));   // never loaded or saved
                var timer = new FakeTimer();
                var host = new FakeHost();
                var applier = new SettingsApplier(() => { }, () => { }, () => { }, () => { }, timer);
                using var rulesDir = new TempDir();
                var rules = new CustomAlertStore(rulesDir.Path);                // the rules live in a temp folder of their own
                rules.Load();
                var ctx = new SettingsContext(service, applier, new AppServices { CustomAlerts = rules }, host);
                service.Settings.ThumbnailGroups.Add(new ThumbnailGroup { Name = "Miners", Members = new() { "Fixture Alpha" } });

                var table = new SoundTableEditor(ctx);
                var group = new GroupSoundsEditor(ctx);
                var ruleEditor = new CustomRulesEditor(ctx) { ChannelNames = () => System.Array.Empty<string>(), RunListing = (list, done) => done(list()) };
                string id = ruleEditor.Add()!.Id;
                table.UseTone("attack", Tone.Ping);
                table.UseTone(null, Tone.Chime);
                group.UseTone(GroupSoundChoices.EveryEvent, Tone.Rising);
                ruleEditor.UseTone(id, Tone.LowAlarm);
                Assert.Equal(new[] { en[reason], en[reason], en[reason], en[reason] }, host.Toasts);
                Assert.Equal("", rules.Rules.Single().Sound);
                Assert.Empty(service.Settings.AlertSounds);
                Assert.Equal("", service.Settings.AlertSoundFile);
                Assert.Equal("", service.Settings.GroupAlertSounds);
                Assert.False(timer.Armed);
                Assert.Empty(Directory.GetFileSystemEntries(dir.Path));            // nothing was written in the settings folder (or created)
                Assert.False(Directory.Exists("fixture-relative-cfg"));
            }
        }
        finally { LocalizationService.DetachedStrings = before; }
    });
}
