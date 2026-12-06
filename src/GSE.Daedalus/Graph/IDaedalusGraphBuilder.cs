using GSE.Daedalus.Ast;

namespace GSE.Daedalus.Graph;

public interface IDaedalusGraphBuilder
{
    DaedalusGraph BuildFullGraph(DaedalusParseResult parseResult, CancellationToken ct = default);

    /// <summary>
    /// Extrahiert einen fokussierten, übersichtlichen Teilgraphen rund um einen Einstiegsknoten
    /// (Quest, NPC, Dialog oder Variable) bis zur Tiefe maxDepth.
    /// </summary>
    DaedalusGraph ExtractSubgraph(DaedalusGraph fullGraph, string focusNodeId, int maxDepth = 2, int maxNodes = 80);

    /// <summary>
    /// Sucht den passenden Graphenknoten zu einem Savegame-Variablennamen (z.B. "MIS_ARREST" oder "DIA_LESTER_HELLO").
    /// </summary>
    DaedalusGraphNode? FindNodeBySaveVariable(DaedalusGraph fullGraph, string variableName);
}
