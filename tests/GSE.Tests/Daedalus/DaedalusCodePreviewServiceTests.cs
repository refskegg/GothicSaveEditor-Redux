using GSE.Core.Bridge;
using GSE.Daedalus.Ast;
using GSE.Daedalus.Binary;
using GSE.Daedalus.Graph;
using GSE.Daedalus.Parser;
using GSE.Daedalus.Preview;

namespace GSE.Tests.Daedalus;

public class DaedalusCodePreviewServiceTests
{
    private sealed class FakeSaveStateProvider : ISaveVariableStateProvider
    {
        private readonly Dictionary<string, int> _values;

        public FakeSaveStateProvider(bool hasActiveSave, Dictionary<string, int>? values = null)
        {
            HasActiveSave = hasActiveSave;
            _values = values ?? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        }

        public bool HasActiveSave { get; }
        public string? ActiveSaveFilePath => HasActiveSave ? "test.sav" : null;

        public bool TryGetValue(string fullVariableName, out int value)
        {
            if (!HasActiveSave)
            {
                value = 0;
                return false;
            }
            return _values.TryGetValue(fullVariableName, out value);
        }

        public IReadOnlyDictionary<string, int> GetSnapshot() => _values;
    }

    [Fact]
    public void BuildPreview_FromSource_IncludesInstanceConditionInfoChoices_AndLiveValues()
    {
        var files = new Dictionary<string, string>
        {
            ["dialog.d"] = """
                var int MIS_ARREST;
                var int KAPITEL;
                instance SLD_100_LEE (C_NPC) { name[0] = "Lee"; id = 100; };
                instance DIA_LEE_ARREST (C_INFO)
                {
                    npc = SLD_100_LEE;
                    nr = 1;
                    condition = DIA_LEE_ARREST_Cond;
                    information = DIA_LEE_ARREST_Info;
                    description = "Verhaftung";
                };
                func int DIA_LEE_ARREST_Cond()
                {
                    if (MIS_ARREST == 0) && (KAPITEL == 2)
                    {
                        return TRUE;
                    };
                    return FALSE;
                };
                func void DIA_LEE_ARREST_Info()
                {
                    Info_AddChoice(DIA_LEE_ARREST, "Annehmen", DIA_LEE_ARREST_Yes);
                };
                func void DIA_LEE_ARREST_Yes()
                {
                    MIS_ARREST = 1;
                };
                func void B_Kapitelwechsel()
                {
                    KAPITEL += 1;
                };
                """
        };

        var parseResult = new DaedalusParser().ParseSourceTexts(files);
        var fullGraph = new DaedalusGraphBuilder().BuildFullGraph(parseResult);
        DaedalusGraphNode dlgNode = fullGraph.NodeById["dialog:DIA_LEE_ARREST"];

        var saveState = new FakeSaveStateProvider(true, new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["MIS_ARREST"] = 1,
            ["KAPITEL"] = 2,
            ["DIA_LEE_ARREST"] = 0
        });

        var service = new DaedalusCodePreviewService();
        DaedalusNodeCodePreview preview = service.BuildPreview(parseResult, dlgNode, saveState);

        Assert.Equal("DIA_LEE_ARREST", preview.HeaderTitle);
        Assert.Equal(4, preview.Sections.Count);
        Assert.Equal("instance DIA_LEE_ARREST", preview.Sections[0].Title);
        Assert.Equal("Condition: DIA_LEE_ARREST_Cond", preview.Sections[1].Title);
        Assert.Equal("Information: DIA_LEE_ARREST_Info", preview.Sections[2].Title);
        Assert.Equal("Choice: DIA_LEE_ARREST_Yes", preview.Sections[3].Title);

        // Check live annotations
        var misVar = Assert.Single(preview.AllReferencedVariables, v => v.VariableName == "MIS_ARREST");
        Assert.True(misVar.ExistsInSave);
        Assert.Equal(1, misVar.CurrentValue);
        Assert.Equal("LOG_RUNNING", misVar.SemanticLabel);
        Assert.True(misVar.IsQuestVariable);

        var kapVar = Assert.Single(preview.AllReferencedVariables, v => v.VariableName == "KAPITEL");
        Assert.Equal(2, kapVar.CurrentValue);

        var condSection = preview.Sections[1];
        Assert.Contains("// [LIVE:", condSection.AnnotatedCodeText);
        Assert.Contains("MIS_ARREST = 1 (LOG_RUNNING)", condSection.AnnotatedCodeText);

