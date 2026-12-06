using System.Buffers.Binary;
using System.Text;
using GSE.Daedalus.Ast;
using GSE.Daedalus.Binary;
using GSE.Daedalus.Graph;

namespace GSE.Tests.Daedalus;

public class GothicDatDecompilerTests : IDisposable
{
    private readonly string _tempDir;

    public GothicDatDecompilerTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "GSE_DecompTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    private static byte[] BuildMiniGothicDat()
    {
        var b = new SyntheticGothicDatBuilder();

        // Constants & globals
        int logRunning = b.AddInt("LOG_RUNNING", 1, isConst: true);
        int logSuccess = b.AddInt("LOG_SUCCESS", 2, isConst: true);
        int topicArrest = b.AddString("TOPIC_ARREST", "Arrest", isConst: true);
        int misArrest = b.AddInt("MIS_ARREST", 0, isConst: false);
        int strDesc = b.AddString("10", "Talk to Lee", isConst: true, isGenerated: true);
        int strLee = b.AddString("11", "Lee", isConst: true, isGenerated: true);
        int strSword = b.AddString("12", "Bastard Sword", isConst: true, isGenerated: true);
        int strLogText = b.AddString("13", "Lee wants me to arrest someone.", isConst: true, isGenerated: true);
        int strTopicInlined = b.AddString("14", "Arrest", isConst: true, isGenerated: true);

        // Classes & ClassVars
        int cNpc = b.AddClass("C_NPC");
        int fNpcName = b.AddClassVar("C_NPC.NAME", DaedalusSymbolType.String, cNpc, count: 5);
        int fNpcId = b.AddClassVar("C_NPC.ID", DaedalusSymbolType.Int, cNpc);

        int cItem = b.AddClass("C_Item");
        int fItemName = b.AddClassVar("C_Item.NAME", DaedalusSymbolType.String, cItem);

        int cInfo = b.AddClass("C_INFO");
        int fInfoNpc = b.AddClassVar("C_INFO.NPC", DaedalusSymbolType.Int, cInfo);
        int fInfoNr = b.AddClassVar("C_INFO.NR", DaedalusSymbolType.Int, cInfo);
        int fInfoCond = b.AddClassVar("C_INFO.CONDITION", DaedalusSymbolType.Func, cInfo);
        int fInfoInfo = b.AddClassVar("C_INFO.INFORMATION", DaedalusSymbolType.Func, cInfo);
        int fInfoDesc = b.AddClassVar("C_INFO.DESCRIPTION", DaedalusSymbolType.String, cInfo);
        int fInfoPerm = b.AddClassVar("C_INFO.PERMANENT", DaedalusSymbolType.Int, cInfo);

        // Externals
        int fnKnowsInfo = b.AddExternalFunc("Npc_KnowsInfo", 2, DaedalusSymbolType.Int);
        int fnCreateTopic = b.AddExternalFunc("Log_CreateTopic", 2);
        int fnLogEntry = b.AddExternalFunc("B_LogEntry", 2);
        int fnGiveItems = b.AddExternalFunc("B_GiveInvItems", 4);
        int fnAddChoice = b.AddExternalFunc("Info_AddChoice", 3);

        // Prototype & Instances
        int protoNpc = b.AddPrototype("Npc_Default", cNpc);
        int npcHero = b.AddInstance("HERO", protoNpc);
        int npcLee = b.AddInstance("SLD_100_LEE", protoNpc);
        int itemSword = b.AddInstance("ITMW_SWORD", cItem);
        int dlgIntro = b.AddInstance("DIA_LEE_INTRO", cInfo);
        int dlgArrest = b.AddInstance("DIA_LEE_ARREST", cInfo);

        // Functions
        int fnCond = b.AddFunc("DIA_LEE_ARREST_CONDITION", 0, DaedalusSymbolType.Int);
        int fnInfo = b.AddFunc("DIA_LEE_ARREST_INFO", 0, DaedalusSymbolType.Void);
        int fnChoice = b.AddFunc("DIA_LEE_ARREST_ACCEPT", 0, DaedalusSymbolType.Void);

        // Prototype init: ID = 99
        b.BeginCodeBlock(protoNpc);
        b.EmitOpInt32(DaedalusOpcode.PushInt, 99);
        b.EmitOpInt32(DaedalusOpcode.PushVar, fNpcId);
        b.EmitOp(DaedalusOpcode.AssignInt);
        b.EmitOp(DaedalusOpcode.Return);

        // SLD_100_LEE init: NAME[0] = "Lee"
        b.BeginCodeBlock(npcLee);
        b.EmitOpInt32(DaedalusOpcode.PushVar, strLee);
        b.EmitPushArrayVar(fNpcName, 0);
        b.EmitOp(DaedalusOpcode.AssignString);
        b.EmitOp(DaedalusOpcode.Return);

        // ITMW_SWORD init: NAME = "Bastard Sword"
        b.BeginCodeBlock(itemSword);
        b.EmitOpInt32(DaedalusOpcode.PushVar, strSword);
        b.EmitOpInt32(DaedalusOpcode.PushVar, fItemName);
        b.EmitOp(DaedalusOpcode.AssignString);
        b.EmitOp(DaedalusOpcode.Return);

        // DIA_LEE_ARREST init
        b.BeginCodeBlock(dlgArrest);
        b.EmitOpInt32(DaedalusOpcode.PushInt, npcLee);
        b.EmitOpInt32(DaedalusOpcode.PushVar, fInfoNpc);
        b.EmitOp(DaedalusOpcode.AssignInt);

        b.EmitOpInt32(DaedalusOpcode.PushInt, 10);
        b.EmitOpInt32(DaedalusOpcode.PushVar, fInfoNr);
        b.EmitOp(DaedalusOpcode.AssignInt);

        b.EmitOpInt32(DaedalusOpcode.PushInt, fnCond);
        b.EmitOpInt32(DaedalusOpcode.PushVar, fInfoCond);
        b.EmitOp(DaedalusOpcode.AssignFunc);

        b.EmitOpInt32(DaedalusOpcode.PushInt, fnInfo);
        b.EmitOpInt32(DaedalusOpcode.PushVar, fInfoInfo);
        b.EmitOp(DaedalusOpcode.AssignFunc);

        b.EmitOpInt32(DaedalusOpcode.PushVar, strDesc);
        b.EmitOpInt32(DaedalusOpcode.PushVar, fInfoDesc);
        b.EmitOp(DaedalusOpcode.AssignString);

        b.EmitOpInt32(DaedalusOpcode.PushInt, 0);
        b.EmitOpInt32(DaedalusOpcode.PushVar, fInfoPerm);
        b.EmitOp(DaedalusOpcode.AssignInt);
        b.EmitOp(DaedalusOpcode.Return);

        // DIA_LEE_ARREST_CONDITION: if (MIS_ARREST == 0 && Npc_KnowsInfo(other, DIA_LEE_INTRO))
        b.BeginCodeBlock(fnCond);
        b.EmitOpInt32(DaedalusOpcode.PushInt, 0);
        b.EmitOpInt32(DaedalusOpcode.PushVar, misArrest);
        b.EmitOp(DaedalusOpcode.Equal);
        b.EmitOpInt32(DaedalusOpcode.JumpIfFalse, b.CurrentCodeAddress + 20);
        b.EmitOpInt32(DaedalusOpcode.PushInt, npcHero);
        b.EmitOpInt32(DaedalusOpcode.PushInt, dlgIntro);
        b.EmitOpInt32(DaedalusOpcode.CallExternal, fnKnowsInfo);
        b.EmitOp(DaedalusOpcode.PopInt);
        b.EmitOpInt32(DaedalusOpcode.PushInt, 1);
        b.EmitOp(DaedalusOpcode.Return);

        // DIA_LEE_ARREST_INFO: Info_AddChoice(DIA_LEE_ARREST, "Accept", DIA_LEE_ARREST_ACCEPT)
        b.BeginCodeBlock(fnInfo);
        b.EmitOpInt32(DaedalusOpcode.PushInt, dlgArrest);
        b.EmitOpInt32(DaedalusOpcode.PushVar, strDesc);
        b.EmitOpInt32(DaedalusOpcode.PushInt, fnChoice);
        b.EmitOpInt32(DaedalusOpcode.CallExternal, fnAddChoice);
        b.EmitOp(DaedalusOpcode.Return);

        // DIA_LEE_ARREST_ACCEPT: MIS_ARREST = LOG_RUNNING; Log_CreateTopic(TOPIC_ARREST, 1); B_LogEntry("Arrest", ...); B_GiveInvItems(other, self, ITMW_SWORD, 1);
        b.BeginCodeBlock(fnChoice);
        b.EmitOpInt32(DaedalusOpcode.PushVar, logRunning);
        b.EmitOpInt32(DaedalusOpcode.PushVar, misArrest);
        b.EmitOp(DaedalusOpcode.AssignInt);

        b.EmitOpInt32(DaedalusOpcode.PushVar, topicArrest);
        b.EmitOpInt32(DaedalusOpcode.PushInt, 1);
        b.EmitOpInt32(DaedalusOpcode.CallExternal, fnCreateTopic);

        // Test inlined \xFF topic string recovery!
        b.EmitOpInt32(DaedalusOpcode.PushVar, strTopicInlined);
        b.EmitOpInt32(DaedalusOpcode.PushVar, strLogText);
        b.EmitOpInt32(DaedalusOpcode.CallExternal, fnLogEntry);

        b.EmitOpInt32(DaedalusOpcode.PushInt, npcHero);
        b.EmitOpInt32(DaedalusOpcode.PushInt, npcLee);
        b.EmitOpInt32(DaedalusOpcode.PushInt, itemSword);
        b.EmitOpInt32(DaedalusOpcode.PushInt, 1);
        b.EmitOpInt32(DaedalusOpcode.CallExternal, fnGiveItems);
        b.EmitOp(DaedalusOpcode.Return);

        _ = logSuccess;
        return b.Build();
    }

