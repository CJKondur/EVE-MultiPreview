using System.Linq;
using System.Text;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>Plan 38 (IDEAS P126): the live-state reply the Stream Deck plugin reads. The lines are protocol: the plugin parses
/// them byte for byte, so these tests pin the exact text, not a sentence an owner may reword.</summary>
public class LiveStateTests
{
    private static readonly LiveGlobals Globals = new(true, false, true, true, false, "warning", "Mining", "Mining");

    private static NameBarEntry Entry(string name, string? colour = null, string? severity = null, bool active = false) =>
        new(name, colour, severity, active);

    [Fact]
    public void Lines_GlobalsFirstInFixedOrder_ThenOneLinePerEntry()
    {
        var entries = new[]
        {
            Entry("Fixture Alpha", "#4fc3f7", "critical", active: true),
            Entry("Fixture Bravo", null, "Warning"),     // a severity in any case is the lower-case word
            Entry("Fixture Charlie", "teal", "bogus"),   // a colour that is no #RRGGBB is a dash; a word nobody knows is none
        };
        var lines = LiveState.Lines(Globals, entries, n => n);
        Assert.Equal(new[]
        {
            "v=1",
            "do-not-disturb=on",
            "focus-mode=off",
            "thumbnails=hidden",
            "name-bar=on",
            "streamer=off",
            "alert=warning",
            "profile=Mining",
            "profile-shown=Mining",
            "c=1|critical|4FC3F7|Fixture Alpha|Fixture Alpha",
            "c=0|warning|-|Fixture Bravo|Fixture Bravo",
            "c=0|none|-|Fixture Charlie|Fixture Charlie",
        }, lines);
        Assert.All(lines, l => Assert.True(LiveState.IsLine(l), l));
        Assert.Equal(1, LiveState.Version);
        Assert.Equal(200, LiveState.MaxLineBytes);
    }

    [Fact]
    public void EachSwitch_FollowsItsOwnField_AndNoEntriesIsJustTheNineGlobals()
    {
        var flipped = new LiveGlobals(false, true, false, false, true, null, "Default", "Profile 1");
        var lines = LiveState.Lines(flipped, System.Array.Empty<NameBarEntry>(), n => n);
        Assert.Equal(new[]
        {
            "v=1", "do-not-disturb=off", "focus-mode=on", "thumbnails=shown", "name-bar=off", "streamer=on", "alert=none",
            "profile=Default", "profile-shown=Profile 1",
        }, lines);
    }

    [Fact]
    public void AProfileNameCleanRefuses_GivesAnEmptyValue_NotACutOne()
    {
        var g = new LiveGlobals(false, false, false, false, false, null, new string('p', RemoteCommand.MaxArgumentLength + 1), "--shown");
        var lines = LiveState.Lines(g, System.Array.Empty<NameBarEntry>(), n => n);
        Assert.Equal("profile=", lines[7]);
        Assert.Equal("profile-shown=", lines[8]);
        Assert.True(LiveState.IsLine(lines[7]));
        Assert.True(LiveState.IsLine(lines[8]));
    }

    [Fact]
    public void Colour_NormalisesHashRgb_AndAnythingElseIsDash()
    {
        Assert.Equal("4FC3F7", LiveState.Colour("#4fc3f7"));
        Assert.Equal("4FC3F7", LiveState.Colour("#4FC3F7"));
        Assert.Equal("-", LiveState.Colour("red"));
        Assert.Equal("-", LiveState.Colour(null));
        Assert.Equal("-", LiveState.Colour(""));
        Assert.Equal("-", LiveState.Colour("#fff"));          // three digits: not read
        Assert.Equal("-", LiveState.Colour("#80ff00ff"));     // with an alpha: not read
        Assert.Equal("-", LiveState.Colour("#gg0000"));
        Assert.Equal("-", LiveState.Colour("4fc3f7"));        // no hash
    }

    [Fact]
    public void StreamerOn_ShownIsMasked_RealNameStillLast()
    {
        try
        {
            StreamerMask.Follow(() => true);
            var maskedName = StreamerMask.Name(StreamerKind.Character, "Fixture Alpha");
            Assert.NotEqual("Fixture Alpha", maskedName);
            var g = new LiveGlobals(false, false, false, false, true, null, "Mining", StreamerMask.Name(StreamerKind.Profile, "Mining"));
            var lines = LiveState.Lines(g, new[] { Entry("Fixture Alpha", "#4fc3f7", "info", true) },
                n => StreamerMask.Name(StreamerKind.Character, n));
            Assert.Equal("streamer=on", lines[5]);
            Assert.Equal("profile=Mining", lines[7]);                       // the real profile stays, the shown one is the mask
            Assert.NotEqual("profile-shown=Mining", lines[8]);
            Assert.StartsWith("profile-shown=", lines[8]);
            Assert.Equal("c=1|info|4FC3F7|" + maskedName + "|Fixture Alpha", lines[9]);
            Assert.True(LiveState.IsLine(lines[9]));
        }
        finally { StreamerMask.Reset(); }
    }

