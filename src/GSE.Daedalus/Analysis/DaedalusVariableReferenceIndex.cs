using GSE.Daedalus.Ast;
using GSE.Daedalus.Graph;

namespace GSE.Daedalus.Analysis;

public sealed class DaedalusVariableReferenceIndexBuilder : IDaedalusVariableReferenceIndexBuilder
{
    private const int MaxChoiceDepth = 4;

    public IDaedalusVariableReferenceIndex Build(
        DaedalusParseResult parseResult,
        DaedalusGraph fullGraph,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(parseResult);
        ArgumentNullException.ThrowIfNull(fullGraph);

        // Step A: Reverse map funcName -> (DialogInstanceName, NpcDisplayName)
        var funcToDialog = new Dictionary<string, (string DialogName, string NpcDisplay)>(StringComparer.OrdinalIgnoreCase);

        foreach (DaedalusDialogInfo dlg in parseResult.Dialogs.Values)
        {
            ct.ThrowIfCancellationRequested();

            string npcDisplay = ResolveNpcDisplay(parseResult, dlg.NpcInstance);

            if (!string.IsNullOrWhiteSpace(dlg.ConditionFuncName))
                funcToDialog.TryAdd(dlg.ConditionFuncName, (dlg.InstanceName, npcDisplay));

            if (!string.IsNullOrWhiteSpace(dlg.InformationFuncName))
            {
                funcToDialog.TryAdd(dlg.InformationFuncName, (dlg.InstanceName, npcDisplay));
                var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { dlg.InformationFuncName };
                CollectChoiceFunctions(parseResult, dlg.InformationFuncName, dlg.InstanceName, npcDisplay, funcToDialog, visited, 0, ct);
            }
        }

        // Step B: Collect all writes & reads per variable
        var writesByVar = new Dictionary<string, List<DaedalusVariableReference>>(StringComparer.OrdinalIgnoreCase);
        var readsByVar = new Dictionary<string, List<DaedalusVariableReference>>(StringComparer.OrdinalIgnoreCase);

        foreach (DaedalusFunctionDecl fn in parseResult.Functions.Values)
        {
            ct.ThrowIfCancellationRequested();

            funcToDialog.TryGetValue(fn.Name, out var owner);
            string? ownerDialog = owner.DialogName;
            string? ownerNpc = owner.NpcDisplay;

            // Writes
            foreach (DaedalusVariableWrite w in fn.Writes)
            {
                string? targetNodeId = ResolveTargetNodeId(fullGraph, ownerDialog, w.VariableName);
                string summary = w.ResolvedIntValue.HasValue &&
                                 !w.RawValue.Equals(w.ResolvedIntValue.Value.ToString(), StringComparison.Ordinal)
                    ? $"{w.Operator} {w.RawValue} ({w.ResolvedIntValue.Value})"
                    : $"{w.Operator} {w.RawValue}";

                var reference = new DaedalusVariableReference(
                    w.VariableName,
                    DaedalusVariableAccessKind.Write,
                    fn.Name,
                    ownerDialog,
                    ownerNpc,
                    targetNodeId,
                    summary,
                    fn.Location with { Line = w.Line });

                AddReference(writesByVar, w.VariableName, reference);
            }

            // Reads
            foreach (DaedalusVariableRead r in fn.Reads)
            {
                string? targetNodeId = ResolveTargetNodeId(fullGraph, ownerDialog, r.VariableName);
                string summary = string.IsNullOrWhiteSpace(r.ComparisonOperator)
                    ? "reads"
                    : $"{r.ComparisonOperator} {r.ComparedValue}".Trim();

                var reference = new DaedalusVariableReference(
                    r.VariableName,
                    DaedalusVariableAccessKind.Read,
                    fn.Name,
                    ownerDialog,
                    ownerNpc,
                    targetNodeId,
                    summary,
                    fn.Location with { Line = r.Line });

                AddReference(readsByVar, r.VariableName, reference);
            }

            // Npc_KnowsInfo reads
            foreach (DaedalusFunctionCall call in fn.Calls)
            {
                if (call.FunctionName.Equals("Npc_KnowsInfo", StringComparison.OrdinalIgnoreCase) &&
                    call.Arguments.Count >= 2)
                {
                    string dialogVarName = call.Arguments[1];
                    if (string.IsNullOrWhiteSpace(dialogVarName))
                        continue;

                    string? targetNodeId = ResolveTargetNodeId(fullGraph, ownerDialog, dialogVarName);
                    var reference = new DaedalusVariableReference(
                        dialogVarName,
                        DaedalusVariableAccessKind.Read,
                        fn.Name,
                        ownerDialog,
                        ownerNpc,
                        targetNodeId,
                        $"Npc_KnowsInfo({call.Arguments[0]}, {dialogVarName})",
                        fn.Location with { Line = call.Line });

                    AddReference(readsByVar, dialogVarName, reference);
                }
            }
        }

        // Implicit dialog write: executing a C_INFO dialog sets DIA_* = 1
        foreach (DaedalusDialogInfo dlg in parseResult.Dialogs.Values)
        {
            ct.ThrowIfCancellationRequested();

            if (string.IsNullOrWhiteSpace(dlg.InformationFuncName))
                continue;

            string npcDisplay = ResolveNpcDisplay(parseResult, dlg.NpcInstance);
            string? targetNodeId = fullGraph.NodeById.ContainsKey("dialog:" + dlg.InstanceName)
                ? "dialog:" + dlg.InstanceName
                : null;

            var reference = new DaedalusVariableReference(
                dlg.InstanceName,
                DaedalusVariableAccessKind.Write,
                dlg.InformationFuncName,
                dlg.InstanceName,
                npcDisplay,
                targetNodeId,
                "C_INFO (= 1)",
                dlg.Location);

            AddReference(writesByVar, dlg.InstanceName, reference);
        }

        // Deduplicate & sort deterministically
        var allVarNames = new HashSet<string>(writesByVar.Keys, StringComparer.OrdinalIgnoreCase);
        allVarNames.UnionWith(readsByVar.Keys);

        var results = new Dictionary<string, DaedalusVariableBacktrackResult>(allVarNames.Count, StringComparer.OrdinalIgnoreCase);
        foreach (string varName in allVarNames)
        {
            ct.ThrowIfCancellationRequested();

            IReadOnlyList<DaedalusVariableReference> writes = writesByVar.TryGetValue(varName, out var wList)
                ? DeduplicateAndSort(wList)
                : Array.Empty<DaedalusVariableReference>();

            IReadOnlyList<DaedalusVariableReference> reads = readsByVar.TryGetValue(varName, out var rList)
                ? DeduplicateAndSort(rList)
                : Array.Empty<DaedalusVariableReference>();

            string? varNodeId = ResolveVariableNodeId(fullGraph, varName);

            results[varName] = new DaedalusVariableBacktrackResult(varName, varNodeId, writes, reads);
        }

        return new DaedalusVariableReferenceIndex(results, fullGraph);
    }

