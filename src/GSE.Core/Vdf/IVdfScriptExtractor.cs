namespace GSE.Core.Vdf;

public sealed record VdfExtractedFile(
    string ArchivePath,
    VdfEntry Entry,
    byte[] Data);

public interface IVdfScriptExtractor
{
    /// <summary>
    /// Sucht die primäre GOTHIC.DAT innerhalb einer .vdf/.mod-Datei (case-insensitive,
    /// bevorzugt Pfade unter _COMPILED/GOTHIC.DAT) und extrahiert deren Bytes in den Speicher.
    /// </summary>
    VdfExtractedFile? ExtractGothicDat(string archivePath, CancellationToken ct = default);

    /// <summary>
    /// Optional: Extrahiert OU.BIN oder OU.CSL aus derselben .vdf/.mod-Datei zur Anreicherung
    /// von Dialogtexten (AI_Output). Gibt null zurück, falls nicht vorhanden.
    /// </summary>
    VdfExtractedFile? ExtractOutputUnits(string archivePath, CancellationToken ct = default);
}
