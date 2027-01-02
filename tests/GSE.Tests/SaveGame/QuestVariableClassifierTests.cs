using GSE.Core.Bridge;
using GSE.SaveGame.Diff;
using GSE.SaveGame.Filtering;
using GSE.SaveGame.Models;

namespace GSE.Tests.SaveGame;

public class QuestVariableClassifierTests
{
    private sealed class FakeQuestSymbolProvider : IDaedalusQuestSymbolProvider
    {
        private readonly HashSet<string> _names;

        public FakeQuestSymbolProvider(bool hasLoadedScripts, params string[] names)
        {
            HasLoadedScripts = hasLoadedScripts;
            _names = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
        }

        public bool HasLoadedScripts { get; }
        public string? LoadedScriptsSource => HasLoadedScripts ? "GOTHIC.DAT" : null;
        public int QuestSymbolCount => _names.Count;
        public bool IsQuestVariable(string variableName) => _names.Contains(variableName);
        public IReadOnlySet<string> GetQuestVariableNames() => _names;
    }

    private static GothicVariable Var(string name, int value = 1, int? arrayIndex = null) =>
        new(name, 0, value, arrayIndex);

    [Theory]
    [InlineData("MIS_ARREST")]
    [InlineData("KAPITEL")]
    [InlineData("CHAPTER")]
    [InlineData("QUEST_BANDITS")]
    [InlineData("Q_MAIN_01")]
    [InlineData("STORY_GORN")]
    [InlineData("MISSION_ORC")]
    [InlineData("TASK_DELIVER")]
    [InlineData("CANTHAR_WANTS")]
    [InlineData("FISK_PACKAGE")]
    [InlineData("SATURAS_RING")]
    public void PureSavegameMode_DetectsExpectedQuestAndStoryVariables(string variableName)
    {
        var allVars = new[]
        {
            Var("DIA_CANTHAR_PAY"),
            Var("DIA_STT_301_FISK_HELLO"),
            Var("DIA_ADDON_SATURAS_HELLO"),
            Var(variableName)
        };

        var ctx = SaveGameQuestContext.BuildFromVariables(allVars);
        Assert.True(QuestVariableClassifier.IsQuestVariable(Var(variableName), ctx));

        var criteria = new VariableFilterCriteria(string.Empty, VariableCategoryFilter.Quests, VariableValueFilter.All);
        Assert.True(VariableFilter.Matches(Var(variableName), criteria, ctx));
    }

    [Theory]
    [InlineData("DIA_CANTHAR_PAY", null)]
    [InlineData("AIV_CANTHAR", null)]
    [InlineData("aivar", 0)]
    [InlineData("CANTHAR_ARRAY", 1)]
    [InlineData("Knows_GetClaws", null)]
    [InlineData("PLAYER_TALENT_SMITH", null)]
    [InlineData("GIL_SLD", null)]
    [InlineData("ItMw_ShortSword", null)]
    [InlineData("CANTHAR_ISDEAD", null)]
    [InlineData("CANTHAR_GOLD", null)]
    [InlineData("CANTHAR_EXP", null)]
    [InlineData("CANTHAR_DAY", null)]
    [InlineData("CANTHAR_TIMER", null)]
    [InlineData("KILL_COUNTER", null)]
    [InlineData("TEMP_OFFSET", null)]
    [InlineData("HERO_LEVEL", null)]
    public void PureSavegameMode_RejectsFalsePositives(string variableName, int? arrayIndex)
    {
        var allVars = new[]
        {
            Var("DIA_CANTHAR_PAY"),
            Var("DIA_HERO_TALK"),
            Var(variableName, 1, arrayIndex)
        };

        var ctx = SaveGameQuestContext.BuildFromVariables(allVars);
        Assert.False(QuestVariableClassifier.IsQuestVariable(Var(variableName, 1, arrayIndex), ctx));
    }

