using GSE.Daedalus.Graph;
using GSE.Daedalus.Parser;
using GSE.Daedalus.Search;

namespace GSE.Tests.Daedalus;

public class DaedalusSearchIndexTests
{
    private static IDaedalusSearchIndex BuildSampleIndex()
    {
        var files = new Dictionary<string, string>
        {
            ["test.d"] = """
                const int LOG_RUNNING = 1;
                const string TOPIC_ARREST = "Die Verhaftung";
                var int MIS_ARREST;
                var int KAPITEL;

                instance NONE_100_XARDAS (C_NPC) { name[0] = "Xardas"; id = 100; };
                instance PL_101_GORNIK (C_NPC) { name[0] = "Górnik"; id = 101; };
                instance RU_102_XARDAS (C_NPC) { name[0] = "Ксардас"; id = 102; };
                instance SLD_200_KOENIG (C_NPC) { name[0] = "König Groß"; id = 200; };

                instance ItMw_Uriziel (C_Item) { name = "Uriziel"; };

                instance DIA_XARDAS_HELLO (C_INFO)
                {
                    npc = NONE_100_XARDAS;
                    nr = 1;
                    condition = DIA_XARDAS_HELLO_Cond;
                    information = DIA_XARDAS_HELLO_Info;
                    description = "Ich brauche deine Hilfe.";
                };

                func int DIA_XARDAS_HELLO_Cond()
                {
                    if (KAPITEL == 1)
                    {
                        return TRUE;
                    };
                    return FALSE;
                };

                func void DIA_XARDAS_HELLO_Info()
                {
                    MIS_ARREST = LOG_RUNNING;
                    Log_CreateTopic(TOPIC_ARREST, LOG_MISSION);
                    B_LogEntry(TOPIC_ARREST, "Xardas hat mir einen Auftrag gegeben.");
                };
                """
        };

        var parseResult = new DaedalusParser().ParseSourceTexts(files);
        var fullGraph = new DaedalusGraphBuilder().BuildFullGraph(parseResult);
        return new DaedalusSearchIndexBuilder().Build(parseResult, fullGraph);
    }

    [Fact]
    public void Search_FindsQuestNpcDialogTopicItemAndVariable()
    {
        IDaedalusSearchIndex index = BuildSampleIndex();
        Assert.True(index.EntryCount >= 7);

        var questHits = index.Search("MIS_ARREST");
        Assert.Contains(questHits, h => h.Kind == DaedalusNodeKind.Quest && h.PrimaryText == "MIS_ARREST");

        var npcHits = index.Search("NONE_100_XARDAS");
        Assert.Contains(npcHits, h => h.Kind == DaedalusNodeKind.Npc && h.PrimaryText == "Xardas");

        var dlgHits = index.Search("Hilfe");
        Assert.Contains(dlgHits, h => h.Kind == DaedalusNodeKind.Dialog && h.PrimaryText == "DIA_XARDAS_HELLO");

        var topicHits = index.Search("Verhaftung");
        Assert.Contains(topicHits, h => h.Kind == DaedalusNodeKind.LogTopic && h.PrimaryText == "Die Verhaftung");

        var itemHits = index.Search("Uriziel");
        Assert.Contains(itemHits, h => h.Kind == DaedalusNodeKind.Item);

        var varHits = index.Search("KAPITEL");
        Assert.Contains(varHits, h => h.Kind == DaedalusNodeKind.Quest && h.PrimaryText == "KAPITEL");
    }

    [Fact]
    public void Search_SupportsDiacriticFoldingAndCyrillic()
    {
        IDaedalusSearchIndex index = BuildSampleIndex();

        // Polish ó -> o
        var plHits = index.Search("Gornik");
        Assert.Contains(plHits, h => h.Kind == DaedalusNodeKind.Npc && h.PrimaryText == "Górnik");

        // German ö -> o, ß -> ss
        var deFoldHits = index.Search("konig");
        Assert.Contains(deFoldHits, h => h.Kind == DaedalusNodeKind.Npc && h.PrimaryText == "König Groß");
        var deSsHits = index.Search("gross");
        Assert.Contains(deSsHits, h => h.Kind == DaedalusNodeKind.Npc && h.PrimaryText == "König Groß");

        // Cyrillic CP1251 preserved
        var ruHits = index.Search("Ксардас");
        Assert.Contains(ruHits, h => h.Kind == DaedalusNodeKind.Npc && h.PrimaryText == "Ксардас");

        // Empty query returns empty
        Assert.Empty(index.Search("   "));
    }

    [Fact]
    public void Search_MultiTokenAndRanking_ExactBeatsPrefixBeatsContains()
    {
        IDaedalusSearchIndex index = BuildSampleIndex();

        // Multi-token AND match
        var multi = index.Search("Xardas Hilfe");
        Assert.Single(multi);
        Assert.Equal(DaedalusNodeKind.Dialog, multi[0].Kind);

        // Ranking: Exact > Prefix > Contains
        var ranked = index.Search("Xardas");
        Assert.True(ranked.Count >= 2);
        Assert.Equal(DaedalusNodeKind.Npc, ranked[0].Kind);
        Assert.Equal("Xardas", ranked[0].PrimaryText);
    }

    [Fact]
    public void Search_NonMisQuest_MatchesVariableNameAndLinkedJournalTitle()
    {
        var files = new Dictionary<string, string>
        {
            ["story.d"] = """
                const string TOPIC_DRAGONS = "Hunt for the Dragons";
                const int LOG_RUNNING = 1;
                var int XYZ_DRAGON_STORY;

                func void B_StartDragonHunt()
                {
                    XYZ_DRAGON_STORY = LOG_RUNNING;
                    Log_CreateTopic(TOPIC_DRAGONS, LOG_MISSION);
                    B_LogEntry(TOPIC_DRAGONS, "The dragons have returned.");
                };
                """
        };

        var parseResult = new DaedalusParser().ParseSourceTexts(files);
        var graph = new DaedalusGraphBuilder().BuildFullGraph(parseResult);
        IDaedalusSearchIndex index = new DaedalusSearchIndexBuilder().Build(parseResult, graph);

        var byVarName = index.Search("XYZ_DRAGON_STORY");
        Assert.Contains(byVarName, r => r.NodeId == "quest:XYZ_DRAGON_STORY" && r.Kind == DaedalusNodeKind.Quest);

        var byTopicTitle = index.Search("Hunt for the Dragons");
        Assert.Contains(byTopicTitle, r => r.NodeId == "quest:XYZ_DRAGON_STORY" && r.SecondaryText == "Hunt for the Dragons");
    }
}
