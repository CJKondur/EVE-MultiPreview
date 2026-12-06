using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EveMultiPreview.Models;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #2: the text of a message, and the one request that carries it. Every handler here is a fake: no
/// test reaches the network.</summary>
public class DiscordSenderTests
{
    private static readonly DateTime T0 = new(2026, 10, 20, 12, 0, 0, DateTimeKind.Utc);

    /// <summary>Answers each request with what the test says, and keeps what it was asked.</summary>
    private sealed class FakeHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _answer;
        public List<(HttpMethod Method, Uri? Uri, string Body, string? Type)> Asked { get; } = new();
        public FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> answer) => _answer = answer;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            var body = request.Content == null ? "" : await request.Content.ReadAsStringAsync(cancel);
            Asked.Add((request.Method, request.RequestUri, body, request.Content?.Headers.ContentType?.MediaType));
            return _answer(request);
        }
    }

    private static Uri Webhook
    {
        get { DiscordWebhook.TryParse(DiscordWebhookTests.Link, out var w); return w; }
    }

    private static PushResult Send(HttpStatusCode status, Action<HttpResponseMessage>? more = null)
    {
        var handler = new FakeHandler(_ => { var r = new HttpResponseMessage(status); more?.Invoke(r); return r; });
        using var sender = new DiscordSender(handler);
        return sender.SendAsync(Webhook, "x", CancellationToken.None).GetAwaiter().GetResult();
    }

    [Fact]
    public async Task ItPostsJson_ToTheWebhook_WithNoMentionsAllowed()
    {
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.NoContent));
        using var sender = new DiscordSender(handler);
        var result = await sender.SendAsync(Webhook, "**Fixture Alpha** Under attack", CancellationToken.None);
        Assert.Equal(PushOutcome.Sent, result.Outcome);
        var (method, uri, body, type) = Assert.Single(handler.Asked);
        Assert.Equal((HttpMethod.Post, DiscordWebhookTests.Link, "application/json"), (method, uri!.AbsoluteUri, type));
        using var json = JsonDocument.Parse(body);
        Assert.Equal("**Fixture Alpha** Under attack", json.RootElement.GetProperty("content").GetString());
        Assert.Equal(DiscordSender.UserName, json.RootElement.GetProperty("username").GetString());
        Assert.Equal(0, json.RootElement.GetProperty("allowed_mentions").GetProperty("parse").GetArrayLength());
        Assert.Equal(4, json.RootElement.GetProperty("flags").GetInt32());     // SUPPRESS_EMBEDS: a name holding a link shows no embed
    }

    private static JsonElement AllowedMentions(FakeHandler handler) =>
        JsonDocument.Parse(Assert.Single(handler.Asked).Body).RootElement.GetProperty("allowed_mentions").Clone();

    [Fact]
    public async Task Sender_SendsEmptyAllowedMentions_ByDefault_AndOnTheTestMessage()
    {
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.NoContent));
        using var sender = new DiscordSender(handler);
        await sender.SendAsync(Webhook, "@everyone <@123>", CancellationToken.None);          // no mention asked: parse is the empty array
        var parse = AllowedMentions(handler).GetProperty("parse");
        Assert.Equal(JsonValueKind.Array, parse.ValueKind);
        Assert.Equal(0, parse.GetArrayLength());

        // The card's test message, even with @everyone chosen in the settings, goes out the same way.
        var testHandler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.NoContent));
        using var testSender = new DiscordSender(testHandler);
        var way = new PushWay(testSender, _ => Webhook, (_, _) => false, () => null, key => key, (_, english) => english);
        var result = await way.TestAsync(new AppSettings { PushAlerts = true, PushDiscordWebhook = "x", PushMention = 2 });
        Assert.Equal(PushOutcome.Sent, result.Outcome);
        var (_, _, body, _) = Assert.Single(testHandler.Asked);
        using var json = JsonDocument.Parse(body);
        Assert.Equal(0, json.RootElement.GetProperty("allowed_mentions").GetProperty("parse").GetArrayLength());
        Assert.DoesNotContain("@", json.RootElement.GetProperty("content").GetString());
        way.Stop();
    }

    [Fact]
    public async Task Sender_AllowsEveryone_OnlyForHereAndEveryone()
    {
        foreach (var (mention, expected) in new[]
                 {
                     (PushMention.None, Array.Empty<string>()),
                     (PushMention.Here, new[] { "everyone" }),
                     (PushMention.Everyone, new[] { "everyone" }),
                 })
        {
            var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.NoContent));
            using var sender = new DiscordSender(handler);
            await sender.SendAsync(Webhook, "x", CancellationToken.None, mention);
            var allowed = AllowedMentions(handler);
            Assert.Equal(expected, allowed.GetProperty("parse").EnumerateArray().Select(e => e.GetString()).ToArray());
            // Nothing else ever lets a user or a role be pinged.
            Assert.Equal(new[] { "parse" }, allowed.EnumerateObject().Select(p => p.Name).ToArray());
        }
        // A value outside the enum is no mention.
        var odd = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.NoContent));
        using var oddSender = new DiscordSender(odd);
        await oddSender.SendAsync(Webhook, "x", CancellationToken.None, (PushMention)7);
        Assert.Equal(0, AllowedMentions(odd).GetProperty("parse").GetArrayLength());
    }

    [Fact]
    public async Task AnyOtherException_IsOutOfReach_NotThrown()
    {
        var handler = new FakeHandler(_ => throw new InvalidOperationException("odd " + DiscordWebhookTests.Link));
        using var sender = new DiscordSender(handler);
        var result = await sender.SendAsync(Webhook, "x", CancellationToken.None);
        Assert.Equal(new PushResult(PushOutcome.Unreachable), result);
        Assert.DoesNotContain(DiscordWebhookTests.Token, result.ToString());
    }

    [Fact]
    public async Task ALinkThatIsNotDiscords_IsNeverAsked()
    {
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.NoContent));
        using var sender = new DiscordSender(handler);
        foreach (var link in new[] { "https://evil.example/api/webhooks/1/2", "http://discord.com/api/webhooks/" + DiscordWebhookTests.Id + "/" + DiscordWebhookTests.Token,
                     "https://discordapp.com/api/webhooks/" + DiscordWebhookTests.Id + "/" + DiscordWebhookTests.Token })
            Assert.Equal(PushOutcome.Refused, (await sender.SendAsync(new Uri(link), "x", CancellationToken.None)).Outcome);
        Assert.Empty(handler.Asked);
    }

    [Theory]
    [InlineData(200, PushOutcome.Sent)]
    [InlineData(204, PushOutcome.Sent)]
    [InlineData(400, PushOutcome.Refused)]
    [InlineData(413, PushOutcome.Refused)]
    [InlineData(401, PushOutcome.Gone)]
    [InlineData(403, PushOutcome.Gone)]
    [InlineData(404, PushOutcome.Gone)]
    [InlineData(500, PushOutcome.Unreachable)]
    [InlineData(503, PushOutcome.Unreachable)]
    [InlineData(301, PushOutcome.Refused)]
    public void TheAnswer_IsOneOfFive(int status, PushOutcome outcome)
    {
        var result = Send((HttpStatusCode)status);
        Assert.Equal((outcome, status), (result.Outcome, result.Status));
    }

    [Fact]
    public void SlowDown_SaysForHowLong()
    {
        Assert.Equal(TimeSpan.FromSeconds(3), Send(HttpStatusCode.TooManyRequests, r => r.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(3))).RetryAfter);
        Assert.Equal(TimeSpan.FromSeconds(5), Send(HttpStatusCode.TooManyRequests).RetryAfter);
        Assert.Equal(PushOutcome.RateLimited, Send(HttpStatusCode.TooManyRequests).Outcome);
    }

    [Fact]
    public async Task NoNetwork_OrNoAnswerInTime_IsOutOfReach_AndNothingOfTheErrorIsKept()
    {
        foreach (var thrown in new Exception[]
                 {
                     new HttpRequestException("could not reach " + DiscordWebhookTests.Link),
                     new TaskCanceledException("timeout", new TimeoutException()),
                     new IOException("reset"),
                 })
        {
            var handler = new FakeHandler(_ => throw thrown);
            using var sender = new DiscordSender(handler);
            var result = await sender.SendAsync(Webhook, "x", CancellationToken.None);
            Assert.Equal(new PushResult(PushOutcome.Unreachable), result);
            Assert.DoesNotContain(DiscordWebhookTests.Token, result.ToString());
        }
    }

    [Fact]
    public void TheRealHandler_FollowsNoRedirect_AndKeepsNoCookie()
    {
        using var real = DiscordSender.RealHandler();
        Assert.False(real.AllowAutoRedirect);
        Assert.False(real.UseCookies);
        Assert.True(real.ConnectTimeout <= DiscordSender.Timeout);
    }

    /// <summary>A lint, not a proof: it reads the test sources line by line and fails on a line that makes a
    /// <c>DiscordSender</c> from <c>RealHandler</c> or with no handler. It cannot see a construction split over two
    /// lines, a real handler kept in a variable and passed on a later line, or one made by reflection or a helper in
    /// another project; and it leaves out its own lines by a text check on them. The real guard is the rule in the
    /// plan: every sender a test makes is handed a fake handler.</summary>
    [Fact]
    public void NoTest_MakesASenderThatCouldReachTheNetwork()
    {
        var made = Directory.GetFiles(RepoPaths.File("tests", "EveMultiPreview.Tests"), "*.cs", SearchOption.AllDirectories)
            .SelectMany(file => File.ReadAllLines(file).Select(line => (file, line)))
            .Where(x => x.line.Contains("new DiscordSender(") && (x.line.Contains("RealHandler") || x.line.Contains("new DiscordSender()")))
            .Where(x => !x.line.TrimStart().StartsWith("//") && !x.line.Contains("x.line.Contains"))
            .ToList();
        Assert.Empty(made);
    }

    // ── the text ─────────────────────────────────────────────────────────────

    private static string Name(string key) => key == "attack" ? "Under attack" : key;
    private static string Str(string key, string english) => english;

    [Fact]
    public void ALine_NamesTheCharacterAndTheEvent_WithTheSeverityMark_AndTheCount()
    {
        var line = PushMessage.Line(new PushLine("Fixture Alpha", "attack", "critical", T0, 3), Name);
        Assert.StartsWith(char.ConvertFromUtf32(0x1F534), line);
        Assert.Contains("**Fixture Alpha**", line);
        Assert.Contains("Under attack", line);
        Assert.EndsWith(" " + (char)0xD7 + "3", line);
        Assert.DoesNotContain((char)0xD7, PushMessage.Line(new PushLine("Fixture Alpha", "attack", "warning", T0, 1), Name));
    }

    [Fact]
    public void MarkupAndMentions_InAName_AreText()
    {
        foreach (var name in new[] { "@everyone", "@here", "**bold**", "[a](http://evil.example)", "`code`", "<@123456>", "a_b~c|d>e", "line\nbreak" })
        {
            var escaped = PushMessage.Escape(name);
            foreach (char c in "*_~`|>[]()<@:")
                for (int i = escaped.IndexOf(c); i >= 0; i = escaped.IndexOf(c, i + 1))
                    Assert.True(i > 0 && escaped[i - 1] == '\\', name + ": '" + c + "' is not escaped in " + escaped);
            Assert.DoesNotContain('\n', escaped);
        }
    }

    [Fact]
    public void AMessage_StaysUnderDiscordsLimit_AndSaysHowManyMore()
    {
        var lines = Enumerable.Range(0, 40).Select(i => new PushLine("Fixture " + new string('x', 150) + i, "attack", "critical", T0, 1)).ToList();
        var text = PushMessage.Build(new PushBatch(lines), Name, Str);
        Assert.True(text.Length <= PushMessage.MaxChars);
        Assert.Contains("more", text);
    }

    // ── the mention (IDEAS #2, batch 30) ───────────────────────────────────────

    private const string Zwsp = "\u200B";

    /// <summary>The '@' that is neither escaped with a backslash nor followed by a zero-width space: the ones a Discord
    /// client could read as the start of a mention.</summary>
    private static int BareAts(string text) => System.Text.RegularExpressions.Regex.Matches(text, @"(?<!\\)@(?!" + Zwsp + ")").Count;

    /// <summary>Every '@' with no zero-width space after it, escaped or not.</summary>
    private static int AtsWithoutZwsp(string text) => System.Text.RegularExpressions.Regex.Matches(text, "@(?!" + Zwsp + ")").Count;

    [Fact]
    public void WithMention_PrefixesOnce_AndNeutralisesTheBody()
    {
        var names = new[] { "@everyone", "@here", "<@123>", "<@&456>", "<@!123>" };
        var lines = names.Select(n => new PushLine(n, "attack", "critical", T0, 1)).ToList();
        var body = PushMessage.Build(new PushBatch(lines), Name, Str);
        Assert.Equal(body, PushMessage.WithMention(body, PushMention.None));                 // none: the body as it is
        Assert.Equal(0, BareAts(PushMessage.WithMention(body, PushMention.None)));

        foreach (var (mention, token) in new[] { (PushMention.Here, "@here"), (PushMention.Everyone, "@everyone") })
        {
            var text = PushMessage.WithMention(body, mention);
            Assert.StartsWith(token + " ", text);
            Assert.Equal(1, BareAts(text));                                                  // the prefix, and nothing else
            Assert.Equal(0, BareAts(text.Substring(token.Length)));
            Assert.Equal(0, AtsWithoutZwsp(text.Substring(token.Length)));                    // each '@' of the body, escaped or not, has its space
            // The body is still there, only with a zero-width space after each '@'.
            Assert.Equal(body, text.Substring(token.Length + 1).Replace(Zwsp, ""));
        }

        // Bare text the escape never saw (a defence on top of it) is neutralised too.
        var raw = PushMessage.WithMention("@everyone @here <@1> x@y", PushMention.Here);
        Assert.Equal(1, BareAts(raw));
        Assert.StartsWith("@here ", raw);
        Assert.Equal(1, raw.Split("@here ").Length - 1);
    }

    [Fact]
    public void WithMention_KeepsTheMessageUnderDiscordsLimit_EvenForAllAtSigns()
    {
        var lines = Enumerable.Range(0, 40).Select(i => new PushLine(new string('@', 120), "attack", "critical", T0, 1)).ToList();
        var body = PushMessage.Build(new PushBatch(lines), Name, Str);
        var text = PushMessage.WithMention(body, PushMention.Everyone);
        Assert.True(text.Length <= 2000, text.Length.ToString());
        Assert.Equal(1, BareAts(text));
        Assert.False(text.EndsWith('@'));
    }
}
