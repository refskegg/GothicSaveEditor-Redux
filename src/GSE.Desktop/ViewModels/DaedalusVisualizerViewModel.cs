using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GSE.Core.Bridge;
using GSE.Core.Encoding;
using GSE.Daedalus.Analysis;
using GSE.Daedalus.Ast;
using GSE.Daedalus.Binary;
using GSE.Daedalus.Export;
using GSE.Daedalus.Graph;
using GSE.Daedalus.Layout;
using GSE.Daedalus.Preview;
using GSE.Daedalus.Search;
using GSE.Desktop.Bridge;
using GSE.Desktop.Services;
using NLog;

namespace GSE.Desktop.ViewModels
{
    public sealed record DaedalusExplorerEntry(
        string NodeId,
        DaedalusNodeKind Kind,
        string DisplayName,
        string? Subtitle);

    public sealed record LiveCodeVariableItem(
        string VariableName,
        string ValueDisplay,
        bool ExistsInSave,
        string StatusKey);

    public sealed record DaedalusBacktrackItem(
        string DisplayTitle,
        string Subtitle,
        string ExpressionSummary,
        string LocationDisplay,
        DaedalusVariableReference Reference);

    public sealed class DaedalusVisualizerViewModel : ObservableObject
    {
        private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

        private readonly IGseEventBus _eventBus;
        private readonly ISaveVariableStateProvider _saveStateProvider;
        private readonly DaedalusQuestSymbolBridge? _questSymbolBridge;
        private readonly IDaedalusScriptLoader _scriptLoader = new DaedalusScriptLoader();
        private readonly IDaedalusLiveStateEvaluator _liveEvaluator = new DaedalusLiveStateEvaluator();
        private readonly IDaedalusGraphBuilder _graphBuilder = new DaedalusGraphBuilder();
        private readonly IDaedalusGraphLayoutEngine _layoutEngine = new LayeredGraphLayoutEngine();
        private readonly IDaedalusSearchIndexBuilder _searchIndexBuilder = new DaedalusSearchIndexBuilder();
        private readonly IDaedalusVariableReferenceIndexBuilder _referenceIndexBuilder = new DaedalusVariableReferenceIndexBuilder();
        private readonly IDaedalusCodePreviewService _codePreviewService = new DaedalusCodePreviewService();
        private readonly IDaedalusScriptExporter _scriptExporter = new DaedalusScriptExporter();

        private DaedalusParseResult? _parseResult;
        private DaedalusGraph? _fullGraph;
        private IDaedalusSearchIndex? _searchIndex;
        private IReadOnlySet<string> _detectedQuestVariables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private IDaedalusVariableReferenceIndex? _referenceIndex;
        private CancellationTokenSource? _loadCts;
        private CancellationTokenSource? _searchCts;
        private CancellationTokenSource? _globalSearchCts;
        private string? _pendingInspectSymbol;
        private string? _pendingBacktrackVariable;
        private string? _activeStandaloneFunction;

        public ISaveVariableStateProvider SaveStateProvider => _saveStateProvider;

        private string _scriptsFolderPath = Options.DefaultScriptsPath;
        public string ScriptsFolderPath
        {
            get => _scriptsFolderPath;
            set
            {
                if (SetProperty(ref _scriptsFolderPath, value ?? string.Empty))
                    OnPropertyChanged(nameof(ScriptsFolderDisplay));
            }
        }

        public string ScriptsFolderDisplay => string.IsNullOrWhiteSpace(_scriptsFolderPath)
            ? ResourceServices.GetString("DaedalusNoFolderLoaded")
            : _scriptsFolderPath;

        public bool IsLoaded => _fullGraph != null;
        public DaedalusGraph? FullGraph => _fullGraph;
        public bool IsLiveLegendVisible => IsLoaded && LiveOverlayEnabled && _saveStateProvider.HasActiveSave;

        private bool _liveOverlayEnabled = true;
        public bool LiveOverlayEnabled
        {
            get => _liveOverlayEnabled;
            set
            {
                if (SetProperty(ref _liveOverlayEnabled, value))
                    OnPropertyChanged(nameof(IsLiveLegendVisible));
            }
        }

        private int _liveStateVersion;
        public int LiveStateVersion
        {
            get => _liveStateVersion;
            private set => SetProperty(ref _liveStateVersion, value);
        }

        public int[] DepthOptions { get; } = new[] { 1, 2, 3 };
        private int _selectedDepth = 2;
        public int SelectedDepth
        {
            get => _selectedDepth;
            set
            {
                if (SetProperty(ref _selectedDepth, value) && _focusNodeId != null)
                    FocusNode(_focusNodeId);
            }
        }

        private string? _focusNodeId;

        private GraphLayoutResult? _layoutResult;
        public GraphLayoutResult? LayoutResult
        {
            get => _layoutResult;
            private set => SetProperty(ref _layoutResult, value);
        }

        private DaedalusGraphNode? _selectedNode;
        public DaedalusGraphNode? SelectedNode
        {
            get => _selectedNode;
            set
            {
                if (SetProperty(ref _selectedNode, value))
                {
                    OnPropertyChanged(nameof(SelectedNodeId));
                    OnPropertyChanged(nameof(HasSelectedNode));
                    OnPropertyChanged(nameof(HasLinkedSaveVariable));
                    _activeStandaloneFunction = null;
                    UpdateInspector();
                    UpdateCodePreview();
                }
            }
        }

        public string? SelectedNodeId => _selectedNode?.Id;
        public bool HasSelectedNode => _selectedNode != null;
        public bool HasLinkedSaveVariable => !string.IsNullOrWhiteSpace(_selectedNode?.LinkedSaveVariableName);
        public bool HasActiveSave => _saveStateProvider.HasActiveSave;

        public ObservableCollection<FilterOption<DaedalusNodeKind>> ExplorerCategories { get; } = new();
        private DaedalusNodeKind _selectedExplorerCategory = DaedalusNodeKind.Quest;
        public FilterOption<DaedalusNodeKind>? SelectedExplorerCategory
        {
            get => ExplorerCategories.FirstOrDefault(c => c.Value == _selectedExplorerCategory) ?? ExplorerCategories.FirstOrDefault();
            set
            {
                if (value != null && _selectedExplorerCategory != value.Value)
                {
                    _selectedExplorerCategory = value.Value;
                    OnPropertyChanged();
                    RebuildExplorerList();
                }
            }
        }

