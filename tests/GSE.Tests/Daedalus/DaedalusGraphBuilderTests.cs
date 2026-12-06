using GSE.Daedalus.Graph;
using GSE.Daedalus.Parser;

namespace GSE.Tests.Daedalus;

public class DaedalusGraphBuilderTests
{
    [Fact]
    public void BuildFullGraph_InheritsInfoAddChoice_ExtractsSubgraph_AndFindsSaveVariable()
    {
        var files = new Dictionary<string, string>
        {
            ["test.d"] = @"
                var int MIS_TEST;
                instance NPC_Test (C_NPC) { name[0] = ""Tester""; id = 1; };
                instance DIA_Test_1 (C_INFO)
                {
                    npc = NPC_Test;
                    condition = DIA_Test_1_Cond;
                    information = DIA_Test_1_Info;
                };
                func int DIA_Test_1_Cond() { return TRUE; };
                func void DIA_Test_1_Info()
                {
                    Info_AddChoice(DIA_Test_1, ""Go"", DIA_Test_1_Choice);
                };
                func void DIA_Test_1_Choice()
                {
                    MIS_TEST = 1;
                };
            "
        };

        var parseResult = new DaedalusParser().ParseSourceTexts(files);
        var builder = new DaedalusGraphBuilder();
        var fullGraph = builder.BuildFullGraph(parseResult);

        var questNode = builder.FindNodeBySaveVariable(fullGraph, "MIS_TEST");
        Assert.NotNull(questNode);
        Assert.Equal(DaedalusNodeKind.Quest, questNode.Kind);

        Assert.Contains(fullGraph.Edges, e =>
            e.SourceId == "dialog:DIA_Test_1" &&
            e.TargetId == questNode.Id &&
            e.Kind == DaedalusEdgeKind.SetsVariable);

        var sub = builder.ExtractSubgraph(fullGraph, questNode.Id, maxDepth: 1, maxNodes: 20);
        Assert.Contains(sub.Nodes, n => n.Id == "dialog:DIA_Test_1");
    }
}
