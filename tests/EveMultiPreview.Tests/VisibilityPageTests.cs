using System.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

public class VisibilityPageTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();
    private AppSettings S => _t.Service.Settings;

    private static SettingDescriptor Find(string id) => SettingsRegistry.Settings.Single(s => s.Id == id);

    [Fact]
    public void AlwaysOnTop_RepinsThumbnailsAndCrops_TheRestOnlySave()
    {
        Assert.Equal(ApplyScope.Thumbnails | ApplyScope.Crops, Find("thumbs.visibility.alwaysOnTop").Apply);
        foreach (var id in new[] { "thumbs.visibility.aboveClients", "thumbs.visibility.hideOnLostFocus", "thumbs.visibility.hideActive", "thumbs.visibility.hideLone" })
            Assert.Equal(ApplyScope.Save, Find(id).Apply);
    }

    [Fact]
    public void LoginMark_ColourOnlyForTheBorderStyles()
    {
        var style = Find("thumbs.visibility.notLoggedIn");
        Assert.Equal(new object[] { "none", "text", "border", "dim" }, style.Options.Select(o => o.Value));
        Assert.Equal(ApplyScope.Thumbnails, style.Apply);
        var colour = Find("thumbs.visibility.notLoggedInColor");
        Assert.True(colour.ShowIf!(new AppSettings { NotLoggedInIndicator = "border" }));
        Assert.True(colour.ShowIf!(new AppSettings { NotLoggedInIndicator = "color" }));
        Assert.False(colour.ShowIf!(new AppSettings { NotLoggedInIndicator = "text" }));
        Assert.Equal(Setting.ErrColor, colour.Validate!("rgb(1,2,3)"));
    }

    [Fact]
    public void PipTable_UsesTheCharacterPageRules() => Sta.Run(() =>
    {
        S.SecondaryThumbnails["Logi"] = new SecondaryThumbnailSettings { Enabled = 0, Opacity = 180, X = 500 };
        var editor = new PipEditor(_t.Ctx);
        Assert.Equal(new[] { "Logi" }, editor.Names);
        Assert.False(_t.Timer.Armed);                                        // building the table writes nothing
        editor.SetOn("Logi", true);
        Assert.True(CharacterFields.PipOn(S, "Logi"));
        editor.SetOn("Logi", false);
        Assert.Equal((0, 500), (S.SecondaryThumbnails["Logi"].Enabled, S.SecondaryThumbnails["Logi"].X));   // off keeps its place
        editor.SetOpacity("Logi", 50);
        Assert.Equal(128, S.SecondaryThumbnails["Logi"].Opacity);            // the character page's percent
        Assert.Equal(50, CharacterFields.PipOpacity(S, "Logi"));
        _t.Timer.Elapse();                                                   // on/off and the first opacity went together: a full reapply
        _t.Calls.Clear();
        editor.SetOpacity("Logi", 60);
        _t.Timer.Elapse();
        Assert.Equal(new[] { "save", "opacity", "applied" }, _t.Calls);      // alone, the cheap path: ApplyOpacityToAll gives each one its own opacity
    });

    [Fact]
    public void PipAdd_SwitchesBackOnAnEntryWithAnotherCase_AndRefusesOneThatIsOn() => Sta.Run(() =>
    {
        S.SecondaryThumbnails["logi"] = new SecondaryThumbnailSettings { Enabled = 0 };
        var editor = new PipEditor(_t.Ctx);
        _t.Host.CharacterAnswer = "Logi";
        editor.Add();
        Assert.Equal(new[] { "logi" }, S.SecondaryThumbnails.Keys);
        Assert.True(CharacterFields.PipOn(S, "logi"));
        Assert.Empty(_t.Host.Toasts);
        editor.Add();
        Assert.Single(_t.Host.Toasts);                                       // already on
    });

    [Fact]
    public void PipRemove_AsksFirst() => Sta.Run(() =>
    {
        S.SecondaryThumbnails["Logi"] = new SecondaryThumbnailSettings();
        var editor = new PipEditor(_t.Ctx);
        _t.Host.ConfirmAnswer = false;
        editor.Remove("Logi");
        Assert.True(S.SecondaryThumbnails.ContainsKey("Logi"));
        _t.Host.ConfirmAnswer = true;
        editor.Remove("Logi");
        Assert.Empty(S.SecondaryThumbnails);
        Assert.Empty(editor.Names);
    });
}
