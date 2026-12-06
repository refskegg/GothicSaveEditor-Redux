using System.Globalization;

namespace GSE.Core.Updates;

public enum UpdateCheckStatus
{
    NotChecked = 0,
    Checking = 1,
    UpToDate = 2,
    UpdateAvailable = 3,
    OfflineOrError = 4
}

public readonly record struct SemanticVersion(
    int Major,
    int Minor,
    int Patch,
    string? PreRelease = null) : IComparable<SemanticVersion>
{
    public static bool TryParse(string? input, out SemanticVersion version)
    {
        version = default;
        if (string.IsNullOrWhiteSpace(input))
            return false;

        string s = input.Trim();
        if (s.StartsWith('v') || s.StartsWith('V'))
            s = s[1..];

        if (s.Length == 0)
            return false;

        int plusIdx = s.IndexOf('+');
        if (plusIdx >= 0)
            s = s[..plusIdx];

        string? preRelease = null;
        int dashIdx = s.IndexOf('-');
        if (dashIdx >= 0)
        {
            preRelease = s[(dashIdx + 1)..];
            if (string.IsNullOrWhiteSpace(preRelease))
                return false;

            s = s[..dashIdx];
        }

        string[] parts = s.Split('.');
        if (parts.Length < 2 || parts.Length > 4)
            return false;

        if (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int major) ||
            !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int minor))
        {
            return false;
        }

        int patch = 0;
        if (parts.Length >= 3 &&
            !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out patch))
        {
            return false;
        }

        if (parts.Length == 4 &&
            !int.TryParse(parts[3], NumberStyles.None, CultureInfo.InvariantCulture, out _))
        {
            return false;
        }

        version = new SemanticVersion(major, minor, patch, preRelease);
        return true;
    }

    public static SemanticVersion FromAssemblyVersion(Version? version)
    {
        if (version is null)
            return new SemanticVersion(1, 1, 0);

        return new SemanticVersion(
            Math.Max(0, version.Major),
            Math.Max(0, version.Minor),
            Math.Max(0, version.Build));
    }

    public int CompareTo(SemanticVersion other)
    {
        int cmp = Major.CompareTo(other.Major);
        if (cmp != 0)
            return cmp;

        cmp = Minor.CompareTo(other.Minor);
        if (cmp != 0)
            return cmp;

        cmp = Patch.CompareTo(other.Patch);
        if (cmp != 0)
            return cmp;

        bool thisIsStable = string.IsNullOrEmpty(PreRelease);
        bool otherIsStable = string.IsNullOrEmpty(other.PreRelease);

        if (thisIsStable && otherIsStable)
            return 0;
        if (thisIsStable)
            return 1;
        if (otherIsStable)
            return -1;

        return StringComparer.OrdinalIgnoreCase.Compare(PreRelease, other.PreRelease);
    }

    public override string ToString()
        => string.IsNullOrEmpty(PreRelease)
            ? $"{Major}.{Minor}.{Patch}"
            : $"{Major}.{Minor}.{Patch}-{PreRelease}";
}

public sealed record UpdateCheckResult(
    UpdateCheckStatus Status,
    SemanticVersion CurrentVersion,
    SemanticVersion? LatestVersion,
    string? LatestTagName,
    string? ReleaseUrl,
    string? ReleaseName,
    DateTimeOffset? PublishedAt,
    string? ErrorMessage)
{
    public bool IsUpdateAvailable => Status == UpdateCheckStatus.UpdateAvailable;
}
