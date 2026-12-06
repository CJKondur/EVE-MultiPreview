using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Xml.Linq;

// WPF component loading must not race across STA threads.
[assembly: Xunit.CollectionBehavior(DisableTestParallelization = true)]

namespace EveMultiPreview.Tests;

/// <summary>SettingsService.Load() migrates a real EVE-O Preview config when the target file does
/// not exist yet. Tests that Load into an empty folder must refuse to run while one is present,
/// or they would read real user data and depend on the machine.</summary>
public static class LegacyConfigGuard
{
    public static void ThrowIfPresent()
    {
        var legacy = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "EVE-O Preview", "EVE-O Preview.json"),
            Path.Combine(Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory, "EVE-O Preview.json"),
        }.FirstOrDefault(File.Exists);
        if (legacy != null)
            throw new InvalidOperationException(
                $"This test would migrate the real EVE-O Preview config at '{legacy}'. " +
                "Move or rename that file while running the tests.");
    }
}

/// <summary>A unique folder under %TEMP%, deleted on Dispose. A delete that fails is counted, not thrown: a test
/// whose folder must be gone asserts that <see cref="FailedDeletes"/> did not move.</summary>
public sealed class TempDir : IDisposable
{
    private static int _failedDeletes;

    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "emp-tests-" + Guid.NewGuid().ToString("N"));
    public TempDir() => Directory.CreateDirectory(Path);
    public string File(string name) => System.IO.Path.Combine(Path, name);

    /// <summary>How many folders this test run could not delete.</summary>
    public static int FailedDeletes => Volatile.Read(ref _failedDeletes);

    public void Dispose()
    {
        try
        {
            if (!Directory.Exists(Path)) return;
            // Junctions go first, each by itself. Directory.Delete(path, true) removes a junction too, but it asks
            // Windows to unmount it as a volume first, which Windows refuses ("Access to the path is denied"), and
            // then throws before it removes the folder that held the junction: every test that made a junction left
            // an empty folder in %TEMP%.
            if (!IsLink(Path)) RemoveFolderLinks(Path);
            Directory.Delete(Path, true);       // a folder that is a link itself is removed as a link
        }
        catch (Exception)
        {
            Interlocked.Increment(ref _failedDeletes);
        }
    }

    private static bool IsLink(string folder) => (System.IO.File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0;

    /// <summary>Removes every folder link below a folder (a junction, a folder's symbolic link): the link itself,
    /// never what it leads to, and without looking behind it.</summary>
    private static void RemoveFolderLinks(string folder)
    {
        foreach (var sub in Directory.EnumerateDirectories(folder))
        {
            if (IsLink(sub)) Directory.Delete(sub);
            else RemoveFolderLinks(sub);
        }
    }
}

/// <summary>A test's wait for something that must happen, with a bound (Plan 10: the tests of a WorkPump and of the
/// ways that use one). A passing test never waits for a time, only for a signal: a task the test or the code under
/// test completes. Only a regression meets the bound (a pump that lost its idle signal, a voice that is never
/// asked), and then its test goes red here instead of hanging the whole run. Call it as
/// <c>await Waits.Within(pump.Idle)</c>, or as <c>await Within(pump.Idle)</c> with
/// <c>using static EveMultiPreview.Tests.Waits;</c> at the top of the file.</summary>
public static class Waits
{
    /// <summary>The longest a test waits for something that must happen.</summary>
    public static readonly TimeSpan Bound = TimeSpan.FromSeconds(30);

    /// <summary>The task itself, or a TimeoutException once <see cref="Bound"/> is over.</summary>
    public static Task Within(Task task) => task.WaitAsync(Bound);
}

/// <summary>A source file as a test that READS code looks at it (Plan 10: App.xaml.cs and the classes that drive a
/// device can't run in a test, so tests hold their text): with LF line ends, and without the lines that are only a
/// comment. So a line a test looks for does not count once it is commented out, and a comment that quotes code is
/// not taken for the code.</summary>
public static class SourceText
{
    /// <summary>The file at this place in the repo, as above.</summary>
    public static string Code(params string[] path) => WithoutCommentLines(File.ReadAllText(RepoPaths.File(path)));

