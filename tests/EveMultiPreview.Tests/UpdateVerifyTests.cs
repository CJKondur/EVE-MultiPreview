using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using EveMultiPreview.Services;
using EveMultiPreview.Views;
using Button = System.Windows.Controls.Button;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #53: a downloaded update is compared with the SHA-256 GitHub publishes for it before anything
/// installs it. No test here talks to the network: every request goes to a handler in this file, and every download
/// lands in a temp folder of the test's own.</summary>
public class UpdateVerifyTests : IDisposable
{
    private const string Api = "https://api.github.com/repos/CJKondur/EVE-MultiPreview/releases";
    private const string Downloads = "https://github.com/CJKondur/EVE-MultiPreview/releases/download/";
    private static readonly byte[] Exe = Encoding.ASCII.GetBytes("MZ: the bytes of a release exe, for a test");
    private static readonly string ExeSha = Convert.ToHexString(SHA256.HashData(Exe)).ToLowerInvariant();
    private static readonly string OtherSha = new('0', 64);

    private readonly TempDir _dir = new();
    private readonly TestUpdateDialog _dialogs = new();      // every dialog here installs into a recorder, never for real
    public void Dispose() => _dir.Dispose();

    /// <summary>Stands in for GitHub: answers the URLs it was given, 404 for the rest, and remembers what was asked.</summary>
    private sealed class FakeGitHub : HttpMessageHandler
    {
        public Dictionary<string, byte[]> Answers { get; } = new();
        public List<HttpRequestMessage> Asked { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Asked.Add(request);
            var found = Answers.TryGetValue(request.RequestUri!.ToString(), out var body);
            return Task.FromResult(new HttpResponseMessage(found ? HttpStatusCode.OK : HttpStatusCode.NotFound)
            {
                Content = new ByteArrayContent(body ?? Array.Empty<byte>()),
            });
        }
    }

    /// <summary>One release as GitHub's API gives it: the pdb first, so reading "the first digest" would be wrong.</summary>
    private static string Release(string tag, string? exeDigest, bool pre = false, bool draft = false, string? exeUrl = null, string? body = null) =>
        "{" + $"\"tag_name\":\"{tag}\",\"html_url\":\"https://github.com/CJKondur/EVE-MultiPreview/releases/tag/{tag}\","
        + $"\"draft\":{(draft ? "true" : "false")},\"prerelease\":{(pre ? "true" : "false")},"
        + (body == null ? "\"body\":\"### Fixes\\r\\n- **A \\\"quoted\\\" fix:** done \\u2713\"," : $"\"body\":\"{body}\",")
        + "\"assets\":["
        + $"{{\"name\":\"EVE.MultiPreview.pdb\",\"browser_download_url\":\"{Downloads}{tag}/EVE.MultiPreview.pdb\",\"digest\":\"sha256:{OtherSha}\"}},"
        + $"{{\"name\":\"EVE.MultiPreview.exe\",\"browser_download_url\":\"{exeUrl ?? Downloads + tag + "/EVE.MultiPreview.exe"}\""
        + (exeDigest == null ? "" : $",\"digest\":\"{exeDigest}\"") + "}]}";

    private UpdateService Service(FakeGitHub github) => new(github) { DownloadFolder = _dir.File("download") };

    private static T Find<T>(Window w, string name) where T : class => (T)w.FindName(name);

