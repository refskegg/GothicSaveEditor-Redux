using GSE.Daedalus.Graph;

namespace GSE.Daedalus.Layout;

public sealed class LayeredGraphLayoutEngine : IDaedalusGraphLayoutEngine
{
    private const double Padding = 40.0;

    public GraphLayoutResult ComputeLayout(
        DaedalusGraph graph,
        double nodeWidth = 220,
        double nodeHeight = 68,
        double horizontalSpacing = 90,
        double verticalSpacing = 28)
    {
        ArgumentNullException.ThrowIfNull(graph);

        if (graph.Nodes.Count == 0)
        {
            return new GraphLayoutResult(
                Array.Empty<PositionedNode>(),
                Array.Empty<DaedalusGraphEdge>(),
                Padding * 2,
                Padding * 2);
        }

        // 1. Break cycles via DFS so longest-path layering always terminates
        var dagEdges = FilterBackEdges(graph);

        // 2. Compute longest-path layer for each node
        var layers = AssignLayers(graph.Nodes, dagEdges);

        // 3. Group nodes by layer
        int maxLayer = layers.Values.Max();
        var columns = new List<DaedalusGraphNode>[maxLayer + 1];
        for (int i = 0; i <= maxLayer; i++)
            columns[i] = new List<DaedalusGraphNode>();

        foreach (var node in graph.Nodes.OrderBy(n => n.Id, StringComparer.OrdinalIgnoreCase))
            columns[layers[node.Id]].Add(node);

        // 4. Barycenter ordering (2 passes left->right) to reduce edge crossings
        var orderIndex = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int c = 0; c <= maxLayer; c++)
        {
            for (int r = 0; r < columns[c].Count; r++)
                orderIndex[columns[c][r].Id] = r;
        }

        var incoming = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in dagEdges)
        {
            if (!incoming.TryGetValue(e.TargetId, out var list))
            {
                list = new List<string>();
                incoming[e.TargetId] = list;
            }
            list.Add(e.SourceId);
        }

        for (int pass = 0; pass < 2; pass++)
        {
            for (int c = 1; c <= maxLayer; c++)
            {
                columns[c].Sort((a, b) =>
                {
                    double ba = Barycenter(a.Id, incoming, orderIndex);
                    double bb = Barycenter(b.Id, incoming, orderIndex);
                    int cmp = ba.CompareTo(bb);
                    return cmp != 0 ? cmp : string.Compare(a.Id, b.Id, StringComparison.OrdinalIgnoreCase);
                });

                for (int r = 0; r < columns[c].Count; r++)
                    orderIndex[columns[c][r].Id] = r;
            }
        }

        // 5. Assign deterministic (X, Y) coordinates
        int maxRows = columns.Max(col => col.Count);
        double totalHeight = maxRows * nodeHeight + Math.Max(0, maxRows - 1) * verticalSpacing;
        double totalWidth = (maxLayer + 1) * nodeWidth + maxLayer * horizontalSpacing;

        var positioned = new List<PositionedNode>(graph.Nodes.Count);
        for (int c = 0; c <= maxLayer; c++)
        {
            var col = columns[c];
            double colHeight = col.Count * nodeHeight + Math.Max(0, col.Count - 1) * verticalSpacing;
            double startY = Padding + (totalHeight - colHeight) / 2.0;
            double x = Padding + c * (nodeWidth + horizontalSpacing);

            for (int r = 0; r < col.Count; r++)
            {
                double y = startY + r * (nodeHeight + verticalSpacing);
                positioned.Add(new PositionedNode(col[r], x, y, nodeWidth, nodeHeight, c));
            }
        }

        return new GraphLayoutResult(
            positioned,
            graph.Edges,
            totalWidth + Padding * 2,
            totalHeight + Padding * 2);
    }

    private static List<DaedalusGraphEdge> FilterBackEdges(DaedalusGraph graph)
    {
        var adj = new Dictionary<string, List<DaedalusGraphEdge>>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in graph.Edges)
        {
            if (!adj.TryGetValue(e.SourceId, out var list))
            {
                list = new List<DaedalusGraphEdge>();
                adj[e.SourceId] = list;
            }
            list.Add(e);
        }

        var state = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase); // 0=unvisited, 1=visiting, 2=done
        var dagEdges = new List<DaedalusGraphEdge>(graph.Edges.Count);

        void Dfs(string nodeId)
        {
            state[nodeId] = 1;
            if (adj.TryGetValue(nodeId, out var outEdges))
            {
                foreach (var edge in outEdges)
                {
                    state.TryGetValue(edge.TargetId, out int targetState);
                    if (targetState == 1)
                        continue; // back-edge (cycle) -> skip in DAG layering
                    dagEdges.Add(edge);
                    if (targetState == 0)
                        Dfs(edge.TargetId);
                }
            }
            state[nodeId] = 2;
        }

        foreach (var node in graph.Nodes.OrderBy(n => n.Id, StringComparer.OrdinalIgnoreCase))
        {
            state.TryGetValue(node.Id, out int s);
            if (s == 0) Dfs(node.Id);
        }

        return dagEdges;
    }

    private static Dictionary<string, int> AssignLayers(
        IReadOnlyList<DaedalusGraphNode> nodes,
        List<DaedalusGraphEdge> dagEdges)
    {
        var layers = new Dictionary<string, int>(nodes.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var n in nodes)
            layers[n.Id] = 0;

        for (int iter = 0; iter < nodes.Count; iter++)
        {
            bool changed = false;
            foreach (var e in dagEdges)
            {
                int nextLayer = layers[e.SourceId] + 1;
                if (nextLayer > layers[e.TargetId])
                {
                    layers[e.TargetId] = nextLayer;
                    changed = true;
                }
            }
            if (!changed) break;
        }

        return layers;
    }

    private static double Barycenter(
        string nodeId,
        Dictionary<string, List<string>> incoming,
        Dictionary<string, int> orderIndex)
    {
        if (!incoming.TryGetValue(nodeId, out var preds) || preds.Count == 0)
            return double.MaxValue;

        double sum = 0;
        int count = 0;
        foreach (var p in preds)
        {
            if (orderIndex.TryGetValue(p, out int idx))
            {
                sum += idx;
                count++;
            }
        }
        return count == 0 ? double.MaxValue : sum / count;
    }
}
