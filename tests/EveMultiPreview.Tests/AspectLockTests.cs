using System.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS P7 (Plan 19): a switch that keeps the dragged thumbnail's own width-to-height ratio while the mouse
/// resizes it. The maths is in ResizeLimitAndGapTests; here is the key's trail, its card and what the drag hands on.
/// No test starts a drag: the window code is read as text.</summary>
public class AspectLockTests
{
    [Fact]
    public void TheSwitch_IsOff_HasItsCard_AndAnOlderFileLoadsItOff()
    {
        Assert.False(new AppSettings().LockResizeAspect);
        var card = SettingsRegistry.Settings.Single(d => d.Id == "thumbs.appearance.lockAspect");
        Assert.Equal((SettingKind.Toggle, "AppSettings.LockResizeAspect"), (card.Kind, card.Binds.Single()));
        Assert.Equal(ApplyScope.Thumbnails, card.Apply);            // ApplySettings hands each thumbnail the switch
        Assert.Equal(ThumbnailsPages.AppearanceId, SettingsRegistry.PageOf(card.Id)!.Id);
        var topic = HelpTopics.ForSetting(card.Id);
        Assert.Equal(("thumbs.appearance", "size"), (topic!.PageId, topic.Id));
        NewKeys.OlderFileLoads("LockResizeAspect", s => s.LockResizeAspect, false, s => s.LockResizeAspect = true, true);
    }

    /// <summary>The card sits in the size section, right after the "one at a time" switch it belongs with.</summary>
    [Fact]
    public void TheCard_IsInTheSizeSection()
    {
        var section = SettingsRegistry.Page(ThumbnailsPages.AppearanceId)!.Sections.Single(s => s.Id == "thumbs.appearance.size");
        var ids = section.Items.Select(i => i.Id).ToList();
        Assert.Equal(ids.IndexOf("thumbs.appearance.individualResize") + 1, ids.IndexOf("thumbs.appearance.lockAspect"));
    }

    /// <summary>DragTick hands ResizedTo the dragged thumbnail's own start shape only while the switch is on, and
    /// still passes the final width and height to every other thumbnail; ThumbnailManager hands each window the switch.</summary>
    [Fact]
    public void DragTick_PassesTheRatioOnlyWhenTheSwitchIsOn_AndStillResizesAllWithTheFinalSize()
    {
        var code = SourceText.Code("Views", "ThumbnailWindow.cs").Replace("\r\n", "\n");
        int start = code.IndexOf("private void DragTick(", StringComparison.Ordinal);
        var tick = code[start..code.IndexOf("\n    private void StopDrag()", start, StringComparison.Ordinal)];
        var resize = tick[tick.IndexOf("var (newW, newH) = ResizedTo(", StringComparison.Ordinal)..];
        Assert.Contains("LockResizeAspect ? RatioOf(_resizeStartWidth, _resizeStartHeight) : null", resize[..resize.IndexOf(';', StringComparison.Ordinal)]);
        Assert.Equal(1, tick.Split("RatioOf(").Length - 1);
        Assert.Contains("base.Width = newW;", tick);
        Assert.Contains("base.Height = newH;", tick);
        Assert.Contains("ResizeAll?.Invoke(this, newW, newH);", tick);
        Assert.Equal(1, tick.Split("ResizeAll?.Invoke(").Length - 1);
        Assert.Contains("public bool LockResizeAspect { get; set; }", code);

        var manager = SourceText.Code("Services", "ThumbnailManager.cs");
        Assert.Contains("thumb.LockResizeAspect = s.LockResizeAspect;", manager);
    }

    [Fact]
    public void TheWordsAreInNineLanguages() => NewKeys.InNineLanguages(
        "L.S.thumbs.appearance.lockAspect", "L.S.thumbs.appearance.lockAspect.Desc");

    /// <summary>The help of the size topic says where the switch applies, in every language: one sentence added to the body.</summary>
    [Fact]
    public void TheSizeHelp_NamesTheSwitch_InNineLanguages()
    {
        foreach (var language in new[] { "en", "de", "es", "fr", "it", "ja", "ko", "ru", "zh" })
        {
            var strings = TestStrings.Load(language);
            Assert.Contains("**" + strings["L.S.thumbs.appearance.lockAspect"] + "**", strings["L.Help.thumbs.appearance.size.Body"]);
        }
    }
}
