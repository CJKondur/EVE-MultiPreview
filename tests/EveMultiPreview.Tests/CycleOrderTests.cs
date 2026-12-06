using System.IO;
using EveMultiPreview.Models;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>Home › Switching › Cycle order: the next / previous client keys walk the listed characters first, in the list's
/// order, then every other client in window order. Nobody drops out, and an empty list changes nothing.</summary>
public class CycleOrderTests
{
    private static readonly string?[] Windows = { "Alpha", "Bravo", "", "Charlie", "Delta" };   // window order; "" = login screen

    private static List<string?> Order(params string[] order) => CycleOrder.Apply(Windows, n => n, order);

    [Fact]
    public void AnEmptyList_KeepsWindowOrder() =>
        Assert.Equal(Windows, CycleOrder.Apply(Windows, n => n, Array.Empty<string>()));

    [Fact]
    public void ListedCharactersComeFirst_InTheListsOrder_ThenTheRestInWindowOrder() =>
        Assert.Equal(new string?[] { "Delta", "Bravo", "Alpha", "", "Charlie" }, Order("Delta", "Bravo"));

    [Fact]
    public void NamesMatchWhateverTheirCase_AndAListedNameNotRunningIsSkipped() =>
        Assert.Equal(new string?[] { "Charlie", "Alpha", "Bravo", "", "Delta" }, Order("Echo", "charlie", "ALPHA"));

    [Fact]
    public void ALoginScreenIsNeverListed_AndKeepsItsPlaceAmongTheRest() =>
        Assert.Equal(new string?[] { "Delta", "Alpha", "Bravo", "", "Charlie" }, Order("", "Delta"));

    [Fact]
    public void Add_RefusesBlanksAndDuplicates_WhateverTheirCase()
    {
        var p = new Profile();
        Assert.True(CycleOrder.Add(p, " Alpha "));
        Assert.False(CycleOrder.Add(p, "alpha"));
        Assert.False(CycleOrder.Add(p, "  "));
        Assert.Equal(new[] { "Alpha" }, p.CycleOrder);
    }

    [Fact]
    public void Move_PutsANameWhereAnotherStands_OrLastForNull()
    {
        var p = new Profile { CycleOrder = { "A", "B", "C", "D" } };
        CycleOrder.Move(p, "d", "B");
        Assert.Equal(new[] { "A", "D", "B", "C" }, p.CycleOrder);
        CycleOrder.Move(p, "A", null);
        Assert.Equal(new[] { "D", "B", "C", "A" }, p.CycleOrder);
        CycleOrder.Move(p, "Nobody", "B");
        Assert.Equal(new[] { "D", "B", "C", "A" }, p.CycleOrder);
    }

    [Fact]
    public void Step_MovesOnePlace_AndStopsAtEitherEnd()
    {
        var p = new Profile { CycleOrder = { "A", "B", "C" } };
        CycleOrder.Step(p, "B", up: true);
        Assert.Equal(new[] { "B", "A", "C" }, p.CycleOrder);
        CycleOrder.Step(p, "B", up: true);
        CycleOrder.Step(p, "C", up: false);
        Assert.Equal(new[] { "B", "A", "C" }, p.CycleOrder);
        CycleOrder.Step(p, "a", up: false);
        Assert.Equal(new[] { "B", "C", "A" }, p.CycleOrder);
    }

    [Fact]
    public void Remove_TakesTheNameOff_WhateverItsCase()
    {
        var p = new Profile { CycleOrder = { "A", "B" } };
        CycleOrder.Remove(p, "b");
        Assert.Equal(new[] { "A" }, p.CycleOrder);
    }

    [Fact]
    public void BothAppsCycleThroughTheOrder()
    {
        Assert.Contains("CycleOrder.Apply(hwnds,", SourceText.Code("Services", "ThumbnailManager.cs"));
        Assert.Contains("windows = CycleOrder.Apply(windows,", SourceText.Code("Linux", "Program.cs"));
    }

    [Fact]
    public void TheOrder_RoundTripsThroughTheSettingsFile()
    {
        var dir = Path.Combine(Path.GetTempPath(), "emp-cycle-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "EVE MultiPreview.json");
            var svc = new SettingsService(path);
            svc.Load();
            svc.CurrentProfile.CycleOrder.AddRange(new[] { "Delta", "Alpha" });
            svc.Save();
            Assert.Contains("\"CycleOrder\": \"Delta,Alpha\"", File.ReadAllText(path));
            var again = new SettingsService(path);
            again.Load();
            Assert.Equal(new[] { "Delta", "Alpha" }, again.CurrentProfile.CycleOrder);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}
