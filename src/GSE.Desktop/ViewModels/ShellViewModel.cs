using System;
using System.ComponentModel;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GSE.Core.Bridge;
using GSE.Core.Updates;
using GSE.Desktop.Bridge;
using GSE.Desktop.Services;
using NLog;

namespace GSE.Desktop.ViewModels
{
    public sealed class ShellViewModel : ObservableObject
    {
        private static readonly Logger Logger = LogManager.GetCurrentClassLogger();
        private readonly IGseEventBus _eventBus;
        private readonly IGitHubUpdateService _updateService = new GitHubUpdateService();

        public SemanticVersion CurrentAppVersion { get; } =
            SemanticVersion.FromAssemblyVersion(Assembly.GetExecutingAssembly().GetName().Version);

        public string RepositoryReleasesUrl => _updateService.RepositoryReleasesUrl;

        private UpdateCheckResult _latestUpdateResult;
        public UpdateCheckResult LatestUpdateResult
        {
            get => _latestUpdateResult;
            private set
            {
                if (SetProperty(ref _latestUpdateResult, value))
                {
                    OnPropertyChanged(nameof(HasUpdateAvailable));
                    OnPropertyChanged(nameof(AboutButtonToolTip));
                }
            }
        }

        public bool HasUpdateAvailable => LatestUpdateResult.IsUpdateAvailable;

        private bool _isCheckingUpdates;
        public bool IsCheckingUpdates
        {
            get => _isCheckingUpdates;
            private set => SetProperty(ref _isCheckingUpdates, value);
        }

        public string AboutButtonToolTip => HasUpdateAvailable && LatestUpdateResult.LatestVersion is SemanticVersion latest
            ? string.Format(ResourceServices.GetString("UpdateAvailableTooltipFormat"), latest)
            : ResourceServices.GetString("AboutTitle");

        public ISaveVariableStateProvider SaveStateProvider { get; }
        public DaedalusQuestSymbolBridge QuestSymbolBridge { get; }
        public SaveEditorViewModel SaveEditor { get; }
        public SaveDiffViewModel SaveDiff { get; }
        public DaedalusVisualizerViewModel DaedalusVisualizer { get; }

        private WorkspaceTab _activeTab = WorkspaceTab.SaveEditor;
        public WorkspaceTab ActiveTab
        {
            get => _activeTab;
            set
            {
                if (SetProperty(ref _activeTab, value))
                {
                    OnPropertyChanged(nameof(IsSaveEditorTab));
                    OnPropertyChanged(nameof(IsSaveDiffTab));
                    OnPropertyChanged(nameof(IsDaedalusTab));
                    RaiseStatusBarChanged();
                }
            }
        }

        public bool IsSaveEditorTab
        {
            get => ActiveTab == WorkspaceTab.SaveEditor;
            set { if (value) ActiveTab = WorkspaceTab.SaveEditor; }
        }

        public bool IsSaveDiffTab
        {
            get => ActiveTab == WorkspaceTab.SaveDiff;
            set { if (value) ActiveTab = WorkspaceTab.SaveDiff; }
        }

        public bool IsDaedalusTab
        {
            get => ActiveTab == WorkspaceTab.DaedalusVisualizer;
            set { if (value) ActiveTab = WorkspaceTab.DaedalusVisualizer; }
        }

        public string GseVersion => Options.GseVersion;

        public string LeftInfoLine => ActiveTab switch
        {
            WorkspaceTab.SaveDiff => SaveDiff.LeftInfoLine,
            WorkspaceTab.DaedalusVisualizer => DaedalusVisualizer.LeftInfoLine,
            _ => !SaveEditor.IsBusy && DaedalusVisualizer.IsBusy
                ? DaedalusVisualizer.LeftInfoLine
                : SaveEditor.LeftInfoLine
        };

        public string RightInfoLine => ActiveTab switch
        {
            WorkspaceTab.SaveDiff => SaveDiff.RightInfoLine,
            WorkspaceTab.DaedalusVisualizer => DaedalusVisualizer.RightInfoLine,
            _ => SaveEditor.RightInfoLine
        };

        public bool IsBusy => ActiveTab switch
        {
            WorkspaceTab.SaveDiff => SaveDiff.IsBusy,
            WorkspaceTab.DaedalusVisualizer => DaedalusVisualizer.IsBusy,
            _ => SaveEditor.IsBusy || DaedalusVisualizer.IsBusy
        };

        public double ProgressValue => ActiveTab switch
        {
            WorkspaceTab.SaveDiff => SaveDiff.ProgressValue,
            WorkspaceTab.DaedalusVisualizer => DaedalusVisualizer.ProgressValue,
            _ => SaveEditor.IsBusy
                ? SaveEditor.ProgressValue
                : (DaedalusVisualizer.IsBusy ? DaedalusVisualizer.ProgressValue : SaveEditor.ProgressValue)
        };

        public bool IsSaveModified => SaveEditor.IsSaveModified;
        public string ModifiedInfoLine => SaveEditor.ModifiedInfoLine;

