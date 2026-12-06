using GSE.SaveGame.Models;

namespace GSE.SaveGame.Readers;

public interface ISaveGameReader
{
    Primitives.SaveGame Read(
        string path,
        System.Text.Encoding? encoding = null,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default);

    List<GothicVariable> ParseBytes(
        ReadOnlySpan<byte> data,
        System.Text.Encoding? encoding = null,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default);
}
