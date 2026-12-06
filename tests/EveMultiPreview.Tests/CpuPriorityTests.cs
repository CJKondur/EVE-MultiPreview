using System.IO;

namespace EveMultiPreview.Tests;

/// <summary>Manage background priority (ManageCpuAffinity): background clients drop to Below normal, never Idle, and a
/// client under fire keeps normal priority. A 3.1.9 bug report with the setting on showed clients locking up in fights
/// while MultiPreview itself never stalled: Idle threads get no processor while anything at Normal wants it.</summary>
public class CpuPriorityTests
{
    private static string Method()
    {
        var src = SourceText.Code("Services", "ThumbnailManager.cs");
        int start = src.IndexOf("private void ManageCpuAffinity(", StringComparison.Ordinal);
        Assert.True(start >= 0, "ManageCpuAffinity not found");
        int end = src.IndexOf("\n    }\n", start, StringComparison.Ordinal);
        return src.Substring(start, end - start);
    }

    [Fact]
    public void Background_clients_get_below_normal_never_idle()
    {
        var m = Method();
        Assert.DoesNotContain("ProcessPriorityClass.Idle", m);
        Assert.Contains("eve.Proc.PriorityClass = ProcessPriorityClass.BelowNormal;", m);
    }

    [Fact]
    public void A_client_under_fire_counts_as_the_one_in_front()
    {
        Assert.Contains("hwnd == activeHwnd || _underFireChars.ContainsKey(thumb.CharacterName)", Method());
    }

    [Fact]
    public void No_string_promises_idle_priority_any_more()
    {
        foreach (var lang in new[] { "en", "de", "es", "fr", "it", "ja", "ko", "ru", "zh" })
        {
            var xaml = File.ReadAllText(RepoPaths.File("Resources", $"Strings.{lang}.xaml"));
            var note = Line(xaml, "L.Perf.ManageAffinityNote");
            Assert.DoesNotContain("Idle", note);
            Assert.DoesNotContain("Leerlauf", note);
            Assert.DoesNotContain("空闲", note);
            Assert.DoesNotContain("アイドル", note);
            Assert.DoesNotContain("Inactiv", note);
            Assert.DoesNotContain("Inattiva", note);
        }
    }

    private static string Line(string xaml, string key)
    {
        int i = xaml.IndexOf($"x:Key=\"{key}\"", StringComparison.Ordinal);
        Assert.True(i >= 0, key + " missing");
        return xaml.Substring(i, xaml.IndexOf("</sys:String>", i, StringComparison.Ordinal) - i);
    }
}
