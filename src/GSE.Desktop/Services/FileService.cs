using System;
using System.IO;
using GSE.Desktop.Services;
using Microsoft.Win32;

namespace GSE.Desktop.Services
{
    public static class FileService
    {
        private const string FileName = "SAVEDAT";
        private const string DefaultExt = "SAVEDAT";
        private const string Filter = "Gothic Savegames|SAVEDAT.SAV";

        public static string? PickGothicFolder()
        {
            var dialog = new OpenFolderDialog
            {
                InitialDirectory = Directory.Exists(Options.GamePath) ? Options.GamePath : null
            };

            return dialog.ShowDialog() == true ? dialog.FolderName : null;
        }

        public static string? PickScriptsFolder()
        {
            string? initial = Directory.Exists(Options.DefaultScriptsPath)
                ? Options.DefaultScriptsPath
                : (Directory.Exists(Options.GamePath) ? Options.GamePath : null);

            var dialog = new OpenFolderDialog
            {
                InitialDirectory = initial
            };

            return dialog.ShowDialog() == true ? dialog.FolderName : null;
        }

        public static string? PickDaedalusBinaryOrArchive()
        {
            string? compiledDir = !string.IsNullOrWhiteSpace(Options.GamePath)
                ? Path.Combine(Options.GamePath, "_work", "Data", "Scripts", "_compiled")
                : null;

            string? initial = !string.IsNullOrWhiteSpace(compiledDir) && Directory.Exists(compiledDir)
                ? compiledDir
                : (Directory.Exists(Options.GamePath) ? Options.GamePath : null);

            var dialog = new OpenFileDialog
            {
                InitialDirectory = initial,
                Filter = "Gothic Scripts (*.dat;*.mod;*.vdf)|*.dat;*.mod;*.vdf|Compiled Scripts (*.dat)|*.dat|Gothic Archives (*.mod;*.vdf)|*.mod;*.vdf",
                RestoreDirectory = true
            };

            return dialog.ShowDialog() == true ? dialog.FileName : null;
        }

        public static string? PickExportFolder()
        {
            string? initial = Directory.Exists(Options.DefaultScriptsPath)
                ? Options.DefaultScriptsPath
                : (Directory.Exists(Options.GamePath) ? Options.GamePath : null);

            var dialog = new OpenFolderDialog
            {
                InitialDirectory = initial
            };

            return dialog.ShowDialog() == true ? dialog.FolderName : null;
        }

        public static string? ImportSave()
        {
            var openFileDialog = new OpenFileDialog
            {
                InitialDirectory = Directory.Exists(Options.GamePath) ? Options.GamePath : null,
                FileName = FileName,
                DefaultExt = DefaultExt,
                Filter = Filter,
                RestoreDirectory = true
            };
            return openFileDialog.ShowDialog() == true ? openFileDialog.FileName : null;
        }

        public static string? ExportSave()
        {
            var saveFileDialog = new SaveFileDialog
            {
                InitialDirectory = Directory.Exists(Options.GamePath) ? Options.GamePath : null,
                FileName = FileName,
                DefaultExt = DefaultExt,
                Filter = Filter,
                RestoreDirectory = true
            };
            return saveFileDialog.ShowDialog() == true ? saveFileDialog.FileName : null;
        }

        public static string? ExportVariables()
        {
            var saveFileDialog = new SaveFileDialog
            {
                InitialDirectory = Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory),
                DefaultExt = "txt",
                Filter = "Text Files|*.txt",
                RestoreDirectory = false
            };
            return saveFileDialog.ShowDialog() == true ? saveFileDialog.FileName : null;
        }
    }
}
