using System.Windows;
using GSE.Desktop.ViewModels;

namespace GSE.Desktop.Views
{
    /// <summary>
    /// Interaction logic for SettingsWindow.xaml
    /// </summary>
    public partial class SettingsWindow : Window
    {
        public SettingsWindow()
        {
            InitializeComponent();
            SettingsViewModel settingsViewModel = new SettingsViewModel(this);
            DataContext = settingsViewModel;
        }
    }
}