    [Fact]
    public void IsLine_RefusesPipeInName_ControlChars_SixFields_AndOverlongLines()
    {
        Assert.True(LiveState.IsLine("c=0|none|-|Fixture Alpha|Fixture Alpha"));
        Assert.True(LiveState.IsLine("c=1|critical|00FF7F|Client 1|Fixture Alpha"));
        Assert.True(LiveState.IsLine("v=1"));
        Assert.True(LiveState.IsLine("alert=info"));
        Assert.True(LiveState.IsLine("profile=Mining"));
        Assert.True(LiveState.IsLine("profile="));

        Assert.False(LiveState.IsLine("c=0|none|-|Fixture|Alpha|Bravo"));                    // a name with a bar makes six fields
        Assert.False(LiveState.IsLine("c=0|none|-|Fixture Alpha"));                          // four
        Assert.False(LiveState.IsLine("c=0|none|-|Fixture\u0007Alpha|Fixture Alpha"));       // a control character
        Assert.False(LiveState.IsLine("c=0|none|-|Fixture\nAlpha|Fixture Alpha"));           // a line break
        Assert.False(LiveState.IsLine("c=0|none|-|Fixture\u2028Alpha|Fixture Alpha"));       // a line separator
        Assert.False(LiveState.IsLine("c=0|none|-|Fixture\u200EAlpha|Fixture Alpha"));       // a format character
        Assert.False(LiveState.IsLine("c=0|none|-|Fixture \uD800|Fixture Alpha"));           // a lone surrogate
        Assert.False(LiveState.IsLine("c=2|none|-|Fixture Alpha|Fixture Alpha"));            // front is 1 or 0
        Assert.False(LiveState.IsLine("c=0|severe|-|Fixture Alpha|Fixture Alpha"));
        Assert.False(LiveState.IsLine("c=0|none|ff00ff|Fixture Alpha|Fixture Alpha"));       // lower case, as Colour never gives it
        Assert.False(LiveState.IsLine("c=0|none|FF00|Fixture Alpha|Fixture Alpha"));
        Assert.False(LiveState.IsLine("c=0|none|-||Fixture Alpha"));                         // an empty shown name
        Assert.False(LiveState.IsLine("c=0|none|-|Fixture Alpha|"));
        Assert.False(LiveState.IsLine("c=0|none|-|Fixture Alpha|" + new string('x', RemoteCommand.MaxArgumentLength + 1)));
        Assert.False(LiveState.IsLine("c=0|none|-|--Fixture|Fixture Alpha"));                // Clean refuses a name that starts a switch
        Assert.False(LiveState.IsLine("alert=severe"));
        Assert.False(LiveState.IsLine("do-not-disturb=yes"));
        Assert.False(LiveState.IsLine("v=2"));
        Assert.False(LiveState.IsLine("unknown=1"));
        Assert.False(LiveState.IsLine("no equals sign"));
        Assert.False(LiveState.IsLine("profile=--x"));
        Assert.False(LiveState.IsLine("profile=Min\u0000ing"));
        Assert.False(LiveState.IsLine(""));
        Assert.False(LiveState.IsLine(null));

        // overlong: each field passes Clean (64 characters of 3 bytes each), the line is 400 bytes
        var wide = new string('\u4E2D', RemoteCommand.MaxArgumentLength);
        var line = "c=0|none|-|" + wide + "|" + wide;
        Assert.True(Encoding.UTF8.GetByteCount(line) > LiveState.MaxLineBytes);
        Assert.False(LiveState.IsLine(line));
        // and the limit is inclusive: 200 bytes pass, 201 do not (both values are under Clean's 64 characters)
        var exact = "profile-shown=" + new string('\u4E2D', 62);
        Assert.Equal(LiveState.MaxLineBytes, Encoding.UTF8.GetByteCount(exact));
        Assert.True(LiveState.IsLine(exact));
        Assert.Equal(LiveState.MaxLineBytes + 1, Encoding.UTF8.GetByteCount(exact + "x"));
        Assert.False(LiveState.IsLine(exact + "x"));
    }

    [Fact]
    public void Frame_LeavesOutACharacterWhoseNameWouldBreakTheLine_AndKeepsTheRest()
    {
        var entries = new[] { Entry("Fixture Alpha"), Entry("Fixture|Evil"), Entry("Fixture\u0007Bell"), Entry("Fixture Bravo") };
        var frame = QueryPayload.Frame(LiveState.Lines(Globals, entries, n => n), LiveState.IsLine);
        var read = QueryPayload.Parse(frame.AsSpan(2))!;
        Assert.Equal(9 + 2, read.Count);
        Assert.Equal("c=0|none|-|Fixture Alpha|Fixture Alpha", read[9]);
        Assert.Equal("c=0|none|-|Fixture Bravo|Fixture Bravo", read[10]);
    }

    [Fact]
    public void Frame_AtTheCap_KeepsEveryGlobal_AndOnlyWholeCharacterLines()
    {
        var entries = Enumerable.Range(0, 60).Select(i => Entry(("Fixture " + i.ToString("D2")).PadRight(37, 'x'), "#4fc3f7")).ToArray();
        var all = LiveState.Lines(Globals, entries, n => n);
        var frame = QueryPayload.Frame(all, LiveState.IsLine);
        int length = (frame[0] << 8) | frame[1];
        Assert.Equal(frame.Length - 2, length);
        Assert.True(length <= QueryPayload.MaxBytes);
        var read = QueryPayload.Parse(frame.AsSpan(2))!;
        Assert.Equal(all.Take(9), read.Take(9));                                   // every global survives
        Assert.True(read.Count > 9 && read.Count < all.Count, "some characters fit, not all of them");
        Assert.Equal(all.Take(read.Count), read);                                  // whole lines, in order, the last one complete
        Assert.All(read, l => Assert.True(LiveState.IsLine(l), l));
        Assert.EndsWith("|" + entries[read.Count - 10].Name, read[^1]);
        // no room was left for the next whole line
        Assert.True(length + Encoding.UTF8.GetByteCount(all[read.Count]) + 1 > QueryPayload.MaxBytes);
    }

    // ── Plan 38 addendum (EVE icons): the event of the alert, in two new keys ──

    private static NameBarEntry Alerting(string name, string severity, string? eventKey, bool active = false) =>
        new(name, null, severity, active, eventKey);

    private static readonly LiveGlobals WithEvent = new(true, false, true, true, false, "critical", "Mining", "Mining", "warp_scramble");

    [Fact]
    public void EventKey_AllowListed_CustomBecomesCustom_UnknownIsNull()
    {
        Assert.Equal("warp_scramble", LiveState.EventKey("warp_scramble"));
        Assert.Equal("client_ready", LiveState.EventKey("client_ready"));
        Assert.Equal("custom", LiveState.EventKey("custom:abc123"));          // the rule's id never leaves
        Assert.Equal("custom", LiveState.EventKey("custom:"));
        Assert.Equal("custom", LiveState.EventKey("custom"));
        Assert.Null(LiveState.EventKey("Warp_Scramble"));                     // a key is exact, as the log monitor raises it
        Assert.Null(LiveState.EventKey("typed by the player"));
        Assert.Null(LiveState.EventKey("e1"));
        Assert.Null(LiveState.EventKey(""));
        Assert.Null(LiveState.EventKey(null));

        var entries = new[] { Alerting("Fixture Alpha", "warning", "custom:abc123"), Alerting("Fixture Bravo", "warning", "my secret rule") };
        var lines = LiveState.Lines(new LiveGlobals(false, false, false, false, false, "warning", "P", "P", "custom:abc123"), entries, n => n);
        Assert.DoesNotContain(lines, l => l.Contains("abc123") || l.Contains("secret"));
        Assert.Contains("alert-event=custom", lines);
        Assert.Contains("e=Fixture Alpha|custom", lines);
        Assert.DoesNotContain(lines, l => l.StartsWith("e=Fixture Bravo"));   // not a word of the list: no line, the plugin draws the symbol
    }

