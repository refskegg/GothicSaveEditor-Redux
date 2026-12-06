using GSE.Daedalus.Ast;
using GSE.Daedalus.Graph;

namespace GSE.Daedalus.Search;

public interface IDaedalusSearchIndex
{
    int EntryCount { get; }

    /// <summary>
    /// Führt eine schnelle, rangsortierte Echtzeit-Suche über alle indizierten Symbole aus.
    /// Unterstützt Multi-Token-Queries (Leerzeichen-getrennt, AND-Verknüpfung) sowie
    /// ZenGin-Codepage-gerechte Groß-/Kleinschreibungs- und Diakritika-Toleranz.
    /// </summary>
    IReadOnlyList<DaedalusSearchHit> Search(string query, int maxResults = 30);
}

public interface IDaedalusSearchIndexBuilder
{
    IDaedalusSearchIndex Build(
        DaedalusParseResult parseResult,
        DaedalusGraph fullGraph,
        CancellationToken ct = default);
}