    public static string WithoutCommentLines(string text) =>
        string.Join("\n", text.Replace("\r\n", "\n").Split('\n').Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal)));

    /// <summary>FX-m9: whether the code at <paramref name="at"/> (LF line ends) stands on its own: it is the first
    /// thing on its line, and the code line above it ends a statement or opens or closes a block. So a condition put
    /// on the line above ("if (shuttingDown)") is seen, as one put in front of it on its own line is. Lines that are
    /// only a comment, and what follows "//" on a line, are not code.
    /// P98 (1): a block that is opened by a condition is a condition too. A trailing "{" is taken off the line above;
    /// when nothing is left (the Allman style) the line above that is the one looked at. A line that starts with
    /// if, else, for, foreach, while, switch, case or catch (behind a leading "}" as in "} else {") is a condition:
    /// the call does not stand alone.
    /// A condition that runs over several lines is read whole: when the line above has more ")" than "(", the lines
    /// above it are joined until the brackets balance, and the first of them is the one tested for the keyword. A line
    /// that is a finished statement ("if (x) Foo();", "} while (x);", "if (x) { Foo(); }" and no "{" taken off) is no
    /// condition for what follows it. Only that one statement or condition above is read: a call after
    /// "if (c)\n{\n    A();\n    §Bar();" is taken to stand alone, whatever opened the block further up.</summary>
    public static bool StandsAlone(string code, int at)
    {
        var before = code[..at].Split('\n');
        if (before[^1].Trim().Length != 0) return false;
        bool opensBlock = false;
        int i = before.Length - 2;
        string? line = null;
        for (; i >= 0; i--)
        {
            var text = CodeOf(before[i]);
            if (text.Length == 0) continue;
            if (text.EndsWith('{'))
            {
                opensBlock = true;
                text = text[..^1].TrimEnd();
                if (text.Length == 0) continue;   // a brace on a line of its own: what opens the block is above it
            }
            line = text;
            break;
        }
        if (line == null) return true;
        bool finished = line.EndsWith(';') || line.EndsWith('}');
        // A condition over several lines: its brackets close here, so walk up to the line that opens them.
        string first = line;
        int open = line.Count(c => c == '('), close = line.Count(c => c == ')');
        for (int j = i - 1; close > open && j >= 0; j--)
        {
            var text = CodeOf(before[j]);
            if (text.Length == 0) continue;
            first = text;
            open += text.Count(c => c == '(');
            close += text.Count(c => c == ')');
        }
        if (Conditional.IsMatch(first.TrimStart('}').TrimStart()) && !(finished && !opensBlock)) return false;
        return opensBlock || finished;
    }

    /// <summary>A line without what follows "//", trimmed; empty for a blank line or one that is only a comment.</summary>
    private static string CodeOf(string line)
    {
        int comment = line.IndexOf("//", StringComparison.Ordinal);
        return (comment >= 0 ? line[..comment] : line).Trim();
    }

    private static readonly System.Text.RegularExpressions.Regex Conditional =
        new(@"^(if|else|for|foreach|while|switch|case|catch)\b", System.Text.RegularExpressions.RegexOptions.CultureInvariant);
}

/// <summary>WPF objects need an STA thread; xUnit runs tests on MTA pool threads. The thread's dispatcher is shut down
/// before the thread ends: WPF then releases its windows, hooks and automation providers, so nothing native calls back
/// into a thread .NET has already torn down (that crashed the test host on CI, in tests that make automation peers).</summary>
public static class Sta
{
    public static void Run(Action body)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { body(); }
            catch (Exception e) { error = e; }
            finally
            {
                try { System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown(); }
                catch (Exception e) { error ??= e; }
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error != null) ExceptionDispatchInfo.Capture(error).Throw();
    }
}

/// <summary>The English string catalog read straight from disk (no pack URIs, no Application), as the app sees it: the
/// text of a button with an access key (IDEAS #51) keeps its marker ("_Export…", "导出(_E)…"). The docs and the help name
/// a button by its label as a player reads it ("Export…", "导出…"): a test of those reads <see cref="LoadLabels"/>.</summary>
public static class TestStrings
{
    private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";

    public static IReadOnlyDictionary<string, string> English() => Load("en");

    /// <summary>The catalog with the label of every audited button as a player reads it, for a test of what the docs and the help say.</summary>
    public static IReadOnlyDictionary<string, string> LabelsEnglish() => LoadLabels("en");

    public static IReadOnlyDictionary<string, string> LoadLabels(string lang)
    {
        var audited = new HashSet<string>(AccessKeysTests.Audited);
        return Load(lang).ToDictionary(kv => kv.Key, kv => audited.Contains(kv.Key) ? Label(kv.Value) : kv.Value);
    }

    public static IReadOnlyDictionary<string, string> Load(string lang) =>
        XDocument.Load(RepoPaths.File("Resources", $"Strings.{lang}.xaml"))
                 .Root!.Elements()
                 .Where(e => e.Attribute(X + "Key") != null)
                 .ToDictionary(e => e.Attribute(X + "Key")!.Value, e => e.Value);

    /// <summary>A marked text without its marker; a Chinese, Japanese or Korean text without the Latin key in brackets.</summary>
    public static string Label(string marked) =>
        EveMultiPreview.SettingsUi.AccessKeys.Spoken(marked);
}
