using System.Security.Cryptography;
using GSE.SaveGame.Diff;
using GSE.SaveGame.Models;
using GSE.SaveGame.Readers;
using GSE.SaveGame.Writers;

namespace GSE.Tests.SaveGame;

public class SaveRevertServiceTests : IDisposable
{
    private readonly string _tempDir;

    public SaveRevertServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "GSE_RevertTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    [Fact]
    public void RevertInMemory_ResetsModifiedFlag_AndSkipsAddedOrRemoved()
    {
        var v1 = new GothicVariable("MIS_A", 10, 2); // current value in B
        var saveB = new GSE.SaveGame.Primitives.SaveGame("B.sav", new List<GothicVariable> { v1 });

        var entries = new[]
        {
            new SaveDiffEntry("MIS_A", "MIS_A", null, DiffChangeKind.Modified, DiffVariableCategory.Quest, 1, 2, 1, 10, 10),
            new SaveDiffEntry("ONLY_B", "ONLY_B", null, DiffChangeKind.Added, DiffVariableCategory.Other, null, 5, null, null, 20)
        };

        var svc = new SaveRevertService();
        var res = svc.RevertInMemory(saveB, entries);

        Assert.Equal(1, res.RevertedCount);
        Assert.Equal(1, res.SkippedCount);
        Assert.Equal(1, v1.Value);
        Assert.True(v1.Modified);

        // Reverting back to OriginalValue (2) clears Modified
        v1.Revert();
        Assert.False(v1.Modified);
    }

    [Fact]
    public async Task RevertToDiskAsync_RestoresOriginalSha256_AndCreatesBackup()
    {
        var root = SnapshotTests.FindRepoRoot();
        if (root == null) return;

        string origPath = Path.Combine(root, "TestData", "Odyssee_TestSave", "SAVEDAT.SAV");
        if (!File.Exists(origPath)) return;

        string slotDir = Path.Combine(_tempDir, "Saves_Odyssee", "savegame1");
        Directory.CreateDirectory(slotDir);
        string targetPath = Path.Combine(slotDir, "SAVEDAT.SAV");
        File.Copy(origPath, targetPath);

        byte[] origSha = SHA256.HashData(File.ReadAllBytes(targetPath));

        // Modify first variable on disk
        var saveA = BinSafeReader.ReadSaveGame(origPath);
        var saveB = BinSafeReader.ReadSaveGame(targetPath);
        saveB.VariablesList[0].Value = saveB.VariablesList[0].Value + 42;
        SaveDatWriter.Save(saveB);

        Assert.NotEqual(origSha, SHA256.HashData(File.ReadAllBytes(targetPath)));

        var diffEngine = new SaveDiffEngine();
        var diff = await diffEngine.CompareAsync(saveA, BinSafeReader.ReadSaveGame(targetPath));
        Assert.NotEmpty(diff.Entries);

        string backupsRoot = Path.Combine(_tempDir, "Backups");
        var revertSvc = new SaveRevertService();
        var revertRes = await revertSvc.RevertToDiskAsync(
            targetPath,
            diff.Entries,
            createBackup: true,
            backupsRootOverride: backupsRoot);

        Assert.True(revertRes.RevertedCount >= 1);
        Assert.NotNull(revertRes.BackupDirectoryPath);
        Assert.True(Directory.Exists(revertRes.BackupDirectoryPath));

        byte[] restoredSha = SHA256.HashData(File.ReadAllBytes(targetPath));
        Assert.Equal(origSha, restoredSha);
    }
}
