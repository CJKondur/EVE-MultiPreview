using System.Collections.Generic;
using System.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

public class CropEditsTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();
    private AppSettings S => _t.Service.Settings;

    [Fact]
    public void Add_NamesAndStaggersEachNewWindow()
    {
        var a = CropEdits.Add(S, "Logi", CropEdits.NextName(S, "Logi", "Crop {0}"));
        var b = CropEdits.Add(S, "Logi", CropEdits.NextName(S, "Logi", "Crop {0}"));
        Assert.Equal(("Crop 1", "Crop 2"), (a.Name, b.Name));
        Assert.Equal((100, 100, 130, 130), (a.PopupX, a.PopupY, b.PopupX, b.PopupY));
        Assert.NotEqual(a.Id, b.Id);
    }

    [Fact]
    public void Edits_UseTheStoredListWhateverTheCase()
    {
        S.Crops["logi"] = new List<CropDefinition> { new() { Name = "Overview" } };
        Assert.Equal("Overview", CropEdits.Of(S, "Logi").Single().Name);
        CropEdits.Add(S, "LOGI", "Local");
        Assert.Equal(new[] { "logi" }, S.Crops.Keys);
        Assert.Equal(2, S.Crops["logi"].Count);
        Assert.Empty(CropEdits.Of(S, "Scout"));
        Assert.False(S.Crops.ContainsKey("Scout"));                       // reading writes nothing
    }

    [Fact]
    public void Delete_TheLastRemovesTheCharacter()
    {
        var def = CropEdits.Add(S, "Logi", "Crop 1");
        Assert.True(CropEdits.Delete(S, "Logi", def.Id));
        Assert.False(S.Crops.ContainsKey("Logi"));
        Assert.False(CropEdits.Delete(S, "Logi", def.Id));
    }

    [Fact]
    public void CopyTo_GivesEachTargetAFreshCrop()
    {
        var source = CropEdits.Add(S, "Logi", "Overview");
        source.SourceX = 12;
        source.PopupX = 600;
        source.Opacity = 70;
        source.ClickThrough = true;
        Assert.Equal(2, CropEdits.CopyTo(S, source, new[] { "Scout", "Hauler" }));
        var copies = new[] { S.Crops["Scout"].Single(), S.Crops["Hauler"].Single() };
        Assert.All(copies, c => Assert.Equal(("Overview", 12, 600, 70, true), (c.Name, c.SourceX, c.PopupX, c.Opacity, c.ClickThrough)));
        Assert.Equal(3, new[] { source.Id, copies[0].Id, copies[1].Id }.Distinct().Count());
        Assert.Single(S.Crops["Logi"]);                                   // the source is untouched
    }

    [Fact]
    public void Rectangles_KeepTheOldMinimums()
    {
        var d = new CropDefinition();
        CropEdits.SetSource(d, (-5, 3, 0, 0));
        Assert.Equal((0, 3, 1, 1), (d.SourceX, d.SourceY, d.SourceWidth, d.SourceHeight));
        CropEdits.SetPopup(d, (-1920, 10, 10, 10));                        // a monitor left of the main one
        Assert.Equal((-1920, 10, 40, 30), (d.PopupX, d.PopupY, d.PopupWidth, d.PopupHeight));
    }

    [Theory]
    [InlineData("12", null)]
    [InlineData("-3", Setting.ErrRange)]
    [InlineData("20001", Setting.ErrRange)]
    [InlineData("abc", Setting.ErrNotANumber)]
    [InlineData("", Setting.ErrNotANumber)]
    public void CheckNumber_RefusesBadInput(string text, string? expected) =>
        Assert.Equal(expected, CropEdits.CheckNumber(text, 0, CropEdits.Limit, out _));

    [Fact]
    public void ApplyPick_SizesTheWindowLikeThePickedPart()
    {
        var d = new CropDefinition();
        CropEdits.ApplyPick(d, (10, 20, 300, 150), 1.5);
        Assert.Equal((10, 20, 300, 150), (d.SourceX, d.SourceY, d.SourceWidth, d.SourceHeight));
        Assert.Equal((200, 100), (d.PopupWidth, d.PopupHeight));           // the same size on screen at 150 %
        CropEdits.ApplyPick(d, (0, 0, 20, 10), 1.0);
        Assert.Equal((40, 30), (d.PopupWidth, d.PopupHeight));
    }

    [Fact]
    public void Characters_AreEveryKnownCharacter()
    {
        S.Crops["Logi"] = new List<CropDefinition> { new() };
        CharacterDirectory.Current(S).Hotkeys["Scout"] = new HotkeyBinding();
        Assert.Equal(new[] { "Running", "Logi", "Scout" }, CropEdits.Characters(S, new[] { "Running" }));
    }

    /// <summary>Review Focus 2: the settings window comes back exactly once, however the picker ends.</summary>
    [Fact]
    public void PickSession_RestoresExactlyOnce_OnEveryExit()
    {
        // A drag: Completed with a part, then the picker closes.
        var (session, log) = Session();
        session.End((1, 2, 3, 4), r => log.Add("store " + r.W));
        session.End(null, _ => log.Add("store again"));
        Assert.Equal(new[] { "hide", "store 3", "restore" }, log);

        // Esc or a plain click: Completed(null), then Closed.
        (session, log) = Session();
        session.End(null, _ => log.Add("store"));
        session.End(null, _ => log.Add("store"));
        Assert.Equal(new[] { "hide", "restore" }, log);

        // Alt+F4 on the picker: Closed without Completed.
        (session, log) = Session();
        Assert.False(session.IsDone);
        session.End(null, _ => log.Add("store"));
        Assert.True(session.IsDone);
        Assert.Equal(new[] { "hide", "restore" }, log);

        // Storing fails: the window still comes back.
        (session, log) = Session();
        Assert.Throws<InvalidOperationException>(() => session.End((1, 1, 1, 1), _ => throw new InvalidOperationException()));
        Assert.Equal(new[] { "hide", "restore" }, log);
    }

    /// <summary>A throwing store must not escape the overlay's Completed handler (its Close() would be skipped).</summary>
    [Fact]
    public void Finish_SwallowsAStoreFailure_RestoresOnce_AndToasts()
    {
        var (session, log) = Session();
        CropAreaPick.Finish(session, (1, 1, 1, 1), _ => throw new InvalidOperationException(), t => log.Add("toast " + t));
        CropAreaPick.Finish(session, null, _ => { }, t => log.Add("toast again"));   // the overlay then closes
        Assert.Equal(new[] { "hide", "restore", "toast L.S.Crops.PickFailed" }, log);
    }

    private static (CropPickSession Session, List<string> Log) Session()
    {
        var log = new List<string>();
        return (new CropPickSession(() => log.Add("hide"), () => log.Add("restore")), log);
    }

    [Fact]
    public void AreaPick_NeedsTheClientRunning()
    {
        var def = CropEdits.Add(S, "Logi", "Crop 1");
        Assert.Equal("L.S.Crops.NeedsClient", CropAreaPick.Start(_t.Ctx, "Logi", def, () => { }));
    }

    // PR #117: one crop per client can replace its thumbnail.

    [Fact]
    public void ReplaceThumbnail_IsOnePerCharacter()
    {
        S.CropEnabled = true;
        var a = CropEdits.Add(S, "Logi", "Crop 1");
        var b = CropEdits.Add(S, "Logi", "Crop 2");
        CropEdits.SetReplaceThumbnail(S, "Logi", a, true);
        Assert.True(CropEdits.CanReplaceThumbnail(S, "Logi", a));
        Assert.False(CropEdits.CanReplaceThumbnail(S, "Logi", b));
        CropEdits.SetReplaceThumbnail(S, "Logi", b, true);   // the saved file holds one however it is set
        Assert.False(a.ReplaceThumbnail);
        Assert.Same(b, CropEdits.ThumbnailCrop(S, "logi"));  // found ignoring case
        CropEdits.SetReplaceThumbnail(S, "Logi", b, false);
        Assert.Null(CropEdits.ThumbnailCrop(S, "Logi"));
        Assert.True(CropEdits.CanReplaceThumbnail(S, "Logi", a));
    }

    [Fact]
    public void ReplaceThumbnail_NeedsCropWindowsOn()
    {
        var a = CropEdits.Add(S, "Logi", "Crop 1");
        CropEdits.SetReplaceThumbnail(S, "Logi", a, true);
        S.CropEnabled = false;
        Assert.Null(CropEdits.ThumbnailCrop(S, "Logi"));
        S.CropEnabled = true;
        Assert.Same(a, CropEdits.ThumbnailCrop(S, "Logi"));
        Assert.Null(CropEdits.ThumbnailCrop(S, ""));
    }

    [Fact]
    public void ReplaceThumbnail_CopyKeepsTheTargetsOwn()
    {
        var src = CropEdits.Add(S, "Logi", "Crop 1");
        CropEdits.SetReplaceThumbnail(S, "Logi", src, true);
        var own = CropEdits.Add(S, "Scout", "Mine");
        CropEdits.SetReplaceThumbnail(S, "Scout", own, true);
        CropEdits.CopyTo(S, src, new[] { "Scout", "Hauler" });
        Assert.Single(CropEdits.Of(S, "Scout"), c => c.ReplaceThumbnail);
        Assert.True(own.ReplaceThumbnail);
        Assert.True(CropEdits.Of(S, "Hauler").Single().ReplaceThumbnail);
    }

    [Fact]
    public void ReplaceThumbnail_ChangesTheSignature()
    {
        var a = CropEdits.Add(S, "Logi", "Crop 1");
        var before = CropEdits.Signature(S, "Logi");
        CropEdits.SetReplaceThumbnail(S, "Logi", a, true);
        Assert.NotEqual(before, CropEdits.Signature(S, "Logi"));
    }

    [Fact]
    public void ReplaceThumbnail_RoundTripsThroughJson()
    {
        var def = new CropDefinition { ReplaceThumbnail = true };
        var json = System.Text.Json.JsonSerializer.Serialize(def);
        Assert.Contains("\"replaceThumbnail\":true", json);
        Assert.True(System.Text.Json.JsonSerializer.Deserialize<CropDefinition>(json)!.ReplaceThumbnail);
        Assert.False(System.Text.Json.JsonSerializer.Deserialize<CropDefinition>("{}")!.ReplaceThumbnail);
    }
}