        private string _explorerSearchText = string.Empty;
        public string ExplorerSearchText
        {
            get => _explorerSearchText;
            set
            {
                if (SetProperty(ref _explorerSearchText, value ?? string.Empty))
                    _ = DebouncedExplorerSearchAsync();
            }
        }

        // Global instant search (Task 5)
        private string _globalSearchText = string.Empty;
        public string GlobalSearchText
        {
            get => _globalSearchText;
            set
            {
                if (SetProperty(ref _globalSearchText, value ?? string.Empty))
                    _ = DebouncedGlobalSearchAsync();
            }
        }

        public ObservableCollection<DaedalusSearchHit> GlobalSearchResults { get; } = new();

        private bool _isGlobalSearchOpen;
        public bool IsGlobalSearchOpen
        {
            get => _isGlobalSearchOpen;
            set => SetProperty(ref _isGlobalSearchOpen, value);
        }

        private DaedalusSearchHit? _selectedGlobalSearchHit;
        public DaedalusSearchHit? SelectedGlobalSearchHit
        {
            get => _selectedGlobalSearchHit;
            set => SetProperty(ref _selectedGlobalSearchHit, value);
        }

        private int _currentSearchHitIndex = -1;
        public int CurrentSearchHitIndex
        {
            get => _currentSearchHitIndex;
            private set
            {
                if (SetProperty(ref _currentSearchHitIndex, value))
                    OnPropertyChanged(nameof(SearchHitCountDisplay));
            }
        }

        public bool HasGlobalSearchResults => GlobalSearchResults.Count > 0;

        public string SearchHitCountDisplay => HasGlobalSearchResults && CurrentSearchHitIndex >= 0
            ? string.Format(ResourceServices.GetString("DaedalusGlobalSearchCountFormat"), CurrentSearchHitIndex + 1, GlobalSearchResults.Count)
            : string.Empty;

        // Code Preview (Task 6)
        private bool _isCodePreviewVisible;
        public bool IsCodePreviewVisible
        {
            get => _isCodePreviewVisible;
            set => SetProperty(ref _isCodePreviewVisible, value);
        }

        private string _codePreviewHeaderTitle = string.Empty;
        public string CodePreviewHeaderTitle
        {
            get => _codePreviewHeaderTitle;
            private set => SetProperty(ref _codePreviewHeaderTitle, value);
        }

        public ObservableCollection<DaedalusCodePreviewSection> CodePreviewSections { get; } = new();

        private DaedalusCodePreviewSection? _selectedCodeSection;
        public DaedalusCodePreviewSection? SelectedCodeSection
        {
            get => _selectedCodeSection;
            set
            {
                if (SetProperty(ref _selectedCodeSection, value))
                {
                    OnPropertyChanged(nameof(ActiveCodePreviewText));
                    RebuildActiveCodeVariables();
                }
            }
        }

        private bool _showInlineLiveValues = true;
        public bool ShowInlineLiveValues
        {
            get => _showInlineLiveValues;
            set
            {
                if (SetProperty(ref _showInlineLiveValues, value))
                    OnPropertyChanged(nameof(ActiveCodePreviewText));
            }
        }

        public string ActiveCodePreviewText => SelectedCodeSection == null
            ? ResourceServices.GetString("DaedalusCodePreviewEmpty")
            : (ShowInlineLiveValues ? SelectedCodeSection.AnnotatedCodeText : SelectedCodeSection.CodeText);

        public ObservableCollection<LiveCodeVariableItem> ActiveCodeVariables { get; } = new();
        public bool HasActiveCodeVariables => ActiveCodeVariables.Count > 0;

        // Right-Pane Tabs & Variable Backtracking (Task 6)
        private bool _isInspectorTabSelected = true;
        public bool IsInspectorTabSelected
        {
            get => _isInspectorTabSelected;
            set
            {
                if (SetProperty(ref _isInspectorTabSelected, value))
                    OnPropertyChanged(nameof(IsBacktrackTabSelected));
            }
        }

        public bool IsBacktrackTabSelected
        {
            get => !_isInspectorTabSelected;
            set => IsInspectorTabSelected = !value;
        }

        private string _backtrackVariableName = string.Empty;
        public string BacktrackVariableName
        {
            get => _backtrackVariableName;
            private set
            {
                if (SetProperty(ref _backtrackVariableName, value))
                {
                    OnPropertyChanged(nameof(HasBacktrackVariable));
                    OnPropertyChanged(nameof(BacktrackTitle));
                }
            }
        }

        public bool HasBacktrackVariable => !string.IsNullOrWhiteSpace(BacktrackVariableName);
        public string BacktrackTitle => HasBacktrackVariable
            ? string.Format(ResourceServices.GetString("DaedalusBacktrackTitleFormat"), BacktrackVariableName)
            : string.Empty;

        private string _backtrackLiveValueDisplay = string.Empty;
        public string BacktrackLiveValueDisplay
        {
            get => _backtrackLiveValueDisplay;
            private set
            {
                if (SetProperty(ref _backtrackLiveValueDisplay, value))
                    OnPropertyChanged(nameof(HasBacktrackLiveValue));
            }
        }
        public bool HasBacktrackLiveValue => !string.IsNullOrEmpty(BacktrackLiveValueDisplay);

        public ObservableCollection<DaedalusBacktrackItem> BacktrackWrites { get; } = new();
        public ObservableCollection<DaedalusBacktrackItem> BacktrackReads { get; } = new();
        public int BacktrackTotalCount => BacktrackWrites.Count + BacktrackReads.Count;
        public bool HasBacktrackWrites => BacktrackWrites.Count > 0;
        public bool HasBacktrackReads => BacktrackReads.Count > 0;
        public bool HasAnyBacktrackResults => BacktrackTotalCount > 0;
        public string BacktrackNoneForSymbolText => string.Format(ResourceServices.GetString("DaedalusBacktrackNoneForSymbol"), BacktrackVariableName);

        public bool CanExportDecompiledScripts => _parseResult?.BinaryScript != null && !IsBusy;

        public string ExportButtonToolTip => _parseResult?.BinaryScript != null
            ? ResourceServices.GetString("DaedalusExportTooltip")
            : ResourceServices.GetString("DaedalusExportOnlyBinaryTooltip");

        private readonly List<DaedalusExplorerEntry> _allExplorerEntries = new();
        private ListCollectionView _explorerView = new(Array.Empty<DaedalusExplorerEntry>());
        public ICollectionView ExplorerView
        {
            get => _explorerView;
            private set => SetProperty(ref _explorerView, (ListCollectionView)value);
        }

