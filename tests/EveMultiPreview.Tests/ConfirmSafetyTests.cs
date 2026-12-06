using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS P92: the safe answer of every question the settings window asks is classified. The default is the answer
/// that leaves data, files and settings unchanged; OK is the default (First) only where OK means "continue / try again / that
/// is right" and removes or overwrites nothing. A new question must be added to the list below, with its answer.</summary>
public class ConfirmSafetyTests
{
    /// <summary>Every <c>Host.Confirm(</c> call under SettingsUi, by file, in file order: C = Cancel is the default, F = OK is.</summary>
    private static readonly Dictionary<string, string> Confirms = new()
    {
        ["ColorBlindSwitch.cs"] = "C", ["CustomRulesEditor.cs"] = "C", ["PushWebhookEditor.cs"] = "C", ["CharacterForget.cs"] = "C",
        ["GroupsEditor.cs"] = "C", ["SlotsEditor.cs"] = "C", ["CropsEditor.cs"] = "C", ["LayoutHistoryEditor.cs"] = "C",
        ["LayoutPresetsEditor.cs"] = "CCCC", ["PipEditor.cs"] = "C", ["StatPickerEditor.cs"] = "C", ["ProfileActions.cs"] = "C",
        ["SettingsBackup.cs"] = "C", ["ItemVMs.cs"] = "C",
        // IDEAS P16: the plain OK/Cancel of Clean uninstall (settings beside the exe); its two-answer question is in Choices.
        ["CleanUninstallActions.cs"] = "C",
        // Plan 38: "Make Stream Deck buttons" asks once before it turns command control on; Cancel changes and writes nothing.
        ["CommandButtonsEditor.cs"] = "C",
        // The running/copy questions overwrite files (C); the six wizard questions (Detect: all logged out, is it in,
        // try again x2, is that right, another) only continue the wizard (F).
        ["EveSettingsModel.cs"] = "CCCFFFFFF",
        // Home › Switching › Cycle order: Clear empties the list, so Cancel is the default.
        ["CycleOrderEditor.cs"] = "C",
    };

    /// <summary>Every <c>Host.ConfirmChoice(</c> call: S = the second button (the one that keeps) is the default, C = Cancel.</summary>
    private static readonly Dictionary<string, string> Choices = new()
    {
        ["ProfileActions.cs"] = "S", ["GroupAlertsEditor.cs"] = "S", ["GroupsEditor.cs"] = "C",
        // IDEAS P16: Clean uninstall: both answers remove something (the entries; the entries and the settings), so Cancel is the default.
        ["CleanUninstallActions.cs"] = "C",
    };

    [Fact]
    public void EveryConfirmCallSite_IsClassified_WithItsSafeAnswer()
    {
        Assert.Equal(Show(Confirms), Show(Scan("Host.Confirm(", args => args.Contains("SafeAnswer.First") ? 'F' : 'C')));
    }

    [Fact]
    public void EveryConfirmChoiceCallSite_IsClassified_WithItsSafeAnswer()
    {
        Assert.Equal(Show(Choices), Show(Scan("Host.ConfirmChoice(", args => args.Contains("SafeAnswer.Second") ? 'S' : 'C')));
    }

    /// <summary>The shell hands the safe answer to the dialog in both questions (a dropped argument would make every
    /// question Cancel-default and nothing else would notice).</summary>
    [Fact]
    public void TheShell_ForwardsTheSafeAnswerToTheDialog()
    {
        var shell = SourceText.Code("SettingsUi", "SettingsShell.xaml.cs");
        Assert.Contains("public bool Confirm(string title, string body, SafeAnswer safe = SafeAnswer.Cancel)", shell);
        Assert.Contains("new ChoiceDialog(title, body, SettingsContext.Str(\"L.S.Shell.Ok\"), safe)", shell);
        Assert.Contains("public bool? ConfirmChoice(string title, string body, string yesLabel, string noLabel, SafeAnswer safe = SafeAnswer.Cancel)", shell);
        Assert.Contains("new ChoiceDialog(title, body, yesLabel, noLabel, safe)", shell);
    }

    /// <summary>Plan 39 Ruling 23: every <c>ChoiceDialog.AllowDeny(</c> call of the app, by file: D = a Deny-default question
    /// (Deny is the default and focused button; Enter, Esc, the X and the timer all deny). The factory itself is the OK/Cancel
    /// overload with Cancel safe, its Cancel button relabelled Deny, so every call site is D by construction; a new call site
    /// must still be listed here.</summary>
    private static readonly Dictionary<string, string> AllowDenies = new()
    {
        // Plan 39: a program asked to connect (the pairing seam); Allow turns the command switches on.
        ["App.xaml.cs"] = "D",
    };