    [Theory]
    [InlineData("sha256:B30E879A6AB1C7DA72BFA694B4D4CF1CA88779CAB8D0B1B85FA5BC79B78B916B", "b30e879a6ab1c7da72bfa694b4d4cf1ca88779cab8d0b1b85fa5bc79b78b916b")]
    [InlineData("SHA256:b30e879a6ab1c7da72bfa694b4d4cf1ca88779cab8d0b1b85fa5bc79b78b916b", "b30e879a6ab1c7da72bfa694b4d4cf1ca88779cab8d0b1b85fa5bc79b78b916b")]
    [InlineData("sha256:b30e", null)]                                                                       // cut short
    [InlineData("sha256:z30e879a6ab1c7da72bfa694b4d4cf1ca88779cab8d0b1b85fa5bc79b78b916b", null)]         // not hex
    [InlineData("sha512:b30e879a6ab1c7da72bfa694b4d4cf1ca88779cab8d0b1b85fa5bc79b78b916b", null)]         // another kind of checksum
    [InlineData("b30e879a6ab1c7da72bfa694b4d4cf1ca88779cab8d0b1b85fa5bc79b78b916b", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void ADigest_IsOnlyTakenWhenItIsAWholeSha256(string? digest, string? expected) =>
        Assert.Equal(expected, UpdateService.ParseDigest(digest));

    [Fact]
    public void ARelease_GivesTheExesOwnChecksum_NotAnotherFiles()
    {
        var release = UpdateService.LatestIn(Release("v2.4.0", "sha256:" + ExeSha))!;
        Assert.Equal("2.4.0", release.Version);
        Assert.Equal(ExeSha, release.Sha256);                                     // the pdb's is all zeros
        Assert.Equal(Downloads + "v2.4.0/EVE.MultiPreview.exe", release.DownloadUrl);
        Assert.Equal("### Fixes\r\n- **A \"quoted\" fix:** done \u2713", release.Notes);
        Assert.Equal("https://github.com/CJKondur/EVE-MultiPreview/releases/tag/v2.4.0", release.PageUrl);
        Assert.Null(UpdateService.LatestIn(Release("v2.4.0", null))!.Sha256);     // no digest in the answer: nothing to compare with
    }

    [Fact]
    public void TheNewestInstallableRelease_IsTheOneOffered()
    {
        var list = "[" + string.Join(",",
            Release("v2.5.0", "sha256:" + ExeSha, draft: true),                                   // a draft is nobody's update
            Release("v2.4.9", "sha256:" + ExeSha, exeUrl: "https://example.invalid/EVE.MultiPreview.exe"),   // an exe from somewhere else
            Release("nightly", "sha256:" + ExeSha),                                               // no version in the tag
            Release("v2.4.1", "sha256:" + ExeSha, pre: true),
            Release("v2.4.0", "sha256:" + OtherSha)) + "]";
        var newest = UpdateService.LatestIn(list)!;
        Assert.Equal("2.4.1", newest.Version);
        Assert.True(newest.PreRelease);
        Assert.Null(UpdateService.LatestIn("[]"));
        Assert.Null(UpdateService.LatestIn("{\"message\":\"Not Found\"}"));
    }

    [Fact]
    public async Task TheUpdateCheck_AsksForTheList_FallsBackToTheLatest_AndKeepsTheChecksum()
    {
        // P14: the stable check asks for the list first (404 here: GitHub's list failed), then the one latest release.
        var github = new FakeGitHub { Answers = { [Api + "/latest"] = Encoding.UTF8.GetBytes(Release("v99.0.0", "sha256:" + ExeSha)) } };
        var service = Service(github);

        Assert.True(await service.CheckForUpdateAsync());

        Assert.Equal("99.0.0", service.LatestVersion);
        Assert.Equal(ExeSha, service.ExpectedSha256);
        Assert.Equal(Downloads + "v99.0.0/EVE.MultiPreview.exe", service.DownloadUrl);
        Assert.Equal(new[] { Api + "?per_page=30", Api + "/latest" }, github.Asked.Select(a => a.RequestUri!.ToString()));
        foreach (var asked in github.Asked)
        {
            Assert.StartsWith("EVE-MultiPreview/", asked.Headers.UserAgent.ToString());        // all it says about this PC
            Assert.Empty(asked.Headers.Where(h => h.Key != "User-Agent"));
        }
    }

    /// <summary>P14: with several versions behind, the notes are those of every stable version newer than the running
    /// one (newest first); the offer itself (version, download, checksum) is still the newest stable release's.</summary>
    [Fact]
    public async Task TheStableCheck_UsesTheList_AndFallsBackToTheLatest_WhenTheListFails()
    {
        var list = "[" + string.Join(",",
            Release("v99.3.0", "sha256:" + ExeSha, body: "three"),
            Release("v99.5.0", "sha256:" + ExeSha, pre: true, body: "beta"),                     // a pre-release is nobody's stable notes
            Release("v99.4.0", "sha256:" + ExeSha, draft: true, body: "draft"),
            Release("nightly", "sha256:" + ExeSha, body: "no version"),                           // an unparsable tag is skipped
            Release("v99.2.0", null, body: "two"),
            Release("v0.0.1", "sha256:" + ExeSha, body: "ancient")) + "]";
        var github = new FakeGitHub
        {
            Answers = { [Api + "?per_page=30"] = Encoding.UTF8.GetBytes(list),
                        [Api + "/latest"] = Encoding.UTF8.GetBytes(Release("v99.3.0", "sha256:" + ExeSha, body: "only the latest")) },
        };
        var service = Service(github);

        Assert.True(await service.CheckForUpdateAsync());

        Assert.Equal("99.3.0", service.LatestVersion);
        Assert.Equal(ExeSha, service.ExpectedSha256);
        Assert.Equal("Version 99.3.0\n\nthree\n\nVersion 99.2.0\n\ntwo", service.ReleaseNotes);
        Assert.Single(github.Asked);                                                              // the list answered: /latest was not asked

        // The list fails (404, or not JSON, or an empty array, or nothing installable): the one latest release, as before.
        foreach (var broken in new byte[]?[] { null, Encoding.UTF8.GetBytes("<html>oops"), Encoding.UTF8.GetBytes("[]"),
                     Encoding.UTF8.GetBytes("{\"message\":\"rate limited\"}") })
        {
            var failing = new FakeGitHub { Answers = { [Api + "/latest"] = Encoding.UTF8.GetBytes(Release("v99.3.0", "sha256:" + ExeSha, body: "only the latest")) } };
            if (broken != null) failing.Answers[Api + "?per_page=30"] = broken;
            var fallback = Service(failing);
            Assert.True(await fallback.CheckForUpdateAsync());
            Assert.Equal("only the latest", fallback.ReleaseNotes);
            Assert.Equal("99.3.0", fallback.LatestVersion);
            Assert.Equal(ExeSha, fallback.ExpectedSha256);
        }
    }

    /// <summary>What makes an update "available" is the newest stable release, as before; the notes don't change it.</summary>
    [Fact]
    public async Task TheStableCheck_OffersTheNewestStableRelease_NoMatterHowTheListIsOrdered()
    {
        var list = "[" + string.Join(",", Release("v99.1.0", "sha256:" + ExeSha), Release("v99.9.0", "sha256:" + OtherSha), Release("v0.0.2", null)) + "]";
        var service = Service(new FakeGitHub { Answers = { [Api + "?per_page=30"] = Encoding.UTF8.GetBytes(list) } });

        Assert.True(await service.CheckForUpdateAsync());
        Assert.Equal("99.9.0", service.LatestVersion);
        Assert.Equal(OtherSha, service.ExpectedSha256);
        Assert.StartsWith("Version 99.9.0\n\n", service.ReleaseNotes);

        var old = Service(new FakeGitHub { Answers = { [Api + "?per_page=30"] = Encoding.UTF8.GetBytes("[" + Release("v0.0.2", null) + "]") } });
        Assert.False(await old.CheckForUpdateAsync());                                            // nothing newer: no update
    }

    [Fact]
    public async Task AnOlderOrMissingRelease_IsNoUpdate()
    {
        var github = new FakeGitHub { Answers = { [Api + "/latest"] = Encoding.UTF8.GetBytes(Release("v0.0.1", "sha256:" + ExeSha)) } };
        Assert.False(await Service(github).CheckForUpdateAsync());
        Assert.False(await Service(new FakeGitHub()).CheckForUpdateAsync());                      // GitHub can't be reached: no update, no throw
    }

    [Fact]
    public async Task TheVersionList_CarriesEachReleasesChecksum()
    {
        var list = "[" + Release("v2.4.0", "sha256:" + ExeSha) + "," + Release("v2.4.1", "sha256:" + OtherSha, pre: true) + "," + Release("v2.3.9", null) + "]";
        var github = new FakeGitHub { Answers = { [Api + "?per_page=100"] = Encoding.UTF8.GetBytes(list) } };

        var stable = await Service(github).ListReleasesAsync(includePreReleases: false);
        var all = await Service(github).ListReleasesAsync(includePreReleases: true);

        Assert.Equal(new[] { "2.4.0", "2.3.9" }, stable.Select(r => r.Version));
        Assert.Equal(new[] { ExeSha, null }, stable.Select(r => r.Sha256));
        Assert.Equal(new[] { "2.4.1", "2.4.0", "2.3.9" }, all.Select(r => r.Version));
    }

    private (UpdateService Service, FakeGitHub GitHub) Aimed(string? sha256, byte[] served)
    {
        const string url = Downloads + "v2.4.0/EVE.MultiPreview.exe";
        var github = new FakeGitHub { Answers = { [url] = served } };
        var service = Service(github);
        service.Select(new UpdateService.ReleaseInfo("2.4.0", url, null, null, false, sha256));
        return (service, github);
    }

    /// <summary>Review Focus: the file GitHub published installs with one click.</summary>
    [Fact]
    public async Task ADownloadThatMatches_IsKept_AndMayBeInstalled()
    {
        var (service, github) = Aimed(ExeSha, Exe);

        var path = await service.DownloadUpdateAsync();

        Assert.Equal(Exe, File.ReadAllBytes(path));
        Assert.StartsWith(_dir.Path, path);                                       // never the real update folder in %TEMP%
        Assert.Equal(UpdateService.DownloadCheck.Verified, service.Verify(path));
        service.RequireVerified(path, allowUnverified: false);                    // doesn't throw
        Assert.Single(github.Asked);
    }

    /// <summary>IDEAS P60: RequireVerified hands back the length of the file it just hashed, which the updater script
    /// compares with the file's length once the old process is gone.</summary>
    [Fact]
    public async Task RequireVerified_ReturnsTheLength()
    {
        var (service, _) = Aimed(ExeSha, Exe);
        var path = await service.DownloadUpdateAsync();

        Assert.Equal((long)Exe.Length, service.RequireVerified(path, allowUnverified: false));
        File.AppendAllText(path, "x");                                            // changed after the download: refused, no length
        Assert.Throws<UpdateIntegrityException>(() => service.RequireVerified(path, allowUnverified: false));

        var (unchecked_, _) = Aimed(null, Exe);                                   // the second click's route returns it too
        var path2 = await unchecked_.DownloadUpdateAsync();
        Assert.Equal((long)Exe.Length, unchecked_.RequireVerified(path2, allowUnverified: true));
    }

    /// <summary>Review Focus: a download that is not GitHub's file is deleted, and nothing can install it.</summary>
    [Theory]
    [InlineData("cut short")]
    [InlineData("another file")]
    public async Task ADownloadThatDoesNotMatch_IsDeletedAndRefused(string how)
    {
        var served = how == "cut short" ? Exe[..10] : Encoding.ASCII.GetBytes("MZ: something else entirely");
        var (service, _) = Aimed(ExeSha, served);

        await Assert.ThrowsAsync<UpdateIntegrityException>(() => service.DownloadUpdateAsync());

        Assert.Empty(Directory.GetFiles(service.DownloadFolder));
    }

    /// <summary>A file changed between the download and the install is refused too, whatever the player clicked.</summary>
    [Fact]
    public async Task AFileChangedAfterTheDownload_IsNotInstalled()
    {
        var (service, _) = Aimed(ExeSha, Exe);
        var path = await service.DownloadUpdateAsync();
        File.AppendAllText(path, "x");

        Assert.Equal(UpdateService.DownloadCheck.Mismatch, service.Verify(path));
        Assert.Throws<UpdateIntegrityException>(() => service.RequireVerified(path, allowUnverified: false));
        Assert.Throws<UpdateIntegrityException>(() => service.RequireVerified(path, allowUnverified: true));
    }

    /// <summary>GitHub's answer without a checksum: the download is kept, and installs only once the player has said so.</summary>
    [Fact]
    public async Task ADownloadThatCantBeChecked_NeedsTheSecondClick()
    {
        var (service, _) = Aimed(null, Exe);

        var path = await service.DownloadUpdateAsync();

        Assert.Equal(UpdateService.DownloadCheck.NoDigest, service.Verify(path));
        Assert.Throws<UpdateIntegrityException>(() => service.RequireVerified(path, allowUnverified: false));
        service.RequireVerified(path, allowUnverified: true);                     // the second click
    }

    /// <summary>A digest GitHub sent but this code can't read is not "no digest": it fails closed, never the second click.</summary>
    [Theory]
    [InlineData("sha256:b30e")]
    [InlineData("sha512:b30e879a6ab1c7da72bfa694b4d4cf1ca88779cab8d0b1b85fa5bc79b78b916b")]
    [InlineData("sha256: b30e879a6ab1c7da72bfa694b4d4cf1ca88779cab8d0b1b85fa5bc79b78b916b")]
    [InlineData("")]
    public async Task AnUnreadableDigest_FailsClosed_NotAsNoDigest(string digest)
    {
        var release = UpdateService.LatestIn(Release("v2.4.0", digest))!;
        Assert.NotNull(release.Sha256);                                           // not null: that would be the warn-and-click path
        var (service, _) = Aimed(release.Sha256, Exe);

        await Assert.ThrowsAsync<UpdateIntegrityException>(() => service.DownloadUpdateAsync());

        Assert.False(Directory.Exists(service.DownloadFolder));                   // refused before anything was fetched
        var there = _dir.File("there.exe");
        File.WriteAllBytes(there, Exe);
        Assert.Equal(UpdateService.DownloadCheck.Mismatch, service.Verify(there));    // and no file ever matches such a digest
    }

    /// <summary>A service aimed at a release with this checksum (null: none published), that has downloaded nothing.</summary>
    private UpdateService With(string? sha256)
    {
        var service = Service(new FakeGitHub());
        service.Select(Info(sha256));
        return service;
    }

    [Fact]
    public void AFileThatCantBeRead_IsAMismatch_AndAnUppercaseOrSpacedDigestIsNotATrick()
    {
        Assert.Equal(UpdateService.DownloadCheck.Mismatch, With(ExeSha).Verify(_dir.File("missing.exe")));
        Assert.Equal(UpdateService.DownloadCheck.Mismatch, With(null).Verify(_dir.File("missing.exe")));   // no checksum and no file: not "can't be checked"
        var path = _dir.File("a.exe");
        File.WriteAllBytes(path, Exe);
        Assert.Equal(UpdateService.DownloadCheck.Verified, With(ExeSha).Verify(path));
        Assert.Equal(UpdateService.DownloadCheck.Verified, With(ExeSha.ToUpperInvariant()).Verify(path));
        Assert.Equal(UpdateService.DownloadCheck.Mismatch, With(" " + ExeSha).Verify(path));
        Assert.Equal(UpdateService.DownloadCheck.Mismatch, With(ExeSha + "\n").Verify(path));
        Assert.Equal(UpdateService.DownloadCheck.Mismatch, With(null).Verify(path));     // no checksum, and nothing was downloaded here
        Assert.DoesNotContain("VerifyFile", (File.ReadAllText(RepoPaths.File("Services", "UpdateService.cs")) + File.ReadAllText(RepoPaths.File("Services", "UpdateService.Windows.cs"))));   // the static look-alike is gone
    }

    /// <summary>Choosing a release forgets the hash of what was downloaded before, also when it is the same release
    /// again: the second click is only ever held to this choice's own download.</summary>
    [Fact]
    public async Task ChoosingARelease_ForgetsTheLastDownloadsHash()
    {
        var (service, _) = Aimed(null, Exe);
        var path = await service.DownloadUpdateAsync();
        Assert.Equal(UpdateService.DownloadCheck.NoDigest, service.Verify(path));

        service.Select(new UpdateService.ReleaseInfo("2.4.0", ExeUrl(), null, null, false));

        Assert.Equal(UpdateService.DownloadCheck.Mismatch, service.Verify(path));
        var text = Assert.Throws<UpdateIntegrityException>(() => service.RequireVerified(path, allowUnverified: true)).Message;
        Assert.Contains("NothingDownloaded", text);
    }

    // ── Fix round 1 ──────────────────────────────────────────────────

    private static string Sha(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private string ExeUrl(string tag = "v2.4.0") => Downloads + tag + "/EVE.MultiPreview.exe";

    /// <summary>Item 1: with no digest published, the second click is held to the hash taken when the download finished.</summary>
    [Theory]
    [InlineData("appended")]
    [InlineData("deleted")]
    [InlineData("swapped for another file of the same length")]
    [InlineData("untouched")]
    public async Task NoDigest_TheSecondClick_HoldsTheFileToWhatWasDownloaded(string what)
    {
        var (service, _) = Aimed(null, Exe);
        var path = await service.DownloadUpdateAsync();
        if (what == "appended") File.AppendAllText(path, "x");
        if (what == "deleted") File.Delete(path);
        if (what.StartsWith("swapped")) File.WriteAllBytes(path, Exe.Select(b => (byte)(b ^ 1)).ToArray());

        if (what == "untouched")
        {
            service.RequireVerified(path, allowUnverified: true);                 // the second click passes
            Assert.Equal(UpdateService.DownloadCheck.NoDigest, service.Verify(path));
            return;
        }
        Assert.Throws<UpdateIntegrityException>(() => service.RequireVerified(path, allowUnverified: true));
        Assert.Equal(UpdateService.DownloadCheck.Mismatch, service.Verify(path));
    }

    [Fact]
    public async Task NoDigest_WithNothingDownloadedHere_NothingInstalls()
    {
        var (service, _) = Aimed(null, Exe);
        var elsewhere = _dir.File("elsewhere.exe");
        File.WriteAllBytes(elsewhere, Exe);
        Assert.Throws<UpdateIntegrityException>(() => service.RequireVerified(elsewhere, allowUnverified: true));

        // The remembered hash is the last download's: a new download replaces it.
        var (service2, github) = Aimed(null, Exe);
        var path = await service2.DownloadUpdateAsync();
        var other = Encoding.ASCII.GetBytes("MZ: the second download");
        github.Answers[ExeUrl()] = other;
        await service2.DownloadUpdateAsync();
        Assert.Equal(other, File.ReadAllBytes(path));
        service2.RequireVerified(path, allowUnverified: true);
        File.WriteAllBytes(path, Exe);                                            // the first download's bytes are no longer this download
        Assert.Throws<UpdateIntegrityException>(() => service2.RequireVerified(path, allowUnverified: true));
    }

    /// <summary>Item 2: a refusal says why, with public values only: no exception message, no path.</summary>
    [Fact]
    public async Task ARefusal_NamesItsCause_AndHoldsNoPath()
    {
        var served = Encoding.ASCII.GetBytes("MZ: something else entirely");
        var (mismatch, _) = Aimed(ExeSha, served);
        var text = (await Assert.ThrowsAsync<UpdateIntegrityException>(() => mismatch.DownloadUpdateAsync())).Message;
        Assert.Contains("Mismatch", text);
        Assert.Contains("version=2.4.0", text);
        Assert.Contains("expected=" + ExeSha, text);
        Assert.Contains("computed=" + Sha(served), text);
        Assert.Contains("length=" + served.Length, text);

        var unreadable = Service(new FakeGitHub());
        unreadable.Select(UpdateService.LatestIn(Release("v2.4.0", "sha256:b30e"))!);
        var text2 = (await Assert.ThrowsAsync<UpdateIntegrityException>(() => unreadable.DownloadUpdateAsync())).Message;
        Assert.Contains("UnreadableDigest", text2);
        Assert.Contains("expected=unreadable", text2);
        Assert.EndsWith("; digest=sha256:b30e", text2);                           // what GitHub sent, so a new format can be seen in a bug report

        var (gone, _) = Aimed(ExeSha, Exe);
        var path = await gone.DownloadUpdateAsync();
        File.Delete(path);
        var text3 = Assert.Throws<UpdateIntegrityException>(() => gone.RequireVerified(path, allowUnverified: false)).Message;
        Assert.Contains("FileUnreadable", text3);
        Assert.Contains("FileNotFoundException", text3);                          // the exception's type, not its message
        Assert.Contains("computed=none", text3);

        var (changed, _) = Aimed(null, Exe);
        var path4 = await changed.DownloadUpdateAsync();
        File.AppendAllText(path4, "x");
        var text4 = Assert.Throws<UpdateIntegrityException>(() => changed.RequireVerified(path4, allowUnverified: true)).Message;
        Assert.Contains("FileChanged", text4);
        Assert.Contains("expected=none published", text4);
        Assert.Contains("downloaded=" + ExeSha, text4);
        Assert.Contains("computed=" + Sha(Exe.Concat(new byte[] { (byte)'x' }).ToArray()), text4);

        foreach (var t in new[] { text, text2, text3, text4 })
        {
            Assert.DoesNotContain(_dir.Path, t);
            Assert.DoesNotContain(Path.GetTempPath(), t);
            Assert.DoesNotContain("EVE.MultiPreview.exe", t);
        }
    }

    /// <summary>The digest GitHub sent that can't be read goes into the log line as it came, but never more than 80
    /// characters of it and never anything but printable ASCII: it is text from outside, written into a file players
    /// attach to bug reports.</summary>
    [Fact]
    public async Task AnUnreadableDigest_IsLoggedAsSent_CutShortAndPrintable()
    {
        async Task<string> Logged(string digestJson)
        {
            var service = Service(new FakeGitHub());
            service.Select(UpdateService.LatestIn(Raw("v2.4.0", Asset("EVE.MultiPreview.exe", ExeUrl(), digestJson)))!);
            return (await Assert.ThrowsAsync<UpdateIntegrityException>(() => service.DownloadUpdateAsync())).Message;
        }

        Assert.EndsWith("; digest=sha512:abc", await Logged("\"sha512:abc\""));
        Assert.EndsWith("; digest=12345", await Logged("12345"));                                 // not a string: its JSON text
        Assert.EndsWith("; digest={\"sha256\":\"abc\"}", await Logged("{\"sha256\":\"abc\"}"));
        Assert.EndsWith("; digest=", await Logged("\"\""));

        // A line break, a bell, a letter outside ASCII and a quote: one "?" each for the first three.
        var odd = "md5:" + (char)0xE9 + "x";
        var text = await Logged("\"" + odd + "\\n\\u0007\\\"y\"");
        Assert.EndsWith("; digest=md5:?x??\"y", text);
        Assert.DoesNotContain("\n", text);

        var cut = await Logged("\"" + new string('a', 200) + "\"");
        Assert.EndsWith("; digest=" + new string('a', 80), cut);
        Assert.DoesNotContain(new string('a', 81), cut);

        // A release whose digest is fine, or absent, logs none.
        var (fine, _) = Aimed(ExeSha, Encoding.ASCII.GetBytes("MZ: something else entirely"));
        Assert.DoesNotContain("digest=", (await Assert.ThrowsAsync<UpdateIntegrityException>(() => fine.DownloadUpdateAsync())).Message);
    }

    /// <summary>Item 3a: the address is judged normalised, on both paths.</summary>
    [Theory]
    [InlineData("https://github.com/CJKondur/EVE-MultiPreview/releases/download/%2E%2E/%2E%2E/%2E%2E/%2E%2E/someone/else/releases/download/TAG/EVE.MultiPreview.exe", false)]
    [InlineData(@"https://github.com/CJKondur/EVE-MultiPreview/releases/download/..\..\..\..\someone\else\releases\download\TAG\EVE.MultiPreview.exe", false)]
    [InlineData("https://github.com./CJKondur/EVE-MultiPreview/releases/download/TAG/EVE.MultiPreview.exe", false)]              // a trailing dot is another host name
    [InlineData("https://github.com.example.invalid/CJKondur/EVE-MultiPreview/releases/download/TAG/EVE.MultiPreview.exe", false)]
    [InlineData("https://www.github.com/CJKondur/EVE-MultiPreview/releases/download/TAG/EVE.MultiPreview.exe", false)]
    [InlineData("https://github.co/CJKondur/EVE-MultiPreview/releases/download/TAG/EVE.MultiPreview.exe", false)]
    [InlineData("https://github.com/someone/else/releases/download/TAG/EVE.MultiPreview.exe?https://github.com/CJKondur/EVE-MultiPreview/releases/download/", false)]
    [InlineData("https://github.com/CJKondur/EVE-MultiPreview/releases/download/TAG/EVE.MultiPreview.exe?x=1", true)]            // a query changes nothing about whose file it is
    [InlineData("https://github.com/CJKondur/EVE-MultiPreview/releases/download/../../../../someone/else/releases/download/TAG/EVE.MultiPreview.exe", false)]
    [InlineData("https://github.com/CJKondur/EVE-MultiPreview/releases/download/%2e%2e/%2e%2e/%2e%2e/%2e%2e/someone/else/releases/download/TAG/EVE.MultiPreview.exe", false)]
    [InlineData("http://github.com/CJKondur/EVE-MultiPreview/releases/download/TAG/EVE.MultiPreview.exe", false)]
    [InlineData("https://example.invalid/CJKondur/EVE-MultiPreview/releases/download/TAG/EVE.MultiPreview.exe", false)]
    [InlineData("https://github.com:8443/CJKondur/EVE-MultiPreview/releases/download/TAG/EVE.MultiPreview.exe", false)]
    [InlineData("https://user@github.com/CJKondur/EVE-MultiPreview/releases/download/TAG/EVE.MultiPreview.exe", false)]
    [InlineData("https://github.com/CJKondur/EVE-MultiPreview/releases/download/TAG/EVE.MultiPreview.exe", true)]
    public async Task AnAssetAddress_IsCheckedNormalised_OnBothPaths(string address, bool installable)
    {
        var url = address.Replace("TAG", "v99.0.0");
        var json = Release("v99.0.0", "sha256:" + ExeSha, exeUrl: url.Replace("\\", "\\\\"));     // a backslash, as JSON writes one

        var listed = new FakeGitHub { Answers = { [Api + "?per_page=100"] = Encoding.UTF8.GetBytes("[" + json + "]") } };
        Assert.Equal(installable ? 1 : 0, (await Service(listed).ListReleasesAsync(includePreReleases: true)).Count);

        var latest = new FakeGitHub { Answers = { [Api + "/latest"] = Encoding.UTF8.GetBytes(json) } };
        var service = Service(latest);
        Assert.Equal(installable, await service.CheckForUpdateAsync());
        if (installable) Assert.Equal(url, service.DownloadUrl);
        Assert.Equal(installable, UpdateService.LatestIn(json) != null);
    }

    /// <summary>Item 3b: GitHub's digest that this code can't read is refused before any file is fetched.</summary>
    [Fact]
    public async Task AnUnreadableDigest_IsRefusedBeforeAnythingIsFetched()
    {
        var github = new FakeGitHub { Answers = { [ExeUrl()] = Exe } };
        var service = Service(github);
        service.Select(UpdateService.LatestIn(Release("v2.4.0", "sha256:b30e"))!);

        await Assert.ThrowsAsync<UpdateIntegrityException>(() => service.DownloadUpdateAsync());

        Assert.Empty(github.Asked);
        Assert.False(Directory.Exists(service.DownloadFolder) && Directory.GetFiles(service.DownloadFolder).Length > 0);
    }

    // ── Item 3h: the shapes of GitHub's answer ──

    private static string Raw(string tag, params string[] assets) =>
        "{" + $"\"tag_name\":\"{tag}\",\"draft\":false,\"prerelease\":false,\"assets\":[" + string.Join(",", assets) + "]}";

    private static string Asset(string name, string url, string? digestJson = null) =>
        "{" + $"\"name\":\"{name}\",\"browser_download_url\":\"{url}\"" + (digestJson == null ? "" : ",\"digest\":" + digestJson) + "}";

    [Fact]
    public void ADigestThatIsNullIsNoDigest_ButOneThatIsNotAStringIsRefused()
    {
        string Of(string? digestJson) => UpdateService.LatestIn(Raw("v2.4.0", Asset("EVE.MultiPreview.exe", ExeUrl(), digestJson)))!.Sha256 ?? "(none)";

        Assert.Equal("(none)", Of("null"));                                       // the explicit null GitHub sends for an old asset
        Assert.Equal("(none)", Of(null));
        foreach (var odd in new[] { "12345", "{\"sha256\":\"" + ExeSha + "\"}", "true", "[]", "\"\"" })
        {
            var sha = Of(odd);
            Assert.NotEqual("(none)", sha);                                       // never the second-click path
            Assert.False(sha.Length == 64 && sha.All(Uri.IsHexDigit));            // and never a checksum a file could match
        }
    }

    [Fact]
    public void TheExesChecksum_ComesFromTheExesOwnEntry_WhateverTheOrder()
    {
        var other = "\"sha256:" + OtherSha + "\"";
        var mine = "\"sha256:" + ExeSha + "\"";
        var release = UpdateService.LatestIn(Raw("v2.4.0",
            Asset("EVE.MultiPreview.pdb", Downloads + "v2.4.0/EVE.MultiPreview.pdb", other),
            Asset("EVE.MultiPreview.exe", ExeUrl(), mine),
            Asset("EVE.MultiPreview.exe.sig", Downloads + "v2.4.0/EVE.MultiPreview.exe.sig", other),
            Asset("Old-EVE.MultiPreview.exe", Downloads + "v2.4.0/Old-EVE.MultiPreview.exe", other)))!;
        Assert.Equal(ExeSha, release.Sha256);
        Assert.Equal(ExeUrl(), release.DownloadUrl);

        // A name that only contains the exe's name is not the exe.
        Assert.Null(UpdateService.LatestIn(Raw("v2.4.0", Asset("Old-EVE.MultiPreview.exe", Downloads + "v2.4.0/Old-EVE.MultiPreview.exe", mine))));
    }

    /// <summary>Two assets named like the exe: the last one decides, and its address and its checksum are read together,
    /// so a first entry's checksum is never paired with a second entry's address.</summary>
    [Fact]
    public void TwoExeAssets_TheLastOneWins_AddressAndChecksumTogether()
    {
        var first = Asset("EVE.MultiPreview.exe", Downloads + "v2.4.0/first/EVE.MultiPreview.exe", "\"sha256:" + OtherSha + "\"");
        var second = Asset("EVE.MultiPreview.exe", Downloads + "v2.4.0/second/EVE.MultiPreview.exe");

        var release = UpdateService.LatestIn(Raw("v2.4.0", first, second))!;

        Assert.Equal(Downloads + "v2.4.0/second/EVE.MultiPreview.exe", release.DownloadUrl);
        Assert.Null(release.Sha256);                                              // not the first entry's checksum
    }

    /// <summary>Item 3h: a file another program holds open, and a path that is not a file, are refused, not thrown.</summary>
    [Fact]
    public async Task ALockedFile_AndAPathThatIsNotAFile_AreRefused()
    {
        var (service, _) = Aimed(ExeSha, Exe);
        var path = await service.DownloadUpdateAsync();

        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Equal(UpdateService.DownloadCheck.Mismatch, service.Verify(path));
            var text = Assert.Throws<UpdateIntegrityException>(() => service.RequireVerified(path, allowUnverified: true)).Message;
            Assert.Contains("io=IOException", text);
        }
        service.RequireVerified(path, allowUnverified: false);                    // released again: verified

        var directory = _dir.File("a-folder");
        Directory.CreateDirectory(directory);
        var text2 = Assert.Throws<UpdateIntegrityException>(() => service.RequireVerified(directory, allowUnverified: true)).Message;
        Assert.Contains("io=UnauthorizedAccessException", text2);                 // a directory is opened as a file: access denied
    }

    /// <summary>ApplyUpdate can't run in a test (it starts the updater and ends the app), so its first statement is
    /// checked in the source: the check comes before the settings hand-back and before the updater is written.</summary>
    [Fact]
    public void Installing_ChecksTheFileBeforeAnythingElse()
    {
        var code = (File.ReadAllText(RepoPaths.File("Services", "UpdateService.cs")) + File.ReadAllText(RepoPaths.File("Services", "UpdateService.Windows.cs"))).Replace("\r\n", "\n");
        int start = code.IndexOf("public HandBackResult ApplyUpdate(", StringComparison.Ordinal);
        var body = code[code.IndexOf('{', start)..];
        Assert.StartsWith("{\n        long verifiedLength = RequireVerified(downloadedExePath, allowUnverified);\n", body);
        var dialog = File.ReadAllText(RepoPaths.File("Views", "UpdateDialog.xaml.cs"));
        // The dialog's install step is ApplyUpdate unless a test gave it a recorder; the three answers go in unchanged.
        Assert.Contains("(ApplyStep ?? _updateService.ApplyUpdate)(downloadedPath, _installAnyway, _installUnverified);", dialog);
        Assert.DoesNotContain("ApplyUpdate(", dialog);                            // and nothing calls it past that step
        Assert.DoesNotContain("allowUnverified: true", dialog);                   // only the second click may say so
        // P60: the marker of a started install is written after these checks, in ApplyUpdate (PendingUpdateTests); never from the dialog.
        Assert.DoesNotContain("PendingUpdate", dialog);
    }

    /// <summary>The dialog's two status lines and what they reset. (The clicks themselves are in the tests below.)</summary>
    [Fact]
    public void TheStatusLines_WarnOnce_AndAMismatchStartsOver() => Sta.Run(() =>
    {
        using var harness = new SurfaceHarness(SurfaceHarness.Catalog("en"));      // off-screen, so the buttons have their labels
        var service = new UpdateService();
        service.Select(new UpdateService.ReleaseInfo("99.0.0", Downloads + "v99.0.0/EVE.MultiPreview.exe", null, null, false));
        var dialog = harness.Show(_dialogs.New(service));
        var status = Find<TextBlock>(dialog, "TxtStatus");
        Assert.False(dialog.InstallsUnverified);
        Assert.Equal(Visibility.Collapsed, status.Visibility);                    // a release whose checksum is readable or absent: nothing to say yet
        Assert.True(Find<Button>(dialog, "BtnUpdateNow").IsEnabled);

        dialog.ShowNoDigest("Update now");
        Assert.True(dialog.InstallsUnverified);
        Assert.Equal(Visibility.Visible, status.Visibility);
        Assert.Equal("GitHub gave no checksum for this release, so MultiPreview can't check the download. Click Update now again to install it anyway, or Release page to download it from GitHub yourself.", status.Text);
        Assert.False(Find<Button>(dialog, "BtnUpdateNow").IsEnabled);              // the pause, so a held-down click can't confirm
        dialog.EndWarningPause();
        Assert.True(Find<Button>(dialog, "BtnUpdateNow").IsEnabled);

        // A file that changed between the download and the install is still on disk when the dialog hears of it.
        var kept = _dir.File("kept.exe");
        File.WriteAllBytes(kept, Exe);
        SetDownloaded(dialog, kept);

        dialog.ShowDigestMismatch("Update now");
        Assert.False(File.Exists(kept));                                          // removed on this path too (best effort)
        Assert.False(dialog.InstallsUnverified);                                  // a new download starts unconfirmed
        // One line for three causes (a file that isn't GitHub's, one that changed after the download, one that can't
        // be read), so it claims no more than all three have in common. The log has the cause.
        Assert.Equal("The downloaded file could not be confirmed as the one GitHub published, so it will not be installed. Click Update now to try again, or Release page to download it from GitHub yourself.", status.Text);
        Assert.True(Find<Button>(dialog, "BtnUpdateNow").IsEnabled);
        Assert.Empty(_dialogs.Applied);
    });

    /// <summary>The pause after the no-checksum warning ends by itself: the dialog's own timer turns the install button
    /// back on (here after a millisecond instead of two seconds; the dispatcher is run until it has). Without the
    /// timer being started the button would stay off for good.</summary>
    [Fact]
    public void TheWarningPause_EndsByItself() => Sta.Run(() =>
    {
        using var harness = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var dialog = harness.Show(_dialogs.New(With(null), warningPause: TimeSpan.FromMilliseconds(1)));
        var button = Find<Button>(dialog, "BtnUpdateNow");

        dialog.ShowNoDigest("Update now");
        Assert.False(button.IsEnabled);
        PumpUntil(() => button.IsEnabled);

        dialog.ShowNoDigest("Update now");                                        // a second warning waits again
        Assert.False(button.IsEnabled);
        PumpUntil(() => button.IsEnabled);
        Assert.Empty(_dialogs.Applied);
    });

    private static void SetDownloaded(UpdateDialog dialog, string? path) =>
        typeof(UpdateDialog).GetField("_downloadedPath", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(dialog, path);

    /// <summary>Runs the dispatcher until the condition holds (the click handler is async void); fails after 10 seconds.</summary>
    private static void PumpUntil(Func<bool> done)
    {
        var end = DateTime.UtcNow.AddSeconds(10);
        while (!done() && DateTime.UtcNow < end)
        {
            System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
            Thread.Sleep(5);
        }
        Assert.True(done());
    }

    private static void Click(UpdateDialog dialog) =>
        Find<Button>(dialog, "BtnUpdateNow").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));

    /// <summary>Runs a dialog test with the error log pointed at a temp folder (the click handler records a refusal).</summary>
    private void WithOwnLog(Action body)
    {
        var before = AppPaths.ConfigDir;
        var context = SynchronizationContext.Current;
        AppPaths.Use(_dir.File("config"));
        // The click handler awaits: like in the running app, its continuations must come back to this (the UI) thread.
        SynchronizationContext.SetSynchronizationContext(
            new System.Windows.Threading.DispatcherSynchronizationContext(System.Windows.Threading.Dispatcher.CurrentDispatcher));
        try { body(); }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(context);
            AppPaths.Use(before);
        }
    }

