using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using EveMultiPreview.Models;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>Spec §11.1 and the "every feature stays available" promise: every saved setting, every old control and
/// every old action is claimed by the new window, or excluded on purpose with a reason in the parity data
/// (docs/superpowers/specs/2026-10-07-settings-ui-parity.json and .md). Plan 3d claimed the last item and deleted the
/// pending list, so nothing may wait for a later plan: a new setting needs a card, an editor's Binds, or an exclusion,
/// in the same change.</summary>
[Trait("Category", "LocalOnly")] // needs docs/superpowers/specs/2026-10-07-settings-ui-parity.json, which is local only (docs/ is not in git)
public class NewUiCoverageTests
{
    private static readonly ParityData Parity = ParityData.Load();

    private static IEnumerable<string> SettingNames() =>
        new[] { ("AppSettings", typeof(AppSettings)), ("Profile", typeof(Profile)) }
            .SelectMany(t => t.Item2.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                                   .Where(p => p.GetGetMethod() != null)
                                   .Select(p => t.Item1 + "." + p.Name))
            .Where(n => !Parity.Excluded.ContainsKey(n));

    private static HashSet<string> BoundNames()
    {
        var bound = new HashSet<string>(SettingsRegistry.Binds);
        foreach (var b in bound.ToList())
        {
            var name = b[(b.IndexOf('.') + 1)..];
            if (RegistryChecks.Proxies.Contains(name)) { bound.Add("AppSettings." + name); bound.Add("Profile." + name); }
        }
        return bound;
    }

    /// <summary>"setting AppSettings.X", "control ChkX", "action OnX": everything not claimed and not excluded.</summary>
    private static List<string> Unclaimed()
    {
        var bound = BoundNames();
        var replaced = SettingsRegistry.Replaces.ToHashSet();
        return SettingNames().Where(n => !bound.Contains(n)).Select(n => "setting " + n)
            .Concat(Parity.Controls.Where(c => !replaced.Contains(c)).Select(c => "control " + c))
            .Concat(Parity.Actions.Where(a => !replaced.Contains(a)).Select(a => "action " + a))
            .OrderBy(x => x, System.StringComparer.Ordinal).ToList();
    }

    [Fact]
    public void EverySettingControlAndAction_IsClaimed()
    {
        var unclaimed = Unclaimed();
        Assert.True(unclaimed.Count == 0,
            "Not reachable from the new settings window and not excluded. Add a card, an editor's Binds/Replaces, or a parity "
            + "exclusion with its reason (2026-10-07-settings-ui-parity.json and .md): " + string.Join(", ", unclaimed));
    }

    [Fact]
    public void ThePendingList_StaysGone() =>
        Assert.False(File.Exists(RepoPaths.File("tests", "EveMultiPreview.Tests", "Fixtures", "new-ui-pending.txt")),
            "Fixtures/new-ui-pending.txt is back. Nothing may wait for a later plan: claim the item or exclude it with a reason.");

    [Fact]
    public void EveryExclusion_SaysWhy()
    {
        var bare = Parity.Excluded.Where(kv => kv.Value.Trim().Length < 20).Select(kv => kv.Key).ToList();
        Assert.True(bare.Count == 0, "Parity exclusions need a reason a reader can check: " + string.Join(", ", bare));
    }

    [Fact]
    public void Replaces_NameOnlyLegacyItems()
    {
        var legacy = Parity.Controls.Concat(Parity.Actions).ToHashSet();
        var unknown = SettingsRegistry.Replaces.Where(r => !legacy.Contains(r)).Distinct().ToList();
        Assert.True(unknown.Count == 0, "Replaces names that are not in the parity data: " + string.Join(", ", unknown));
    }

    [Fact]
    public void Binds_NameRealProperties()
    {
        var real = new[] { ("AppSettings", typeof(AppSettings)), ("Profile", typeof(Profile)) }
            .SelectMany(t => t.Item2.GetProperties().Select(p => t.Item1 + "." + p.Name)).ToHashSet();
        var unknown = SettingsRegistry.Binds.Where(b => !real.Contains(b)).Distinct().ToList();
        Assert.True(unknown.Count == 0, "Binds names that are not properties: " + string.Join(", ", unknown));
    }

    /// <summary>Spec D11, checked by Plan 3d's spec audit: colour-blind mode lives on Alerts › Look &amp; severity and the
    /// session timer on Thumbnails › Text &amp; borders, and App › General keeps neither.</summary>
    [Fact]
    public void SpecD11_MovesAreInPlace()
    {
        Assert.Equal(AlertsPages.LookId, SettingsRegistry.PageOf("alerts.look.colorBlind")!.Id);
        Assert.Contains("BtnColorBlind", SettingsRegistry.Items.OfType<EditorItem>().Single(e => e.Id == "alerts.look.colorBlind").Replaces);
        Assert.Equal(ThumbnailsPages.TextId, SettingsRegistry.PageOf("thumbs.text.showTimer")!.Id);
        Assert.Contains("ChkShowTimer", SettingsRegistry.Settings.Single(s => s.Id == "thumbs.text.showTimer").Replaces);
        var general = SettingsRegistry.Page("app.general")!.Sections.SelectMany(s => s.Items).Select(i => i.Id).ToList();
        Assert.DoesNotContain(general, id => id.Contains("timer", System.StringComparison.OrdinalIgnoreCase)
                                          || id.Contains("colorBlind", System.StringComparison.OrdinalIgnoreCase));
    }
}
