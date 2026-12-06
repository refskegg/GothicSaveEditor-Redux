using GSE.Daedalus.Ast;

namespace GSE.Daedalus.Preview;

public sealed record DaedalusLiveVariableAnnotation(
    string VariableName,
    int? CurrentValue,
    bool ExistsInSave,
    string? SemanticLabel,
    bool IsQuestVariable,
    bool IsDialogVariable);

public sealed record DaedalusCodePreviewSection(
    string Title,
    string SymbolName,
    string CodeText,
    string AnnotatedCodeText,
    DaedalusSourceLocation? Location,
    IReadOnlyList<DaedalusLiveVariableAnnotation> ReferencedVariables);

public sealed record DaedalusNodeCodePreview(
    string NodeId,
    string HeaderTitle,
    string SourceOriginDisplay,
    IReadOnlyList<DaedalusCodePreviewSection> Sections,
    IReadOnlyList<DaedalusLiveVariableAnnotation> AllReferencedVariables);
