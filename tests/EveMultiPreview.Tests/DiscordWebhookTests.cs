using System.Linq;
using System.Security.Cryptography;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #2: a Discord webhook link is a secret. What is taken as one, what it is sent to, how it is shown,
/// and how it is kept.</summary>
public class DiscordWebhookTests
{
    public const string Id = "112233445566778899";
    public static readonly string Token = "FixtureToken_" + new string('a', 50);
    public static readonly string Link = "https://discord.com/api/webhooks/" + Id + "/" + Token;

    [Theory]
    [InlineData("https://discord.com/api/webhooks/{id}/{token}")]
    [InlineData("  https://discord.com/api/webhooks/{id}/{token}/  ")]
    [InlineData("https://DISCORD.com/api/webhooks/{id}/{token}")]
    [InlineData("https://discordapp.com/api/webhooks/{id}/{token}")]
    [InlineData("https://ptb.discord.com/api/webhooks/{id}/{token}")]
    [InlineData("https://canary.discord.com/api/v10/webhooks/{id}/{token}")]
    public void DiscordsWebhook_IsTaken_AndWrittenOneWay(string pasted)
    {
        Assert.True(DiscordWebhook.TryParse(pasted.Replace("{id}", Id).Replace("{token}", Token), out var webhook));
        Assert.Equal(Link, webhook.AbsoluteUri);
        Assert.True(DiscordWebhook.IsSendable(webhook));
    }

    [Theory]
    [InlineData("http://discord.com/api/webhooks/{id}/{token}")]
    [InlineData("https://discord.com.evil.example/api/webhooks/{id}/{token}")]
    [InlineData("https://evil.example/discord.com/api/webhooks/{id}/{token}")]
    [InlineData("https://discord.com@evil.example/api/webhooks/{id}/{token}")]
    [InlineData("https://user:pass@discord.com/api/webhooks/{id}/{token}")]
    [InlineData("https://discord.com:8443/api/webhooks/{id}/{token}")]
    [InlineData("https://discord.com/api/webhooks/{id}/{token}?wait=true")]
    [InlineData("https://discord.com/api/webhooks/{id}/{token}#x")]
    [InlineData("https://discord.com/api/webhooks/{id}")]
    [InlineData("https://discord.com/api/webhooks/abc/{token}")]
    [InlineData("https://discord.com/api/webhooks/{id}/{token}/slack")]
    [InlineData("https://discord.com/api/webhooks/{id}/../../users/@me")]
    [InlineData("https://discord.gg/abcdef")]
    [InlineData("https://xn--dscord-wta.com/api/webhooks/{id}/{token}")]
    [InlineData("https://dіscord.com/api/webhooks/{id}/{token}")]
    [InlineData("file:///C:/webhooks/{id}/{token}")]
    [InlineData("discord.com/api/webhooks/{id}/{token}")]
    [InlineData("")]
    [InlineData("   ")]
    public void NotDiscordsWebhook_IsRefused(string pasted)
    {
        Assert.False(DiscordWebhook.TryParse(pasted.Replace("{id}", Id).Replace("{token}", Token), out _));
    }

    /// <summary>Final review: the contract is ASCII digits and an exact end, not .NET's any-Unicode-digit and "or before a
    /// final newline". Every variant is built from the made-up <see cref="Link"/>.</summary>
    [Fact]
    public void LookAlikes_OfTheLink_AreRefused()
    {
        string Digits(string s, int zero) => new(s.Select(c => char.IsDigit(c) ? (char)(zero + (c - '0')) : c).ToArray());
        var variants = new[]
        {
            "https://discord.com/api/webhooks/" + Digits(Id, 0xFF10) + "/" + Token,         // fullwidth digits
            "https://discord.com/api/webhooks/" + Digits(Id, 0x0660) + "/" + Token,         // Arabic-Indic digits
            Link + "%0A",                                                                    // a newline kept in the path
            Link.Replace("discord.com/", "discord.com./"),                                   // trailing-dot host
            Link.Replace("discord.com", "203.0.113.7"),                                      // IP literal host
            Link.Replace(Token, Token.Substring(0, 20) + "%2F" + Token.Substring(20)),       // encoded slash in the token
        };
        foreach (var v in variants) Assert.False(DiscordWebhook.TryParse(v, out _), "taken: variant " + System.Array.IndexOf(variants, v));
        Assert.False(DiscordWebhook.IsSendable(new System.Uri(variants[0])));
        Assert.False(DiscordWebhook.IsSendable(new System.Uri(variants[2])));
        Assert.False(DiscordWebhook.IsSendable(new System.Uri(Link + "\n")) && Link.EndsWith("\n"));
    }

