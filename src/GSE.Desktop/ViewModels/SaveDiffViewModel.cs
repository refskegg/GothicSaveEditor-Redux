using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GSE.Core.Bridge;
using GSE.Desktop.Services;
using GSE.SaveGame.Diff;
using Microsoft.Win32;
using NLog;

namespace GSE.Desktop.ViewModels
{
    public sealed class SaveDiffEntryItem
    {
        public SaveDiffEntry Entry { get; }

        public string FullName => Entry.FullName;
        public string VariableName => Entry.VariableName;
        public DiffChangeKind Kind => Entry.Kind;
        public DiffVariableCategory Category => Entry.Category;
        public string ValueADisplay => Entry.ValueA?.ToString() ?? "—";
        public string ValueBDisplay => Entry.ValueB?.ToString() ?? "—";
        public string DeltaDisplay => Entry.Delta switch
        {
            > 0 => $"+{Entry.Delta.Value}",
            < 0 => Entry.Delta.Value.ToString(),
            0 => "0",
            null => "—"
        };
        public bool CanRevertToA => Entry.CanRevertToA;

        public SaveDiffEntryItem(SaveDiffEntry entry) => Entry = entry;
    }

    public sealed class SaveDiffArrayGroupItem
    {
        public SaveDiffArrayGroup Group { get; }
        public string VariableName => Group.VariableName;
        public int ChangedCount => Group.ChangedCount;
        public string HeaderText => $"{Group.VariableName} ({Group.ChangedCount})";
        public IReadOnlyList<SaveDiffEntryItem> Items { get; }

        public SaveDiffArrayGroupItem(SaveDiffArrayGroup group)
        {
            Group = group;
            Items = group.ChangedElements.Select(e => new SaveDiffEntryItem(e)).ToList();
        }
    }

    public sealed class SaveDiffViewModel : ObservableObject
    {
        private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

        private readonly IGseEventBus _eventBus;
        private readonly ISaveVariableStateProvider _saveStateProvider;
        private readonly SaveEditorViewModel _saveEditor;
        private readonly ISaveDiffEngine _diffEngine;
        private readonly ISaveRevertService _revertService = new SaveRevertService();

        private CancellationTokenSource? _compareCts;
        private CancellationTokenSource? _searchCts;
        private SaveDiffResult? _lastResult;

        private string _pathA = string.Empty;
        public string PathA
        {
            get => _pathA;
            set
            {
                if (SetProperty(ref _pathA, value ?? string.Empty))
                    CompareCommand.NotifyCanExecuteChanged();
            }
        }

        private string _pathB = string.Empty;
        public string PathB
        {
            get => _pathB;
            set
            {
                if (SetProperty(ref _pathB, value ?? string.Empty))
                    CompareCommand.NotifyCanExecuteChanged();
            }
        }

        public bool HasActiveSave => _saveStateProvider.HasActiveSave;

        private bool _isBusy;
        public bool IsBusy
        {
            get => _isBusy;
            private set
            {
                if (SetProperty(ref _isBusy, value))
                {
                    CompareCommand.NotifyCanExecuteChanged();
                    ExportDiffCommand.NotifyCanExecuteChanged();
                    CancelCommand.NotifyCanExecuteChanged();
                }
            }
        }

        private double _progressValue;
        public double ProgressValue
        {
            get => _progressValue;
            private set => SetProperty(ref _progressValue, value);
        }

        private string _leftInfoLine = string.Empty;
        public string LeftInfoLine
        {
            get => _leftInfoLine;
            private set => SetProperty(ref _leftInfoLine, value);
        }

        private string _rightInfoLine = string.Empty;
        public string RightInfoLine
        {
            get => _rightInfoLine;
            private set => SetProperty(ref _rightInfoLine, value);
        }

        private string _searchLine = string.Empty;
        public string SearchLine
        {
            get => _searchLine;
            set
            {
                if (SetProperty(ref _searchLine, value ?? string.Empty))
                    _ = DebouncedSearchAsync(_searchLine);
            }
        }

        public ObservableCollection<FilterOption<DiffVariableCategory?>> CategoryFilterOptions { get; } = new();
        private DiffVariableCategory? _selectedCategory = null;
        public FilterOption<DiffVariableCategory?>? SelectedCategoryFilter
        {
            get => CategoryFilterOptions.FirstOrDefault(o => o.Value == _selectedCategory) ?? CategoryFilterOptions.FirstOrDefault();
            set
            {
                if (value != null && _selectedCategory != value.Value)
                {
                    _selectedCategory = value.Value;
                    OnPropertyChanged();
                    RefreshViewFilters();
                }
            }
        }

