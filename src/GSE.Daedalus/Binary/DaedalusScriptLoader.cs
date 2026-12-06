using GSE.Core.Encoding;
using GSE.Core.Vdf;
using GSE.Daedalus.Ast;
using GSE.Daedalus.Parser;

namespace GSE.Daedalus.Binary;

public sealed class DaedalusScriptLoader : IDaedalusScriptLoader
{
    private readonly IDaedalusParser _parser;
    private readonly IGothicDatReader _datReader;
    private readonly IDaedalusBinaryDecompiler _decompiler;
    private readonly IVdfScriptExtractor _vdfExtractor;
    private readonly OutputUnitsReader _ouReader = new();

    public DaedalusScriptLoader(
        IDaedalusParser? parser = null,
        IGothicDatReader? datReader = null,
        IDaedalusBinaryDecompiler? decompiler = null,
        IVdfScriptExtractor? vdfExtractor = null)
    {
        _parser = parser ?? new DaedalusParser();
        _datReader = datReader ?? new GothicDatReader();
        _decompiler = decompiler ?? new GothicDatDecompiler();
        _vdfExtractor = vdfExtractor ?? new VdfScriptExtractor();
    }

    public async Task<DaedalusParseResult> LoadAsync(
        string sourcePath,
        ZenGinCodePage codePage = ZenGinCodePage.Windows1252,
        IProgress<DaedalusParseProgress>? progress = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);

        if (Directory.Exists(sourcePath))
            return await _parser.ParseDirectoryAsync(sourcePath, codePage, progress, ct).ConfigureAwait(false);

        if (!File.Exists(sourcePath))
            throw new FileNotFoundException($"Script source not found: '{sourcePath}'.", sourcePath);

        string ext = Path.GetExtension(sourcePath);
        if (ext.Equals(".dat", StringComparison.OrdinalIgnoreCase))
        {
            return await Task.Run(() =>
            {
                DaedalusBinaryScript binaryScript = _datReader.ReadFile(sourcePath, codePage, ct);
                IReadOnlyDictionary<string, string>? ouTexts = TryLoadSiblingOutputUnits(sourcePath, codePage);
                return _decompiler.Decompile(binaryScript, DaedalusSourceKind.CompiledDat, ouTexts, progress, ct);
            }, ct).ConfigureAwait(false);
        }

        if (ext.Equals(".mod", StringComparison.OrdinalIgnoreCase) ||
            ext.Equals(".vdf", StringComparison.OrdinalIgnoreCase))
        {
            return await Task.Run(() =>
            {
                VdfExtractedFile? datFile = _vdfExtractor.ExtractGothicDat(sourcePath, ct);
                if (datFile is null)
                    throw new InvalidDataException($"No GOTHIC.DAT was found inside '{Path.GetFileName(sourcePath)}'.");

                IReadOnlyDictionary<string, string>? ouTexts = null;
                VdfExtractedFile? ouFile = _vdfExtractor.ExtractOutputUnits(sourcePath, ct);
                if (ouFile is not null)
                    ouTexts = _ouReader.TryRead(ouFile.Data, ouFile.Entry.Name, codePage);

                string sourceName = $"{Path.GetFileName(sourcePath)}::{datFile.Entry.FullPath}";
                DaedalusBinaryScript binaryScript = _datReader.Read(datFile.Data, sourceName, codePage, ct);
                return _decompiler.Decompile(binaryScript, DaedalusSourceKind.VdfArchive, ouTexts, progress, ct);
            }, ct).ConfigureAwait(false);
        }

        throw new NotSupportedException($"Unsupported Daedalus script source extension: '{ext}'.");
    }

    private IReadOnlyDictionary<string, string>? TryLoadSiblingOutputUnits(string datPath, ZenGinCodePage codePage)
    {
        string? dir = Path.GetDirectoryName(datPath);
        if (string.IsNullOrEmpty(dir))
            return null;

        string cslPath = Path.Combine(dir, "OU.CSL");
        if (File.Exists(cslPath))
            return _ouReader.TryRead(File.ReadAllBytes(cslPath), "OU.CSL", codePage);

        string binPath = Path.Combine(dir, "OU.BIN");
        if (File.Exists(binPath))
            return _ouReader.TryRead(File.ReadAllBytes(binPath), "OU.BIN", codePage);

        return null;
    }
}
