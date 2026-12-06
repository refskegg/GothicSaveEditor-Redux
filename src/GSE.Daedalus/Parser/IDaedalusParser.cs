using GSE.Core.Encoding;
using GSE.Daedalus.Ast;

namespace GSE.Daedalus.Parser;

public interface IDaedalusParser
{
    Task<DaedalusParseResult> ParseDirectoryAsync(
        string rootDirectory,
        ZenGinCodePage fallbackCodePage = ZenGinCodePage.Windows1252,
        IProgress<DaedalusParseProgress>? progress = null,
        CancellationToken ct = default);

    DaedalusParseResult ParseSourceTexts(
        IReadOnlyDictionary<string, string> virtualFiles,
        CancellationToken ct = default);
}
