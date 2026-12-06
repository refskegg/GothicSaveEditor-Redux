namespace GSE.SaveGame.Writers;

public interface ISaveGameWriter
{
    void Save(
        Primitives.SaveGame saveGame,
        string? destinationPath = null,
        IProgress<double>? progress = null,
        bool resetModifiedFlags = true);
}
