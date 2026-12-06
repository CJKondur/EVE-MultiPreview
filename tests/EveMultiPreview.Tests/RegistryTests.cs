using System.Collections.Generic;
using System.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

public class RegistryTests
{
    // ── The rules catch broken samples ──

    [Fact]
    public void UndeclaredWrites_CatchesASetterThatWritesTwoProperties()
    {
        var bad = Setting.Custom("test.bad", SettingKind.Toggle, s => s.SimpleMode,
            (s, v) => { s.SimpleMode = (bool)v!; s.ShowSessionTimer = (bool)v!; },
            binds: new[] { "AppSettings.SimpleMode" });
        Assert.Contains(RegistryChecks.UndeclaredWrites(new[] { bad }), p => p.Contains("ShowSessionTimer"));
    }

    [Fact]
    public void UndeclaredWrites_AcceptsAProxiedProfileSetting()
    {
        var ok = Setting.Slider("test.opacity", s => s.ThumbnailOpacity, 0, 100);
        Assert.Empty(RegistryChecks.UndeclaredWrites(new[] { ok }));
    }

    [Fact]
    public void PropertyPath_BindsTheTopLevelPropertyOfANestedPath()
    {
        var d = Setting.Number("test.margin", s => s.ThumbnailTextMargins.X, 0, 50);
        Assert.Equal(new[] { "AppSettings.ThumbnailTextMargins" }, d.Binds);
        var cfg = new AppSettings();
        d.Set(cfg, 12.0);
        Assert.Equal(12.0, cfg.ThumbnailTextMargins.X);
    }

    [Fact]
    public void PropertyPath_ConvertsSliderDoublesToIntAndIntsToEnums()
    {
        var cfg = new AppSettings();
        Setting.Slider("test.size", s => s.SettingsUiFontSize, 9, 20).Set(cfg, 14.4);
        Assert.Equal(14, cfg.SettingsUiFontSize);
        Setting.Choice("test.startup", s => s.StartupSettings, new[] { new ChoiceOption(StartupSettingsMode.Open, "x") }).Set(cfg, 2);
        Assert.Equal(StartupSettingsMode.OpenMinimized, cfg.StartupSettings);
    }

    [Theory]
    [InlineData(5.0, null)]
    [InlineData(0.0, Setting.ErrRange)]
    [InlineData(11.0, Setting.ErrRange)]
    [InlineData(null, Setting.ErrNotANumber)]
    public void Number_ValidatesItsRange(double? value, string? expected)
    {
        var d = Setting.Number("test.n", s => s.CycleDelayMs, 1, 10);
        Assert.Equal(expected, d.Validate!(value));
    }

    [Theory]
    [InlineData("#4CC2FF", true)]
    [InlineData("0xFF0000", true)]
    [InlineData("rgb(1,2,3)", true)]
    [InlineData("blue-ish", false)]
    [InlineData("rgb(300,0,0)", false)]
    [InlineData("", false)]
    public void Color_AcceptsTheFormatsTheAppParses(string input, bool ok) =>
        Assert.Equal(ok, Setting.Color("test.c", s => s.ThumbnailBackgroundColor).Validate!(input) == null);

    // ── The real registry ──

    [Fact]
    public void RealRegistry_SettersWriteOnlyWhatTheyDeclare() =>
        Assert.Empty(RegistryChecks.UndeclaredWrites(SettingsRegistry.Settings));

    [Fact]
    public void RealRegistry_EverySettingHasAnApplyScope() =>
        Assert.Empty(RegistryChecks.MissingApplyScope(SettingsRegistry.Settings));

    [Fact]
    public void RealRegistry_IdsAreUnique()
    {
        var ids = SettingsRegistry.AllPages.Select(p => "page:" + p.Id)
            .Concat(SettingsRegistry.AllPages.SelectMany(p => p.Sections).Select(s => "section:" + s.Id))
            .Concat(SettingsRegistry.Items.Select(i => "item:" + i.Id))
            .Concat(SettingsRegistry.Actions.Select(a => "action:" + a.Id))
            .ToList();
        var dupes = ids.GroupBy(i => i).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        Assert.True(dupes.Count == 0, "Duplicate ids: " + string.Join(", ", dupes));
    }

    [Fact]
    public void RealRegistry_EveryResourceKeyHasEnglish()
    {
        var en = TestStrings.English();
        var keys = new List<string> { Setting.ErrNotANumber, Setting.ErrRange, Setting.ErrColor };
        foreach (var p in SettingsRegistry.AllPages)
        {
            keys.Add(p.TitleKey);
            keys.Add(p.DescKey);
            keys.Add("L.S.Nav." + p.Group);
            keys.AddRange(p.Sections.Select(s => s.TitleKey));
        }
        foreach (var d in SettingsRegistry.Settings)
        {
            keys.Add(d.LabelKey);
            keys.AddRange(d.Options.Where(o => o.Literal == null).Select(o => o.LabelKey));
            if (d.UnitKey != null) keys.Add(d.UnitKey);
        }
        foreach (var r in SettingsRegistry.Items.OfType<ActionRow>()) keys.Add(r.LabelKey);
        foreach (var a in SettingsRegistry.Actions)
        {
            keys.Add(a.LabelKey);
            if (a.Confirm) keys.Add(a.ConfirmKey);
        }
        foreach (var i in SettingsRegistry.Items.OfType<InfoItem>()) keys.Add(i.TextKey);
        var missing = keys.Distinct().Where(k => !en.ContainsKey(k)).ToList();
        Assert.True(missing.Count == 0, "Keys with no English in Strings.en.xaml: " + string.Join(", ", missing));
    }
}
