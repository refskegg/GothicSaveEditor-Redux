using System;
using System.ComponentModel;
using System.IO;
using System.Windows;
using GSE.Desktop.ViewModels;

namespace GSE.Desktop.Views
{
    public partial class MainWindow
    {
        private readonly ShellViewModel _viewModel;
        private bool _startupFileHandled;

        public MainWindow()
        {
            InitializeComponent();
            _viewModel = new ShellViewModel();
            DataContext = _viewModel;

            Loaded += MainWindow_Loaded;
            Closing += MainWindow_Closing;
        }

        private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            if (_startupFileHandled) return;
            _startupFileHandled = true;

            var args = Environment.GetCommandLineArgs();
            if (args.Length >= 2)
            {
                var path = args[1];
                if (path.EndsWith("SAVEDAT.SAV", StringComparison.OrdinalIgnoreCase) && File.Exists(path))
                {
                    await _viewModel.SaveEditor.LoadSaveGameAsync(path);
                }
            }

            _ = _viewModel.StartBackgroundUpdateCheckAsync();
        }

        private void MainWindow_Closing(object? sender, CancelEventArgs e)
        {
            if (!_viewModel.SaveEditor.CanCloseSave)
                e.Cancel = true;
        }
    }
}