    /// <summary>The list is a literal copy (the thin sender cannot see the alert code); a new built-in event that is not added to
    /// it fails here.</summary>
    [Fact]
    public void EventKeys_EqualAlertEventsListedPlusCustom()
    {
        var expected = EveMultiPreview.SettingsUi.AlertEvents.Listed.Select(e => e.Key).Append("custom");
        Assert.Equal(expected.OrderBy(k => k, System.StringComparer.Ordinal), LiveState.EventKeys.OrderBy(k => k, System.StringComparer.Ordinal));
        Assert.Equal(LiveState.EventKeys.Count, LiveState.EventKeys.Distinct().Count());
    }

    [Fact]
    public void Lines_AlertEventGlobal_AfterProfileShown_AndEventLinesAfterAllCharacters()
    {
        var entries = new[]
        {
            Alerting("Fixture Alpha", "critical", "warp_scramble", active: true),
            Alerting("Fixture Bravo", "none", null),
            Alerting("Fixture Charlie", "info", "client_ready"),
            Alerting("Fixture Delta", "warning", "mine_cargo_full"),
        };
        var lines = LiveState.Lines(WithEvent, entries, n => n);
        Assert.Equal(new[]
        {
            "v=1", "do-not-disturb=on", "focus-mode=off", "thumbnails=hidden", "name-bar=on", "streamer=off", "alert=critical",
            "profile=Mining", "profile-shown=Mining",
            "alert-event=warp_scramble",
            "c=1|critical|-|Fixture Alpha|Fixture Alpha",
            "c=0|none|-|Fixture Bravo|Fixture Bravo",
            "c=0|info|-|Fixture Charlie|Fixture Charlie",
            "c=0|warning|-|Fixture Delta|Fixture Delta",
            "e=Fixture Alpha|warp_scramble",
            "e=Fixture Charlie|client_ready",
            "e=Fixture Delta|mine_cargo_full",
        }, lines);
        Assert.All(lines, l => Assert.True(LiveState.IsLine(l), l));
    }

    [Fact]
    public void Lines_NoEventLines_WhenNothingUnseen()
    {
        var plain = new[]
        {
            Entry("Fixture Alpha", "#4fc3f7", "critical", active: true), Entry("Fixture Bravo", null, "Warning"), Entry("Fixture Charlie", "teal", "bogus"),
        };
        var today = LiveState.Lines(Globals, plain, n => n);
        Assert.Equal(12, today.Count);
        Assert.DoesNotContain(today, l => l.StartsWith("alert-event=") || l.StartsWith("e="));

        // nothing unseen: an event key with no severity behind it (none, or a word nobody knows) is not sent, and neither is an unlisted one
        var idle = new LiveGlobals(true, false, true, true, false, null, "Mining", "Mining", "attack");
        var entries = new[]
        {
            Alerting("Fixture Alpha", "none", "attack"), Entry("Fixture Bravo", null, null), Alerting("Fixture Charlie", "bogus", "attack"),
            Alerting("Fixture Delta", "critical", "not an event"),
        };
        var lines = LiveState.Lines(idle, entries, n => n);
        Assert.Equal(9 + 4, lines.Count);                                                  // nine globals, four characters, nothing else
        Assert.DoesNotContain(lines, l => l.StartsWith("alert-event=") || l.StartsWith("e="));
        // and the same text as a reply that never heard of events, byte for byte
        Assert.Equal(LiveState.Lines(new LiveGlobals(true, false, true, true, false, null, "Mining", "Mining"),
            entries.Select(e => e with { EventKey = null }).ToArray(), n => n), lines);
    }

    [Fact]
    public void Lines_NoEventLineForACharacterWhoseCharacterLineIsRefused()
    {
        var entries = new[]
        {
            Alerting("Fixture|Bad", "critical", "attack"),                       // a bar in the name: no c= line, so no e= line
            Alerting("Fixture Alpha", "critical", "attack"),
            Alerting(new string('x', RemoteCommand.MaxArgumentLength + 1), "critical", "attack"),
        };
        var lines = LiveState.Lines(Globals, entries, n => n);
        var frame = QueryPayload.Parse(QueryPayload.Frame(lines, LiveState.IsLine).AsSpan(2))!;
        Assert.Equal(new[] { "c=0|critical|-|Fixture Alpha|Fixture Alpha", "e=Fixture Alpha|attack" }, frame.Skip(9));
        Assert.DoesNotContain(lines, l => l.StartsWith("e=Fixture|") || l.StartsWith("e=xxx"));
    }

    [Fact]
    public void IsLine_AcceptsEventLines_RefusesUnknownKey_ThreeFields_PipeInName()
    {
        Assert.True(LiveState.IsLine("alert-event=warp_scramble"));
        Assert.True(LiveState.IsLine("alert-event=custom"));
        Assert.True(LiveState.IsLine("e=Fixture Alpha|warp_scramble"));
        Assert.True(LiveState.IsLine("e=Fixture Alpha|custom"));
        foreach (var key in LiveState.EventKeys)
        {
            Assert.True(LiveState.IsLine("alert-event=" + key), key);
            Assert.True(LiveState.IsLine("e=Fixture Alpha|" + key), key);
        }

        Assert.False(LiveState.IsLine("alert-event="));
        Assert.False(LiveState.IsLine("alert-event=custom:abc123"));                 // a rule's id never travels
        Assert.False(LiveState.IsLine("alert-event=Attack"));
        Assert.False(LiveState.IsLine("alert-event=not_an_event"));
        Assert.False(LiveState.IsLine("alert-event=attack|extra"));
        Assert.False(LiveState.IsLine("e=Fixture Alpha|not_an_event"));
        Assert.False(LiveState.IsLine("e=Fixture Alpha|custom:abc123"));
        Assert.False(LiveState.IsLine("e=Fixture Alpha|attack|critical"));            // three fields
        Assert.False(LiveState.IsLine("e=Fixture|Alpha|attack"));                     // a bar in the name makes three
        Assert.False(LiveState.IsLine("e=Fixture Alpha"));                            // one field
        Assert.False(LiveState.IsLine("e=|attack"));                                  // an empty name
        Assert.False(LiveState.IsLine("e=--Fixture|attack"));                         // Clean refuses a name that starts a switch
        Assert.False(LiveState.IsLine("e=Fixture\u0007Alpha|attack"));                // a control character
        Assert.False(LiveState.IsLine("e=" + new string('x', RemoteCommand.MaxArgumentLength + 1) + "|attack"));
        Assert.False(LiveState.IsLine("event=attack"));                               // neighbouring keys stay unknown
        Assert.False(LiveState.IsLine("c=0|none|-|Fixture Alpha|Fixture Alpha|attack"));   // a sixth c= field is still no line
    }

