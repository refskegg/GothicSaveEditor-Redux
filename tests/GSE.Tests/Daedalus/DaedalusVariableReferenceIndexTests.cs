using GSE.Daedalus.Analysis;
using GSE.Daedalus.Graph;
using GSE.Daedalus.Parser;

namespace GSE.Tests.Daedalus;

public class DaedalusVariableReferenceIndexTests
{
    [Fact]
    public void BuildAndLookup_TracksDirectWritesChoiceWritesConditionReadsKnowsInfoAndHelpers()
    {
        var files = new Dictionary<string, string>
        {
            ["quests.d"] = """
                const int LOG_RUNNING = 1;
                const int LOG_SUCCESS = 2;
                var int MIS_ARREST;
                var int KAPITEL;

                instance SLD_100_LEE (C_NPC) { name[0] = "Lee"; id = 100; };

                instance DIA_LEE_ARREST (C_INFO)
                {
                    npc = SLD_100_LEE;
                    nr = 1;
                    condition = DIA_LEE_ARREST_Cond;
                    information = DIA_LEE_ARREST_Info;
                };

                func int DIA_LEE_ARREST_Cond()
                {
                    if ((MIS_ARREST == 0) && (KAPITEL))
                    {
                        return TRUE;
                    };
                    return FALSE;
                };

                func void DIA_LEE_ARREST_Info()
                {
                    Info_AddChoice(DIA_LEE_ARREST, "Okay", DIA_LEE_ARREST_Accept);
                };

                func void DIA_LEE_ARREST_Accept()
                {
                    MIS_ARREST = LOG_RUNNING;
                };

                instance DIA_LEE_FOLLOWUP (C_INFO)
                {
                    npc = SLD_100_LEE;
                    nr = 2;
                    condition = DIA_LEE_FOLLOWUP_Cond;
                    information = DIA_LEE_FOLLOWUP_Info;
                };

                func int DIA_LEE_FOLLOWUP_Cond()
                {
                    if (Npc_KnowsInfo(other, DIA_LEE_ARREST)) && (MIS_ARREST == LOG_RUNNING)
                    {
                        return TRUE;
                    };
                    return FALSE;
                };

                func void DIA_LEE_FOLLOWUP_Info()
                {
                    MIS_ARREST += 1;
                };

                func void B_Kapitelwechsel()
                {
                    KAPITEL = KAPITEL + 1;
                    MIS_ARREST = LOG_SUCCESS;
                };
                """
        };

        var parseResult = new DaedalusParser().ParseSourceTexts(files);
        var fullGraph = new DaedalusGraphBuilder().BuildFullGraph(parseResult);
        IDaedalusVariableReferenceIndex refIndex = new DaedalusVariableReferenceIndexBuilder().Build(parseResult, fullGraph);

        // MIS_ARREST writes: DIA_LEE_ARREST_Accept (choice!), DIA_LEE_FOLLOWUP_Info (+=), B_Kapitelwechsel (helper)
        DaedalusVariableBacktrackResult misResult = refIndex.Lookup("MIS_ARREST");
        Assert.Equal("quest:MIS_ARREST", misResult.VariableNodeId);
        Assert.Equal(3, misResult.Writes.Count);
        Assert.Contains(misResult.Writes, w =>
            w.FunctionName == "DIA_LEE_ARREST_Accept" &&
            w.OwnerDialogName == "DIA_LEE_ARREST" &&
            w.OwnerNpcDisplayName == "Lee" &&
            w.TargetNodeId == "dialog:DIA_LEE_ARREST");
        Assert.Contains(misResult.Writes, w =>
            w.FunctionName == "DIA_LEE_FOLLOWUP_Info" &&
            w.OwnerDialogName == "DIA_LEE_FOLLOWUP");
        Assert.Contains(misResult.Writes, w =>
            w.FunctionName == "B_Kapitelwechsel" &&
            w.OwnerDialogName == null);

        // MIS_ARREST reads: both conditions
        Assert.Equal(2, misResult.Reads.Count);
        Assert.Contains(misResult.Reads, r => r.FunctionName == "DIA_LEE_ARREST_Cond");
        Assert.Contains(misResult.Reads, r => r.FunctionName == "DIA_LEE_FOLLOWUP_Cond");

        // KAPITEL boolean read in Condition + RHS read in B_Kapitelwechsel
        DaedalusVariableBacktrackResult kapResult = refIndex.Lookup("KAPITEL");
        Assert.Contains(kapResult.Reads, r => r.FunctionName == "DIA_LEE_ARREST_Cond" && r.ExpressionSummary == "!= 0");
        Assert.Contains(kapResult.Reads, r => r.FunctionName == "B_Kapitelwechsel");
        Assert.Contains(kapResult.Writes, w => w.FunctionName == "B_Kapitelwechsel");

        // DIA_LEE_ARREST: implicit C_INFO write + Npc_KnowsInfo read
        DaedalusVariableBacktrackResult dlgResult = refIndex.Lookup("DIA_LEE_ARREST");
        Assert.Contains(dlgResult.Writes, w => w.ExpressionSummary == "C_INFO (= 1)" && w.TargetNodeId == "dialog:DIA_LEE_ARREST");
        Assert.Contains(dlgResult.Reads, r => r.FunctionName == "DIA_LEE_FOLLOWUP_Cond" && r.ExpressionSummary.Contains("Npc_KnowsInfo"));

        // Unknown variable returns empty without exception
        DaedalusVariableBacktrackResult unknown = refIndex.Lookup("DOES_NOT_EXIST");
        Assert.Equal(0, unknown.TotalCount);
        Assert.Empty(unknown.Writes);
        Assert.Empty(unknown.Reads);
    }
}
