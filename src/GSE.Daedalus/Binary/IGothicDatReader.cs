using GSE.Core.Encoding;

namespace GSE.Daedalus.Binary;

public interface IGothicDatReader
{
    DaedalusBinaryScript Read(
        ReadOnlySpan<byte> data,
        string sourceName,
        ZenGinCodePage codePage = ZenGinCodePage.Windows1252,
        CancellationToken ct = default);

    DaedalusBinaryScript ReadFile(
        string datFilePath,
        ZenGinCodePage codePage = ZenGinCodePage.Windows1252,
        CancellationToken ct = default);
}
