using System.Text;
using GSE.Core.Encoding;
using GSE.Daedalus.Ast;
using GSE.Daedalus.Binary;
using GSE.Daedalus.Export;
using GSE.Daedalus.Parser;

namespace GSE.Tests.Daedalus;

public class DaedalusScriptExporterTests
{
    private static DaedalusBinaryScript BuildMiniGothicDat(ZenGinCodePage codePage = ZenGinCodePage.Windows1252, string npcDisplayName = "König Lee")
    {
        var dat = new SyntheticGothicDatBuilder(codePage);

        // Constants & globals
        int logRunningIdx = dat.AddInt("LOG_RUNNING", 1, isConst: true);
        int topicArrestIdx = dat.AddString("TOPIC_ARREST", "Verhaftung", isConst: true);
        int misArrestIdx = dat.AddInt("MIS_ARREST", 0);
        int kapitelIdx = dat.AddInt("KAPITEL", 1);

        // Classes
        int cNpcIdx = dat.AddClass("C_NPC", 2);
        int npcNameField = dat.AddClassVar("C_NPC.NAME", DaedalusSymbolType.String, cNpcIdx, count: 1, offset: 0);
        int npcIdField = dat.AddClassVar("C_NPC.ID", DaedalusSymbolType.Int, cNpcIdx, count: 1, offset: 4);

        int cItemIdx = dat.AddClass("C_ITEM", 1);
        int itemNameField = dat.AddClassVar("C_ITEM.NAME", DaedalusSymbolType.String, cItemIdx, count: 1, offset: 0);

        int cInfoIdx = dat.AddClass("C_INFO", 8);
        int infoNpcField = dat.AddClassVar("C_INFO.NPC", DaedalusSymbolType.Int, cInfoIdx, count: 1, offset: 0);
        int infoNrField = dat.AddClassVar("C_INFO.NR", DaedalusSymbolType.Int, cInfoIdx, count: 1, offset: 1);
        int infoCondField = dat.AddClassVar("C_INFO.CONDITION", DaedalusSymbolType.Func, cInfoIdx, count: 1, offset: 2);
        int infoInfoField = dat.AddClassVar("C_INFO.INFORMATION", DaedalusSymbolType.Func, cInfoIdx, count: 1, offset: 3);
        int infoDescField = dat.AddClassVar("C_INFO.DESCRIPTION", DaedalusSymbolType.String, cInfoIdx, count: 1, offset: 4);

        // Externals
        int extInfoAddChoice = dat.AddExternalFunc("Info_AddChoice", 3);
        int extLogCreateTopic = dat.AddExternalFunc("Log_CreateTopic", 2);
        int extBLogEntry = dat.AddExternalFunc("B_LogEntry", 2);

        // Prototype
        int protoNpcIdx = dat.AddPrototype("Npc_Default", cNpcIdx);
        dat.BeginCodeBlock(protoNpcIdx);
        dat.EmitOp(DaedalusOpcode.Return);

        // NPC instance
        int npcNameStr = dat.AddString("S_NPC_NAME", npcDisplayName, isGenerated: true);
        int npcInstIdx = dat.AddInstance("SLD_100_LEE", protoNpcIdx);
        dat.BeginCodeBlock(npcInstIdx);
        dat.EmitOpInt32(DaedalusOpcode.PushVar, npcNameStr);
        dat.EmitOpInt32(DaedalusOpcode.PushVar, npcNameField);
        dat.EmitOp(DaedalusOpcode.AssignString);
        dat.EmitOpInt32(DaedalusOpcode.PushInt, 100);
        dat.EmitOpInt32(DaedalusOpcode.PushVar, npcIdField);
        dat.EmitOp(DaedalusOpcode.AssignInt);
        dat.EmitOp(DaedalusOpcode.Return);

        // Item instance
        int itemNameStr = dat.AddString("S_ITEM_NAME", "Schwert", isGenerated: true);
        int itemInstIdx = dat.AddInstance("ItMw_1H_Sword", cItemIdx);
        dat.BeginCodeBlock(itemInstIdx);
        dat.EmitOpInt32(DaedalusOpcode.PushVar, itemNameStr);
        dat.EmitOpInt32(DaedalusOpcode.PushVar, itemNameField);
        dat.EmitOp(DaedalusOpcode.AssignString);
        dat.EmitOp(DaedalusOpcode.Return);

        // Standalone helper function
        int helperFn = dat.AddFunc("B_Helper", returnType: DaedalusSymbolType.Void);
        dat.BeginCodeBlock(helperFn);
        dat.EmitOpInt32(DaedalusOpcode.PushInt, 2);
        dat.EmitOpInt32(DaedalusOpcode.PushVar, kapitelIdx);
        dat.EmitOp(DaedalusOpcode.AssignInt);
        dat.EmitOp(DaedalusOpcode.Return);

        // Choice function (declared before Information in exported .d!)
        int logTextStr = dat.AddString("S_LOG_ENTRY", "Auftrag angenommen.", isGenerated: true);
        int choiceFn = dat.AddFunc("DIA_LEE_ARREST_Choice", returnType: DaedalusSymbolType.Void);
        dat.BeginCodeBlock(choiceFn);
        dat.EmitOpInt32(DaedalusOpcode.PushVar, logRunningIdx);
        dat.EmitOpInt32(DaedalusOpcode.PushVar, misArrestIdx);
        dat.EmitOp(DaedalusOpcode.AssignInt);
        dat.EmitOpInt32(DaedalusOpcode.PushVar, topicArrestIdx);
        dat.EmitOpInt32(DaedalusOpcode.PushInt, 1);
        dat.EmitOpInt32(DaedalusOpcode.CallExternal, extLogCreateTopic);
        dat.EmitOpInt32(DaedalusOpcode.PushVar, topicArrestIdx);
        dat.EmitOpInt32(DaedalusOpcode.PushVar, logTextStr);
        dat.EmitOpInt32(DaedalusOpcode.CallExternal, extBLogEntry);
        dat.EmitOp(DaedalusOpcode.Return);

        // Condition function
        int condFn = dat.AddFunc("DIA_LEE_ARREST_Cond", returnType: DaedalusSymbolType.Int);
        dat.BeginCodeBlock(condFn);
        dat.EmitOpInt32(DaedalusOpcode.PushInt, 0);
        dat.EmitOpInt32(DaedalusOpcode.PushVar, misArrestIdx);
        dat.EmitOp(DaedalusOpcode.Equal);
        int jmpFalse = dat.EmitJumpPlaceholder(DaedalusOpcode.JumpIfFalse);
        dat.EmitOpInt32(DaedalusOpcode.PushInt, 1);
        dat.EmitOp(DaedalusOpcode.Return);
        dat.PatchJump(jmpFalse, dat.CurrentCodeAddress);
        dat.EmitOpInt32(DaedalusOpcode.PushInt, 0);
        dat.EmitOp(DaedalusOpcode.Return);

        // Information function
        int choiceTextStr = dat.AddString("S_CHOICE_TEXT", "Ich mache es.", isGenerated: true);
        int dlgInstIdx = dat.AddInstance("DIA_LEE_ARREST", cInfoIdx);
        int infoFn = dat.AddFunc("DIA_LEE_ARREST_Info", returnType: DaedalusSymbolType.Void);
        dat.BeginCodeBlock(infoFn);
        dat.EmitOpInt32(DaedalusOpcode.PushInt, dlgInstIdx);
        dat.EmitOpInt32(DaedalusOpcode.PushVar, choiceTextStr);
        dat.EmitOpInt32(DaedalusOpcode.PushInt, choiceFn);
        dat.EmitOpInt32(DaedalusOpcode.CallExternal, extInfoAddChoice);
        dat.EmitOp(DaedalusOpcode.Return);

        // Dialog instance
        int dlgDescStr = dat.AddString("S_DLG_DESC", "Verhaftung", isGenerated: true);
        dat.BeginCodeBlock(dlgInstIdx);
        dat.EmitOpInt32(DaedalusOpcode.PushInt, npcInstIdx);
        dat.EmitOpInt32(DaedalusOpcode.PushVar, infoNpcField);
        dat.EmitOp(DaedalusOpcode.AssignInt);
        dat.EmitOpInt32(DaedalusOpcode.PushInt, 1);
        dat.EmitOpInt32(DaedalusOpcode.PushVar, infoNrField);
        dat.EmitOp(DaedalusOpcode.AssignInt);
        dat.EmitOpInt32(DaedalusOpcode.PushInt, condFn);
        dat.EmitOpInt32(DaedalusOpcode.PushVar, infoCondField);
        dat.EmitOp(DaedalusOpcode.AssignFunc);
        dat.EmitOpInt32(DaedalusOpcode.PushInt, infoFn);
        dat.EmitOpInt32(DaedalusOpcode.PushVar, infoInfoField);
        dat.EmitOp(DaedalusOpcode.AssignFunc);
        dat.EmitOpInt32(DaedalusOpcode.PushVar, dlgDescStr);
        dat.EmitOpInt32(DaedalusOpcode.PushVar, infoDescField);
        dat.EmitOp(DaedalusOpcode.AssignString);
        dat.EmitOp(DaedalusOpcode.Return);

        byte[] bytes = dat.Build(50);
        return new GothicDatReader().Read(bytes, "GOTHIC.DAT", codePage);
    }

