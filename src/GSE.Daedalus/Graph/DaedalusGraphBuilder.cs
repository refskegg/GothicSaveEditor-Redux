using GSE.Daedalus.Analysis;
using GSE.Daedalus.Ast;

namespace GSE.Daedalus.Graph;

public sealed class DaedalusGraphBuilder : IDaedalusGraphBuilder
{
    private readonly IDaedalusQuestVariableDetector _questDetector;

    public DaedalusGraphBuilder(IDaedalusQuestVariableDetector? questDetector = null)
    {
        _questDetector = questDetector ?? new DaedalusQuestVariableDetector();
    }

    public DaedalusGraph BuildFullGraph(DaedalusParseResult parseResult, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(parseResult);

        IReadOnlyDictionary<string, DaedalusDetectedQuestVariable> detectedQuests =
            _questDetector.Detect(parseResult, ct);

        var nodes = new Dictionary<string, DaedalusGraphNode>(StringComparer.OrdinalIgnoreCase);
        var edges = new List<DaedalusGraphEdge>();
        var edgeDedup = new HashSet<(string Source, string Target, DaedalusEdgeKind Kind, string Label)>();

        void AddEdge(string src, string dst, DaedalusEdgeKind kind, string label)
        {
            if (src.Equals(dst, StringComparison.OrdinalIgnoreCase))
                return;
            if (edgeDedup.Add((src, dst, kind, label)))
                edges.Add(new DaedalusGraphEdge(src, dst, kind, label));
        }

        DaedalusGraphNode EnsureVariableOrQuestNode(string varName, DaedalusSourceLocation? loc = null)
        {
            bool isDetectedQuest = detectedQuests.TryGetValue(varName, out DaedalusDetectedQuestVariable? questInfo);
            bool isQuest = isDetectedQuest || varName.StartsWith("MIS_", StringComparison.OrdinalIgnoreCase);
            string prefix = isQuest ? "quest:" : "var:";
            string id = prefix + varName;

            if (nodes.TryGetValue(id, out var existing))
                return existing;

            if (!isQuest && nodes.TryGetValue("quest:" + varName, out var q))
                return q;

            string subtitle;
            if (!isQuest)
            {
                subtitle = "Variable";
            }
            else if (varName.StartsWith("MIS_", StringComparison.OrdinalIgnoreCase))
            {
                subtitle = "Quest (MIS_)";
            }
            else if (questInfo?.Reasons.HasFlag(DaedalusQuestDetectionReason.LogTopicCoupling) == true)
            {
                subtitle = "Quest (Journal)";
            }
            else if (questInfo?.Reasons.HasFlag(DaedalusQuestDetectionReason.DialogStateCoupling) == true)
            {
                subtitle = "Quest (Dialog)";
            }
            else
            {
                subtitle = "Quest / Story";
            }

            var meta = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (isQuest)
            {
                meta["QuestDetection"] = (questInfo?.Reasons ?? DaedalusQuestDetectionReason.MisPrefix).ToString();
                if (!string.IsNullOrWhiteSpace(questInfo?.LinkedTopicKey))
                    meta["LinkedTopic"] = questInfo.LinkedTopicKey;
            }

            var node = new DaedalusGraphNode(
                Id: id,
                Kind: isQuest ? DaedalusNodeKind.Quest : DaedalusNodeKind.Variable,
                Label: varName,
                Subtitle: subtitle,
                LinkedSaveVariableName: varName,
                Location: loc,
                Metadata: meta);
            nodes[id] = node;
            return node;
        }

        DaedalusGraphNode EnsureNpcNode(string npcInstance)
        {
            string id = "npc:" + npcInstance;
            if (nodes.TryGetValue(id, out var existing))
                return existing;

            parseResult.Npcs.TryGetValue(npcInstance, out var info);
            var node = new DaedalusGraphNode(
                Id: id,
                Kind: DaedalusNodeKind.Npc,
                Label: info?.DisplayName ?? npcInstance,
                Subtitle: info != null ? $"{npcInstance} ({info.BaseType})" : npcInstance,
                LinkedSaveVariableName: null,
                Location: info?.Location,
                Metadata: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Instance"] = npcInstance
                });
            nodes[id] = node;
            return node;
        }

