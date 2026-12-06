using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace EveMultiPreview.Tests;

/// <summary>One kind of English log line (Fixtures/logs/shapes.en.json): EVE's wording with {slots}, and what the log
/// monitor must raise for it.</summary>
public sealed record LogShape(string Id, string Log, string Source, int Take, string Template, string[] Expect,
    string[]? Pve, string[]? Today, string[]? TodayPve, string? Gap)
{
    /// <summary>What the monitor must raise for a line of this shape. While a known bug (Gap) is open, that is what it
    /// raises today, so the bug is written down in the fixture instead of hidden behind a skipped test.</summary>
    public string[] Expected(bool pveMode) => pveMode
        ? (Gap != null ? TodayPve : null) ?? Pve ?? (Gap != null ? Today : null) ?? Expect
        : (Gap != null ? Today : null) ?? Expect;
}

/// <summary>One English fixture line (Fixtures/logs/en.json).</summary>
public sealed record LogLine(string Shape, string Origin, string Line);

/// <summary>One line derived from a pattern of Resources/alert_patterns.json (Fixtures/logs/patterns.*.json).</summary>
public sealed record PatternLine(string Key, string Pattern, string? Pattern2, string Log, string Template, string[] Expect,
    string[]? Pve, string[]? Today, string? Gap, string? Sender)
{
    public string[] Expected(bool pveMode) => (Gap != null ? Today : null) ?? (pveMode ? Pve : null) ?? Expect;
}

public sealed record PatternFile(string Language, string Origin, string Header, PatternLine[] Lines);