        // Standalone function preview
        DaedalusNodeCodePreview fnPreview = service.BuildFunctionPreview(parseResult, "B_Kapitelwechsel", saveState);
        Assert.Single(fnPreview.Sections);
        Assert.Contains("KAPITEL += 1;", fnPreview.Sections[0].CodeText);
        Assert.Contains("KAPITEL = 2", fnPreview.Sections[0].AnnotatedCodeText);
    }

    [Fact]
    public void BuildPreview_WithoutActiveSave_ReturnsNullCurrentValuesAndNoAnnotatedLiveComments()
    {
        var files = new Dictionary<string, string>
        {
            ["quest.d"] = """
                var int MIS_TEST;
                func void B_Test() { MIS_TEST = 2; };
                """
        };

        var parseResult = new DaedalusParser().ParseSourceTexts(files);
        var fullGraph = new DaedalusGraphBuilder().BuildFullGraph(parseResult);
        DaedalusGraphNode questNode = fullGraph.NodeById["quest:MIS_TEST"];

        var service = new DaedalusCodePreviewService();

        foreach (ISaveVariableStateProvider? state in new ISaveVariableStateProvider?[] { null, new FakeSaveStateProvider(false) })
        {
            DaedalusNodeCodePreview preview = service.BuildPreview(parseResult, questNode, state);
            Assert.NotEmpty(preview.Sections);
            var misVar = Assert.Single(preview.AllReferencedVariables, v => v.VariableName == "MIS_TEST");
            Assert.False(misVar.ExistsInSave);
            Assert.Null(misVar.CurrentValue);
            Assert.DoesNotContain("// [LIVE:", preview.Sections[0].AnnotatedCodeText);
        }
    }

    [Fact]
    public void BuildPreview_FromBinaryDat_FormatsStructuredIfElseBlocksAndPreservesBinaryScript()
    {
        var dat = new SyntheticGothicDatBuilder();
        int misIdx = dat.AddInt("MIS_DAT_QUEST", 0);
        int cInfoIdx = dat.AddClass("C_INFO", 8);
        int condField = dat.AddClassVar("C_INFO.CONDITION", DaedalusSymbolType.Func, cInfoIdx, 3);
        int infoField = dat.AddClassVar("C_INFO.INFORMATION", DaedalusSymbolType.Func, cInfoIdx, 4);
        int descField = dat.AddClassVar("C_INFO.DESCRIPTION", DaedalusSymbolType.String, cInfoIdx, 5);
        int npcField = dat.AddClassVar("C_INFO.NPC", DaedalusSymbolType.Int, cInfoIdx, 0);

        int cNpcIdx = dat.AddClass("C_NPC", 2);
        int npcNameField = dat.AddClassVar("C_NPC.NAME", DaedalusSymbolType.String, cNpcIdx, 0);

        int npcNameStr = dat.AddString("S_NPC", "Diego", isGenerated: true);
        int npcInst = dat.AddInstance("PC_THIEF", cNpcIdx);
        dat.BeginCodeBlock(npcInst);
        dat.EmitOpInt32(DaedalusOpcode.PushVar, npcNameStr);
        dat.EmitOpInt32(DaedalusOpcode.PushVar, npcNameField);
        dat.EmitOp(DaedalusOpcode.AssignString);
        dat.EmitOp(DaedalusOpcode.Return);

        int condFn = dat.AddFunc("DIA_DIEGO_COND", returnType: DaedalusSymbolType.Int);
        dat.BeginCodeBlock(condFn);
        // if (MIS_DAT_QUEST == 0) { return 1; } else { return 0; }
        dat.EmitOpInt32(DaedalusOpcode.PushInt, 0);
        dat.EmitOpInt32(DaedalusOpcode.PushVar, misIdx);
        dat.EmitOp(DaedalusOpcode.Equal);
        int jmpFalsePos = dat.EmitJumpPlaceholder(DaedalusOpcode.JumpIfFalse);
        dat.EmitOpInt32(DaedalusOpcode.PushInt, 1);
        dat.EmitOp(DaedalusOpcode.Return);
        int jmpElseEndPos = dat.EmitJumpPlaceholder(DaedalusOpcode.Jump);
        int elseStartAddr = dat.CurrentCodeAddress;
        dat.PatchJump(jmpFalsePos, elseStartAddr);
        dat.EmitOpInt32(DaedalusOpcode.PushInt, 0);
        dat.EmitOp(DaedalusOpcode.Return);
        dat.PatchJump(jmpElseEndPos, dat.CurrentCodeAddress);

        int infoFn = dat.AddFunc("DIA_DIEGO_INFO", returnType: DaedalusSymbolType.Void);
        dat.BeginCodeBlock(infoFn);
        dat.EmitOpInt32(DaedalusOpcode.PushInt, 1);
        dat.EmitOpInt32(DaedalusOpcode.PushVar, misIdx);
        dat.EmitOp(DaedalusOpcode.AssignInt);
        dat.EmitOp(DaedalusOpcode.Return);

        int descStr = dat.AddString("S_DESC", "Hallo Diego", isGenerated: true);
        int dlgInst = dat.AddInstance("DIA_DIEGO_HELLO", cInfoIdx);
        dat.BeginCodeBlock(dlgInst);
        dat.EmitOpInt32(DaedalusOpcode.PushInt, npcInst);
        dat.EmitOpInt32(DaedalusOpcode.PushVar, npcField);
        dat.EmitOp(DaedalusOpcode.AssignInt);
        dat.EmitOpInt32(DaedalusOpcode.PushInt, condFn);
        dat.EmitOpInt32(DaedalusOpcode.PushVar, condField);
        dat.EmitOp(DaedalusOpcode.AssignFunc);
        dat.EmitOpInt32(DaedalusOpcode.PushInt, infoFn);
        dat.EmitOpInt32(DaedalusOpcode.PushVar, infoField);
        dat.EmitOp(DaedalusOpcode.AssignFunc);
        dat.EmitOpInt32(DaedalusOpcode.PushVar, descStr);
        dat.EmitOpInt32(DaedalusOpcode.PushVar, descField);
        dat.EmitOp(DaedalusOpcode.AssignString);
        dat.EmitOp(DaedalusOpcode.Return);

        byte[] datBytes = dat.Build();
        DaedalusBinaryScript binScript = new GothicDatReader().Read(datBytes, "GOTHIC.DAT");
        DaedalusParseResult parseResult = new GothicDatDecompiler().Decompile(binScript);

        Assert.NotNull(parseResult.BinaryScript);

        var fullGraph = new DaedalusGraphBuilder().BuildFullGraph(parseResult);
        DaedalusGraphNode dlgNode = fullGraph.NodeById["dialog:DIA_DIEGO_HELLO"];

        var service = new DaedalusCodePreviewService();
        DaedalusNodeCodePreview preview = service.BuildPreview(parseResult, dlgNode, new FakeSaveStateProvider(true, new() { ["MIS_DAT_QUEST"] = 0 }));

        Assert.Equal(3, preview.Sections.Count);
        string condCode = preview.Sections[1].CodeText;
        Assert.Contains("func int DIA_DIEGO_COND()", condCode);
        Assert.Contains("if (MIS_DAT_QUEST == 0)", condCode);
        Assert.Contains("else", condCode);
        Assert.Contains("    {", condCode);
    }

    [Fact]
    public void BuildPreview_WithKnownSemanticQuestVariables_MarksNonMisAsQuestWithoutMisleadingLogLabel()
    {
        var files = new Dictionary<string, string>
        {
            ["canthar.d"] = """
                var int CANTHAR_WANTS;
                func void B_Canthar() { CANTHAR_WANTS = 2; };
                """
        };

        var parseResult = new DaedalusParser().ParseSourceTexts(files);
        var node = new DaedalusGraphNode(
            "var:CANTHAR_WANTS",
            DaedalusNodeKind.Variable,
            "CANTHAR_WANTS",
            "Variable",
            "CANTHAR_WANTS",
            null,
            new Dictionary<string, string>());

        var service = new DaedalusCodePreviewService();
        var knownQuests = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "CANTHAR_WANTS" };
        var save = new FakeSaveStateProvider(true, new() { ["CANTHAR_WANTS"] = 2 });

        DaedalusNodeCodePreview preview = service.BuildPreview(parseResult, node, save, knownQuests);
        var cantharVar = Assert.Single(preview.AllReferencedVariables, v => v.VariableName == "CANTHAR_WANTS");
        Assert.True(cantharVar.IsQuestVariable);
        Assert.Equal(2, cantharVar.CurrentValue);
        Assert.Null(cantharVar.SemanticLabel);
    }
}