        private DaedalusExplorerEntry? _selectedExplorerEntry;
        public DaedalusExplorerEntry? SelectedExplorerEntry
        {
            get => _selectedExplorerEntry;
            set
            {
                if (SetProperty(ref _selectedExplorerEntry, value) && value != null)
                {
                    FocusNode(value.NodeId);
                }
            }
        }

        // Inspector fields
        public string SelectedLocationDisplay => _selectedNode?.Location != null
            ? $"{Path.GetFileName(_selectedNode.Location.FilePath)}:{_selectedNode.Location.Line}"
            : string.Empty;
        public bool HasLocation => _selectedNode?.Location != null;
        public bool CanOpenSourceFile =>
            _parseResult?.SourceKind == DaedalusSourceKind.SourceDirectory &&
            _selectedNode?.Location != null &&
            File.Exists(_selectedNode.Location.FilePath);

        private string _selectedNodeLiveStateSummary = string.Empty;
        public string SelectedNodeLiveStateSummary
        {
            get => _selectedNodeLiveStateSummary;
            private set => SetProperty(ref _selectedNodeLiveStateSummary, value);
        }

        private bool _hasLiveSaveValue;
        public bool HasLiveSaveValue
        {
            get => _hasLiveSaveValue;
            private set => SetProperty(ref _hasLiveSaveValue, value);
        }

        private string _liveSaveValueText = string.Empty;
        public string LiveSaveValueText
        {
            get => _liveSaveValueText;
            set => SetProperty(ref _liveSaveValueText, value);
        }

        private string _inspectorNpcSummary = string.Empty;
        public string InspectorNpcSummary
        {
            get => _inspectorNpcSummary;
            private set => SetProperty(ref _inspectorNpcSummary, value);
        }

        private string _inspectorBodySnippet = string.Empty;
        public string InspectorBodySnippet
        {
            get => _inspectorBodySnippet;
            private set => SetProperty(ref _inspectorBodySnippet, value);
        }

        public ObservableCollection<string> InspectorConditions { get; } = new();
        public ObservableCollection<string> InspectorEffects { get; } = new();
        public ObservableCollection<string> InspectorLogEntries { get; } = new();

