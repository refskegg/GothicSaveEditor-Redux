namespace GSE.Core.Updates;

public interface IGitHubUpdateService
{
    string RepositoryReleasesUrl { get; }

    /// <summary>
    /// Prüft asynchron gegen GitHub Releases (latest). Wirft niemals Netzwerk-/Parse-Exceptions
    /// nach außen, sondern liefert im Fehler-/Offline-Fall UpdateCheckStatus.OfflineOrError.
    /// </summary>
    Task<UpdateCheckResult> CheckForUpdatesAsync(
        SemanticVersion currentVersion,
        CancellationToken ct = default);
}
