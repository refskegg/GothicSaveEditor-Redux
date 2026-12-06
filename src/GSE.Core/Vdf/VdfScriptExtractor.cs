namespace GSE.Core.Vdf;

public sealed class VdfScriptExtractor : IVdfScriptExtractor
{
    private readonly IVdfReader _vdfReader;

    public VdfScriptExtractor(IVdfReader? vdfReader = null)
    {
        _vdfReader = vdfReader ?? new VdfReader();
    }

    public VdfExtractedFile? ExtractGothicDat(string archivePath, CancellationToken ct = default)
    {
        IReadOnlyList<VdfEntry> entries = _vdfReader.ListEntries(archivePath, ct);

        VdfEntry? best = entries
            .Where(e => !e.IsDirectory && string.Equals(e.Name, "GOTHIC.DAT", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(e => e.FullPath.Contains("_COMPILED", StringComparison.OrdinalIgnoreCase))
            .ThenBy(e => e.FullPath, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();

        if (best is null)
            return null;

        byte[] data = _vdfReader.ExtractEntry(archivePath, best);
        return new VdfExtractedFile(archivePath, best, data);
    }

    public VdfExtractedFile? ExtractOutputUnits(string archivePath, CancellationToken ct = default)
    {
        IReadOnlyList<VdfEntry> entries = _vdfReader.ListEntries(archivePath, ct);

        VdfEntry? best = entries
            .Where(e => !e.IsDirectory &&
                        (string.Equals(e.Name, "OU.CSL", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(e.Name, "OU.BIN", StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(e => string.Equals(e.Name, "OU.CSL", StringComparison.OrdinalIgnoreCase))
            .ThenBy(e => e.FullPath, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();

        if (best is null)
            return null;

        byte[] data = _vdfReader.ExtractEntry(archivePath, best);
        return new VdfExtractedFile(archivePath, best, data);
    }
}
