using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using GSE.Desktop.ViewModels;
using GSE.SaveGame.Filtering;
using GSE.SaveGame.Models;

namespace GSE.Desktop.Views
{
    public partial class SaveEditorView : UserControl
    {
        private SaveEditorViewModel? _subscribedVm;

        public SaveEditorView()
        {
            InitializeComponent();
            DataContextChanged += OnDataContextChanged;
        }

        private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (_subscribedVm != null)
                _subscribedVm.ScrollToVariableRequested -= OnScrollToVariableRequested;

            _subscribedVm = DataContext as SaveEditorViewModel;
            if (_subscribedVm != null)
                _subscribedVm.ScrollToVariableRequested += OnScrollToVariableRequested;
        }

        private void OnScrollToVariableRequested(GothicVariable variable)
        {
            VariablesDataGrid.ScrollIntoView(variable);
        }

        private void VariablesDataGrid_Sorting(object sender, DataGridSortingEventArgs e)
        {
            if (DataContext is not SaveEditorViewModel viewModel)
                return;

            e.Handled = true;

            var nextDirection = e.Column.SortDirection == ListSortDirection.Ascending
                ? ListSortDirection.Descending
                : ListSortDirection.Ascending;

            foreach (var col in VariablesDataGrid.Columns)
                col.SortDirection = null;

            e.Column.SortDirection = nextDirection;

            var sortCol = string.Equals(e.Column.SortMemberPath, "Value", StringComparison.Ordinal)
                ? VariableSortColumn.Value
                : VariableSortColumn.Name;

            viewModel.ApplySort(sortCol, nextDirection);
        }
    }
}
