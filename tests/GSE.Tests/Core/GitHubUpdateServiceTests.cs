using System.Net;
using System.Text;
using GSE.Core.Updates;

namespace GSE.Tests.Core;

public class GitHubUpdateServiceTests
{
    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _handler;

        public HttpRequestMessage? LastRequest { get; private set; }

        public StubHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
        {
            _handler = handler;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            return _handler(request, cancellationToken);
        }
    }

    [Fact]
    public void SemanticVersion_ParseAndCompare_WorksCorrectly()
    {
        Assert.True(SemanticVersion.TryParse("v1.2.0", out var v120));
        Assert.True(SemanticVersion.TryParse("1.1.0", out var v110));
        Assert.True(SemanticVersion.TryParse("1.2.0-rc.1", out var v120Rc));
        Assert.True(SemanticVersion.TryParse("v1.1.0+sha.abc123", out var v110Sha));
        Assert.True(SemanticVersion.TryParse("1.2", out var v12));
        Assert.True(SemanticVersion.TryParse("1.1.0.0", out var v1100));

        Assert.True(v120.CompareTo(v110) > 0);
        Assert.True(v120.CompareTo(v120Rc) > 0);
        Assert.True(v120Rc.CompareTo(v110) > 0);
        Assert.Equal(0, v110Sha.CompareTo(v110));
        Assert.Equal(new SemanticVersion(1, 2, 0), v12);
        Assert.Equal(new SemanticVersion(1, 1, 0), v1100);

        Assert.False(SemanticVersion.TryParse(null, out _));
        Assert.False(SemanticVersion.TryParse("", out _));
        Assert.False(SemanticVersion.TryParse("v", out _));
        Assert.False(SemanticVersion.TryParse("1", out _));
        Assert.False(SemanticVersion.TryParse("1.2.0-", out _));
        Assert.False(SemanticVersion.TryParse("abc.def", out _));
    }

    [Fact]
    public async Task CheckForUpdatesAsync_NewerRelease_ReturnsUpdateAvailable_AndSetsUserAgent()
    {
        const string json = """
            {
              "tag_name": "v1.2.0",
              "html_url": "https://github.com/refskegg/GothicSaveEditor-Redux/releases/tag/v1.2.0",
              "name": "GSE Redux v1.2.0",
              "published_at": "2026-12-01T12:00:00Z",
              "draft": false,
              "prerelease": false
            }
            """;

        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            }));

        using var service = new GitHubUpdateService(handler);
        var result = await service.CheckForUpdatesAsync(new SemanticVersion(1, 1, 0));

        Assert.Equal(UpdateCheckStatus.UpdateAvailable, result.Status);
        Assert.True(result.IsUpdateAvailable);
        Assert.Equal(new SemanticVersion(1, 2, 0), result.LatestVersion);
        Assert.Equal("v1.2.0", result.LatestTagName);
        Assert.Equal("https://github.com/refskegg/GothicSaveEditor-Redux/releases/tag/v1.2.0", result.ReleaseUrl);
        Assert.Equal("GSE Redux v1.2.0", result.ReleaseName);
        Assert.NotNull(result.PublishedAt);
        Assert.Null(result.ErrorMessage);

        Assert.NotNull(handler.LastRequest);
        Assert.True(handler.LastRequest!.Headers.Contains("User-Agent"));
        string ua = string.Join(" ", handler.LastRequest.Headers.GetValues("User-Agent"));
        Assert.Contains("GothicSaveEditor-Redux/1.1.0", ua);
    }

    [Theory]
    [InlineData("v1.1.0")]
    [InlineData("v1.0.0")]
    public async Task CheckForUpdatesAsync_SameOrOlderRelease_ReturnsUpToDate(string tagName)
    {
        string json = $$"""
            {
              "tag_name": "{{tagName}}",
              "html_url": "https://github.com/refskegg/GothicSaveEditor-Redux/releases/tag/{{tagName}}",
              "draft": false,
              "prerelease": false
            }
            """;

        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            }));

        using var service = new GitHubUpdateService(handler);
        var result = await service.CheckForUpdatesAsync(new SemanticVersion(1, 1, 0));

        Assert.Equal(UpdateCheckStatus.UpToDate, result.Status);
        Assert.False(result.IsUpdateAvailable);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_UntrustedHtmlUrl_FallsBackToRepositoryReleasesUrl()
    {
        const string json = """
            {
              "tag_name": "v1.2.0",
              "html_url": "https://evil.example.com/phishing",
              "draft": false,
              "prerelease": false
            }
            """;

        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            }));

        using var service = new GitHubUpdateService(handler);
        var result = await service.CheckForUpdatesAsync(new SemanticVersion(1, 1, 0));

        Assert.Equal(UpdateCheckStatus.UpdateAvailable, result.Status);
        Assert.Equal(service.RepositoryReleasesUrl, result.ReleaseUrl);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_PreReleaseOrDraft_ReturnsUpToDate()
    {
        const string json = """
            {
              "tag_name": "v2.0.0",
              "html_url": "https://github.com/refskegg/GothicSaveEditor-Redux/releases/tag/v2.0.0",
              "draft": false,
              "prerelease": true
            }
            """;

        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            }));

        using var service = new GitHubUpdateService(handler);
        var result = await service.CheckForUpdatesAsync(new SemanticVersion(1, 1, 0));

        Assert.Equal(UpdateCheckStatus.UpToDate, result.Status);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task CheckForUpdatesAsync_HttpErrors_ReturnOfflineOrErrorWithoutThrowing(HttpStatusCode code)
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(code)));

        using var service = new GitHubUpdateService(handler);
        var result = await service.CheckForUpdatesAsync(new SemanticVersion(1, 1, 0));

        Assert.Equal(UpdateCheckStatus.OfflineOrError, result.Status);
        Assert.False(result.IsUpdateAvailable);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
    }

    [Fact]
    public async Task CheckForUpdatesAsync_NetworkException_Timeout_And_CorruptJson_ReturnOfflineOrError()
    {
        var netHandler = new StubHttpMessageHandler((_, _) =>
            throw new HttpRequestException("No internet connection"));
        using (var netService = new GitHubUpdateService(netHandler))
        {
            var r = await netService.CheckForUpdatesAsync(new SemanticVersion(1, 1, 0));
            Assert.Equal(UpdateCheckStatus.OfflineOrError, r.Status);
        }

        var timeoutHandler = new StubHttpMessageHandler(async (_, ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(5), ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using (var timeoutService = new GitHubUpdateService(timeoutHandler, TimeSpan.FromMilliseconds(30)))
        {
            var r = await timeoutService.CheckForUpdatesAsync(new SemanticVersion(1, 1, 0));
            Assert.Equal(UpdateCheckStatus.OfflineOrError, r.Status);
        }

        var corruptHandler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{ not valid json", Encoding.UTF8, "application/json")
            }));
        using (var corruptService = new GitHubUpdateService(corruptHandler))
        {
            var r = await corruptService.CheckForUpdatesAsync(new SemanticVersion(1, 1, 0));
            Assert.Equal(UpdateCheckStatus.OfflineOrError, r.Status);
        }
    }
}