    /// <summary>At the cap Frame stops at the first line that does not fit; the event lines come after every character, so they go
    /// first: every global (the new one too) and every whole character line survive, and an event line never stands without its
    /// character.</summary>
    [Fact]
    public void Frame_AtTheCap_DropsEventLinesBeforeAnyCharacter()
    {
        var entries = Enumerable.Range(0, 60).Select(i => Alerting(("Fixture " + i.ToString("D2")).PadRight(37, 'x'), "critical", "attack")).ToArray();
        var all = LiveState.Lines(WithEvent, entries, n => n);
        var read = QueryPayload.Parse(QueryPayload.Frame(all, LiveState.IsLine).AsSpan(2))!;
        Assert.Equal(all.Take(10), read.Take(10));                                    // nine globals and alert-event=
        Assert.Contains("alert-event=warp_scramble", read);
        Assert.True(read.Count > 10 && read.Count < 10 + 60, "some characters fit, not all of them");
        Assert.DoesNotContain(read, l => l.StartsWith("e="));                         // the characters filled the reply: no event line

        // fewer characters: every character fits, the event lines are cut at the cap, in order, each with its own character
        var fewer = entries.Take(38).ToArray();
        var allFewer = LiveState.Lines(WithEvent, fewer, n => n);
        var frame = QueryPayload.Frame(allFewer, LiveState.IsLine);
        Assert.True(frame.Length - 2 <= QueryPayload.MaxBytes);
        var readFewer = QueryPayload.Parse(frame.AsSpan(2))!;
        var characters = readFewer.Where(l => l.StartsWith("c=")).ToList();
        var events = readFewer.Where(l => l.StartsWith("e=")).ToList();
        Assert.Equal(38, characters.Count);                                           // no character was lost to an event line
        Assert.True(events.Count > 0 && events.Count < 38, "some event lines fit, not all of them: " + events.Count);
        Assert.Equal(allFewer.Where(l => l.StartsWith("e=")).Take(events.Count), events);
        Assert.All(events, e => Assert.Contains(characters, c => c.EndsWith("|" + e.Substring(2, e.IndexOf('|') - 2))));
        Assert.True(readFewer.ToList().FindLastIndex(l => l.StartsWith("c=")) < readFewer.ToList().FindIndex(l => l.StartsWith("e=")));
    }

    // ── Plan 39 (Task 3): u= lines, every unseen alert kind per character ──

    private static (string Character, string EventKey, string Severity) Kind(string character, string eventKey, string severity) =>
        (character, eventKey, severity);

    [Fact]
    public void Lines_UnseenLinesAfterEventLines_InCharacterOrder()
    {
        var entries = new[]
        {
            Alerting("Fixture Alpha", "critical", "warp_scramble", active: true),
            Alerting("Fixture Bravo", "none", null),
            Alerting("Fixture Charlie", "warning", "mine_cargo_full"),
            Alerting("Fixture|Bad", "critical", "attack"),                       // no c= line, so no e= and no u= line
        };
        var unseen = new[]
        {
            Kind("Fixture Charlie", "mine_cargo_full", "warning"),
            Kind("Fixture Alpha", "custom:x", "info"),
            Kind("Fixture Alpha", "attack", "warning"),
            Kind("Fixture Alpha", "warp_scramble", "critical"),
            Kind("fixture charlie", "client_ready", "info"),                     // another case of the name: joined to the c= line's name
            Kind("Fixture Nobody", "attack", "critical"),                        // no c= line at all
            Kind("Fixture|Bad", "attack", "critical"),
        };
        // as it goes out: Frame leaves out the c= line of the name with a bar, as the other tests of this class read it
        var lines = QueryPayload.Parse(QueryPayload.Frame(LiveState.Lines(WithEvent, entries, n => n, unseen), LiveState.IsLine).AsSpan(2))!;
        Assert.Equal(new[]
        {
            "v=1", "do-not-disturb=on", "focus-mode=off", "thumbnails=hidden", "name-bar=on", "streamer=off", "alert=critical",
            "profile=Mining", "profile-shown=Mining",
            "alert-event=warp_scramble",
            "c=1|critical|-|Fixture Alpha|Fixture Alpha",
            "c=0|none|-|Fixture Bravo|Fixture Bravo",
            "c=0|warning|-|Fixture Charlie|Fixture Charlie",
            "e=Fixture Alpha|warp_scramble",
            "e=Fixture Charlie|mine_cargo_full",
            "u=Fixture Alpha|warp_scramble|critical",      // the c= order, then the most severe kind first, then the key
            "u=Fixture Alpha|attack|warning",
            "u=Fixture Alpha|custom|info",
            "u=Fixture Charlie|mine_cargo_full|warning",
            "u=Fixture Charlie|client_ready|info",
        }, lines);
        Assert.All(lines, l => Assert.True(LiveState.IsLine(l), l));
        // and not only dropped by the framing: no u= line is made for a name whose c= line is refused or that has no c= line
        Assert.DoesNotContain(LiveState.Lines(WithEvent, entries, n => n, unseen), l => l.StartsWith("u=Fixture|") || l.StartsWith("u=Fixture Nobody"));
    }

    [Fact]
    public void Lines_CustomRulesCollapseToCustom_NoIdLeaves()
    {
        var entries = new[] { Entry("Fixture Alpha") };
        var unseen = new[]
        {
            Kind("Fixture Alpha", "custom:abc123", "info"),
            Kind("Fixture Alpha", "custom:def456", "critical"),                  // two rules, one kind: the worse severity stays
            Kind("Fixture Alpha", "custom", "warning"),
            Kind("Fixture Alpha", "typed by the player", "critical"),            // not on the list: no line
            Kind("Fixture Alpha", "", "critical"),
            Kind("Fixture Alpha", "attack", "bogus"),                            // a severity nobody knows is none: no line
            Kind("Fixture Alpha", "decloak", "none"),
        };
        var lines = LiveState.Lines(Globals, entries, n => n, unseen);
        Assert.Equal(new[] { "u=Fixture Alpha|custom|critical" }, lines.Where(l => l.StartsWith("u=")));
        Assert.DoesNotContain(lines, l => l.Contains("abc123") || l.Contains("def456") || l.Contains("typed"));
    }