    private static void CollectChoiceFunctions(
        DaedalusParseResult parseResult,
        string funcName,
        string dialogName,
        string npcDisplay,
        Dictionary<string, (string DialogName, string NpcDisplay)> funcToDialog,
        HashSet<string> visited,
        int depth,
        CancellationToken ct)
    {
        if (depth >= MaxChoiceDepth)
            return;

        if (!parseResult.Functions.TryGetValue(funcName, out DaedalusFunctionDecl? fn))
            return;

        foreach (DaedalusFunctionCall call in fn.Calls)
        {
            ct.ThrowIfCancellationRequested();

            if (call.FunctionName.Equals("Info_AddChoice", StringComparison.OrdinalIgnoreCase) &&
                call.Arguments.Count >= 3)
            {
                string choiceFunc = call.Arguments[2].Trim();
                if (!string.IsNullOrWhiteSpace(choiceFunc) && visited.Add(choiceFunc))
                {
                    funcToDialog.TryAdd(choiceFunc, (dialogName, npcDisplay));
                    CollectChoiceFunctions(parseResult, choiceFunc, dialogName, npcDisplay, funcToDialog, visited, depth + 1, ct);
                }
            }
        }
    }

    private static string ResolveNpcDisplay(DaedalusParseResult parseResult, string npcInstance)
    {
        if (!string.IsNullOrWhiteSpace(npcInstance) &&
            parseResult.Npcs.TryGetValue(npcInstance, out DaedalusNpcInfo? npc) &&
            !string.IsNullOrWhiteSpace(npc.DisplayName))
        {
            return npc.DisplayName;
        }
        return npcInstance;
    }

