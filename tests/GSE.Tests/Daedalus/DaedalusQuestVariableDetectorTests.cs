using GSE.Daedalus.Analysis;
using GSE.Daedalus.Ast;
using GSE.Daedalus.Binary;
using GSE.Daedalus.Parser;

namespace GSE.Tests.Daedalus;

public class DaedalusQuestVariableDetectorTests : IDisposable
{
    private readonly string _tempDir;
    private readonly DaedalusParser _parser = new();
    private readonly DaedalusQuestVariableDetector _detector = new();

    public DaedalusQuestVariableDetectorTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "GSE_QuestDetTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    private async Task<DaedalusParseResult> ParseScriptAsync(string code)
    {
        string file = Path.Combine(_tempDir, "TestQuestScript.d");
        await File.WriteAllTextAsync(file, code);
        return await _parser.ParseDirectoryAsync(_tempDir);
    }

    [Fact]
    public async Task Detect_LogTopicCoupling_DetectsNonMisVariableWithLinkedTopic()
    {
        string script = """
            const string TOPIC_SECRET = "Secret Quest";
            const int LOG_RUNNING = 1;
            var int XYZ_SECRET_QUEST;

            func void B_AdvanceSecretQuest()
            {
                XYZ_SECRET_QUEST = LOG_RUNNING;
                Log_CreateTopic(TOPIC_SECRET, LOG_MISSION);
                Log_SetTopicStatus(TOPIC_SECRET, LOG_RUNNING);
                B_LogEntry(TOPIC_SECRET, "Found the secret clue.");
            };
            """;

        DaedalusParseResult parseResult = await ParseScriptAsync(script);
        IReadOnlyDictionary<string, DaedalusDetectedQuestVariable> detected = _detector.Detect(parseResult);

        Assert.True(detected.TryGetValue("XYZ_SECRET_QUEST", out DaedalusDetectedQuestVariable? q));
        Assert.True(q.Reasons.HasFlag(DaedalusQuestDetectionReason.LogTopicCoupling));
        Assert.Equal("TOPIC_SECRET", q.LinkedTopicKey);
    }

    [Fact]
    public async Task Detect_DialogStateCoupling_IncludingInfoAddChoice_DetectsCantharWants()
    {
        string script = """
            var int CANTHAR_WANTS;

            instance DIA_Canthar_Offer(C_INFO)
            {
                npc = Vlk_468_Canthar;
                nr = 1;
                condition = DIA_Canthar_Offer_Cond;
                information = DIA_Canthar_Offer_Info;
                description = "What do you want?";
            };

            func int DIA_Canthar_Offer_Cond()
            {
                return TRUE;
            };

            func void DIA_Canthar_Offer_Info()
            {
                Info_AddChoice(DIA_Canthar_Offer, "Deal", DIA_Canthar_Offer_Choice);
            };

            func void DIA_Canthar_Offer_Choice()
            {
                CANTHAR_WANTS = 1;
            };

            instance DIA_Canthar_Pay(C_INFO)
            {
                npc = Vlk_468_Canthar;
                nr = 2;
                condition = DIA_Canthar_Pay_Cond;
                information = DIA_Canthar_Pay_Info;
                description = "Here is the money.";
            };

            func int DIA_Canthar_Pay_Cond()
            {
                if (CANTHAR_WANTS == 1)
                {
                    return TRUE;
                };
                return FALSE;
            };

            func void DIA_Canthar_Pay_Info()
            {
                AI_Output(other, self, "DIA_Canthar_Pay_15_00");
            };
            """;

        DaedalusParseResult parseResult = await ParseScriptAsync(script);
        IReadOnlyDictionary<string, DaedalusDetectedQuestVariable> detected = _detector.Detect(parseResult);

        Assert.True(detected.TryGetValue("CANTHAR_WANTS", out DaedalusDetectedQuestVariable? q));
        Assert.True(q.Reasons.HasFlag(DaedalusQuestDetectionReason.DialogStateCoupling));
    }

    [Fact]
    public async Task Detect_KnownStoryVariables_DetectsKapitelAndQuestPrefix()
    {
        string script = """
            var int KAPITEL;
            var int QUEST_MOD_ALPHA;
            """;

        DaedalusParseResult parseResult = await ParseScriptAsync(script);
        IReadOnlyDictionary<string, DaedalusDetectedQuestVariable> detected = _detector.Detect(parseResult);

        Assert.True(detected.TryGetValue("KAPITEL", out DaedalusDetectedQuestVariable? kapitel));
        Assert.True(kapitel.Reasons.HasFlag(DaedalusQuestDetectionReason.KnownStoryPrefix));

        Assert.True(detected.TryGetValue("QUEST_MOD_ALPHA", out DaedalusDetectedQuestVariable? modQuest));
        Assert.True(modQuest.Reasons.HasFlag(DaedalusQuestDetectionReason.KnownStoryPrefix));
    }

