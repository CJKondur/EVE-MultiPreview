using System.Collections.Concurrent;
using System.Reflection;
using EveMultiPreview.Services;
using EveMultiPreview.Views;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS P36: a second thumbnail's right-click menu does what the main thumbnail's does, and both menus show the
/// same mute and game volume. The thumbnail is built here but never shown, and no real client is touched: Close client
/// and Edit label are not raised.</summary>
public class PipMenuTests
{
    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;

    /// <summary>The handlers of one of ThumbnailWindow's events (a field-like event's backing field).</summary>
    private static Delegate? Handlers(ThumbnailWindow window, string eventName) =>
        (Delegate?)typeof(ThumbnailWindow).GetField(eventName, Private)!.GetValue(window);

    private static void WireMenu(ThumbnailManager manager, ThumbnailWindow pip) =>
        typeof(ThumbnailManager).GetMethod("WireMenu", Private)!.Invoke(manager, new object[] { pip });

    [Fact]
    public void SecondThumbnail_GetsTheMainThumbnailsMenu() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var manager = new ThumbnailManager(new WindowDiscoveryService(), t.Service);
        var pip = new ThumbnailWindow();
        pip.Initialize(IntPtr.Zero, "Logi", 200, 120, -10000, -10000);
        try
        {
            WireMenu(manager, pip);
            foreach (var name in new[] { "LabelEditRequested", "AlertMuteRequested", "AudioRequested", "CloseClientRequested", "SettingsRequested" })
                Assert.True(Handlers(pip, name) != null, name + " has no handler");
            Assert.NotNull(pip.SystemLookup);
            Assert.NotNull(pip.MuteCheck);                            // IDEAS P98 (4): the menu asks the manager's mute rule

            string? opened = null;
            manager.CharacterSettingsRequested += name => opened = name;
            Handlers(pip, "SettingsRequested")!.DynamicInvoke(pip);   // Open Logi's settings
            Assert.Equal("Logi", opened);
        }
        finally { pip.Cleanup(); pip.Dispose(); t.Service.Dispose(); }
    });

    [Fact]
    public void MuteAndVolume_StayInStepBetweenTheTwoMenus() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var manager = new ThumbnailManager(new WindowDiscoveryService(), t.Service);
        var pip = new ThumbnailWindow();
        pip.Initialize(IntPtr.Zero, "Logi", 200, 120, -10000, -10000);
        try
        {
            var pips = (ConcurrentDictionary<string, ThumbnailWindow>)typeof(ThumbnailManager).GetField("_secondaryThumbnails", Private)!.GetValue(manager)!;
            pips["Logi"] = pip;
            WireMenu(manager, pip);

            Handlers(pip, "AlertMuteRequested")!.DynamicInvoke(pip, 10);   // Mute alerts > For 10 minutes, on the second thumbnail
            Assert.True(manager.IsCharacterAlertMuted("Logi"));
            Assert.NotNull(pip.AlertMutedUntil);
            Assert.NotNull(pip.MutedUntilForMenu());                       // the second thumbnail's menu is handed the mute too
            Handlers(pip, "AlertMuteRequested")!.DynamicInvoke(pip, 0);    // Unmute
            Assert.False(manager.IsCharacterAlertMuted("Logi"));
            Assert.Null(pip.AlertMutedUntil);
            Assert.Null(pip.MutedUntilForMenu());

            manager.SetClientVolume("Logi", 40);                            // the main thumbnail's slider, or the character page
            Assert.Equal(40, pip.AudioVolume);
            Assert.Equal(40, manager.GetClientVolume("Logi"));
        }
        finally { pip.Cleanup(); pip.Dispose(); t.Service.Dispose(); }
    });

    [Fact]
    public void DestroyingTheSecondThumbnail_UnsubscribesItsMenu() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var manager = new ThumbnailManager(new WindowDiscoveryService(), t.Service);
        var pip = new ThumbnailWindow();
        pip.Initialize(IntPtr.Zero, "Logi", 200, 120, -10000, -10000);
        try
        {
            var pips = (ConcurrentDictionary<string, ThumbnailWindow>)typeof(ThumbnailManager).GetField("_secondaryThumbnails", Private)!.GetValue(manager)!;
            pips["Logi"] = pip;
            WireMenu(manager, pip);

            typeof(ThumbnailManager).GetMethod("DestroySecondaryThumbnail", Private)!.Invoke(manager, new object[] { "Logi" });

            foreach (var name in new[] { "LabelEditRequested", "AlertMuteRequested", "AudioRequested", "CloseClientRequested", "SettingsRequested" })
                Assert.Null(Handlers(pip, name));
            Assert.Null(pip.SystemLookup);
            Assert.Null(pip.MuteCheck);
        }
        finally { t.Service.Dispose(); }
    });
}
