using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GSE.Core.Updates;
using GSE.Desktop.Services;
using MaterialDesignThemes.Wpf;

namespace GSE.Desktop.ViewModels
{
    public sealed class AboutViewModel : ObservableObject, IDisposable
    {
        private readonly ShellViewModel? _shellViewModel;
        private readonly IGitHubUpdateService _fallbackService;
        private UpdateCheckResult _localResult;
        private bool _localChecking;

        public string AppTitle => Options.GseVersion;

        public string AppVersionDisplay
        {
            get
            {
                Version? ver = Assembly.GetExecutingAssembly().GetName().Version;
                SemanticVersion semVer = SemanticVersion.FromAssemblyVersion(ver);
                return $"v{semVer} (.NET 10)";
            }
        }

        private UpdateCheckResult CurrentResult =>
            _shellViewModel?.LatestUpdateResult ?? _localResult;

        public bool IsCheckingUpdates =>
            _shellViewModel?.IsCheckingUpdates ?? _localChecking;

        public bool HasUpdateAvailable => CurrentResult.IsUpdateAvailable;

        public string ReleaseUrl =>
            !string.IsNullOrWhiteSpace(CurrentResult.ReleaseUrl)
                ? CurrentResult.ReleaseUrl!
                : (_shellViewModel?.RepositoryReleasesUrl ?? _fallbackService.RepositoryReleasesUrl);

        public string UpdateStatusText => CurrentResult.Status switch
        {
            UpdateCheckStatus.Checking => ResourceServices.GetString("UpdateStatusChecking"),
            UpdateCheckStatus.UpToDate => string.Format(
                ResourceServices.GetString("UpdateStatusUpToDate"),
                $"v{CurrentResult.CurrentVersion}"),
            UpdateCheckStatus.UpdateAvailable => string.Format(
                ResourceServices.GetString("UpdateStatusAvailable"),
                CurrentResult.LatestVersion?.ToString() ?? CurrentResult.LatestTagName ?? string.Empty),
            UpdateCheckStatus.OfflineOrError => ResourceServices.GetString("UpdateStatusOffline"),
            _ => ResourceServices.GetString("UpdateStatusNotChecked")
        };

        public PackIconKind UpdateStatusIcon => CurrentResult.Status switch
        {
            UpdateCheckStatus.Checking => PackIconKind.Sync,
            UpdateCheckStatus.UpToDate => PackIconKind.CheckCircleOutline,
            UpdateCheckStatus.UpdateAvailable => PackIconKind.ArrowUpBoldCircleOutline,
            UpdateCheckStatus.OfflineOrError => PackIconKind.CloudOffOutline,
            _ => PackIconKind.HelpCircleOutline
        };

        public Brush UpdateStatusBrush
        {
            get
            {
                string key = CurrentResult.Status switch
                {
                    UpdateCheckStatus.UpToDate => "StatusSuccessBrush",
                    UpdateCheckStatus.UpdateAvailable => "StatusRunningBrush",
                    UpdateCheckStatus.OfflineOrError => "StatusModifiedBrush",
                    _ => "StatusNeutralBrush"
                };
                return Application.Current?.TryFindResource(key) as Brush ?? Brushes.Gray;
            }
        }

        public IAsyncRelayCommand CheckForUpdatesCommand { get; }
        public IRelayCommand OpenReleasePageCommand { get; }

        public AboutViewModel(ShellViewModel? shellViewModel = null)
        {
            _shellViewModel = shellViewModel;
            _fallbackService = new GitHubUpdateService();
            SemanticVersion currentVer = SemanticVersion.FromAssemblyVersion(
                Assembly.GetExecutingAssembly().GetName().Version);
            _localResult = new UpdateCheckResult(
                UpdateCheckStatus.NotChecked,
                currentVer,
                null,
                null,
                _fallbackService.RepositoryReleasesUrl,
                null,
                null,
                null);

            CheckForUpdatesCommand = new AsyncRelayCommand(ExecuteCheckAsync, () => !IsCheckingUpdates);
            OpenReleasePageCommand = new RelayCommand(ExecuteOpenReleasePage);

            if (_shellViewModel is not null)
                _shellViewModel.PropertyChanged += OnShellPropertyChanged;
        }

        private void OnShellPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(ShellViewModel.LatestUpdateResult) or
                nameof(ShellViewModel.IsCheckingUpdates) or
                nameof(ShellViewModel.HasUpdateAvailable))
            {
                RaiseUpdatePropertiesChanged();
            }
        }

        private async Task ExecuteCheckAsync()
        {
            if (_shellViewModel is not null)
            {
                await _shellViewModel.CheckForUpdatesAsync();
                return;
            }

            if (_localChecking)
                return;

            _localChecking = true;
            _localResult = _localResult with { Status = UpdateCheckStatus.Checking, ErrorMessage = null };
            RaiseUpdatePropertiesChanged();

            try
            {
                _localResult = await _fallbackService.CheckForUpdatesAsync(_localResult.CurrentVersion);
            }
            finally
            {
                _localChecking = false;
                RaiseUpdatePropertiesChanged();
            }
        }

        private void ExecuteOpenReleasePage()
        {
            string url = ReleaseUrl;
            if (Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) &&
                uri.Scheme == Uri.UriSchemeHttps &&
                url.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
                }
                catch
                {
                    // Ignored
                }
            }
        }

        private void RaiseUpdatePropertiesChanged()
        {
            OnPropertyChanged(nameof(IsCheckingUpdates));
            OnPropertyChanged(nameof(HasUpdateAvailable));
            OnPropertyChanged(nameof(ReleaseUrl));
            OnPropertyChanged(nameof(UpdateStatusText));
            OnPropertyChanged(nameof(UpdateStatusIcon));
            OnPropertyChanged(nameof(UpdateStatusBrush));
            CheckForUpdatesCommand.NotifyCanExecuteChanged();
        }

        public void Dispose()
        {
            if (_shellViewModel is not null)
                _shellViewModel.PropertyChanged -= OnShellPropertyChanged;
        }
    }
}