        private bool _isBusy;
        public bool IsBusy
        {
            get => _isBusy;
            private set
            {
                if (SetProperty(ref _isBusy, value))
                {
                    LoadScriptsCommand.NotifyCanExecuteChanged();
                    LoadBinaryOrArchiveCommand.NotifyCanExecuteChanged();
                    CancelCommand.NotifyCanExecuteChanged();
                    ExportDecompiledScriptsCommand.NotifyCanExecuteChanged();
                    OnPropertyChanged(nameof(CanExportDecompiledScripts));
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

        public event Action? FitToViewRequested;
        public event Action<string>? CenterOnNodeRequested;

        public IAsyncRelayCommand LoadScriptsCommand { get; }
        public IAsyncRelayCommand LoadBinaryOrArchiveCommand { get; }
        public IRelayCommand CancelCommand { get; }
        public IRelayCommand OpenSourceLocationCommand { get; }
        public IRelayCommand OpenInSaveEditorCommand { get; }
        public IRelayCommand ApplyLiveValueCommand { get; }
        public IRelayCommand<DaedalusSearchHit?> SelectGlobalSearchHitCommand { get; }
        public IRelayCommand NextSearchHitCommand { get; }
        public IRelayCommand PreviousSearchHitCommand { get; }
        public IRelayCommand ClearGlobalSearchCommand { get; }
        public IAsyncRelayCommand ExportDecompiledScriptsCommand { get; }
        public IRelayCommand CopyCodePreviewCommand { get; }
        public IRelayCommand CloseCodePreviewCommand { get; }
        public IRelayCommand<string?> OpenVariableInSaveEditorCommand { get; }
        public IRelayCommand<string?> BacktrackVariableCommand { get; }
        public IRelayCommand BacktrackSelectedNodeCommand { get; }
        public IRelayCommand ShowSelectedNodeCodeCommand { get; }
        public IRelayCommand<DaedalusBacktrackItem?> JumpToBacktrackReferenceCommand { get; }

        public DaedalusVisualizerViewModel(
            IGseEventBus eventBus,
            ISaveVariableStateProvider saveStateProvider,
            DaedalusQuestSymbolBridge? questSymbolBridge = null)
        {
            _eventBus = eventBus;
            _saveStateProvider = saveStateProvider;
            _questSymbolBridge = questSymbolBridge;

            LoadScriptsCommand = new AsyncRelayCommand(ExecuteLoadScriptsAsync, () => !IsBusy);
            LoadBinaryOrArchiveCommand = new AsyncRelayCommand(ExecuteLoadBinaryOrArchiveAsync, () => !IsBusy);
            CancelCommand = new RelayCommand(() => _loadCts?.Cancel(), () => IsBusy);

            OpenSourceLocationCommand = new RelayCommand(() =>
            {
                var loc = _selectedNode?.Location;
                if (CanOpenSourceFile && loc != null)
                {
                    try
                    {
                        Process.Start(new ProcessStartInfo { FileName = loc.FilePath, UseShellExecute = true });
                    }
                    catch (Exception ex) { Logger.Warn(ex, "Could not open source file"); }
                }
            }, () => CanOpenSourceFile);

            OpenInSaveEditorCommand = new RelayCommand(() =>
            {
                if (!string.IsNullOrWhiteSpace(_selectedNode?.LinkedSaveVariableName))
                {
                    _eventBus.Publish(new FocusSaveVariableRequestEvent(
                        _selectedNode.LinkedSaveVariableName,
                        SwitchToSaveEditor: true));
                }
            });

            ApplyLiveValueCommand = new RelayCommand(() =>
            {
                if (!string.IsNullOrWhiteSpace(_selectedNode?.LinkedSaveVariableName) &&
                    int.TryParse(LiveSaveValueText, out int newVal))
                {
                    _eventBus.Publish(new ApplyVariableValueRequestEvent(
                        _selectedNode.LinkedSaveVariableName,
                        newVal,
                        "DaedalusVisualizer"));
                }
            });

            SelectGlobalSearchHitCommand = new RelayCommand<DaedalusSearchHit?>(SelectGlobalSearchHit);
            NextSearchHitCommand = new RelayCommand(NavigateNextSearchHit, () => HasGlobalSearchResults);
            PreviousSearchHitCommand = new RelayCommand(NavigatePreviousSearchHit, () => HasGlobalSearchResults);
            ClearGlobalSearchCommand = new RelayCommand(ClearGlobalSearch);
            ExportDecompiledScriptsCommand = new AsyncRelayCommand(ExecuteExportDecompiledScriptsAsync, () => CanExportDecompiledScripts);

            CopyCodePreviewCommand = new RelayCommand(() =>
            {
                string text = ActiveCodePreviewText;
                if (!string.IsNullOrWhiteSpace(text))
                {
                    Clipboard.SetText(text);
                    LeftInfoLine = ResourceServices.GetString("DaedalusCodePreviewCopied");
                }
            });

            CloseCodePreviewCommand = new RelayCommand(() => IsCodePreviewVisible = false);

            OpenVariableInSaveEditorCommand = new RelayCommand<string?>(varName =>
            {
                if (!string.IsNullOrWhiteSpace(varName))
                    _eventBus.Publish(new FocusSaveVariableRequestEvent(varName, SwitchToSaveEditor: true));
            });

            BacktrackVariableCommand = new RelayCommand<string?>(varName =>
            {
                if (!string.IsNullOrWhiteSpace(varName))
                    BacktrackVariable(varName);
            });

            BacktrackSelectedNodeCommand = new RelayCommand(() =>
            {
                if (!string.IsNullOrWhiteSpace(_selectedNode?.LinkedSaveVariableName))
                    BacktrackVariable(_selectedNode.LinkedSaveVariableName);
            });

            ShowSelectedNodeCodeCommand = new RelayCommand(() =>
            {
                if (_selectedNode != null)
                    ShowCodePreviewForNode(_selectedNode);
            });

            JumpToBacktrackReferenceCommand = new RelayCommand<DaedalusBacktrackItem?>(JumpToBacktrackReference);

            _eventBus.Subscribe<InspectInDaedalusRequestEvent>(OnInspectRequested);
            _eventBus.Subscribe<BacktrackVariableRequestEvent>(OnBacktrackRequested);
            _eventBus.Subscribe<OpenDaedalusScriptsRequestEvent>(OnOpenDaedalusScriptsRequested);
            _eventBus.Subscribe<ActiveSaveChangedEvent>(_ => OnLiveSaveChanged());
            _eventBus.Subscribe<ActiveSaveVariableChangedEvent>(_ => OnLiveSaveChanged());
            _eventBus.Subscribe<LanguageChangedEvent>(_ => RefreshLabels());

            RefreshLabels();
            _leftInfoLine = ResourceServices.GetString("DaedalusNoFolderLoaded");
        }

        public void RefreshLabels()
        {
            ExplorerCategories.Clear();
            ExplorerCategories.Add(new FilterOption<DaedalusNodeKind>(DaedalusNodeKind.Quest, ResourceServices.GetString("DaedalusCatQuests")));
            ExplorerCategories.Add(new FilterOption<DaedalusNodeKind>(DaedalusNodeKind.Npc, ResourceServices.GetString("DaedalusCatNpcs")));
            ExplorerCategories.Add(new FilterOption<DaedalusNodeKind>(DaedalusNodeKind.Dialog, ResourceServices.GetString("DaedalusCatDialogs")));
            ExplorerCategories.Add(new FilterOption<DaedalusNodeKind>(DaedalusNodeKind.LogTopic, ResourceServices.GetString("DaedalusCatLogTopics")));
            ExplorerCategories.Add(new FilterOption<DaedalusNodeKind>(DaedalusNodeKind.Item, ResourceServices.GetString("DaedalusCatItems")));
            OnPropertyChanged(nameof(SelectedExplorerCategory));
            OnPropertyChanged(nameof(ScriptsFolderDisplay));
            OnPropertyChanged(nameof(ExportButtonToolTip));
            OnPropertyChanged(nameof(SearchHitCountDisplay));
            OnPropertyChanged(nameof(BacktrackTitle));
            OnPropertyChanged(nameof(BacktrackNoneForSymbolText));
            OnPropertyChanged(nameof(ActiveCodePreviewText));
            UpdateStatusLines();
        }

        private void OnOpenDaedalusScriptsRequested(OpenDaedalusScriptsRequestEvent evt)
        {
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher != null && !dispatcher.CheckAccess())
            {
                dispatcher.Invoke(() => OnOpenDaedalusScriptsRequested(evt));
                return;
            }

            if (evt.SwitchToVisualizer)
                _eventBus.Publish(new NavigateToWorkspaceEvent(WorkspaceTab.DaedalusVisualizer));

            if (evt.PromptBinaryOrArchive && !IsBusy)
                _ = ExecuteLoadBinaryOrArchiveAsync();
        }

        private async Task ExecuteLoadScriptsAsync()
        {
            string? folder = FileService.PickScriptsFolder();
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
                return;

            ScriptsFolderPath = folder;
            Options.DefaultScriptsPath = folder;
            await LoadScriptsSourceAsync(folder);
        }

        private async Task ExecuteLoadBinaryOrArchiveAsync()
        {
            string? filePath = FileService.PickDaedalusBinaryOrArchive();
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
                return;

            ScriptsFolderPath = filePath;
            await LoadScriptsSourceAsync(filePath);
        }

        public Task LoadScriptsDirectoryAsync(string folder) => LoadScriptsSourceAsync(folder);

        public async Task LoadScriptsSourceAsync(string sourcePath)
        {
            _loadCts?.Cancel();
            _loadCts = new CancellationTokenSource();
            var ct = _loadCts.Token;

            IsBusy = true;
            ProgressValue = 0;
            LeftInfoLine = Directory.Exists(sourcePath)
                ? ResourceServices.GetString("DaedalusParsing")
                : ResourceServices.GetString("DaedalusDecompiling");

            var codePage = Enum.IsDefined(typeof(ZenGinCodePage), Options.CodePage)
                ? (ZenGinCodePage)Options.CodePage
                : ZenGinCodePage.Windows1252;

            var progress = new Progress<DaedalusParseProgress>(p => ProgressValue = p.Ratio * 80.0);

            try
            {
                var parseResult = await _scriptLoader.LoadAsync(sourcePath, codePage, progress, ct);
                ProgressValue = 80;

                var (fullGraph, searchIndex, refIndex) = await Task.Run(() =>
                {
                    var graph = _graphBuilder.BuildFullGraph(parseResult, ct);
                    var sIdx = _searchIndexBuilder.Build(parseResult, graph, ct);
                    var rIdx = _referenceIndexBuilder.Build(parseResult, graph, ct);
                    return (graph, sIdx, rIdx);
                }, ct);
                ProgressValue = 100;

                _parseResult = parseResult;
                _fullGraph = fullGraph;
                _searchIndex = searchIndex;
                _referenceIndex = refIndex;

                var questVarNames = new HashSet<string>(
                    fullGraph.Nodes
                        .Where(n => n.Kind == DaedalusNodeKind.Quest && !string.IsNullOrWhiteSpace(n.LinkedSaveVariableName))
                        .Select(n => n.LinkedSaveVariableName!),
                    StringComparer.OrdinalIgnoreCase);
                _detectedQuestVariables = questVarNames;
                _questSymbolBridge?.Update(sourcePath, questVarNames);
                _eventBus.Publish(new DaedalusQuestSymbolsChangedEvent(sourcePath, questVarNames.Count));

                OnPropertyChanged(nameof(IsLoaded));
                OnPropertyChanged(nameof(FullGraph));
                OnPropertyChanged(nameof(IsLiveLegendVisible));
                OnPropertyChanged(nameof(CanOpenSourceFile));
                OnPropertyChanged(nameof(CanExportDecompiledScripts));
                OnPropertyChanged(nameof(ExportButtonToolTip));
                OpenSourceLocationCommand.NotifyCanExecuteChanged();
                ExportDecompiledScriptsCommand.NotifyCanExecuteChanged();
                ClearGlobalSearch();

                RebuildExplorerList();
                UpdateStatusLines();

                if (!string.IsNullOrWhiteSpace(_pendingBacktrackVariable))
                {
                    string pendingBt = _pendingBacktrackVariable;
                    _pendingBacktrackVariable = null;
                    BacktrackVariable(pendingBt);
                }
                else if (!string.IsNullOrWhiteSpace(_pendingInspectSymbol))
                {
                    string pending = _pendingInspectSymbol;
                    _pendingInspectSymbol = null;
                    InspectSymbol(pending);
                }
                else if (_allExplorerEntries.Count > 0)
                {
                    FocusNode(_allExplorerEntries[0].NodeId);
                }
            }
            catch (OperationCanceledException)
            {
                LeftInfoLine = ResourceServices.GetString("DaedalusNoFolderLoaded");
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "Failed to load Daedalus scripts");
                MessageBox.Show(ex.Message, ResourceServices.GetString("Warning"), MessageBoxButton.OK, MessageBoxImage.Error);
                LeftInfoLine = ResourceServices.GetString("DaedalusNoFolderLoaded");
            }
            finally
            {
                IsBusy = false;
                ProgressValue = 0;
            }
        }

        private void RebuildExplorerList()
        {
            _allExplorerEntries.Clear();
            if (_fullGraph == null)
            {
                ExplorerView = new ListCollectionView(Array.Empty<DaedalusExplorerEntry>());
                return;
            }

            foreach (var node in _fullGraph.Nodes)
            {
                if (node.Kind == _selectedExplorerCategory)
                {
                    _allExplorerEntries.Add(new DaedalusExplorerEntry(node.Id, node.Kind, node.Label, node.Subtitle));
                }
            }

            _allExplorerEntries.Sort((a, b) => string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase));

            var view = new ListCollectionView(_allExplorerEntries)
            {
                Filter = obj =>
                {
                    if (obj is not DaedalusExplorerEntry entry) return false;
                    if (string.IsNullOrWhiteSpace(_explorerSearchText)) return true;
                    string q = _explorerSearchText.Trim();
                    return entry.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                           (entry.Subtitle?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false);
                }
            };
            ExplorerView = view;
        }

