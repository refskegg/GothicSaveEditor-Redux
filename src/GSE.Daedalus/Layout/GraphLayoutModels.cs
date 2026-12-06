using GSE.Daedalus.Graph;

namespace GSE.Daedalus.Layout;

public sealed record PositionedNode(
    DaedalusGraphNode Node,
    double X,
    double Y,
    double Width,
    double Height,
    int Layer);

public sealed record GraphLayoutResult(
    IReadOnlyList<PositionedNode> Nodes,
    IReadOnlyList<DaedalusGraphEdge> Edges,
    double CanvasWidth,
    double CanvasHeight);
