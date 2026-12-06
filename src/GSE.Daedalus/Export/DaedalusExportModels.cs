namespace GSE.Daedalus.Export;

public enum DaedalusExportEncoding
{
    Windows1252 = 1252, // Western / Deutsch / Englisch (Standard Gothic)
    Windows1250 = 1250, // Central European / Polnisch
    Windows1251 = 1251, // Cyrillic / Russisch
    Utf8 = 65001        // UTF-8 (ohne BOM, für moderne Editoren)
}

public sealed record DaedalusExportOptions(
    string OutputDirectory,
    DaedalusExportEncoding Encoding = DaedalusExportEncoding.Windows1252,
    bool GenerateGothicSrc = true,
    bool GroupDialogsByNpc = true,
    bool IncludeExternalsReference = true);

public sealed record DaedalusExportProgress(
    int WrittenFiles,
    int TotalFiles,
    string CurrentRelativePath)
{
    public double Ratio => TotalFiles <= 0 ? 0.0 : (double)WrittenFiles / TotalFiles;
}

public sealed record DaedalusExportResult(
    string OutputDirectory,
    int FilesWritten,
    int ExportedConstants,
    int ExportedVariables,
    int ExportedClasses,
    int ExportedPrototypes,
    int ExportedInstances,
    int ExportedFunctions,
    string? GothicSrcPath,
    TimeSpan Elapsed);
