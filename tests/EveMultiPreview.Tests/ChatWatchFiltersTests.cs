using System.Collections.Generic;
using System.IO;
using System.IO.Enumeration;
using System.Linq;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS P64: which file names the chat folder's watcher wakes the reader for. The helper is pure: it is given
/// the rules and returns the filters, so nothing here starts a watcher or touches a folder.</summary>
public class ChatWatchFiltersTests : IDisposable
{
    private readonly TempDir _t = new();
    public void Dispose() => _t.Dispose();

    private static CustomAlertRule Rule(string channel, string id) => new()
    {
        Id = id, Name = "A rule", Enabled = true, Pattern = "cyno", Kind = CustomRules.KindText,
        Source = CustomRules.SourceChat, Channel = channel,
    };

    private CustomAlertEngine Engine(params string[] channels) => CustomAlertEngine.Build(
        channels.Select((c, i) => Rule(c, "ab12cd3" + i)).ToList(), new ErrorLog(() => _t.File("error_log.txt")))!;

    /// <summary>The wildcard match a FileSystemWatcher applies to a file name, on Windows (ignoring case).</summary>
    private static bool Wakes(IEnumerable<string> filters, string file) =>
        filters.Any(f => FileSystemName.MatchesSimpleExpression(f, file, ignoreCase: true));

    [Fact]
    public void WithNoRules_OnlyLocalWakesTheReader_AsBefore()
    {
        Assert.Equal(new[] { "Local_*.txt" }, LogMonitorService.ChatWatchFilters(null));
    }

    [Fact]
    public void EachRuleChannelIsAddedBehindLocal_OnceEach_AndLocalIsNeverRepeated()
    {
        var filters = LogMonitorService.ChatWatchFilters(Engine("Fleet", "local", "Corp", "FLEET"));
        Assert.Equal(new[] { "Local_*.txt", "Fleet_*.txt", "Corp_*.txt" }, filters);     // Local first, however the rules name it
    }

    [Fact]
    public void TheFilters_WakeForEveryLogOfAWatchedChannel_AndForNoOtherChannel()
    {
        var filters = LogMonitorService.ChatWatchFilters(Engine("Fleet", "Fleet Intel"));
        Assert.True(Wakes(filters, "Local_20260101_130000_9900000001.txt"));
        Assert.True(Wakes(filters, "Local_20260101_130000.txt"));                         // a log from before character ids
        Assert.True(Wakes(filters, "Fleet_20260101_130000_9900000001.txt"));
        Assert.True(Wakes(filters, "fleet_20260101_130000_9900000001.txt"));              // Windows ignores case
        Assert.True(Wakes(filters, "Fleet Intel_20260101_130000_9900000001.txt"));        // a space is part of the name
        Assert.False(Wakes(filters, "Corp_20260101_130000_9900000001.txt"));
        Assert.False(Wakes(filters, "20260101_130000_9900000001.txt"));                   // a game log is the other watcher's
        Assert.False(Wakes(filters, "Fleet_20260101_130000_9900000001.log"));
        Assert.False(Wakes(LogMonitorService.ChatWatchFilters(null), "Fleet_20260101_130000_9900000001.txt"));
    }
}
