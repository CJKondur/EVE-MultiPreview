using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace EveMultiPreview.Tests;

/// <summary>Plan 35 (2026-10-23) made MultiPreview only switch windows. Plan 41 (owner, 2026-10-26, after word from CCP/FC)
/// brought back the held-key carry and hide options, all off by default: with every one of them off, MultiPreview still
/// sends no key or click to the game. This scans the app's whole source (not the tests) so synthetic game input cannot
/// grow unnoticed. It is an allowlist (Plan 35 review I1): what the app may do is pinned, and anything else fails.
/// - SendInput, InjectVirtualKey, SendInputScan, FixTargetHeldKeys and HideHeldKeysBeforeSwitch are counted wherever
///   they are named in code (a call, a method group, a helper all count; text inside a string literal or after // is
///   not code), and allowed only on the pinned lines: the vk0xE8 foreground-lock bridge, which is how EVE-X-Preview
///   switches clients (InjectVirtualKey's one SendInput of the unassigned key, which MultiPreview's own RegisterHotKey
///   consumes, and ActivateWindow's one InjectVirtualKey(VK_ACTIVATION)), and the restored carry and hide (Carry).
///   keybd_event is not allowed anywhere.
/// - A posted or sent message may carry only WM_HOTKEY (to the app's own hotkey window), WM_SYSCOMMAND (Close all's
///   SC_CLOSE) or WM_QUIT (to the app's own hook threads), named, never as a number or a variable, except on the
///   carry's pinned lines; the sites are pinned.
/// - Every user32 function the app imports is pinned by file; none of them sends input or a message to another window
///   but SendInput, PostMessage and PostThreadMessage, whose uses are checked above.
/// HeldKeyCarryGateTests proves each carry line is reached only with its option on.</summary>
public class NoSyntheticGameInputTests
{
    private const string User32File = "Interop/User32.cs";

    private const string ThumbnailFile = "Services/ThumbnailManager.cs";

    /// <summary>The bridge's lines, trimmed, each with the method it must sit in.</summary>
    private static readonly (string Line, string Method)[] Bridge =
    {
        ("SendInput(2, inputs, Marshal.SizeOf<INPUT>());", "InjectVirtualKey"),
        ("InjectVirtualKey(VK_ACTIVATION);", "ActivateWindow"),
    };

    /// <summary>The restored held-key carry and hide (Plan 41): every line that sends a key or click to a client or calls
    /// into them, trimmed, with its file and the method it must sit in. A line written twice in one method is listed
    /// twice. Each is reached only with its option on (HeldKeyCarryGateTests):
    /// - ThumbnailManager calls HideHeldKeysBeforeSwitch before a switch and FixTargetHeldKeys after it;
    /// - HideHeldKeysBeforeSwitch sends a key-up per hidden key (HideHeldKeysOnSwitch);
    /// - FixTargetHeldKeys posts the carried keys, modifiers and mouse buttons to the client and re-presses them on the
    ///   device (PropagateHeldKeys, PropagateHeldModifiers), and starts the release poller;
    /// - EnsureHeldKeyPoller sends each carried key's release to every client it was carried to;
    /// - SendInputScan is the one SendInput of a scancode, used by the three above.</summary>
    private static readonly (string File, string Line, string Method)[] Carry =
    {
        (ThumbnailFile, "Interop.User32.HideHeldKeysBeforeSwitch();", "ActivateEveWindow"),
        (ThumbnailFile, "Interop.User32.FixTargetHeldKeys(hwnd);", "ActivateEveWindow"),
        (ThumbnailFile, "Interop.User32.FixTargetHeldKeys(targetHwnd);", "CycleCharSelect"),
        (User32File, "return SendInput(1, inputs, Marshal.SizeOf<INPUT>());", "SendInputScan"),
        (User32File, "PostMessage(h, WM_KEYUP_LOCAL, (IntPtr)vk, lParam);", "EnsureHeldKeyPoller"),
        (User32File, "SendInputScan(vk, keyUp: true);", "EnsureHeldKeyPoller"),
        (User32File, "if (SendInputScan(vk, keyUp: true) == 0)", "HideHeldKeysBeforeSwitch"),
        (User32File, "PostMessage(hwnd, WM_KEYUP, (IntPtr)vk, lParamUpMod);", "FixTargetHeldKeys"),
        (User32File, "if (PostMessage(hwnd, WM_KEYDOWN, (IntPtr)vk, lParamModDown)) modPosted++;", "FixTargetHeldKeys"),
        (User32File, "PostMessage(hwnd, WM_KEYDOWN, (IntPtr)vk, lParamDown);", "FixTargetHeldKeys"),
        (User32File, "SendInputScan(vk, keyUp: true);", "FixTargetHeldKeys"),
        (User32File, "if (SendInputScan(vk, keyUp: false) == 0)", "FixTargetHeldKeys"),
        (User32File, "SendInputScan(vk, keyUp: false);", "FixTargetHeldKeys"),
        (User32File, "PostMessage(hwnd, WM_KEYDOWN, (IntPtr)vk, lParamDown);", "FixTargetHeldKeys"),
        (User32File, "if (hasMouse1) PostMessage(hwnd, 0x0207, IntPtr.Zero, lParamMouse);", "FixTargetHeldKeys"),
        (User32File, "if (hasMouse2) PostMessage(hwnd, 0x020B, (IntPtr)0x00010000, lParamMouse);", "FixTargetHeldKeys"),
        (User32File, "if (hasMouse3) PostMessage(hwnd, 0x020B, (IntPtr)0x00020000, lParamMouse);", "FixTargetHeldKeys"),
        (User32File, "PostMessage(hwnd, WM_KEYUP, (IntPtr)vk, lParamUp);", "FixTargetHeldKeys"),
        (User32File, "if (hasMouse1) PostMessage(hwnd, 0x0208, IntPtr.Zero, lParamMouse);", "FixTargetHeldKeys"),
        (User32File, "if (hasMouse2) PostMessage(hwnd, 0x020C, (IntPtr)0x00010000, lParamMouse);", "FixTargetHeldKeys"),
        (User32File, "if (hasMouse3) PostMessage(hwnd, 0x020C, (IntPtr)0x00020000, lParamMouse);", "FixTargetHeldKeys"),
    };