    [Fact]
    public void ScriptMode_UsesSemanticProviderTruthAndRejectsExcludedNames()
    {
        var ctx = SaveGameQuestContext.BuildFromVariables([Var("DIA_CANTHAR_PAY")]);
        var provider = new FakeQuestSymbolProvider(
            hasLoadedScripts: true,
            "XYZ_DRACHENJAGD",
            "DIA_FAKE_IN_PROVIDER",
            "AIV_FAKE_IN_PROVIDER");

        Assert.True(QuestVariableClassifier.IsQuestVariable(Var("XYZ_DRACHENJAGD"), ctx, provider));
        Assert.True(QuestVariableClassifier.IsQuestVariable(Var("MIS_SAFETY_NET"), ctx, provider));

        // Heuristic-only match must NOT pass in script mode when not in provider
        Assert.False(QuestVariableClassifier.IsQuestVariable(Var("CANTHAR_RANDOM_FLAG"), ctx, provider));

        // Excluded prefixes and arrays must ALWAYS be rejected even if present in provider
        Assert.False(QuestVariableClassifier.IsQuestVariable(Var("DIA_FAKE_IN_PROVIDER"), ctx, provider));
        Assert.False(QuestVariableClassifier.IsQuestVariable(Var("AIV_FAKE_IN_PROVIDER"), ctx, provider));
        Assert.False(QuestVariableClassifier.IsQuestVariable(Var("XYZ_DRACHENJAGD", 1, arrayIndex: 0), ctx, provider));
    }

    [Fact]
    public async Task SaveDiffEngine_ClassifiesNonMisQuestsInBothHeuristicAndScriptModes()
    {
        var saveA = new GSE.SaveGame.Primitives.SaveGame("A.sav", new List<GothicVariable>
        {
            new("DIA_CANTHAR_PAY", 10, 0),
            new("KAPITEL", 20, 1),
            new("CANTHAR_WANTS", 30, 0),
            new("XYZ_MOD_QUEST", 40, 0)
        });

        var saveB = new GSE.SaveGame.Primitives.SaveGame("B.sav", new List<GothicVariable>
        {
            new("DIA_CANTHAR_PAY", 10, 1),
            new("KAPITEL", 20, 2),
            new("CANTHAR_WANTS", 30, 1),
            new("XYZ_MOD_QUEST", 40, 1)
        });

        // Pure savegame mode
        var heuristicEngine = new SaveDiffEngine();
        SaveDiffResult heuristicDiff = await heuristicEngine.CompareAsync(saveA, saveB);
        Assert.Equal(DiffVariableCategory.Quest, heuristicDiff.Entries.Single(e => e.VariableName == "KAPITEL").Category);
        Assert.Equal(DiffVariableCategory.Quest, heuristicDiff.Entries.Single(e => e.VariableName == "CANTHAR_WANTS").Category);
        Assert.Equal(DiffVariableCategory.Dialog, heuristicDiff.Entries.Single(e => e.VariableName == "DIA_CANTHAR_PAY").Category);
        Assert.Equal(DiffVariableCategory.Other, heuristicDiff.Entries.Single(e => e.VariableName == "XYZ_MOD_QUEST").Category);

        // Script mode
        var provider = new FakeQuestSymbolProvider(hasLoadedScripts: true, "XYZ_MOD_QUEST", "KAPITEL");
        var scriptEngine = new SaveDiffEngine(provider);
        SaveDiffResult scriptDiff = await scriptEngine.CompareAsync(saveA, saveB);
        Assert.Equal(DiffVariableCategory.Quest, scriptDiff.Entries.Single(e => e.VariableName == "XYZ_MOD_QUEST").Category);
        Assert.Equal(DiffVariableCategory.Quest, scriptDiff.Entries.Single(e => e.VariableName == "KAPITEL").Category);
        Assert.Equal(DiffVariableCategory.Other, scriptDiff.Entries.Single(e => e.VariableName == "CANTHAR_WANTS").Category);
    }
}
