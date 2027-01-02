using System;
using System.Collections.Generic;
using GSE.Core.Bridge;

namespace GSE.Desktop.Bridge;

/// <summary>
/// Thread-sichere, lock-freie Bridge der semantisch erkannten Quest-/Story-Variablen
/// vom Daedalus Visualizer zu Save Editor und Save Diff.
/// </summary>
public sealed class DaedalusQuestSymbolBridge : IDaedalusQuestSymbolProvider
{
    private sealed class Snapshot
    {
        public static Snapshot Empty { get; } = new(
            hasLoadedScripts: false,
            loadedScriptsSource: null,
            questVariableNames: new HashSet<string>(StringComparer.OrdinalIgnoreCase));

        public bool HasLoadedScripts { get; }
        public string? LoadedScriptsSource { get; }
        public HashSet<string> QuestVariableNames { get; }

        public Snapshot(
            bool hasLoadedScripts,
            string? loadedScriptsSource,
            HashSet<string> questVariableNames)
        {
            HasLoadedScripts = hasLoadedScripts;
            LoadedScriptsSource = loadedScriptsSource;
            QuestVariableNames = questVariableNames;
        }
    }

    private volatile Snapshot _snapshot = Snapshot.Empty;

    public bool HasLoadedScripts => _snapshot.HasLoadedScripts;
    public string? LoadedScriptsSource => _snapshot.LoadedScriptsSource;
    public int QuestSymbolCount => _snapshot.QuestVariableNames.Count;

    public bool IsQuestVariable(string variableName) =>
        !string.IsNullOrWhiteSpace(variableName) &&
        _snapshot.QuestVariableNames.Contains(variableName);

    public IReadOnlySet<string> GetQuestVariableNames() => _snapshot.QuestVariableNames;

    public void Update(string? sourcePath, IEnumerable<string> questVariableNames)
    {
        ArgumentNullException.ThrowIfNull(questVariableNames);
        var set = new HashSet<string>(questVariableNames, StringComparer.OrdinalIgnoreCase);
        _snapshot = new Snapshot(hasLoadedScripts: true, loadedScriptsSource: sourcePath, questVariableNames: set);
    }

    public void Clear()
    {
        _snapshot = Snapshot.Empty;
    }
}
