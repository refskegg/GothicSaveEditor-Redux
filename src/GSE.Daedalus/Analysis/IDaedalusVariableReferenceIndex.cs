using GSE.Daedalus.Ast;
using GSE.Daedalus.Graph;

namespace GSE.Daedalus.Analysis;

public interface IDaedalusVariableReferenceIndex
{
    int IndexedVariableCount { get; }
    DaedalusVariableBacktrackResult Lookup(string variableName);
    bool HasReferences(string variableName);
}

public interface IDaedalusVariableReferenceIndexBuilder
{
    IDaedalusVariableReferenceIndex Build(
        DaedalusParseResult parseResult,
        DaedalusGraph fullGraph,
        CancellationToken ct = default);
}
