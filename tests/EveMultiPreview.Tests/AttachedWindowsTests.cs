using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace EveMultiPreview.Tests;

/// <summary>Spec §5.3: every window of the app gets its look from the applier, or is on a short list of unstyled windows
/// with its reason (spec §8.4). A new window that forgets the applier fails here by name.</summary>
public class AttachedWindowsTests
{
    /// <summary>Windows a look never reaches (spec §8.4), with the reason.</summary>
    public static readonly Dictionary<string, string> Unstyled = new(StringComparer.Ordinal)
    {
        ["Views/BroadcastHudWindow.cs"] = "the broadcast HUD",
        ["Views/CropPickerOverlay.xaml.cs"] = "the crop picker",
        ["Views/CropWindow.xaml.cs"] = "a crop window",
        ["Views/TextOverlayWindow.xaml.cs"] = "a text overlay of a thumbnail",
        ["Views/StatOverlayWindow.xaml.cs"] = "the stat overlay",
        ["Views/CharacterStatEditorWindow.xaml.cs"] = "a dialog only the old settings window opens",
        ["Views/SettingsWindow.xaml.cs"] = "the old settings window",
        ["Views/SettingsWindow.Panels1.cs"] = "a dialog only the old settings window opens",
        ["Services/MonitorIdentify.cs"] = "the monitor numbers, an overlay",
        ["Services/ThumbnailManager.cs"] = "a thumbnail's hover tooltip",
    };

    /// <summary>Windows a later task of S1 attaches. A listed window that is attached fails: take it off.</summary>
    public static readonly Dictionary<string, string> NotAttachedYet = new(StringComparer.Ordinal)
    {
    };

    private static readonly Regex WindowClass = new(@"class \w+\s*:\s*(System\.Windows\.)?Window\b");
    private static readonly Regex NewWindow = new(@"new (System\.Windows\.)?Window\s*[({]");

    [Fact]
    public void EveryWindow_IsAttached_OrUnstyledForAReason()
    {
        var problems = new List<string>();
        foreach (var file in StyleContractTests.AppSources())
        {
            var name = Path.GetRelativePath(RepoPaths.Root, file).Replace('\\', '/');
            var text = File.ReadAllText(file);
            int windows = WindowClass.Matches(text).Count + NewWindow.Matches(text).Count;
            if (windows == 0) continue;
            int attached = Regex.Matches(text, @"UiStyles\.Attach\(").Count;
            if (Unstyled.ContainsKey(name))
            {
                if (attached > 0) problems.Add($"{name} is attached: take it off Unstyled");
            }
            else if (NotAttachedYet.ContainsKey(name))
            {
                if (attached > 0) problems.Add($"{name} is attached: take it off NotAttachedYet");
            }
            else if (attached < windows) problems.Add($"{name} makes {windows} window(s) and attaches {attached}");
        }
        foreach (var name in Unstyled.Keys.Concat(NotAttachedYet.Keys).Where(n => !File.Exists(RepoPaths.File(n.Split('/')))))
            problems.Add($"{name} is listed and does not exist");
        Assert.True(problems.Count == 0, string.Join(" | ", problems));
    }
}