        public ObservableCollection<FilterOption<DiffChangeKind?>> KindFilterOptions { get; } = new();
        private DiffChangeKind? _selectedKind = null;
        public FilterOption<DiffChangeKind?>? SelectedKindFilter
        {
            get => KindFilterOptions.FirstOrDefault(o => o.Value == _selectedKind) ?? KindFilterOptions.FirstOrDefault();
            set
            {
                if (value != null && _selectedKind != value.Value)
                {
                    _selectedKind = value.Value;
                    OnPropertyChanged();
                    RefreshViewFilters();
                }
            }
        }

        private bool _ignoreDefaultNoise = Options.DiffIgnoreDefaultNoise;
        public bool IgnoreDefaultNoise
        {
            get => _ignoreDefaultNoise;
            set
            {
                if (SetProperty(ref _ignoreDefaultNoise, value))
                    Options.DiffIgnoreDefaultNoise = value;
            }
        }

        private bool _groupArrays;
        public bool GroupArrays
        {
            get => _groupArrays;
            set => SetProperty(ref _groupArrays, value);
        }

        private string _customRegexText = Options.DiffCustomNoisePatterns;
        public string CustomRegexText
        {
            get => _customRegexText;
            set
            {
                if (SetProperty(ref _customRegexText, value ?? string.Empty))
                {
                    Options.DiffCustomNoisePatterns = _customRegexText;
                    ValidateCustomRegexes();
                }
            }
        }

        private string _customRegexError = string.Empty;
        public string CustomRegexError
        {
            get => _customRegexError;
            private set
            {
                if (SetProperty(ref _customRegexError, value))
                    OnPropertyChanged(nameof(HasCustomRegexError));
            }
        }

        public bool HasCustomRegexError => !string.IsNullOrEmpty(_customRegexError);

        private ListCollectionView _entriesView = new(Array.Empty<SaveDiffEntryItem>());
        public ICollectionView EntriesView
        {
            get => _entriesView;
            private set => SetProperty(ref _entriesView, (ListCollectionView)value);
        }

        public ObservableCollection<SaveDiffArrayGroupItem> ArrayGroups { get; } = new();

        public ObservableCollection<SaveDiffEntryItem> SelectedItems { get; } = new();
        public bool HasSelection => SelectedItems.Count > 0;
        public bool HasResult => _lastResult != null;

        public IRelayCommand BrowseACommand { get; }
        public IRelayCommand BrowseBCommand { get; }
        public IRelayCommand UseActiveSaveForACommand { get; }
        public IRelayCommand UseActiveSaveForBCommand { get; }
        public IRelayCommand SwapABCommand { get; }
        public IAsyncRelayCommand CompareCommand { get; }
        public IAsyncRelayCommand ExportDiffCommand { get; }
        public IRelayCommand CancelCommand { get; }
        public IAsyncRelayCommand<SaveDiffEntryItem?> RevertEntryCommand { get; }
        public IAsyncRelayCommand<SaveDiffArrayGroupItem?> RevertArrayGroupCommand { get; }
        public IAsyncRelayCommand RevertSelectedCommand { get; }
        public IRelayCommand<SaveDiffEntryItem?> OpenInEditorCommand { get; }
        public IRelayCommand<SaveDiffEntryItem?> InspectInDaedalusCommand { get; }
        public IRelayCommand<SaveDiffEntryItem?> BacktrackInDaedalusCommand { get; }
        public IRelayCommand<SaveDiffEntryItem?> CopyNameCommand { get; }

