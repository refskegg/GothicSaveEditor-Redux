using System.Text.Json;

namespace GSE.Core.Updates;

public sealed class GitHubUpdateService : IGitHubUpdateService, IDisposable
{
    private const string LatestReleaseApiUrl =
        "https://api.github.com/repos/refskegg/GothicSaveEditor-Redux/releases/latest";

    private readonly HttpClient _httpClient;
    private readonly bool _ownsClient;

    public string RepositoryReleasesUrl =>
        "https://github.com/refskegg/GothicSaveEditor-Redux/releases";

    public GitHubUpdateService(HttpMessageHandler? messageHandler = null, TimeSpan? timeout = null)
    {
        if (messageHandler is null)
        {
            _httpClient = new HttpClient();
            _ownsClient = true;
        }
        else
        {
            _httpClient = new HttpClient(messageHandler, disposeHandler: false);
            _ownsClient = false;
        }

        _httpClient.Timeout = timeout ?? TimeSpan.FromSeconds(5);
    }

    public async Task<UpdateCheckResult> CheckForUpdatesAsync(
        SemanticVersion currentVersion,
        CancellationToken ct = default)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, LatestReleaseApiUrl);
            request.Headers.TryAddWithoutValidation("User-Agent", $"GothicSaveEditor-Redux/{currentVersion}");
            request.Headers.TryAddWithoutValidation("Accept", "application/vnd.github+json");
            request.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");

            using var response = await _httpClient
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                return CreateOfflineResult(
                    currentVersion,
                    $"HTTP {(int)response.StatusCode} ({response.ReasonPhrase ?? "Error"})");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
            JsonElement root = doc.RootElement;

            if (root.ValueKind != JsonValueKind.Object)
                return CreateOfflineResult(currentVersion, "Unexpected JSON root element.");

            bool isDraft = root.TryGetProperty("draft", out JsonElement draftEl) &&
                           draftEl.ValueKind == JsonValueKind.True;
            bool isPreRelease = root.TryGetProperty("prerelease", out JsonElement preEl) &&
                                preEl.ValueKind == JsonValueKind.True;

            string? tagName = root.TryGetProperty("tag_name", out JsonElement tagEl) &&
                              tagEl.ValueKind == JsonValueKind.String
                ? tagEl.GetString()
                : null;

            string? htmlUrl = root.TryGetProperty("html_url", out JsonElement urlEl) &&
                              urlEl.ValueKind == JsonValueKind.String
                ? urlEl.GetString()
                : null;

            string safeUrl = !string.IsNullOrWhiteSpace(htmlUrl) &&
                             htmlUrl.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase)
                ? htmlUrl
                : RepositoryReleasesUrl;

            string? releaseName = root.TryGetProperty("name", out JsonElement nameEl) &&
                                  nameEl.ValueKind == JsonValueKind.String
                ? nameEl.GetString()
                : null;

            DateTimeOffset? publishedAt = null;
            if (root.TryGetProperty("published_at", out JsonElement pubEl) &&
                pubEl.ValueKind == JsonValueKind.String &&
                DateTimeOffset.TryParse(pubEl.GetString(), out DateTimeOffset parsedDate))
            {
                publishedAt = parsedDate;
            }

            if (isDraft || isPreRelease)
            {
                return new UpdateCheckResult(
                    UpdateCheckStatus.UpToDate,
                    currentVersion,
                    null,
                    tagName,
                    safeUrl,
                    releaseName,
                    publishedAt,
                    null);
            }

            if (!SemanticVersion.TryParse(tagName, out SemanticVersion latestVersion))
                return CreateOfflineResult(currentVersion, "Missing or invalid tag_name in release payload.");

            UpdateCheckStatus status = latestVersion.CompareTo(currentVersion) > 0
                ? UpdateCheckStatus.UpdateAvailable
                : UpdateCheckStatus.UpToDate;

            return new UpdateCheckResult(
                status,
                currentVersion,
                latestVersion,
                tagName,
                safeUrl,
                releaseName,
                publishedAt,
                null);
        }
        catch (OperationCanceledException ex)
        {
            return CreateOfflineResult(currentVersion, ex.Message);
        }
        catch (HttpRequestException ex)
        {
            return CreateOfflineResult(currentVersion, ex.Message);
        }
        catch (JsonException ex)
        {
            return CreateOfflineResult(currentVersion, ex.Message);
        }
        catch (Exception ex)
        {
            return CreateOfflineResult(currentVersion, ex.Message);
        }
    }

    private UpdateCheckResult CreateOfflineResult(SemanticVersion currentVersion, string errorMessage) =>
        new(
            UpdateCheckStatus.OfflineOrError,
            currentVersion,
            null,
            null,
            RepositoryReleasesUrl,
            null,
            null,
            errorMessage);

    public void Dispose()
    {
        if (_ownsClient)
            _httpClient.Dispose();
    }
}
