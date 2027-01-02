using System.Globalization;
using GSE.Core.Bridge;

namespace GSE.Daedalus.Graph;

public sealed class DaedalusLiveStateEvaluator : IDaedalusLiveStateEvaluator
{
    private const int LogRunning = 1;
    private const int LogSuccess = 2;
    private const int LogFailed = 3;
    private const int LogObsolete = 4;

    public DaedalusNodeLiveState Evaluate(
        DaedalusGraph graph,
        DaedalusGraphNode node,
        ISaveVariableStateProvider saveState)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(saveState);

        if (!saveState.HasActiveSave || string.IsNullOrWhiteSpace(node.LinkedSaveVariableName))
            return new DaedalusNodeLiveState(DaedalusNodeLiveStatus.Unknown, null, false);

        string varName = node.LinkedSaveVariableName;
        bool exists = saveState.TryGetValue(varName, out int rawValue);
        int effectiveVal = exists ? rawValue : 0;

        switch (node.Kind)
        {
            case DaedalusNodeKind.Quest:
                return EvaluateQuest(effectiveVal, exists);

            case DaedalusNodeKind.Dialog:
                return EvaluateDialog(graph, node, saveState, effectiveVal, exists);

            case DaedalusNodeKind.Variable:
                return new DaedalusNodeLiveState(
                    effectiveVal != 0 ? DaedalusNodeLiveStatus.Running : DaedalusNodeLiveStatus.Locked,
                    effectiveVal,
                    exists);

            default:
                return new DaedalusNodeLiveState(DaedalusNodeLiveStatus.Unknown, null, false);
        }
    }

    private static DaedalusNodeLiveState EvaluateQuest(int val, bool exists)
    {
        DaedalusNodeLiveStatus status = val switch
        {
            0 => DaedalusNodeLiveStatus.Locked,
            LogRunning => DaedalusNodeLiveStatus.Running,
            LogSuccess => DaedalusNodeLiveStatus.Completed,
            LogFailed => DaedalusNodeLiveStatus.Failed,
            LogObsolete => DaedalusNodeLiveStatus.Locked,
            > LogObsolete => DaedalusNodeLiveStatus.Running,
            _ => DaedalusNodeLiveStatus.Locked
        };
        return new DaedalusNodeLiveState(status, val, exists);
    }

    private static DaedalusNodeLiveState EvaluateDialog(
        DaedalusGraph graph,
        DaedalusGraphNode node,
        ISaveVariableStateProvider saveState,
        int val,
        bool exists)
    {
        if (val != 0)
            return new DaedalusNodeLiveState(DaedalusNodeLiveStatus.Completed, val, exists);

        bool hasFailedPrereq = false;
        string? unmetSummary = null;

        foreach (DaedalusGraphEdge edge in graph.Edges)
        {
            if (!edge.TargetId.Equals(node.Id, StringComparison.OrdinalIgnoreCase))
                continue;

            if (edge.Kind == DaedalusEdgeKind.RequiresDialog)
            {
                if (graph.NodeById.TryGetValue(edge.SourceId, out DaedalusGraphNode? reqDlg) &&
                    !string.IsNullOrWhiteSpace(reqDlg.LinkedSaveVariableName))
                {
                    bool reqKnown = saveState.TryGetValue(reqDlg.LinkedSaveVariableName, out int reqVal) && reqVal != 0;
                    if (!reqKnown)
                        unmetSummary ??= reqDlg.Label;
                }
            }
            else if (edge.Kind == DaedalusEdgeKind.RequiresVariable)
            {
                if (!graph.NodeById.TryGetValue(edge.SourceId, out DaedalusGraphNode? varNode) ||
                    string.IsNullOrWhiteSpace(varNode.LinkedSaveVariableName))
                {
                    continue;
                }

                if (!TryParseCondition(edge.Label, out string op, out int expectedVal))
                    continue;

                int actualVal = saveState.TryGetValue(varNode.LinkedSaveVariableName, out int sv) ? sv : 0;
                if (!EvaluateComparison(actualVal, op, expectedVal))
                {
                    unmetSummary ??= $"{varNode.Label} {edge.Label}";

                    if (varNode.Kind == DaedalusNodeKind.Quest &&
                        actualVal == LogFailed &&
                        op == "==" &&
                        expectedVal is LogRunning or LogSuccess)
                    {
                        hasFailedPrereq = true;
                    }
                }
            }
        }

        if (hasFailedPrereq)
            return new DaedalusNodeLiveState(DaedalusNodeLiveStatus.Failed, val, exists, unmetSummary);

        if (unmetSummary is not null)
            return new DaedalusNodeLiveState(DaedalusNodeLiveStatus.Locked, val, exists, unmetSummary);

        return new DaedalusNodeLiveState(DaedalusNodeLiveStatus.Available, val, exists);
    }

    private static bool TryParseCondition(string? label, out string op, out int expectedValue)
    {
        op = string.Empty;
        expectedValue = 0;

        if (string.IsNullOrWhiteSpace(label))
            return false;

        string trimmed = label.Trim();
        string[] operators = ["==", "!=", "<=", ">=", "<", ">"];
        string? matchedOp = null;

        foreach (string candidate in operators)
        {
            if (trimmed.StartsWith(candidate, StringComparison.Ordinal))
            {
                matchedOp = candidate;
                break;
            }
        }

        if (matchedOp is null)
            return false;

        string rhs = trimmed[matchedOp.Length..].Trim();
        if (!TryResolveConstantOrInt(rhs, out expectedValue))
            return false;

        op = matchedOp;
        return true;
    }

    private static bool TryResolveConstantOrInt(string rhs, out int value)
    {
        if (int.TryParse(rhs, NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
            return true;

        if (rhs.Equals("LOG_RUNNING", StringComparison.OrdinalIgnoreCase)) { value = LogRunning; return true; }
        if (rhs.Equals("LOG_SUCCESS", StringComparison.OrdinalIgnoreCase)) { value = LogSuccess; return true; }
        if (rhs.Equals("LOG_FAILED", StringComparison.OrdinalIgnoreCase)) { value = LogFailed; return true; }
        if (rhs.Equals("LOG_OBSOLETE", StringComparison.OrdinalIgnoreCase)) { value = LogObsolete; return true; }
        if (rhs.Equals("TRUE", StringComparison.OrdinalIgnoreCase)) { value = 1; return true; }
        if (rhs.Equals("FALSE", StringComparison.OrdinalIgnoreCase)) { value = 0; return true; }

        value = 0;
        return false;
    }

    private static bool EvaluateComparison(int actual, string op, int expected) => op switch
    {
        "==" => actual == expected,
        "!=" => actual != expected,
        "<" => actual < expected,
        "<=" => actual <= expected,
        ">" => actual > expected,
        ">=" => actual >= expected,
        _ => true
    };
}
