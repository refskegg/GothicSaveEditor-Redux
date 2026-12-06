using System;
using System.Collections.Generic;
using GSE.Core.Bridge;
using GSE.Desktop.ViewModels;

namespace GSE.Desktop.Bridge
{
    public sealed class ActiveSaveStateBridge : ISaveVariableStateProvider
    {
        private readonly SaveEditorViewModel _saveEditor;

        public ActiveSaveStateBridge(SaveEditorViewModel saveEditor)
        {
            _saveEditor = saveEditor ?? throw new ArgumentNullException(nameof(saveEditor));
        }

        public bool HasActiveSave => _saveEditor.OpenedSaveGame != null;

        public string? ActiveSaveFilePath => _saveEditor.OpenedSaveGame?.FilePath;

        public bool TryGetValue(string fullVariableName, out int value)
        {
            value = 0;
            var save = _saveEditor.OpenedSaveGame;
            if (save == null || string.IsNullOrWhiteSpace(fullVariableName))
                return false;

            foreach (var v in save.VariablesList)
            {
                if (string.Equals(v.FullName, fullVariableName, StringComparison.OrdinalIgnoreCase))
                {
                    value = v.Value;
                    return true;
                }
            }

            return false;
        }

        public IReadOnlyDictionary<string, int> GetSnapshot()
        {
            var save = _saveEditor.OpenedSaveGame;
            if (save == null)
                return new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            var dict = new Dictionary<string, int>(save.VariablesList.Count, StringComparer.OrdinalIgnoreCase);
            foreach (var v in save.VariablesList)
            {
                dict.TryAdd(v.FullName, v.Value);
            }
            return dict;
        }
    }
}