    [Fact]
    public void Lines_NoUnseen_IsTodaysOutputByteForByte()
    {
        var entries = new[]
        {
            Alerting("Fixture Alpha", "critical", "warp_scramble", active: true), Alerting("Fixture Bravo", "warning", "attack"),
            Entry("Fixture Charlie"),
        };
        var today = LiveState.Lines(WithEvent, entries, n => n);
        Assert.Equal(today, LiveState.Lines(WithEvent, entries, n => n, null));
        Assert.Equal(today, LiveState.Lines(WithEvent, entries, n => n, System.Array.Empty<(string, string, string)>()));
        // rows that join no c= line, or name nothing the plugin may be told, add nothing either
        Assert.Equal(today, LiveState.Lines(WithEvent, entries, n => n, new[]
        {
            Kind("Fixture Nobody", "attack", "critical"), Kind("Fixture Alpha", "not an event", "critical"), Kind("Fixture Alpha", "attack", "none"),
        }));
        Assert.DoesNotContain(today, l => l.StartsWith("u="));
    }

    [Fact]
    public void Lines_ANameShownIsNeverTheJoinKey_StreamerMaskKeepsTheRealNameInTheULine()
    {
        var entries = new[] { Alerting("Fixture Alpha", "critical", "attack") };
        var lines = LiveState.Lines(Globals, entries, n => "Client 1", new[] { Kind("Fixture Alpha", "attack", "critical") });
        Assert.Contains("c=0|critical|-|Client 1|Fixture Alpha", lines);
        Assert.Contains("u=Fixture Alpha|attack|critical", lines);
        Assert.DoesNotContain(lines, l => l.StartsWith("u=") && l.Contains("Client 1"));
    }

    [Fact]
    public void IsLine_UnseenLine_RefusesNoneSeverity_FourFields_UnknownKey()
    {
        foreach (var key in LiveState.EventKeys)
            foreach (var severity in new[] { "critical", "warning", "info" })
                Assert.True(LiveState.IsLine("u=Fixture Alpha|" + key + "|" + severity), key + " " + severity);

        Assert.False(LiveState.IsLine("u=Fixture Alpha|attack|none"));               // an unseen alert has a real severity
        Assert.False(LiveState.IsLine("u=Fixture Alpha|attack|Critical"));
        Assert.False(LiveState.IsLine("u=Fixture Alpha|attack|severe"));
        Assert.False(LiveState.IsLine("u=Fixture Alpha|attack|"));
        Assert.False(LiveState.IsLine("u=Fixture Alpha|attack|critical|extra"));     // four fields
        Assert.False(LiveState.IsLine("u=Fixture|Alpha|attack|critical"));           // a bar in the name makes four
        Assert.False(LiveState.IsLine("u=Fixture Alpha|attack"));                    // two
        Assert.False(LiveState.IsLine("u=Fixture Alpha"));
        Assert.False(LiveState.IsLine("u=Fixture Alpha|not_an_event|critical"));
        Assert.False(LiveState.IsLine("u=Fixture Alpha|custom:abc123|critical"));    // a rule's id never travels
        Assert.False(LiveState.IsLine("u=Fixture Alpha|Attack|critical"));
        Assert.False(LiveState.IsLine("u=|attack|critical"));                        // an empty name
        Assert.False(LiveState.IsLine("u=--Fixture|attack|critical"));               // Clean refuses a name that starts a switch
        Assert.False(LiveState.IsLine("u=Fixture\u0007Alpha|attack|critical"));
        Assert.False(LiveState.IsLine("u=Fixture\u2028Alpha|attack|critical"));
        Assert.False(LiveState.IsLine("u=Fixture \uD800|attack|critical"));
        Assert.False(LiveState.IsLine("u=" + new string('x', RemoteCommand.MaxArgumentLength + 1) + "|attack|critical"));
        // a 64-character name of three-byte characters makes the line longer than the line cap: left out, never cut
        var wide = new string('中', RemoteCommand.MaxArgumentLength);
        Assert.True(Encoding.UTF8.GetByteCount("u=" + wide + "|attack|critical") > LiveState.MaxLineBytes);
        Assert.False(LiveState.IsLine("u=" + wide + "|attack|critical"));
        var lines = LiveState.Lines(Globals, new[] { Entry(wide) }, n => n, new[] { Kind(wide, "attack", "critical") });
        Assert.DoesNotContain(lines, l => l.StartsWith("u="));                         // and the c= line of that name is already out
    }

    private static (NameBarEntry[] Entries, (string, string, string)[] Unseen) Crowd(int count)
    {
        var entries = Enumerable.Range(0, count)
            .Select(i => Alerting(("Fixture " + i.ToString("D2")).PadRight(37, 'x'), "critical", "attack")).ToArray();
        var unseen = entries.SelectMany(e => new[]
        {
            Kind(e.Name, "attack", "critical"), Kind(e.Name, "warp_scramble", "warning"), Kind(e.Name, "decloak", "info"),
        }).ToArray();
        return (entries, unseen);
    }

    /// <summary>The u= lines come after every e= line, so at the cap they go first: every global and every whole c= line survive,
    /// then the e= lines, and a u= line is cut whole, in order, never standing without its character.</summary>
    [Fact]
    public void Frame_AtTheCap_DropsUnseenBeforeEventAndCharacterLines()
    {
        // twenty characters: all c= and all e= fit, the u= lines are cut at the cap
        var (entries, unseen) = Crowd(20);
        var all = LiveState.Lines(WithEvent, entries, n => n, unseen);
        Assert.Equal(60, all.Count(l => l.StartsWith("u=")));
        var frame = QueryPayload.Frame(all, LiveState.IsLine);
        int length = (frame[0] << 8) | frame[1];
        Assert.Equal(frame.Length - 2, length);
        Assert.True(length <= QueryPayload.MaxBytes);
        var read = QueryPayload.Parse(frame.AsSpan(2))!;
        Assert.Equal(all.Take(10), read.Take(10));                                    // nine globals and alert-event=
        Assert.Equal(20, read.Count(l => l.StartsWith("c=")));
        Assert.Equal(20, read.Count(l => l.StartsWith("e=")));                        // no c= or e= line was lost to a u= line
        var us = read.Where(l => l.StartsWith("u=")).ToList();
        Assert.True(us.Count > 0 && us.Count < 60, "some u= lines fit, not all of them: " + us.Count);
        Assert.Equal(all.Where(l => l.StartsWith("u=")).Take(us.Count), us);           // whole lines, in order
        Assert.True(read.ToList().FindLastIndex(l => l.StartsWith("e=")) < read.ToList().FindIndex(l => l.StartsWith("u=")));
        Assert.All(us, u => Assert.Contains(read, l => l.StartsWith("c=") && l.EndsWith("|" + u.Substring(2, u.IndexOf('|') - 2))));
        Assert.True(length + Encoding.UTF8.GetByteCount(all[read.Count]) + 1 > QueryPayload.MaxBytes);   // no room for the next whole line

        // sixty characters: the c= lines alone fill the reply, so no e= and no u= line stands at all
        var (many, manyUnseen) = Crowd(60);
        var readMany = QueryPayload.Parse(QueryPayload.Frame(LiveState.Lines(WithEvent, many, n => n, manyUnseen), LiveState.IsLine).AsSpan(2))!;
        Assert.Equal(WithEvent.WorstEvent, readMany.Single(l => l.StartsWith("alert-event=")).Substring("alert-event=".Length));
        Assert.DoesNotContain(readMany, l => l.StartsWith("e=") || l.StartsWith("u="));
        Assert.True(readMany.Count(l => l.StartsWith("c=")) is > 0 and < 60);
    }