        public SaveDiffViewModel(
            IGseEventBus eventBus,
            ISaveVariableStateProvider saveStateProvider,
            SaveEditorViewModel saveEditor,
            IDaedalusQuestSymbolProvider? questSymbolProvider = null)
        {
            _eventBus = eventBus;
            _saveStateProvider = saveStateProvider;
            _saveEditor = saveEditor;
            _diffEngine = new SaveDiffEngine(questSymbolProvider);

            BrowseACommand = new RelayCommand(() => { var p = FileService.ImportSave(); if (!string.IsNullOrWhiteSpace(p)) PathA = p; });
            BrowseBCommand = new RelayCommand(() => { var p = FileService.ImportSave(); if (!string.IsNullOrWhiteSpace(p)) PathB = p; });

            UseActiveSaveForACommand = new RelayCommand(
                () => { if (_saveStateProvider.ActiveSaveFilePath != null) PathA = _saveStateProvider.ActiveSaveFilePath; },
                () => HasActiveSave);

            UseActiveSaveForBCommand = new RelayCommand(
                () => { if (_saveStateProvider.ActiveSaveFilePath != null) PathB = _saveStateProvider.ActiveSaveFilePath; },
                () => HasActiveSave);

            SwapABCommand = new RelayCommand(() => (PathA, PathB) = (PathB, PathA));

            CompareCommand = new AsyncRelayCommand(
                ExecuteCompareAsync,
                () => !IsBusy && File.Exists(PathA) && File.Exists(PathB));

            ExportDiffCommand = new AsyncRelayCommand(
                ExecuteExportAsync,
                () => !IsBusy && _lastResult != null);

            CancelCommand = new RelayCommand(() => _compareCts?.Cancel(), () => IsBusy);

            RevertEntryCommand = new AsyncRelayCommand<SaveDiffEntryItem?>(async item =>
            {
                if (item != null && item.CanRevertToA)
                    await ExecuteRevertAsync(new[] { item.Entry });
            });

            RevertArrayGroupCommand = new AsyncRelayCommand<SaveDiffArrayGroupItem?>(async group =>
            {
                if (group != null)
                {
                    var revertible = group.Items.Where(i => i.CanRevertToA).Select(i => i.Entry).ToList();
                    if (revertible.Count > 0)
                        await ExecuteRevertAsync(revertible);
                }
            });

            RevertSelectedCommand = new AsyncRelayCommand(async () =>
            {
                var revertible = SelectedItems.Where(i => i.CanRevertToA).Select(i => i.Entry).ToList();
                if (revertible.Count > 0)
                    await ExecuteRevertAsync(revertible);
            });

            OpenInEditorCommand = new RelayCommand<SaveDiffEntryItem?>(item =>
            {
                if (item != null)
                    _eventBus.Publish(new FocusSaveVariableRequestEvent(item.FullName, SwitchToSaveEditor: true));
            });

            InspectInDaedalusCommand = new RelayCommand<SaveDiffEntryItem?>(item =>
            {
                if (item != null)
                    _eventBus.Publish(new InspectInDaedalusRequestEvent(item.VariableName, SwitchToVisualizer: true));
            });

            BacktrackInDaedalusCommand = new RelayCommand<SaveDiffEntryItem?>(item =>
            {
                if (item != null && !string.IsNullOrWhiteSpace(item.VariableName))
                    _eventBus.Publish(new BacktrackVariableRequestEvent(item.VariableName, SwitchToVisualizer: true));
            });

            CopyNameCommand = new RelayCommand<SaveDiffEntryItem?>(item =>
            {
                if (item != null)
                    Clipboard.SetText(item.FullName);
            });

            SelectedItems.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasSelection));

            _eventBus.Subscribe<ActiveSaveChangedEvent>(_ =>
            {
                OnPropertyChanged(nameof(HasActiveSave));
                UseActiveSaveForACommand.NotifyCanExecuteChanged();
                UseActiveSaveForBCommand.NotifyCanExecuteChanged();
            });

            _eventBus.Subscribe<LanguageChangedEvent>(_ => RefreshLabels());

