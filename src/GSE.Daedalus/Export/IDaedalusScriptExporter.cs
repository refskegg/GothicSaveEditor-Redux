using GSE.Daedalus.Binary;

namespace GSE.Daedalus.Export;

public interface IDaedalusScriptExporter
{
    Task<DaedalusExportResult> ExportAsync(
        DaedalusBinaryScript binaryScript,
        DaedalusExportOptions options,
        IReadOnlyDictionary<string, string>? outputUnitTexts = null,
        IProgress<DaedalusExportProgress>? progress = null,
        CancellationToken ct = default);
}
