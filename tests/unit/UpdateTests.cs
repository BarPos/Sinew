using Sinew.Cli.Updates;

namespace Sinew.Tests.Unit;

public sealed class UpdateTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "sinew-update-tests-" + Guid.NewGuid().ToString("N"));

    private string StatePath => Path.Combine(_folder, "update-check");

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private static ReleaseVersion V(string text)
    {
        Assert.True(ReleaseVersion.TryParse(text, out var version), text);
        return version;
    }

    [Theory]
    [InlineData("2026.12.13.42.a1b2c3d", "2026.12.13.42.a1b2c3d")]
    [InlineData("v2026.12.13.42.a1b2c3d", "2026.12.13.42.a1b2c3d")]
    [InlineData("2026.1.5.7", "2026.1.5.7")]
    public void ParsesVersionsAndTags(string text, string expected) => Assert.Equal(expected, V(text).ToString());

    [Theory]
    [InlineData("")]
    [InlineData("1.2.3")]
    [InlineData("2026.12.13.x.abc")]
    [InlineData("2026.12.13.4.ab-c")]
    [InlineData("2026.12.13.4.abc.def")]
    public void RejectsOtherText(string text) => Assert.False(ReleaseVersion.TryParse(text, out _));

    [Fact]
    public void ComparesByNumbersNotText()
    {
        Assert.True(V("2026.12.13.10.aaaaaaa").IsNewerThan(V("2026.12.13.9.bbbbbbb")));
        Assert.True(V("2027.1.2.1.abc").IsNewerThan(V("2026.12.31.99.abc")));
        Assert.False(V("2026.12.13.42.abc").IsNewerThan(V("2026.12.13.42.def")));
    }

    [Fact]
    public void LocalBuildsAreDevelopment()
    {
        Assert.True(V("0.0.0.0.dev").IsDevelopment);
        Assert.False(V("2026.12.13.42.a1b2c3d").IsDevelopment);
    }

    [Fact]
    public void ReadsTheLatestReleaseFromGitHubJson()
    {
        const string json = """
            {"tag_name":"v2026.12.20.5.abc1234","html_url":"https://github.com/BarPos/Sinew/releases/tag/v2026.12.20.5.abc1234",
             "assets":[{"name":"sinew-2026.12.20.5.abc1234-linux-x64.zip","browser_download_url":"https://example.test/a.zip"},
                       {"name":"SHA256SUMS","browser_download_url":"https://example.test/SHA256SUMS"}]}
            """;
        var release = GitHubReleases.Parse(json)!;
        Assert.Equal("2026.12.20.5.abc1234", release.Version.ToString());
        Assert.Equal("https://example.test/a.zip", release.Assets["sinew-2026.12.20.5.abc1234-linux-x64.zip"]);
        Assert.Equal("sinew-2026.12.20.5.abc1234-linux-x64.zip", Platform.AssetName(release.Version, "linux-x64"));
    }

    [Theory]
    [InlineData("win-arm64", "win-arm64")]
    [InlineData("win-x64", "win-x64")]
    [InlineData("osx-x64", "osx-x64")]
    [InlineData("osx-arm64", "osx-arm64")]
    [InlineData("linux-arm64", "linux-arm64")]
    public void PicksTheNativeBuild(string rid, string expected)
    {
        var version = V("2026.12.20.5.abc1234");
        string[] assets = [.. Platform.ReleasedRids.Select(r => Platform.AssetName(version, r)), "SHA256SUMS"];
        Assert.Equal((expected, Platform.AssetName(version, expected)), Platform.PickAsset(version, rid, assets));
    }

    [Fact]
    public void WindowsOnArmFallsBackToTheX64BuildOfOlderReleases()
    {
        var version = V("2026.12.13.1.f0769a4");
        string[] assets = ["sinew-2026.12.13.1.f0769a4-win-x64.zip", "sinew-2026.12.13.1.f0769a4-osx-arm64.zip", "SHA256SUMS"];
        Assert.Equal(("win-x64", "sinew-2026.12.13.1.f0769a4-win-x64.zip"), Platform.PickAsset(version, "win-arm64", assets));
        Assert.Null(Platform.PickAsset(version, "osx-x64", assets));
    }

    [Fact]
    public void EveryReleasedBuildHasAName()
    {
        foreach (string rid in Platform.ReleasedRids)
        {
            Assert.Contains(rid, Platform.RunnableRids(rid));
        }

        Assert.Contains(Platform.CurrentRid(), Platform.ReleasedRids);
    }

    [Fact]
    public void FindsHashesInSha256Sums()
    {
        const string sums = "aaa111  sinew-1-linux-x64.zip\nbbb222 *sinew-1-win-x64.zip\n";
        Assert.Equal("aaa111", SelfUpdater.ExpectedHash(sums, "sinew-1-linux-x64.zip"));
        Assert.Equal("bbb222", SelfUpdater.ExpectedHash(sums, "sinew-1-win-x64.zip"));
        Assert.Null(SelfUpdater.ExpectedHash(sums, "sinew-1-osx-arm64.zip"));
    }

    [Fact]
    public void ChecksAtMostOnceADay()
    {
        var start = new DateTimeOffset(2026, 12, 13, 10, 0, 0, TimeSpan.Zero);
        int calls = 0;
        ReleaseVersion? Fetch()
        {
            calls++;
            return V("2026.12.20.5.abc");
        }

        Assert.Equal("2026.12.20.5.abc", UpdateCheck.Refresh(StatePath, start, Fetch).Latest!.ToString());
        UpdateCheck.Refresh(StatePath, start.AddHours(23), Fetch);
        Assert.Equal(1, calls);
        UpdateCheck.Refresh(StatePath, start.AddHours(25), Fetch);
        Assert.Equal(2, calls);
    }

    [Fact]
    public void AFailedCheckKeepsTheLastAnswerAndWaitsADay()
    {
        var start = new DateTimeOffset(2026, 12, 13, 10, 0, 0, TimeSpan.Zero);
        UpdateCheck.Refresh(StatePath, start, () => V("2026.12.20.5.abc"));
        var state = UpdateCheck.Refresh(StatePath, start.AddDays(2), () => throw new HttpRequestException("offline"));
        Assert.Equal("2026.12.20.5.abc", state.Latest!.ToString());
        Assert.Equal(start.AddDays(2), UpdateState.Load(StatePath)!.CheckedAt);
    }

    [Fact]
    public void NoticeNamesBothVersionsAndTheCommand()
    {
        var writer = new StringWriter();
        UpdateCheck.WriteNotice(writer, V("2026.12.13.1.aaa"), V("2026.12.20.5.bbb"));
        Assert.Equal(
            "A new version of Sinew is available: 2026.12.20.5.bbb (you have 2026.12.13.1.aaa).\nRun 'sinew update' to install it.\n\n",
            writer.ToString().Replace("\r\n", "\n"));
    }
}
