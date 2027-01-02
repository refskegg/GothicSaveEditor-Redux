using GSE.Core.Bridge;
using GSE.Daedalus.Graph;

namespace GSE.Tests.Daedalus;

public class DaedalusLiveStateEvaluatorTests
{
    private sealed class FakeSaveStateProvider : ISaveVariableStateProvider
    {
        private readonly Dictionary<string, int> _vars = new(StringComparer.OrdinalIgnoreCase);

        public bool HasActiveSave { get; set; } = true;
        public string? ActiveSaveFilePath => HasActiveSave ? "SAVEDAT.SAV" : null;

        public void Set(string name, int value) => _vars[name] = value;

        public bool TryGetValue(string variableName, out int value) =>
            _vars.TryGetValue(variableName, out value);

        public IReadOnlyDictionary<string, int> GetSnapshot() => _vars;
    }

    private static DaedalusGraph MakeGraph(
        IEnumerable<DaedalusGraphNode> nodes,
        IEnumerable<DaedalusGraphEdge>? edges = null)
    {
        var nodeList = nodes.ToList();
        return new DaedalusGraph
        {
            Nodes = nodeList,
            Edges = edges?.ToList() ?? new List<DaedalusGraphEdge>(),
            NodeById = nodeList.ToDictionary(n => n.Id, StringComparer.OrdinalIgnoreCase)
        };
    }

    [Fact]
    public void Evaluate_NoActiveSave_ReturnsUnknown()
    {
        var save = new FakeSaveStateProvider { HasActiveSave = false };
        var quest = new DaedalusGraphNode("quest:MIS_TEST", DaedalusNodeKind.Quest, "MIS_TEST", null, "MIS_TEST", null, new Dictionary<string, string>());
        var graph = MakeGraph([quest]);

        var state = new DaedalusLiveStateEvaluator().Evaluate(graph, quest, save);
        Assert.Equal(DaedalusNodeLiveStatus.Unknown, state.Status);
    }

    [Theory]
    [InlineData(0, DaedalusNodeLiveStatus.Locked)]
    [InlineData(1, DaedalusNodeLiveStatus.Running)]
    [InlineData(2, DaedalusNodeLiveStatus.Completed)]
    [InlineData(3, DaedalusNodeLiveStatus.Failed)]
    [InlineData(4, DaedalusNodeLiveStatus.Locked)]
    public void Evaluate_QuestStatuses_MapToExpectedColors(int misValue, DaedalusNodeLiveStatus expected)
    {
        var save = new FakeSaveStateProvider();
        save.Set("MIS_TEST", misValue);
        var quest = new DaedalusGraphNode("quest:MIS_TEST", DaedalusNodeKind.Quest, "MIS_TEST", null, "MIS_TEST", null, new Dictionary<string, string>());
        var graph = MakeGraph([quest]);

        var state = new DaedalusLiveStateEvaluator().Evaluate(graph, quest, save);
        Assert.Equal(expected, state.Status);
        Assert.Equal(misValue, state.RawValue);
    }

    [Fact]
    public void Evaluate_Dialog_Spoken_OpenAvailable_And_LockedByPrereqs()
    {
        var quest = new DaedalusGraphNode("quest:MIS_Q", DaedalusNodeKind.Quest, "MIS_Q", null, "MIS_Q", null, new Dictionary<string, string>());
        var dlgIntro = new DaedalusGraphNode("dialog:DIA_INTRO", DaedalusNodeKind.Dialog, "Intro", null, "DIA_INTRO", null, new Dictionary<string, string>());
        var dlgNext = new DaedalusGraphNode("dialog:DIA_NEXT", DaedalusNodeKind.Dialog, "Next", null, "DIA_NEXT", null, new Dictionary<string, string>());

        var graph = MakeGraph(
            [quest, dlgIntro, dlgNext],
            [
                new DaedalusGraphEdge(dlgIntro.Id, dlgNext.Id, DaedalusEdgeKind.RequiresDialog, "KnowsInfo"),
                new DaedalusGraphEdge(quest.Id, dlgNext.Id, DaedalusEdgeKind.RequiresVariable, "== LOG_RUNNING")
            ]);

        var eval = new DaedalusLiveStateEvaluator();
        var save = new FakeSaveStateProvider();

        // Both prereqs unmet -> Locked
        var locked = eval.Evaluate(graph, dlgNext, save);
        Assert.Equal(DaedalusNodeLiveStatus.Locked, locked.Status);
        Assert.NotNull(locked.UnmetPrerequisiteSummary);

        // Intro spoken, Quest running -> Available!
        save.Set("DIA_INTRO", 1);
        save.Set("MIS_Q", 1);
        var available = eval.Evaluate(graph, dlgNext, save);
        Assert.Equal(DaedalusNodeLiveStatus.Available, available.Status);

        // Quest failed while dialog not spoken -> Failed!
        save.Set("MIS_Q", 3);
        var failed = eval.Evaluate(graph, dlgNext, save);
        Assert.Equal(DaedalusNodeLiveStatus.Failed, failed.Status);

        // Dialog itself spoken -> Completed!
        save.Set("DIA_NEXT", 1);
        var completed = eval.Evaluate(graph, dlgNext, save);
        Assert.Equal(DaedalusNodeLiveStatus.Completed, completed.Status);
    }

    [Fact]
    public void Evaluate_NonMisQuest_SupportsStoryValuesOverFourAndFailedPrereqPropagation()
    {
        var nonMisQuest = new DaedalusGraphNode(
            "quest:CANTHAR_WANTS", DaedalusNodeKind.Quest, "CANTHAR_WANTS", "Quest (Dialog)", "CANTHAR_WANTS", null, new Dictionary<string, string>());
        var kapitel = new DaedalusGraphNode(
            "quest:KAPITEL", DaedalusNodeKind.Quest, "KAPITEL", "Quest / Story", "KAPITEL", null, new Dictionary<string, string>());
        var dlgFollowUp = new DaedalusGraphNode(
            "dialog:DIA_CANTHAR_FOLLOWUP", DaedalusNodeKind.Dialog, "Followup", null, "DIA_CANTHAR_FOLLOWUP", null, new Dictionary<string, string>());

        var graph = MakeGraph(
            [nonMisQuest, kapitel, dlgFollowUp],
            [new DaedalusGraphEdge(nonMisQuest.Id, dlgFollowUp.Id, DaedalusEdgeKind.RequiresVariable, "== 1")]);

        var eval = new DaedalusLiveStateEvaluator();
        var save = new FakeSaveStateProvider();

        // Story counter > 4 (e.g. KAPITEL = 5) -> Running (active) instead of Locked!
        save.Set("KAPITEL", 5);
        var kapitelState = eval.Evaluate(graph, kapitel, save);
        Assert.Equal(DaedalusNodeLiveStatus.Running, kapitelState.Status);
        Assert.Equal(5, kapitelState.RawValue);

        // Non-MIS Quest failed (val == 3) propagates Failed prerequisite to dialog
        save.Set("CANTHAR_WANTS", 3);
        var dlgState = eval.Evaluate(graph, dlgFollowUp, save);
        Assert.Equal(DaedalusNodeLiveStatus.Failed, dlgState.Status);
    }
}
