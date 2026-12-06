using GSE.Daedalus.Graph;

namespace GSE.Daedalus.Layout;

public interface IDaedalusGraphLayoutEngine
{
    GraphLayoutResult ComputeLayout(
        DaedalusGraph graph,
        double nodeWidth = 220,
        double nodeHeight = 68,
        double horizontalSpacing = 90,
        double verticalSpacing = 28);
}