        private async Task DebouncedExplorerSearchAsync()
        {
            _searchCts?.Cancel();
            var cts = new CancellationTokenSource();
            _searchCts = cts;
            try
            {
                await Task.Delay(200, cts.Token);
                cts.Token.ThrowIfCancellationRequested();
                _explorerView.Refresh();
            }
            catch (OperationCanceledException) { }
        }

        public void FocusNode(string nodeId)
        {
            if (_fullGraph == null || !_fullGraph.NodeById.TryGetValue(nodeId, out var node))
                return;

            _focusNodeId = nodeId;
            var subgraph = _graphBuilder.ExtractSubgraph(_fullGraph, nodeId, maxDepth: SelectedDepth, maxNodes: 80);
            LayoutResult = _layoutEngine.ComputeLayout(subgraph);
            SelectedNode = node;
            FitToViewRequested?.Invoke();
        }

        public void FocusAndCenterNode(string nodeId, bool keepCurrentSubgraphIfPresent = false)
        {
            if (_fullGraph == null || !_fullGraph.NodeById.TryGetValue(nodeId, out var node))
                return;

            if (keepCurrentSubgraphIfPresent &&
                LayoutResult != null &&
                LayoutResult.Nodes.Any(n => n.Node.Id.Equals(nodeId, StringComparison.OrdinalIgnoreCase)))
            {
                SelectedNode = node;
                CenterOnNodeRequested?.Invoke(nodeId);
                return;
            }

            _focusNodeId = nodeId;
            var subgraph = _graphBuilder.ExtractSubgraph(_fullGraph, nodeId, maxDepth: SelectedDepth, maxNodes: 80);
            LayoutResult = _layoutEngine.ComputeLayout(subgraph);
            SelectedNode = node;
            CenterOnNodeRequested?.Invoke(nodeId);
        }

        private async Task DebouncedGlobalSearchAsync()
        {
            _globalSearchCts?.Cancel();
            var cts = new CancellationTokenSource();
            _globalSearchCts = cts;

            string query = _globalSearchText;
            if (string.IsNullOrWhiteSpace(query) || _searchIndex == null)
            {
                GlobalSearchResults.Clear();
                CurrentSearchHitIndex = -1;
                IsGlobalSearchOpen = false;
                OnPropertyChanged(nameof(HasGlobalSearchResults));
                NextSearchHitCommand.NotifyCanExecuteChanged();
                PreviousSearchHitCommand.NotifyCanExecuteChanged();
                return;
            }

            try
            {
                await Task.Delay(120, cts.Token);
                cts.Token.ThrowIfCancellationRequested();

                var hits = await Task.Run(() => _searchIndex.Search(query, 30), cts.Token);
                cts.Token.ThrowIfCancellationRequested();

                GlobalSearchResults.Clear();
                foreach (var hit in hits)
                    GlobalSearchResults.Add(hit);

                CurrentSearchHitIndex = GlobalSearchResults.Count > 0 ? 0 : -1;
                SelectedGlobalSearchHit = GlobalSearchResults.Count > 0 ? GlobalSearchResults[0] : null;
                IsGlobalSearchOpen = true;
                OnPropertyChanged(nameof(HasGlobalSearchResults));
                OnPropertyChanged(nameof(SearchHitCountDisplay));
                NextSearchHitCommand.NotifyCanExecuteChanged();
                PreviousSearchHitCommand.NotifyCanExecuteChanged();
            }
            catch (OperationCanceledException) { }
        }

