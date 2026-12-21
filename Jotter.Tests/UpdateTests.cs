using System.Net;
using System.Security.Cryptography;
using System.Text;
using Jotter.Core;
using Xunit;

public class UpdateTests
{
    sealed class Fake(Func<HttpRequestMessage, (HttpStatusCode, byte[])> reply) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Calls = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            Calls.Add(r);
            var (code, body) = reply(r);
            return Task.FromResult(new HttpResponseMessage(code) { Content = new ByteArrayContent(body), RequestMessage = r });
        }
    }

    [Theory]
    [InlineData("1.0.0-Alpha3", "1.0.0-Alpha2", 1)]
    [InlineData("1.0.0-Alpha10", "1.0.0-Alpha9", 1)]
    [InlineData("1.0.0", "1.0.0-Alpha9", 1)]
    [InlineData("v1.0.1", "1.0.0", 1)]
    [InlineData("1.0.0-beta1", "1.0.0-Alpha3", 1)]
    [InlineData("1.0.0-alpha3", "1.0.0-Alpha3", 0)]
    [InlineData("1.0.0+abc1234", "1.0.0", 0)]
    [InlineData("1.2", "1.10.0", -1)]
    public void Compares_versions(string a, string b, int expected)
        => Assert.Equal(expected, Math.Sign(AppVersion.TryParse(a)!.CompareTo(AppVersion.TryParse(b))));

    [Theory] [InlineData("")] [InlineData("abc")] [InlineData("1.x")] [InlineData(null)]
    public void Rejects_garbage(string? s) => Assert.Null(AppVersion.TryParse(s));

    static string Asset(string name, string digest = "") => $$"""{"name":"{{name}}","size":10,"browser_download_url":"https://github.com/Zytrel/Jotter/releases/download/x/{{name}}","digest":"{{digest}}"}""";
    static string Rel(string tag, bool pre, string assets, bool draft = false)
        => $$"""{"tag_name":"{{tag}}","prerelease":{{pre.ToString().ToLower()}},"draft":{{draft.ToString().ToLower()}},"html_url":"https://github.com/Zytrel/Jotter/releases/tag/{{tag}}","assets":[{{assets}}]}""";

    static string Json => "[" + string.Join(",",
        Rel("v1.1.0-Alpha1", true, Asset("Jotter-Setup-v1.1.0-Alpha1-Release.exe")),
        Rel("v1.0.0", false, Asset("Jotter-Setup-v1.0.0-Release.exe")),
        Rel("v2.0.0", false, Asset("Jotter-Setup-v2.0.0-Release.exe"), draft: true),
        Rel("v1.0.0-Alpha2", true, Asset("Jotter-Setup-v1.0.0-Alpha2-Release.exe"))) + "]";

    [Fact] public void Release_channel_ignores_prereleases_and_drafts()
    {
        var u = UpdateChecker.Pick(Json, "1.0.0-Alpha3", ReleaseChannels.Release);
        Assert.Equal("v1.0.0", u!.Tag);
        Assert.Equal("Jotter-Setup-v1.0.0-Release.exe", u.AssetName);
    }

    [Fact] public void Alpha_channel_takes_the_newest()
        => Assert.Equal("v1.1.0-Alpha1", UpdateChecker.Pick(Json, "1.0.0-Alpha3", ReleaseChannels.Alpha)!.Tag);

    [Theory]
    [InlineData("1.2.0-Alpha2", "1.2.0-Alpha10")] [InlineData("1.2.0-Alpha10", "1.2.0-Beta1")] [InlineData("1.2.0-Beta1", "1.2.0")]
    public void Versions_are_ordered_across_channels(string older, string newer)
        => Assert.True(AppVersion.TryParse(older)!.CompareTo(AppVersion.TryParse(newer)) < 0);

    [Theory]
    [InlineData("v1.2.0", false, ReleaseChannel.Release)]
    [InlineData("v1.2.0-Beta1", true, ReleaseChannel.Beta)]
    [InlineData("v1.2.0-beta.2", false, ReleaseChannel.Beta)]
    [InlineData("v1.2.0-Alpha1", true, ReleaseChannel.Alpha)]
    [InlineData("v1.2.0-Alpha1", false, ReleaseChannel.Alpha)]
    [InlineData("v1.2.0-rc1", false, ReleaseChannel.Alpha)]
    [InlineData("v1.2.0", true, ReleaseChannel.Alpha)]
    public void Channel_comes_from_the_name_and_unclear_stays_out_of_release(string tag, bool flagged, ReleaseChannel expected)
    {
        Assert.Equal(expected, ReleaseChannels.Of(AppVersion.TryParse(tag)!, flagged));
        var info = new UpdateInfo { Tag = tag, Prerelease = flagged || tag.Contains('-') };
        Assert.Equal(expected == ReleaseChannel.Release, ReleaseChannels.Offers(ReleaseChannels.Release, info));
        Assert.True(ReleaseChannels.Offers(ReleaseChannels.Alpha, info));
    }

    [Theory]
    [InlineData(ReleaseChannels.Release, "v1.1.0")] [InlineData(ReleaseChannels.Beta, "v1.2.0-Beta1")] [InlineData(ReleaseChannels.Alpha, "v1.3.0-Alpha1")]
    public void Each_channel_takes_its_newest_version(string channel, string expected)
    {
        var json = "[" + string.Join(",", Rel("v1.1.0", false, ""), Rel("v1.3.0-Alpha1", true, ""), Rel("v1.2.0-Beta1", true, "")) + "]";
        Assert.Equal(expected, UpdateChecker.Pick(json, "1.0.0", channel)!.Tag);
    }

    [Fact] public void Switching_to_release_never_offers_an_older_version()
        => Assert.Null(UpdateChecker.Pick(Json, "1.1.0-Alpha1", ReleaseChannels.Release));

    [Theory] [InlineData(true, ReleaseChannels.Alpha)] [InlineData(false, ReleaseChannels.Release)]
    public void Old_prerelease_switch_becomes_a_channel(bool on, string expected)
    {
        var s = new Settings { Version = 6, UpdatePrereleases = on };
        Assert.True(s.Migrate());
        Assert.Equal(expected, s.UpdateChannel);
    }

    [Fact] public void New_installs_start_on_release() => Assert.Equal(ReleaseChannels.Release, new Settings().UpdateChannel);

    [Fact] public void Nothing_when_up_to_date()
    {
        Assert.Null(UpdateChecker.Pick(Json, "1.1.0-Alpha1", ReleaseChannels.Alpha));
        Assert.Null(UpdateChecker.Pick(Json, "1.0.0", ReleaseChannels.Release));
        Assert.Null(UpdateChecker.Pick(Json, "not a version", ReleaseChannels.Alpha));
    }

    [Fact] public void Foreign_page_link_is_replaced()
    {
        var j = "[" + Rel("v3.0.0", false, "").Replace("https://github.com/Zytrel/Jotter/", "https://evil.example/") + "]";
        Assert.StartsWith("https://github.com/Zytrel/Jotter/releases/tag/", UpdateChecker.Pick(j, "1.0.0", ReleaseChannels.Release)!.PageUrl);
    }

    [Fact] public async Task Check_does_one_get_and_reports_errors()
    {
        var h = new Fake(_ => (HttpStatusCode.OK, Encoding.UTF8.GetBytes(Json)));
        var r = await UpdateChecker.CheckAsync("1.0.0-Alpha3", ReleaseChannels.Alpha, default, h);
        Assert.Equal("v1.1.0-Alpha1", r.Update!.Tag);
        var call = Assert.Single(h.Calls);
        Assert.Equal(HttpMethod.Get, call.Method);
        Assert.StartsWith("https://api.github.com/repos/Zytrel/Jotter/releases", call.RequestUri!.ToString());
        Assert.Null(call.Content);

        var bad = await UpdateChecker.CheckAsync("1.0.0", ReleaseChannels.Alpha, default, new Fake(_ => (HttpStatusCode.Forbidden, [])));
        Assert.Null(bad.Update); Assert.Contains("403", bad.Error);
    }

    sealed class Hangs : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        { await Task.Delay(Timeout.Infinite, ct); throw new InvalidOperationException(); }
    }

    /// <summary>Regression: the HttpClient timeout escaped as TaskCanceledException and ended the app from the timer tick or "Check now".</summary>
    [Fact] public async Task Timeout_is_reported_as_an_error_not_thrown()
    {
        var r = await UpdateChecker.CheckAsync("1.0.0", ReleaseChannels.Alpha, default, new Hangs(), timeout: TimeSpan.FromMilliseconds(50));
        Assert.Null(r.Update);
        Assert.NotNull(r.Error);
    }

    [Fact] public void Daily_limit()
    {
        var now = new DateTime(2026, 12, 11, 12, 0, 0);
        Assert.True(UpdateChecker.Due(DateTime.MinValue, now));
        Assert.False(UpdateChecker.Due(now.AddHours(-23), now));
        Assert.True(UpdateChecker.Due(now.AddHours(-25), now));
        Assert.True(UpdateChecker.Due(now.AddHours(5), now));
    }

    static UpdateInfo Info(byte[] data, string name = "Jotter-Setup-v1.2.0-Release.exe") => new()
    {
        AssetName = name, AssetUrl = "https://github.com/Zytrel/Jotter/releases/download/v1.2.0/" + name, AssetSize = data.Length,
        Digest = "sha256:" + Convert.ToHexString(SHA256.HashData(data)).ToLower(),
    };

    [Fact] public async Task Download_verifies_size_and_checksum()
    {
        var data = Encoding.ASCII.GetBytes("installer bytes");
        var dir = Path.Combine(Path.GetTempPath(), "jotter-upd-" + Guid.NewGuid().ToString("N"));
        try
        {
            var path = await UpdateChecker.DownloadAsync(Info(data), dir, null, default, new Fake(_ => (HttpStatusCode.OK, data)));
            Assert.Equal(data, File.ReadAllBytes(path));

            var other = Encoding.ASCII.GetBytes("installer BYTES");   // same size, other content
            File.Delete(path);
            await Assert.ThrowsAsync<InvalidDataException>(() => UpdateChecker.DownloadAsync(Info(data), dir, null, default, new Fake(_ => (HttpStatusCode.OK, other))));
            Assert.Empty(Directory.GetFiles(dir));   // nothing left behind
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact] public void Install_needs_checksum_github_url_and_installer_name()
    {
        var d = Encoding.ASCII.GetBytes("x");
        Assert.True(UpdateChecker.CanInstall(Info(d)));
        var noDigest = Info(d); noDigest.Digest = "";
        Assert.False(UpdateChecker.CanInstall(noDigest));
        var foreign = Info(d); foreign.AssetUrl = "https://evil.example/Jotter-Setup-v1.2.0-Release.exe";
        Assert.False(UpdateChecker.CanInstall(foreign));
        Assert.False(UpdateChecker.CanInstall(Info(d, "Jotter-Setup-v1.2.0-Debug.exe")));
        Assert.False(UpdateChecker.CanInstall(Info(d, "setup.exe")));
    }
}