    private (UpdateDialog Dialog, UpdateService Service, FakeGitHub GitHub) Open(SurfaceHarness harness, UpdateService.ReleaseInfo release, byte[]? served)
    {
        var github = new FakeGitHub();
        if (served != null) github.Answers[release.DownloadUrl] = served;
        var service = Service(github);
        service.Select(release);
        return (harness.Show(_dialogs.New(service)), service, github);
    }

    /// <summary>What the app's error log holds once it is given what a dialog reported: written through a log of the
    /// test's own, so what other tests recorded makes no difference.</summary>
    private string ErrorLogOf(IEnumerable<Exception> reported)
    {
        var log = new ErrorLog(() => _dir.File("error_log.txt"));
        foreach (var error in reported) log.Record(error, "App", DateTime.Now);
        return File.Exists(log.FilePath) ? File.ReadAllText(log.FilePath) : "";
    }

    private static UpdateService.ReleaseInfo Info(string? sha256) =>
        new("99.0.0", Downloads + "v99.0.0/EVE.MultiPreview.exe", null, null, false, sha256);

    /// <summary>The click handler itself, with no checksum published: the download is kept, the warning shows, and the
    /// install button stays off for the pause. The test never clicks a second time (that would install).</summary>
    [Fact]
    public void ClickingWithNoChecksum_ShowsTheWarning_AndTheButtonWaits() => Sta.Run(() => WithOwnLog(() =>
    {
        using var harness = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var (dialog, service, _) = Open(harness, Info(null), Exe);
        Assert.Equal(TimeSpan.FromSeconds(2), dialog.WarningPause);

        Click(dialog);
        PumpUntil(() => dialog.InstallsUnverified);

        Assert.StartsWith("GitHub gave no checksum", Find<TextBlock>(dialog, "TxtStatus").Text);
        Assert.False(Find<Button>(dialog, "BtnUpdateNow").IsEnabled);
        Assert.Equal(Exe, File.ReadAllBytes(Path.Combine(service.DownloadFolder, "EVE.MultiPreview.exe")));
        dialog.EndWarningPause();
        Assert.True(Find<Button>(dialog, "BtnUpdateNow").IsEnabled);
        dialog.Close();
        Assert.Empty(Directory.GetFiles(service.DownloadFolder));                 // closing after the warning removes the unchecked exe
        Assert.Empty(_dialogs.Applied);                                           // one click never installs an unchecked file
        Assert.Empty(_dialogs.Logged);                                            // and a warning is no error
    }));