        public void SelectGlobalSearchHit(DaedalusSearchHit? hit)
        {
            if (hit == null)
                return;

            int idx = GlobalSearchResults.IndexOf(hit);
            if (idx >= 0)
                CurrentSearchHitIndex = idx;

            SelectedGlobalSearchHit = hit;
            IsGlobalSearchOpen = false;
            FocusAndCenterNode(hit.NodeId, keepCurrentSubgraphIfPresent: false);
        }

        private void NavigateNextSearchHit()
        {
            if (GlobalSearchResults.Count == 0)
                return;

            CurrentSearchHitIndex = (CurrentSearchHitIndex + 1) % GlobalSearchResults.Count;
            var hit = GlobalSearchResults[CurrentSearchHitIndex];
            SelectedGlobalSearchHit = hit;
            FocusAndCenterNode(hit.NodeId, keepCurrentSubgraphIfPresent: false);
        }

        private void NavigatePreviousSearchHit()
        {
            if (GlobalSearchResults.Count == 0)
                return;

            CurrentSearchHitIndex = CurrentSearchHitIndex <= 0
                ? GlobalSearchResults.Count - 1
                : CurrentSearchHitIndex - 1;
            var hit = GlobalSearchResults[CurrentSearchHitIndex];
            SelectedGlobalSearchHit = hit;
            FocusAndCenterNode(hit.NodeId, keepCurrentSubgraphIfPresent: false);
        }

        public void ClearGlobalSearch()
        {
            _globalSearchCts?.Cancel();
            if (!string.IsNullOrEmpty(_globalSearchText))
            {
                _globalSearchText = string.Empty;
                OnPropertyChanged(nameof(GlobalSearchText));
            }
            GlobalSearchResults.Clear();
            CurrentSearchHitIndex = -1;
            SelectedGlobalSearchHit = null;
            IsGlobalSearchOpen = false;
            OnPropertyChanged(nameof(HasGlobalSearchResults));
            OnPropertyChanged(nameof(SearchHitCountDisplay));
            NextSearchHitCommand.NotifyCanExecuteChanged();
            PreviousSearchHitCommand.NotifyCanExecuteChanged();
        }

        public void ShowCodePreviewForNode(DaedalusGraphNode node)
        {
            SelectedNode = node;
            IsCodePreviewVisible = true;
        }

        private void UpdateCodePreview()
        {
            if (_parseResult == null)
            {
                CodePreviewHeaderTitle = string.Empty;
                CodePreviewSections.Clear();
                SelectedCodeSection = null;
                OnPropertyChanged(nameof(ActiveCodePreviewText));
                return;
            }

            DaedalusNodeCodePreview? preview = null;
            if (!string.IsNullOrWhiteSpace(_activeStandaloneFunction))
            {
                preview = _codePreviewService.BuildFunctionPreview(_parseResult, _activeStandaloneFunction, _saveStateProvider, _detectedQuestVariables);
            }
            else if (_selectedNode != null)
            {
                preview = _codePreviewService.BuildPreview(_parseResult, _selectedNode, _saveStateProvider, _detectedQuestVariables);
            }

            if (preview == null)
            {
                CodePreviewHeaderTitle = string.Empty;
                CodePreviewSections.Clear();
                SelectedCodeSection = null;
                OnPropertyChanged(nameof(ActiveCodePreviewText));
                return;
            }

            string? previousSymbol = SelectedCodeSection?.SymbolName;
            CodePreviewHeaderTitle = preview.HeaderTitle;
            CodePreviewSections.Clear();
            foreach (DaedalusCodePreviewSection sec in preview.Sections)
                CodePreviewSections.Add(sec);

            SelectedCodeSection = (previousSymbol != null
                ? CodePreviewSections.FirstOrDefault(s => s.SymbolName.Equals(previousSymbol, StringComparison.OrdinalIgnoreCase))
                : null) ?? CodePreviewSections.FirstOrDefault();

            OnPropertyChanged(nameof(ActiveCodePreviewText));
        }

        private void RebuildActiveCodeVariables()
        {
            ActiveCodeVariables.Clear();
            if (SelectedCodeSection != null)
            {
                foreach (DaedalusLiveVariableAnnotation v in SelectedCodeSection.ReferencedVariables)
                {
                    string valDisplay = v.ExistsInSave && v.CurrentValue.HasValue
                        ? (v.SemanticLabel != null ? $"{v.CurrentValue.Value} · {v.SemanticLabel}" : v.CurrentValue.Value.ToString())
                        : "—";

                    string statusKey = !v.ExistsInSave || !v.CurrentValue.HasValue
                        ? "None"
                        : v.IsQuestVariable
                            ? v.CurrentValue.Value switch
                            {
                                1 => "Running",
                                2 => "Completed",
                                3 => "Failed",
                                _ => "Neutral"
                            }
                            : v.IsDialogVariable
                                ? (v.CurrentValue.Value != 0 ? "Completed" : "Available")
                                : "Neutral";

                    ActiveCodeVariables.Add(new LiveCodeVariableItem(v.VariableName, valDisplay, v.ExistsInSave, statusKey));
                }
            }
            OnPropertyChanged(nameof(HasActiveCodeVariables));
        }

        private void OnBacktrackRequested(BacktrackVariableRequestEvent evt)
        {
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher != null && !dispatcher.CheckAccess())
            {
                dispatcher.Invoke(() => OnBacktrackRequested(evt));
                return;
            }

            if (evt.SwitchToVisualizer)
                _eventBus.Publish(new NavigateToWorkspaceEvent(WorkspaceTab.DaedalusVisualizer));

