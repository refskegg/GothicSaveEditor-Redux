using GSE.Daedalus.Ast;

namespace GSE.Daedalus.Analysis;

public enum DaedalusVariableAccessKind
{
    Write = 0, // =, +=, -=, *=, /= (sowie implizites Setzen eines C_INFO-Dialogs bei Ausführung)
    Read = 1   // ==, !=, <, <=, >, >=, if (VAR), if (!VAR), Npc_KnowsInfo, Ausdrucks-Read
}

public sealed record DaedalusVariableReference(
    string VariableName,
    DaedalusVariableAccessKind AccessKind,
    string FunctionName,
    string? OwnerDialogName,
    string? OwnerNpcDisplayName,
    string? TargetNodeId,
    string ExpressionSummary,
    DaedalusSourceLocation Location);

public sealed record DaedalusVariableBacktrackResult(
    string VariableName,
    string? VariableNodeId,
    IReadOnlyList<DaedalusVariableReference> Writes,
    IReadOnlyList<DaedalusVariableReference> Reads)
{
    public int TotalCount => Writes.Count + Reads.Count;
}
