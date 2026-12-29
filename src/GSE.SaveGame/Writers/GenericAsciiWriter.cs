using System.Globalization;
using System.Text;
using GSE.SaveGame.Models;

namespace GSE.SaveGame.Writers;

/// <summary>
/// Atomic, integrity-checked stream-patching writer for ZenGin zCArchiverGeneric ASCII SAVEDAT.SAV.
/// </summary>
public sealed class GenericAsciiWriter : ISaveGameWriter
{
    public void Save(
        Primitives.SaveGame saveGame,
        string? destinationPath = null,
        IProgress<double>? progress = null,
        bool resetModifiedFlags = true)
    {
        string sourcePath = saveGame.FilePath;
        string targetPath = string.IsNullOrWhiteSpace(destinationPath) ? sourcePath : destinationPath;
        bool isInPlace = string.Equals(
            Path.GetFullPath(sourcePath),
            Path.GetFullPath(targetPath),
            StringComparison.OrdinalIgnoreCase);

        if (!File.Exists(sourcePath))
            throw new FileNotFoundException("Source savegame file not found.", sourcePath);

        if (saveGame.FileLength > 0 && saveGame.FileSha256.Length == 32)
        {
            var info = new FileInfo(sourcePath);
            if (info.Length != saveGame.FileLength)
                throw new IOException("The savegame file size changed on disk since it was loaded.");

            byte[] currentHash = SaveDatWriter.ComputeSha256(sourcePath);
            if (!currentHash.AsSpan().SequenceEqual(saveGame.FileSha256))
                throw new IOException("The savegame file contents changed on disk since it was loaded.");
        }

        var modifiedVars = saveGame.VariablesList
            .Where(v => v.Modified)
            .OrderBy(v => v.Position)
            .ToList();

        string? targetDir = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrEmpty(targetDir))
            Directory.CreateDirectory(targetDir);

        string tempPath = targetPath + "." + Guid.NewGuid().ToString("N") + ".tmp";

        try
        {
            progress?.Report(0.1);

            if (modifiedVars.Count == 0)
            {
                File.Copy(sourcePath, tempPath, overwrite: true);
            }
            else
            {
                byte[] sourceBytes = File.ReadAllBytes(sourcePath);
                var shifts = new List<(int OldPos, int Delta)>(modifiedVars.Count);

                using (var outFs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    int cursor = 0;
                    int total = modifiedVars.Count;

                    for (int i = 0; i < total; i++)
                    {
                        GothicVariable variable = modifiedVars[i];
                        int valStart = variable.Position;

                        if (valStart < cursor || valStart >= sourceBytes.Length)
                            throw new InvalidDataException(
                                $"Variable '{variable.FullName}' position {valStart} is invalid or overlapping.");

                        int valEnd = valStart;
                        while (valEnd < sourceBytes.Length
                               && sourceBytes[valEnd] != (byte)'\r'
                               && sourceBytes[valEnd] != (byte)'\n'
                               && sourceBytes[valEnd] != (byte)' '
                               && sourceBytes[valEnd] != (byte)'\t')
                        {
                            valEnd++;
                        }

                        int unchangedLen = valStart - cursor;
                        if (unchangedLen > 0)
                            outFs.Write(sourceBytes, cursor, unchangedLen);

                        string newText = variable.Value.ToString(CultureInfo.InvariantCulture);
                        byte[] newBytes = Encoding.ASCII.GetBytes(newText);
                        outFs.Write(newBytes, 0, newBytes.Length);

                        int delta = newBytes.Length - (valEnd - valStart);
                        if (delta != 0)
                            shifts.Add((valStart, delta));

                        cursor = valEnd;

                        if ((i & 63) == 0)
                            progress?.Report(0.2 + 0.6 * (i + 1) / total);
                    }

                    if (cursor < sourceBytes.Length)
                        outFs.Write(sourceBytes, cursor, sourceBytes.Length - cursor);

                    outFs.Flush(flushToDisk: true);
                }

                if (isInPlace && shifts.Count > 0)
                {
                    foreach (var variable in saveGame.VariablesList)
                    {
                        int cumulativeShift = 0;
                        for (int i = 0; i < shifts.Count; i++)
                        {
                            if (shifts[i].OldPos < variable.Position)
                                cumulativeShift += shifts[i].Delta;
                            else
                                break;
                        }

                        if (cumulativeShift != 0)
                            variable.Position += cumulativeShift;
                    }
                }
            }

            progress?.Report(0.9);

            if (File.Exists(targetPath))
            {
                File.Replace(tempPath, targetPath, destinationBackupFileName: null, ignoreMetadataErrors: true);
            }
            else
            {
                File.Move(tempPath, targetPath);
            }

            if (isInPlace)
            {
                if (resetModifiedFlags)
                {
                    foreach (var variable in modifiedVars)
                        variable.SetUnModified();
                }

                var updatedInfo = new FileInfo(targetPath);
                saveGame.FileLength = updatedInfo.Length;
                saveGame.FileSha256 = SaveDatWriter.ComputeSha256(targetPath);
            }

            progress?.Report(1.0);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try { File.Delete(tempPath); }
                catch { /* best effort cleanup */ }
            }
        }
    }
}