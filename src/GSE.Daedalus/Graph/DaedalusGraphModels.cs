using GSE.Daedalus.Ast;

namespace GSE.Daedalus.Graph;

public enum DaedalusNodeKind
{
    Quest,     // MIS_*
    Dialog,    // C_INFO (DIA_*)
    Npc,       // C_NPC / Npc_Default
    Item,      // C_Item
    LogTopic,  // TOPIC_*
    Variable   // sonstige Skript-Variable
}

public enum DaedalusEdgeKind
{
    BelongsToNpc,      // Dialog -> NPC
    RequiresVariable,  // Variable/Quest -> Dialog (Condition liest Variable)
    SetsVariable,      // Dialog -> Variable/Quest (Information schreibt Variable)
    RequiresDialog,    // Dialog A -> Dialog B (Npc_KnowsInfo)
    CreatesLogTopic,   // Dialog -> LogTopic (Log_CreateTopic)
    AddsLogEntry,      // Dialog -> LogTopic (B_LogEntry)
    ReferencesItem,    // Dialog -> Item (Npc_HasItems / CreateInvItems / B_GiveInvItems)
    ChecksNpcDead      // NPC -> Dialog (Npc_IsDead)
}

public sealed record DaedalusGraphNode(
    string Id,
    DaedalusNodeKind Kind,
    string Label,
    string? Subtitle,
    string? LinkedSaveVariableName,
    DaedalusSourceLocation? Location,
    IReadOnlyDictionary<string, string> Metadata);

public sealed record DaedalusGraphEdge(
    string SourceId,
    string TargetId,
    DaedalusEdgeKind Kind,
    string Label);

public sealed class DaedalusGraph
{
    public required IReadOnlyList<DaedalusGraphNode> Nodes { get; init; }
    public required IReadOnlyList<DaedalusGraphEdge> Edges { get; init; }
    public required IReadOnlyDictionary<string, DaedalusGraphNode> NodeById { get; init; }
}