    [Fact]
    public void ClickingWithAWrongDownload_ShowsTheRefusal_AndNothingStays() => Sta.Run(() => WithOwnLog(() =>
    {
        using var harness = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var served = Encoding.ASCII.GetBytes("MZ: something else entirely");
        var (dialog, service, github) = Open(harness, Info(ExeSha), served);

        Click(dialog);
        PumpUntil(() => Find<TextBlock>(dialog, "TxtStatus").Visibility == Visibility.Visible);

        Assert.StartsWith("The downloaded file could not be confirmed as the one GitHub published", Find<TextBlock>(dialog, "TxtStatus").Text);
        Assert.False(dialog.InstallsUnverified);
        Assert.True(Find<Button>(dialog, "BtnUpdateNow").IsEnabled);              // a new download may be tried
        Assert.Empty(Directory.GetFiles(service.DownloadFolder));
        Assert.Single(github.Asked);
        Assert.Empty(_dialogs.Applied);

        // The player's line says no more than "could not be confirmed"; the error log says which of the causes it was,
        // with the values a bug report needs and no path.
        Assert.IsType<UpdateIntegrityException>(Assert.Single(_dialogs.Logged));
        var written = ErrorLogOf(_dialogs.Logged);
        Assert.Contains($"App: UpdateIntegrityException: Update refused (Mismatch): version=99.0.0; expected={ExeSha}; computed={Sha(served)}; length={served.Length}", written);
        Assert.DoesNotContain(_dir.Path, written);
        Assert.DoesNotContain("EVE.MultiPreview.exe", written);
    }));