    [Fact]
    public void Decompile_MiniGothicDat_BuildsCompleteGraphWithAllEdges()
    {
        byte[] dat = BuildMiniGothicDat();
        var script = new GothicDatReader().Read(dat, "GOTHIC.DAT");
        var decompiler = new GothicDatDecompiler();

        DaedalusParseResult parseResult = decompiler.Decompile(script, DaedalusSourceKind.CompiledDat);

        Assert.Equal(DaedalusSourceKind.CompiledDat, parseResult.SourceKind);
        Assert.True(parseResult.Constants.ContainsKey("LOG_RUNNING"));
        Assert.True(parseResult.Variables.ContainsKey("MIS_ARREST"));
        Assert.True(parseResult.Npcs.ContainsKey("SLD_100_LEE"));
        Assert.Equal("Lee", parseResult.Npcs["SLD_100_LEE"].DisplayName);
        Assert.Equal(99, parseResult.Npcs["SLD_100_LEE"].Id); // Inherited from Npc_Default prototype!
        Assert.True(parseResult.Items.ContainsKey("ITMW_SWORD"));
        Assert.True(parseResult.Dialogs.ContainsKey("DIA_LEE_ARREST"));
        Assert.True(parseResult.LogTopics.ContainsKey("TOPIC_ARREST"));
        Assert.Single(parseResult.LogTopics["TOPIC_ARREST"].Entries);

        var graphBuilder = new DaedalusGraphBuilder();
        DaedalusGraph graph = graphBuilder.BuildFullGraph(parseResult);

        Assert.True(graph.NodeById.ContainsKey("quest:MIS_ARREST"));
        Assert.True(graph.NodeById.ContainsKey("dialog:DIA_LEE_ARREST"));
        Assert.True(graph.NodeById.ContainsKey("dialog:DIA_LEE_INTRO"));
        Assert.True(graph.NodeById.ContainsKey("npc:SLD_100_LEE"));
        Assert.True(graph.NodeById.ContainsKey("item:ITMW_SWORD"));
        Assert.True(graph.NodeById.ContainsKey("topic:TOPIC_ARREST"));

        Assert.Contains(graph.Edges, e => e.Kind == DaedalusEdgeKind.BelongsToNpc && e.TargetId == "npc:SLD_100_LEE");
        Assert.Contains(graph.Edges, e => e.Kind == DaedalusEdgeKind.RequiresVariable && e.SourceId == "quest:MIS_ARREST");
        Assert.Contains(graph.Edges, e => e.Kind == DaedalusEdgeKind.RequiresDialog && e.SourceId == "dialog:DIA_LEE_INTRO");
        Assert.Contains(graph.Edges, e => e.Kind == DaedalusEdgeKind.SetsVariable && e.TargetId == "quest:MIS_ARREST");
        Assert.Contains(graph.Edges, e => e.Kind == DaedalusEdgeKind.CreatesLogTopic && e.TargetId == "topic:TOPIC_ARREST");
        Assert.Contains(graph.Edges, e => e.Kind == DaedalusEdgeKind.AddsLogEntry && e.TargetId == "topic:TOPIC_ARREST");
        Assert.Contains(graph.Edges, e => e.Kind == DaedalusEdgeKind.ReferencesItem && e.TargetId == "item:ITMW_SWORD");
    }