    [Fact]
    public void NothingTooLong_OrNull_IsTaken()
    {
        Assert.False(DiscordWebhook.TryParse(null, out _));
        Assert.False(DiscordWebhook.TryParse(Link + new string(' ', 600) + "x", out _));
        Assert.False(DiscordWebhook.IsSendable(null));
        Assert.False(DiscordWebhook.IsSendable(new System.Uri("https://discordapp.com/api/webhooks/" + Id + "/" + Token)));   // sent only to discord.com
    }

    [Fact]
    public void TheLink_IsShownWithoutItsToken_AndWithoutItsId()
    {
        DiscordWebhook.TryParse(Link, out var webhook);
        var shown = DiscordWebhook.Masked(webhook);
        Assert.Contains("discord.com", shown);
        Assert.EndsWith("8899", shown);
        Assert.DoesNotContain(Token, shown);
        Assert.DoesNotContain(Id, shown);
    }

    // ── kept encrypted ───────────────────────────────────────────────────────

    private static byte[] Flip(byte[] data) => data.Select(b => (byte)(b ^ 0x5A)).ToArray();

    [Fact]
    public void ALinkIsKept_Encrypted_AndReadBack()
    {
        DiscordWebhook.TryParse(Link, out var webhook);
        var stored = WebhookSecret.Protect(webhook, Flip);
        Assert.StartsWith(WebhookSecret.Prefix, stored);
        Assert.DoesNotContain(Token, stored);
        Assert.DoesNotContain(Id, stored);
        Assert.DoesNotContain('\n', stored);
        Assert.Equal(Link, WebhookSecret.Unprotect(stored, Flip)!.AbsoluteUri);
    }

    [Fact]
    public void WhatCanNotBeRead_IsNoLink()
    {
        DiscordWebhook.TryParse(Link, out var webhook);
        var stored = WebhookSecret.Protect(webhook, Flip);
        Assert.Null(WebhookSecret.Unprotect(null, Flip));
        Assert.Null(WebhookSecret.Unprotect("", Flip));
        Assert.Null(WebhookSecret.Unprotect(Link, Flip));                                                   // a link typed in plain
        Assert.Null(WebhookSecret.Unprotect(WebhookSecret.Prefix + "not base64!", Flip));
        Assert.Null(WebhookSecret.Unprotect(stored, _ => throw new CryptographicException()));             // another user or PC
        Assert.Null(WebhookSecret.Unprotect(WebhookSecret.Prefix + System.Convert.ToBase64String(Flip(System.Text.Encoding.UTF8.GetBytes("https://evil.example/"))), Flip));
    }

    /// <summary>The one test of the real DPAPI: for the current Windows user, in memory. Nothing is written and no
    /// network is asked.</summary>
    [Fact]
    public void TheRealEncryption_RoundTrips_ForThisWindowsUser()
    {
        DiscordWebhook.TryParse(Link, out var webhook);
        var stored = WebhookSecret.Protect(webhook);
        Assert.DoesNotContain(Token, stored);
        Assert.Equal(Link, WebhookSecret.Unprotect(stored)!.AbsoluteUri);
    }
}
