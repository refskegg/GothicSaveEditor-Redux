namespace GSE.Core.Bridge;

public enum WorkspaceTab
{
    SaveEditor = 0,
    SaveDiff = 1,
    DaedalusVisualizer = 2
}

/// <summary>
/// Marker-Interface für alle typsicheren Live-Bridge-Events.
/// </summary>
public interface IGseEvent { }

/// <summary>
/// In-Process Event-Bus zur entkoppelten Kommunikation zwischen Modulen in GSE.Desktop.
/// Thread-safe; Subscribe liefert ein IDisposable zum sauberen Abmelden.
/// </summary>
public interface IGseEventBus
{
    IDisposable Subscribe<TEvent>(Action<TEvent> handler) where TEvent : IGseEvent;
    void Publish<TEvent>(TEvent evt) where TEvent : IGseEvent;
}

/// <summary>
/// Read-only Zugriff auf den aktuell im Save Editor geladenen Spielstand.
/// Wird von GSE.Desktop implementiert und vom Daedalus Visualizer sowie Save Diff genutzt,
/// ohne dass GSE.Daedalus eine Abhängigkeit zu GSE.SaveGame benötigt.
/// </summary>
public interface ISaveVariableStateProvider
{
    bool HasActiveSave { get; }
    string? ActiveSaveFilePath { get; }
    bool TryGetValue(string fullVariableName, out int value);
    IReadOnlyDictionary<string, int> GetSnapshot();
}

public sealed record NavigateToWorkspaceEvent(WorkspaceTab TargetTab) : IGseEvent;

public sealed record FocusSaveVariableRequestEvent(
    string VariableName,
    bool SwitchToSaveEditor = true) : IGseEvent;

public sealed record InspectInDaedalusRequestEvent(
    string SymbolName,
    bool SwitchToVisualizer = true) : IGseEvent;

public sealed record ApplyVariableValueRequestEvent(
    string VariableName,
    int NewValue,
    string SourceModule) : IGseEvent;

public sealed record ActiveSaveChangedEvent(
    string? FilePath,
    int VariableCount) : IGseEvent;

public sealed record ActiveSaveVariableChangedEvent(
    string FullName,
    int OldValue,
    int NewValue) : IGseEvent;

public sealed record LanguageChangedEvent(string LanguageName) : IGseEvent;

public sealed record BacktrackVariableRequestEvent(
    string VariableName,
    bool SwitchToVisualizer = true) : IGseEvent;

/// <summary>
/// Read-only Bereitstellung semantisch erkannter Quest-/Story-Variablen aus aktuell
/// geladenen Daedalus-Skripten (GOTHIC.DAT / .MOD / .VDF / .d-Ordner).
/// Wird von GSE.Desktop implementiert und von GSE.SaveGame / SaveEditor / SaveDiff
/// konsumiert, ohne dass GSE.SaveGame eine Abhängigkeit zu GSE.Daedalus benötigt.
/// </summary>
public interface IDaedalusQuestSymbolProvider
{
    bool HasLoadedScripts { get; }
    string? LoadedScriptsSource { get; }
    int QuestSymbolCount { get; }
    bool IsQuestVariable(string variableName);
    IReadOnlySet<string> GetQuestVariableNames();
}

/// <summary>
/// Wird publiziert, sobald Daedalus-Skripte geladen oder entladen wurden und sich
/// die Menge der semantisch erkannter Quest-Variablen geändert hat.
/// </summary>
public sealed record DaedalusQuestSymbolsChangedEvent(
    string? SourcePath,
    int QuestSymbolCount) : IGseEvent;

/// <summary>
/// Ermöglicht anderen Workspaces (z. B. dem Quest-Hinweisbanner im Save Editor),
/// direkt das Öffnen einer GOTHIC.DAT / .MOD / .VDF-Datei im Daedalus-Loader anzustoßen.
/// </summary>
public sealed record OpenDaedalusScriptsRequestEvent(
    bool PromptBinaryOrArchive = true,
    bool SwitchToVisualizer = false) : IGseEvent;