    /// <summary>GitHub's checksum for the release can't be read: no download can ever be checked against it, so the
    /// dialog says so when it opens and its install button is off from the start (it used to say so only after a
    /// click). What GitHub sent is in the error log, once. A click, if one got through, still fetches nothing.</summary>
    [Fact]
    public void AnUnreadableChecksum_IsSaidWhenTheDialogOpens_AndTheInstallButtonIsOffFromTheStart() => Sta.Run(() => WithOwnLog(() =>
    {
        using var harness = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var unreadable = UpdateService.LatestIn(Release("v99.0.0", "sha256:b30e"))!;
        var (dialog, _, github) = Open(harness, unreadable, Exe);

        var status = Find<TextBlock>(dialog, "TxtStatus");
        Assert.Equal(Visibility.Visible, status.Visibility);
        Assert.Equal("GitHub's checksum for this release is in a form MultiPreview can't read, so MultiPreview will not download or install this release. Click Release page to download it from GitHub yourself.", status.Text);
        Assert.False(Find<Button>(dialog, "BtnUpdateNow").IsEnabled);             // trying can't work for this release
        Assert.True(Find<Button>(dialog, "BtnLater").IsEnabled);
        Assert.True(Find<Button>(dialog, "BtnReleaseNotes").IsEnabled);
        Assert.False(dialog.InstallsUnverified);
        var refusal = Assert.IsType<UpdateIntegrityException>(Assert.Single(_dialogs.Logged));
        Assert.Equal(IntegrityCause.UnreadableDigest, refusal.Cause);
        Assert.Contains("App: UpdateIntegrityException: Update refused (UnreadableDigest): version=99.0.0; expected=unreadable; computed=none; length=unknown; digest=sha256:b30e",
            ErrorLogOf(_dialogs.Logged));

        Click(dialog);                                                            // a disabled button can't be clicked; if it were, still nothing
        PumpUntil(() => _dialogs.Logged.Count == 2);
        Assert.StartsWith("GitHub's checksum for this release is in a form MultiPreview can't read", status.Text);
        Assert.DoesNotContain("try again", status.Text);
        Assert.False(Find<Button>(dialog, "BtnUpdateNow").IsEnabled);
        Assert.Empty(github.Asked);
        Assert.Empty(_dialogs.Applied);
    }));