    // ── Plan 39 (Task 3): list-alert-types ──

    [Fact]
    public void AlertTypeLines_EveryEventKeyOnce_LabelWithPipeDropped()
    {
        var bad = new Dictionary<string, string>
        {
            ["attack"] = "Under|attack",                       // a bar would make a third field
            ["decloak"] = " padded ",                          // Clean would change it
            ["jammed"] = "",
            ["dps_high"] = "two\nlines",
            ["custom"] = new string('x', 200),                 // over the cap
            ["regroup"] = "Fixture\u0007Bell",
        };
        var lines = LiveState.AlertTypeLines(key => bad.TryGetValue(key, out var text) ? text : "Label " + key);
        Assert.Equal(LiveState.EventKeys.Count - bad.Count, lines.Count);
        Assert.Equal(LiveState.EventKeys.Where(k => !bad.ContainsKey(k)).Select(k => k + "|Label " + k), lines);   // EventKeys order, each once
        Assert.All(lines, l => Assert.True(LiveState.IsAlertTypeLine(l), l));
    }

    [Fact]
    public void IsAlertTypeLine_OneKeyOneLabel_NothingElse()
    {
        Assert.True(LiveState.IsAlertTypeLine("attack|Under attack"));
        Assert.True(LiveState.IsAlertTypeLine("custom|自定义警报"));
        foreach (var key in LiveState.EventKeys) Assert.True(LiveState.IsAlertTypeLine(key + "|x"), key);

        Assert.False(LiveState.IsAlertTypeLine(null));
        Assert.False(LiveState.IsAlertTypeLine(""));
        Assert.False(LiveState.IsAlertTypeLine("attack"));                           // no label
        Assert.False(LiveState.IsAlertTypeLine("attack|"));
        Assert.False(LiveState.IsAlertTypeLine("attack|Under|attack"));              // three fields
        Assert.False(LiveState.IsAlertTypeLine("custom:abc123|Rule"));               // a rule's id is not a key
        Assert.False(LiveState.IsAlertTypeLine("Attack|Under attack"));
        Assert.False(LiveState.IsAlertTypeLine("typed by the player|Under attack"));
        Assert.False(LiveState.IsAlertTypeLine("|Under attack"));
        Assert.False(LiveState.IsAlertTypeLine("attack|Under\nattack"));
        Assert.False(LiveState.IsAlertTypeLine("attack|Under\rattack"));
        Assert.False(LiveState.IsAlertTypeLine("attack|Under\u0000attack"));
        Assert.False(LiveState.IsAlertTypeLine("attack|Under\u200Eattack"));         // a format character
        Assert.False(LiveState.IsAlertTypeLine("attack|Under\u2028attack"));
        Assert.False(LiveState.IsAlertTypeLine("attack|Under \uD800"));              // a lone surrogate
        Assert.False(LiveState.IsAlertTypeLine("attack| Under attack"));             // Clean would change it
        Assert.False(LiveState.IsAlertTypeLine("attack|" + new string('x', RemoteCommand.MaxLabelLength + 1)));
        Assert.True(LiveState.IsAlertTypeLine("attack|" + new string('x', RemoteCommand.MaxLabelLength)));
        // the line cap holds too: a label of three-byte characters inside the character cap but over 200 bytes
        var wide = new string('中', RemoteCommand.MaxLabelLength);
        Assert.True(Encoding.UTF8.GetByteCount("warp_scramble|" + wide) > LiveState.MaxLineBytes);
        Assert.False(LiveState.IsAlertTypeLine("warp_scramble|" + wide));
    }

    /// <summary>The real catalogs, all nine languages: every event key keeps its line (so the reply is never cut by a label the
    /// guard refused) and the whole reply fits the payload cap.</summary>
    [Fact]
    public void AlertTypeLines_NineLanguageCatalogs_KeepEveryKey_InsideThePayloadCap()
    {
        foreach (var language in new[] { "en", "de", "fr", "es", "it", "ru", "zh", "ja", "ko" })
        {
            var strings = TestStrings.Load(language);
            var lines = LiveState.AlertTypeLines(key => strings["L.AlertEvt." + key]);
            Assert.True(LiveState.EventKeys.Count == lines.Count, language + " dropped " + (LiveState.EventKeys.Count - lines.Count) + " label(s)");
            var frame = QueryPayload.Frame(lines, LiveState.IsAlertTypeLine);
            Assert.Equal(lines.Sum(l => Encoding.UTF8.GetByteCount(l) + 1), (frame[0] << 8) | frame[1]);
            Assert.True(frame.Length - 2 <= QueryPayload.MaxBytes, language);
        }
        Assert.Contains("attack|" + TestStrings.Load("en")["L.AlertEvt.attack"], LiveState.AlertTypeLines(k => TestStrings.Load("en")["L.AlertEvt." + k]));
    }

    // ── Plan 40 (Task 1): d= (incoming DPS) and j= (jam milliseconds) ──

    private static Func<string, double> DpsOf(params (string Name, double Dps)[] values) =>
        name => values.Where(v => v.Name == name).Select(v => v.Dps).FirstOrDefault();

    private static Func<string, long> JamOf(params (string Name, long Ms)[] values) =>
        name => values.Where(v => v.Name == name).Select(v => v.Ms).FirstOrDefault();

    [Fact]
    public void Lines_DpsLine_OnlyForAnUnseenAttackOrDpsHigh_RoundedAndCalled_RealNameJoinKey()
    {
        var entries = new[]
        {
            Alerting("Fixture Alpha", "critical", "attack"),
            Alerting("Fixture Bravo", "warning", "dps_high"),
            Alerting("Fixture Charlie", "warning", "jammed"),     // unseen, but not an attack or a high DPS
            Alerting("Fixture Delta", "none", null),              // nothing unseen
            Alerting("Fixture Echo", "critical", "attack"),       // unseen attack, but under one point
        };
        var unseen = new[]
        {
            Kind("Fixture Alpha", "attack", "critical"), Kind("Fixture Bravo", "dps_high", "warning"),
            Kind("Fixture Charlie", "jammed", "warning"), Kind("Fixture Echo", "attack", "critical"),
        };
        var dps = DpsOf(("Fixture Alpha", 850.4), ("Fixture Bravo", 1199.5), ("Fixture Charlie", 500), ("Fixture Delta", 500), ("Fixture Echo", 0.49));
        // streamer mode masks the shown name; the line carries the real one
        var lines = LiveState.Lines(Globals, entries, n => "Masked " + n.Substring(8), unseen, dps);
        Assert.Equal(new[] { "d=Fixture Alpha|850", "d=Fixture Bravo|1200" }, lines.Where(l => l.StartsWith("d=")));
        Assert.All(lines, l => Assert.True(LiveState.IsLine(l), l));
    }

