using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using EveMultiPreview.Views;

namespace EveMultiPreview.Tests;

/// <summary>The reports of #138.</summary>
public class Issue138Tests
{
    private const string A = "Fixture Alpha", B = "Fixture Bravo";
    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;

    private static AppSettings Reloaded(AppSettings s) =>
        SettingsService.ParseJson(JsonSerializer.Serialize(AhkConfigRoot.FromAppSettings(s)));

    // ── settings ──

    [Fact]
    public void AlertBorderWidth0_SurvivesARestart()
    {
        Assert.Equal(0, Reloaded(new AppSettings { AlertBorderThickness = 0 }).AlertBorderThickness);
        Assert.Equal(3, Reloaded(new AppSettings { AlertBorderThickness = -1 }).AlertBorderThickness);
    }

    [Fact]
    public void ShortNotes_AreOnUntilTurnedOff_AndNothingIsShownThen()
    {
        NewKeys.OlderFileLoads("ShowPointerNotes", x => x.ShowPointerNotes, true, x => x.ShowPointerNotes = false, false);
        var show = SourceText.Code("Services", "ThumbnailManager.cs");
        show = show[show.IndexOf("public void ShowTooltipFeedback(string message)", StringComparison.Ordinal)..];
        Assert.StartsWith("if (!_settings.Settings.ShowPointerNotes) return;", show[(show.IndexOf('{') + 1)..].TrimStart());
        Assert.True(show.IndexOf("Views.NoActivate.Apply(_tooltipWindow);", StringComparison.Ordinal) < show.IndexOf("_tooltipWindow.Show();", StringComparison.Ordinal));
        var linux = SourceText.Code("Linux/Alerts.cs");
        Assert.Contains("if (!NotesOn) return;", linux);
        Assert.Contains("NotesOn = S.ShowPointerNotes;", linux);
    }

    // ── colour groups per profile ──

    /// <summary>An older file has one list: every profile starts with a copy of it, and an edit in one leaves the others.</summary>
    [Fact]
    public void ColourGroups_AreCopiedFromTheSharedList_ThenEachProfilesOwn()
    {
        var old = new AhkConfigRoot { Profiles = new() { ["Default"] = new AhkProfile(), ["PvP"] = new AhkProfile() } };
        old.GlobalSettings.ThumbnailGroups = new() { new ThumbnailGroup { Name = "Fleet", Color = "#111111", Members = { A } } };
        var s = old.ToAppSettings();
        s.LastUsedProfile = "Default";
        Assert.All(s.Profiles.Values, p => Assert.Equal(new[] { A }, Assert.Single(p.ThumbnailGroups).Members));

        s.ThumbnailGroups[0].Color = "#222222";
        s.ThumbnailGroups[0].Members.Add(B);
        s = Reloaded(s);
        Assert.Equal(("#222222", 2), (s.Profiles["Default"].ThumbnailGroups[0].Color, s.Profiles["Default"].ThumbnailGroups[0].Members.Count));
        Assert.Equal(("#111111", 1), (s.Profiles["PvP"].ThumbnailGroups[0].Color, s.Profiles["PvP"].ThumbnailGroups[0].Members.Count));

        // A profile whose last group was deleted does not get the shared list back, whichever profile is current.
        s.Profiles["PvP"].ThumbnailGroups.Clear();
        Assert.Empty(Reloaded(s).Profiles["PvP"].ThumbnailGroups);
        s.LastUsedProfile = "PvP";
        var again = Reloaded(s);
        Assert.Empty(again.Profiles["PvP"].ThumbnailGroups);
        Assert.Single(again.Profiles["Default"].ThumbnailGroups);
    }

    [Fact]
    public void Groups_ShareANameAcrossProfiles_AndARenameReachesThemAll()
    {
        var s = new AppSettings();
        s.Profiles["PvP"] = new Profile { ThumbnailGroups = { new ThumbnailGroup { Name = "Fleet", Color = "#333333" } } };
        var mine = MergedGroups.New(s, "Fleet");                                  // only the other profile has one
        Assert.NotNull(mine);
        Assert.Null(MergedGroups.New(s, "Fleet"));
        MergedGroups.SetColor(s, mine!, "#444444");
        Assert.Equal("#333333", s.Profiles["PvP"].ThumbnailGroups[0].Color);
        Assert.True(MergedGroups.Rename(s, mine!, "Main"));
        Assert.Equal(("Main", "Main"), (s.ThumbnailGroups[0].Name, s.Profiles["PvP"].ThumbnailGroups[0].Name));
        MergedGroups.Delete(s, mine!, everywhere: true);
        Assert.Empty(s.ThumbnailGroups);
        Assert.Single(s.Profiles["PvP"].ThumbnailGroups);                         // another profile's stays
    }

    // ── the log reader ──