    [Fact]
    public async Task ExportAsync_Roundtrip_ExportsCompilableTreeAndReparsesCleanly()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "GSE_ExportTest_" + Guid.NewGuid().ToString("N"));
        try
        {
            DaedalusBinaryScript binScript = BuildMiniGothicDat();
            var exporter = new DaedalusScriptExporter();

            var progressReports = new List<DaedalusExportProgress>();
            var progress = new Progress<DaedalusExportProgress>(p => progressReports.Add(p));

            DaedalusExportResult result = await exporter.ExportAsync(
                binScript,
                new DaedalusExportOptions(tempDir, DaedalusExportEncoding.Windows1252, GenerateGothicSrc: true, GroupDialogsByNpc: true, IncludeExternalsReference: true),
                outputUnitTexts: null,
                progress);

            Assert.True(result.FilesWritten >= 8);
            Assert.NotNull(result.GothicSrcPath);
            Assert.True(File.Exists(result.GothicSrcPath));
            Assert.True(File.Exists(Path.Combine(tempDir, "_Intern", "Constants.d")));
            Assert.True(File.Exists(Path.Combine(tempDir, "_Intern", "Classes.d")));
            Assert.True(File.Exists(Path.Combine(tempDir, "_Intern", "Externals.d")));
            Assert.True(File.Exists(Path.Combine(tempDir, "Story", "Story_Globals.d")));
            Assert.True(File.Exists(Path.Combine(tempDir, "Content", "Prototypes", "Prototypes.d")));
            Assert.True(File.Exists(Path.Combine(tempDir, "Content", "Items", "Items.d")));
            Assert.True(File.Exists(Path.Combine(tempDir, "Content", "NPCs", "NPCs.d")));
            Assert.True(File.Exists(Path.Combine(tempDir, "Story", "Functions", "Functions.d")));

            string dlgPath = Path.Combine(tempDir, "Story", "Dialoge", "DIA_SLD_100_LEE.d");
            Assert.True(File.Exists(dlgPath));

            // Verify critical Daedalus declaration order inside dialog file: Choice -> Condition -> Info -> instance
            string dlgContent = File.ReadAllText(dlgPath, EncodingHelper.GetEncoding(1252));
            int idxChoice = dlgContent.IndexOf("func void DIA_LEE_ARREST_Choice", StringComparison.Ordinal);
            int idxCond = dlgContent.IndexOf("func int DIA_LEE_ARREST_Cond", StringComparison.Ordinal);
            int idxInfo = dlgContent.IndexOf("func void DIA_LEE_ARREST_Info", StringComparison.Ordinal);
            int idxInst = dlgContent.IndexOf("instance DIA_LEE_ARREST", StringComparison.Ordinal);
            Assert.True(idxChoice >= 0 && idxCond > idxChoice && idxInfo > idxCond && idxInst > idxInfo);

            // Verify Gothic.src excludes Externals.d
            string srcContent = File.ReadAllText(result.GothicSrcPath);
            Assert.DoesNotContain("Externals.d", srcContent);
            Assert.Contains(@"Story\Dialoge\DIA_SLD_100_LEE.d", srcContent);

            // Roundtrip: Parse exported directory back with DaedalusParser!
            DaedalusParseResult reparsed = await new DaedalusParser().ParseDirectoryAsync(tempDir, ZenGinCodePage.Windows1252);
            Assert.DoesNotContain(reparsed.Diagnostics, d => d.Severity == DaedalusDiagnosticSeverity.Error);
            Assert.True(reparsed.Constants.ContainsKey("LOG_RUNNING"));
            Assert.True(reparsed.Variables.ContainsKey("MIS_ARREST"));
            Assert.True(reparsed.Npcs.ContainsKey("SLD_100_LEE"));
            Assert.True(reparsed.Items.ContainsKey("ItMw_1H_Sword"));
            Assert.True(reparsed.Dialogs.ContainsKey("DIA_LEE_ARREST"));
            Assert.True(reparsed.LogTopics.ContainsKey("TOPIC_ARREST"));
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Theory]
    [InlineData(ZenGinCodePage.Windows1252, DaedalusExportEncoding.Windows1252, "König Groß")]
    [InlineData(ZenGinCodePage.Windows1250, DaedalusExportEncoding.Windows1250, "Górnicza Dolina")]
    [InlineData(ZenGinCodePage.Windows1251, DaedalusExportEncoding.Windows1251, "Ксардас")]
    [InlineData(ZenGinCodePage.Windows1252, DaedalusExportEncoding.Utf8, "König Groß")]
    public async Task ExportAsync_RespectsTargetEncoding(
        ZenGinCodePage sourceCp,
        DaedalusExportEncoding exportEncoding,
        string npcName)
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "GSE_EncTest_" + Guid.NewGuid().ToString("N"));
        try
        {
            DaedalusBinaryScript binScript = BuildMiniGothicDat(sourceCp, npcName);
            await new DaedalusScriptExporter().ExportAsync(
                binScript,
                new DaedalusExportOptions(tempDir, exportEncoding, GenerateGothicSrc: false, GroupDialogsByNpc: false, IncludeExternalsReference: false));

            string npcFile = Path.Combine(tempDir, "Content", "NPCs", "NPCs.d");
            byte[] rawBytes = File.ReadAllBytes(npcFile);
            Encoding enc = exportEncoding == DaedalusExportEncoding.Utf8
                ? new UTF8Encoding(false)
                : EncodingHelper.GetEncoding((int)exportEncoding);

            string decoded = enc.GetString(rawBytes);
            Assert.Contains(npcName, decoded);
            Assert.False(File.Exists(Path.Combine(tempDir, "Gothic.src")));
            Assert.False(File.Exists(Path.Combine(tempDir, "_Intern", "Externals.d")));
            Assert.True(File.Exists(Path.Combine(tempDir, "Story", "Dialoge", "Dialogs.d")));
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void SanitizeFileName_HandlesTraversalAndWindowsReservedNames()
    {
        Assert.Equal("_CON", DaedalusScriptExporter.SanitizeFileName("CON"));
        Assert.Equal("_.._Bad_Name", DaedalusScriptExporter.SanitizeFileName("../../Bad:Name"));
        Assert.Equal("Unassigned", DaedalusScriptExporter.SanitizeFileName("   "));
    }
}
