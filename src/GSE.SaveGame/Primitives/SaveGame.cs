using GSE.SaveGame.Models;

namespace GSE.SaveGame.Primitives;

public enum SaveArchiveFormat
{
    BinSafe,
    GenericAscii
}

public sealed class SaveGame
{
    public string FilePath { get; }
    public List<GothicVariable> VariablesList { get; }
    public long FileLength { get; set; }
    public byte[] FileSha256 { get; set; }
    public SaveArchiveFormat Format { get; }

    public SaveGame(
        string filePath,
        List<GothicVariable> varList,
        long fileLength = 0,
        byte[]? fileSha256 = null,
        SaveArchiveFormat format = SaveArchiveFormat.BinSafe)
    {
        FilePath = filePath;
        VariablesList = varList;
        FileLength = fileLength;
        FileSha256 = fileSha256 ?? [];
        Format = format;
    }
}
