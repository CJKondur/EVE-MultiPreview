using System.IO;
using System.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using EveMultiPreview.Views;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #16: the cheat sheet's own key (unbound until the player sets one), the tray item that opens it
/// without a key, and App's toggle.</summary>
public class HotkeySheetKeyTests
{
    [Fact]
    public void TheKey_IsUnbound_HasACard_AndAnOlderFileLoadsItUnbound()
    {
        Assert.Equal("", new AppSettings().HotkeySheetHotkey);
        var card = SettingsRegistry.Settings.Single(d => d.Id == "clients.hotkeys.sheet");
        Assert.Equal((SettingKind.Hotkey, "AppSettings.HotkeySheetHotkey"), (card.Kind, card.Binds.Single()));
        var topic = HelpTopics.ForSetting(card.Id);
        Assert.Equal((ClientsPages.HotkeysId, "sheet"), (topic!.PageId, topic.Id));
        NewKeys.OlderFileLoads("HotkeySheetHotkey", s => s.HotkeySheetHotkey, "", s => s.HotkeySheetHotkey = "^F12", "^F12");
    }

    [Fact]
    public void TheKey_IsRegisteredWithTheOthers_AndSwitchesNoClient() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var manager = new ThumbnailManager(new WindowDiscoveryService(), t.Service);
        using var hotkeys = new HotkeyService();
        try
        {
            var s = t.Service.Settings;
            s.HotkeySheetHotkey = "+XButton1";
            hotkeys.RegisterFromSettings(s, t.Service.CurrentProfile, manager, () => { });
            Assert.Equal(new[] { "XBUTTON1" }, hotkeys.HookedMouseButtons);
            s.HotkeySheetHotkey = "F12";
            hotkeys.RegisterFromSettings(s, t.Service.CurrentProfile, manager, () => { });
            Assert.DoesNotContain(0x7B, EveMultiPreview.Interop.User32.CycleKeysToIgnore);      // F12
        }
        finally { t.Service.Dispose(); }

        var code = File.ReadAllText(RepoPaths.File("Services", "HotkeyService.cs")).Replace("\r\n", "\n");
        Assert.Contains("StoreAhkHotkey(settings.HotkeySheetHotkey, () =>\n        {\n            if (_suspended) return;\n            HotkeySheetToggled?.Invoke();\n        });", code);
        Assert.DoesNotContain("RegisterCycleKeyIgnore(settings.HotkeySheetHotkey)", code);
        Assert.Contains("public event Action? HotkeySheetToggled;", code);
    });

    [Fact]
    public void TheTrayItem_OpensTheSheet_AndShowsItsKey() => Sta.Run(() =>
    {
        int opened = 0;
        var settings = new AppSettings { HotkeySheetHotkey = "^F12" };
        using var tray = new TrayMenu(new TrayMenuActions { Settings = () => settings, OpenHotkeySheet = () => opened++ });
        var item = tray.Find(TrayCommands.HotkeySheet);
        Assert.Equal(HotkeyText.ToDisplay("^F12"), item.ShortcutKeyDisplayString);
        item.PerformClick();
        Assert.Equal(1, opened);
    });

    /// <summary>App toggles the sheet from the key and from the tray (deferred, as Alert history… is), from the same
    /// list the conflict check reads, and the old window's conflict list holds the key under its card's name.</summary>
    [Fact]
    public void App_AndTheOldWindow_KnowTheKey()
    {
        var app = SourceText.Code("App.xaml.cs");
        Assert.Contains("_hotkeyService.HotkeySheetToggled += ToggleHotkeySheet;", app);
        Assert.Contains("OpenHotkeySheet = () => Application.Current?.Dispatcher.BeginInvoke(new Action(ToggleHotkeySheet)),", app);
        int toggle = app.IndexOf("private void ToggleHotkeySheet()", StringComparison.Ordinal);
        Assert.Contains("SettingsUi.HotkeySheet.Rows(_settings.Settings, SettingsUi.SettingsRegistry.Settings)",
            app[toggle..app.IndexOf("\n    }", toggle, StringComparison.Ordinal)]);

        var old = SourceText.Code("Views", "SettingsWindow.Panels2.cs");
        var en = TestStrings.English();
        Assert.Contains($"Add(EveMultiPreview.Services.LocalizationService.Str(\"L.S.clients.hotkeys.sheet\", \"{en["L.S.clients.hotkeys.sheet"]}\"), S.HotkeySheetHotkey);", old);
    }

    [Fact]
    public void TheWordsAndTheHelp_AreInNineLanguages() => NewKeys.InNineLanguages(
        "L.S.clients.hotkeys.sheet", "L.S.clients.hotkeys.sheet.Desc", "L.Tray.HotkeySheet",
        "L.Help.clients.hotkeys.sheet.Title", "L.Help.clients.hotkeys.sheet.Body");
}
