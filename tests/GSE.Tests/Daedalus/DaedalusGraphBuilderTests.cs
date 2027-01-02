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

    [Fact]
    public void BuildFullGraph_SemanticNonMisQuests_BecomeQuestNodesWithJournalAndDialogEdges()
    {
        var files = new Dictionary<string, string>
        {
            ["mod.d"] = """
                const string TOPIC_CUSTOM_STORY = "A Custom Mod Story";
                const int LOG_RUNNING = 1;
                var int CANTHAR_WANTS;
                var int XYZ_CUSTOM_STORY;

                instance NPC_Canthar (C_NPC) { name[0] = "Canthar"; id = 2; };

                instance DIA_Canthar_Offer (C_INFO)
                {
                    npc = NPC_Canthar;
                    condition = DIA_Canthar_Offer_Cond;
                    information = DIA_Canthar_Offer_Info;
                };
                func int DIA_Canthar_Offer_Cond() { return TRUE; };
                func void DIA_Canthar_Offer_Info()
                {
                    CANTHAR_WANTS = 1;
                    XYZ_CUSTOM_STORY = LOG_RUNNING;
                    Log_SetTopicStatus(TOPIC_CUSTOM_STORY, LOG_RUNNING);
                };

                instance DIA_Canthar_Pay (C_INFO)
                {
                    npc = NPC_Canthar;
                    condition = DIA_Canthar_Pay_Cond;
                    information = DIA_Canthar_Pay_Info;
                };
                func int DIA_Canthar_Pay_Cond()
                {
                    if (CANTHAR_WANTS == 1) { return TRUE; };
                    return FALSE;
                };
                func void DIA_Canthar_Pay_Info()
                {
                    AI_Output(other, self, "DIA_Canthar_Pay_01");
                };
                """
        };

        var parseResult = new DaedalusParser().ParseSourceTexts(files);
        var builder = new DaedalusGraphBuilder();
        var fullGraph = builder.BuildFullGraph(parseResult);

        DaedalusGraphNode? cantharNode = builder.FindNodeBySaveVariable(fullGraph, "CANTHAR_WANTS");
        Assert.NotNull(cantharNode);
        Assert.Equal("quest:CANTHAR_WANTS", cantharNode.Id);
        Assert.Equal(DaedalusNodeKind.Quest, cantharNode.Kind);

        DaedalusGraphNode? customStoryNode = builder.FindNodeBySaveVariable(fullGraph, "XYZ_CUSTOM_STORY");
        Assert.NotNull(customStoryNode);
        Assert.Equal("quest:XYZ_CUSTOM_STORY", customStoryNode.Id);
        Assert.Equal(DaedalusNodeKind.Quest, customStoryNode.Kind);
        Assert.Equal("TOPIC_CUSTOM_STORY", customStoryNode.Metadata["LinkedTopic"]);

        Assert.Contains(fullGraph.Edges, e =>
            e.SourceId == "dialog:DIA_Canthar_Offer" &&
            e.TargetId == "topic:TOPIC_CUSTOM_STORY" &&
            e.Kind == DaedalusEdgeKind.AddsLogEntry);
    }
}
