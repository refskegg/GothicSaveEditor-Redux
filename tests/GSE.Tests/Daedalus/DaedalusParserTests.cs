using GSE.Daedalus.Parser;

namespace GSE.Tests.Daedalus;

public class DaedalusParserTests
{
    [Fact]
    public void ParseSourceTexts_ExtractsDialogsQuestsNpcsItemsAndLogTopics()
    {
        var files = new Dictionary<string, string>
        {
            ["Constants.d"] = @"
                const int LOG_RUNNING = 1;
                const int LOG_SUCCESS = 2;
                const string TOPIC_ARREST = ""The Arrest"";
                var int MIS_ARREST;
            ",
            ["NPCs.d"] = @"
                instance VLK_401_Lester (C_NPC)
                {
                    name[0] = ""Lester"";
                    id = 401;
                };
            ",
            ["Items.d"] = @"
                instance ItMi_Gold (C_Item)
                {
                    name = ""Gold"";
                };
            ",
            ["DIA_Lester.d"] = @"
                instance DIA_Lester_Hello (C_INFO)
                {
                    npc = VLK_401_Lester;
                    nr = 1;
                    condition = DIA_Lester_Hello_Condition;
                    information = DIA_Lester_Hello_Info;
                    permanent = FALSE;
                    important = TRUE;
                    description = ""Talk to Lester"";
                };

                func int DIA_Lester_Hello_Condition()
                {
                    if (Npc_KnowsInfo(other, DIA_Xardas_Start) && (MIS_ARREST == 0))
                    {
                        return TRUE;
                    };
                };

                func void DIA_Lester_Hello_Info()
                {
                    Log_CreateTopic(TOPIC_ARREST, LOG_MISSION);
                    B_LogEntry(TOPIC_ARREST, ""Lester told me about the arrest."");
                    MIS_ARREST = LOG_RUNNING;
                    Info_AddChoice(DIA_Lester_Hello, ""Accept"", DIA_Lester_Hello_Accept);
                };

                func void DIA_Lester_Hello_Accept()
                {
                    B_GiveInvItems(other, self, ItMi_Gold, 10);
                    MIS_ARREST = LOG_SUCCESS;
                };
            ",
            ["Broken.d"] = @"
                func void Broken_Func() {
                    var int x;
                    x = 1;
                /* unclosed comment
            "
        };

        var parser = new DaedalusParser();
        var result = parser.ParseSourceTexts(files);

        Assert.Equal(5, result.ParsedFileCount);
        Assert.True(result.Npcs.ContainsKey("VLK_401_Lester"));
        Assert.True(result.Items.ContainsKey("ItMi_Gold"));
        Assert.True(result.Dialogs.ContainsKey("DIA_Lester_Hello"));
        Assert.True(result.LogTopics.ContainsKey("TOPIC_ARREST"));
        Assert.Equal("The Arrest", result.LogTopics["TOPIC_ARREST"].DisplayTitle);
        Assert.Single(result.LogTopics["TOPIC_ARREST"].Entries);
        Assert.NotEmpty(result.Diagnostics);

        var infoFn = result.Functions["DIA_Lester_Hello_Info"];
        Assert.Contains(infoFn.Writes, w => w.VariableName == "MIS_ARREST" && w.ResolvedIntValue == 1);
    }
}