            RefreshLabels();
            ValidateCustomRegexes();
            _leftInfoLine = ResourceServices.GetString("DiffReadyHint");
        }

        public void RefreshLabels()
        {
            CategoryFilterOptions.Clear();
            CategoryFilterOptions.Add(new FilterOption<DiffVariableCategory?>(null, ResourceServices.GetString("DiffFilterCategoryAll")));
            CategoryFilterOptions.Add(new FilterOption<DiffVariableCategory?>(DiffVariableCategory.Quest, ResourceServices.GetString("DiffFilterCategoryQuest")));
            CategoryFilterOptions.Add(new FilterOption<DiffVariableCategory?>(DiffVariableCategory.Dialog, ResourceServices.GetString("DiffFilterCategoryDialog")));
            CategoryFilterOptions.Add(new FilterOption<DiffVariableCategory?>(DiffVariableCategory.DefeatedEnemy, ResourceServices.GetString("DiffFilterCategoryDefeated")));
            CategoryFilterOptions.Add(new FilterOption<DiffVariableCategory?>(DiffVariableCategory.AiVar, ResourceServices.GetString("DiffFilterCategoryAiVar")));
            OnPropertyChanged(nameof(SelectedCategoryFilter));

            KindFilterOptions.Clear();
            KindFilterOptions.Add(new FilterOption<DiffChangeKind?>(null, ResourceServices.GetString("DiffFilterKindAll")));
            KindFilterOptions.Add(new FilterOption<DiffChangeKind?>(DiffChangeKind.Modified, ResourceServices.GetString("DiffFilterKindModified")));
            KindFilterOptions.Add(new FilterOption<DiffChangeKind?>(DiffChangeKind.Added, ResourceServices.GetString("DiffFilterKindAdded")));
            KindFilterOptions.Add(new FilterOption<DiffChangeKind?>(DiffChangeKind.Removed, ResourceServices.GetString("DiffFilterKindRemoved")));
            OnPropertyChanged(nameof(SelectedKindFilter));

            if (_lastResult == null && !IsBusy)
                LeftInfoLine = ResourceServices.GetString("DiffReadyHint");
            else
                UpdateSummaryLines();
        }

        private void ValidateCustomRegexes()
        {
            foreach (var line in CustomRegexText.Split('\n'))
            {
                var trimmed = line.Trim();
                if (string.IsNullOrEmpty(trimmed)) continue;
                if (!_diffEngine.ValidateRegexPattern(trimmed, out var err))
                {
                    CustomRegexError = $"{ResourceServices.GetString("DiffCustomRegexInvalid")} {err}";
                    return;
                }
            }
            CustomRegexError = string.Empty;
        }

        private DiffNoiseFilterConfig BuildConfig()
        {
            var custom = CustomRegexText
                .Split('\n')
                .Select(l => l.Trim())
                .Where(l => !string.IsNullOrEmpty(l))
                .ToArray();

            return new DiffNoiseFilterConfig
            {
                EnableDefaultNoiseFilters = IgnoreDefaultNoise,
                IncludeAddedAndRemoved = true,
                GroupArrayElements = GroupArrays,
                CustomIgnoreRegexPatterns = custom
            };
        }

        private async Task ExecuteCompareAsync()
        {
            _compareCts?.Cancel();
            _compareCts = new CancellationTokenSource();
            var ct = _compareCts.Token;

            IsBusy = true;
            ProgressValue = 0;
            LeftInfoLine = ResourceServices.GetString("DiffComparing");

            var progress = new Progress<double>(p => ProgressValue = p * 100.0);

            try
            {
                var config = BuildConfig();
                var result = await _diffEngine.CompareFilesAsync(PathA, PathB, Options.CodePage, config, progress, ct);
                _lastResult = result;
                OnPropertyChanged(nameof(HasResult));
                ExportDiffCommand.NotifyCanExecuteChanged();

                var items = result.Entries.Select(e => new SaveDiffEntryItem(e)).ToList();
                var view = new ListCollectionView(items)
                {
                    Filter = FilterItem
                };
                EntriesView = view;

                ArrayGroups.Clear();
                foreach (var g in result.ArrayGroups)
                    ArrayGroups.Add(new SaveDiffArrayGroupItem(g));

                UpdateSummaryLines();
            }
            catch (OperationCanceledException)
            {
                LeftInfoLine = ResourceServices.GetString("DiffReadyHint");
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "SaveDiff comparison failed");
                MessageBox.Show(ResourceServices.GetString("SaveIsBrokenText") + "\n" + ex.Message);
                LeftInfoLine = ResourceServices.GetString("DiffReadyHint");
            }
            finally
            {
                IsBusy = false;
                ProgressValue = 0;
            }
        }

        private bool FilterItem(object obj)
        {
            if (obj is not SaveDiffEntryItem item) return false;
            if (_selectedCategory.HasValue && item.Category != _selectedCategory.Value) return false;
            if (_selectedKind.HasValue && item.Kind != _selectedKind.Value) return false;

            if (!string.IsNullOrWhiteSpace(_searchLine))
            {
                if (!item.FullName.Contains(_searchLine.Trim(), StringComparison.OrdinalIgnoreCase))
                    return false;
            }
            return true;
        }

        private void RefreshViewFilters()
        {
            _entriesView.Refresh();
            UpdateSummaryLines();
        }

        private async Task DebouncedSearchAsync(string query)
        {
            _searchCts?.Cancel();
            var cts = new CancellationTokenSource();
            _searchCts = cts;

            if (_lastResult == null) return;

            try
            {
                await Task.Delay(250, cts.Token);
                cts.Token.ThrowIfCancellationRequested();
                _entriesView.Refresh();
                UpdateSummaryLines();
            }
            catch (OperationCanceledException) { }
        }

        private void UpdateSummaryLines()
        {
            if (_lastResult == null)
            {
                RightInfoLine = string.Empty;
                return;
            }

            LeftInfoLine = string.Format(
                ResourceServices.GetString("DiffSummaryFormat"),
                _lastResult.Entries.Count,
                _lastResult.FilteredNoiseCount);

            RightInfoLine = string.Format(
                ResourceServices.GetString("VariablesCountFormat"),
                $"{_entriesView.Count:N0} / {_lastResult.Entries.Count:N0}");
        }

        private async Task ExecuteRevertAsync(IReadOnlyList<SaveDiffEntry> entries)
        {
            bool isTargetActiveSave = _saveEditor.OpenedSaveGame != null &&
                !string.IsNullOrWhiteSpace(PathB) &&
                string.Equals(
                    Path.GetFullPath(_saveEditor.OpenedSaveGame.FilePath),
                    Path.GetFullPath(PathB),
                    StringComparison.OrdinalIgnoreCase);

            string prompt = isTargetActiveSave
                ? string.Format(ResourceServices.GetString("DiffRevertInMemoryPrompt"), entries.Count)
                : string.Format(ResourceServices.GetString("DiffRevertToDiskPrompt"), entries.Count);

            if (MessageBox.Show(
                    prompt,
                    ResourceServices.GetString("DiffRevertPromptTitle"),
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question) != MessageBoxResult.Yes)
            {
                return;
            }

            IsBusy = true;
            try
            {
                RevertResult res;
                if (isTargetActiveSave && _saveEditor.OpenedSaveGame != null)
                {
                    res = _revertService.RevertInMemory(_saveEditor.OpenedSaveGame, entries);
                }
                else
                {
                    res = await _revertService.RevertToDiskAsync(
                        PathB,
                        entries,
                        codePage: Options.CodePage,
                        createBackup: Options.KeepBackups,
                        maxBackups: Options.MaxBackups);
                }

                MessageBox.Show(
                    string.Format(ResourceServices.GetString("DiffRevertSuccessFormat"), res.RevertedCount),
                    ResourceServices.GetString("GSETitle"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);

                if (!isTargetActiveSave && File.Exists(PathA) && File.Exists(PathB))
                    await ExecuteCompareAsync();
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "Revert failed");
                MessageBox.Show(ResourceServices.GetString("UnableToSaveSavegame") + "\n" + ex.Message);
            }
            finally
            {
                IsBusy = false;
            }
        }

        private async Task ExecuteExportAsync()
        {
            if (_lastResult == null) return;

            var dlg = new SaveFileDialog
            {
                Filter = "CSV Files|*.csv|Text Files|*.txt",
                DefaultExt = "csv",
                FileName = "save_diff"
            };

            if (dlg.ShowDialog() != true)
                return;

            bool isCsv = dlg.FileName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase);
            var sb = new StringBuilder();
            if (isCsv)
                sb.AppendLine("Kind,Category,Variable,ValueA,ValueB,Delta");

            foreach (SaveDiffEntryItem item in _entriesView)
            {
                if (isCsv)
                {
                    sb.Append(item.Kind).Append(',')
                      .Append(item.Category).Append(',')
                      .Append('"').Append(item.FullName.Replace("\"", "\"\"")).Append("\",")
                      .Append(item.ValueADisplay).Append(',')
                      .Append(item.ValueBDisplay).Append(',')
                      .AppendLine(item.DeltaDisplay);
                }
                else
                {
                    sb.Append('[').Append(item.Kind).Append("] ")
                      .Append(item.FullName)
                      .Append(" : A=").Append(item.ValueADisplay)
                      .Append(" -> B=").Append(item.ValueBDisplay)
                      .Append(" (").Append(item.DeltaDisplay).AppendLine(")");
                }
            }

            await File.WriteAllTextAsync(dlg.FileName, sb.ToString(), Encoding.UTF8);
            LeftInfoLine = ResourceServices.GetString("DiffExportSuccess");
        }
    }
}
