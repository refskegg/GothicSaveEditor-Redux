using GSE.Daedalus.Ast;

namespace GSE.Daedalus.Analysis;

public interface IDaedalusQuestVariableDetector
{
    IReadOnlyDictionary<string, DaedalusDetectedQuestVariable> Detect(
        DaedalusParseResult parseResult,
        CancellationToken ct = default);
}
