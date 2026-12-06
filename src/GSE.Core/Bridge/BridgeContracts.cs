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
