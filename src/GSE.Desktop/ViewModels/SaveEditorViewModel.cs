using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GSE.Core.Bridge;
using GSE.Core.Encoding;
using GSE.Desktop.Models;
using GSE.Desktop.Services;
using GSE.SaveGame.Filtering;
using GSE.SaveGame.Models;
using GSE.SaveGame.Readers;
using NLog;

namespace GSE.Desktop.ViewModels
{
    public sealed record FilterOption<T>(T Value, string DisplayName);

    public partial class SaveEditorViewModel : ObservableObject
    {
        private static readonly Logger Logger = LogManager.GetCurrentClassLogger();
        private readonly IGseEventBus _eventBus;
        private readonly IDaedalusQuestSymbolProvider? _questSymbolProvider;
        private SaveGameQuestContext _questContext = SaveGameQuestContext.Empty;

        private ListCollectionView _variablesView = new(Array.Empty<GothicVariable>());
        public ICollectionView VariablesView
        {
            get => _variablesView;
            private set => SetProperty(ref _variablesView, (ListCollectionView)value);
        }

        public ObservableCollection<Script> Scripts { get; } = new();

        public ObservableCollection<FilterOption<VariableCategoryFilter>> CategoryFilterOptions { get; } = new();
        public ObservableCollection<FilterOption<VariableValueFilter>> ValueFilterOptions { get; } = new();

        private VariableCategoryFilter _selectedCategory = VariableCategoryFilter.All;
        public FilterOption<VariableCategoryFilter>? SelectedCategoryFilter
        {
            get => FindOption(CategoryFilterOptions, _selectedCategory);
            set
            {
                if (value != null && _selectedCategory != value.Value)
                {
                    _selectedCategory = value.Value;
                    OnPropertyChanged();
                    NotifyQuestBannerChanged();
                    ApplyFiltersImmediate();
                }
            }
        }

        private VariableValueFilter _selectedValueFilter = VariableValueFilter.All;
        public FilterOption<VariableValueFilter>? SelectedValueFilter
        {
            get => FindOption(ValueFilterOptions, _selectedValueFilter);
            set
            {
                if (value != null && _selectedValueFilter != value.Value)
                {
                    _selectedValueFilter = value.Value;
                    OnPropertyChanged();
                    ApplyFiltersImmediate();
                }
            }
        }

        private GSE.SaveGame.Primitives.SaveGame? _openedSaveGame;
        public GSE.SaveGame.Primitives.SaveGame? OpenedSaveGame => _openedSaveGame;

        private int _modifiedCount;
        private int _dynamicInfoVersion;

        private VariableFilterCriteria _activeCriteria = new(string.Empty, VariableCategoryFilter.All, VariableValueFilter.All);
        private VariableGridComparer _activeComparer = new(VariableSortColumn.Name, descending: false);

        private CancellationTokenSource? _operationCts;
        private CancellationTokenSource? _searchCts;

        private bool IsSaveNull => _openedSaveGame == null;
        public bool IsSaveModified => _openedSaveGame != null && _modifiedCount > 0;
        public int ModifiedCount => _modifiedCount;
        public string ModifiedInfoLine => _modifiedCount > 0
            ? string.Format(ResourceServices.GetString("UnsavedChangesFormat"), _modifiedCount)
            : string.Empty;

        private bool _isBusy;
        public bool IsBusy
        {
            get => _isBusy;
            private set
            {
                if (SetProperty(ref _isBusy, value))
                {
                    NotifyCommandsCanExecuteChanged();
                }
            }
        }

        private double _progressValue;
        public double ProgressValue
        {
            get => _progressValue;
            private set => SetProperty(ref _progressValue, value);
        }

        private string _searchLine = string.Empty;
        public string SearchLine
        {
            get => _searchLine;
            set
            {
                if (SetProperty(ref _searchLine, value ?? string.Empty))
                {
                    _ = DebouncedSearchAsync(_searchLine);
                }
            }
        }

        private string _leftInfoLine = string.Empty;
        public string LeftInfoLine
        {
            get => _leftInfoLine;
            set => SetProperty(ref _leftInfoLine, value);
        }