            if (_fullGraph == null || _referenceIndex == null)
            {
                _pendingBacktrackVariable = evt.VariableName;
                LeftInfoLine = string.Format(ResourceServices.GetString("DaedalusPendingBacktrackHint"), evt.VariableName);
                return;
            }

            BacktrackVariable(evt.VariableName);
        }

        public void BacktrackVariable(string variableName)
        {
            if (string.IsNullOrWhiteSpace(variableName))
                return;

            BacktrackVariableName = variableName.Trim();
            IsBacktrackTabSelected = true;

            BacktrackWrites.Clear();
            BacktrackReads.Clear();

            if (_saveStateProvider.HasActiveSave && _saveStateProvider.TryGetValue(BacktrackVariableName, out int liveVal))
                BacktrackLiveValueDisplay = $"{liveVal}";
            else
                BacktrackLiveValueDisplay = string.Empty;

            if (_referenceIndex != null)
            {
                DaedalusVariableBacktrackResult result = _referenceIndex.Lookup(BacktrackVariableName);
                string standaloneLabel = ResourceServices.GetString("DaedalusBacktrackStandaloneFunc");

                foreach (DaedalusVariableReference w in result.Writes)
                {
                    BacktrackWrites.Add(new DaedalusBacktrackItem(
                        w.OwnerDialogName ?? w.FunctionName,
                        w.OwnerNpcDisplayName ?? standaloneLabel,
                        w.ExpressionSummary,
                        $"{Path.GetFileName(w.Location.FilePath)}:{w.Location.Line}",
                        w));
                }

                foreach (DaedalusVariableReference r in result.Reads)
                {
                    BacktrackReads.Add(new DaedalusBacktrackItem(
                        r.OwnerDialogName ?? r.FunctionName,
                        r.OwnerNpcDisplayName ?? standaloneLabel,
                        r.ExpressionSummary,
                        $"{Path.GetFileName(r.Location.FilePath)}:{r.Location.Line}",
                        r));
                }

                if (!string.IsNullOrWhiteSpace(result.VariableNodeId))
                    FocusAndCenterNode(result.VariableNodeId, keepCurrentSubgraphIfPresent: true);
            }

            OnPropertyChanged(nameof(BacktrackTotalCount));
            OnPropertyChanged(nameof(HasBacktrackWrites));
            OnPropertyChanged(nameof(HasBacktrackReads));
            OnPropertyChanged(nameof(HasAnyBacktrackResults));
            OnPropertyChanged(nameof(BacktrackNoneForSymbolText));
        }

        private void JumpToBacktrackReference(DaedalusBacktrackItem? item)
        {
            if (item == null || _parseResult == null)
                return;

            DaedalusVariableReference r = item.Reference;

            if (!string.IsNullOrWhiteSpace(r.OwnerDialogName) && !string.IsNullOrWhiteSpace(r.TargetNodeId))
            {
                _activeStandaloneFunction = null;
                FocusAndCenterNode(r.TargetNodeId, keepCurrentSubgraphIfPresent: false);
                IsCodePreviewVisible = true;
                var sec = CodePreviewSections.FirstOrDefault(s =>
                    s.SymbolName.Equals(r.FunctionName, StringComparison.OrdinalIgnoreCase));
                if (sec != null)
                    SelectedCodeSection = sec;
            }
            else
            {
                if (!string.IsNullOrWhiteSpace(r.TargetNodeId))
                    FocusAndCenterNode(r.TargetNodeId, keepCurrentSubgraphIfPresent: true);

                _activeStandaloneFunction = r.FunctionName;
                UpdateCodePreview();
                IsCodePreviewVisible = true;
            }
        }

        private async Task ExecuteExportDecompiledScriptsAsync()
        {
            if (_parseResult?.BinaryScript == null || IsBusy)
                return;

            var exportVm = new DaedalusExportViewModel();
            if (!WindowsService.OpenDaedalusExport(exportVm))
                return;

            DaedalusExportOptions exportOptions = exportVm.ToOptions();
            _loadCts?.Cancel();
            _loadCts = new CancellationTokenSource();
            var ct = _loadCts.Token;

            IsBusy = true;
            ProgressValue = 0;
            LeftInfoLine = ResourceServices.GetString("DaedalusExporting");

            var progress = new Progress<DaedalusExportProgress>(p => ProgressValue = p.Ratio * 100.0);

            try
            {
                DaedalusExportResult result = await _scriptExporter.ExportAsync(
                    _parseResult.BinaryScript,
                    exportOptions,
                    _parseResult.OutputUnitTexts,
                    progress,
                    ct);

                LeftInfoLine = string.Format(
                    ResourceServices.GetString("DaedalusExportSuccessFormat"),
                    result.FilesWritten,
                    result.OutputDirectory,
                    result.Elapsed.TotalMilliseconds);

                var openResult = MessageBox.Show(
                    ResourceServices.GetString("DaedalusExportOpenFolderPrompt"),
                    ResourceServices.GetString("DaedalusExportDialogTitle"),
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);

                if (openResult == MessageBoxResult.Yes)
                {
                    Process.Start(new ProcessStartInfo("explorer.exe", result.OutputDirectory) { UseShellExecute = true });
                }
            }
            catch (OperationCanceledException)
            {
                UpdateStatusLines();
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "Failed to export .d scripts");
                MessageBox.Show(
                    $"{ResourceServices.GetString("DaedalusExportError")}\n{ex.Message}",
                    ResourceServices.GetString("Warning"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                UpdateStatusLines();
            }
            finally
            {
                IsBusy = false;
                ProgressValue = 0;
            }
        }

        private void OnInspectRequested(InspectInDaedalusRequestEvent evt)
        {
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher != null && !dispatcher.CheckAccess())
            {
                dispatcher.Invoke(() => OnInspectRequested(evt));
                return;
            }

            if (evt.SwitchToVisualizer)
                _eventBus.Publish(new NavigateToWorkspaceEvent(WorkspaceTab.DaedalusVisualizer));

            if (_fullGraph == null)
            {
                _pendingInspectSymbol = evt.SymbolName;
                LeftInfoLine = string.Format(ResourceServices.GetString("DaedalusPendingInspectHint"), evt.SymbolName);
                return;
            }

            InspectSymbol(evt.SymbolName);
        }

        private void InspectSymbol(string symbolName)
        {
            if (_fullGraph == null) return;
            var node = _graphBuilder.FindNodeBySaveVariable(_fullGraph, symbolName);
            if (node != null)
            {
                FocusNode(node.Id);
            }
            else
            {
                LeftInfoLine = string.Format(ResourceServices.GetString("DaedalusSymbolNotFoundFormat"), symbolName);
            }
        }