    [Fact]
    public async Task DaedalusScriptLoader_LoadsModArchive_EndToEnd()
    {
        byte[] dat = BuildMiniGothicDat();
        string modPath = Path.Combine(_tempDir, "MiniMod.mod");

        uint rootOffset = 296;
        uint payloadOffset = rootOffset + 80;
        byte[] buf = new byte[payloadOffset + dat.Length];
        Encoding.ASCII.GetBytes("MiniMod").CopyTo(buf, 0);
        Encoding.ASCII.GetBytes("PSVDSC_V2.00\r\n\r\n").CopyTo(buf, 256);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(272, 4), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(276, 4), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(280, 4), 12345);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(284, 4), (uint)dat.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(288, 4), rootOffset);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(292, 4), 80);

        Array.Fill(buf, (byte)' ', (int)rootOffset, 64);
        Encoding.ASCII.GetBytes("GOTHIC.DAT").CopyTo(buf, (int)rootOffset);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan((int)rootOffset + 64, 4), payloadOffset);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan((int)rootOffset + 68, 4), (uint)dat.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan((int)rootOffset + 72, 4), 0x4000_0000);
        dat.CopyTo(buf, (int)payloadOffset);
        File.WriteAllBytes(modPath, buf);

        var loader = new DaedalusScriptLoader();
        DaedalusParseResult result = await loader.LoadAsync(modPath);

        Assert.Equal(DaedalusSourceKind.VdfArchive, result.SourceKind);
        Assert.Contains("MiniMod.mod", result.RootDirectory);
        Assert.True(result.Dialogs.ContainsKey("DIA_LEE_ARREST"));
    }
}