        DaedalusGraphNode EnsureLogTopicNode(string topicKey)
        {
            string id = "topic:" + topicKey;
            if (nodes.TryGetValue(id, out var existing))
                return existing;

            parseResult.LogTopics.TryGetValue(topicKey, out var topic);
            var node = new DaedalusGraphNode(
                Id: id,
                Kind: DaedalusNodeKind.LogTopic,
                Label: topic?.DisplayTitle ?? topicKey,
                Subtitle: topicKey,
                LinkedSaveVariableName: null,
                Location: topic?.Location,
                Metadata: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["TopicKey"] = topicKey
                });
            nodes[id] = node;
            return node;
        }

        DaedalusGraphNode EnsureItemNode(string itemInstance)
        {
            string id = "item:" + itemInstance;
            if (nodes.TryGetValue(id, out var existing))
                return existing;

            parseResult.Items.TryGetValue(itemInstance, out var item);
            var node = new DaedalusGraphNode(
                Id: id,
                Kind: DaedalusNodeKind.Item,
                Label: item?.DisplayName ?? itemInstance,
                Subtitle: itemInstance,
                LinkedSaveVariableName: null,
                Location: item?.Location,
                Metadata: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Instance"] = itemInstance
                });
            nodes[id] = node;
            return node;
        }

        // 1. Seed declared NPCs, Items, LogTopics, and all detected Quest/Story variables
        foreach (var npc in parseResult.Npcs.Values)
            EnsureNpcNode(npc.InstanceName);

        foreach (var item in parseResult.Items.Values)
            EnsureItemNode(item.InstanceName);

        foreach (var topic in parseResult.LogTopics.Values)
            EnsureLogTopicNode(topic.TopicKey);

        foreach (var q in detectedQuests.Values)
        {
            parseResult.Variables.TryGetValue(q.VariableName, out var decl);
            EnsureVariableOrQuestNode(q.VariableName, decl?.Location);
        }

        // 2. Build Dialog nodes and connect Condition + Information (+ Info_AddChoice)
        foreach (var dlg in parseResult.Dialogs.Values)
        {
            ct.ThrowIfCancellationRequested();

            string dlgId = "dialog:" + dlg.InstanceName;
            var dlgMeta = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Instance"] = dlg.InstanceName,
                ["Npc"] = dlg.NpcInstance
            };
            if (!string.IsNullOrEmpty(dlg.ConditionFuncName))
                dlgMeta["Condition"] = dlg.ConditionFuncName;
            if (!string.IsNullOrEmpty(dlg.InformationFuncName))
                dlgMeta["Information"] = dlg.InformationFuncName;
            if (!string.IsNullOrEmpty(dlg.Description))
                dlgMeta["Description"] = dlg.Description;

            nodes[dlgId] = new DaedalusGraphNode(
                Id: dlgId,
                Kind: DaedalusNodeKind.Dialog,
                Label: string.IsNullOrWhiteSpace(dlg.Description) ? dlg.InstanceName : dlg.Description,
                Subtitle: $"{dlg.InstanceName} ({dlg.NpcInstance})",
                LinkedSaveVariableName: dlg.InstanceName,
                Location: dlg.Location,
                Metadata: dlgMeta);

            if (!string.IsNullOrWhiteSpace(dlg.NpcInstance))
            {
                var npcNode = EnsureNpcNode(dlg.NpcInstance);
                AddEdge(dlgId, npcNode.Id, DaedalusEdgeKind.BelongsToNpc, "NPC");
            }

            // Condition function
            if (!string.IsNullOrWhiteSpace(dlg.ConditionFuncName) &&
                parseResult.Functions.TryGetValue(dlg.ConditionFuncName, out var condFn))
            {
                ProcessConditionFunction(condFn, dlgId, EnsureVariableOrQuestNode, EnsureNpcNode, EnsureItemNode, AddEdge, nodes);
            }

            // Information function + transitive Info_AddChoice (max depth 3, cycle-safe)
            if (!string.IsNullOrWhiteSpace(dlg.InformationFuncName))
            {
                var visitedFuncs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                ProcessInformationFunctionRecursive(
                    dlg.InformationFuncName,
                    dlgId,
                    depth: 0,
                    maxChoiceDepth: 3,
                    visitedFuncs,
                    parseResult,
                    EnsureVariableOrQuestNode,
                    EnsureLogTopicNode,
                    EnsureItemNode,
                    AddEdge);
            }
        }

        return new DaedalusGraph
        {
            Nodes = nodes.Values.ToList(),
            Edges = edges,
            NodeById = nodes
        };
    }

    private static void ProcessConditionFunction(
        DaedalusFunctionDecl condFn,
        string dlgId,
        Func<string, DaedalusSourceLocation?, DaedalusGraphNode> ensureVar,
        Func<string, DaedalusGraphNode> ensureNpc,
        Func<string, DaedalusGraphNode> ensureItem,
        Action<string, string, DaedalusEdgeKind, string> addEdge,
        Dictionary<string, DaedalusGraphNode> nodes)
    {
        foreach (var read in condFn.Reads)
        {
            var varNode = ensureVar(read.VariableName, null);
            string label = string.IsNullOrEmpty(read.ComparisonOperator)
                ? "reads"
                : $"{read.ComparisonOperator} {read.ComparedValue}".Trim();
            addEdge(varNode.Id, dlgId, DaedalusEdgeKind.RequiresVariable, label);
        }

        foreach (var call in condFn.Calls)
        {
            if (call.FunctionName.Equals("Npc_KnowsInfo", StringComparison.OrdinalIgnoreCase) && call.Arguments.Count >= 2)
            {
                string reqDlgId = "dialog:" + call.Arguments[1];
                if (!nodes.ContainsKey(reqDlgId))
                {
                    nodes[reqDlgId] = new DaedalusGraphNode(
                        reqDlgId, DaedalusNodeKind.Dialog, call.Arguments[1], call.Arguments[1],
                        call.Arguments[1], null, new Dictionary<string, string>());
                }
                addEdge(reqDlgId, dlgId, DaedalusEdgeKind.RequiresDialog, "KnowsInfo");
            }
            else if (call.FunctionName.Equals("Npc_IsDead", StringComparison.OrdinalIgnoreCase) && call.Arguments.Count >= 1)
            {
                var npcNode = ensureNpc(call.Arguments[0]);
                addEdge(npcNode.Id, dlgId, DaedalusEdgeKind.ChecksNpcDead, "IsDead");
            }
            else if (call.FunctionName.Equals("Npc_HasItems", StringComparison.OrdinalIgnoreCase) && call.Arguments.Count >= 2)
            {
                var itemNode = ensureItem(call.Arguments[1]);
                addEdge(dlgId, itemNode.Id, DaedalusEdgeKind.ReferencesItem, "HasItems");
            }
        }
    }

    private static void ProcessInformationFunctionRecursive(
        string funcName,
        string dlgId,
        int depth,
        int maxChoiceDepth,
        HashSet<string> visitedFuncs,
        DaedalusParseResult parseResult,
        Func<string, DaedalusSourceLocation?, DaedalusGraphNode> ensureVar,
        Func<string, DaedalusGraphNode> ensureTopic,
        Func<string, DaedalusGraphNode> ensureItem,
        Action<string, string, DaedalusEdgeKind, string> addEdge)
    {
        if (depth > maxChoiceDepth || !visitedFuncs.Add(funcName))
            return;

        if (!parseResult.Functions.TryGetValue(funcName, out var fn))
            return;

        foreach (var write in fn.Writes)
        {
            var varNode = ensureVar(write.VariableName, null);
            addEdge(dlgId, varNode.Id, DaedalusEdgeKind.SetsVariable, $"{write.Operator} {write.RawValue}".Trim());
        }

        foreach (var call in fn.Calls)
        {
            if (call.FunctionName.Equals("Log_CreateTopic", StringComparison.OrdinalIgnoreCase) && call.Arguments.Count >= 1)
            {
                var topicNode = ensureTopic(call.Arguments[0]);
                string label = call.Arguments.Count >= 2 ? call.Arguments[1] : "CreateTopic";
                addEdge(dlgId, topicNode.Id, DaedalusEdgeKind.CreatesLogTopic, label);
            }
            else if ((call.FunctionName.Equals("B_LogEntry", StringComparison.OrdinalIgnoreCase) ||
                      call.FunctionName.Equals("Log_AddEntry", StringComparison.OrdinalIgnoreCase)) &&
                     call.Arguments.Count >= 1)
            {
                var topicNode = ensureTopic(call.Arguments[0]);
                addEdge(dlgId, topicNode.Id, DaedalusEdgeKind.AddsLogEntry, "LogEntry");
            }
            else if (call.FunctionName.Equals("Log_SetTopicStatus", StringComparison.OrdinalIgnoreCase) &&
                     call.Arguments.Count >= 1)
            {
                var topicNode = ensureTopic(call.Arguments[0]);
                string label = call.Arguments.Count >= 2 ? call.Arguments[1] : "SetTopicStatus";
                addEdge(dlgId, topicNode.Id, DaedalusEdgeKind.AddsLogEntry, label);
            }
            else if ((call.FunctionName.Equals("CreateInvItems", StringComparison.OrdinalIgnoreCase) ||
                      call.FunctionName.Equals("Npc_HasItems", StringComparison.OrdinalIgnoreCase)) &&
                     call.Arguments.Count >= 2)
            {
                var itemNode = ensureItem(call.Arguments[1]);
                addEdge(dlgId, itemNode.Id, DaedalusEdgeKind.ReferencesItem, call.FunctionName);
            }
            else if (call.FunctionName.Equals("B_GiveInvItems", StringComparison.OrdinalIgnoreCase) && call.Arguments.Count >= 3)
            {
                var itemNode = ensureItem(call.Arguments[2]);
                addEdge(dlgId, itemNode.Id, DaedalusEdgeKind.ReferencesItem, "GiveInvItems");
            }
            else if (call.FunctionName.Equals("Info_AddChoice", StringComparison.OrdinalIgnoreCase) && call.Arguments.Count >= 3)
            {
                string choiceFunc = call.Arguments[2];
                ProcessInformationFunctionRecursive(
                    choiceFunc, dlgId, depth + 1, maxChoiceDepth, visitedFuncs,
                    parseResult, ensureVar, ensureTopic, ensureItem, addEdge);
            }
        }
    }

    public DaedalusGraph ExtractSubgraph(DaedalusGraph fullGraph, string focusNodeId, int maxDepth = 2, int maxNodes = 80)
    {
        ArgumentNullException.ThrowIfNull(fullGraph);
        if (string.IsNullOrWhiteSpace(focusNodeId) || !fullGraph.NodeById.TryGetValue(focusNodeId, out var focusNode))
        {
            return new DaedalusGraph
            {
                Nodes = Array.Empty<DaedalusGraphNode>(),
                Edges = Array.Empty<DaedalusGraphEdge>(),
                NodeById = new Dictionary<string, DaedalusGraphNode>(StringComparer.OrdinalIgnoreCase)
            };
        }

        // Build adjacency list (undirected for bidirectional BFS)
        var adj = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in fullGraph.Edges)
        {
            if (!adj.TryGetValue(e.SourceId, out var l1)) { l1 = new List<string>(); adj[e.SourceId] = l1; }
            l1.Add(e.TargetId);
            if (!adj.TryGetValue(e.TargetId, out var l2)) { l2 = new List<string>(); adj[e.TargetId] = l2; }
            l2.Add(e.SourceId);
        }

        var selected = new Dictionary<string, DaedalusGraphNode>(StringComparer.OrdinalIgnoreCase)
        {
            [focusNode.Id] = focusNode
        };

        var queue = new Queue<(string Id, int Depth)>();
        queue.Enqueue((focusNode.Id, 0));

        while (queue.Count > 0 && selected.Count < maxNodes)
        {
            var (currId, depth) = queue.Dequeue();
            if (depth >= maxDepth)
                continue;

            if (!adj.TryGetValue(currId, out var neighbors))
                continue;

            var orderedNeighbors = neighbors
                .Where(id => fullGraph.NodeById.ContainsKey(id))
                .OrderBy(id => GetNodePriority(fullGraph.NodeById[id].Kind))
                .ThenBy(id => id, StringComparer.OrdinalIgnoreCase);

            foreach (var nextId in orderedNeighbors)
            {
                if (selected.Count >= maxNodes)
                    break;

                if (selected.TryAdd(nextId, fullGraph.NodeById[nextId]))
                {
                    queue.Enqueue((nextId, depth + 1));
                }
            }
        }

        var subEdges = fullGraph.Edges
            .Where(e => selected.ContainsKey(e.SourceId) && selected.ContainsKey(e.TargetId))
            .ToList();

        return new DaedalusGraph
        {
            Nodes = selected.Values.ToList(),
            Edges = subEdges,
            NodeById = selected
        };
    }

    public DaedalusGraphNode? FindNodeBySaveVariable(DaedalusGraph fullGraph, string variableName)
    {
        ArgumentNullException.ThrowIfNull(fullGraph);
        if (string.IsNullOrWhiteSpace(variableName))
            return null;

        DaedalusGraphNode? dialogMatch = null;
        DaedalusGraphNode? varMatch = null;

        foreach (var node in fullGraph.Nodes)
        {
            if (!string.Equals(node.LinkedSaveVariableName, variableName, StringComparison.OrdinalIgnoreCase))
                continue;

            if (node.Kind == DaedalusNodeKind.Quest)
                return node;
            if (node.Kind == DaedalusNodeKind.Dialog)
                dialogMatch ??= node;
            else
                varMatch ??= node;
        }

        return dialogMatch ?? varMatch;
    }

    private static int GetNodePriority(DaedalusNodeKind kind) => kind switch
    {
        DaedalusNodeKind.Quest => 0,
        DaedalusNodeKind.Dialog => 1,
        DaedalusNodeKind.LogTopic => 2,
        DaedalusNodeKind.Npc => 3,
        DaedalusNodeKind.Item => 4,
        _ => 5
    };
}
