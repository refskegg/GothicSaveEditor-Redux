using System.Linq;
using System.Windows;
using GSE.Desktop.ViewModels;
using GSE.Desktop.Views;

namespace GSE.Desktop.Services
{
    public static class WindowsService
    {
        public static bool IsWindowOpen<T>(string name = "") where T : Window
        {
            return string.IsNullOrEmpty(name)
                ? Application.Current.Windows.OfType<T>().Any()
                : Application.Current.Windows.OfType<T>().Any(w => w.Name.Equals(name));
        }

        public static void OpenSettings()
        {
            if (IsWindowOpen<SettingsWindow>())
                return;
            var sw = new SettingsWindow
            {
                Owner = Application.Current.MainWindow
            };
            sw.ShowDialog();
        }

        public static void OpenAbout(ShellViewModel? shellViewModel = null)
        {
            if (IsWindowOpen<AboutWindow>())
                return;
            using var vm = new AboutViewModel(shellViewModel);
            var aw = new AboutWindow(vm)
            {
                Owner = Application.Current.MainWindow
            };
            aw.ShowDialog();
        }

        public static bool OpenDaedalusExport(DaedalusExportViewModel viewModel)
        {
            var win = new DaedalusExportWindow(viewModel)
            {
                Owner = Application.Current.MainWindow
            };
            return win.ShowDialog() == true;
        }
    }
}
