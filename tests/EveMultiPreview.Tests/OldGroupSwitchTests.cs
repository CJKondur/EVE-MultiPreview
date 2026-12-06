using System;
using Xunit;

namespace EveMultiPreview.Tests;

/// <summary>RyuChaos (Reddit, 2026-11-03): in the old settings window, a second colour group's settings ended
/// up in the first. Loading a group into the boxes fired OnGroupDataChanged, which wrote the boxes back into
/// the group just selected while they still held the previous group's members.</summary>
public class OldGroupSwitchTests
{
    [Fact]
    public void LoadingAGroup_IntoTheBoxes_WritesNothingBack()
    {
        var code = SourceText.Code("Views", "SettingsWindow.Panels2.cs");
        int start = code.IndexOf("private void LoadSelectedGroup()", StringComparison.Ordinal);
        Assert.True(start >= 0);
        int end = code.IndexOf("private void OnGroupDataChanged", start, StringComparison.Ordinal);
        var body = code.Substring(start, end - start);
        int guard = body.IndexOf("_loadingDepth++", StringComparison.Ordinal);
        Assert.True(guard >= 0, "LoadSelectedGroup must fill the boxes while _loading is set");
        Assert.True(guard < body.IndexOf("TxtGroupColor.Text =", StringComparison.Ordinal));
        Assert.Contains("finally { _loadingDepth--; }", body);
    }
}