        private string _rightInfoLine = string.Empty;
        public string RightInfoLine
        {
            get => _rightInfoLine;
            set => SetProperty(ref _rightInfoLine, value);
        }

        private GothicVariable? _selectedVariable;
        public GothicVariable? SelectedVariable
        {
            get => _selectedVariable;
            set => SetProperty(ref _selectedVariable, value);
        }

        public bool IsQuestCategorySelected => _selectedCategory == VariableCategoryFilter.Quests;
        public bool HasLoadedDaedalusScripts => _questSymbolProvider?.HasLoadedScripts == true;
        public bool ShowQuestHeuristicHintBanner => IsQuestCategorySelected && !HasLoadedDaedalusScripts;
        public bool ShowQuestSemanticActiveBanner => IsQuestCategorySelected && HasLoadedDaedalusScripts;
        public string QuestSemanticStatusText => HasLoadedDaedalusScripts
            ? string.Format(
                ResourceServices.GetString("SaveEditorQuestHintActiveFormat"),
                _questSymbolProvider!.QuestSymbolCount,
                Path.GetFileName(_questSymbolProvider.LoadedScriptsSource ?? string.Empty))
            : string.Empty;

        public event Action<GothicVariable>? ScrollToVariableRequested;

        public IRelayCommand<GothicVariable?> InspectInDaedalusCommand { get; private set; } = null!;
        public IRelayCommand<GothicVariable?> BacktrackInDaedalusCommand { get; private set; } = null!;
        public IRelayCommand<GothicVariable?> CopyVariableNameCommand { get; private set; } = null!;
        public IRelayCommand<GothicVariable?> RevertVariableCommand { get; private set; } = null!;
        public IRelayCommand LoadDaedalusScriptsForQuestsCommand { get; private set; } = null!;
        public IRelayCommand OpenDaedalusVisualizerCommand { get; private set; } = null!;

        public SaveEditorViewModel(
            IGseEventBus eventBus,
            IDaedalusQuestSymbolProvider? questSymbolProvider = null)
        {
            _eventBus = eventBus;
            _questSymbolProvider = questSymbolProvider;
            InitializeCommands();
            RefreshFilterLabels();
            _leftInfoLine = ResourceServices.GetString("Ready");

            _eventBus.Subscribe<FocusSaveVariableRequestEvent>(OnFocusSaveVariableRequested);
            _eventBus.Subscribe<ApplyVariableValueRequestEvent>(OnApplyVariableValueRequested);
            _eventBus.Subscribe<DaedalusQuestSymbolsChangedEvent>(OnDaedalusQuestSymbolsChanged);
        }

        private void OnFocusSaveVariableRequested(FocusSaveVariableRequestEvent evt)
        {
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher != null && !dispatcher.CheckAccess())
            {
                dispatcher.Invoke(() => OnFocusSaveVariableRequested(evt));
                return;
            }

            if (evt.SwitchToSaveEditor)
                _eventBus.Publish(new NavigateToWorkspaceEvent(WorkspaceTab.SaveEditor));

            if (_openedSaveGame == null)
                return;

            _selectedCategory = VariableCategoryFilter.All;
            OnPropertyChanged(nameof(SelectedCategoryFilter));
            NotifyQuestBannerChanged();
            _selectedValueFilter = VariableValueFilter.All;
            OnPropertyChanged(nameof(SelectedValueFilter));

            _searchCts?.Cancel();
            _searchLine = evt.VariableName;
            OnPropertyChanged(nameof(SearchLine));

            ApplyFiltersImmediate();

            GothicVariable? exactMatch = null;
            foreach (var v in _openedSaveGame.VariablesList)
            {
                if (string.Equals(v.FullName, evt.VariableName, StringComparison.OrdinalIgnoreCase))
                {
                    exactMatch = v;
                    break;
                }
            }

            if (exactMatch != null)
            {
                SelectedVariable = exactMatch;
                ScrollToVariableRequested?.Invoke(exactMatch);
            }
        }