    [Fact]
    public void Detect_CompiledGothicDat_WithCompoundBooleanAndLogSetTopicStatus_DetectsNonMisQuest()
    {
        var b = new SyntheticGothicDatBuilder();

        int logRunning = b.AddInt("LOG_RUNNING", 1, isConst: true);
        int topicBandits = b.AddString("TOPIC_BANDITS", "Bandits in the Valley", isConst: true);
        int strTopicInlined = b.AddString("10", "Bandits in the Valley", isConst: true, isGenerated: true);
        int strLogText = b.AddString("11", "The bandits are planning an attack.", isConst: true, isGenerated: true);
        int strDesc = b.AddString("12", "Report about bandits", isConst: true, isGenerated: true);

        int modBanditState = b.AddInt("MOD_BANDIT_STATE", 0, isConst: false);

        int cNpc = b.AddClass("C_NPC");
        int cInfo = b.AddClass("C_INFO");
        int fInfoNpc = b.AddClassVar("C_INFO.NPC", DaedalusSymbolType.Int, cInfo);
        int fInfoCond = b.AddClassVar("C_INFO.CONDITION", DaedalusSymbolType.Func, cInfo);
        int fInfoInfo = b.AddClassVar("C_INFO.INFORMATION", DaedalusSymbolType.Func, cInfo);
        int fInfoDesc = b.AddClassVar("C_INFO.DESCRIPTION", DaedalusSymbolType.String, cInfo);

        int fnKnowsInfo = b.AddExternalFunc("Npc_KnowsInfo", 2, DaedalusSymbolType.Int);
        int fnSetTopicStatus = b.AddExternalFunc("Log_SetTopicStatus", 2);
        int fnLogEntry = b.AddExternalFunc("B_LogEntry", 2);

        int protoNpc = b.AddPrototype("Npc_Default", cNpc);
        int npcHero = b.AddInstance("HERO", protoNpc);
        int npcGuard = b.AddInstance("MIL_100_GUARD", protoNpc);
        int dlgIntro = b.AddInstance("DIA_GUARD_INTRO", cInfo);
        int dlgBandits = b.AddInstance("DIA_GUARD_BANDITS", cInfo);

        int fnCond = b.AddFunc("DIA_GUARD_BANDITS_CONDITION", 0, DaedalusSymbolType.Int);
        int fnInfo = b.AddFunc("DIA_GUARD_BANDITS_INFO", 0, DaedalusSymbolType.Void);

        // DIA_GUARD_BANDITS init
        b.BeginCodeBlock(dlgBandits);
        b.EmitOpInt32(DaedalusOpcode.PushInt, npcGuard);
        b.EmitOpInt32(DaedalusOpcode.PushVar, fInfoNpc);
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
        b.EmitOp(DaedalusOpcode.Return);

        // Condition: if (Npc_KnowsInfo(other, DIA_GUARD_INTRO) && MOD_BANDIT_STATE)
        // Note: Decompiler pops lhs then rhs, so push rhs (MOD_BANDIT_STATE) then lhs (Npc_KnowsInfo) or vice-versa;
        // both operands are checked by RecordBooleanConditionRead!
        b.BeginCodeBlock(fnCond);
        b.EmitOpInt32(DaedalusOpcode.PushInt, npcHero);
        b.EmitOpInt32(DaedalusOpcode.PushInt, dlgIntro);
        b.EmitOpInt32(DaedalusOpcode.CallExternal, fnKnowsInfo);
        b.EmitOpInt32(DaedalusOpcode.PushVar, modBanditState);
        b.EmitOp(DaedalusOpcode.LogAnd);
        int jFalse = b.EmitJumpPlaceholder(DaedalusOpcode.JumpIfFalse);
        b.EmitOpInt32(DaedalusOpcode.PushInt, 1);
        b.EmitOp(DaedalusOpcode.Return);
        int afterIf = b.CurrentCodeAddress;
        b.PatchJump(jFalse, afterIf);
        b.EmitOpInt32(DaedalusOpcode.PushInt, 0);
        b.EmitOp(DaedalusOpcode.Return);

        // Information: MOD_BANDIT_STATE = 1; Log_SetTopicStatus("Bandits in the Valley", LOG_RUNNING); B_LogEntry("Bandits in the Valley", ...);
        b.BeginCodeBlock(fnInfo);
        b.EmitOpInt32(DaedalusOpcode.PushInt, 1);
        b.EmitOpInt32(DaedalusOpcode.PushVar, modBanditState);
        b.EmitOp(DaedalusOpcode.AssignInt);

        b.EmitOpInt32(DaedalusOpcode.PushVar, strTopicInlined);
        b.EmitOpInt32(DaedalusOpcode.PushVar, logRunning);
        b.EmitOpInt32(DaedalusOpcode.CallExternal, fnSetTopicStatus);

        b.EmitOpInt32(DaedalusOpcode.PushVar, topicBandits);
        b.EmitOpInt32(DaedalusOpcode.PushVar, strLogText);
        b.EmitOpInt32(DaedalusOpcode.CallExternal, fnLogEntry);
        b.EmitOp(DaedalusOpcode.Return);

        byte[] dat = b.Build();
        DaedalusBinaryScript script = new GothicDatReader().Read(dat, "GOTHIC.DAT");
        DaedalusParseResult parseResult = new GothicDatDecompiler().Decompile(script);

        IReadOnlyDictionary<string, DaedalusDetectedQuestVariable> detected = _detector.Detect(parseResult);

        Assert.True(detected.TryGetValue("MOD_BANDIT_STATE", out DaedalusDetectedQuestVariable? q));
        Assert.True(q.Reasons.HasFlag(DaedalusQuestDetectionReason.LogTopicCoupling));
        Assert.True(q.Reasons.HasFlag(DaedalusQuestDetectionReason.DialogStateCoupling));
        Assert.Equal("TOPIC_BANDITS", q.LinkedTopicKey);
    }