/// <summary>The log fixtures of IDEAS #24 and the one rule they all obey: a slot holds a value of pool.json and
/// nothing else. A fixture line is checked by turning its template into a pattern in which every slot can only be a
/// pool value (or digits, where the slot is a number), and matching the whole line against it.</summary>
public static class LogFixtures
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };
    private static readonly Regex Slot = new(@"\{([a-z]+?)(\d?)\}", RegexOptions.CultureInvariant);

    public static string Folder => RepoPaths.File("tests", "EveMultiPreview.Tests", "Fixtures", "logs");

    /// <summary>The fixtures as the tests use them: loaded once, and only after every file has been checked against its
    /// pin, so no JSON of an unreviewed file is ever parsed, and no parser message can quote one.</summary>
    private static readonly Lazy<Loaded> Default = new(() => Load(Folder, requirePins: true));

    /// <summary>Reads a fixtures folder. With <paramref name="requirePins"/> the pins are checked first and a failure is
    /// the fixed <see cref="RequirePinned"/> message. The guard tests that damage a copy on purpose pass false, for a
    /// copy in a temp folder only: the real folder is never read without its pins, so asking for that throws. That is
    /// also what keeps the default loader above honest: with requirePins false it could not load at all.</summary>
    public static Loaded Load(string folder, bool requirePins)
    {
        if (requirePins) RequirePinned(folder);
        else if (IsRealFolder(folder))
            throw new InvalidOperationException(
                "The real fixtures folder is only ever read with its pins checked. Load(folder, requirePins: false) is for a damaged copy in a temp folder.");
        return new Loaded(folder);
    }

    /// <summary>Whether a path is the real fixtures folder, however it is spelled (case, a trailing separator, "..").</summary>
    private static bool IsRealFolder(string folder) =>
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(Folder)),
            StringComparison.OrdinalIgnoreCase);

    public sealed class Loaded
    {
        private readonly JsonElement _pool, _shapes;

        internal Loaded(string folder)
        {
            _pool = Read(folder, "pool.json");
            _shapes = Read(folder, "shapes.en.json");
            Pool = _pool.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.Array)
                .ToDictionary(p => p.Name, p => p.Value.EnumerateArray().Select(v => v.GetString()!).ToArray());
            Vocab = _shapes.GetProperty("vocab").EnumerateObject()
                .ToDictionary(p => p.Name, p => p.Value.EnumerateArray().Select(v => v.GetString()!).ToArray());
            Shapes = _shapes.GetProperty("shapes").Deserialize<LogShape[]>(Json)!;
            English = File.Exists(Path.Combine(folder, "en.json")) ? Read(folder, "en.json").GetProperty("lines").Deserialize<LogLine[]>(Json)! : Array.Empty<LogLine>();
            Patterns = Directory.GetFiles(folder, "patterns.*.json").OrderBy(f => f, StringComparer.Ordinal)
                .Select(f => Read(folder, Path.GetFileName(f)).Deserialize<PatternFile>(Json)!).ToList();
        }

        private static JsonElement Read(string folder, string name) =>
            JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, name), Encoding.UTF8)).RootElement;

        /// <summary>The pool's lists: kind to the only values a slot of that kind may hold.</summary>
        public IReadOnlyDictionary<string, string[]> Pool { get; }
        public string Listener => _pool.GetProperty("listener").GetString()!;
        public string Timestamp => _pool.GetProperty("timestamp").GetString()!;
        public string TypeId => _pool.GetProperty("typeid").GetString()!;
        /// <summary>Slots that hold one of a few words of EVE's own ("Hits", "Smashes"; "scramble", "disruption").</summary>
        public IReadOnlyDictionary<string, string[]> Vocab { get; }
        public IReadOnlyList<LogShape> Shapes { get; }
        public IReadOnlyList<LogLine> English { get; }
        public IReadOnlyList<PatternFile> Patterns { get; }
    }

    public static IReadOnlyDictionary<string, string[]> Pool => Default.Value.Pool;
    public static string Listener => Default.Value.Listener;
    public static string Timestamp => Default.Value.Timestamp;
    public static string TypeId => Default.Value.TypeId;
    public static IReadOnlyDictionary<string, string[]> Vocab => Default.Value.Vocab;
    public static IReadOnlyList<LogShape> Shapes => Default.Value.Shapes;
    public static IReadOnlyList<LogLine> English => Default.Value.English;
    public static IReadOnlyList<PatternFile> Patterns => Default.Value.Patterns;

    /// <summary>The pool a kind of slot is filled from: {anyone} (a character or an NPC, the line doesn't say) takes a character.</summary>
    private static string PoolOf(string kind) => kind == "anyone" ? "char" : kind;

    private static string Alternation(IEnumerable<string> values) => string.Join("|", values.Select(Regex.Escape));

    /// <summary>What a slot of this kind may hold in a fixture line.</summary>
    private static string Allowed(string kind) => kind switch
    {
        "ts" => Regex.Escape(Timestamp),
        "typeid" => Regex.Escape(TypeId),
        "n" => "[0-9]{1,7}",
        "isk" => "[0-9]{1,3}(?:,[0-9]{3}){0,2}",
        "dist" => "[0-9]{1,7}(?:[.,][0-9]{1,7}){0,3}",
        _ when Vocab.ContainsKey(kind) => Alternation(Vocab[kind]),
        _ => Alternation(Pool[PoolOf(kind)]),      // KeyNotFoundException: a template names a kind the pool doesn't have
    };

    /// <summary>The template as a pattern over a whole line: the template's own text, and in each slot a pool value.
    /// The same slot name twice means the same value twice.</summary>
    public static Regex Strict(string template)
    {
        var pattern = new StringBuilder(@"\A");
        var names = new List<string>();
        int at = 0;
        foreach (Match slot in Slot.Matches(template))
        {
            pattern.Append(Regex.Escape(template[at..slot.Index]));
            string name = slot.Groups[1].Value + slot.Groups[2].Value;
            if (names.Contains(name)) pattern.Append(@"\k<").Append(name).Append('>');
            else
            {
                names.Add(name);
                pattern.Append("(?<").Append(name).Append('>').Append(Allowed(slot.Groups[1].Value)).Append(')');
            }
            at = slot.Index + slot.Length;
        }
        pattern.Append(Regex.Escape(template[at..])).Append(@"\z");
        return new Regex(pattern.ToString(), RegexOptions.CultureInvariant);
    }

    /// <summary>The slot values of a fixture line, or null when the line isn't its template filled from the pool.</summary>
    public static IReadOnlyDictionary<string, string>? Slots(string template, string line)
    {
        var regex = Strict(template);
        var match = regex.Match(line);
        return match.Success
            ? regex.GetGroupNames().Where(n => !int.TryParse(n, out _)).ToDictionary(n => n, n => match.Groups[n].Value)
            : null;
    }

    /// <summary>A template with its slots filled from the pool: value number <paramref name="turn"/> of each list, so
    /// different lines use different names. Numbers are 1234.</summary>
    public static (string Line, IReadOnlyDictionary<string, string> Slots) Fill(string template, int turn)
    {
        var values = new Dictionary<string, string>();
        string line = Slot.Replace(template, slot =>
        {
            string name = slot.Groups[1].Value + slot.Groups[2].Value, kind = slot.Groups[1].Value;
            if (values.TryGetValue(name, out var known)) return known;
            string value = kind switch
            {
                "ts" => Timestamp,
                "typeid" => TypeId,
                "n" or "isk" or "dist" => "1234",
                _ when Vocab.ContainsKey(kind) => Vocab[kind][turn % Vocab[kind].Length],
                _ => Pool[PoolOf(kind)][(turn + values.Count) % Pool[PoolOf(kind)].Length],
            };
            values[name] = value;
            return value;
        });
        return (line, values);
    }

    /// <summary>An expected event with its {slots} replaced by the line's values: "system:{system2}" → "system:Jita".</summary>
    public static string[] Resolve(string[] expected, IReadOnlyDictionary<string, string> slots) =>
        expected.Select(e => Slot.Replace(e, m => slots[m.Groups[1].Value + m.Groups[2].Value])).ToArray();

    // ── The guards around the fixtures. None of them returns a value from a fixture: they name a file, an entry
    //    number or a kind of list, and counts. ──

    /// <summary>The 8 languages an EVE client has; one patterns.&lt;language&gt;.json each.</summary>
    public static readonly string[] Languages = { "de", "en", "es", "fr", "ja", "ko", "ru", "zh" };

    /// <summary>SHA-256 of every file of the fixtures folder, over its text with a BOM dropped and CRLF turned into LF (so
    /// a checkout with core.autocrlf gives the same value). Nothing is read into a test until all of these hold, which
    /// is what lets a failure message quote a fixture: only reviewed text can reach one. Update a pin only after
    /// checking the file holds EVE's own wording and invented names. en.json and the eight patterns files are
    /// generated (extract_en.py, derive_patterns.py): re-run the script, never edit them by hand, then copy the hash the
    /// failure shows.</summary>
    public static readonly IReadOnlyDictionary<string, string> Pins = new Dictionary<string, string>
    {
        ["pool.json"] = "07b00ab560d940da6e7edd0b8bc30efff3ef2d6d825a938a3558f79b1f4394a4",
        ["shapes.en.json"] = "b6793733b3dbe5aabc270cae3d8f8517c60f0dc8d1629585a5f99313fbdaa8d0",
        ["en.json"] = "f4119bab69743c541cc5cba1ae8877785d444a8c60c4d1c4a24f4ee3ae085b0d",
        ["patterns.de.json"] = "95b3e3bf7d022fba56c47e0a34a6cc27c7893080741e3740843ea59e2d47ad3f",
        ["patterns.en.json"] = "5f489b578c34aa44623a7860d8f5ba011d77cb8ad4017c20811b881e0d963b7b",
        ["patterns.es.json"] = "92da0b51095b3a0ae73f383bdafe6a9844ccaf033ee0fb642af0363b6755a9c4",
        ["patterns.fr.json"] = "9f0d7c8341882988c3b6754266626c93bedf11c9141df5f83282ccf08b9f3cb0",
        ["patterns.ja.json"] = "9085da116f4447cd337399e2349c16e35ec0342ada51875a97a2fc9ff60ffcdf",
        ["patterns.ko.json"] = "10f7ff3436dfffbb1eee42a30249d2b5606944e51e8ffe7bdf392da0565cd80f",
        ["patterns.ru.json"] = "c67bfc0eb1c8a967d07988a6a67db34e603fcd0124dce110f12bb8ddd5999725",
        ["patterns.zh.json"] = "f3781573bc94a738efe6fcb5e98d048d9ac9eedd97f1fd64531faf7518955534",
    };

    /// <summary>Every file the fixtures folder holds, and nothing else may be there.</summary>
    public static readonly string[] KnownFiles = Pins.Keys.ToArray();

    /// <summary>What is wrong with the folder's files against <see cref="Pins"/>, from the raw text and without parsing
    /// any JSON. A message names a known file and prints the hash computed from it, never content; a file that is not
    /// in the table is only counted.</summary>
    public static List<string> PinProblems(string folder)
    {
        var problems = new List<string>();
        int unexpected = Directory.GetFileSystemEntries(folder).Count(e => !Pins.ContainsKey(Path.GetFileName(e)));
        if (unexpected > 0) problems.Add($"{unexpected} unexpected file(s) or folder(s) in the fixtures folder.");
        foreach (var (file, pin) in Pins)
        {
            if (!File.Exists(Path.Combine(folder, file))) { problems.Add($"{file} is missing."); continue; }
            string hash = Sha256(folder, file);
            if (hash == pin) continue;
            string what = file is "pool.json" or "shapes.en.json"
                ? "It is hand-written: check that it holds only EVE's own wording and invented names, then update its pin in LogFixtures.Pins."
                : file == "en.json"
                    ? "It is generated by tools/golden-logs/extract_en.py: do not edit it by hand; check that it holds only EVE's own wording and invented names, then update its pin."
                    : "It is generated by tools/golden-logs/derive_patterns.py from Resources/alert_patterns.json (it changes whenever that file does): re-run the script instead of editing it by hand, check the result, then update its pin.";
            problems.Add($"{file} changed (SHA-256 of its text is now {hash}). {what}");
        }
        return problems;
    }

    /// <summary>Throws, with a message that names files and hashes and holds no content, unless every fixture file is
    /// the one that was reviewed. Called before anything is parsed.</summary>
    public static void RequirePinned(string folder)
    {
        var problems = PinProblems(folder);
        if (problems.Count > 0) throw new InvalidOperationException("The log fixtures are not the reviewed ones. " + string.Join(" ", problems));
    }

    /// <summary>The lists of pool.json.</summary>
    public static readonly string[] PoolKinds =
    {
        "char", "corp", "ally", "id", "ship", "npc", "weapon", "drone", "module", "miner", "ore", "ice", "gas", "crystal",
        "charge", "object", "system", "station",
    };

    /// <summary>The vocabulary lists of shapes.en.json.</summary>
    public static readonly string[] VocabKinds = { "quality", "tackle" };

    /// <summary>A fixture file's text as the pins see it: no BOM, LF line ends (a checkout with core.autocrlf may hold CRLF).</summary>
    public static string ReadText(string folder, string name) =>
        File.ReadAllText(Path.Combine(folder, name), Encoding.UTF8).Replace("\r\n", "\n");

    public static string Sha256(string folder, string name) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(ReadText(folder, name))));

    private static HashSet<string> Members<T>() => typeof(T).GetConstructors().Single().GetParameters()
        .Select(p => char.ToLowerInvariant(p.Name![0]) + p.Name[1..]).ToHashSet(StringComparer.Ordinal);

    /// <summary>True when the object has a member outside <paramref name="allowed"/> (or the same member twice), or
    /// isn't an object at all. The deserializer would skip such a member, and a pasted line could hide in one.</summary>
    private static bool HasOtherMembers(JsonElement element, ISet<string> allowed)
    {
        if (element.ValueKind != JsonValueKind.Object) return true;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        return element.EnumerateObject().Any(p => !allowed.Contains(p.Name) || !seen.Add(p.Name));
    }

    private static void CheckEntries<T>(List<string> problems, string file, JsonElement root, string member)
    {
        if (!root.TryGetProperty(member, out var entries) || entries.ValueKind != JsonValueKind.Array)
        {
            problems.Add($"{file}: '{member}' is not a list");
            return;
        }
        var allowed = Members<T>();
        int i = 0;
        foreach (var entry in entries.EnumerateArray())
        {
            i++;
            if (HasOtherMembers(entry, allowed)) problems.Add($"{file}: entry {i} has a member that is not part of the format");
        }
    }

    /// <summary>What is wrong with the fixtures folder's make-up, as messages that name a file and an entry number and
    /// never a value: a file that should not be there, a root or an entry with a member nobody reads, a vocabulary
    /// list that is not one of the known ones or that shadows a pool list.</summary>
    public static List<string> StructureProblems(string folder)
    {
        var problems = new List<string>();
        int unexpected = Directory.GetFileSystemEntries(folder).Count(e => !KnownFiles.Contains(Path.GetFileName(e), StringComparer.Ordinal));
        if (unexpected > 0) problems.Add($"{unexpected} unexpected file(s) or folder(s) in the fixtures folder");
        foreach (var file in KnownFiles)
        {
            if (!File.Exists(Path.Combine(folder, file))) { problems.Add($"{file} is missing"); continue; }
            JsonElement root;
            try { root = JsonDocument.Parse(ReadText(folder, file)).RootElement; }
            catch (JsonException) { problems.Add($"{file} is not valid JSON"); continue; }

            var rootMembers = file switch
            {
                "pool.json" => new[] { "comment", "listener", "timestamp", "typeid" }.Concat(PoolKinds).ToArray(),
                "shapes.en.json" => new[] { "comment", "vocab", "shapes" },
                "en.json" => new[] { "language", "lines" },
                _ => new[] { "language", "origin", "header", "lines" },
            };
            if (HasOtherMembers(root, rootMembers.ToHashSet(StringComparer.Ordinal)) || root.EnumerateObject().Count() != rootMembers.Length)
                problems.Add($"{file}: the root members are not the expected ones");
            else if (file == "shapes.en.json")
            {
                CheckEntries<LogShape>(problems, file, root, "shapes");
                var vocab = root.GetProperty("vocab");
                var keys = vocab.ValueKind == JsonValueKind.Object ? vocab.EnumerateObject().Select(p => p.Name).ToList() : new List<string>();
                if (!keys.OrderBy(k => k, StringComparer.Ordinal).SequenceEqual(VocabKinds)) problems.Add($"{file}: the vocab lists are not the known ones");
                // A second line of defence: the known-keys check above already refuses any key that is not quality or tackle.
                if (keys.Any(k => PoolKinds.Contains(k))) problems.Add($"{file}: a vocab list has the name of a pool list");
            }
            else if (file == "en.json") CheckEntries<LogLine>(problems, file, root, "lines");
            else if (file != "pool.json") CheckEntries<PatternLine>(problems, file, root, "lines");
        }
        return problems;
    }

    /// <summary>The words a made-up character may be built from, and the ones that mark it as made up.</summary>
    private static readonly HashSet<string> NameWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "Fixture", "F1xture", "O'Fixture", "Golden", "G0lden", "Alpha", "Bravo", "Two", "Charlie", "delta", "Echo", "Fox-Trot", "Listener",
    };
    private static readonly HashSet<string> NameMarks = new(StringComparer.OrdinalIgnoreCase) { "Fixture", "F1xture", "O'Fixture", "Golden", "G0lden" };
    private static readonly HashSet<string> Tickers = new(StringComparer.Ordinal)
    {
        "FIXT1", "GLD.N", "-F-X-", "9FX", "F1X9", "FIXAL", "GOLD.", "F I X", ".FXG.",
    };
    private static readonly HashSet<string> Ids = new(StringComparer.Ordinal) { "9900000001", "9900000002", "9900000003" };

    private static bool IsMadeUpName(string name)
    {
        var words = name.Split(' ');
        return words.All(NameWords.Contains) && words.Any(NameMarks.Contains);
    }

    private static bool IsId(string id) => Regex.IsMatch(id, @"\A99000000[0-9]{2}\z") && long.Parse(id) > int.MaxValue && Ids.Contains(id);

    /// <summary>What is wrong with the pool's people, tickers, ids, time and type id, as messages that name the list and
    /// the number of the value and never the value. Whole values only: a name is made of approved words, a ticker is on
    /// a closed list, an id is one of three digit runs above any id EVE gives out. The other lists are pinned by hash.</summary>
    public static List<string> PoolProblems(IReadOnlyDictionary<string, string[]> pool, string listener, string timestamp, string typeId)
    {
        var problems = new List<string>();
        void Each(string kind, string[] values, Func<string, bool> ok, string what)
        {
            for (int i = 0; i < values.Length; i++)
                if (!ok(values[i])) problems.Add($"pool.json {kind} #{i + 1} is not {what}");
        }
        Each("char", pool["char"], IsMadeUpName, "a made-up name");
        Each("corp", pool["corp"], Tickers.Contains, "a made-up ticker");
        Each("ally", pool["ally"], Tickers.Contains, "a made-up ticker");
        Each("id", pool["id"], IsId, "a made-up id");
        if (!IsMadeUpName(listener)) problems.Add("pool.json listener is not a made-up name");
        if (pool["char"].Contains(listener)) problems.Add("pool.json listener is also in the char list");
        if (timestamp != "2026.01.01 00:00:00") problems.Add("pool.json timestamp is not the fixed one");
        if (!Regex.IsMatch(typeId, @"\A[0-9]{1,7}\z")) problems.Add("pool.json typeid is not a number");
        foreach (var (kind, values) in pool)
            if (values.Length != values.Distinct().Count()) problems.Add($"pool.json {kind} holds a value twice");
        return problems;
    }

    /// <summary>The pool of a fixtures folder, checked as the guards check it.</summary>
    public static List<string> PoolProblems(string folder)
    {
        var root = JsonDocument.Parse(ReadText(folder, "pool.json")).RootElement;
        var pool = root.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.Array)
            .ToDictionary(p => p.Name, p => p.Value.EnumerateArray().Select(v => v.GetString() ?? "").ToArray());
        return PoolProblems(pool, root.GetProperty("listener").GetString() ?? "", root.GetProperty("timestamp").GetString() ?? "",
            root.GetProperty("typeid").GetString() ?? "");
    }

    /// <summary>A text for a failure message: every slot value of the line replaced by its slot's name, so a name that
    /// got into a fixture is not printed.</summary>
    public static string Hide(string text, IReadOnlyDictionary<string, string> slots)
    {
        foreach (var (name, value) in slots.Where(s => s.Value.Length > 0).OrderByDescending(s => s.Value.Length))
            text = text.Replace(value, "{" + name + "}", StringComparison.Ordinal);
        return text;
    }
}
