namespace GSE.SaveGame.Diff;

public interface ISaveDiffEngine
{
    Task<SaveDiffResult> CompareAsync(
        Primitives.SaveGame saveA,
        Primitives.SaveGame saveB,
        DiffNoiseFilterConfig? config = null,
        IProgress<double>? progress = null,
        CancellationToken ct = default);

    Task<SaveDiffResult> CompareFilesAsync(
        string pathA,
        string pathB,
        int codePage = 1252,
        DiffNoiseFilterConfig? config = null,
        IProgress<double>? progress = null,
        CancellationToken ct = default);

    bool ValidateRegexPattern(string pattern, out string? errorMessage);
}
