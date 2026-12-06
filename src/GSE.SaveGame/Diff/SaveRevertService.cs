using GSE.Core.Encoding;
using GSE.SaveGame.Models;
using GSE.SaveGame.Readers;
using GSE.SaveGame.Services;
using GSE.SaveGame.Writers;

namespace GSE.SaveGame.Diff;

public sealed class SaveRevertService : ISaveRevertService
{
    public RevertResult RevertInMemory(
        Primitives.SaveGame targetSave,
        IEnumerable<SaveDiffEntry> entriesToRevert)
    {
        ArgumentNullException.ThrowIfNull(targetSave);
        ArgumentNullException.ThrowIfNull(entriesToRevert);

        var lookup = new Dictionary<string, GothicVariable>(targetSave.VariablesList.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var v in targetSave.VariablesList)
        {
            lookup.TryAdd(v.FullName, v);
        }

        int revertedCount = 0;
        var skipped = new List<string>();

        foreach (var entry in entriesToRevert)
        {
            if (!entry.CanRevertToA || !entry.ValueA.HasValue)
            {
                skipped.Add(entry.FullName);
                continue;
            }

            if (lookup.TryGetValue(entry.FullName, out var variable))
            {
                variable.Value = entry.ValueA.Value;
                revertedCount++;
            }
            else
            {
                skipped.Add(entry.FullName);
            }
        }

        return new RevertResult(
            RevertedCount: revertedCount,
            SkippedCount: skipped.Count,
            SkippedVariableNames: skipped,
            BackupDirectoryPath: null);
    }

    public async Task<RevertResult> RevertToDiskAsync(
        string targetSavePath,
        IEnumerable<SaveDiffEntry> entriesToRevert,
        int codePage = 1252,
        bool createBackup = true,
        int maxBackups = 10,
        string? backupsRootOverride = null,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(targetSavePath);
        ArgumentNullException.ThrowIfNull(entriesToRevert);

        var entryList = entriesToRevert as IReadOnlyList<SaveDiffEntry> ?? entriesToRevert.ToList();

        return await Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report(0.1);

            var encoding = EncodingHelper.GetEncoding(codePage);
            var saveGame = BinSafeReader.ReadSaveGame(targetSavePath, encoding, cancellationToken: ct);
            progress?.Report(0.4);

            var inMemoryResult = RevertInMemory(saveGame, entryList);
            if (inMemoryResult.RevertedCount == 0)
            {
                progress?.Report(1.0);
                return inMemoryResult;
            }

            string? backupDir = null;
            if (createBackup)
            {
                backupDir = BackupService.MakeBackup(targetSavePath, maxBackups, backupsRootOverride);
            }
            progress?.Report(0.6);

            SaveDatWriter.Save(
                saveGame,
                progress: progress is null ? null : new Progress<double>(p => progress.Report(0.6 + p * 0.4)));

            return inMemoryResult with { BackupDirectoryPath = backupDir };
        }, ct).ConfigureAwait(false);
    }
}