    private static string? ResolveTargetNodeId(DaedalusGraph fullGraph, string? ownerDialog, string variableName)
    {
        if (!string.IsNullOrWhiteSpace(ownerDialog))
        {
            string dlgId = "dialog:" + ownerDialog;
            if (fullGraph.NodeById.ContainsKey(dlgId))
                return dlgId;
        }

        return ResolveVariableNodeId(fullGraph, variableName);
    }

    internal static string? ResolveVariableNodeId(DaedalusGraph fullGraph, string variableName)
    {
        string questId = "quest:" + variableName;
        if (fullGraph.NodeById.ContainsKey(questId))
            return questId;

        string varId = "var:" + variableName;
        if (fullGraph.NodeById.ContainsKey(varId))
            return varId;

        string dlgId = "dialog:" + variableName;
        if (fullGraph.NodeById.ContainsKey(dlgId))
            return dlgId;

        return null;
    }

    private static void AddReference(
        Dictionary<string, List<DaedalusVariableReference>> dict,
        string varName,
        DaedalusVariableReference reference)
    {
        if (!dict.TryGetValue(varName, out var list))
        {
            list = [];
            dict[varName] = list;
        }
        list.Add(reference);
    }

    private static IReadOnlyList<DaedalusVariableReference> DeduplicateAndSort(List<DaedalusVariableReference> items)
    {
        var seen = new HashSet<(DaedalusVariableAccessKind, string, int, string)>();
        var result = new List<DaedalusVariableReference>(items.Count);

        foreach (DaedalusVariableReference item in items)
        {
            var key = (item.AccessKind, item.FunctionName.ToUpperInvariant(), item.Location.Line, item.ExpressionSummary);
            if (seen.Add(key))
                result.Add(item);
        }

        result.Sort((a, b) =>
        {
            bool aHasDlg = !string.IsNullOrWhiteSpace(a.OwnerDialogName);
            bool bHasDlg = !string.IsNullOrWhiteSpace(b.OwnerDialogName);
            int cmp = bHasDlg.CompareTo(aHasDlg);
            if (cmp != 0) return cmp;
            cmp = StringComparer.OrdinalIgnoreCase.Compare(a.FunctionName, b.FunctionName);
            if (cmp != 0) return cmp;
            return a.Location.Line.CompareTo(b.Location.Line);
        });

        return result;
    }
}

public sealed class DaedalusVariableReferenceIndex : IDaedalusVariableReferenceIndex
{
    private readonly IReadOnlyDictionary<string, DaedalusVariableBacktrackResult> _results;
    private readonly DaedalusGraph _fullGraph;

    internal DaedalusVariableReferenceIndex(
        IReadOnlyDictionary<string, DaedalusVariableBacktrackResult> results,
        DaedalusGraph fullGraph)
    {
        _results = results;
        _fullGraph = fullGraph;
    }

    public int IndexedVariableCount => _results.Count;

    public bool HasReferences(string variableName)
    {
        if (string.IsNullOrWhiteSpace(variableName))
            return false;
        return _results.ContainsKey(variableName);
    }

    public DaedalusVariableBacktrackResult Lookup(string variableName)
    {
        if (!string.IsNullOrWhiteSpace(variableName) &&
            _results.TryGetValue(variableName, out DaedalusVariableBacktrackResult? result))
        {
            return result;
        }

        string? varNodeId = string.IsNullOrWhiteSpace(variableName)
            ? null
            : DaedalusVariableReferenceIndexBuilder.ResolveVariableNodeId(_fullGraph, variableName);

        return new DaedalusVariableBacktrackResult(
            variableName ?? string.Empty,
            varNodeId,
            Array.Empty<DaedalusVariableReference>(),
            Array.Empty<DaedalusVariableReference>());
    }
}
