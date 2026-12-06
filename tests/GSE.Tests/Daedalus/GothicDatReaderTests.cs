using System.Text;
using GSE.Core.Encoding;
using GSE.Daedalus.Binary;

namespace GSE.Tests.Daedalus;

public class GothicDatReaderTests
{
    [Fact]
    public void Read_AllSymbolTypes_And_GeneratedPrefix_ParsesCorrectly()
    {
        var builder = new SyntheticGothicDatBuilder(ZenGinCodePage.Windows1251);
        int constInt = builder.AddInt("LOG_RUNNING", 1, isConst: true);
        int flt = builder.AddFloat("GRAVITY", 9.81f, isConst: true);
        int genStr = builder.AddString("100", "Привет", isConst: true, isGenerated: true);
        int cls = builder.AddClass("C_NPC", 128);
        int clsVar = builder.AddClassVar("C_NPC.NAME", DaedalusSymbolType.String, cls, count: 4, offset: 12);
        int proto = builder.AddPrototype("NPC_DEFAULT", cls);
        int inst = builder.AddInstance("SLD_100_LEE", proto);
        int ext = builder.AddExternalFunc("NPC_KNOWSINFO", 2, DaedalusSymbolType.Int);
        int fn = builder.AddFunc("DIA_LEE_HELLO", 0, DaedalusSymbolType.Void);

        builder.BeginCodeBlock(proto);
        builder.EmitOp(DaedalusOpcode.Return);

        int instAddr = builder.BeginCodeBlock(inst);
        builder.EmitOp(DaedalusOpcode.Return);

        int fnAddr = builder.BeginCodeBlock(fn);
        builder.EmitOpInt32(DaedalusOpcode.PushInt, 42);
        builder.EmitOpInt32(DaedalusOpcode.PushVar, constInt);
        builder.EmitOp(DaedalusOpcode.AssignInt);
        builder.EmitOp(DaedalusOpcode.Return);

        byte[] dat = builder.Build();
        var reader = new GothicDatReader();
        DaedalusBinaryScript script = reader.Read(dat, "GOTHIC.DAT", ZenGinCodePage.Windows1251);

        Assert.Equal(50, script.Version);
        Assert.Equal(9, script.Symbols.Count);

        Assert.Equal(1, script.Symbols[constInt].IntValues![0]);
        Assert.True(script.Symbols[constInt].IsConst);

        Assert.Equal(9.81f, script.Symbols[flt].FloatValues![0], 2);

        // 0xFF prefix must set IsGenerated even under CP1251
        Assert.True(script.Symbols[genStr].IsGenerated);
        Assert.Equal("Привет", script.Symbols[genStr].StringValues![0]);

        Assert.True(script.Symbols[clsVar].IsClassVar);
        Assert.Equal(cls, script.Symbols[clsVar].ParentIndex);
        Assert.Equal(4, script.Symbols[clsVar].Count);

        Assert.True(script.Symbols[ext].IsExternal);
        Assert.True(script.Symbols[ext].HasReturn);
        Assert.Equal(2, script.Symbols[ext].Count);

        Assert.Equal(instAddr, script.Symbols[inst].Address);
        Assert.Equal(fnAddr, script.Symbols[fn].Address);
        Assert.Equal([0, instAddr, fnAddr], script.SortedCodeAddresses);
        Assert.Same(script.Symbols[fn], script.FunctionByAddress[fnAddr]);
    }

    [Fact]
    public void Disassembler_Decodes_1_5_And_6Byte_Instructions()
    {
        var builder = new SyntheticGothicDatBuilder();
        int fn = builder.AddFunc("TEST_FN");
        builder.BeginCodeBlock(fn);
        builder.EmitPushArrayVar(7, 2);                   // 6 bytes
        builder.EmitOpInt32(DaedalusOpcode.PushInt, 99);  // 5 bytes
        builder.EmitOp(DaedalusOpcode.AssignString);      // 1 byte
        builder.EmitOpInt32(DaedalusOpcode.JumpIfFalse, 123); // 5 bytes
        builder.EmitOp(DaedalusOpcode.Return);            // 1 byte

        byte[] dat = builder.Build();
        var script = new GothicDatReader().Read(dat, "TEST.DAT");
        var disasm = new DaedalusBytecodeDisassembler();
        var insns = disasm.DisassembleRange(script.Bytecode, 0, script.Bytecode.Length);

        Assert.Equal(5, insns.Count);
        Assert.Equal(DaedalusOpcode.PushArrayVar, insns[0].Opcode);
        Assert.Equal(7, insns[0].Operand);
        Assert.Equal(2, insns[0].ArrayIndex);
        Assert.Equal(6, insns[0].Size);

        Assert.Equal(DaedalusOpcode.PushInt, insns[1].Opcode);
        Assert.Equal(99, insns[1].Operand);
        Assert.Equal(5, insns[1].Size);

        Assert.Equal(DaedalusOpcode.AssignString, insns[2].Opcode);
        Assert.Equal(1, insns[2].Size);

        Assert.Equal(DaedalusOpcode.JumpIfFalse, insns[3].Opcode);
        Assert.Equal(123, insns[3].Operand);

        Assert.Equal(DaedalusOpcode.Return, insns[4].Opcode);
    }

    [Fact]
    public void Read_ThrowsInvalidData_OnWrongVersionOrTruncatedData()
    {
        var reader = new GothicDatReader();

        byte[] badVersion = [99, 0, 0, 0, 0];
        Assert.Throws<InvalidDataException>(() => reader.Read(badVersion, "BAD.DAT"));

        byte[] truncated = [50, 1, 0, 0, 0];
        Assert.Throws<InvalidDataException>(() => reader.Read(truncated, "TRUNC.DAT"));
    }

    [Fact]
    public void OutputUnitsReader_ParsesCsl_And_IgnoresCorruptData()
    {
        const string csl = """
            ZenGin Archive
            ver 1
            [% zCCSAtomicBlock 0 1]
                name=string:DIA_LEE_HELLO_15_00
                text=string:Willkommen im Neuen Lager!
            []
            """;

        var reader = new OutputUnitsReader();
        var map = reader.TryRead(Encoding.GetEncoding(1252).GetBytes(csl), "OU.CSL", ZenGinCodePage.Windows1252);
        Assert.Equal("Willkommen im Neuen Lager!", map["DIA_LEE_HELLO_15_00"]);

        var empty = reader.TryRead([1, 2, 3, 4], "OU.BIN");
        Assert.Empty(empty);
    }
}
