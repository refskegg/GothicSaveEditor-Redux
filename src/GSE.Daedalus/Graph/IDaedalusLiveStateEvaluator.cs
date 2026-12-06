using GSE.Core.Bridge;

namespace GSE.Daedalus.Graph;

public interface IDaedalusLiveStateEvaluator
{
    DaedalusNodeLiveState Evaluate(
        DaedalusGraph graph,
        DaedalusGraphNode node,
        ISaveVariableStateProvider saveState);
}
