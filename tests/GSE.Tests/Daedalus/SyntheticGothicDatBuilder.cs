using System.Buffers.Binary;
using GSE.Core.Encoding;
using GSE.Daedalus.Binary;

namespace GSE.Tests.Daedalus;

internal sealed class SyntheticGothicDatBuilder
{
    private sealed class SymbolEntry
    {
        public required int Index { get; init; }
        public required string? Name { get; init; }
        public byte[]? RawNameBytes { get; init; }
        public required int OffsetOrReturnType { get; init; }
        public required int Count { get; init; }
        public required DaedalusSymbolType Type { get; init; }
        public required DaedalusSymbolFlags Flags { get; init; }
        public int FileIndex { get; init; } = 1;
        public int LineStart { get; init; } = 10;
        public int LineCount { get; init; } = 1;
        public int ParentIndex { get; init; } = -1;
        public int Address { get; set; } = -1;
        public int[]? IntValues { get; init; }
        public float[]? FloatValues { get; init; }
        public string[]? StringValues { get; init; }
    }

    private readonly List<SymbolEntry> _symbols = new();
    private readonly List<byte> _bytecode = new();
    private readonly ZenGinCodePage _codePage;

    public SyntheticGothicDatBuilder(ZenGinCodePage codePage = ZenGinCodePage.Windows1252)
    {
        _codePage = codePage;
    }

    public int CurrentCodeAddress => _bytecode.Count;

    public int AddInt(string name, int value, bool isConst = false, int parentIndex = -1, int lineStart = 10) =>
        AddSymbol(new SymbolEntry
        {
            Index = _symbols.Count,
            Name = name,
            OffsetOrReturnType = 0,
            Count = 1,
            Type = DaedalusSymbolType.Int,
            Flags = isConst ? DaedalusSymbolFlags.Const : DaedalusSymbolFlags.None,
            ParentIndex = parentIndex,
            LineStart = lineStart,
            IntValues = [value]
        });

    public int AddFloat(string name, float value, bool isConst = false, int parentIndex = -1) =>
        AddSymbol(new SymbolEntry
        {
            Index = _symbols.Count,
            Name = name,
            OffsetOrReturnType = 0,
            Count = 1,
            Type = DaedalusSymbolType.Float,
            Flags = isConst ? DaedalusSymbolFlags.Const : DaedalusSymbolFlags.None,
            ParentIndex = parentIndex,
            FloatValues = [value]
        });

    public int AddString(string name, string value, bool isConst = false, bool isGenerated = false, int parentIndex = -1)
    {
        byte[]? rawName = null;
        if (isGenerated)
        {
            byte[] suffix = EncodingHelper.GetEncoding(_codePage).GetBytes(name);
            rawName = new byte[1 + suffix.Length];
            rawName[0] = 0xFF;
            suffix.CopyTo(rawName, 1);
        }

        return AddSymbol(new SymbolEntry
        {
            Index = _symbols.Count,
            Name = name,
            RawNameBytes = rawName,
            OffsetOrReturnType = 0,
            Count = 1,
            Type = DaedalusSymbolType.String,
            Flags = isConst ? DaedalusSymbolFlags.Const : DaedalusSymbolFlags.None,
            ParentIndex = parentIndex,
            StringValues = [value]
        });
    }

    public int AddClass(string name, int classOffset = 0) =>
        AddSymbol(new SymbolEntry
        {
            Index = _symbols.Count,
            Name = name,
            OffsetOrReturnType = 0,
            Count = 0,
            Type = DaedalusSymbolType.Class,
            Flags = DaedalusSymbolFlags.None,
            Address = classOffset
        });

    public int AddClassVar(string name, DaedalusSymbolType type, int parentClassIndex, int count = 1, int offset = 0) =>
        AddSymbol(new SymbolEntry
        {
            Index = _symbols.Count,
            Name = name,
            OffsetOrReturnType = offset,
            Count = count,
            Type = type,
            Flags = DaedalusSymbolFlags.ClassVar,
            ParentIndex = parentClassIndex
        });

    public int AddExternalFunc(string name, int paramCount, DaedalusSymbolType returnType = DaedalusSymbolType.Void) =>
        AddSymbol(new SymbolEntry
        {
            Index = _symbols.Count,
            Name = name,
            OffsetOrReturnType = (int)returnType,
            Count = paramCount,
            Type = DaedalusSymbolType.Func,
            Flags = DaedalusSymbolFlags.External | (returnType != DaedalusSymbolType.Void ? DaedalusSymbolFlags.Return : DaedalusSymbolFlags.None),
            Address = -1
        });

    public int AddFunc(string name, int paramCount = 0, DaedalusSymbolType returnType = DaedalusSymbolType.Void, int address = -1, int lineStart = 20) =>
        AddSymbol(new SymbolEntry
        {
            Index = _symbols.Count,
            Name = name,
            OffsetOrReturnType = (int)returnType,
            Count = paramCount,
            Type = DaedalusSymbolType.Func,
            Flags = returnType != DaedalusSymbolType.Void ? DaedalusSymbolFlags.Return : DaedalusSymbolFlags.None,
            Address = address,
            LineStart = lineStart
        });

