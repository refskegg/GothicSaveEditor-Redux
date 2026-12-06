namespace GSE.Core.Vdf;

public sealed record VdfHeader(
    string Comment,
    string Signature,
    uint EntryCount,
    uint FileCount,
    uint Timestamp,
    uint DataSize,
    uint RootOffset,
    uint EntrySize);

public sealed record VdfEntry(
    string Name,
    string FullPath,
    bool IsDirectory,
    uint Offset,
    uint Size,
    uint Attributes);
