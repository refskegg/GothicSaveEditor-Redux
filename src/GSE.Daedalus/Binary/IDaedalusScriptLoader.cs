using GSE.Core.Encoding;
using GSE.Daedalus.Ast;

namespace GSE.Daedalus.Binary;

public interface IDaedalusScriptLoader
{
    /// <summary>
    /// Einheitlicher Einstiegspunkt für .d-Verzeichnisse, kompilierte GOTHIC.DAT-Dateien
    /// sowie .mod/.vdf-Archive mit eingebetteter GOTHIC.DAT (und optional OU.BIN/OU.CSL).
    /// </summary>
    Task<DaedalusParseResult> LoadAsync(
        string sourcePath,
        ZenGinCodePage codePage = ZenGinCodePage.Windows1252,
        IProgress<DaedalusParseProgress>? progress = null,
        CancellationToken ct = default);
}