    public int AddPrototype(string name, int parentClassIndex, int address = -1) =>
        AddSymbol(new SymbolEntry
        {
            Index = _symbols.Count,
            Name = name,
            OffsetOrReturnType = 0,
            Count = 0,
            Type = DaedalusSymbolType.Prototype,
            Flags = DaedalusSymbolFlags.None,
            ParentIndex = parentClassIndex,
            Address = address
        });

    public int AddInstance(string name, int parentIndex, int address = -1, int lineStart = 30) =>
        AddSymbol(new SymbolEntry
        {
            Index = _symbols.Count,
            Name = name,
            OffsetOrReturnType = 0,
            Count = 0,
            Type = DaedalusSymbolType.Instance,
            Flags = DaedalusSymbolFlags.None,
            ParentIndex = parentIndex,
            Address = address,
            LineStart = lineStart
        });

    public void SetSymbolAddress(int symbolIndex, int address)
    {
        _symbols[symbolIndex].Address = address;
    }

    public int BeginCodeBlock(int symbolIndex)
    {
        int addr = _bytecode.Count;
        _symbols[symbolIndex].Address = addr;
        return addr;
    }

    public void EmitOp(DaedalusOpcode opcode)
    {
        _bytecode.Add((byte)opcode);
    }

    public void EmitOpInt32(DaedalusOpcode opcode, int operand)
    {
        _bytecode.Add((byte)opcode);
        Span<byte> buf = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(buf, operand);
        _bytecode.AddRange(buf);
    }

    public void EmitPushArrayVar(int symbolIndex, byte arrayIndex)
    {
        _bytecode.Add((byte)DaedalusOpcode.PushArrayVar);
        Span<byte> buf = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(buf, symbolIndex);
        _bytecode.AddRange(buf);
        _bytecode.Add(arrayIndex);
    }

    public int EmitJumpPlaceholder(DaedalusOpcode opcode)
    {
        _bytecode.Add((byte)opcode);
        int operandOffset = _bytecode.Count;
        _bytecode.AddRange([0, 0, 0, 0]);
        return operandOffset;
    }

    public void PatchJump(int operandOffset, int targetAddress)
    {
        Span<byte> buf = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(buf, targetAddress);
        for (int i = 0; i < 4; i++)
            _bytecode[operandOffset + i] = buf[i];
    }

    public byte[] Build(byte version = 50)
    {
        var encoding = EncodingHelper.GetEncoding(_codePage);
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms);

        bw.Write(version);
        bw.Write((uint)_symbols.Count);

        // Sort table (identity)
        for (int i = 0; i < _symbols.Count; i++)
            bw.Write((uint)i);

        foreach (SymbolEntry sym in _symbols)
        {
            if (sym.RawNameBytes is not null)
            {
                bw.Write(1u);
                bw.Write(sym.RawNameBytes);
                bw.Write((byte)0x0A);
            }
            else if (!string.IsNullOrEmpty(sym.Name))
            {
                bw.Write(1u);
                bw.Write(encoding.GetBytes(sym.Name));
                bw.Write((byte)0x0A);
            }
            else
            {
                bw.Write(0u);
            }

            bw.Write(sym.OffsetOrReturnType);

            uint bitfield = ((uint)sym.Count & 0x0FFF)
                          | (((uint)sym.Type & 0x0F) << 12)
                          | (((uint)sym.Flags & 0x3F) << 16);
            bw.Write(bitfield);

            // 5 debug uint32s
            bw.Write((uint)sym.FileIndex);
            bw.Write((uint)sym.LineStart);
            bw.Write((uint)sym.LineCount);
            bw.Write(0u);
            bw.Write(0u);

            if ((sym.Flags & DaedalusSymbolFlags.ClassVar) == 0)
            {
                switch (sym.Type)
                {
                    case DaedalusSymbolType.Float:
                        for (int j = 0; j < sym.Count; j++)
                            bw.Write(sym.FloatValues?[j] ?? 0f);
                        break;

                    case DaedalusSymbolType.Int:
                        for (int j = 0; j < sym.Count; j++)
                            bw.Write(sym.IntValues?[j] ?? 0);
                        break;

                    case DaedalusSymbolType.String:
                        for (int j = 0; j < sym.Count; j++)
                        {
                            string s = sym.StringValues?[j] ?? string.Empty;
                            bw.Write(encoding.GetBytes(s));
                            bw.Write((byte)0x0A);
                        }
                        break;

                    case DaedalusSymbolType.Class:
                    case DaedalusSymbolType.Func:
                    case DaedalusSymbolType.Prototype:
                    case DaedalusSymbolType.Instance:
                        bw.Write(sym.Address);
                        break;
                }
            }

            bw.Write(sym.ParentIndex);
        }

        bw.Write((uint)_bytecode.Count);
        bw.Write(_bytecode.ToArray());

        return ms.ToArray();
    }

    private int AddSymbol(SymbolEntry entry)
    {
        _symbols.Add(entry);
        return entry.Index;
    }
}
