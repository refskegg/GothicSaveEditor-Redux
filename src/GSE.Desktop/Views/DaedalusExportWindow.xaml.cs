using System.Windows;
using GSE.Desktop.ViewModels;

namespace GSE.Desktop.Views
{
    public partial class DaedalusExportWindow : Window
    {
        public DaedalusExportWindow(DaedalusExportViewModel viewModel)
        {
            InitializeComponent();
            DataContext = viewModel;
            viewModel.Confirmed += () =>
            {
                DialogResult = true;
                Close();
            };
        }
    }
}