    [Fact]
    public async Task ClosingTheDialog_KeepsAVerifiedDownload_AndRemovesAnUncheckedOne()
    {
        var (verifying, _) = Aimed(ExeSha, Exe);
        var verified = await verifying.DownloadUpdateAsync();
        Sta.Run(() =>
        {
            using var harness = new SurfaceHarness(SurfaceHarness.Catalog("en"));
            var dialog = harness.Show(_dialogs.New(verifying));
            SetDownloaded(dialog, verified);
            dialog.Close();
        });
        Assert.True(File.Exists(verified));                                       // nothing was warned about: the file is left as it was

        var (unchecking, _) = Aimed(null, Exe);
        var unchecked_ = await unchecking.DownloadUpdateAsync();
        Sta.Run(() =>
        {
            using var harness = new SurfaceHarness(SurfaceHarness.Catalog("en"));
            var dialog = harness.Show(_dialogs.New(unchecking));
            SetDownloaded(dialog, unchecked_);
            dialog.ShowNoDigest("Update now");
            dialog.Close();
        });
        Assert.False(File.Exists(unchecked_));                                    // warned about, never confirmed, still this dialog's download
    }

    /// <summary>IDEAS P13: every dialog downloads to the same file (%TEMP%\EVEMultiPreview_update\EVE.MultiPreview.exe),
    /// and the app closes every window when an install begins. A dialog that had shown the no-checksum warning used to
    /// delete whatever was at that path when it closed: by then that can be another dialog's verified download, which
    /// its updater script is about to copy. It now removes the file only while it is still its own download.</summary>
    [Fact]
    public async Task ClosingADialogAfterTheWarning_LeavesAnotherDialogsDownloadAlone()
    {
        // Two dialogs, two services, one download folder: an older release without a checksum, then the newest with one.
        var older = Info(null) with { Version = "98.0.0", DownloadUrl = Downloads + "v98.0.0/EVE.MultiPreview.exe" };
        var github = new FakeGitHub
        {
            Answers = { [older.DownloadUrl] = Encoding.ASCII.GetBytes("MZ: an older release that has no checksum"), [Info(ExeSha).DownloadUrl] = Exe },
        };
        var first = Service(github);
        first.Select(older);
        var second = Service(github);
        second.Select(Info(ExeSha));

        var path = await first.DownloadUpdateAsync();
        Assert.Equal(UpdateService.DownloadCheck.NoDigest, first.Verify(path));
        Assert.Equal(path, await second.DownloadUpdateAsync());                   // the same file, now the second dialog's
        Assert.Equal(UpdateService.DownloadCheck.Verified, second.Verify(path));

        Sta.Run(() =>
        {
            using var harness = new SurfaceHarness(SurfaceHarness.Catalog("en"));
            var warned = harness.Show(_dialogs.New(first));
            SetDownloaded(warned, path);
            warned.ShowNoDigest("Update now");
            warned.Close();                                                       // as when the second dialog's install shuts the app down
        });

        Assert.Equal(Exe, File.ReadAllBytes(path));                               // still there for the updater script to copy
        second.RequireVerified(path, allowUnverified: false);
    }

    /// <summary>Review Focus: no code path other than the dialog's second click passes allowUnverified, and the second
    /// click is the one after the warning.</summary>
    [Fact]
    public void OnlyTheWarningsSecondClick_MayInstallUnchecked()
    {
        var dialog = File.ReadAllText(RepoPaths.File("Views", "UpdateDialog.xaml.cs")).Replace("\r\n", "\n");
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(dialog, "_installUnverified = true;"));
        Assert.Contains("_installUnverified = true;\n        ShowStatus(", dialog);   // only ShowNoDigest sets it
        var service = (File.ReadAllText(RepoPaths.File("Services", "UpdateService.cs")) + File.ReadAllText(RepoPaths.File("Services", "UpdateService.Windows.cs"))).Replace("\r\n", "\n");
        Assert.DoesNotContain("allowUnverified: true", service);
    }
}
