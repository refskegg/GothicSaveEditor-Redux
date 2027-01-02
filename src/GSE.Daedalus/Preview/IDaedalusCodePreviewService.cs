using GSE.Core.Bridge;
using GSE.Daedalus.Ast;
using GSE.Daedalus.Graph;

namespace GSE.Daedalus.Preview;

public interface IDaedalusCodePreviewService
{
    DaedalusNodeCodePreview BuildPreview(
        DaedalusParseResult parseResult,
        DaedalusGraphNode node,
        ISaveVariableStateProvider? saveState = null,
        IReadOnlySet<string>? knownQuestVariables = null);

    /// <summary>
    /// Erzeugt eine Code-Vorschau für eine beliebige eigenständige Funktion (z. B. beim
    /// Backtracking-Klick auf eine Nicht-Dialog-Hilfsfunktion wie B_Kapitelwechsel).
    /// </summary>
    DaedalusNodeCodePreview BuildFunctionPreview(
        DaedalusParseResult parseResult,
        string functionName,
        ISaveVariableStateProvider? saveState = null,
        IReadOnlySet<string>? knownQuestVariables = null);
}
