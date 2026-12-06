using System.Windows;
using GSE.Desktop.ViewModels;

namespace GSE.Desktop.Views
{
    public partial class AboutWindow
    {
        public AboutWindow()
            : this(new AboutViewModel())
        {
        }

        public AboutWindow(AboutViewModel viewModel)
        {
            InitializeComponent();
            DataContext = viewModel;
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