    [Fact]
    public void Lines_DpsLine_OneForACharacterWithBothKinds_AndTheCallbackIsAskedOnlyForThose()
    {
        var entries = new[] { Alerting("Fixture Alpha", "critical", "attack"), Alerting("Fixture Bravo", "none", null) };
        var unseen = new[] { Kind("Fixture Alpha", "attack", "critical"), Kind("Fixture Alpha", "dps_high", "warning") };
        var asked = new List<string>();
        var lines = LiveState.Lines(Globals, entries, n => n, unseen, name => { asked.Add(name); return 300; });
        Assert.Single(lines, l => l.StartsWith("d="));
        Assert.Equal(new[] { "Fixture Alpha" }, asked);
    }

    [Theory]
    [InlineData(0.0, null)]
    [InlineData(0.49, null)]
    [InlineData(0.5, "1")]
    [InlineData(1.0, "1")]
    [InlineData(999999.0, "999999")]
    [InlineData(999999.4, "999999")]
    [InlineData(1000000.0, "999999")]          // over the range: held at the top, never a line the plugin would refuse
    [InlineData(1e300, "999999")]
    [InlineData(-5.0, null)]
    [InlineData(double.NaN, null)]
    [InlineData(double.PositiveInfinity, null)]
    public void Lines_DpsLine_RangeEdges(double dps, string? expected)
    {
        var lines = LiveState.Lines(Globals, new[] { Alerting("Fixture Alpha", "critical", "attack") }, n => n,
            new[] { Kind("Fixture Alpha", "attack", "critical") }, _ => dps);
        Assert.Equal(expected == null ? Array.Empty<string>() : new[] { "d=Fixture Alpha|" + expected }, lines.Where(l => l.StartsWith("d=")));
    }

    [Theory]
    [InlineData(0L, null)]
    [InlineData(-1L, null)]
    [InlineData(1L, "1")]
    [InlineData(20000L, "20000")]
    [InlineData(20001L, "20000")]              // held at the top of the range
    [InlineData(long.MaxValue, "20000")]
    public void Lines_JamLine_RangeEdges_NoUnseenAlertNeeded(long ms, string? expected)
    {
        var lines = LiveState.Lines(Globals, new[] { Entry("Fixture Alpha") }, n => n, null, null, _ => ms);
        Assert.Equal(expected == null ? Array.Empty<string>() : new[] { "j=Fixture Alpha|" + expected }, lines.Where(l => l.StartsWith("j=")));
    }

    [Fact]
    public void Lines_DpsAndJamLinesComeLast_DpsBeforeJam_EachInCharacterOrder_OnlyForSentCharacters()
    {
        var entries = new[]
        {
            Alerting("Fixture Alpha", "critical", "warp_scramble", active: true),
            Alerting("Fixture Bravo", "critical", "attack"),
            Alerting("Fixture|Bad", "critical", "attack"),           // its c= line is refused: no d= and no j= either
            Alerting("Fixture Charlie", "critical", "attack"),
        };
        var unseen = new[]
        {
            Kind("Fixture Alpha", "warp_scramble", "critical"), Kind("Fixture Bravo", "attack", "critical"),
            Kind("Fixture|Bad", "attack", "critical"), Kind("Fixture Charlie", "attack", "critical"),
            Kind("Fixture Nobody", "attack", "critical"),            // no c= line at all
        };
        var dps = DpsOf(("Fixture Bravo", 100), ("Fixture|Bad", 100), ("Fixture Charlie", 200), ("Fixture Nobody", 300));
        var jam = JamOf(("Fixture Charlie", 5000), ("Fixture Alpha", 20000), ("Fixture|Bad", 1000), ("Fixture Nobody", 1000));
        var lines = LiveState.Lines(WithEvent, entries, n => n, unseen, dps, jam);

        var tail = lines.SkipWhile(l => !l.StartsWith("d=")).ToList();
        Assert.Equal(new[] { "d=Fixture Bravo|100", "d=Fixture Charlie|200", "j=Fixture Alpha|20000", "j=Fixture Charlie|5000" }, tail);
        // every line before the first d= is what the reply was without them
        Assert.Equal(LiveState.Lines(WithEvent, entries, n => n, unseen), lines.TakeWhile(l => !l.StartsWith("d=")));
        Assert.DoesNotContain(lines.Where(l => !l.StartsWith("c=")), l => l.Contains("Nobody") || l.Contains("Bad"));
    }

    [Fact]
    public void Lines_WithoutDpsAndJamSources_IsTodaysOutputByteForByte()
    {
        var entries = new[] { Alerting("Fixture Alpha", "critical", "attack"), Alerting("Fixture Bravo", "none", null) };
        var unseen = new[] { Kind("Fixture Alpha", "attack", "critical") };
        var plain = LiveState.Lines(WithEvent, entries, n => n, unseen, null, null);
        Assert.Equal("u=Fixture Alpha|attack|critical", plain[^1]);                           // the reply ends with the u= line
        Assert.DoesNotContain(plain, l => l.StartsWith("d=") || l.StartsWith("j="));          // and has no d=/j= line
        Assert.Equal(LiveState.Lines(WithEvent, entries, n => n), LiveState.Lines(WithEvent, entries, n => n, null, _ => 500, null));   // DPS needs an unseen kind
        Assert.DoesNotContain(LiveState.Lines(WithEvent, entries, n => n, unseen, _ => 0, _ => 0), l => l.StartsWith("d=") || l.StartsWith("j="));
    }

