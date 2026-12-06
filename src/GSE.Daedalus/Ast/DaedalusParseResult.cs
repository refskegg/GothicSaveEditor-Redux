namespace GSE.Daedalus.Ast;

public enum DaedalusSourceKind
{
    SourceDirectory = 0,
    CompiledDat = 1,
    VdfArchive = 2
}

public sealed class DaedalusParseResult
{
    public DaedalusSourceKind SourceKind { get; init; } = DaedalusSourceKind.SourceDirectory;
    public required string RootDirectory { get; init; }
    public required int ParsedFileCount { get; init; }
    public required TimeSpan Elapsed { get; init; }
    public required IReadOnlyDictionary<string, DaedalusConstantDecl> Constants { get; init; }
    public required IReadOnlyDictionary<string, DaedalusVariableDecl> Variables { get; init; }
    public required IReadOnlyDictionary<string, DaedalusFunctionDecl> Functions { get; init; }
    public required IReadOnlyDictionary<string, DaedalusDialogInfo> Dialogs { get; init; }
    public required IReadOnlyDictionary<string, DaedalusNpcInfo> Npcs { get; init; }
    public required IReadOnlyDictionary<string, DaedalusItemInfo> Items { get; init; }
    public required IReadOnlyDictionary<string, DaedalusLogTopic> LogTopics { get; init; }
    public required IReadOnlyList<DaedalusParseDiagnostic> Diagnostics { get; init; }

    /// <summary>
    /// Bleibt bei SourceKind == SourceDirectory null; wird bei CompiledDat / VdfArchive
    /// befüllt, um vollständigen .d-Export und präzise Code-Vorschau zu ermöglichen.
    /// </summary>
    public Binary.DaedalusBinaryScript? BinaryScript { get; init; }

    /// <summary>
    /// Optionale OU.CSL / OU.BIN Untertitel-Map (AI_Output Key -> gesprochener Text).
    /// </summary>
    public IReadOnlyDictionary<string, string>? OutputUnitTexts { get; init; }
}