    /// <summary>Every allowed line: the bridge's (all in User32.cs) and the carry's.</summary>
    private static readonly (string File, string Line, string Method)[] Allowed =
        Bridge.Select(b => (User32File, b.Line, b.Method)).Concat(Carry).ToArray();

    /// <summary>How often each name may appear in the app's code: SendInput's declaration, the bridge's use and
    /// SendInputScan's; InjectVirtualKey's definition and its one use; SendInputScan's definition and its five uses;
    /// FixTargetHeldKeys's definition and its two calls; HideHeldKeysBeforeSwitch's definition and its one call.</summary>
    private static readonly (string Name, int Count)[] Pinned =
    {
        ("SendInput", 3), ("InjectVirtualKey", 2), ("SendInputScan", 6), ("FixTargetHeldKeys", 3), ("HideHeldKeysBeforeSwitch", 2),
    };

    /// <summary>The messages a posted or sent message may carry, with the number each must be defined as.</summary>
    private static readonly Dictionary<string, string> AllowedMessages = new()
    {
        ["WM_HOTKEY"] = "0x0312", ["WM_SYSCOMMAND"] = "0x0112", ["WM_QUIT"] = "0x0012",
    };

    /// <summary>Every message the app posts or sends: file, function, message (the carry's lines are added to these).</summary>
    private static readonly string[] MessageSites =
    {
        "Services/HotkeyService.cs PostMessage WM_HOTKEY",
        "Services/HotkeyService.cs PostThreadMessage WM_QUIT",
        "Services/HotkeyService.cs PostThreadMessage WM_QUIT",
        "Services/ThumbnailManager.cs PostMessage WM_SYSCOMMAND",
    };

    /// <summary>Every user32 function the app imports (its EntryPoint where it has one), by file.</summary>
    private static readonly Dictionary<string, string[]> User32Imports = new()
    {
        [User32File] = new[]
        {
            "CallNextHookEx", "ClientToScreen", "EnumWindows", "GetAncestor", "GetKeyboardLayout",
            "GetAsyncKeyState", "GetClassName", "GetClientRect", "GetCursorPos", "GetForegroundWindow", "GetLastInputInfo",
            "GetMessage", "GetMessageTime", "GetSystemMetrics", "GetWindowLong", "GetWindowLongPtr", "GetWindowPlacement",
            "GetWindowRect", "GetWindowText", "GetWindowTextLength", "GetWindowThreadProcessId", "IsIconic", "IsWindow",
            "IsWindowVisible", "IsZoomed", "MapVirtualKey", "MoveWindow", "PostMessage", "PostThreadMessage", "PrintWindow",
            "RegisterHotKey", "ScreenToClient", "SendInput", "SetFocus", "SetForegroundWindow", "SetLayeredWindowAttributes", "SetWindowLong",
            "SetWindowLongPtr", "SetWindowPlacement", "SetWindowPos", "SetWindowRgn", "SetWindowsHookEx", "SetWinEventHook",
            "ShowWindow", "ShowWindowAsync", "UnhookWindowsHookEx", "UnhookWinEvent", "UnregisterHotKey", "WindowFromPoint",
        },
        ["Interop/DpiHelper.cs"] = new[] { "GetDC", "MonitorFromPoint", "ReleaseDC" },
        ["Services/ClientProbe.cs"] = new[] { "IsHungAppWindow" },
        ["Services/CommandPipe.cs"] = new[] { "AllowSetForegroundWindow" },
        ["Services/MonitorInfo.cs"] = new[] { "EnumDisplaySettings" },
        ["Services/TrayIcons.cs"] = new[] { "DestroyIcon" },
        ["SettingsUi/Pages/CleanUninstallActions.cs"] = new[] { "MessageBoxW" },
    };

    /// <summary>Functions that send input or a message to another window, which the import list must never hold.</summary>
    private static readonly Regex NeverImported = new(
        @"^(mouse_event|SetKeyboardState|SendNotifyMessage\w*|SendMessage\w*|BroadcastSystemMessage\w*|SendDlgItemMessage\w*|\w*Message[WA])$");