        public IRelayCommand SettingsCommand { get; }
        public IRelayCommand AboutCommand { get; }
        public IRelayCommand CancelCommand { get; }

        public ShellViewModel()
        {
            _eventBus = App.EventBus;
            _latestUpdateResult = new UpdateCheckResult(
                UpdateCheckStatus.NotChecked,
                CurrentAppVersion,
                null,
                null,
                _updateService.RepositoryReleasesUrl,
                null,
                null,
                null);

            QuestSymbolBridge = new DaedalusQuestSymbolBridge();
            SaveEditor = new SaveEditorViewModel(_eventBus, QuestSymbolBridge);
            SaveStateProvider = new ActiveSaveStateBridge(SaveEditor);
            SaveDiff = new SaveDiffViewModel(_eventBus, SaveStateProvider, SaveEditor, QuestSymbolBridge);
            DaedalusVisualizer = new DaedalusVisualizerViewModel(_eventBus, SaveStateProvider, QuestSymbolBridge);

            SaveEditor.PropertyChanged += OnChildPropertyChanged;
            SaveDiff.PropertyChanged += OnChildPropertyChanged;
            DaedalusVisualizer.PropertyChanged += OnChildPropertyChanged;

            SettingsCommand = new RelayCommand(ExecuteSettings);
            AboutCommand = new RelayCommand(ExecuteAbout);
            CancelCommand = new RelayCommand(() =>
            {
                if (ActiveTab == WorkspaceTab.SaveDiff)
                    SaveDiff.CancelCommand.Execute(null);
                else if (ActiveTab == WorkspaceTab.DaedalusVisualizer)
                    DaedalusVisualizer.CancelCommand.Execute(null);
                else if (SaveEditor.IsBusy)
                    SaveEditor.CancelCommand.Execute(null);
                else if (DaedalusVisualizer.IsBusy)
                    DaedalusVisualizer.CancelCommand.Execute(null);
            }, () => IsBusy);

            _eventBus.Subscribe<NavigateToWorkspaceEvent>(evt => ActiveTab = evt.TargetTab);
            _eventBus.Subscribe<LanguageChangedEvent>(_ =>
            {
                SaveEditor.RefreshFilterLabels();
                OnPropertyChanged(nameof(AboutButtonToolTip));
            });
        }

        public async Task StartBackgroundUpdateCheckAsync()
        {
            try
            {
                await Task.Delay(1500).ConfigureAwait(false);
                await CheckForUpdatesAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Logger.Debug(ex, "Background update check failed");
            }
        }

        public async Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken ct = default)
        {
            if (IsCheckingUpdates)
                return LatestUpdateResult;

            SetUpdateState(isChecking: true, LatestUpdateResult with
            {
                Status = UpdateCheckStatus.Checking,
                ErrorMessage = null
            });

            UpdateCheckResult result = await _updateService.CheckForUpdatesAsync(CurrentAppVersion, ct).ConfigureAwait(false);
            SetUpdateState(isChecking: false, result);
            return result;
        }

        private void SetUpdateState(bool isChecking, UpdateCheckResult result)
        {
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher != null && !dispatcher.CheckAccess())
            {
                dispatcher.Invoke(() => SetUpdateState(isChecking, result));
                return;
            }

            IsCheckingUpdates = isChecking;
            LatestUpdateResult = result;
        }

        private void OnChildPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case nameof(SaveEditorViewModel.LeftInfoLine):
                    OnPropertyChanged(nameof(LeftInfoLine));
                    break;
                case nameof(SaveEditorViewModel.RightInfoLine):
                    OnPropertyChanged(nameof(RightInfoLine));
                    break;
                case nameof(SaveEditorViewModel.IsBusy):
                    OnPropertyChanged(nameof(IsBusy));
                    CancelCommand.NotifyCanExecuteChanged();
                    break;
                case nameof(SaveEditorViewModel.ProgressValue):
                    OnPropertyChanged(nameof(ProgressValue));
                    break;
                case nameof(SaveEditorViewModel.IsSaveModified):
                    OnPropertyChanged(nameof(IsSaveModified));
                    break;
                case nameof(SaveEditorViewModel.ModifiedInfoLine):
                    OnPropertyChanged(nameof(ModifiedInfoLine));
                    break;
            }
        }

        private void RaiseStatusBarChanged()
        {
            OnPropertyChanged(nameof(LeftInfoLine));
            OnPropertyChanged(nameof(RightInfoLine));
            OnPropertyChanged(nameof(IsBusy));
            OnPropertyChanged(nameof(ProgressValue));
            OnPropertyChanged(nameof(IsSaveModified));
            OnPropertyChanged(nameof(ModifiedInfoLine));
            CancelCommand.NotifyCanExecuteChanged();
        }

        private static void ExecuteSettings()
        {
            try
            {
                WindowsService.OpenSettings();
            }
            catch (Exception ex)
            {
                Logger.Error(ex);
            }
        }

        private void ExecuteAbout()
        {
            try
            {
                WindowsService.OpenAbout(this);
            }
            catch (Exception ex)
            {
                Logger.Error(ex);
            }
        }
    }
}
