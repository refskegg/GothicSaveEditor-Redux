namespace GSE.SaveGame.Diff;

public enum DiffChangeKind
{
    Modified,
    Added,    // Nur in Save B vorhanden
    Removed   // Nur in Save A vorhanden
}

public enum DiffVariableCategory
{
    Other,
    Quest,         // MIS_*
    Dialog,        // DIA_*
    DefeatedEnemy, // *_ISDEAD
    AiVar          // aivar / AIV_* / Array-Variablen
}

public sealed record SaveDiffEntry(
    string FullName,
    string VariableName,
    int? ArrayIndex,
    DiffChangeKind Kind,
    DiffVariableCategory Category,
    int? ValueA,
    int? ValueB,
    long? Delta,
    int? PositionInA,
    int? PositionInB)
{
    public bool IsArrayElement => ArrayIndex.HasValue;
    public bool CanRevertToA => Kind == DiffChangeKind.Modified && ValueA.HasValue;
}

public sealed record SaveDiffArrayGroup(
    string VariableName,
    DiffVariableCategory Category,
    int TotalElementsA,
    int TotalElementsB,
    IReadOnlyList<SaveDiffEntry> ChangedElements)
{
    public int ChangedCount => ChangedElements.Count;
}

public sealed record DiffNoiseFilterConfig
{
    public bool EnableDefaultNoiseFilters { get; init; } = true;
    public bool IncludeAddedAndRemoved { get; init; } = true;
    public bool GroupArrayElements { get; init; } = false;
    public IReadOnlyList<string> CustomIgnoreRegexPatterns { get; init; } = Array.Empty<string>();

    /// <summary>
    /// Kuratierte Standard-Regex-Muster zum Ausblenden von Engine-/Zeit-/Mod-Rauschen.
    /// </summary>
    public static IReadOnlyList<string> DefaultNoiseRegexPatterns { get; } = new[]
    {
        @"^(DAY|HOUR|MINUTE|SECOND|GAMETIME|PLAYTIME|CURRENT_DAY|WLD_TIME)$",
        @".*(_TIMER|_TIMESTAMP|_LASTTIME|_NEXTTIME|_TICK)$",
        @"^(ZUTILS_|VOB_LOCATOR_|AUTO_QUICK_LOOT_|HOTBAR_|XP_BAR_|NINJA_)",
        @"^AIV_LASTFIGHTCOMMENT(\[\d+\])?$"
    };
}

public sealed record SaveDiffResult(
    string PathA,
    string PathB,
    int TotalVariablesA,
    int TotalVariablesB,
    int TotalRawDifferences,
    int FilteredNoiseCount,
    int ModifiedCount,
    int AddedCount,
    int RemovedCount,
    IReadOnlyList<SaveDiffEntry> Entries,
    IReadOnlyList<SaveDiffArrayGroup> ArrayGroups,
    TimeSpan Elapsed);

public sealed record RevertResult(
    int RevertedCount,
    int SkippedCount,
    IReadOnlyList<string> SkippedVariableNames,
    string? BackupDirectoryPath);
