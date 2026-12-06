using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using GSE.Daedalus.Graph;
using GSE.Daedalus.Search;
using GSE.Desktop.ViewModels;

namespace GSE.Desktop.Views
{
    public partial class DaedalusVisualizerView : UserControl
    {
        private DaedalusVisualizerViewModel? _subscribedVm;

        public DaedalusVisualizerView()
        {
            InitializeComponent();
            DataContextChanged += OnDataContextChanged;
        }

        private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (_subscribedVm != null)
            {
                _subscribedVm.FitToViewRequested -= OnFitToViewRequested;
                _subscribedVm.CenterOnNodeRequested -= OnCenterOnNodeRequested;
                _subscribedVm.PropertyChanged -= OnViewModelPropertyChanged;
            }

            _subscribedVm = DataContext as DaedalusVisualizerViewModel;
            if (_subscribedVm != null)
            {
                _subscribedVm.FitToViewRequested += OnFitToViewRequested;
                _subscribedVm.CenterOnNodeRequested += OnCenterOnNodeRequested;
                _subscribedVm.PropertyChanged += OnViewModelPropertyChanged;
                ApplyCodePreviewRowState(_subscribedVm.IsCodePreviewVisible);
            }
        }

        private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(DaedalusVisualizerViewModel.IsCodePreviewVisible) && _subscribedVm != null)
            {
                ApplyCodePreviewRowState(_subscribedVm.IsCodePreviewVisible);
            }
        }

        private void ApplyCodePreviewRowState(bool visible)
        {
            CodePreviewRow.Height = visible ? new GridLength(235) : new GridLength(0);
            CodePreviewRow.MinHeight = visible ? 150 : 0;
        }

        private void OnFitToViewRequested()
        {
            Dispatcher.BeginInvoke(() => GraphCanvas.FitToView(), DispatcherPriority.Loaded);
        }

        private void OnCenterOnNodeRequested(string nodeId)
        {
            Dispatcher.BeginInvoke(() => GraphCanvas.CenterAndZoomOnNode(nodeId), DispatcherPriority.Loaded);
        }

        private void UserControl_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
            {
                if (GlobalSearchBox.IsEnabled)
                {
                    GlobalSearchBox.Focus();
                    GlobalSearchBox.SelectAll();
                    e.Handled = true;
                }
            }
        }

        private void GlobalSearchBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (DataContext is not DaedalusVisualizerViewModel vm)
                return;

            switch (e.Key)
            {
                case Key.Down:
                    if (vm.GlobalSearchResults.Count > 0)
                    {
                        vm.IsGlobalSearchOpen = true;
                        int next = GlobalSearchResultsList.SelectedIndex + 1;
                        if (next >= vm.GlobalSearchResults.Count) next = 0;
                        GlobalSearchResultsList.SelectedIndex = next;
                        GlobalSearchResultsList.ScrollIntoView(GlobalSearchResultsList.SelectedItem);
                        e.Handled = true;
                    }
                    break;

                case Key.Up:
                    if (vm.GlobalSearchResults.Count > 0)
                    {
                        vm.IsGlobalSearchOpen = true;
                        int prev = GlobalSearchResultsList.SelectedIndex - 1;
                        if (prev < 0) prev = vm.GlobalSearchResults.Count - 1;
                        GlobalSearchResultsList.SelectedIndex = prev;
                        GlobalSearchResultsList.ScrollIntoView(GlobalSearchResultsList.SelectedItem);
                        e.Handled = true;
                    }
                    break;

                case Key.Enter:
                    if (vm.SelectedGlobalSearchHit != null)
                    {
                        vm.SelectGlobalSearchHitCommand.Execute(vm.SelectedGlobalSearchHit);
                        e.Handled = true;
                    }
                    else if (vm.GlobalSearchResults.Count > 0)
                    {
                        vm.SelectGlobalSearchHitCommand.Execute(vm.GlobalSearchResults[0]);
                        e.Handled = true;
                    }
                    break;

                case Key.Escape:
                    vm.IsGlobalSearchOpen = false;
                    e.Handled = true;
                    break;
            }
        }

        private void GlobalSearchResultsList_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (DataContext is DaedalusVisualizerViewModel vm &&
                GlobalSearchResultsList.SelectedItem is DaedalusSearchHit hit)
            {
                vm.SelectGlobalSearchHitCommand.Execute(hit);
            }
        }

        private void GraphCanvas_NodeSelected(DaedalusGraphNode node)
        {
            if (DataContext is DaedalusVisualizerViewModel vm)
                vm.SelectedNode = node;
        }

        private void GraphCanvas_NodeDoubleClicked(DaedalusGraphNode node)
        {
            if (DataContext is DaedalusVisualizerViewModel vm)
                vm.FocusAndCenterNode(node.Id);
        }

        private void GraphCanvas_NodeBacktrackRequested(DaedalusGraphNode node)
        {
            if (DataContext is DaedalusVisualizerViewModel vm && !string.IsNullOrWhiteSpace(node.LinkedSaveVariableName))
                vm.BacktrackVariable(node.LinkedSaveVariableName);
        }

        private void GraphCanvas_NodeCodePreviewRequested(DaedalusGraphNode node)
        {
            if (DataContext is DaedalusVisualizerViewModel vm)
                vm.ShowCodePreviewForNode(node);
        }

        private void GraphCanvas_NodeOpenInSaveEditorRequested(DaedalusGraphNode node)
        {
            if (DataContext is DaedalusVisualizerViewModel vm && !string.IsNullOrWhiteSpace(node.LinkedSaveVariableName))
                vm.OpenVariableInSaveEditorCommand.Execute(node.LinkedSaveVariableName);
        }

        private void ZoomOut_Click(object sender, RoutedEventArgs e) => GraphCanvas.ZoomOut();
        private void ZoomReset_Click(object sender, RoutedEventArgs e) => GraphCanvas.ResetZoom();
        private void ZoomFit_Click(object sender, RoutedEventArgs e) => GraphCanvas.FitToView();
        private void ZoomIn_Click(object sender, RoutedEventArgs e) => GraphCanvas.ZoomIn();
    }
}
