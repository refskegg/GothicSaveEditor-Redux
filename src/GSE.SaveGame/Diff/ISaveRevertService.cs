namespace GSE.SaveGame.Diff;

public interface ISaveRevertService
{
    /// <summary>
    /// Wendet 1-Klick-Revert (ValueA) auf ein geladenes SaveGame im Speicher an (für Live-Editor).
    /// </summary>
    RevertResult RevertInMemory(
        Primitives.SaveGame targetSave,
        IEnumerable<SaveDiffEntry> entriesToRevert);

    /// <summary>
    /// Wendet 1-Klick-Revert direkt auf Datei B auf der Festplatte an
    /// (inkl. Pflicht-Backup über BackupService + atomarem SaveDatWriter).
    /// </summary>
    Task<RevertResult> RevertToDiskAsync(
        string targetSavePath,
        IEnumerable<SaveDiffEntry> entriesToRevert,
        int codePage = 1252,
        bool createBackup = true,
        int maxBackups = 10,
        string? backupsRootOverride = null,
        IProgress<double>? progress = null,
        CancellationToken ct = default);
}
