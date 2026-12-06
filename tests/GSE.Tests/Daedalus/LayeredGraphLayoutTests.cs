using GSE.Daedalus.Graph;
using GSE.Daedalus.Layout;

namespace GSE.Tests.Daedalus;

public class LayeredGraphLayoutTests
{
    [Fact]
    public void ComputeLayout_IsDeterministic_HasValidCoordinates_AndHandlesCycles()
    {
        var nA = new DaedalusGraphNode("A", DaedalusNodeKind.Dialog, "A", null, "DIA_A", null, new Dictionary<string, string>());
        var nB = new DaedalusGraphNode("B", DaedalusNodeKind.Dialog, "B", null, "DIA_B", null, new Dictionary<string, string>());
        var nC = new DaedalusGraphNode("C", DaedalusNodeKind.Quest, "C", null, "MIS_C", null, new Dictionary<string, string>());

        var graph = new DaedalusGraph
        {
            Nodes = new[] { nA, nB, nC },
            Edges = new[]
            {
                new DaedalusGraphEdge("A", "B", DaedalusEdgeKind.RequiresDialog, "KnowsInfo"),
                new DaedalusGraphEdge("B", "A", DaedalusEdgeKind.RequiresDialog, "Cycle"),
                new DaedalusGraphEdge("B", "C", DaedalusEdgeKind.SetsVariable, "= 1")
            },
            NodeById = new Dictionary<string, DaedalusGraphNode>
            {
                ["A"] = nA,
                ["B"] = nB,
                ["C"] = nC
            }
        };

        var engine = new LayeredGraphLayoutEngine();
        var layout1 = engine.ComputeLayout(graph);
        var layout2 = engine.ComputeLayout(graph);

        Assert.Equal(3, layout1.Nodes.Count);
        Assert.Equal(3, layout1.Edges.Count);
        Assert.All(layout1.Nodes, n =>
        {
            Assert.False(double.IsNaN(n.X) || double.IsInfinity(n.X));
            Assert.False(double.IsNaN(n.Y) || double.IsInfinity(n.Y));
        });

        Assert.Equal(layout1.Nodes.Select(n => (n.Node.Id, n.X, n.Y)), layout2.Nodes.Select(n => (n.Node.Id, n.X, n.Y)));
    }
}