    /// <summary>A client that starts after MultiPreview: the system its log already names is told, once, without an alert.</summary>
    [Fact]
    public void ALateClientsSystem_IsTold_WithoutAnAlert()
    {
        using var dir = new TempDir();
        var chat = Directory.CreateDirectory(Path.Combine(dir.Path, "Chatlogs")).FullName;
        var game = Directory.CreateDirectory(Path.Combine(dir.Path, "Gamelogs")).FullName;
        using var monitor = new LogMonitorService();
        var raised = new List<string>();
        monitor.SetCooldown(0);
        monitor.AlertTriggered += (_, type, _) => raised.Add("alert:" + type);
        monitor.SystemChanged += (who, system) => raised.Add(who + ":" + system);
        monitor.Reconfigure(chat, game, chatEnabled: true, gameEnabled: true);
        monitor.PollOnce();
        Assert.Empty(raised);

        var stamp = DateTime.UtcNow;
        File.WriteAllText(Path.Combine(chat, $"Local_{stamp:yyyyMMdd_HHmmss}_9900000001.txt"),
            "\r\n\r\n        ---------------------------------------------------------------\r\n\r\n" +
            "          Channel ID:      local\r\n          Channel Name:    Local\r\n" +
            $"          Listener:        {A}\r\n          Session started: {stamp:yyyy.MM.dd HH:mm:ss}\r\n" +
            "        ---------------------------------------------------------------\r\n\r\n" +
            $"\uFEFF[ {stamp:yyyy.MM.dd HH:mm:ss} ] EVE System > Channel changed to Local : Jita\r\n", Encoding.Unicode);
        monitor.PollOnce();
        Assert.Equal(new[] { A + ":Jita" }, raised);
        monitor.PollOnce();
        Assert.Single(raised);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void InPveMode_AnNpcsHit_DoesNotLightTheUnderFireBorder(bool pve, bool suppressed)
    {
        using var golden = new GoldenLog(pveMode: pve);
        var hits = new List<DamageEvent>();
        golden.Monitor.DamageReceived += hits.Add;
        golden.Game("[ 2026.01.01 00:00:01 ] (combat) <color=0xffcc0000><b>120</b> <color=0x77ffffff><font size=10>from</font> <b><color=0xffffffff>Guristas Saboteur</b><font size=10><color=0x77ffffff> - Scourge Light Missile - Hits");
        var hit = Assert.Single(hits);
        Assert.True(hit.IsNpc);
        Assert.Equal(suppressed, hit.SuppressUnderFire);
    }

    // ── the thumbnail ──

    private static T Field<T>(object of, string name) => (T)of.GetType().GetField(name, Hidden)!.GetValue(of)!;
    private static int Drawn(ThumbnailWindow t) => (int)typeof(ThumbnailWindow).GetProperty("DrawnBorderThickness", Hidden)!.GetValue(t)!;

    [Fact]
    public void ABorderChangedDuringThePulse_IsTheOneShownAfterIt() => Sta.Run(() =>
    {
        using var thumb = new ThumbnailWindow();
        try
        {
            thumb.Initialize(IntPtr.Zero, A, 200, 120, -20000, -20000);
            var colour = System.Windows.Media.Colors.Orange;
            thumb.SetBorder(colour, 1);
            thumb.SetUnderFire(true);
            Assert.Equal(3, Drawn(thumb));
            thumb.SetBorder(colour, 6);                 // the client became the active one
            Assert.Equal(6, Drawn(thumb));
            thumb.SetUnderFire(false);
            Assert.Equal(6, Drawn(thumb));
        }
        finally { thumb.Cleanup(); }
    });

    [Fact]
    public void AfterALogout_AHiddenThumbnailsTextStaysHidden_AndTheOldNameIsGone() => Sta.Run(() =>
    {
        using var thumb = new ThumbnailWindow();
        try
        {
            thumb.Initialize(IntPtr.Zero, A, 200, 120, -20000, -20000);
            var overlay = Field<TextOverlayWindow>(thumb, "_textOverlay");
            thumb.UpdateCharacterName(A);
            thumb.ShowWithOverlay();
            Assert.True(overlay.IsVisible);
            thumb.HideWithOverlay();
            // What the manager does when the title becomes "EVE".
            thumb.UpdateCharacterName("");
            thumb.SetTextOverlayVisible(true);
            thumb.SetNotLoggedIn(true, "text");
            Assert.False(overlay.IsVisible);
            thumb.ShowWithOverlay();
            Assert.True(overlay.IsVisible);
            Assert.Equal("", ((System.Windows.Controls.TextBlock)overlay.FindName("NameOverlay")).Text);
        }
        finally { thumb.Cleanup(); }
    });

    [Fact]
    public void TheClientInFront_DoesNotPulse()
    {
        var manager = SourceText.Code("Services", "ThumbnailManager.cs");
        Assert.Contains("!InFront(thumb.EveHwnd, Interop.User32.GetForegroundWindow())) thumb.SetUnderFire(true);", manager);
        int sweep = manager.IndexOf("private void ApplyActiveBorders(IntPtr activeHwnd)", StringComparison.Ordinal);
        int stop = manager.IndexOf("thumb.SetUnderFire(false);", sweep, StringComparison.Ordinal);
        Assert.True(sweep > 0 && stop > sweep && stop < manager.IndexOf("ApplyAlertBorder(thumb,", sweep, StringComparison.Ordinal));
    }

    /// <summary>WPF's MediaPlayer throws on a Windows 11 without the old Windows Media Player: nothing uses it.</summary>
    [Fact]
    public void NoSound_NeedsWindowsMediaPlayer()
    {
        foreach (var file in new[] { "App.xaml.cs", "SettingsUi/Pages/Alerts/SoundTableEditor.cs", "Views/SettingsWindow.Panels2.cs" })
            Assert.DoesNotContain("MediaPlayer", SourceText.Code(file));
    }
}