    [Fact]
    public async Task Detect_StrictNegativeRules_NeverProducesFalsePositives()
    {
        string script = """
            const int GIL_SLD = 4;
            const string TOPIC_DUMMY = "Dummy";

            var int DIA_TEST_HELLO;
            var int AIV_CUSTOM;
            var int MY_ARR[10];
            var int Knows_GetClaws;
            var int PLAYER_TALENT_ALCHEMY;
            var int ORC_ISDEAD;
            var int ItMw_ShortSword;
            var int DAY;
            var int ONLY_WRITTEN_FLAG;

            instance DIA_Noise(C_INFO)
            {
                npc = Vlk_100_Test;
                nr = 1;
                condition = DIA_Noise_Cond;
                information = DIA_Noise_Info;
            };

            func int DIA_Noise_Cond()
            {
                if (DIA_TEST_HELLO == 0 && AIV_CUSTOM == 0 && Knows_GetClaws == 0 && PLAYER_TALENT_ALCHEMY == 0 && ORC_ISDEAD == 0 && DAY > 1)
                {
                    return TRUE;
                };
                return FALSE;
            };

            func void DIA_Noise_Info()
            {
                DIA_TEST_HELLO = 1;
                AIV_CUSTOM = 1;
                Knows_GetClaws = 1;
                PLAYER_TALENT_ALCHEMY = 1;
                ORC_ISDEAD = 1;
                ItMw_ShortSword = 1;
                DAY = 2;
                ONLY_WRITTEN_FLAG = 1;
            };

            func void B_NoiseLog()
            {
                DIA_TEST_HELLO = 1;
                AIV_CUSTOM = 1;
                DAY = 3;
                Log_CreateTopic(TOPIC_DUMMY, LOG_NOTE);
                B_LogEntry(TOPIC_DUMMY, "Entry");
            };
            """;

        DaedalusParseResult parseResult = await ParseScriptAsync(script);
        IReadOnlyDictionary<string, DaedalusDetectedQuestVariable> detected = _detector.Detect(parseResult);

        Assert.False(detected.ContainsKey("DIA_TEST_HELLO"));
        Assert.False(detected.ContainsKey("AIV_CUSTOM"));
        Assert.False(detected.ContainsKey("MY_ARR"));
        Assert.False(detected.ContainsKey("GIL_SLD"));
        Assert.False(detected.ContainsKey("Knows_GetClaws"));
        Assert.False(detected.ContainsKey("PLAYER_TALENT_ALCHEMY"));
        Assert.False(detected.ContainsKey("ORC_ISDEAD"));
        Assert.False(detected.ContainsKey("ItMw_ShortSword"));
        Assert.False(detected.ContainsKey("DAY"));
        Assert.False(detected.ContainsKey("ONLY_WRITTEN_FLAG"));
    }
}