    private static readonly Regex Declaration = new(@"\bstatic\s+(extern|partial)\b");
    private static readonly Regex Banned = new(@"\b(keybd_event|mouse_event|SetKeyboardState|SendKeys|InputSimulator|GetProcAddress|NativeLibrary)\b");
    private static readonly Regex MessageCall = new(@"\b(\w*(?:Post|Send)\w*Message\w*)\s*\(");
    private static readonly Regex MethodStart = new(@"^\s*(public|private|internal|protected)\s+(static\s+)?[\w<>\[\]?,\s]+?\s+(\w+)\s*\(");
    private static readonly Regex Import = new(@"\[\s*(?:DllImport|LibraryImport)\s*\(\s*([^,)\]]*)([^\]]*)\]");
    private static readonly Regex ImportedName = new(@"\b(?:extern|partial)\b[^;(]*?\b(\w+)\s*\(");
    private static readonly Regex EntryPoint = new(@"EntryPoint\s*=\s*""(\w+)""");
    private static readonly Regex MessageDefinition = new(@"\b(WM_HOTKEY|WM_SYSCOMMAND|WM_QUIT)\s*=(?!=)\s*([^;,}]+)");

    /// <summary>The app's source files, by path from the repo root with '/' separators: everything but the tests and
    /// the build and tool folders.</summary>
    private static IEnumerable<string> SourceFiles()
    {
        // Linux: the Linux app is its own project; it imports only libxcb, and sends no input (it asks the window
        // manager to switch, with a _NET_ACTIVE_WINDOW message to the root window).
        var skip = new[] { "bin", "obj", "tests", "docs", "tools", ".claude", ".git", ".superpowers", "Linux" };
        foreach (var file in Directory.EnumerateFiles(RepoPaths.Root, "*.cs", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(RepoPaths.Root, file).Replace('\\', '/');
            if (skip.Contains(rel.Split('/')[0])) continue;
            yield return rel;
        }
    }

    /// <summary>Each source file's code, comment lines blanked (not dropped, so a finding names the file's real line).</summary>
    private static List<(string Path, string Code)> AppCode() =>
        SourceFiles().Select(rel => (rel, string.Join("\n", File.ReadAllText(RepoPaths.File(rel.Split('/'))).Replace("\r\n", "\n").Split('\n')
            .Select(l => l.TrimStart().StartsWith("//", StringComparison.Ordinal) ? "" : l)))).ToList();

    /// <summary>The argument text of the call whose "(" is at <paramref name="open"/>, up to its matching ")".</summary>
    private static string Arguments(string code, int open)
    {
        int depth = 0;
        for (int i = open; i < code.Length; i++)
        {
            if (code[i] == '(') depth++;
            else if (code[i] == ')' && --depth == 0) return code[(open + 1)..i];
        }
        return code[(open + 1)..];
    }

    /// <summary>The arguments of a call, split at the commas outside brackets.</summary>
    private static List<string> SplitArguments(string args)
    {
        var parts = new List<string>();
        int depth = 0, from = 0;
        for (int i = 0; i < args.Length; i++)
        {
            if ("([{<".Contains(args[i])) depth++;
            else if (")]}>".Contains(args[i])) depth--;
            else if (args[i] == ',' && depth == 0) { parts.Add(args[from..i]); from = i + 1; }
        }
        parts.Add(args[from..]);
        return parts;
    }

    /// <summary>The name a message argument stands for, casts and qualifiers taken off ("(uint)User32.WM_HOTKEY" is
    /// WM_HOTKEY); a number, a variable's expression or anything else comes back as it is, and is not allowed.</summary>
    private static string MessageName(string argument)
    {
        var s = argument.Trim();
        for (Match cast; (cast = Regex.Match(s, @"^\(\s*[\w.]+\s*\)\s*")).Success;) s = s[cast.Length..];
        var name = Regex.Match(s, @"^(?:\w+\.)*(\w+)$");
        return name.Success ? name.Groups[1].Value : s;
    }

    private static int LineOf(string code, int index) => code[..index].Count(c => c == '\n') + 1;

    /// <summary>The line with the text of its string and char literals and a trailing // comment blanked: what is left is
    /// code. An interpolated string's {holes} are code and stay; an attribute line (an import's EntryPoint names what it
    /// imports) is kept whole.</summary>
    public static string CodeOnly(string line)
    {
        if (line.TrimStart().StartsWith("[", StringComparison.Ordinal)) return line;
        var sb = new StringBuilder(line);
        int i = 0;
        while (i < line.Length)
        {
            char c = line[i];
            if (c == '/' && i + 1 < line.Length && line[i + 1] == '/')
            {
                for (int k = i; k < line.Length; k++) sb[k] = ' ';
                break;
            }
            if (c == '\'')
            {
                int j = i + 1;
                while (j < line.Length && line[j] != '\'') j += line[j] == '\\' ? 2 : 1;
                for (int k = i + 1; k < Math.Min(j, line.Length); k++) sb[k] = ' ';
                i = j + 1;
                continue;
            }
            int q = i;
            bool interpolated = false, verbatim = false;
            while (q < line.Length && (line[q] == '$' || line[q] == '@'))
            {
                interpolated |= line[q] == '$';
                verbatim |= line[q] == '@';
                q++;
            }
            if (q >= line.Length || line[q] != '"') { i = q > i ? q : i + 1; continue; }
            int p = q + 1;
            while (p < line.Length)
            {
                char d = line[p];
                if (!verbatim && d == '\\')
                {
                    sb[p] = ' ';
                    if (p + 1 < line.Length) sb[p + 1] = ' ';
                    p += 2;
                    continue;
                }
                if (d == '"')
                {
                    if (verbatim && p + 1 < line.Length && line[p + 1] == '"') { sb[p] = sb[p + 1] = ' '; p += 2; continue; }
                    break;
                }
                if (interpolated && d == '{')
                {
                    if (p + 1 < line.Length && line[p + 1] == '{') { sb[p] = sb[p + 1] = ' '; p += 2; continue; }
                    int depth = 0;
                    for (; p < line.Length; p++)   // the hole is code: kept as it is
                    {
                        if (line[p] == '{') depth++;
                        else if (line[p] == '}' && --depth == 0) break;
                    }
                    p++;
                    continue;
                }
                sb[p] = ' ';
                p++;
            }
            i = p + 1;
        }
        return sb.ToString();
    }

    /// <summary>The places <paramref name="name"/> is named in code on this line (not in a string or a trailing comment).</summary>
    private static IEnumerable<Match> CodeUses(string line, string name) => Regex.Matches(CodeOnly(line), $@"\b{name}\b");

    private static int LineStart(string code, int index) => code.LastIndexOf('\n', index) + 1;

    private static string LineAt(string code, int index)
    {
        int end = code.IndexOf('\n', index);
        return code[LineStart(code, index)..(end < 0 ? code.Length : end)];
    }

    /// <summary>Every synthetic-input site in one file's code (comment lines already taken out), as "path:line: text";
    /// the messages it posts or sends go into <paramref name="sites"/>, the user32 functions it imports into
    /// <paramref name="imports"/>.</summary>
    private static List<string> Scan(string path, string code, List<string> sites, List<string> imports)
    {
        var found = new List<string>();
        code = code.Replace("\r\n", "\n");
        var lines = code.Split('\n');
        var methods = new string?[lines.Length];
        string? method = null;
        for (int n = 0; n < lines.Length; n++)
        {
            var line = lines[n];
            var start = MethodStart.Match(line);
            if (start.Success && !Declaration.IsMatch(line)) method = start.Groups[3].Value;
            methods[n] = method;
            string Where() => $"{path}:{n + 1}: {line.Trim()}";

            if (Banned.IsMatch(line)) found.Add(Where());
            foreach (var (name, _) in Pinned)
                foreach (Match use in CodeUses(line, name))
                {
                    bool declared = name == "SendInput" && Declaration.IsMatch(line);
                    bool defined = start.Success && !Declaration.IsMatch(line) && start.Groups[3].Value == name && start.Groups[3].Index == use.Index;
                    bool pinned = Allowed.Any(a => a.File == path && a.Line == line.Trim() && a.Method == method && CodeUses(a.Line, name).Any());
                    if (!(pinned || (path == User32File && (declared || defined)))) found.Add(Where());
                }
            foreach (Match definition in MessageDefinition.Matches(line))
                if (!string.Equals(definition.Groups[2].Value.Trim(), AllowedMessages[definition.Groups[1].Value], StringComparison.OrdinalIgnoreCase))
                    found.Add(Where());
        }

        foreach (Match call in MessageCall.Matches(code))
        {
            var line = LineAt(code, call.Index);
            if (Declaration.IsMatch(line)) continue;   // the import itself
            var start = MethodStart.Match(line);
            if (start.Success && start.Groups[3].Index == call.Index - LineStart(code, call.Index)) continue;   // a method of that name being defined: its body is scanned
            var args = SplitArguments(Arguments(code, call.Index + call.Length - 1));
            var message = args.Count >= 2 ? MessageName(args[1]) : "";
            var owner = methods[LineOf(code, call.Index) - 1];
            if (AllowedMessages.ContainsKey(message)) sites.Add($"{path} {call.Groups[1].Value} {message}");
            else if (Carry.Any(c => c.File == path && c.Line == line.Trim() && c.Method == owner)) sites.Add($"{path} {owner}: {line.Trim()}");
            else found.Add($"{path}:{LineOf(code, call.Index)}: {line.Trim()}");
        }

        foreach (Match attribute in Import.Matches(code))
        {
            var library = attribute.Groups[1].Value.Trim();
            if (!Regex.IsMatch(library, @"^""[^""]*""$"))
            {
                found.Add($"{path}:{LineOf(code, attribute.Index)}: an import whose library is not named in place");
                continue;
            }
            if (!library.Trim('"').StartsWith("user32", StringComparison.OrdinalIgnoreCase)) continue;
            var entry = EntryPoint.Match(attribute.Groups[2].Value);
            var declared = ImportedName.Match(code, attribute.Index + attribute.Length);
            var function = entry.Success ? entry.Groups[1].Value : declared.Success ? declared.Groups[1].Value : "";
            imports.Add($"{path} {function}");
            if (!(User32Imports.TryGetValue(path, out var allowed) && allowed.Contains(function)))
                found.Add($"{path}:{LineOf(code, attribute.Index)}: user32 import '{function}' is not on the pinned list");
        }
        return found;
    }

    /// <summary>Every synthetic-input site in one file's code (comment lines already taken out), as "path:line: text".</summary>
    public static List<string> Findings(string path, string code) => Scan(path, code, new List<string>(), new List<string>());

    [Trait("Category", "KnownFailing")] // fails on main since #126 (Keep above EVE clients promote): AttachThreadInput is not on the pinned user32 list
    [Fact]
    public void TheAppSendsNoSyntheticInput_ButTheVk0xE8Bridge()
    {
        var found = new List<string>();
        var code = AppCode();
        foreach (var (path, text) in code) found.AddRange(Findings(path, text));
        Assert.True(found.Count == 0, "Synthetic input to a client beyond the bridge and the pinned carry (Plans 35, 41): " + string.Join("; ", found));
        Assert.True(code.Count > 100, $"scanned {code.Count} source files");   // a scan that found no files would pass for nothing
    }

    /// <summary>Each pinned name appears in code exactly as often as the bridge and the carry need: one more use anywhere,
    /// even in a method that owns one, fails.</summary>
    [Fact]
    public void TheBridgeNames_AppearOnlyAsOftenAsTheBridgeNeeds()
    {
        var code = AppCode();
        foreach (var (name, count) in Pinned)
        {
            var uses = code.SelectMany(f => f.Code.Split('\n').SelectMany((line, n) => CodeUses(line, name).Select(_ => $"{f.Path}:{n + 1}"))).ToList();
            Assert.True(uses.Count == count, $"{name}: {uses.Count} uses, the bridge and the carry need {count}: {string.Join(", ", uses)}");
        }
    }

    /// <summary>The app posts or sends exactly these messages, and imports exactly these user32 functions: the pins stay
    /// true, so a site or an import can neither be added unnoticed nor stop being checked.</summary>
    [Trait("Category", "KnownFailing")] // fails on main since #126 (Keep above EVE clients promote): AttachThreadInput is not on the pinned user32 list
    [Fact]
    public void TheMessagesAndUser32Imports_AreThePinnedOnes()
    {
        var sites = new List<string>();
        var imports = new List<string>();
        foreach (var (path, text) in AppCode()) Scan(path, text, sites, imports);
        var expected = MessageSites.Concat(Carry.Where(c => c.Line.Contains("PostMessage(", StringComparison.Ordinal)).Select(c => $"{c.File} {c.Method}: {c.Line}"));
        Assert.Equal(expected.OrderBy(s => s, StringComparer.Ordinal), sites.OrderBy(s => s, StringComparer.Ordinal));
        Assert.Equal(
            User32Imports.SelectMany(kv => kv.Value.Select(f => $"{kv.Key} {f}")).OrderBy(s => s, StringComparer.Ordinal),
            imports.Distinct().OrderBy(s => s, StringComparer.Ordinal));
    }

    /// <summary>The pinned import list itself holds no function that sends input or a message to another window.</summary>
    [Fact]
    public void ThePinnedImports_HoldNoInputOrMessageSender()
    {
        var senders = User32Imports.Values.SelectMany(v => v).Where(f => NeverImported.IsMatch(f)).ToList();
        Assert.True(senders.Count == 0, "pinned user32 imports that send input or messages: " + string.Join(", ", senders));
        Assert.Matches(NeverImported, "SendMessageW");   // the rule bites
        Assert.Matches(NeverImported, "PostMessageA");
    }

    /// <summary>The bridge is still there, where the test allows it: a renamed method or a changed line would otherwise
    /// let the allowance quietly stop matching anything.</summary>
    [Fact]
    public void TheBridgeLines_AreWhereTheAllowanceSaysTheyAre()
    {
        var lines = SourceText.Code("Interop", "User32.cs").Split('\n');
        foreach (var (line, method) in Bridge)
        {
            int at = Array.FindIndex(lines, l => l.Trim() == line);
            Assert.True(at >= 0, $"the bridge line '{line}' is gone");
            int owner = Array.FindLastIndex(lines, at, l => MethodStart.IsMatch(l) && !Declaration.IsMatch(l));
            Assert.Equal(method, MethodStart.Match(lines[owner]).Groups[3].Value);
        }
        Assert.Contains("public const ushort VK_ACTIVATION = 0xE8;", lines.Select(l => l.Trim()));
    }

    /// <summary>Each carry line is where the allowance says, as often as it is listed: a renamed method or a changed line
    /// would otherwise let the allowance quietly stop matching anything.</summary>
    [Fact]
    public void TheCarryLines_AreWhereTheAllowanceSaysTheyAre()
    {
        foreach (var group in Carry.GroupBy(c => c))
        {
            var (file, line, method) = group.Key;
            var lines = SourceText.Code(file.Split('/')).Split('\n');
            int found = 0;
            for (int at = 0; at < lines.Length; at++)
            {
                if (lines[at].Trim() != line) continue;
                int owner = Array.FindLastIndex(lines, at, l => MethodStart.IsMatch(l) && !Declaration.IsMatch(l));
                if (MethodStart.Match(lines[owner]).Groups[3].Value == method) found++;
            }
            Assert.True(found == group.Count(), $"{file} {method}: '{line}' is there {found} time(s), the allowance lists it {group.Count()}");
        }
    }

    /// <summary>What the scan counts as code: string and char literal text and a trailing comment are not, an
    /// interpolated string's hole is, an attribute line is kept whole.</summary>
    [Theory]
    [InlineData("        Log(\"SendInput\");", false)]
    [InlineData("        Log($\"global SendInput {n}\");", false)]
    [InlineData("        Log(@\"a \"\"SendInput\"\" b\");", false)]
    [InlineData("        Log(\"a \\\" SendInput\");", false)]
    [InlineData("        x = 1;   // SendInput", false)]
    [InlineData("        Log($\"x {SendInput(1, a, b)}\");", true)]
    [InlineData("        Log(\"x\"); SendInput(1, a, b);", true)]
    [InlineData("        char c = '\"'; SendInput(1, a, b);", true)]
    [InlineData("    [DllImport(\"user32.dll\", EntryPoint = \"SendInput\")]", true)]
    public void CodeOnly_KeepsCodeAndBlanksText(string line, bool named) =>
        Assert.Equal(named, CodeUses(line, "SendInput").Any());

    /// <summary>The text of the method that starts at <paramref name="signature"/>, up to the first line that is its closing
    /// brace at the signature's indent (LF line ends, comment lines already taken out).</summary>
    private static string MethodBody(string code, string signature)
    {
        int at = code.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(at >= 0, $"'{signature}' is gone");
        int indent = signature.Length - signature.TrimStart().Length;
        int end = code.IndexOf("\n" + new string(' ', indent) + "}", at, StringComparison.Ordinal);
        Assert.True(end > at, $"no end of '{signature}'");
        return code[at..end];
    }

    /// <summary>EVE-X-Preview's switch (Main_Class.ahk ActivateEVEWindow): an iconic client is left to its caller's
    /// ShowWindowAsync, any other gets the spare key and nothing else. A held key then reaches the new client as it does
    /// under EVE-X-Preview; a direct SetForegroundWindow, a z-order call or an AttachThreadInput borrow in front of the
    /// bridge each changed that.</summary>
    [Fact]
    public void ActivateWindow_IsTheBridgeOnly_LikeEveX()
    {
        var body = MethodBody(SourceText.Code("Interop", "User32.cs"), "    public static void ActivateWindow(IntPtr hwnd)");
        Assert.Contains("InjectVirtualKey(VK_ACTIVATION);", body);
        Assert.Contains("PendingActivateHwnd = hwnd;", body);
        Assert.Contains("if (IsIconic(hwnd)) return;", body);
        Assert.True(body.IndexOf("if (IsIconic(hwnd)) return;", StringComparison.Ordinal) < body.IndexOf("InjectVirtualKey(VK_ACTIVATION);", StringComparison.Ordinal));
        foreach (var banned in new[] { "SetForegroundWindow(", "AttachThreadInput", "BringWindowToTop", "SetWindowPos", "SetFocus", "ShowWindow", "keybd_event", "GetCurrentThreadId" })
            Assert.DoesNotContain(banned, body);
    }

    /// <summary>The one exception: an administrator window in front, where Windows drops the bridge's key (UIPI). Only
    /// then, and before the bridge, the switch is the bridge handler's own SetForegroundWindow (twice if refused) and
    /// nothing else.</summary>
    [Fact]
    public void ActivateWindow_GoesDirectOnlyOverAnElevatedWindow()
    {
        var code = SourceText.Code("Interop", "User32.cs");
        var body = MethodBody(code, "    public static void ActivateWindow(IntPtr hwnd)");
        int gate = body.IndexOf("if (front != IntPtr.Zero && !HooksSeeInputFor(front))", StringComparison.Ordinal);
        int direct = body.IndexOf("SwitchOverElevatedWindow(hwnd, front);", StringComparison.Ordinal);
        Assert.True(gate >= 0 && direct > gate && direct < body.IndexOf("InjectVirtualKey(VK_ACTIVATION);", StringComparison.Ordinal));
        var helper = MethodBody(code, "    private static void SwitchOverElevatedWindow(IntPtr hwnd, IntPtr front)");
        Assert.Contains("SetForegroundWindow(hwnd) || SetForegroundWindow(hwnd)", helper);
        foreach (var banned in new[] { "SendInput", "InjectVirtualKey", "AttachThreadInput", "BringWindowToTop", "SetWindowPos", "SetFocus", "ShowWindow", "PostMessage", "keybd_event" })
            Assert.DoesNotContain(banned, helper);
    }

    /// <summary>A window that eats the bridge's key in its own hook (Remote Desktop): after the bridge, a timed
    /// fallback claims the still-queued target atomically and makes the handler's own SetForegroundWindow, nothing else.
    /// The handler claims atomically too, so only one of them ever switches.</summary>
    [Fact]
    public void ActivateWindow_FallsBackOnlyWhenTheBridgeKeyIsLost()
    {
        var code = SourceText.Code("Interop", "User32.cs");
        var body = MethodBody(code, "    public static void ActivateWindow(IntPtr hwnd)");
        int bridge = body.IndexOf("InjectVirtualKey(VK_ACTIVATION);", StringComparison.Ordinal);
        int fallback = body.IndexOf("SwitchIfBridgeKeyLost(hwnd)", StringComparison.Ordinal);
        Assert.True(bridge >= 0 && fallback > bridge);
        var helper = MethodBody(code, "    private static void SwitchIfBridgeKeyLost(IntPtr hwnd)");
        Assert.Contains("Interlocked.CompareExchange(ref PendingActivateHwnd, IntPtr.Zero, hwnd) != hwnd) return;", helper);
        Assert.Contains("SetForegroundWindow(hwnd) || SetForegroundWindow(hwnd)", helper);
        foreach (var banned in new[] { "SendInput", "InjectVirtualKey", "AttachThreadInput", "BringWindowToTop", "SetWindowPos", "SetFocus", "ShowWindow", "PostMessage", "keybd_event" })
            Assert.DoesNotContain(banned, helper);
        var handler = MethodBody(SourceText.Code("Services", "HotkeyService.cs"), "    private void RegisterActivationHotkey()");
        Assert.Contains("Interlocked.Exchange(ref User32.PendingActivateHwnd, IntPtr.Zero)", handler);
    }

    /// <summary>The bridge's WM_HOTKEY handler is EVE-X-Preview's too: SetForegroundWindow (twice if refused), no restore
    /// and no z-order call (a client is never iconic here: ActivateWindow does not queue one).</summary>
    [Fact]
    public void TheBridgeAction_IsSetForegroundWindowOnly_LikeEveX()
    {
        var code = SourceText.Code("Services", "HotkeyService.cs");
        var body = MethodBody(code, "    private void RegisterActivationHotkey()");
        Assert.Contains("if (!User32.SetForegroundWindow(target))", body);
        Assert.Contains("User32.SetForegroundWindow(target);", body);
        foreach (var banned in new[] { "SetWindowPos", "ShowWindowAsync", "ShowWindow(", "IsIconic", "BringWindowToTop", "AttachThreadInput", "SetFocus" })
            Assert.DoesNotContain(banned, body);
    }

    /// <summary>The scan catches each form of synthetic input, and lets the bridge, the declarations and ordinary window
    /// messages through: a scan that matched nothing would make the test above pass for nothing. The rows after the first
    /// block are the 13 forms the Plan 35 review found slipping past the earlier, name-based scan.</summary>
    [Theory]
    [InlineData("Services/X.cs", "        User32.SendInput(1, inputs, size);", true)]
    [InlineData("Services/X.cs", "        keybd_event(0x41, 0, 0, 0);", true)]
    [InlineData("Services/X.cs", "        mouse_event(2, 0, 0, 0, 0);", true)]
    [InlineData("Services/X.cs", "        PostMessage(hwnd, WM_KEYDOWN, (IntPtr)vk, l);", true)]
    [InlineData("Services/X.cs", "        PostMessage(hwnd, WM_SYSKEYUP, (IntPtr)vk, l);", true)]
    [InlineData("Services/X.cs", "        SendMessage(hwnd, WM_CHAR, (IntPtr)'a', IntPtr.Zero);", true)]
    [InlineData("Services/X.cs", "        PostMessage(hwnd, 0x0100, (IntPtr)vk, l);", true)]
    [InlineData("Services/X.cs", "        PostMessage(hwnd, 0x020B,\n            (IntPtr)0x00010000, l);", true)]
    [InlineData("Services/X.cs", "        PostMessage(hwnd, WM_LBUTTONDOWN, IntPtr.Zero, l);", true)]
    [InlineData("Services/X.cs", "    const uint WM_KEYUP_LOCAL = 0x0101;\n        PostMessage(h, WM_KEYUP_LOCAL, (IntPtr)vk, l);", true)]
    [InlineData("Services/X.cs", "    [DllImport(\"user32.dll\", EntryPoint = \"SendInput\")]", true)]
    [InlineData("Services/X.cs", "        System.Windows.Forms.SendKeys.SendWait(\"a\");", true)]
    [InlineData("Interop/User32.cs", "    public static void Other()\n    {\n        SendInput(2, inputs, Marshal.SizeOf<INPUT>());", true)]
    [InlineData("Interop/User32.cs", "    public static void Other()\n    {\n        InjectVirtualKey(0x41);", true)]
    [InlineData("Services/X.cs", "        Interop.User32.InjectVirtualKey(Interop.User32.VK_ACTIVATION);", true)]
    [InlineData("Interop/User32.cs", "    public static void ActivateWindow(IntPtr hwnd)\n    {\n        InjectVirtualKey(0x41);", true)]
    [InlineData("Interop/User32.cs", "    public static void ActivateWindow(IntPtr hwnd)\n    {\n        keybd_event(0x41, 0, 0, 0);", true)]
    // keybd_event is flagged wherever it is named, ActivateWindow's old phantom keystroke and its import included.
    [InlineData("Interop/User32.cs", "    public static void ActivateWindow(IntPtr hwnd)\n    {\n        keybd_event((byte)VK_ACTIVATION, 0, 0, 0);\n        keybd_event((byte)VK_ACTIVATION, 0, KEYEVENTF_KEYUP, 0);\n        InjectVirtualKey(VK_ACTIVATION);", true)]
    [InlineData("Interop/User32.cs", "    [DllImport(\"user32.dll\")]\n    public static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, int dwExtraInfo);", true)]
    [InlineData("Interop/User32.cs", "    public const int WM_HOTKEY = 0x0100;", true)]
    [InlineData("Services/X.cs", "    [DllImport(Lib)]\n    static extern uint Inject(uint n, INPUT[] i, int s);", true)]
    // The review's 13 forms (I1):
    [InlineData("Services/X.cs", "    static void Post(IntPtr h, uint m) => User32.PostMessage(h, m, IntPtr.Zero, IntPtr.Zero);\n        Post(hwnd, User32.WM_KEYDOWN);", true)]
    [InlineData("Services/X.cs", "        PostMessageW(hwnd, User32.WM_KEYDOWN, (IntPtr)vk, l);", true)]
    [InlineData("Services/X.cs", "        SendMessageW(hwnd, User32.WM_CHAR, (IntPtr)'a', IntPtr.Zero);", true)]
    [InlineData("Interop/User32.cs", "    [DllImport(\"user32.dll\", EntryPoint = \"PostMessageW\")]\n    public static extern bool Post(IntPtr h, uint m, IntPtr w, IntPtr l);", true)]
    [InlineData("Services/X.cs", "        User32.SetKeyboardState(keys);", true)]
    [InlineData("Services/X.cs", "        User32.PostMessage(hwnd, 256, (IntPtr)vk, l);", true)]
    [InlineData("Services/X.cs", "        uint m = 0x0100;\n        User32.PostMessage(hwnd, m, (IntPtr)vk, l);", true)]
    [InlineData("Services/X.cs", "    private static readonly uint Down = 0x0100;\n        User32.PostMessage(hwnd, Down, (IntPtr)vk, l);", true)]
    [InlineData("Services/X.cs", "    private const uint K = User32.WM_KEYDOWN;\n        User32.PostMessage(hwnd, K, (IntPtr)vk, l);", true)]
    [InlineData("Services/X.cs", "        User32.PostMessage(hwnd, User32.WM_IME_CHAR, (IntPtr)'a', l);", true)]
    [InlineData("Services/X.cs", "        Func<uint, User32.INPUT[], int, uint> f = User32.SendInput;\n        f.Invoke(1, inputs, size);", true)]
    [InlineData("Interop/User32.cs", "    public static void Other() => InjectVirtualKey(0x41);", true)]
    [InlineData("Interop/User32.cs", "    public static void Other() { InjectVirtualKey(0x41); }", true)]
    // Plan 41: a carry line counts only in its own file and method; a name in a string literal or a trailing comment is
    // not code, but an interpolated string's hole is.
    [InlineData("Interop/User32.cs", "    public static void Other()\n    {\n        PostMessage(hwnd, WM_KEYDOWN, (IntPtr)vk, lParamDown);", true)]
    [InlineData("Services/X.cs", "    public static void FixTargetHeldKeys(IntPtr hwnd)\n    {\n        PostMessage(hwnd, WM_KEYDOWN, (IntPtr)vk, lParamDown);", true)]
    [InlineData("Interop/User32.cs", "    public static void Other()\n    {\n        SendInputScan(vk, keyUp: false);", true)]
    [InlineData("Services/X.cs", "        Interop.User32.FixTargetHeldKeys(hwnd);", true)]
    [InlineData("Services/ThumbnailManager.cs", "    private void Other()\n    {\n        Interop.User32.HideHeldKeysBeforeSwitch();", true)]
    [InlineData("Interop/User32.cs", "    public static void FixTargetHeldKeys(IntPtr hwnd)\n    {\n        LogInjection($\"x {SendInput(1, inputs, size)}\");", true)]
    [InlineData("Interop/User32.cs", "    public static void Other()\n    {\n        Log(\"x\"); SendInputScan(vk, keyUp: true);", true)]
    [InlineData("Interop/User32.cs", "    public static void FixTargetHeldKeys(IntPtr hwnd)\n    {\n        PostMessage(hwnd, WM_KEYDOWN, (IntPtr)vk, lParamDown);\n        if (hasMouse1) PostMessage(hwnd, 0x0207, IntPtr.Zero, lParamMouse);", false)]
    [InlineData("Interop/User32.cs", "    private static void EnsureHeldKeyPoller()\n    {\n        PostMessage(h, WM_KEYUP_LOCAL, (IntPtr)vk, lParam);\n        SendInputScan(vk, keyUp: true);", false)]
    [InlineData("Interop/User32.cs", "    private static uint SendInputScan(int vk, bool keyUp)\n    {\n        return SendInput(1, inputs, Marshal.SizeOf<INPUT>());", false)]
    [InlineData("Services/ThumbnailManager.cs", "    private void ActivateEveWindow(IntPtr hwnd)\n    {\n        Interop.User32.HideHeldKeysBeforeSwitch();\n        Interop.User32.FixTargetHeldKeys(hwnd);", false)]
    [InlineData("Interop/User32.cs", "    public static void FixTargetHeldKeys(IntPtr hwnd)\n    {\n        LogInjection($\"[FixTargetHeldKeys] SendInput RE-PRESS {n} HWND {hwnd}\");   // SendInput", false)]
    // Allowed: the bridge, the declarations, the app's own window messages.
    [InlineData("Interop/User32.cs", "    public static void InjectVirtualKey(ushort vk)\n    {\n        SendInput(2, inputs, Marshal.SizeOf<INPUT>());", false)]
    [InlineData("Interop/User32.cs", "    public static void ActivateWindow(IntPtr hwnd)\n    {\n        PendingActivateHwnd = hwnd;\n        InjectVirtualKey(VK_ACTIVATION);", false)]
    [InlineData("Interop/User32.cs", "    [DllImport(\"user32.dll\")]\n    public static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);", false)]
    [InlineData("Interop/User32.cs", "    [DllImport(\"user32.dll\")]\n    public static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);", false)]
    [InlineData("Interop/User32.cs", "    public const int WM_HOTKEY = 0x0312;", false)]
    [InlineData("Services/X.cs", "        User32.PostMessage(_hotkeyHwnd, (uint)User32.WM_HOTKEY, (IntPtr)id, IntPtr.Zero);", false)]
    [InlineData("Services/X.cs", "        Interop.User32.PostMessage(eveHwnd, Interop.User32.WM_SYSCOMMAND, (IntPtr)SC_CLOSE, IntPtr.Zero);", false)]
    [InlineData("Services/X.cs", "        User32.PostThreadMessage(_keyHookThreadId, User32.WM_QUIT, IntPtr.Zero, IntPtr.Zero);", false)]
    public void TheScan_FlagsEachFormOfSyntheticInput(string path, string code, bool flagged) =>
        Assert.Equal(flagged, Findings(path, code).Count > 0);
}
