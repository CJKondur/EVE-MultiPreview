using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

public class CharacterPageTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();
    private AppSettings S => _t.Service.Settings;
    private Profile P => CharacterDirectory.Current(S);

    private static SettingDescriptor Card(string name, string id) =>
        CharacterPage.Build(name).Sections.SelectMany(s => s.Items).OfType<SettingItem>().Single(i => i.Id == id).Setting;

    [Fact]
    public void TryBuild_OnlyForCharacterIds()
    {
        var page = CharacterPage.TryBuild("character/Logi")!;
        Assert.Equal(("Logi", "clients.characters", "character"), (page.Title, page.ParentId, page.Template));
        Assert.Null(CharacterPage.TryBuild("clients.characters"));
        Assert.Null(CharacterPage.TryBuild("character/"));
        Assert.Contains(SettingsRegistry.Templates, p => p.Id == CharacterPage.IdFor(CharacterPage.TemplateName));
        Assert.DoesNotContain(SettingsRegistry.Pages, p => p.Template != null);   // never in navigation or search
        Assert.NotNull(SettingsRegistry.Dynamic("character/Scout"));
    }

    [Fact]
    public void Hotkey_IsThatCharactersKey()
    {
        var d = Card("Logi", "character.hotkey");
        Assert.Equal(HotkeyUses.CharacterId("Logi"), d.UseId);
        Assert.Equal(new[] { "Profile.Hotkeys" }, d.Binds);
    }

    [Fact]
    public void Show_StoresVisibilityOnly()
    {
        var d = Card("Logi", "character.show");
        d.Set(S, false);
        Assert.Equal(1, S.ThumbnailVisibility["Logi"]);
        Assert.Equal(ApplyScope.Save, d.Apply);
    }

    [Fact]
    public void Label_EmptyRemovesIt_AndTheStyleGoesWithNoColourAndSizeZero()
    {
        Card("Logi", "character.label").Set(S, "  Scout ");
        Assert.Equal("Scout", S.ThumbnailAnnotations["Logi"]);
        Card("Logi", "character.label").Set(S, " ");
        Assert.False(S.ThumbnailAnnotations.ContainsKey("Logi"));
        Card("Logi", "character.labelSize").Set(S, 14.0);
        Card("Logi", "character.labelColor").Set(S, "#FF0000");
        Assert.Equal(("0xff0000", 14), (S.ThumbnailLabelStyles["Logi"].Color, S.ThumbnailLabelStyles["Logi"].Size));   // #RRGGBB from the picker is stored as 0xrrggbb
        Card("Logi", "character.labelSize").Set(S, 0.0);
        Card("Logi", "character.labelColor").Set(S, "");
        Assert.False(S.ThumbnailLabelStyles.ContainsKey("Logi"));
        Assert.Null(Card("Logi", "character.labelColor").Validate!(""));             // empty = the thumbnail text colour
        Assert.Equal(Setting.ErrColor, Card("Logi", "character.labelColor").Validate!("blue-ish"));
    }

    [Fact]
    public void Colours_FirstEditMakesTheEntryWithTheOldDefaults()
    {
        var d = Card("Logi", "character.colorInactive");
        Assert.Equal(CharacterFields.DefaultInactive, d.Get(S));
        Assert.False(S.CustomColors.ContainsKey("Logi"));                            // reading writes nothing
        d.Set(S, "#112233");                                                          // the picker's #RRGGBB is stored as 0xrrggbb
        var e = S.CustomColors["Logi"];
        Assert.Equal((CharacterFields.DefaultBorder, CharacterFields.DefaultText, "0x112233"), (e.Border, e.Text, e.InactiveBorder));
        Assert.Equal(ApplyScope.Thumbnails, d.Apply);
        Card("Logi", "character.colorActive").Set(S, "0xAABBCC");                     // other formats stay as entered
        Assert.Equal("0xAABBCC", S.CustomColors["Logi"].Border);
        Assert.Contains(CharacterPage.Template.Sections.SelectMany(s => s.Items), i => i.Id == "character.colorText");   // painted now
    }

    [Fact]
    public void Pip_OffKeepsItsPlace_AndOpacityRoundTripsAsPercent()
    {
        var on = Card("Logi", "character.pip");
        on.Set(S, true);
        Assert.Equal(1, S.SecondaryThumbnails["Logi"].Enabled);
        S.SecondaryThumbnails["Logi"].X = 500;
        on.Set(S, false);
        Assert.Equal((0, 500), (S.SecondaryThumbnails["Logi"].Enabled, S.SecondaryThumbnails["Logi"].X));
        var opacity = Card("Logi", "character.pipOpacity");
        foreach (var p in Enumerable.Range(8, 93))
        {
            opacity.Set(S, (double)p);
            Assert.Equal(p, opacity.Get(S));
        }
        Assert.False(opacity.ShowIf!(S));                                              // only while the second thumbnail is on
        Assert.Equal(ApplyScope.Opacity, opacity.Apply);                               // the cheap path; each PiP has its own opacity
        Assert.All(Enumerable.Range(0, 101), p => Assert.Equal(p, OpacityPercent.FromByte(OpacityPercent.ToByte(p))));
    }

    [Fact]
    public void Size_NeedsARunningClientOrASavedPosition()
    {
        Assert.False(CharacterSize.CanApply(_t.Ctx, "Logi"));
        Assert.Equal("L.S.character.size.NeedsLogin", CharacterSize.Apply(_t.Ctx, "Logi", "400", "225"));
        P.ThumbnailPositions["Logi"] = new ThumbnailRect { X = 100, Y = 50, Width = 280, Height = 180 };
        Assert.True(CharacterSize.CanApply(_t.Ctx, "Logi"));
        Assert.Equal(Setting.ErrNotANumber, CharacterSize.Apply(_t.Ctx, "Logi", "wide", "225"));
        Assert.Equal(Setting.ErrRange, CharacterSize.Apply(_t.Ctx, "Logi", "10", "225"));
        Assert.False(_t.Timer.Armed);
        Assert.Null(CharacterSize.Apply(_t.Ctx, "Logi", "400", "225"));
        var rect = P.ThumbnailPositions["Logi"];
        Assert.Equal((100.0, 50.0, 400.0, 225.0), (rect.X, rect.Y, rect.Width, rect.Height));   // keeps its place
        Assert.Equal((400, 225), CharacterSize.Current(_t.Ctx, "Logi"));
        Assert.True(_t.Timer.Armed);
    }

    /// <summary>Review Focus 5: a profile switch with the page open.</summary>
    [Fact]
    public void CharacterPage_FollowsTheProfile()
    {
        P.Hotkeys["Logi"] = new HotkeyBinding { Key = "F1" };
        S.Profiles["PvP"] = new Profile
        {
            Hotkeys = { ["Logi"] = new HotkeyBinding { Key = "F2" } },
            ThumbnailVisibility = { ["Logi"] = 1 },
        };
        using var vm = new ShellVM(_t.Ctx, SettingsRegistry.Pages, a => a(), SettingsRegistry.Dynamic);
        vm.Navigate(CharacterPage.IdFor("Logi"));
        var hotkey = (SettingVM)vm.Current!.Find("character.hotkey")!;
        var show = (SettingVM)vm.Current.Find("character.show")!;
        Assert.Equal(("F1", true), (hotkey.HotkeyDisplay, show.IsOn));
        _t.Service.SwitchProfile("PvP");
        Assert.Equal(("F2", false), (hotkey.HotkeyDisplay, show.IsOn));
        _t.Host.HotkeyAnswer = "F3";
        hotkey.CaptureHotkeyCommand.Execute(null);
        Assert.Equal("F3", S.Profiles["PvP"].Hotkeys["Logi"].Key);
        Assert.Equal("F1", S.Profiles["Default"].Hotkeys["Logi"].Key);
    }

    [Fact]
    public void NeverMinimize_IsCaseInsensitiveAndListedOnce()
    {
        var d = Card("Logi", "character.neverMinimize");
        P.DontMinimizeClients.Add("logi");
        Assert.Equal(true, d.Get(S));
        d.Set(S, true);
        Assert.Single(P.DontMinimizeClients);
        d.Set(S, false);
        Assert.Empty(P.DontMinimizeClients);
    }

    [Fact]
    public void Core_AutomaticRemovesTheEntry_AndClearsAPinThisPcCantUse()
    {
        var d = Card("Logi", "character.core");
        Assert.Equal(1 + Environment.ProcessorCount, d.Options.Count);
        d.Set(S, 0);
        Assert.Equal(0, S.PerClientCores["Logi"]);
        d.Set(S, CharacterFields.AutoCore);
        Assert.False(S.PerClientCores.ContainsKey("Logi"));
        S.PerClientCores["Logi"] = 9999;                                    // a core this PC doesn't have
        Assert.Equal(9999, d.Get(S));                                       // shown as itself: no choice is selected
        Assert.DoesNotContain(d.Options, o => (int)o.Value == 9999);
        var warning = CharacterPage.Build("Logi").Sections.SelectMany(s => s.Items).OfType<InfoItem>().Single(i => i.Id == "character.coreStale");
        Assert.True(warning.ShowIf!(S));
        Assert.Equal(9999, warning.Args!(_t.Ctx).Single());
        d.Set(S, CharacterFields.AutoCore);                                 // Automatic now differs from the shown value, so it clears the pin
        Assert.False(S.PerClientCores.ContainsKey("Logi"));
        Assert.False(warning.ShowIf!(S));
        S.PerClientCores["Logi"] = -1;                                      // -1 is Automatic spelled out, not a stale pin
        Assert.Null(CharacterFields.StalePin(S, "Logi"));
        Assert.False(warning.ShowIf!(S));
    }

    /// <summary>A stored size under the slider's 80 px floor, or a second-thumbnail opacity under 8 %, shows the floor
    /// and is not rewritten by opening the page (Plan 3b's open question, checked off-screen).</summary>
    [Fact]
    public void SlidersBelowTheirFloor_ShowTheFloorAndWriteNothing() => Sta.Run(() =>
    {
        S.ThumbnailStartLocation.Width = 60;
        S.ThumbnailStartLocation.Height = 34;
        P.Hotkeys["Logi"] = new HotkeyBinding();
        S.SecondaryThumbnails["Logi"] = new SecondaryThumbnailSettings { Enabled = 1, Opacity = 10 };   // 4 %
        var before = JsonSerializer.Serialize(S);
        using var h = new ShellHarness(_t.Service, ShellHarness.English());
        h.Open(HomePage.Id, pumpMs: 300);
        Assert.Equal(80.0, ((SettingVM)h.Shell.Vm.Current!.Find("home.size")!).Number);
        h.Open(CharacterPage.IdFor("Logi"), pumpMs: 300);
        Assert.Equal(8.0, ((SettingVM)h.Shell.Vm.Current!.Find("character.pipOpacity")!).Number);
        Assert.False(h.Timer.Armed);
        Assert.Equal(before, JsonSerializer.Serialize(S));
    });

    [Fact]
    public void Volume_FullRemovesTheEntry()
    {
        var d = Card("Logi", "character.volume");
        d.Set(S, 40.0);
        Assert.Equal(40, S.PerClientAudioVolume["Logi"]);
        d.Set(S, 100.0);
        Assert.False(S.PerClientAudioVolume.ContainsKey("Logi"));
        Assert.Equal(100, d.Get(S));
        Assert.Equal(ApplyScope.Save, d.Apply);
    }

    [Fact]
    public void StatsCategory_DefaultOnOffAndMixed()
    {
        var damage = Card("Logi", "character.statsDamage");
        Assert.Equal(0, damage.Get(S));
        damage.Set(S, 1);
        Assert.Equal(StatMetrics.DpsMask, S.PerCharacterStats["Logi"].ForcedOn);
        damage.Set(S, 2);
        Assert.Equal((StatMetrics.None, StatMetrics.DpsMask), (S.PerCharacterStats["Logi"].ForcedOn, S.PerCharacterStats["Logi"].ForcedOff));
        S.PerCharacterStats["Logi"].SetOverrideState(StatMetrics.DpsOut, null);   // one number set apart (the old editor)
        Assert.Equal(3, damage.Get(S));                                           // mixed: no option is selected
        Assert.DoesNotContain(damage.Options, o => (int)o.Value == 3);
        damage.Set(S, 0);
        Assert.False(S.PerCharacterStats.ContainsKey("Logi"));                    // nothing forced: no entry
    }

    [Fact]
    public void CropLink_ShowsOnlyOnceTheCropPageExists()
    {
        var row = CharacterPage.Build("Logi").Sections.SelectMany(s => s.Items).OfType<ActionRow>().Single(r => r.Id == "character.cropsLink");
        Assert.Equal(SettingsRegistry.Page(CharacterPage.CropsPageId) != null, row.ShowIf!(S));
    }

    [Fact]
    public void CropCount_IgnoresCase()
    {
        S.Crops["logi"] = new List<CropDefinition> { new(), new() };
        var row = CharacterPage.Build("Logi").Sections.SelectMany(s => s.Items).OfType<InfoItem>().Single(r => r.Id == "character.cropCount");
        Assert.Equal(2, row.Args!(_t.Ctx)[0]);
    }

    /// <summary>Review Focus 4.</summary>
    [Fact]
    public void Forget_PurgesEveryStoreInEveryProfile()
    {
        S.Profiles["PvP"] = new Profile();
        foreach (var (p, who) in new[] { (P, "Xyzzy"), (S.Profiles["PvP"], "xyzzy") })   // the same character, other case
        {
            foreach (var name in new[] { who, "Bravo" })
            {
                p.Hotkeys[name] = new HotkeyBinding { Key = "F1" };
                p.ThumbnailVisibility[name] = 1;
                p.ThumbnailPositions[name] = new ThumbnailRect { X = 1, Y = 2, Width = 3, Height = 4 };
                p.CustomColors[name] = new CustomColorEntry();
                p.SecondaryThumbnails[name] = new SecondaryThumbnailSettings();
                p.PerClientCores[name] = 1;
                p.PerClientAudioVolume[name] = 50;
                p.Crops[name] = new List<CropDefinition> { new() };
                p.ClientPositions[name] = new ClientPosition();
                p.DontMinimizeClients.Add(name);
                p.ClientSlotExcluded.Add(name);
            }
            p.ClientSlots.Add(new ClientSlot { Name = "Main", Characters = { who, "Bravo" } });
            p.HotkeyGroups["Fleet"] = new HotkeyGroup { Characters = { who, "Bravo" } };
            p.Groups["Old"] = new ThumbnailGroup { Name = "Old", Members = { who, "Bravo" } };
        }
        foreach (var name in new[] { "Xyzzy", "Bravo" })
        {
            S.ThumbnailAnnotations[name] = "label";
            S.ThumbnailLabelStyles[name] = new ThumbnailLabelStyle { Size = 9 };
            S.PerCharacterStats[name] = new CharacterStatSettings { ForcedOn = StatMetrics.DpsOut };
            S.StatWindowPositions[name] = new ThumbnailRect();
            S.QuickSwitchCardOrder.Add(name);
        }
        S.ThumbnailGroups.Add(new ThumbnailGroup { Name = "Wing", Members = { "XYZZY", "Bravo" } });

        CharacterForget.Purge(S, "Xyzzy");

        var json = JsonSerializer.Serialize(S);
        Assert.DoesNotContain("xyzzy", json, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(2, S.Profiles.Values.Sum(p => p.Hotkeys.Count));                 // Bravo, once per profile
        Assert.Equal(new[] { "Bravo" }, S.ThumbnailGroups.Single().Members);          // the group itself stays
        Assert.Equal(new[] { "Bravo" }, S.Profiles["PvP"].ClientSlots.Single().Characters);
        Assert.Equal(new[] { "Bravo" }, S.QuickSwitchCardOrder);

        // Bravo survives untouched in every store the test seeded, in each profile.
        foreach (var p in S.Profiles.Values)
        {
            Assert.Equal("F1", p.Hotkeys["Bravo"].Key);
            Assert.Equal(1, p.ThumbnailVisibility["Bravo"]);
            Assert.Equal((1, 2, 3, 4), (p.ThumbnailPositions["Bravo"].X, p.ThumbnailPositions["Bravo"].Y, p.ThumbnailPositions["Bravo"].Width, p.ThumbnailPositions["Bravo"].Height));
            Assert.True(p.CustomColors.ContainsKey("Bravo"));
            Assert.True(p.SecondaryThumbnails.ContainsKey("Bravo"));
            Assert.Equal(1, p.PerClientCores["Bravo"]);
            Assert.Equal(50, p.PerClientAudioVolume["Bravo"]);
            Assert.Single(p.Crops["Bravo"]);
            Assert.True(p.ClientPositions.ContainsKey("Bravo"));
            Assert.Contains("Bravo", p.DontMinimizeClients);
            Assert.Contains("Bravo", p.ClientSlotExcluded);
            Assert.Equal("Main", p.ClientSlots.Single().Name);
            Assert.Equal(new[] { "Bravo" }, p.HotkeyGroups["Fleet"].Characters);
            Assert.Equal(new[] { "Bravo" }, p.Groups["Old"].Members);
        }
        Assert.Equal("label", S.ThumbnailAnnotations["Bravo"]);
        Assert.Equal(9, S.ThumbnailLabelStyles["Bravo"].Size);
        Assert.Equal(StatMetrics.DpsOut, S.PerCharacterStats["Bravo"].ForcedOn);
        Assert.True(S.StatWindowPositions.ContainsKey("Bravo"));
        Assert.Equal("Wing", S.ThumbnailGroups.Single().Name);
    }

    [Fact]
    public void ForgetInteractive_AsksFirst_ThenSavesAndReturnsToCharacters()
    {
        P.Hotkeys["Logi"] = new HotkeyBinding { Key = "F1" };
        _t.Host.ConfirmAnswer = false;
        CharacterForget.ForgetInteractive(_t.Ctx, "Logi");
        Assert.True(P.Hotkeys.ContainsKey("Logi"));
        Assert.Empty(_t.Host.Navigations);
        _t.Host.ConfirmAnswer = true;
        CharacterForget.ForgetInteractive(_t.Ctx, "Logi");
        Assert.False(P.Hotkeys.ContainsKey("Logi"));
        Assert.Equal(new[] { "save", "thumbnails", "crops", "applied" }, _t.Calls);  // saved at once, re-applied
        Assert.Equal((ClientsPages.CharactersId, (string?)null), _t.Host.Navigations.Last());
        Assert.Single(_t.Host.Toasts);
        Assert.Equal(2, _t.Host.Confirms.Count);
    }

    [Fact]
    public void ColourPicker_KeepsThePalette() =>
        Assert.Contains("AppSettings.CustomColorPalette", SettingsRegistry.ShellBinds);

    [Fact]
    public void CharacterPage_RendersOffScreen() => Sta.Run(() =>
    {
        P.Hotkeys["Logi"] = new HotkeyBinding { Key = "F1" };
        using var h = new ShellHarness(_t.Service, ShellHarness.English());
        h.Open(CharacterPage.IdFor("Logi"));
        h.SaveFullPage("page-character");
        var texts = Descendants(h.Shell).OfType<TextBlock>().Select(t => t.Text).ToList();
        Assert.Contains("Logi", texts);
        Assert.Contains(TestStrings.English()["L.S.Page.clients.characters"], texts);
    });

    private static IEnumerable<DependencyObject> Descendants(DependencyObject node)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
        {
            var child = VisualTreeHelper.GetChild(node, i);
            yield return child;
            foreach (var d in Descendants(child)) yield return d;
        }
    }
}
