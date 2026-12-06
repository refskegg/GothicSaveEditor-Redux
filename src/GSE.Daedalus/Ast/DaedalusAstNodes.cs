namespace GSE.Daedalus.Ast;

public sealed record DaedalusSourceLocation(string FilePath, int Line, int Column);

public enum DaedalusDiagnosticSeverity { Info, Warning, Error }

public sealed record DaedalusParseDiagnostic(
    DaedalusDiagnosticSeverity Severity,
    string Message,
    DaedalusSourceLocation Location);

public sealed record DaedalusConstantDecl(
    string Name,
    string ValueType,
    string RawValue,
    int? IntValue,
    DaedalusSourceLocation Location);

public sealed record DaedalusVariableDecl(
    string Name,
    string ValueType,
    int? ArraySize,
    DaedalusSourceLocation Location);

public sealed record DaedalusVariableRead(
    string VariableName,
    string? ComparisonOperator,
    string? ComparedValue,
    int Line);

public sealed record DaedalusVariableWrite(
    string VariableName,
    string Operator,
    string RawValue,
    int? ResolvedIntValue,
    int Line);

public sealed record DaedalusFunctionCall(
    string FunctionName,
    IReadOnlyList<string> Arguments,
    int Line);

public sealed record DaedalusFunctionDecl(
    string Name,
    string ReturnType,
    IReadOnlyList<DaedalusVariableRead> Reads,
    IReadOnlyList<DaedalusVariableWrite> Writes,
    IReadOnlyList<DaedalusFunctionCall> Calls,
    string BodySnippet,
    DaedalusSourceLocation Location);

public sealed record DaedalusDialogInfo(
    string InstanceName,
    string NpcInstance,
    int? Nr,
    string? ConditionFuncName,
    string? InformationFuncName,
    string? Description,
    bool Permanent,
    bool Important,
    DaedalusSourceLocation Location);

public sealed record DaedalusNpcInfo(
    string InstanceName,
    string DisplayName,
    string BaseType,
    int? Id,
    DaedalusSourceLocation Location);

public sealed record DaedalusItemInfo(
    string InstanceName,
    string DisplayName,
    string? Description,
    string BaseType,
    DaedalusSourceLocation Location);

public sealed record DaedalusLogEntry(
    string TopicKey,
    string Text,
    string SourceFunctionName,
    DaedalusSourceLocation Location);

public sealed record DaedalusLogTopic(
    string TopicKey,
    string DisplayTitle,
    string? LogCategory,
    IReadOnlyList<DaedalusLogEntry> Entries,
    DaedalusSourceLocation Location);

public sealed record DaedalusParseProgress(
    int ProcessedFiles,
    int TotalFiles,
    string CurrentFileName)
{
    public double Ratio => TotalFiles <= 0 ? 0.0 : (double)ProcessedFiles / TotalFiles;
}
