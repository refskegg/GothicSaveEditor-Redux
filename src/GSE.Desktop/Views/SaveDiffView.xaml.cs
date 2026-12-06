using System.Windows.Controls;
using GSE.Desktop.ViewModels;

namespace GSE.Desktop.Views
{
    public partial class SaveDiffView : UserControl
    {
        public SaveDiffView()
        {
            InitializeComponent();
        }

        private void DiffDataGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (DataContext is not SaveDiffViewModel vm)
                return;

            vm.SelectedItems.Clear();
            foreach (var item in DiffDataGrid.SelectedItems)
            {
                if (item is SaveDiffEntryItem entryItem)
                    vm.SelectedItems.Add(entryItem);
            }
        }
    }
}
