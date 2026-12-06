using System.IO;
using System.Linq;
using System.Reflection;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS P5: the settings window's own key (unbound until the player sets one). HotkeyService.RegisterFromSettings
/// already received the "open settings" action and did not use it; the key registers with the other stored hotkeys.</summary>
public class OpenSettingsKeyTests
{
    [Fact]
    public void TheKey_IsUnbound_HasACard_AndAnOlderFileLoadsItUnbound()
    {
        Assert.Equal("", new AppSettings().OpenSettingsHotkey);
        var card = SettingsRegistry.Settings.Single(d => d.Id == "clients.hotkeys.openSettings");
        Assert.Equal((SettingKind.Hotkey, "AppSettings.OpenSettingsHotkey"), (card.Kind, card.Binds.Single()));
        var topic = HelpTopics.ForSetting(card.Id);
        Assert.Equal((ClientsPages.HotkeysId, "app"), (topic!.PageId, topic.Id));
        NewKeys.OlderFileLoads("OpenSettingsHotkey", s => s.OpenSettingsHotkey, "", s => s.OpenSettingsHotkey = "^F11", "^F11");
    }

    /// <summary>The stored action is fired by the same list the registration fills (nothing is registered with Windows:
    /// the hotkeys are only stored until ActivateHotkeys).</summary>
    [Fact]
    public void TheKey_IsRegisteredWithTheOthers_AndOpensSettings() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var manager = new ThumbnailManager(new WindowDiscoveryService(), t.Service);
        using var hotkeys = new HotkeyService();
        try
        {
            const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
            var specs = typeof(HotkeyService).GetField("_storedSpecs", flags)!;
            var paused = typeof(HotkeyService).GetField("_suspended", flags)!;
            int opened = 0;

            var s = t.Service.Settings;
            hotkeys.RegisterFromSettings(s, t.Service.CurrentProfile, manager, () => opened++);
            Assert.Empty(Fired(specs, hotkeys, "F11"));        // unbound: nothing stored for it

            s.OpenSettingsHotkey = "F11";
            hotkeys.RegisterFromSettings(s, t.Service.CurrentProfile, manager, () => opened++);
            var actions = Fired(specs, hotkeys, "F11");
            Assert.NotEmpty(actions);
            actions[0]();
            Assert.Equal(1, opened);

            paused.SetValue(hotkeys, true);
            actions[0]();
            Assert.Equal(1, opened);                           // paused: the key does nothing
            paused.SetValue(hotkeys, false);
            actions[0]();
            Assert.Equal(2, opened);

            s.OpenSettingsHotkey = "+XButton1";
            hotkeys.RegisterFromSettings(s, t.Service.CurrentProfile, manager, () => opened++);
            Assert.Equal(new[] { "XBUTTON1" }, hotkeys.HookedMouseButtons);
        }
        finally { t.Service.Dispose(); }

        var code = File.ReadAllText(RepoPaths.File("Services", "HotkeyService.cs")).Replace("\r\n", "\n");
        Assert.Contains("StoreAhkHotkey(settings.OpenSettingsHotkey, () =>\n        {\n            if (_suspended) return;\n            openSettings();\n        });", code);
    });

    private static List<Action> Fired(FieldInfo specs, HotkeyService hotkeys, string hotkey)
    {
        var all = (System.Collections.IEnumerable)specs.GetValue(hotkeys)!;
        var found = new List<Action>();
        foreach (var spec in all)
        {
            var type = spec.GetType();
            if ((string)type.GetProperty("Hotkey")!.GetValue(spec)! == hotkey)
                found.Add((Action)type.GetProperty("Action")!.GetValue(spec)!);
        }
        return found;
    }

    [Fact]
    public void TheKey_IsNotACycleKey() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var manager = new ThumbnailManager(new WindowDiscoveryService(), t.Service);
        using var hotkeys = new HotkeyService();
        try
        {
            var s = t.Service.Settings;
            s.OpenSettingsHotkey = "F11";
            hotkeys.RegisterFromSettings(s, t.Service.CurrentProfile, manager, () => { });
            Assert.DoesNotContain(0x7A, EveMultiPreview.Interop.User32.CycleKeysToIgnore);      // F11
        }
        finally { t.Service.Dispose(); }

        var code = File.ReadAllText(RepoPaths.File("Services", "HotkeyService.cs")).Replace("\r\n", "\n");
        Assert.DoesNotContain("RegisterCycleKeyIgnore(settings.OpenSettingsHotkey)", code);
    });

    /// <summary>The old window's conflict list holds the key under its card's name.</summary>
    [Fact]
    public void TheOldWindow_KnowsTheKey()
    {
        var old = SourceText.Code("Views", "SettingsWindow.Panels2.cs");
        var en = TestStrings.English();
        Assert.Contains($"Add(EveMultiPreview.Services.LocalizationService.Str(\"L.S.clients.hotkeys.openSettings\", \"{en["L.S.clients.hotkeys.openSettings"]}\"), S.OpenSettingsHotkey);", old);
    }

    [Fact]
    public void TheWords_AreInNineLanguages() => NewKeys.InNineLanguages(
        "L.S.clients.hotkeys.openSettings", "L.S.clients.hotkeys.openSettings.Desc");
}