    [Fact]
    public void EveryAllowDenyCallSite_IsClassified_AsADenyDefaultQuestion()
    {
        var root = Path.GetDirectoryName(RepoPaths.File("App.xaml.cs"))!;
        var skip = new[] { "bin", "obj", "tests", ".claude", ".git", ".superpowers", "StreamDeckPlugin" };
        var found = new Dictionary<string, StringBuilder>();
        foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal))
        {
            var rel = Path.GetRelativePath(root, file).Split(Path.DirectorySeparatorChar);
            if (skip.Contains(rel[0])) continue;
            var text = SourceText.Code(rel);
            for (int at = text.IndexOf("AllowDeny(", StringComparison.Ordinal); at >= 0; at = text.IndexOf("AllowDeny(", at + 1, StringComparison.Ordinal))
            {
                if (text[..at].EndsWith("public static ChoiceDialog ", StringComparison.Ordinal)) continue;   // the factory itself
                if (!found.TryGetValue(rel[^1], out var sb)) found[rel[^1]] = sb = new StringBuilder();
                sb.Append('D');
            }
        }
        Assert.Equal(Show(AllowDenies), Show(found.ToDictionary(p => p.Key, p => p.Value.ToString())));
        var dialog = SourceText.Code("SettingsUi", "ChoiceDialog.xaml.cs");
        Assert.Contains("public static ChoiceDialog AllowDeny(string title, string body, string allowLabel, string denyLabel, Func<bool>? isInFront = null)", dialog);
        Assert.DoesNotContain("public Func<bool> IsInFront", dialog);   // the front check is fixed at creation, no setter on an open question
        Assert.Contains("new ChoiceDialog(title, body, allowLabel, SafeAnswer.Cancel)", dialog);
    }

    /// <summary>IDEAS P94: no PerfLog call of the app (any file, any number of lines) puts a name, a label, a title or an
    /// exception's message into the temp perf log: they may hold a character, group or profile name.</summary>
    [Fact]
    public void NoPerfLogCall_InterpolatesANameOrAMessage_InAnyFile()
    {
        var root = Path.GetDirectoryName(RepoPaths.File("App.xaml.cs"))!;
        var skip = new[] { "bin", "obj", "tests", ".claude", ".git", ".superpowers" };
        var found = new List<string>();
        int calls = 0;
        foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(root, file).Split(Path.DirectorySeparatorChar);
            if (skip.Contains(rel[0])) continue;
            var text = SourceText.Code(rel);
            for (int at = text.IndexOf("PerfLog(", StringComparison.Ordinal); at >= 0; at = text.IndexOf("PerfLog(", at + 1, StringComparison.Ordinal))
            {
                int open = at + "PerfLog(".Length - 1, depth = 0, end = open;
                for (; end < text.Length; end++)
                {
                    if (text[end] == '(') depth++;
                    else if (text[end] == ')' && --depth == 0) break;
                }
                var args = text[open..Math.Min(end, text.Length - 1)];
                calls++;
                if (NameLike(args)) found.Add(rel[^1] + ": " + Regex.Replace(args, @"\s+", " ").Trim());
            }
        }
        Assert.True(calls > 20, "the scan found the PerfLog calls");
        Assert.True(found.Count == 0, string.Join("\n", found));
    }

    /// <summary>The detector itself can fail: a name-like value in an interpolation, over several lines, is caught; counts and
    /// timings and an exception's type are not.</summary>
    [Theory]
    [InlineData("$\"Created thumbnail for '{window.CharacterName}' @ ({x},{y})\"", true)]
    [InlineData("\n  $\"x {charName} y\"", true)]
    [InlineData("$\"x {characterName}\"", true)]
    [InlineData("$\"x {group.Name}\"", true)]
    [InlineData("$\"x {label}\"", true)]
    [InlineData("$\"x {title}\"", true)]
    [InlineData("$\"x {ex.Message}\"", true)]
    [InlineData("$\"x {ex}\"", true)]
    [InlineData("$\"x {settings.LastUsedProfile}\"", true)]
    [InlineData("$\"Created thumbnail @ ({x},{y}) {width}x{height} [{sw.ElapsedMilliseconds}ms]\"", false)]
    [InlineData("$\"failed: {ex.GetType().Name}\"", false)]
    [InlineData("$\"Registered {ok}/{_storedSpecs.Count} specs ({fail} failed)\"", false)]
    [InlineData("\"plain text\"", false)]
    public void ThePerfLogNameDetector_CatchesNames_AndLetsCountsThrough(string args, bool named) =>
        Assert.Equal(named, NameLike(args));

    private static readonly Regex Interpolation = new(@"\{([^{}]*)\}");
    private static readonly Regex NameWord = new(@"charname|character|profile|label|title|message|\bname\b", RegexOptions.IgnoreCase);

    /// <summary>Whether a PerfLog call's argument interpolates a value that may carry a player's text.</summary>
    private static bool NameLike(string args)
    {
        foreach (Match m in Interpolation.Matches(args))
        {
            var expr = m.Groups[1].Value.Trim();
            if (expr == "ex") return true;                                          // the exception itself: its text may hold a name
            expr = expr.Replace(".GetType().Name", "").Replace(".GetType().FullName", "");   // its type is fine
            if (NameWord.IsMatch(expr)) return true;
        }
        return false;
    }

    private static string Show(Dictionary<string, string> list) =>
        string.Join(", ", list.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key + "=" + p.Value));

    /// <summary>The calls of <paramref name="call"/> in the files under SettingsUi, each classified by its argument text.</summary>
    private static Dictionary<string, string> Scan(string call, Func<string, char> classify)
    {
        var result = new Dictionary<string, StringBuilder>();
        var dir = RepoPaths.File("SettingsUi");
        var root = Path.GetDirectoryName(dir)!;
        foreach (var file in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal))
        {
            var text = SourceText.Code(Path.GetRelativePath(root, file).Split(Path.DirectorySeparatorChar));
            for (int at = text.IndexOf(call, StringComparison.Ordinal); at >= 0; at = text.IndexOf(call, at + 1, StringComparison.Ordinal))
            {
                int open = at + call.Length - 1, depth = 0, end = open;
                for (; end < text.Length; end++)
                {
                    if (text[end] == '(') depth++;
                    else if (text[end] == ')' && --depth == 0) break;
                }
                var name = Path.GetFileName(file);
                if (!result.TryGetValue(name, out var sb)) result[name] = sb = new StringBuilder();
                sb.Append(classify(text[open..end]));
            }
        }
        return result.ToDictionary(p => p.Key, p => p.Value.ToString());
    }
}
