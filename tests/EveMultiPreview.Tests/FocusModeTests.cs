using System.Collections.Generic;
using System.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #35: which main thumbnails focus mode hides. Fed the groups, the running characters and who has an
/// unseen alert; nothing here shows or hides a window.</summary>
public class FocusModeTests
{
    private const string A = "Fixture Alpha", B = "Fixture Bravo", C = "Fixture Charlie", D = "Fixture Delta";

    private static readonly (string Name, IReadOnlyList<string> Members)[] Groups =
    {
        ("Miners", new[] { A, B }),
        ("Logi", new[] { C }),
        ("Everyone", new[] { A, B, C }),
    };

    private static string? NameOf((string Name, IReadOnlyList<string> Members)? group) => group?.Name;

    [Fact]
    public void TheActiveClientsGroup_IsTheFirstGroupItsCharacterIsIn()
    {
        Assert.Equal("Miners", NameOf(FocusMode.GroupFor("", "fixture alpha", Groups)));   // any case; Everyone comes later
        Assert.Equal("Logi", NameOf(FocusMode.GroupFor("", C, Groups)));
        Assert.Null(FocusMode.GroupFor("", D, Groups));                                    // in no group
        Assert.Null(FocusMode.GroupFor("", "", Groups));                                   // character select, or no client
    }

    [Fact]
    public void AChosenGroup_StaysWhoeverIsActive_ByItsExactName()
    {
        Assert.Equal("Logi", NameOf(FocusMode.GroupFor("Logi", A, Groups)));
        Assert.Equal("Logi", NameOf(FocusMode.GroupFor("Logi", "", Groups)));
        Assert.Null(FocusMode.GroupFor("logi", A, Groups));                                // names are exact, as on the Groups page
        Assert.Null(FocusMode.GroupFor("Gone", A, Groups));
    }

    /// <summary>Review Focus 4: the group shows and the rest is held; an unseen alert shows through while the switch is on;
    /// a client at character select is never held.</summary>
    [Fact]
    public void OnlyTheGroupShows_AndAnUnseenAlertShowsThrough()
    {
        var running = new[] { A, B, C, D, "" };
        var held = FocusMode.Held(Groups[0], running, alertsShow: true, alerting: n => n == D);
        Assert.Equal(new[] { C }, held.OrderBy(n => n, StringComparer.Ordinal));
        Assert.True(held.Contains("FIXTURE CHARLIE"));
        Assert.Equal(new[] { C, D }, FocusMode.Held(Groups[0], running, alertsShow: false, alerting: n => n == D).OrderBy(n => n, StringComparer.Ordinal));
        Assert.Empty(FocusMode.Held(null, running, alertsShow: false, alerting: _ => false));
        Assert.Empty(FocusMode.Nobody);
    }

    [Fact]
    public void TheOptions_AreTheSettings()
    {
        Assert.Equal(("", true), FocusMode.Options(new AppSettings()));
        Assert.Equal(("Logi", false), FocusMode.Options(new AppSettings { FocusModeGroup = "Logi", FocusModeShowAlerts = false }));
        Assert.Equal(("", true), FocusMode.Options(null));
    }

    [Fact]
    public void TheGroups_AreTheGroupsPagesGroups()
    {
        var s = new AppSettings();
        s.ThumbnailGroups.Add(new ThumbnailGroup { Name = "Miners", Members = { A } });
        s.HotkeyGroups["Miners"] = new HotkeyGroup { Characters = { B } };
        s.HotkeyGroups["Logi"] = new HotkeyGroup { Characters = { C } };
        var groups = FocusMode.Groups(s);
        Assert.Equal(new[] { "Miners", "Logi" }, groups.Select(g => g.Name));
        Assert.Equal(new[] { B, A }, groups[0].Members);                                   // the keys' order, then the colour members
    }
}
