using System.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS P32 and the per-character text colour: a stats switch for NPC damage, and CustomColorEntry.Text on the
/// thumbnail. Neither changes anything for a file holding the stored defaults.</summary>
public class NpcDamageAndTextColourTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();
    private AppSettings S => _t.Service.Settings;

    private static SettingDescriptor Find(string id) => SettingsRegistry.Settings.Single(s => s.Id == id);
    private static SettingDescriptor Card(string name, string id) =>
        CharacterPage.Build(name).Sections.SelectMany(s => s.Items).OfType<SettingItem>().Single(i => i.Id == id).Setting;

    // ── Count NPC damage ──

    [Fact]
    public void NpcDamage_CountsUntilTheSwitchIsOff()
    {
        var tracker = new StatTrackerService();
        Assert.True(tracker.CountNpcDamage);                       // every hit counts, as every version did
        tracker.RecordDamage("Logi", 100, isIncoming: true, isNpc: true);
        tracker.RecordDamage("Logi", 40, isIncoming: false, isNpc: true);
        Assert.Equal((100.0, 40.0), (tracker.GetSnapshot("Logi").TotalDamageIn, tracker.GetSnapshot("Logi").TotalDamageOut));

        tracker.CountNpcDamage = false;
        tracker.RecordDamage("Logi", 100, isIncoming: true, isNpc: true);
        tracker.RecordDamage("Logi", 40, isIncoming: false, isNpc: true);
        tracker.RecordDamage("Logi", 7, isIncoming: true, isNpc: false);   // a player's hit still counts
        Assert.Equal((107.0, 40.0), (tracker.GetSnapshot("Logi").TotalDamageIn, tracker.GetSnapshot("Logi").TotalDamageOut));
    }

    [Fact]
    public void NpcSwitch_IsOnForEveryOlderFile_AndWritesItsOwnKey()
    {
        var d = Find("tools.stats.countNpc");
        Assert.Equal(new[] { "AppSettings.StatsExcludeNpcDamage" }, d.Binds);
        Assert.Equal(true, d.Get(new AppSettings()));
        d.Set(S, false);
        Assert.True(S.StatsExcludeNpcDamage);
        Assert.Equal(ApplyScope.Save, d.Apply);                     // App passes it on at Applied
        Assert.Equal(ToolsPages.StatsId, SettingsRegistry.PageOf("tools.stats.countNpc")!.Id);
    }

    // ── A character's own text colour ──

    /// <summary>The values an entry holds without a choice keep the profile's text colour: nothing changes for them.</summary>
    [Theory]
    [InlineData("FFFFFF")]          // the model's default, and an AHK file short of text colours
    [InlineData("0xfac57a")]        // what both settings windows seed a new entry with
    [InlineData("0xFAC57A")]
    [InlineData("")]
    public void TextColour_FollowsTheProfileUntilOneIsChosen(string stored)
    {
        S.CustomColorsActive = true;
        S.ThumbnailTextColor = "#EEEEEE";
        S.CustomColors["Logi"] = new CustomColorEntry { Text = stored };
        Assert.Equal("#EEEEEE", ThumbnailManager.TextColourFor(S, "Logi"));
    }

    [Fact]
    public void TextColour_AChosenOneIsPainted_WhilePerCharacterColoursAreOn()
    {
        S.ThumbnailTextColor = "#EEEEEE";
        S.CustomColors["Logi"] = new CustomColorEntry { Text = "#00FF00" };
        Assert.Equal("#EEEEEE", ThumbnailManager.TextColourFor(S, "Logi"));   // per-character colours off
        S.CustomColorsActive = true;
        Assert.Equal("#00FF00", ThumbnailManager.TextColourFor(S, "Logi"));
        Assert.Equal("#EEEEEE", ThumbnailManager.TextColourFor(S, "Scout"));  // no entry
        Assert.Equal("#EEEEEE", ThumbnailManager.TextColourFor(S, ""));       // a login screen
    }

    [Fact]
    public void TextCard_ShowsWhatIsPainted_AndKeepsAPickedColourApartFromTheSeed()
    {
        S.ThumbnailTextColor = "#EEEEEE";
        var d = Card("Logi", "character.colorText");
        Assert.Equal(new[] { "AppSettings.CustomColors" }, d.Binds);
        Assert.Equal(ApplyScope.Thumbnails, d.Apply);
        Assert.Equal("#EEEEEE", d.Get(S));                           // no entry: the profile's colour
        Assert.False(S.CustomColors.ContainsKey("Logi"));            // reading writes nothing
        d.Set(S, "#FAC57A");                                         // the seed's colour, picked on purpose
        var e = S.CustomColors["Logi"];
        Assert.Equal(("#FAC57A", "", ""), (e.Text, e.Border, e.InactiveBorder));   // a text pick leaves both borders empty
        Assert.True(CustomColorEntry.HasOwnText(e.Text));
        Assert.Equal("#FAC57A", d.Get(S));
        Assert.Equal(CharacterFields.DefaultBorder, Card("Logi", "character.colorActive").Get(S));        // the border cards still show their defaults
        Assert.Equal(CharacterFields.DefaultInactive, Card("Logi", "character.colorInactive").Get(S));
        Card("Logi", "character.colorActive").Set(S, "#112233");     // a border edit keeps the chosen text
        Assert.Equal("#FAC57A", S.CustomColors["Logi"].Text);
    }

    /// <summary>A client starts at character select and resolves later; the title-change path paints with the same helper.</summary>
    [Fact]
    public void TextStyle_FollowsTheCharacterAfterATitleChange() => Sta.Run(() =>
    {
        S.CustomColorsActive = true;
        S.ThumbnailTextColor = "#EEEEEE";
        S.CustomColors["Logi"] = new CustomColorEntry { Text = "#00FF00" };
        var thumb = new EveMultiPreview.Views.ThumbnailWindow();
        thumb.Initialize(IntPtr.Zero, "", 200, 100, -10000, -10000);
        var overlay = (EveMultiPreview.Views.TextOverlayWindow)typeof(EveMultiPreview.Views.ThumbnailWindow)
            .GetField("_textOverlay", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(thumb)!;
        string Painted() => ((System.Windows.Media.SolidColorBrush)((System.Windows.Controls.TextBlock)overlay.FindName("NameOverlay")).Foreground).Color.ToString();
        ThumbnailManager.ApplyTextStyle(thumb, S, "");        // character select: the profile colour
        Assert.Equal("#FFEEEEEE", Painted());
        ThumbnailManager.ApplyTextStyle(thumb, S, "Logi");    // login resolves a character with its own colour
        Assert.Equal("#FF00FF00", Painted());
        ThumbnailManager.ApplyTextStyle(thumb, S, "Scout");   // a switch to one without: back to the profile colour
        Assert.Equal("#FFEEEEEE", Painted());
        thumb.Dispose();
    });

    [Fact]
    public void TitleChange_RepaintsTheTextStyle() =>
        Assert.Contains("ApplyTextStyle(thumbWindow, _settings.Settings, window.CharacterName);",
            System.IO.File.ReadAllText(RepoPaths.File("Services", "ThumbnailManager.cs")));

    /// <summary>Picking only a text colour must not move a border: with per-character colours on, the entry's border values are what the
    /// thumbnail paints and what turns the inactive border on.</summary>
    [Theory]
    [InlineData(false)]   // the profile has inactive borders off
    [InlineData(true)]
    public void PickingOnlyATextColour_LeavesTheBordersAsTheyWere(bool profileInactiveBorder)
    {
        S.CustomColorsActive = true;
        S.ClientHighlightColor = "#112233";
        S.InactiveClientBorderColor = profileInactiveBorder ? "#445566" : "";
        var m = (ThumbnailManager)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(ThumbnailManager));
        typeof(ThumbnailManager).GetField("_settings", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(m, _t.Service);
        T Call<T>(string method, params object[] args) =>
            (T)typeof(ThumbnailManager).GetMethod(method, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(m, args)!;
        var before = (Call<System.Windows.Media.Color>("GetBorderColor", "Logi", true), Call<System.Windows.Media.Color>("GetBorderColor", "Logi", false), Call<bool>("ShouldShowInactiveBorder", "Logi"));
        Card("Logi", "character.colorText").Set(S, "#00FF00");
        var after = (Call<System.Windows.Media.Color>("GetBorderColor", "Logi", true), Call<System.Windows.Media.Color>("GetBorderColor", "Logi", false), Call<bool>("ShouldShowInactiveBorder", "Logi"));
        Assert.Equal(before, after);
        Assert.Equal(profileInactiveBorder, after.Item3);
    }
}