        private void OnApplyVariableValueRequested(ApplyVariableValueRequestEvent evt)
        {
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher != null && !dispatcher.CheckAccess())
            {
                dispatcher.Invoke(() => OnApplyVariableValueRequested(evt));
                return;
            }

            if (_openedSaveGame == null)
                return;

            foreach (var v in _openedSaveGame.VariablesList)
            {
                if (string.Equals(v.FullName, evt.VariableName, StringComparison.OrdinalIgnoreCase))
                {
                    v.Value = evt.NewValue;
                    SetDynamicInfo("VariablesWereImported", setToPath: true);
                    break;
                }
            }
        }

        private void OnDaedalusQuestSymbolsChanged(DaedalusQuestSymbolsChangedEvent evt)
        {
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher != null && !dispatcher.CheckAccess())
            {
                dispatcher.Invoke(() => OnDaedalusQuestSymbolsChanged(evt));
                return;
            }

            OnPropertyChanged(nameof(HasLoadedDaedalusScripts));
            NotifyQuestBannerChanged();

            if (_openedSaveGame != null && _selectedCategory == VariableCategoryFilter.Quests)
            {
                _variablesView.Refresh();
                UpdateVarCount();
            }
        }

        private void NotifyQuestBannerChanged()
        {
            OnPropertyChanged(nameof(IsQuestCategorySelected));
            OnPropertyChanged(nameof(ShowQuestHeuristicHintBanner));
            OnPropertyChanged(nameof(ShowQuestSemanticActiveBanner));
            OnPropertyChanged(nameof(QuestSemanticStatusText));
        }

        public void RefreshFilterLabels()
        {
            CategoryFilterOptions.Clear();
            CategoryFilterOptions.Add(new FilterOption<VariableCategoryFilter>(VariableCategoryFilter.All, ResourceServices.GetString("FilterCategoryAll")));
            CategoryFilterOptions.Add(new FilterOption<VariableCategoryFilter>(VariableCategoryFilter.Quests, ResourceServices.GetString("FilterCategoryQuests")));
            CategoryFilterOptions.Add(new FilterOption<VariableCategoryFilter>(VariableCategoryFilter.Dialogs, ResourceServices.GetString("FilterCategoryDialogs")));
            CategoryFilterOptions.Add(new FilterOption<VariableCategoryFilter>(VariableCategoryFilter.DefeatedEnemies, ResourceServices.GetString("FilterCategoryDefeated")));
            CategoryFilterOptions.Add(new FilterOption<VariableCategoryFilter>(VariableCategoryFilter.ModifiedOnly, ResourceServices.GetString("FilterCategoryModified")));
            OnPropertyChanged(nameof(SelectedCategoryFilter));

            ValueFilterOptions.Clear();
            ValueFilterOptions.Add(new FilterOption<VariableValueFilter>(VariableValueFilter.All, ResourceServices.GetString("FilterValueAll")));
            ValueFilterOptions.Add(new FilterOption<VariableValueFilter>(VariableValueFilter.Zero, ResourceServices.GetString("FilterValueZero")));
            ValueFilterOptions.Add(new FilterOption<VariableValueFilter>(VariableValueFilter.One, ResourceServices.GetString("FilterValueOne")));
            ValueFilterOptions.Add(new FilterOption<VariableValueFilter>(VariableValueFilter.GreaterThanZero, ResourceServices.GetString("FilterValueGreaterThanZero")));
            OnPropertyChanged(nameof(SelectedValueFilter));

            OnPropertyChanged(nameof(ModifiedInfoLine));
            OnPropertyChanged(nameof(QuestSemanticStatusText));
            if (_openedSaveGame == null && !IsBusy)
                LeftInfoLine = ResourceServices.GetString("Ready");
            UpdateVarCount();
        }

        private static FilterOption<T>? FindOption<T>(ObservableCollection<FilterOption<T>> list, T value)
            where T : notnull
        {
            foreach (var item in list)
            {
                if (EqualityComparer<T>.Default.Equals(item.Value, value))
                    return item;
            }
            return list.Count > 0 ? list[0] : null;
        }

        public bool CanCloseSave =>
            !IsSaveModified ||
            MessageBox.Show(
                ResourceServices.GetString("SavegameWasModified"),
                ResourceServices.GetString("Warning"),
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning) == MessageBoxResult.Yes;

        private void SubscribeVariables(IReadOnlyList<GothicVariable> variables)
        {
            _modifiedCount = 0;
            foreach (var v in variables)
            {
                if (v.Modified) _modifiedCount++;
                v.PropertyChanged += OnVariablePropertyChanged;
            }
            NotifyModifiedChanged();
        }

        private void UnsubscribeVariables(IReadOnlyList<GothicVariable>? variables)
        {
            if (variables != null)
            {
                foreach (var v in variables)
                    v.PropertyChanged -= OnVariablePropertyChanged;
            }
            _modifiedCount = 0;
            NotifyModifiedChanged();
        }

        private void NotifyModifiedChanged()
        {
            OnPropertyChanged(nameof(IsSaveModified));
            OnPropertyChanged(nameof(ModifiedCount));
            OnPropertyChanged(nameof(ModifiedInfoLine));
            SaveCommand.NotifyCanExecuteChanged();
        }

        private void OnVariablePropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (sender is not GothicVariable v)
                return;

            if (e.PropertyName == nameof(GothicVariable.Modified))
            {
                var dispatcher = Application.Current?.Dispatcher;
                if (dispatcher != null && !dispatcher.CheckAccess())
                {
                    dispatcher.Invoke(() => UpdateModifiedCount(v.Modified));
                    return;
                }
                UpdateModifiedCount(v.Modified);
            }
            else if (e.PropertyName == nameof(GothicVariable.Value))
            {
                _eventBus.Publish(new ActiveSaveVariableChangedEvent(v.FullName, v.OriginalValue, v.Value));
            }
        }

        private void UpdateModifiedCount(bool isModified)
        {
            _modifiedCount += isModified ? 1 : -1;
            if (_modifiedCount < 0) _modifiedCount = 0;
            NotifyModifiedChanged();

            if (_selectedCategory == VariableCategoryFilter.ModifiedOnly)
                ApplyFiltersImmediate();
        }

        private void ClearWorkSpace()
        {
            try
            {
                _searchCts?.Cancel();
                UnsubscribeVariables(_openedSaveGame?.VariablesList);
                VariablesView = new ListCollectionView(Array.Empty<GothicVariable>());
                Scripts.Clear();
                _openedSaveGame = null;
                _questContext = SaveGameQuestContext.Empty;
                LeftInfoLine = ResourceServices.GetString("Ready");
                RightInfoLine = string.Empty;
                _searchLine = string.Empty;
                OnPropertyChanged(nameof(SearchLine));
                NotifyCommandsCanExecuteChanged();
                _eventBus.Publish(new ActiveSaveChangedEvent(null, 0));
            }
            catch (Exception ex)
            {
                Logger.Error(ex);
            }
        }

        public void UpdateVarCount()
        {
            if (_openedSaveGame == null)
            {
                RightInfoLine = string.Empty;
                return;
            }

            int currentVarCount = _variablesView.Count;
            int totalVarCount = _openedSaveGame.VariablesList.Count;
            string countStr = currentVarCount == totalVarCount
                ? $"{totalVarCount:N0}"
                : $"{currentVarCount:N0} / {totalVarCount:N0}";
            RightInfoLine = string.Format(ResourceServices.GetString("VariablesCountFormat"), countStr);
        }

        public void ApplySort(VariableSortColumn column, ListSortDirection direction)
        {
            _activeComparer = new VariableGridComparer(column, direction == ListSortDirection.Descending);
            if (_openedSaveGame != null)
            {
                _variablesView.CustomSort = _activeComparer;
            }
        }

        private void ApplyFiltersImmediate()
        {
            _searchCts?.Cancel();
            _activeCriteria = new VariableFilterCriteria(_searchLine, _selectedCategory, _selectedValueFilter);

            if (_openedSaveGame == null)
                return;

            _variablesView.Refresh();
            UpdateVarCount();
        }

        private async void SetDynamicInfo(string resourceKey, bool setToPath = false)
        {
            int version = ++_dynamicInfoVersion;
            string restoreText = setToPath && _openedSaveGame != null
                ? _openedSaveGame.FilePath
                : LeftInfoLine;

            LeftInfoLine = ResourceServices.GetString(resourceKey);
            await Task.Delay(Options.InfoLinePopUpTime);

            if (_dynamicInfoVersion == version)
            {
                LeftInfoLine = restoreText;
            }
        }

        public async Task LoadSaveGameAsync(string saveGamePath)
        {
            _operationCts?.Cancel();
            _operationCts = new CancellationTokenSource();
            var ct = _operationCts.Token;

            IsBusy = true;
            ProgressValue = 0;
            LeftInfoLine = ResourceServices.GetString("LoadingSaveGame");

            var progress = new Progress<double>(p => ProgressValue = p * 100.0);

            try
            {
                var encoding = EncodingHelper.GetEncoding(Options.CodePage);
                var (saveGame, questContext) = await Task.Run(() =>
                {
                    var sg = BinSafeReader.ReadSaveGame(saveGamePath, encoding, progress, ct);
                    var qCtx = SaveGameQuestContext.BuildFromVariables(sg.VariablesList);
                    return (sg, qCtx);
                }, ct);

                UnsubscribeVariables(_openedSaveGame?.VariablesList);
                _openedSaveGame = saveGame;
                _questContext = questContext;
                SubscribeVariables(saveGame.VariablesList);

                _searchLine = string.Empty;
                OnPropertyChanged(nameof(SearchLine));
                _activeCriteria = new VariableFilterCriteria(string.Empty, _selectedCategory, _selectedValueFilter);

                var view = new ListCollectionView(saveGame.VariablesList)
                {
                    CustomSort = _activeComparer,
                    Filter = obj => obj is GothicVariable v && VariableFilter.Matches(v, _activeCriteria, _questContext, _questSymbolProvider)
                };
                VariablesView = view;

                LeftInfoLine = saveGame.FilePath;
                UpdateVarCount();
                NotifyCommandsCanExecuteChanged();
                _eventBus.Publish(new ActiveSaveChangedEvent(saveGame.FilePath, saveGame.VariablesList.Count));
            }
            catch (OperationCanceledException)
            {
                ClearWorkSpace();
            }
            catch (Exception ex)
            {
                Logger.Error(ex);
                SetDynamicInfo("UnableToLoadSavegame");
                MessageBox.Show(ResourceServices.GetString("SaveIsBrokenText") + "\n" + ex.Message);
            }
            finally
            {
                IsBusy = false;
                ProgressValue = 0;
            }
        }

        private async Task DebouncedSearchAsync(string query)
        {
            _searchCts?.Cancel();
            var cts = new CancellationTokenSource();
            _searchCts = cts;
            var ct = cts.Token;

            if (_openedSaveGame == null)
                return;

            try
            {
                await Task.Delay(250, ct);
                ct.ThrowIfCancellationRequested();

                _activeCriteria = new VariableFilterCriteria(query, _selectedCategory, _selectedValueFilter);
                _variablesView.Refresh();
                UpdateVarCount();
            }
            catch (OperationCanceledException)
            {
                // Superseded by newer keystroke
            }
            catch (Exception ex)
            {
                Logger.Error(ex);
                MessageBox.Show(ResourceServices.GetString("UnableToSearch"));
            }
        }

        private void ExportVariablesTask(string path)
        {
            var saveGame = _openedSaveGame;
            if (saveGame == null) return;

            var encoding = EncodingHelper.GetEncoding(Options.CodePage);
            var writeText = new StringBuilder(saveGame.VariablesList.Count * 32);
            foreach (var variable in saveGame.VariablesList)
            {
                writeText.Append(variable.FullName).Append(" = ").AppendLine(variable.Value.ToString());
            }
            File.WriteAllText(path, writeText.ToString(), encoding);
        }
    }
}
