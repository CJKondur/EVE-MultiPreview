using System.Linq;
using EveMultiPreview.Linux;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using Xunit;

namespace EveMultiPreview.LinuxChecks;

/// <summary>"Keep thumbnails above fullscreen clients": KWin stacks the focused fullscreen window above "always on top"
/// windows, so the Linux app can take EVE clients out of that state. Off by default and shown on Linux only.</summary>
public class DropFullscreenTests
{
    private const string Id = "linux.dropFullscreen";

    [Fact]
    public void TheSwitchIsOffByDefault_AndOnlyLinuxShowsIt()
    {
        Assert.False(new AppSettings().DropClientFullscreen);
        Assert.DoesNotContain(SettingsRegistry.AllPages.SelectMany(p => p.Sections).SelectMany(s => s.Items), i => i.Id == Id);
        var section = LinuxSupport.Pages.SelectMany(p => p.Sections).Single(s => s.Items.Any(i => i.Id == Id));
        Assert.Equal("thumbs.visibility.stacking", section.Id);
        Assert.Contains(LinuxSupport.Topics, t => t.SettingIds.Contains(Id));
    }

    [Fact]
    public void EveryLanguageHasItsTexts_AndTheHelpNamesTheSwitch()
    {
        try
        {
            foreach (var language in new[] { "en", "de", "es", "fr", "it", "ja", "ko", "ru", "zh" })
            {
                LocalizationService.SetLanguage(language);
                var label = LocalizationService.Str("L.S." + Id, "");
                Assert.NotEqual("", label);
                Assert.NotEqual("", LocalizationService.Str("L.S." + Id + ".Desc", ""));
                Assert.Contains("**" + label + "**", LocalizationService.Str(LinuxSupport.Key("L.Help.thumbs.visibility.stacking.Body"), ""));
            }
        }
        finally { LocalizationService.SetLanguage("en"); }
    }

    [Fact]
    public void TheLinuxAppReadsTheSwitch() =>
        Assert.True(DumpConsumers.LinuxApp().Has(typeof(AppSettings).GetProperty(nameof(AppSettings.DropClientFullscreen))!.GetGetMethod()!));
}
