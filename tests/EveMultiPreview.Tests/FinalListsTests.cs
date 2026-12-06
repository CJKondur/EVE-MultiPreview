using System.Collections.Generic;
using System.Linq;

namespace EveMultiPreview.Tests;

/// <summary>Spec §17 S5 item 7 (plan S5): the scans' lists at their final length. The lists S1 and S2 built the looks with
/// are empty and stay empty; every literal left has a final reason, not a promise of a later task; every gap says why.</summary>
public class FinalListsTests
{
    [Fact]
    public void TheBuildingLists_AreEmpty()
    {
        Assert.Empty(StyleContractTests.NotYetBuilt);
        Assert.Empty(StyleContractTests.NotYetBuiltIn);
        Assert.Empty(StyleContractTests.NotYetUsed);
        Assert.Empty(StyleContractTests.Retiring);
        Assert.Empty(AttachedWindowsTests.NotAttachedYet);
    }

    private static readonly string[] Provisional = { "later", "take these down", "take them down", "not yet", "for now" };

    [Fact]
    public void EveryLiteralLeft_HasAFinalReason()
    {
        var provisional = LookScanTests.Literals
            .Where(kv => Provisional.Any(p => kv.Value.Why.Contains(p, StringComparison.OrdinalIgnoreCase)))
            .Select(kv => $"{kv.Key.File} ({kv.Key.Kind}): {kv.Value.Why}").ToList();
        Assert.True(provisional.Count == 0, "reasons that promise a later task: " + string.Join(" | ", provisional));
    }

    [Fact]
    public void EveryGap_SaysWhy()
    {
        var gaps = new Dictionary<string, IReadOnlyDictionary<string, string>>
        {
            ["LookUsabilityTests.FocusGaps"] = LookUsabilityTests.FocusGaps,
            ["MovingLooksTests.SwitchedOffGaps"] = MovingLooksTests.SwitchedOffGaps,
            ["FocusShiftTests.Gaps"] = FocusShiftTests.Gaps,
        };
        var bare = gaps.SelectMany(g => g.Value.Where(kv => kv.Value.Trim().Length < 20).Select(kv => $"{g.Key}[{kv.Key}]")).ToList();
        Assert.True(bare.Count == 0, "gaps without a reason: " + string.Join(", ", bare));
    }
}