    [Theory]
    [InlineData("d=Fixture Alpha|1", true)]
    [InlineData("d=Fixture Alpha|850", true)]
    [InlineData("d=Fixture Alpha|999999", true)]
    [InlineData("d=Fixture Alpha|0", false)]
    [InlineData("d=Fixture Alpha|1000000", false)]
    [InlineData("d=Fixture Alpha|0850", false)]             // no leading zero
    [InlineData("d=Fixture Alpha|00", false)]
    [InlineData("d=Fixture Alpha|", false)]
    [InlineData("d=Fixture Alpha|-5", false)]
    [InlineData("d=Fixture Alpha|+5", false)]
    [InlineData("d=Fixture Alpha|8.5", false)]
    [InlineData("d=Fixture Alpha|8 ", false)]
    [InlineData("d=Fixture Alpha|١٢", false)]      // Arabic-Indic digits are no digits here
    [InlineData("d=Fixture Alpha|99999999999999999999", false)]
    [InlineData("d=Fixture Alpha|5|extra", false)]
    [InlineData("d=Fixture Alpha", false)]
    [InlineData("d=|5", false)]
    [InlineData("d=Fixture\u2028Alpha|5", false)]
    [InlineData("d= Fixture Alpha|5", false)]
    [InlineData("j=Fixture Alpha|1", true)]
    [InlineData("j=Fixture Alpha|20000", true)]
    [InlineData("j=Fixture Alpha|20001", false)]
    [InlineData("j=Fixture Alpha|0", false)]
    [InlineData("j=Fixture Alpha|01", false)]
    [InlineData("j=Fixture Alpha|", false)]
    [InlineData("j=Fixture Alpha|1.5", false)]
    [InlineData("j=Fixture Alpha|-1", false)]
    [InlineData("j=Fixture Alpha|1|2", false)]
    [InlineData("j=Fixture Alpha", false)]
    [InlineData("j=Fixture|Alpha|5", false)]
    public void IsLine_DpsAndJamLines_AreStrict(string line, bool expected) => Assert.Equal(expected, LiveState.IsLine(line));

    /// <summary>The longest name (64 characters, three bytes each) leaves room for a one-digit d= number but not for 999999: that line
    /// is over the line cap and is refused. A j= line of the same name still fits at its top value. (Lines never makes such a line: the
    /// c= line of a name that long is over the cap first, and a d= line is only made for a character whose c= line passes.)</summary>
    [Fact]
    public void IsLine_DpsAndJamLines_RefuseALineOverTheLineCap()
    {
        var wide = new string('中', RemoteCommand.MaxArgumentLength);
        Assert.True(Encoding.UTF8.GetByteCount("d=" + wide + "|999999") > LiveState.MaxLineBytes);
        Assert.False(LiveState.IsLine("d=" + wide + "|999999"));
        Assert.True(LiveState.IsLine("d=" + wide + "|5"));
        Assert.True(LiveState.IsLine("j=" + wide + "|20000"));
    }

    /// <summary>The cap: j= lines stand last, so they are cut first, then d=, then u=, then the older lines. A reply that is cut is a
    /// prefix of the full one (whole lines, in order), so these hold at every size.</summary>
    [Fact]
    public void Frame_AtTheCap_DropsJamBeforeDps_DpsBeforeUnseen_AndNeverCutsALine()
    {
        bool sawJamCut = false, sawDpsCut = false;
        for (int count = 5; count <= 60; count++)
        {
            var entries = Enumerable.Range(0, count).Select(i => Alerting("Fixture " + i.ToString("D2"), "critical", "attack")).ToArray();
            var unseen = entries.Select(e => Kind(e.Name, "attack", "critical")).ToArray();
            var all = LiveState.Lines(Globals, entries, n => n, unseen, _ => 400, _ => 12000);
            Assert.Equal(count, all.Count(l => l.StartsWith("d=")));
            Assert.Equal(count, all.Count(l => l.StartsWith("j=")));
            var frame = QueryPayload.Frame(all, LiveState.IsLine);
            int length = (frame[0] << 8) | frame[1];
            Assert.True(length <= QueryPayload.MaxBytes);
            var read = QueryPayload.Parse(frame.AsSpan(2))!;
            Assert.Equal(all.Take(read.Count), read);                                           // whole lines, in order
            int j = read.Count(l => l.StartsWith("j=")), d = read.Count(l => l.StartsWith("d=")), u = read.Count(l => l.StartsWith("u="));
            if (j > 0) Assert.Equal(count, d);                                                   // a j= stands only when every d= does
            if (d > 0) Assert.Equal(count, u);                                                   // a d= stands only when every u= does
            if (u > 0) Assert.Equal(count, read.Count(l => l.StartsWith("c=")));
            if (j < count && d > 0) sawJamCut = true;
            if (d < count && u == count) sawDpsCut = true;
        }
        Assert.True(sawJamCut, "some size cuts the j= lines and keeps a d=");
        Assert.True(sawDpsCut, "some size cuts the d= lines and keeps every u=");
    }

    [Fact]
    public void Frame_TwoHundredCharactersJammedAndUnderAttack_StaysUnderTheCap_WithNoDpsOrJamLine()
    {
        var (entries, unseen) = Crowd(200);
        var all = LiveState.Lines(WithEvent, entries, n => n, unseen, _ => 900, _ => 15000);
        Assert.Equal(200, all.Count(l => l.StartsWith("d=")));
        Assert.Equal(200, all.Count(l => l.StartsWith("j=")));
        var frame = QueryPayload.Frame(all, LiveState.IsLine);
        int length = (frame[0] << 8) | frame[1];
        Assert.Equal(frame.Length - 2, length);
        Assert.True(length <= QueryPayload.MaxBytes);
        var read = QueryPayload.Parse(frame.AsSpan(2))!;
        Assert.Equal(all.Take(read.Count), read);
        Assert.True(length + Encoding.UTF8.GetByteCount(all[read.Count]) + 1 > QueryPayload.MaxBytes);   // no room for the next whole line
        Assert.DoesNotContain(read, l => l.StartsWith("j=") || l.StartsWith("d="));                     // the older lines take the whole reply
        Assert.True(read.Count(l => l.StartsWith("c=")) is > 0 and < 200);
    }

    /// <summary>The d= number comes from the stat tracker, which every incoming damage line feeds whether the stats overlay is shown or
    /// not (the handler has no condition), and the j= number from the log reader's jam clock. Read from the source, as the wiring is in
    /// App, which a test does not start.</summary>
    [Fact]
    public void App_FeedsTheStatTrackerFromEveryIncomingHit_AndHandsDpsAndJamToTheReply()
    {
        var app = SourceText.Code("App.xaml.cs");
        Assert.Matches(@"_logMonitor\.DamageReceived \+= \(dmg\) =>\s*\{\s*_statTracker\.RecordDamage\(dmg\.CharacterName, dmg\.Amount, true", app);
        Assert.Contains("tracker.GetIncomingDps", app);
        Assert.Contains("monitor.JamRemainingMs", app);
    }
}
