namespace GSE.SaveGame.Services;

public interface IBackupService
{
    string MakeBackup(string saveDatPath, int? maxBackups = null, string? backupsRootOverride = null);
}