public class UpdateDefaultsTests
{
    [Fact] public void Auto_update_is_on_by_default_and_a_settings_file_can_switch_it_off()
    {
        Assert.True(new Settings().AutoUpdate);
        var s = System.Text.Json.JsonSerializer.Deserialize<Settings>("""{"AutoUpdate":false}""")!;
        Assert.False(s.AutoUpdate);
        Assert.True(System.Text.Json.JsonSerializer.Deserialize<Settings>("{}")!.AutoUpdate);
    }
}

public class UpdateInstallerRuleTests
{
    sealed class LinuxRule : IUpdateInstaller
    {
        public System.Text.RegularExpressions.Regex AssetName { get; } = new(@"^Jotter-v.+-x86_64\.AppImage$");
        public void Start(string path) { }
    }

    [Fact] public void DefaultRuleDoesNotStartAnything()
        => Assert.Throws<PlatformNotSupportedException>(() => UpdateChecker.Installer.Start("x"));

    [Fact] public void PlatformRuleDecidesWhichAssetIsChosen()
    {
        {
            var json = "[{\"tag_name\":\"v2.0.0\",\"html_url\":\"https://github.com/Zytrel/Jotter/releases/tag/v2.0.0\",\"assets\":["
                + "{\"name\":\"Jotter-Setup-v2.0.0-Release.exe\",\"browser_download_url\":\"https://github.com/x\",\"size\":1},"
                + "{\"name\":\"Jotter-v2.0.0-x86_64.AppImage\",\"browser_download_url\":\"https://github.com/Zytrel/Jotter/releases/download/v2.0.0/a\",\"size\":5}]}]";
            Assert.Equal("Jotter-v2.0.0-x86_64.AppImage", UpdateChecker.Pick(json, "1.0.0", ReleaseChannels.Release, new LinuxRule())!.AssetName);
        }
    }
}
