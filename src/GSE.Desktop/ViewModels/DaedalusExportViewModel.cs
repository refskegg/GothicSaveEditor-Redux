using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GSE.Daedalus.Export;
using GSE.Desktop.Services;

namespace GSE.Desktop.ViewModels
{
    public sealed record DaedalusExportEncodingChoice(DaedalusExportEncoding Encoding, string DisplayName);

    public sealed class DaedalusExportViewModel : ObservableObject
    {
        private string _outputDirectory = string.Empty;
        public string OutputDirectory
        {
            get => _outputDirectory;
            set
            {
                if (SetProperty(ref _outputDirectory, value ?? string.Empty))
                    StartExportCommand.NotifyCanExecuteChanged();
            }
        }

        public IReadOnlyList<DaedalusExportEncodingChoice> EncodingChoices { get; }

        private DaedalusExportEncodingChoice _selectedEncoding;
        public DaedalusExportEncodingChoice SelectedEncoding
        {
            get => _selectedEncoding;
            set => SetProperty(ref _selectedEncoding, value);
        }

        private bool _generateGothicSrc = true;
        public bool GenerateGothicSrc
        {
            get => _generateGothicSrc;
            set => SetProperty(ref _generateGothicSrc, value);
        }

        private bool _groupDialogsByNpc = true;
        public bool GroupDialogsByNpc
        {
            get => _groupDialogsByNpc;
            set => SetProperty(ref _groupDialogsByNpc, value);
        }

        private bool _includeExternalsReference = true;
        public bool IncludeExternalsReference
        {
            get => _includeExternalsReference;
            set => SetProperty(ref _includeExternalsReference, value);
        }

        public event Action? Confirmed;

        public IRelayCommand BrowseFolderCommand { get; }
        public IRelayCommand StartExportCommand { get; }

        public DaedalusExportViewModel()
        {
            EncodingChoices = new[]
            {
                new DaedalusExportEncodingChoice(DaedalusExportEncoding.Windows1252, ResourceServices.GetString("Encoding1252")),
                new DaedalusExportEncodingChoice(DaedalusExportEncoding.Windows1250, ResourceServices.GetString("Encoding1250")),
                new DaedalusExportEncodingChoice(DaedalusExportEncoding.Windows1251, ResourceServices.GetString("Encoding1251")),
                new DaedalusExportEncodingChoice(DaedalusExportEncoding.Utf8, ResourceServices.GetString("DaedalusExportEncodingUtf8"))
            };

            _selectedEncoding = EncodingChoices.FirstOrDefault(c => (int)c.Encoding == Options.CodePage)
                                ?? EncodingChoices[0];

            BrowseFolderCommand = new RelayCommand(() =>
            {
                string? folder = FileService.PickExportFolder();
                if (!string.IsNullOrWhiteSpace(folder))
                    OutputDirectory = folder;
            });

            StartExportCommand = new RelayCommand(
                () => Confirmed?.Invoke(),
                () => !string.IsNullOrWhiteSpace(OutputDirectory));
        }

        public DaedalusExportOptions ToOptions() => new(
            OutputDirectory.Trim(),
            SelectedEncoding.Encoding,
            GenerateGothicSrc,
            GroupDialogsByNpc,
            IncludeExternalsReference);
    }
}
