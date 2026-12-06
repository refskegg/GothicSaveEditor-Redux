namespace GSE.Daedalus.Graph;

public enum DaedalusNodeLiveStatus
{
    Unknown = 0,    // Kein Save aktiv oder Knoten ohne Save-Bezug (z. B. reines Item/Topic)
    Completed = 1,  // Grün (#22C55E): MIS_* == LOG_SUCCESS (2) oder geführter Dialog DIA_* != 0
    Running = 2,    // Blau (#3B82F6): MIS_* == LOG_RUNNING (1)
    Available = 3,  // Gelb/Bernstein (#F59E0B): Offener Dialog DIA_* == 0 mit erfüllten Voraussetzungen
    Failed = 4,     // Rot (#EF4444): MIS_* == LOG_FAILED (3) oder blockiert durch gescheiterte Quest
    Locked = 5      // Grau (#6B7280): MIS_* == 0, LOG_OBSOLETE (4), oder DIA_* == 0 mit unerfüllten Voraussetzungen
}

public sealed record DaedalusNodeLiveState(
    DaedalusNodeLiveStatus Status,
    int? RawValue,
    bool ExistsInSave,
    string? UnmetPrerequisiteSummary = null);