        private void OnLiveSaveChanged()
        {
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher != null && !dispatcher.CheckAccess())
            {
                dispatcher.Invoke(OnLiveSaveChanged);
                return;
            }

            LiveStateVersion++;
            OnPropertyChanged(nameof(IsLiveLegendVisible));
            OnPropertyChanged(nameof(HasActiveSave));
            UpdateLiveSaveInspector();
            UpdateCodePreview();
            if (HasBacktrackVariable)
            {
                BacktrackLiveValueDisplay = _saveStateProvider.HasActiveSave &&
                                          _saveStateProvider.TryGetValue(BacktrackVariableName, out int btVal)
                    ? btVal.ToString()
                    : string.Empty;
            }
        }

        private void UpdateLiveSaveInspector()
        {
            if (_selectedNode != null &&
                _saveStateProvider.HasActiveSave &&
                !string.IsNullOrWhiteSpace(_selectedNode.LinkedSaveVariableName) &&
                _saveStateProvider.TryGetValue(_selectedNode.LinkedSaveVariableName, out int val))
            {
                HasLiveSaveValue = true;
                LiveSaveValueText = val.ToString();
            }
            else
            {
                HasLiveSaveValue = false;
                LiveSaveValueText = string.Empty;
            }

            if (_selectedNode != null && _fullGraph != null && _saveStateProvider.HasActiveSave)
            {
                DaedalusNodeLiveState live = _liveEvaluator.Evaluate(_fullGraph, _selectedNode, _saveStateProvider);
                if (live.Status != DaedalusNodeLiveStatus.Unknown)
                {
                    string statusLabel = live.Status switch
                    {
                        DaedalusNodeLiveStatus.Completed => _selectedNode.Kind == DaedalusNodeKind.Dialog
                            ? ResourceServices.GetString("DaedalusLiveStatusSpoken")
                            : ResourceServices.GetString("DaedalusLiveStatusCompleted"),
                        DaedalusNodeLiveStatus.Running => ResourceServices.GetString("DaedalusLiveStatusRunning"),
                        DaedalusNodeLiveStatus.Available => ResourceServices.GetString("DaedalusLiveStatusAvailable"),
                        DaedalusNodeLiveStatus.Failed => ResourceServices.GetString("DaedalusLiveStatusFailed"),
                        _ => ResourceServices.GetString("DaedalusLiveStatusLocked")
                    };
                    SelectedNodeLiveStateSummary = string.IsNullOrEmpty(live.UnmetPrerequisiteSummary)
                        ? statusLabel
                        : $"{statusLabel} ({live.UnmetPrerequisiteSummary})";
                }
                else
                {
                    SelectedNodeLiveStateSummary = string.Empty;
                }
            }
            else
            {
                SelectedNodeLiveStateSummary = string.Empty;
            }
        }

        private void UpdateInspector()
        {
            OnPropertyChanged(nameof(SelectedLocationDisplay));
            OnPropertyChanged(nameof(HasLocation));
            OnPropertyChanged(nameof(CanOpenSourceFile));
            OpenSourceLocationCommand.NotifyCanExecuteChanged();
            UpdateLiveSaveInspector();

            InspectorConditions.Clear();
            InspectorEffects.Clear();
            InspectorLogEntries.Clear();
            InspectorNpcSummary = string.Empty;
            InspectorBodySnippet = string.Empty;

            if (_selectedNode == null || _parseResult == null)
                return;

            if (_selectedNode.Kind == DaedalusNodeKind.Dialog &&
                _selectedNode.Metadata.TryGetValue("Instance", out var dlgName) &&
                _parseResult.Dialogs.TryGetValue(dlgName, out var dlg))
            {
                InspectorNpcSummary = $"NPC: {dlg.NpcInstance} | Nr: {dlg.Nr?.ToString() ?? "-"} | Perm: {dlg.Permanent} | Imp: {dlg.Important}";
                if (!string.IsNullOrWhiteSpace(dlg.ConditionFuncName) &&
                    _parseResult.Functions.TryGetValue(dlg.ConditionFuncName, out var condFn))
                {
                    foreach (var r in condFn.Reads)
                        InspectorConditions.Add($"{r.VariableName} {r.ComparisonOperator} {r.ComparedValue}".Trim());
                    foreach (var c in condFn.Calls)
                        InspectorConditions.Add($"{c.FunctionName}({string.Join(", ", c.Arguments)})");
                }

                if (!string.IsNullOrWhiteSpace(dlg.InformationFuncName) &&
                    _parseResult.Functions.TryGetValue(dlg.InformationFuncName, out var infoFn))
                {
                    foreach (var w in infoFn.Writes)
                        InspectorEffects.Add($"{w.VariableName} {w.Operator} {w.RawValue}".Trim());
                    foreach (var c in infoFn.Calls)
                        InspectorEffects.Add($"{c.FunctionName}({string.Join(", ", c.Arguments)})");
                    InspectorBodySnippet = infoFn.BodySnippet;
                }
            }
            else if (_selectedNode.Kind == DaedalusNodeKind.LogTopic &&
                     _selectedNode.Metadata.TryGetValue("TopicKey", out var topicKey) &&
                     _parseResult.LogTopics.TryGetValue(topicKey, out var topic))
            {
                foreach (var entry in topic.Entries)
                    InspectorLogEntries.Add($"[{entry.SourceFunctionName}] {entry.Text}");
            }
        }

        private void UpdateStatusLines()
        {
            if (_parseResult == null)
            {
                if (!IsBusy)
                    LeftInfoLine = ResourceServices.GetString("DaedalusNoFolderLoaded");
                RightInfoLine = string.Empty;
                return;
            }

            LeftInfoLine = string.Format(
                ResourceServices.GetString("DaedalusStatsFormat"),
                _parseResult.ParsedFileCount,
                _fullGraph?.Nodes.Count(n => n.Kind == DaedalusNodeKind.Quest) ?? 0,
                _parseResult.Dialogs.Count,
                _parseResult.Npcs.Count);

            RightInfoLine = _parseResult.Diagnostics.Count > 0
                ? string.Format(ResourceServices.GetString("DaedalusDiagnosticsFormat"), _parseResult.Diagnostics.Count)
                : $"{_parseResult.Elapsed.TotalMilliseconds:F0} ms";
        }
    }
}
